using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DatasetHub.Simulator;

public sealed record GeneratedFile(string SourcePath, string DestinationRelativePath, long Bytes, string Sha256);
public sealed record SimulationResult(string RunId, string State, int CompletedProducts, string CollectorConfigPath,
    IReadOnlyList<GeneratedFile> Files);

public sealed class Simulation(SimulatorOptions options)
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private const string Header = "DATASETHUB_SIMULATOR_LOG=1";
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
        var lot = "LOT_" + run;
        for (var cycle = 1; options.Cycles == 0 || cycle <= options.Cycles; cycle++)
        {
            token.ThrowIfCancellationRequested();
            var product = $"P_{run}_{cycle:D6}";
            var duration = options.CycleSeconds * (1 + (random.NextDouble() * 2 - 1) * options.TimingJitter);
            var ng = random.NextDouble() < options.NgProbability;
            var clock = Stopwatch.StartNew();
            async Task At(double fraction, string pc, string name, string detail)
            {
                var remaining = TimeSpan.FromSeconds(duration * fraction) - clock.Elapsed;
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining, token);
                var occurred = DateTimeOffset.Now;
                await Task.Delay(random.Next(options.MaxWriteDelayMs + 1), token);
                var relative = Path.Combine(machine.MachineId, pc, "Log", occurred.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                    occurred.ToString("yyyyMMddHH", CultureInfo.InvariantCulture) + "_" + machine.MachineId + ".log");
                var path = Path.Combine(options.OutputRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (!File.Exists(path)) await File.WriteAllTextAsync(path, Header + "\n", new UTF8Encoding(false), token);
                else
                {
                    using var reader = new StreamReader(path);
                    if (await reader.ReadLineAsync(token) != Header) throw new IOException("Refusing to append to a non-simulator log: " + path);
                }
                var line = $"{occurred:yyyy-MM-dd HH:mm:ss.fff zzz}|{machine.MachineId}|{pc}|{options.ProductType}|{lot}|{product}|{name}|{detail}\n";
                await File.AppendAllTextAsync(path, line, new UTF8Encoding(false), token);
                files[path] = relative;
                await Audit(auditRoot, new { occurred, written = DateTimeOffset.Now, machine.MachineId, pc, lot, product, name, detail, path }, token);
            }
            await At(0, machine.ControlPcId, "ProductLoaded", "SIMULATED");
            await At(.08, machine.ControlPcId, "PreheatStart", "");
            await At(.28, machine.ControlPcId, "PreheatEnd", "temperature=" + (175 + random.NextDouble() * 10).ToString("F1", CultureInfo.InvariantCulture));
            await At(.38, machine.InspectionPcId, "CsiCapture", $"count={options.CsiImages}");
            await Images(machine, "CSI", options.CsiImages, lot, product, ng, auditRoot, token);
            await At(.56, machine.ControlPcId, "TrimmingComplete", "");
            await At(.72, machine.InspectionPcId, "SideCapture", $"count={options.SideImages}");
            await Images(machine, "Side", options.SideImages, lot, product, ng, auditRoot, token);
            await At(.82, machine.InspectionPcId, "InspectionResult", ng ? "NG;defect=synthetic-scratch" : "OK");
            await At(1, machine.ControlPcId, "ProductDischarged", ng ? "NG" : "OK");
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
