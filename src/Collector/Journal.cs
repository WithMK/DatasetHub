using Microsoft.Data.Sqlite;
using static Rules;

record Progress(string Machine, string Day, string Pc, string State, string CheckedAt, int Attempts);
sealed class Journal : IDisposable
{
    readonly SqliteConnection db;
    readonly Config config;
    public Journal(Config cfg)
    {
        config = cfg;
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(cfg.Storage, "state.db") }.ToString());
        db.Open();
        Write("""
        CREATE TABLE IF NOT EXISTS jobs(machine TEXT,day TEXT,pc TEXT,state TEXT,checked_at TEXT,attempts INTEGER,PRIMARY KEY(machine,day,pc));
        CREATE TABLE IF NOT EXISTS files(machine TEXT,day TEXT,revision INTEGER,pc TEXT,relative TEXT,source_revision INTEGER,
            file_id TEXT,bytes INTEGER,sha256 TEXT,lines INTEGER,errors INTEGER,snapshot TEXT,PRIMARY KEY(machine,day,revision,file_id));
        """);
    }
    void Write(string sql, params object[] values)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("@p" + i, values[i]);
        cmd.ExecuteNonQuery();
    }
    public void Mark(string machine, string day, string pc, string state)
    {
        Write("""
        INSERT INTO jobs VALUES(@p0,@p1,@p2,@p3,@p4,1)
        ON CONFLICT(machine,day,pc) DO UPDATE SET state=excluded.state,checked_at=excluded.checked_at,
        attempts=jobs.attempts+CASE WHEN excluded.state='RUNNING' THEN 1 ELSE 0 END
        """, machine, day, pc, state, Stamp(Now));
        Console.WriteLine($"{machine} {day} {pc} {state}");
    }
    public void Record(Snapshot m, string day, string id, Receipt[] items)
    {
        using var tx = db.BeginTransaction();
        foreach (var r in items)
            Write("INSERT OR IGNORE INTO files VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11)",
                m.Machine, day, m.Revision, r.File.Pc, r.Relative, r.File.Revision, r.File.FileId, r.Bytes, r.File.Sha256, r.File.Lines, r.Errors, id);
        tx.Commit();
    }
    public HashSet<string> Completed(string machine)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT day FROM jobs WHERE machine=$m AND pc='' AND state='OK'";
        cmd.Parameters.AddWithValue("$m", machine);
        using var rows = cmd.ExecuteReader();
        var done = new HashSet<string>();
        while (rows.Read()) done.Add(rows.GetString(0));
        return done;
    }
    public void Status()
    {
        var list = new List<Progress>();
        foreach (var m in config.Machines.Where(m => m.Enabled))
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
            SELECT day,pc,state,checked_at,attempts FROM jobs WHERE machine=$m AND
            (pc='' OR state!='OK') ORDER BY (state='OK'),day DESC,pc DESC LIMIT 20
            """;
            cmd.Parameters.AddWithValue("$m", m.Id);
            using var rows = cmd.ExecuteReader();
            while (rows.Read()) list.Add(new(m.Id, rows.GetString(0), rows.GetString(1), rows.GetString(2), rows.GetString(3), rows.GetInt32(4)));
        }
        Save(Path.Combine(config.Exports, "collector.json"), list);
    }
    public void Dispose() => db.Dispose();
}
