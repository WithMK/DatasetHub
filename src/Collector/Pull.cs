using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using static Rules;

// Run SMB I/O in a separate process. No worker owns a DB handle or publishes a snapshot.
static class Pull
{
    const string Header = "Datetime\tMachineID\tLogType\tLotID\tRecipe\tProductID\tStatus\tScope\tOperationName\tOperationStatus\tData";
    static (int, int) Parse(string path, string machine, DateOnly day)
    {
        using var reader = new StreamReader(path, new UTF8Encoding(true, true), false);
        int lines = 0, errors = 0, valid = 0;
        while (reader.ReadLine() is { } line)
        {
            Check(++lines <= 100000 && line.Length <= 16384, "LIMIT");
            if (lines == 1 && line == "SEM_LOG_Version=2.0" || lines <= 2 && line == Header) continue;
            Check(!line.StartsWith("SEM_LOG_Version="), "VERSION");
            var f = line.Split('\t', 12);
            if (f.Length != 11) { errors++; continue; }
            Check(f[1] == machine, "MACHINE");
            if (!DateTime.TryParseExact(f[0], Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ||
                f[9] is not ("Start" or "End" or "Event")) { errors++; continue; }
            Check(DateOnly.FromDateTime(at) == day, "DATE");
            valid++;
        }
        Check(valid > 0, "EMPTY");
        return (lines, errors);
    }

    static string[] List(string folder)
    {
        var names = new List<string>();
        foreach (var hour in Directory.EnumerateDirectories(folder))
        {
            Safe(hour);
            foreach (var name in Directory.EnumerateFiles(hour))
            {
                Check(!name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase), "WRITING");
                if (!name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) continue;
                Safe(name);
                names.Add(name);
                Check(names.Count <= 500, "LIMIT");
            }
        }
        return names.Order(StringComparer.Ordinal).ToArray();
    }

    public static void Copy(Config config, Machine machine, Pc pc, string day, string stage)
    {
        Safe(pc.Root);
        var folder = Path.Combine(pc.Root, day);
        Safe(folder);
        var marker = Path.Combine(folder, "closed.json");
        var seal = Read<Closed>(marker, 4096);
        var names = List(folder);
        Check(seal.Revision > 0 && seal.Files > 0 && names.Length == seal.Files, "INCOMPLETE");
        var items = new List<Receipt>();
        var timer = Stopwatch.StartNew();
        long total = 0;
        var buffer = new byte[65536];
        foreach (var name in names)
        {
            var relative = Path.GetRelativePath(folder, name).Replace(Path.DirectorySeparatorChar, '/');
            var key = string.Join('|', machine.Id, pc.Id, day, relative);
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            var dest = Path.Combine(stage, id + ".log");
            var modified = File.GetLastWriteTimeUtc(name);
            using var input = File.Open(name, FileMode.Open, FileAccess.Read, FileShare.Read);
            var size = input.Length;
            Check(size > 0 && size <= 33554432 - total, "LIMIT");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int count;
                while ((count = input.Read(buffer)) > 0)
                {
                    total += count;
                    Check(total <= 33554432, "LIMIT");
                    output.Write(buffer, 0, count);
                    hash.AppendData(buffer, 0, count);
                    var delay = total * 1000 / (config.RateMib * 1048576) - timer.ElapsedMilliseconds;
                    if (delay > 0) Thread.Sleep((int)delay);
                }
                output.Flush(true);
                Check(output.Length == size && input.Length == size && File.GetLastWriteTimeUtc(name) == modified, "CHANGED");
            }
            var digest = Convert.ToHexString(hash.GetHashAndReset());
            Check(Digest(dest) == digest, "HASH");
            var (lines, errors) = Parse(dest, machine.Id, Day(day));
            items.Add(new(new(id, pc.Id, seal.Revision, digest, lines), relative, size, errors));
        }
        Check(List(folder).SequenceEqual(names) && Read<Closed>(marker, 4096) == seal, "CHANGED");
        Save(Path.Combine(stage, "pc-" + pc.Id + ".json"), items);
    }

    public static Receipt[] Run(string configPath, Config config, Machine m, Pc pc, string day, string stage)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Pull).Assembly.Location);
        foreach (var arg in new[] { configPath, "--worker", m.Id, pc.Id, day, Path.GetFileName(stage), config.Fingerprint }) start.ArgumentList.Add(arg);
        using var proc = Process.Start(start)!;
        if (!proc.WaitForExit(config.TimeoutSeconds * 1000))
        {
            try { proc.Kill(true); } catch (InvalidOperationException) { }
            throw new Failure("TIMEOUT");
        }
        if (proc.ExitCode != 0) throw new Failure(proc.StandardOutput.ReadLine() ?? "WORKER");
        return Read<Receipt[]>(Path.Combine(stage, "pc-" + pc.Id + ".json"), 1048576);
    }
}
