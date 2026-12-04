using System.Globalization;
using System.IO;
using System.Text.Json;
using DatasetHub.Core;
using Microsoft.Data.Sqlite;
namespace DatasetHub.Infrastructure;
public sealed class CollectionMonitoringService(IActiveCollectorConfiguration activeConfiguration, ICollectionScheduleState schedules, IConnectionStatusStore connections) : ICollectionMonitoringService
{
    private CollectorOptions Options(string path)
    {
        var options = activeConfiguration.Read<CollectorOptions>();
        options.Validate(Path.GetDirectoryName(Path.GetFullPath(path))!); return options;
    }
    private static SqliteConnection? Open(string path)
    {
        if (!File.Exists(path)) return null;
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 3 }.ToString());
        db.Open(); return db;
    }
    private static bool HasTable(SqliteConnection db, string name)
    {
        using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name"; cmd.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }
    private static DateTime Date(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static bool WriterActive(string databasePath)
    {
        var path = databasePath + ".collector.lock";
        if (!File.Exists(path)) return false;
        try { using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
    private static (CollectionMetrics Log, CollectionMetrics Image) Metrics(string? json)
    {
        var s = json == null ? null : JsonSerializer.Deserialize<SourceScanStatus>(json);
        return s == null ? (new(), new()) :
            (new(s.Files, s.Updated, s.Unchanged, s.Failed - s.ImageFailed, s.LogDeferred, s.LogBytes),
             new(s.ImageFiles, s.ImagesCopied, s.ImagesSkipped, s.ImageFailed, s.ImagesDeferred, s.ImageBytes));
    }
    public Task<MonitoringSnapshot> ReadAsync(string configurationPath, TimeSpan delayGrace, bool includeEvents = false) => Task.Run(() =>
    {
        if (delayGrace < TimeSpan.Zero) throw new ArgumentException("지연 유예 시간은 0 이상이어야 합니다.");
        var options = Options(configurationPath);
        using var db = Open(options.DatabasePath);
        var sources = new List<SourceCollectionState>(); DateTime? lastFull = null;
        var hasRuns = db != null && HasTable(db, "SourceCollectionRuns");
        var active = hasRuns && WriterActive(options.DatabasePath);
        if (hasRuns)
        {
            using var cmd = db!.CreateCommand(); cmd.CommandText = "SELECT MAX(StartedUtc) FROM CollectionRuns WHERE Scope='All'";
            if (cmd.ExecuteScalar() is string text) lastFull = Date(text);
        }
        foreach (var machine in options.Equipments)
        foreach (var pc in machine.Pcs)
        {
            DateTime? attempt = null, success = null; var outcome = ""; var metrics = (Log: new CollectionMetrics(), Image: new CollectionMetrics());
            var error = "";
            if (hasRuns)
            {
                using var cmd = db!.CreateCommand();
                cmd.CommandText = "SELECT s.StartedUtc,s.Outcome,s.StatsJson,CASE WHEN s.Outcome IN ('Failed','Cancelled','Interrupted') THEN r.Error ELSE NULL END FROM SourceCollectionRuns s JOIN CollectionRuns r ON r.Id=s.RunId WHERE s.MachineId=$m COLLATE NOCASE AND s.PcId=$p COLLATE NOCASE ORDER BY s.StartedUtc DESC LIMIT 1";
                Key(cmd, machine.MachineId, pc.PcId);
                using (var reader = cmd.ExecuteReader()) if (reader.Read()) { attempt = Date(reader.GetString(0)); outcome = reader.GetString(1); metrics = Metrics(reader.IsDBNull(2) ? null : reader.GetString(2)); error = reader.IsDBNull(3) ? "" : reader.GetString(3); }
                cmd.CommandText = "SELECT CompletedUtc FROM SourceCollectionRuns WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE AND Outcome='Success' AND CompletedUtc IS NOT NULL ORDER BY CompletedUtc DESC LIMIT 1";
                if (cmd.ExecuteScalar() is string text) success = Date(text);
            }
            if (db != null && HasTable(db, "ScanErrors"))
            {
                using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT Error FROM ScanErrors WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE ORDER BY UpdatedUtc DESC,Id DESC LIMIT 1";
                Key(cmd, machine.MachineId, pc.PcId); var scanError = cmd.ExecuteScalar() as string; if (error.Length == 0) error = scanError ?? "";
            }
            var state = !machine.Enabled ? "비활성" : attempt == null ? "이력 없음" : outcome switch
            { "Running" => active ? "수집 중" : "중단", "Success" => "정상", "Failed" => "실패", _ => "중단" };
            var schedule = schedules.Get(options.DatabasePath);
            if (machine.Enabled && attempt != null && state == "정상" && schedule != null && DateTime.UtcNow > schedule.DueUtc + delayGrace &&
                (success == null || success < schedule.DueUtc)) state = "지연";
            var target = string.IsNullOrWhiteSpace(pc.SourceRoot) ? "Image" : string.IsNullOrWhiteSpace(pc.ImageSourceRoot) ? "Log" : "Log+Image";
            var row = Enrich(db, new SourceCollectionState(machine.MachineId, pc.PcId, target, state, attempt, success, metrics.Log, metrics.Image, error)
            {
                LogFolder = pc.SourceRoot,
                ImageFolder = pc.ImageSourceRoot
            }, schedule);
            row = row with { CollectionState = row.State };
            var connection = connections.Get(configurationPath, machine.MachineId, pc.PcId, pc.SourceRoot, pc.ImageSourceRoot);
            if (connection != null)
            {
                row = row with
                {
                    Connection = connection.State switch { ConnectionCheckState.Connected => "접근 가능", ConnectionCheckState.Failed => "접근 실패", _ => "확인 중" },
                    ConnectionMessage = connection.Message,
                    ConnectionCheckedUtc = connection.CheckedUtc,
                    ConnectionCheckedAt = connection.CheckedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                    LastConnectionSuccess = connection.LastSuccessUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? row.LastConnectionSuccess,
                    LastConnectionFailure = connection.LastFailureUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? row.LastConnectionFailure
                };
                if (machine.Enabled && connection.State != ConnectionCheckState.Connected &&
                    (connection.State == ConnectionCheckState.Failed || row.Health != "Error"))
                    row = row with { State = connection.State == ConnectionCheckState.Failed ? "연결 실패" : "연결 확인 중", Health = connection.State == ConnectionCheckState.Failed ? "Error" : "Warning",
                        LastError = connection.State == ConnectionCheckState.Failed ? connection.Message : row.LastError };
            }
            if (machine.Enabled && row.Health == "Error" && row.State != "연결 실패")
                row = row with { State = "실패" };
            if (!machine.Enabled) row = row with { Health = "Idle" };
            sources.Add(row);
        }
        return new MonitoringSnapshot(options.Equipments.Count, sources.Count, lastFull, sources)
        {
            Events = includeEvents && db != null ? RecentEvents(db) : []
        };
    });
    private static IReadOnlyList<MonitoringEvent> RecentEvents(SqliteConnection db)
    {
        var queries = new List<string>();
        if (HasTable(db, "ScanErrors"))
            queries.Add("SELECT 'scan-'||Id AS EventId,MachineId,PcId,UpdatedUtc AS At,'failure' AS Type,Error AS Message FROM ScanErrors");
        if (HasTable(db, "ReliabilityIncidents"))
        {
            queries.Add("SELECT 'incident-'||Id AS EventId,MachineId,PcId,LastUtc AS At,'failure' AS Type,Kind||' · '||Message AS Message FROM ReliabilityIncidents");
            queries.Add("SELECT 'resolved-'||Id AS EventId,MachineId,PcId,RecoveredUtc AS At,'recovered' AS Type,Kind||' · 복구 완료' AS Message FROM ReliabilityIncidents WHERE RecoveredUtc IS NOT NULL");
        }
        if (queries.Count == 0) return [];
        using var command = db.CreateCommand();
        command.CommandText = string.Join(" UNION ALL ", queries) + " ORDER BY At DESC, EventId DESC LIMIT 100";
        using var reader = command.ExecuteReader();
        var events = new List<MonitoringEvent>();
        while (reader.Read())
            events.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), Date(reader.GetString(3)), reader.GetString(4), reader.GetString(5)));
        return events;
    }
    private static SourceCollectionState Enrich(SqliteConnection? db,SourceCollectionState row,ScheduleState? schedule)
    {
        row = row with { Health = row.State switch { "정상"=>"Success", "수집 중"=>"Running", "실패"=>"Error", "지연" or "중단"=>"Warning", _=>"Idle" }, NextScheduled = schedule?.DueUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "수동/중지" };
        if(db==null)return row;
        try
        {
            using var c=db.CreateCommand();Key(c,row.MachineId,row.PcId);
            if(HasTable(db,"SourceCollectionRuns"))
            {
                c.CommandText = "SELECT Outcome,StartedUtc,CompletedUtc,StatsJson FROM SourceCollectionRuns WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE ORDER BY StartedUtc DESC";
                using (var reader = c.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        var completed = reader.IsDBNull(2) ? DateTime.UtcNow : Date(reader.GetString(2));
                        var duration = completed - Date(reader.GetString(1));
                        var freshness = reader.IsDBNull(3) ? "" : JsonSerializer.Deserialize<SourceScanStatus>(reader.GetString(3))?.LatestWriteUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "로그 없음/미관측";
                        var failures = 0;
                        while (reader.GetString(0) == "Failed")
                        {
                            failures++;
                            if (!reader.Read()) break;
                        }
                        row = row with { ConsecutiveFailures = failures, Duration = duration.ToString(@"dd\.hh\:mm\:ss"), Freshness = freshness };
                    }
                }
                c.CommandText = "SELECT COALESCE(CompletedUtc,StartedUtc) FROM SourceCollectionRuns WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE AND Outcome='Failed' ORDER BY StartedUtc DESC LIMIT 1";
                if (c.ExecuteScalar() is string lastFailure)
                    row = row with { LastFailure = Date(lastFailure).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") };
            }
            if(HasTable(db,"SourceHealth"))
            {
                c.CommandText="SELECT Connection,LastConnectionSuccessUtc,LastConnectionFailureUtc FROM SourceHealth WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE";
                using var reader=c.ExecuteReader();if(reader.Read())row=row with { Connection=reader.GetString(0),LastConnectionSuccess=reader.IsDBNull(1)?"":Date(reader.GetString(1)).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),LastConnectionFailure=reader.IsDBNull(2)?"":Date(reader.GetString(2)).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") };
            }
            if(HasTable(db,"ReliabilityState"))
            {
                c.CommandText="SELECT Value FROM ReliabilityState WHERE Key='Recovery'";row=row with { Recovery=c.ExecuteScalar() as string??"" };
                c.CommandText="SELECT Kind||': '||Message||' · 최초 '||FirstUtc||' · 최근 '||LastUtc||' · 누적 '||Attempts FROM ReliabilityIncidents WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE AND RecoveredUtc IS NULL ORDER BY LastUtc DESC LIMIT 1";
                if(c.ExecuteScalar() is string incident)row=row with { Incident=incident,Health="Error" };
                // A timed-out source can still own its writer lock: never call that healthy Running.
                if(row.Recovery.Contains("시간 초과") && row.State=="수집 중")row=row with { Health="Error",Incident="작업 종료 대기 · 동일 작업 재실행 금지" };
            }
        }
        catch(Exception error){System.Diagnostics.Trace.WriteLine(error);row=row with { Incident="추가 장애 정보 조회 실패: "+error.Message };}
        return row;
    }
    private static void Key(SqliteCommand cmd, string machine, string pc) { cmd.Parameters.AddWithValue("$m", machine); cmd.Parameters.AddWithValue("$p", pc); }
    public Task<IReadOnlyList<CollectionRunEntry>> RunsAsync(string configurationPath, string machine, string pc) => Task.Run<IReadOnlyList<CollectionRunEntry>>(() =>
    {
        var databasePath = Options(configurationPath).DatabasePath;
        using var db = Open(databasePath); var rows = new List<CollectionRunEntry>();
        var active = WriterActive(databasePath);
        if (db == null || !HasTable(db, "SourceCollectionRuns")) return rows;
        using var cmd = db.CreateCommand(); Key(cmd, machine, pc);
        cmd.CommandText = "SELECT s.RunId,s.StartedUtc,s.CompletedUtc,s.Outcome,s.StatsJson,CASE WHEN s.Outcome IN ('Failed','Cancelled','Interrupted') THEN r.Error ELSE NULL END FROM SourceCollectionRuns s JOIN CollectionRuns r ON r.Id=s.RunId WHERE s.MachineId=$m COLLATE NOCASE AND s.PcId=$p COLLATE NOCASE ORDER BY s.StartedUtc DESC LIMIT 200";
        using var reader = cmd.ExecuteReader(); while (reader.Read())
        {
            var metrics = Metrics(reader.IsDBNull(4) ? null : reader.GetString(4));
            rows.Add(new(reader.GetString(0), machine, pc, Date(reader.GetString(1)), reader.IsDBNull(2) ? null : Date(reader.GetString(2)), reader.GetString(3) == "Running" && !active ? "Interrupted" : reader.GetString(3), metrics.Log, metrics.Image, reader.IsDBNull(5) ? "" : reader.GetString(5)));
        }
        return rows;
    });
    public Task<IReadOnlyList<CollectionErrorEntry>> ErrorsAsync(string configurationPath, string machine, string pc) => Task.Run<IReadOnlyList<CollectionErrorEntry>>(() =>
    {
        using var db = Open(Options(configurationPath).DatabasePath); var rows = new List<CollectionErrorEntry>();
        if (db == null || !HasTable(db, "ScanErrors")) return rows;
        using var cmd = db.CreateCommand(); Key(cmd, machine, pc);
        var modern = HasTable(db, "CollectionRuns");
        cmd.CommandText = "SELECT UpdatedUtc,Path,Error," + (modern ? "Operation,RunId" : "NULL,NULL") + " FROM ScanErrors WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE ORDER BY UpdatedUtc DESC,Id DESC LIMIT 200";
        using var reader = cmd.ExecuteReader(); while (reader.Read()) rows.Add(new(Date(reader.GetString(0)), machine, pc, reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? "기존 이력" : reader.GetString(3), reader.IsDBNull(4) ? "" : reader.GetString(4)));
        reader.Close();
        if(HasTable(db,"ReliabilityIncidents"))
        {
            cmd.CommandText="SELECT LastUtc,Kind,Message,FirstUtc,Attempts,RecoveredUtc FROM ReliabilityIncidents WHERE MachineId=$m COLLATE NOCASE AND PcId=$p COLLATE NOCASE ORDER BY LastUtc DESC LIMIT 200";
            using var incidents=cmd.ExecuteReader();while(incidents.Read())rows.Add(new(Date(incidents.GetString(0)),machine,pc,"",$"{incidents.GetString(2)} · 최초 {incidents.GetString(3)} · 누적 {incidents.GetInt32(4)} · 복구 {(incidents.IsDBNull(5)?"미완료":incidents.GetString(5))}",incidents.GetString(1),""));
        }
        return rows.OrderByDescending(x=>x.OccurredUtc).Take(200).ToList();
    });
    public Task RetryAsync(string configurationPath, string machine, string? pc, DateOnly from, DateOnly to, CancellationToken token) => Task.Run(async () =>
    {
        var options = Options(configurationPath);
        options.Equipments = options.Equipments.Where(x => x.Enabled && x.MachineId.Equals(machine, StringComparison.OrdinalIgnoreCase)).ToList();
        if (options.Equipments.Count != 1) throw new ArgumentException("활성 설비를 선택하세요.");
        if (pc != null) options.Equipments[0].Pcs = options.Equipments[0].Pcs.Where(x => x.PcId.Equals(pc, StringComparison.OrdinalIgnoreCase)).ToList();
        if (options.Equipments[0].Pcs.Count == 0) throw new ArgumentException("수집할 PC가 없습니다.");
        await new ReliableCollector(options, scope: pc == null ? "Machine" : "PC").RunAsync(from, to, token);
    }, token);
}
