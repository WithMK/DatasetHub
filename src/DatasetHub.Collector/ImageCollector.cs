using System.Security.Cryptography;
using System.Globalization;

namespace DatasetHub;

// Image names are opaque. Only the extension selects candidates; the source tree is preserved.
internal sealed class ImageCollector(CollectorOptions options, History history, Action<CollectionProgress>? progress)
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".tif", ".tiff", ".jpg", ".jpeg", ".bmp" };

    public async Task<bool> ScanAsync(string machine, SourcePc pc, DateOnly from, DateOnly to, CollectionResult result, CancellationToken token)
    {
        var root = pc.ImageSourceRoot;
        var accessible = false;
        progress?.Invoke(new CollectionProgress(machine, pc.PcId, root, "이미지 원본 경로 확인"));
        try
        {
            RejectLink(root);
            var sourceDays = Directory.GetDirectories(root); accessible = true;
            foreach (var day in sourceDays)
            {
                token.ThrowIfCancellationRequested();
                if (!DateOnly.TryParseExact(Path.GetFileName(day), "yyyyMMdd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date) || date < from || date > to) continue;
                var folders = new Stack<string>();
                folders.Push(day);
                while (folders.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    var folder = folders.Pop();
                    try
                    {
                        RejectLink(folder);
                        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                        {
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                RejectLink(entry);
                                if (Directory.Exists(entry)) { folders.Push(entry); continue; }
                                var metadata = IsMetadata(entry);
                                if (!Extensions.Contains(Path.GetExtension(entry)) && !metadata) continue;
                                if (metadata) result.MetadataFound++; else result.ImagesFound++;
                                await CopyAsync(machine, pc, entry, result, metadata, token);
                            }
                            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                            { Failure(entry, e); }
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    { Failure(folder, e); }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Failure(root, e); }
        progress?.Invoke(new CollectionProgress(machine, pc.PcId, root, "이미지 경로 확인 완료"));

        return accessible;

        void Failure(string path, Exception e)
        {
            result.Failed++;
            if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)) result.MetadataFailed++;
            else result.ImageFailed++;
            history.ScanError(machine, pc.PcId, path, e.Message);
            progress?.Invoke(new CollectionProgress(machine, pc.PcId, path, "이미지 수집 실패: " + e.Message));
        }
    }

    private async Task CopyAsync(string machine, SourcePc pc, string source, CollectionResult result, bool metadata, CancellationToken token)
    {
        var relative = Path.GetRelativePath(pc.ImageSourceRoot, source);
        var key = "Image/" + relative.Replace('\\', '/');
        var target = Path.Combine(options.DataRoot, machine, pc.PcId, "Image", relative);
        var directory = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(directory);
        // Reject links in every destination component, not only the final file.
        for (var part = directory; part != null; part = Path.GetDirectoryName(part)) RejectLink(part);
        if (File.Exists(target)) RejectLink(target);
        var info = new FileInfo(source);
        var observed = history.ImageObservation(machine, pc.PcId, key);
        if (observed is { status: "Collected" } saved && saved.size == info.Length && saved.modified == info.LastWriteTimeUtc &&
            File.Exists(target) && new FileInfo(target).Length == info.Length)
        {
            if (metadata) result.MetadataSkipped++; else result.ImagesSkipped++;
            return;
        }
        if (observed is not { status: "Pending" } pending || pending.size != info.Length ||
            pending.modified != info.LastWriteTimeUtc)
        {
            history.Record(machine, pc.PcId, key, "Pending", info.Length, sourceModifiedUtc: info.LastWriteTimeUtc);
            if (metadata) result.MetadataDeferred++; else result.ImagesDeferred++;
            progress?.Invoke(new CollectionProgress(machine, pc.PcId, relative, "이미지 안정화 대기 · 다음 확인에서 재검사"));
            return;
        }
        if (DateTime.UtcNow - pending.observed < TimeSpan.FromSeconds(options.ImageStableSeconds))
        {
            if (metadata) result.MetadataDeferred++; else result.ImagesDeferred++;
            return;
        }
        var temporary = target + ".partial";
        if (File.Exists(temporary)) RejectLink(temporary);
        history.Record(machine, pc.PcId, key, "Collecting");
        try
        {
            var size = info.Length;
            var modified = info.LastWriteTimeUtc;
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write,
                FileShare.None, 131072, FileOptions.Asynchronous))
            {
                await TransferIO.CopyAsync(input, output, token, () => progress?.Invoke(new CollectionProgress("", "", source, "파일 전송 진행 중")));
                await output.FlushAsync(token);
                output.Flush(flushToDisk: true);
            }
            var copiedHash = await HashAsync(temporary, token);
            var after = new FileInfo(source);
            if (new FileInfo(temporary).Length != size || after.Length != size || after.LastWriteTimeUtc != modified ||
                await HashAsync(source, token) != copiedHash)
                throw new IOException("Image changed during copy; retry next scan.");
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
            history.Record(machine, pc.PcId, key, "Collected", size, copiedHash, sourceModifiedUtc: modified);
            if (metadata) { result.MetadataCopied++; result.MetadataTransferredBytes += size; }
            else { result.ImagesCopied++; result.ImageTransferredBytes += size; }
            progress?.Invoke(new CollectionProgress(machine, pc.PcId, relative, (metadata ? "메타데이터 복사 완료 · " : "이미지 복사 완료 · ") + target));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            history.Record(machine, pc.PcId, key, "Pending", info.Length, error: e.Message, sourceModifiedUtc: info.LastWriteTimeUtc);
            throw;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // Collect only same-stem JSON companions of supported images, never arbitrary JSON settings.
    private static bool IsMetadata(string path)
    {
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var extension in Extensions)
        {
            var image = Path.ChangeExtension(path, extension);
            if (!File.Exists(image)) continue;
            RejectLink(image);
            return true;
        }
        return false;
    }

    private async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await TransferIO.HashAsync(stream, token, () => progress?.Invoke(new CollectionProgress("", "", path, "무결성 검증 진행 중")));
    }
    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Links/reparse points are not supported: " + path);
    }
}
