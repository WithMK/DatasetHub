using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace DatasetHub.Simulator;

public sealed record GeneratedFile(string SourcePath, string DestinationRelativePath, long Bytes, string Sha256);
public sealed record SimulationResult(string RunId, string State, int CompletedProducts, string CollectorConfigPath,
    IReadOnlyList<GeneratedFile> Files);

public sealed class Simulation(SimulatorOptions options)
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly SemaphoreSlim auditGate = new(1, 1);
    private readonly ConcurrentDictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private int completed;

    public async Task<SimulationResult> RunAsync(CancellationToken cancellationToken = default)
    {
        options.Validate(Environment.CurrentDirectory);
        Directory.CreateDirectory(options.OutputRoot);
        using var runLock = new FileStream(Path.Combine(options.OutputRoot, ".simulator.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var marker = Path.Combine(options.OutputRoot, ".datasethub-simulator");
        if (!File.Exists(marker))
        {
            if (Directory.EnumerateFileSystemEntries(options.OutputRoot).Any(p => Path.GetFileName(p) != ".simulator.lock"))
                throw new IOException("Output folder is not empty and is not owned by this simulator. Choose a new folder.");
            await File.WriteAllTextAsync(marker, "DatasetHub simulator data only; never use a production source folder.\n");
        }
        var run = DateTimeOffset.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..8];
        var auditRoot = Path.Combine(options.OutputRoot, "_validation", run);
        Directory.CreateDirectory(auditRoot);
        await File.WriteAllTextAsync(Path.Combine(auditRoot, "settings.json"), JsonSerializer.Serialize(options, Json));
        var collectorConfig = Path.Combine(auditRoot, "collector.json");
        var parent = Path.GetDirectoryName(options.OutputRoot)!;
        var config = new
        {
            destinationRoot = Path.Combine(parent, Path.GetFileName(options.OutputRoot) + "-collected"),
            databasePath = Path.Combine(parent, Path.GetFileName(options.OutputRoot) + "-history.db"),
            imageStableSeconds = 1,
            equipments = options.Machines.Select(m => new
            {
                machineId = m.MachineId, enabled = true,
                pcs = new object[] {
                    new { pcId = m.ControlPcId, sourceRoot = Source(m, m.ControlPcId, "Log") },
                    new { pcId = m.InspectionPcId, sourceRoot = Source(m, m.InspectionPcId, "Log"), imageSourceRoot = Source(m, m.InspectionPcId, "Image") }
                }
            })
        };
        foreach (var m in options.Machines)
            foreach (var pair in new[] { (m.ControlPcId, "Log"), (m.InspectionPcId, "Log"), (m.InspectionPcId, "Image") })
                Directory.CreateDirectory(Source(m, pair.Item1, pair.Item2));
        await File.WriteAllTextAsync(collectorConfig, JsonSerializer.Serialize(config, Json));
        Console.WriteLine($"SIMULATED DATA | run={run}\nSource: {options.OutputRoot}\nHub config: {collectorConfig}\nCtrl+C to stop safely.");
        var state = "Completed";
        using var workers = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        SimulationResult? result = null;
        var sequence = new ProductSequence(options.OutputRoot);
        try
        {
            await Task.WhenAll(options.Machines.Select(async (m, index) =>
            {
                try { await GenerateMachine(m, index, auditRoot, sequence, workers.Token); }
                catch { await workers.CancelAsync(); throw; }
            }));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { state = "Cancelled"; }
        catch
        {
            state = "Failed";
            throw;
        }
        finally
        {
            var inventory = new List<GeneratedFile>();
            foreach (var (path, relative) in files.OrderBy(p => p.Key))
            {
                using var stream = File.OpenRead(path);
                inventory.Add(new(path, relative, stream.Length, Convert.ToHexString(SHA256.HashData(stream))));
            }
            result = new SimulationResult(run, state, completed, collectorConfig, inventory);
            await File.WriteAllTextAsync(Path.Combine(auditRoot, "manifest.json"), JsonSerializer.Serialize(result, Json));
        }
        return result!;
    }

    private string Source(SimulatedMachine m, string pc, string kind) => Path.Combine(options.OutputRoot, m.MachineId, pc, kind);

    private async Task GenerateMachine(SimulatedMachine machine, int index, string auditRoot, ProductSequence sequence, CancellationToken token)
    {
        var random = new Random(unchecked(options.Seed + index * 7919));
        for (var cycle = 1; options.Cycles == 0 || cycle <= options.Cycles; cycle++)
        {
            token.ThrowIfCancellationRequested();
            var product = await sequence.NextAsync(token);
            var lot = "L" + DateTimeOffset.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var duration = options.CycleSeconds * (1 + (random.NextDouble() * 2 - 1) * options.TimingJitter);
            var ng = random.NextDouble() < options.NgProbability;
            var clock = Stopwatch.StartNew();
            var starts = new Dictionary<(string Pc, string Operation), DateTimeOffset>();
            async Task At(double fraction, string pc, string scope, string name, string status, string detail = "")
            {
                var remaining = TimeSpan.FromSeconds(duration * fraction) - clock.Elapsed;
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining, token);
                var occurred = DateTimeOffset.Now;
                if (status == "Start") starts[(pc, name)] = occurred;
                else if (status == "End" && starts.TryGetValue((pc, name), out var start))
                    detail = $"DurationMs={(long)(occurred - start).TotalMilliseconds}" + (detail.Length > 0 ? ";" + detail : "");
                await Task.Delay(random.Next(options.MaxWriteDelayMs + 1), token);
                var relative = StandardLog.RelativePath(machine.MachineId, pc, occurred);
                var path = Path.Combine(options.OutputRoot, relative);
                await StandardLog.AppendAsync(path, occurred, machine.MachineId, options.LogType, lot, options.Recipe,
                    product, scope, name, status, detail, token);
                files[path] = relative;
                await Audit(auditRoot, new { occurred, written = DateTimeOffset.Now, machine.MachineId, pc, lot, product, name, status, detail, path }, token);
            }
            async Task RecordImage(InspectionMetadata metadata)
            {
                var scope = metadata.InspectionType == "CSI" ? "Table" : "Unloader";
                var detail = $"ImageId={metadata.ImageId};Result={metadata.Result}";
                await At(0, machine.ControlPcId, scope, "Image_ResultReceived", "Event", detail);
                await At(0, machine.InspectionPcId, scope, "Image_Result", "Event", detail);
            }
            await At(0, machine.ControlPcId, "Loader", "Product_Process", "Start");
            await At(0, machine.ControlPcId, "Loader", "Product_InputPick", "Start");
            await At(.05, machine.ControlPcId, "Loader", "Product_InputPick", "End", "Result=OK");
            await At(.08, machine.ControlPcId, "Loader", "PreHeating", "Start");
            await At(.28, machine.ControlPcId, "Loader", "PreHeating", "End", "Result=OK");
            await At(.38, machine.ControlPcId, "Table", "CSI_Inspection", "Start");
            await Images(machine, "CSI", options.CsiImages, lot, product, ng, auditRoot, RecordImage, token);
            await At(.38, machine.ControlPcId, "Table", "CSI_Inspection", "End", "Result=OK");
            await At(.42, machine.ControlPcId, "Table", "Blade_Cutting", "Start");
            await At(.56, machine.ControlPcId, "Table", "Blade_Cutting", "End", "Result=OK");
            await At(.72, machine.ControlPcId, "Unloader", "Side_Inspection", "Start");
            await Images(machine, "Side", options.SideImages, lot, product, ng, auditRoot, RecordImage, token);
            await At(.72, machine.ControlPcId, "Unloader", "Side_Inspection", "End", "Result=OK");
            var verdict = ng ? "FinalJudge=NG" : "FinalJudge=OK";
            await At(.82, machine.InspectionPcId, "Unloader", "Inspection_Judge", "Event", verdict);
            await At(.82, machine.ControlPcId, "Unloader", "Inspection_ResultReceived", "Event", verdict);
            await At(.9, machine.ControlPcId, "Unloader", "Magazine_Store", "Start");
            await At(1, machine.ControlPcId, "Unloader", "Magazine_Store", "End", "Result=OK");
            await At(1, machine.ControlPcId, "Unloader", "Product_Process", "End", verdict);
            Interlocked.Increment(ref completed);
            Console.WriteLine($"{DateTimeOffset.Now:HH:mm:ss} {machine.MachineId} {product} {(ng ? "NG" : "OK")} elapsed={clock.Elapsed.TotalSeconds:F2}s");
        }
    }

    private async Task Images(SimulatedMachine machine, string kind, int count, string lot, string product, bool ng, string auditRoot, Func<InspectionMetadata, Task> recordImage, CancellationToken token)
    {
        for (var i = 1; i <= count; i++)
        {
            token.ThrowIfCancellationRequested();
            var now = DateTimeOffset.Now;
            var imageId = $"{product}_{kind}{i:D2}";
            var relative = Path.Combine(machine.MachineId, machine.InspectionPcId, "Image", now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), kind, options.ProductType,
                imageId + ".bmp");
            var path = Path.Combine(options.OutputRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var partial = path + ".partial";
            try
            {
                await File.WriteAllBytesAsync(partial, TestImage.Create(options.ImageWidth, options.ImageHeight, kind == "CSI", ng && i == 1, i), token);
                token.ThrowIfCancellationRequested();
                File.Move(partial, path, false);
                files[path] = relative;
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
            var bytes = new FileInfo(path).Length;
            using var imageStream = File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(imageStream));
            var isNg = ng && i == 1;
            var metadata = new InspectionMetadata(1, true, machine.MachineId, machine.InspectionPcId, machine.ControlPcId,
                lot, options.Recipe, options.ProductType, product, imageId, kind, i, now,
                isNg ? "NG" : "OK", isNg ? "synthetic-scratch" : "None", Path.GetFileName(path), options.ImageWidth,
                options.ImageHeight, bytes, hash);
            var metadataPath = Path.ChangeExtension(path, ".json");
            var metadataPartial = metadataPath + ".partial";
            try
            {
                await File.WriteAllTextAsync(metadataPartial, JsonSerializer.Serialize(metadata, Json), token);
                token.ThrowIfCancellationRequested();
                File.Move(metadataPartial, metadataPath, false);
                files[metadataPath] = Path.ChangeExtension(relative, ".json");
            }
            finally { if (File.Exists(metadataPartial)) File.Delete(metadataPartial); }
            await recordImage(metadata);
            await Audit(auditRoot, new { occurred = now, machine.MachineId, pc = machine.InspectionPcId, lot, product,
                imageId, kind, position = i, ng = isNg, path, metadataPath }, token);
        }
    }

    private async Task Audit(string root, object entry, CancellationToken token)
    {
        await auditGate.WaitAsync(token);
        try { await File.AppendAllTextAsync(Path.Combine(root, "events.jsonl"), JsonSerializer.Serialize(entry) + "\n", token); }
        finally { auditGate.Release(); }
    }
}
