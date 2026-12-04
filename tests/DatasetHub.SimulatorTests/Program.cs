using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DatasetHub;
using DatasetHub.Simulator;

var testBase = Environment.GetEnvironmentVariable("DATASETHUB_SIM_TEST_LOCAL") ?? Path.GetTempPath();
var root = Path.Combine(testBase, "DatasetHub-Simulator-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
try
{
    var allOk = SideInspectionPlan.Create((_, _) => false);
    Check(allOk.Count == 8 && allOk.All(p => p.InspectionPass == 1) &&
        allOk.GroupBy(p => p.SideNo).All(g => g.Select(p => p.PointNo).SequenceEqual(new[] { 1, 5 })),
        "all four sides pass at 1/5: exactly eight images, no extra points");
    foreach (var failingPoint in new[] { 1, 5 })
    {
        var oneFailed = SideInspectionPlan.Create((side, point) => side == 2 && point == failingPoint);
        Check(oneFailed.Count == 11 && oneFailed.Where(p => p.SideNo == 2).Select(p => p.PointNo).SequenceEqual(new[] { 1, 5, 2, 3, 4 }) &&
            oneFailed.Where(p => p.SideNo != 2).All(p => p.InspectionPass == 1), "either endpoint failing triggers all 2/3/4 on that side only");
    }
    var allFailed = SideInspectionPlan.Create((_, _) => true);
    Check(allFailed.Count == 20 && allFailed.GroupBy(p => p.SideNo).All(g => g.Select(p => p.PointNo).SequenceEqual(new[] { 1, 5, 2, 3, 4 })) &&
        allFailed.Where(p => p.PointNo is 2 or 3 or 4).All(p => p.InspectionPass == 2),
        "all sides failing gives twenty images: additional NG never stops remaining 2/3/4");
    var options = new SimulatorOptions
    {
        OutputRoot = Path.Combine(root, "source"), CycleSeconds = .25, TimingJitter = 0, MaxWriteDelayMs = 0,
        CsiImages = 2, SideImages = 1, ImageWidth = 65, ImageHeight = 64, Cycles = 2, NgProbability = 1,
        Machines = [new(), new() { MachineId = "TRIM002" }]
    };
    var before = DateTimeOffset.Now;
    var elapsed = Stopwatch.StartNew();
    var result = await new Simulation(options).RunAsync();
    Check(result.State == "Completed" && result.CompletedProducts == 4 && elapsed.Elapsed.TotalSeconds >= .45,
        "two machines generate two real-time cycles each");
    var images = result.Files.Where(f => f.SourcePath.EndsWith(".bmp")).ToArray();
    var imageCount = images.Length;
    Check(imageCount >= 4 * (2 + 8) && imageCount <= 4 * (2 + 20) && !Directory.Exists(Path.Combine(options.OutputRoot, "TRIM001", "CTRL", "Image")),
        "CSI/Side counts and control PC log-only topology");
    foreach (var image in images)
    {
        var bytes = await File.ReadAllBytesAsync(image.SourcePath);
        Check(bytes[0] == 'B' && bytes[1] == 'M' && BitConverter.ToInt32(bytes, 2) == bytes.Length &&
            BitConverter.ToInt32(bytes, 18) == 65 && BitConverter.ToInt32(bytes, 22) == 64 && bytes.Length == 54 + 196 * 64,
            "valid BMP header, dimensions and padded pixel buffer");
    }
    var logs = result.Files.Where(f => f.SourcePath.EndsWith(".log")).ToArray();
    var lines = logs.SelectMany(f => File.ReadAllLines(f.SourcePath)).ToArray();
    Check(logs.All(f => Path.GetFileName(f.SourcePath).EndsWith("_Trimming.log")) &&
        lines.Count(l => l == StandardLog.Version) == logs.Length && lines.Count(l => l == StandardLog.Columns) == logs.Length,
        "Trimming hourly filenames and exactly one version/column header per file");
    var records = lines.Where(l => l != StandardLog.Version && l != StandardLog.Columns).Select(l => l.Split('\t')).ToArray();
    Check(records.All(r => r.Length == 11 && r[2] == "A" && r[4] == options.Recipe && r[6] == "Run") &&
        records.Count(r => r[8] == "Product_Process" && r[9] == "End" && r[10].Contains("FinalJudge=NG")) == 4,
        "SEM 2.0 eleven TAB fields, configured recipe/type and linked NG process completion");
    var metadataFiles = result.Files.Where(f => f.SourcePath.EndsWith(".json")).ToArray();
    var metadataRows = metadataFiles.Select(f => JsonSerializer.Deserialize<InspectionMetadata>(File.ReadAllText(f.SourcePath),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!).ToArray();
    Check(metadataRows.Length == imageCount && metadataRows.Select(m => m.ImageId).Distinct().Count() == imageCount &&
        images.All(f => Path.GetFileName(f.SourcePath).Length <= 60), "bounded unique timestamped image names and one JSON per image");
    foreach (var file in metadataFiles)
    {
        var m = JsonSerializer.Deserialize<InspectionMetadata>(File.ReadAllText(file.SourcePath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var image = Path.Combine(Path.GetDirectoryName(file.SourcePath)!, m.ImageFileName);
        using var imageStream = File.OpenRead(image);
        var expectedName = m.CapturedAt.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + "_" + m.ImageId + "_" + m.Result;
        Check(m.SchemaVersion == 2 && m.Simulated && Path.GetFileNameWithoutExtension(file.SourcePath) == expectedName &&
            Path.GetFileNameWithoutExtension(image) == expectedName && imageStream.Length == m.Bytes &&
            Convert.ToHexString(SHA256.HashData(imageStream)) == m.Sha256, "JSON identifies sibling image and verifies content");
        Check(records.Any(r => r[1] == m.MachineId && r[3] == m.LotId && r[4] == m.Recipe && r[5] == m.ProductId &&
            r[8] == "Image_ResultReceived" && r[10] == $"ImageId={m.ImageId};Result={m.Result}"),
            "metadata joins control standard log by MachineID/LOT/ProductID/ImageID and result");
    }
    foreach (var productGroup in metadataRows.Where(m => m.InspectionType == "Side").GroupBy(m => (m.MachineId, m.ProductId)))
    {
        Check(productGroup.Select(m => m.SideNo).Distinct().OrderBy(x => x).SequenceEqual(new int?[] { 1, 2, 3, 4 }), "side metadata covers all four faces");
        foreach (var side in productGroup.GroupBy(m => m.SideNo))
        {
            var ordered = side.OrderBy(m => m.CapturedAt).ThenBy(m => m.InspectionPass).ThenBy(m => m.PointNo == 5 ? 1 : m.PointNo).ToArray();
            var initial = ordered.Where(m => m.InspectionPass == 1).ToArray();
            var retry = ordered.Where(m => m.InspectionPass == 2).ToArray();
            var needsRetry = initial.Any(m => m.Result == "NG");
            Check(initial.Select(m => m.PointNo).OrderBy(x => x).SequenceEqual(new[] { 1, 5 }) &&
                retry.Select(m => m.PointNo).OrderBy(x => x).SequenceEqual(needsRetry ? new[] { 2, 3, 4 } : Array.Empty<int>()) &&
                (!needsRetry || retry.Min(m => m.CapturedAt) >= initial.Max(m => m.CapturedAt)),
                "generated side image sequence and inspectionPass follow actual 1/5 -> 2/3/4 rule");
        }
    }
    Check(metadataRows.Where(m => m.InspectionType == "CSI").All(m => m.SideNo is null && m.InspectionPass == 1), "CSI metadata has no side number");
    Check(records.All(r => r[10].Length <= 80 && !r[10].Contains("ExecId=") && !r[10].Contains("Simulated=")),
        "standard log Data remains compact");
    var visionRows = logs.Where(l => l.DestinationRelativePath.Contains(Path.DirectorySeparatorChar + "VISION" + Path.DirectorySeparatorChar))
        .SelectMany(l => File.ReadLines(l.SourcePath).Skip(2)).Select(l => l.Split('\t')).ToArray();
    Check(visionRows.All(r => r[9] == "Event" && r[8] is "Image_Result" or "Inspection_Judge"),
        "inspection PC log contains image references and results instead of motion events");
    foreach (var group in metadataRows.GroupBy(m => (m.MachineId, m.LotId, m.ProductId)))
    {
        var verdict = group.Any(m => m.Result == "NG") ? "NG" : "OK";
        Check(records.Any(r => r[1] == group.Key.MachineId && r[3] == group.Key.LotId && r[5] == group.Key.ProductId &&
            r[8] == "Product_Process" && r[9] == "End" && r[10].Contains("FinalJudge=" + verdict)), "product verdict agrees with image metadata");
    }
    var moments = new[] { new DateTimeOffset(2026, 12, 2, 22, 59, 59, TimeSpan.Zero),
        new DateTimeOffset(2026, 12, 2, 23, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero) };
    foreach (var moment in moments)
    {
        var path = Path.Combine(root, "rollover", StandardLog.RelativePath("TRIM001", "CTRL", moment));
        for (var n = 0; n < 2; n++)
            await StandardLog.AppendAsync(path, moment, "TRIM001", "A", "LOT", "R01", "P01", "-", "AutoRunStop", "Start", "");
        var hourLines = File.ReadAllLines(path);
        Check(hourLines.Length == 4 && hourLines[0] == StandardLog.Version && hourLines[1] == StandardLog.Columns &&
            hourLines.Skip(2).All(l => l.Split('\t').Length == 11 && l.EndsWith("\t-")), "hour/day rollover and missing Data preserves eleven fields");
    }
    Check(StandardLog.RelativePath("TRIM001", "CTRL", moments[2]).EndsWith(Path.Combine("20261203", "2026120300_Trimming.log")), "midnight uses new date folder");
    var incompatible = Path.Combine(root, "rollover", "old.log");
    await File.WriteAllTextAsync(incompatible, "DATASETHUB_SIMULATOR_LOG=1\nold-data\n");
    var oldRefused = false;
    try { await StandardLog.AppendAsync(incompatible, moments[0], "M", "A", "L", "R", "P", "-", "Op", "Event", "-"); }
    catch (IOException) { oldRefused = true; }
    Check(oldRefused && File.ReadAllText(incompatible).EndsWith("old-data\n"), "old incompatible log is preserved without mixing formats");
    var auditDirectory = Path.GetDirectoryName(result.CollectorConfigPath)!;
    var entries = File.ReadLines(Path.Combine(auditDirectory, "events.jsonl")).Select(l => JsonDocument.Parse(l)).ToArray();
    foreach (var entry in entries)
    {
        var time = entry.RootElement.GetProperty("occurred").GetDateTimeOffset();
        Check(time >= before && time <= DateTimeOffset.Now, "event timestamps reflect actual wall clock");
        if (entry.RootElement.TryGetProperty("written", out var written)) Check(written.GetDateTimeOffset() >= time, "write follows occurrence");
        entry.Dispose();
    }
    var collectorOptions = JsonSerializer.Deserialize<CollectorOptions>(await File.ReadAllTextAsync(result.CollectorConfigPath),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    collectorOptions.ImageStableSeconds = 0;
    collectorOptions.Validate(auditDirectory);
    var ignoredJson = Path.Combine(Path.GetDirectoryName(images[0].SourcePath)!, "settings.json");
    await File.WriteAllTextAsync(ignoredJson, "{}");
    var first = await new Collector(collectorOptions).RunAllAsync();
    var second = await new Collector(collectorOptions).RunAllAsync();
    Check(first.Failed == 0 && first.ImageFailed == 0 && first.ImagesDeferred == imageCount && second.ImagesCopied == imageCount && first.MetadataDeferred == imageCount && second.MetadataCopied == imageCount && second.MetadataFailed == 0,
        "image and JSON companions use the existing two-observation stability policy");
    foreach (var file in result.Files)
    {
        var mirror = Path.Combine(collectorOptions.DataRoot, file.DestinationRelativePath);
        using var stream = File.OpenRead(mirror);
        Check(Convert.ToHexString(SHA256.HashData(stream)) == file.Sha256, "collected source matches manifest SHA-256");
    }
    var third = await new Collector(collectorOptions).RunAllAsync();
    Check(third.Collected == 0 && third.ImagesCopied == 0 && third.ImagesSkipped == imageCount && third.MetadataSkipped == imageCount && third.MetadataCopied == 0 && third.Failed == 0,
        "repeat collection skips identical logs and images");
    Check(!Directory.EnumerateFiles(collectorOptions.DataRoot, "settings.json", SearchOption.AllDirectories).Any(), "unrelated JSON without an image sibling is not collected");
    var testShare = Environment.GetEnvironmentVariable("DATASETHUB_SIM_TEST_SHARE");
    if (!string.IsNullOrEmpty(testShare))
    {
        var remote = JsonSerializer.Deserialize<CollectorOptions>(await File.ReadAllTextAsync(result.CollectorConfigPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        remote.DestinationRoot = Path.Combine(root, "unc-collected");
        remote.DatabasePath = Path.Combine(root, "unc-history.db");
        remote.ImageStableSeconds = 0;
        foreach (var machine in remote.Equipments)
            foreach (var pc in machine.Pcs)
            {
                if (!string.IsNullOrEmpty(pc.SourceRoot)) pc.SourceRoot = Path.Combine(testShare, Path.GetRelativePath(testBase, pc.SourceRoot));
                if (!string.IsNullOrEmpty(pc.ImageSourceRoot)) pc.ImageSourceRoot = Path.Combine(testShare, Path.GetRelativePath(testBase, pc.ImageSourceRoot));
            }
        remote.Validate(root);
        await new Collector(remote).RunAllAsync();
        var remoteResult = await new Collector(remote).RunAllAsync();
        Check(remoteResult.ImagesCopied == imageCount && remoteResult.MetadataCopied == imageCount && remoteResult.Failed == 0 && remoteResult.ImageFailed == 0,
            "Hub reads generated standard logs/images over an actual UNC share");
        foreach (var file in result.Files)
        {
            using var stream = File.OpenRead(Path.Combine(remote.DataRoot, file.DestinationRelativePath));
            Check(Convert.ToHexString(SHA256.HashData(stream)) == file.Sha256, "UNC copy matches simulator manifest");
        }
    }
    var changedMetadata = metadataFiles[0].SourcePath;
    await File.AppendAllTextAsync(changedMetadata, "\n ");
    var metadataChange = await new Collector(collectorOptions).RunAllAsync();
    var metadataRetry = await new Collector(collectorOptions).RunAllAsync();
    Check(metadataChange.MetadataDeferred == 1 && metadataRetry.MetadataCopied == 1 && metadataRetry.ImagesCopied == 0 &&
        File.ReadAllText(changedMetadata) == File.ReadAllText(Path.Combine(collectorOptions.DataRoot, metadataFiles[0].DestinationRelativePath)),
        "changed JSON is stabilized and retried independently without recopying images");
    options.Cycles = 1;
    options.NgProbability = 0;
    var restarted = await new Simulation(options).RunAsync();
    Check(restarted.RunId != result.RunId && restarted.Files.Where(f => f.SourcePath.EndsWith(".bmp")).All(f => !images.Any(old => old.SourcePath == f.SourcePath)),
        "restart uses unique run/product names without overwriting prior images");
    var restartedMetadata = restarted.Files.Where(f => f.SourcePath.EndsWith(".json")).Select(f =>
        JsonSerializer.Deserialize<InspectionMetadata>(File.ReadAllText(f.SourcePath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!).ToArray();
    Check(restartedMetadata.Where(m => m.InspectionType == "Side").Count() == 16 &&
        restartedMetadata.All(m => m.Result == "OK" && m.InspectionPass == 1) &&
        !restartedMetadata.Select(m => m.ProductId).Intersect(metadataRows.Select(m => m.ProductId)).Any(),
        "successful restart retains eight Side images/product and advances persisted product numbers");
    options.Cycles = 0;
    options.CycleSeconds = 10;
    using var stop = new CancellationTokenSource();
    var running = new Simulation(options).RunAsync(stop.Token);
    var locked = false;
    try { await new Simulation(options).RunAsync(); } catch (IOException) { locked = true; }
    stop.Cancel();
    var cancelled = await running;
    Check(locked && cancelled.State == "Cancelled" && !Directory.EnumerateFiles(root, "*.partial", SearchOption.AllDirectories).Any(),
        "exclusive output lock and cooperative cancellation preserve completed files");
    var production = Path.Combine(root, "production");
    Directory.CreateDirectory(production);
    await File.WriteAllTextAsync(Path.Combine(production, "important.txt"), "keep");
    options.OutputRoot = production;
    var refused = false;
    try { await new Simulation(options).RunAsync(); } catch (IOException) { refused = true; }
    Check(refused && await File.ReadAllTextAsync(Path.Combine(production, "important.txt")) == "keep", "unowned non-empty output folder rejected");
    options.Machines.Add(new() { MachineId = "trim001" });
    var duplicate = false;
    try { options.Validate(root); } catch (ArgumentException) { duplicate = true; }
    Check(duplicate, "duplicate machine identifiers rejected case-insensitively");
    Console.WriteLine("PASS Simulator end-to-end regression suite");
}
finally { Directory.Delete(root, true); }
