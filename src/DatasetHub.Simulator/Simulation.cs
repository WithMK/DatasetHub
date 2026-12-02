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
        try
        {
            await Task.WhenAll(options.Machines.Select(async (m, index) =>
            {
                try { await GenerateMachine(m, index, run, auditRoot, workers.Token); }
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

    private async Task GenerateMachine(SimulatedMachine machine, int index, string run, string auditRoot, CancellationToken token)
    {
        var random = new Random(unchecked(options.Seed + index * 7919));
        var lot = "LOT_" + machine.MachineId + "_" + run;
        for (var cycle = 1; options.Cycles == 0 || cycle <= options.Cycles; cycle++)
        {
            token.ThrowIfCancellationRequested();
            var product = $"P_{machine.MachineId}_{run}_{cycle:D6}";
            var duration = options.CycleSeconds * (1 + (random.NextDouble() * 2 - 1) * options.TimingJitter);
            var ng = random.NextDouble() < options.NgProbability;
            var clock = Stopwatch.StartNew();
            var starts = new Dictionary<(string Pc, string Operation), (string Id, DateTimeOffset Time)>();
            async Task At(double fraction, string pc, string scope, string name, string status, string detail = "")
            {
                var remaining = TimeSpan.FromSeconds(duration * fraction) - clock.Elapsed;
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining, token);
                var occurred = DateTimeOffset.Now;
                if (status == "Start")
                {
                    var id = $"{product}_{name}";
                    starts[(pc, name)] = (id, occurred);
                    detail = $"ExecId={id};" + detail;
                }
                else if (status == "End" && starts.TryGetValue((pc, name), out var start))
                    detail = $"ExecId={start.Id};DurationMs={(long)(occurred - start.Time).TotalMilliseconds};" + detail;
                detail = "Simulated=true;" + detail.TrimEnd(';');
                await Task.Delay(random.Next(options.MaxWriteDelayMs + 1), token);
                var relative = StandardLog.RelativePath(machine.MachineId, pc, occurred);
                var path = Path.Combine(options.OutputRoot, relative);
                await StandardLog.AppendAsync(path, occurred, machine.MachineId, options.LogType, lot, options.Recipe,
                    product, scope, name, status, detail, token);
                files[path] = relative;
                await Audit(auditRoot, new { occurred, written = DateTimeOffset.Now, machine.MachineId, pc, lot, product, name, status, detail, path }, token);
            }
            await At(0, machine.ControlPcId, "Loader", "Product_Process", "Start", "InputForm=FullBar");
            await At(0, machine.ControlPcId, "Loader", "Product_InputPick", "Start");
            await At(.05, machine.ControlPcId, "Loader", "Product_InputPick", "End", "Result=OK");
            await At(.08, machine.ControlPcId, "Loader", "PreHeating", "Start", "SetTemp_C=180.0");
            await At(.28, machine.ControlPcId, "Loader", "PreHeating", "End",
                "Result=OK;ActualTemp_C=" + (175 + random.NextDouble() * 10).ToString("F1", CultureInfo.InvariantCulture));
            await At(.38, machine.InspectionPcId, "Table", "CSI_Inspection", "Start", $"ExpectedPoints={options.CsiImages}");
            await Images(machine, "CSI", options.CsiImages, lot, product, ng, auditRoot, token);
            await At(.38, machine.InspectionPcId, "Table", "CSI_Inspection", "End", $"Result=OK;CompletedPoints={options.CsiImages}");
            await At(.42, machine.ControlPcId, "Table", "Blade_Cutting", "Start");
            await At(.56, machine.ControlPcId, "Table", "Blade_Cutting", "End", "Result=OK");
            await At(.72, machine.InspectionPcId, "Unloader", "Side_Inspection", "Start", $"ExpectedPoints={options.SideImages}");
            await Images(machine, "Side", options.SideImages, lot, product, ng, auditRoot, token);
            await At(.72, machine.InspectionPcId, "Unloader", "Side_Inspection", "End", $"Result=OK;CompletedPoints={options.SideImages}");
            var verdict = ng ? "FinalJudge=NG;DefectType=synthetic-scratch" : "FinalJudge=OK;DefectType=None";
            await At(.82, machine.InspectionPcId, "Unloader", "Inspection_Judge", "Event", verdict);
            await At(.82, machine.ControlPcId, "Unloader", "Inspection_ResultReceived", "Event", verdict);
            await At(.9, machine.ControlPcId, "Unloader", "Magazine_Store", "Start");
            await At(1, machine.ControlPcId, "Unloader", "Magazine_Store", "End", "Result=OK;" + verdict);
            await At(1, machine.ControlPcId, "Unloader", "Product_Process", "End", "Result=OK;" + verdict);
            Interlocked.Increment(ref completed);
            Console.WriteLine($"{DateTimeOffset.Now:HH:mm:ss} {machine.MachineId} {product} {(ng ? "NG" : "OK")} elapsed={clock.Elapsed.TotalSeconds:F2}s");
        }
    }

    private async Task Images(SimulatedMachine machine, string kind, int count, string lot, string product, bool ng, string auditRoot, CancellationToken token)
    {
        for (var i = 1; i <= count; i++)
        {
            token.ThrowIfCancellationRequested();
            var now = DateTimeOffset.Now;
            var relative = Path.Combine(machine.MachineId, machine.InspectionPcId, "Image", now.ToString("yyyyMMdd", CultureInfo.InvariantCulture), kind, options.ProductType,
                $"{now:yyyyMMddHHmmssfff}_{kind}_{lot}_{product}_{i:D2}.bmp");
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
            await Audit(auditRoot, new { occurred = now, machine.MachineId, pc = machine.InspectionPcId, lot, product, kind, position = i, ng = ng && i == 1, path }, token);
        }
    }

    private async Task Audit(string root, object entry, CancellationToken token)
    {
        await auditGate.WaitAsync(token);
        try { await File.AppendAllTextAsync(Path.Combine(root, "events.jsonl"), JsonSerializer.Serialize(entry) + "\n", token); }
        finally { auditGate.Release(); }
    }
}
