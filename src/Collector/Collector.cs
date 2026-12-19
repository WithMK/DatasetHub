using static Rules;

class Collector(Config config, string configPath, Journal journal)
{
    static string Date(DateOnly day) => day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
    public bool Run(DateOnly? from, DateOnly? through)
    {
        var today = DateOnly.FromDateTime(Now);
        var first = from ?? Day(config.FirstDay);
        var last = through ?? today.AddDays(-1);
        Check(first <= last && last < today && first >= Day(config.FirstDay), "DATE_RANGE");
        bool ok = true;
        foreach (var m in config.Machines.Where(m => m.Enabled))
        {
            var done = journal.Completed(m.Id);
            for (var d = first; d <= last; d = d.AddDays(1))
            {
                if (from == null && d < today.AddDays(-config.RecheckDays) && done.Contains(Date(d))) continue;
                var day = Date(d);
                journal.Mark(m.Id, day, "", "RUNNING");
                journal.Status();
                try
                {
                    Collect(m, day);
                    journal.Mark(m.Id, day, "", "OK");
                }
                catch (Exception e)
                {
                    journal.Mark(m.Id, day, "", Error(e));
                    ok = false;
                }
                journal.Status();
            }
        }
        journal.Status();
        return ok;
    }
    void Collect(Machine m, string day)
    {
        var stage = Path.Combine(config.Storage, "staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var files = new List<Receipt>();
        bool failed = false;
        try
        {
            foreach (var pc in m.Pcs)
            {
                journal.Mark(m.Id, day, pc.Id, "RUNNING");
                try
                {
                    var disk = new DriveInfo(Path.GetPathRoot(config.Storage)!);
                    Check(disk.AvailableFreeSpace >= ((long)config.ReserveMib + 32) * 1048576, "DISK");
                    files.AddRange(Pull.Run(configPath, config, m, pc, day, stage));
                    Check(files.Sum(r => r.Bytes) <= 33554432 && files.Count <= 500 && files.Sum(r => r.File.Lines) <= 100000, "LIMIT");
                    journal.Mark(m.Id, day, pc.Id, "OK");
                }
                catch (Exception e)
                {
                    journal.Mark(m.Id, day, pc.Id, Error(e));
                    failed = true;
                }
            }
            Check(!failed, "PENDING");
            Check(files.Select(r => r.File.Sha256).Distinct().Count() == files.Count, "DUPLICATE");
            Publish(m, day, stage, files.OrderBy(r => r.File.FileId, StringComparer.Ordinal).ToArray());
        }
        finally
        {
            // Only this run's private staging folder can be discarded. Published originals are immutable.
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }
    void Publish(Machine m, string day, string stage, Receipt[] files)
    {
        var prefix = m.Id + "." + day + ".";
        var prior = Directory.EnumerateDirectories(config.Exports, prefix + "*").Order(StringComparer.Ordinal).LastOrDefault();
        int revision = 1;
        string? previous = null;
        var entries = files.Select(r => r.File).ToArray();
        var pcs = m.Pcs.Select(p => p.Id).Order(StringComparer.Ordinal).ToArray();
        if (prior != null)
        {
            Safe(prior);
            var manifest = Path.Combine(prior, "snapshot.json");
            var old = Read<Snapshot>(manifest);
            Check(old.Machine == m.Id && old.RequiredPcs.SequenceEqual(pcs) && old.Deployment == m.Deployment &&
                old.AlarmType == m.AlarmType && old.AlarmStatus == m.AlarmStatus && old.ExecutionRule == m.ExecutionRule &&
                old.Synthetic == m.Synthetic, "CONFIG_CHANGED");
            previous = Digest(manifest);
            var recovered = new List<Receipt>();
            foreach (var pc in pcs)
            {
                var before = old.Files.Where(f => f.Pc == pc).ToArray();
                var after = entries.Where(f => f.Pc == pc).ToArray();
                Check(after[0].Revision > before[0].Revision || before.SequenceEqual(after), "CONFLICT");
                recovered.AddRange(Read<Receipt[]>(Path.Combine(prior, "pc-" + pc + ".json"), 1048576));
            }
            Check(recovered.Select(r => r.File).OrderBy(f => f.FileId, StringComparer.Ordinal).SequenceEqual(old.Files), "RECEIPT");
            foreach (var f in old.Files)
            {
                Check(System.Text.RegularExpressions.Regex.IsMatch(f.FileId, @"\A[A-F0-9]{64}\z"), "RECEIPT");
                Check(Digest(Path.Combine(prior, f.FileId + ".log")) == f.Sha256, "ARCHIVE_HASH");
            }
            // Reconcile a rename that succeeded just before an interrupted SQLite transaction.
            journal.Record(old, day, previous, recovered.ToArray());
            if (old.Files.SequenceEqual(entries)) return;
            revision = checked(old.Revision + 1);
        }
        var start = Day(day).ToDateTime(TimeOnly.MinValue);
        var end = Stamp(start.AddDays(1));
        var snapshot = new Snapshot(1, m.Id, revision, "Asia/Seoul", Stamp(start), end, Stamp(Now), end, [], pcs, true,
            m.Deployment, m.AlarmType, m.AlarmStatus, m.ExecutionRule, entries, [], m.Synthetic, previous);
        var path = Path.Combine(stage, "snapshot.json");
        Save(path, snapshot);
        Check(new FileInfo(path).Length <= 262144, "LIMIT");
        var id = Digest(path);
        var final = Path.Combine(config.Exports, prefix + revision.ToString("D9"));
        Directory.Move(stage, final);
        journal.Record(snapshot, day, id, files);
    }
}
