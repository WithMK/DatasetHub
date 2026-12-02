using System.Text.Json;
using DatasetHub.Simulator;

try
{
    string? config = null;
    int? cycles = null;
    var fast = false;
    for (var i = 0; i < args.Length; i++)
        switch (args[i])
        {
            case "--config" when i + 1 < args.Length: config = args[++i]; break;
            case "--cycles" when i + 1 < args.Length: cycles = int.Parse(args[++i]); break;
            case "--fast": fast = true; break;
            case "--help": Console.WriteLine("DatasetHub.Simulator [--config file.json] [--cycles N (0=continuous)] [--fast]"); return 0;
            default: throw new ArgumentException("Unknown or incomplete argument: " + args[i]);
        }
    if (config is null)
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "config", "simulator.example.json");
            if (File.Exists(candidate)) { config = candidate; break; }
        }
    if (config is null) throw new FileNotFoundException("Use --config to select simulator.example.json.");
    config = Path.GetFullPath(config);
    var options = JsonSerializer.Deserialize<SimulatorOptions>(await File.ReadAllTextAsync(config), new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    }) ?? throw new InvalidDataException("Empty settings.");
    if (fast) { options.CycleSeconds = 6; options.MaxWriteDelayMs = 20; Console.WriteLine("FAST TEST MODE: 6-second nominal cycle; preserve CSI count and Side 1/5 -> 2/3/4 policy (8..20 images)."); }
    if (cycles.HasValue) options.Cycles = cycles.Value;
    options.Validate(Path.GetDirectoryName(config)!);
    if (options.SideImages > 0) Console.WriteLine("Side: four faces; capture 1,5 first; if either is NG, also capture all 2,3,4. Count is automatic: 8..20/product.");
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
    var result = await new Simulation(options).RunAsync(stop.Token);
    Console.WriteLine($"{result.State}: {result.CompletedProducts} products, {result.Files.Count} source files. Validation manifest saved.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine("Simulator failed: " + error.Message);
    return 1;
}
