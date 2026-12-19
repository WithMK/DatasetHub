using static Rules;
try
{
    Check(args.Length >= 2, "USAGE");
    var path = Path.GetFullPath(args[0]);
    var config = Read<Config>(path);
    config.Validate();
    if (args is [_, "--worker", var machine, var pc, var day, var job, var fingerprint])
    {
        Check(config.Fingerprint == fingerprint, "CONFIG_CHANGED");
        var m = config.Machines.Single(x => x.Enabled && x.Id == machine);
        Check(Guid.TryParseExact(job, "N", out _), "JOB");
        Day(day);
        Pull.Copy(config, m, m.Pcs.Single(x => x.Id == pc), day, Path.Combine(config.Storage, "staging", job));
        return 0;
    }
    Check(args is [_, "--daily"] or [_, "--range", _, _] or [_, "--watch", _], "USAGE");
    Check(config.Machines.Any(m => m.Enabled), "DISABLED");
    Directory.CreateDirectory(config.Storage);
    Safe(config.Storage);
    bool RunOnce()
    {
        using var lease = new FileStream(Path.Combine(config.Storage, "collector.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        foreach (var dir in new[] { config.Exports, Path.Combine(config.Storage, "staging") })
        {
            Directory.CreateDirectory(dir);
            Safe(dir);
        }
        using var journal = new Journal(config);
        var collector = new Collector(config, path, journal);
        return args.Length != 4 ? collector.Run(null, null) : collector.Run(Day(args[2]), Day(args[3]));
    }
    if (args[1] != "--watch") return RunOnce() ? 0 : 2;
    var at = TimeOnly.ParseExact(args[2], "HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    while (true)
    {
        try { RunOnce(); }
        catch (Exception e) { Console.WriteLine(Error(e)); }
        var next = Now.Date + at.ToTimeSpan();
        if (next <= Now) next = next.AddDays(1);
        Console.WriteLine("NEXT " + Stamp(next));
        while (Now < next) Thread.Sleep(1000);
    }
}
catch (Exception e)
{
    Console.WriteLine(Error(e));
    return 1;
}
