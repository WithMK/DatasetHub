using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DatasetHub;
using DatasetHub.Simulator;

var root = Path.Combine(Path.GetTempPath(), "DatasetHub-Simulator-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
try
{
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
    Check(images.Length == 12 && !Directory.Exists(Path.Combine(options.OutputRoot, "TRIM001", "CTRL", "Image")),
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
    Check(lines.Count(l => l.StartsWith("DATASETHUB_SIMULATOR_LOG=")) == logs.Length &&
        lines.Count(l => l.Contains("|ProductDischarged|NG")) == 4, "hourly append header once and NG result linked to products");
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
    var first = await new Collector(collectorOptions).RunAllAsync();
    var second = await new Collector(collectorOptions).RunAllAsync();
    Check(first.Failed == 0 && first.ImageFailed == 0 && first.ImagesDeferred == 12 && second.ImagesCopied == 12,
        "generated settings and data work with unchanged Collector stability policy");
    foreach (var file in result.Files)
    {
        var mirror = Path.Combine(collectorOptions.DataRoot, file.DestinationRelativePath);
        using var stream = File.OpenRead(mirror);
        Check(Convert.ToHexString(SHA256.HashData(stream)) == file.Sha256, "collected source matches manifest SHA-256");
    }
    var third = await new Collector(collectorOptions).RunAllAsync();
    Check(third.Collected == 0 && third.ImagesCopied == 0 && third.ImagesSkipped == 12 && third.Failed == 0,
        "repeat collection skips identical logs and images");
    options.Cycles = 1;
    var restarted = await new Simulation(options).RunAsync();
    Check(restarted.RunId != result.RunId && restarted.Files.Where(f => f.SourcePath.EndsWith(".bmp")).All(f => !images.Any(old => old.SourcePath == f.SourcePath)),
        "restart uses unique run/product names without overwriting prior images");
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
