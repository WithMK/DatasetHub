using System.IO;
using System.Text.Json;
using DatasetHub;
using DatasetHub.Core;
using DatasetHub.Infrastructure;
using Microsoft.Data.Sqlite;
internal static class MonitoringTests
{
    private static void Check(bool ok, string text) { if (!ok) throw new Exception(text); Console.WriteLine("PASS " + text); }
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DatasetHub-Monitor-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            var source = Path.Combine(root, "logs"); var images = Path.Combine(root, "images"); var empty = Path.Combine(root, "empty");
            Directory.CreateDirectory(Path.Combine(source, "20261103")); Directory.CreateDirectory(Path.Combine(images, "20261103")); Directory.CreateDirectory(empty);
            var log = Path.Combine(source, "20261103", "test.log"); var image = Path.Combine(images, "20261103", "test.png");
            await File.WriteAllTextAsync(log, "hello"); await File.WriteAllBytesAsync(image, [1,2,3]);
            var options = new CollectorOptions { ArchiveRoot = Path.Combine(root, "archive"), DatabasePath = Path.Combine(root, "history.db"), ImageStableSeconds = 0,
                Equipments = [new Equipment { MachineId = "M1", Enabled = true, Pcs = [new SourcePc { PcId = "DUAL", SourceRoot = source, ImageSourceRoot = images }, new SourcePc { PcId = "EMPTY", SourceRoot = empty }, new SourcePc { PcId = "OFFLINE", SourceRoot = Path.Combine(root,"offline") }] },
                  new Equipment { MachineId = "M2", Enabled = false, Pcs = [new SourcePc { PcId = "DISABLED", SourceRoot = empty }] }] };
            var path = Path.Combine(root, "config.json");
            async Task Save() => await File.WriteAllTextAsync(path, JsonSerializer.Serialize(options));
            await Save(); var schedules = new CollectionScheduleState(); var active = new ActiveCollectorConfiguration(new ConfigurationService());
            active.Path = path; var service = new CollectionMonitoringService(active, schedules, new ConnectionStatusStore());
            var before = await service.ReadAsync(path, TimeSpan.Zero);
            Check(before.Sources[0].LogFolder == source && before.Sources[0].ImageFolder == images && before.Sources[1].ImageFolder == "", "folder buttons use configured log and image sources; unset targets have no folder");
            try { await new DataFolderService(new PathProbeService(new PathReader())).OpenAsync(Path.Combine(root, "not-collected-yet")); throw new Exception("missing folder was opened"); }
            catch (DirectoryNotFoundException) { Check(true, "opening an absent archive folder fails safely without creating it"); }
            var popup = new RecordingDialog();
            var viewModel = new DatasetHub.Modules.CollectionMonitoring.CollectionMonitoringViewModel(service, new ConfigurationService(), active,
                new DataFolderService(new PathProbeService(new PathReader())), popup, new FileLogger(), new EquipmentTests.TestConfirmation(), new Prism.Events.EventAggregator());
            await viewModel.OpenFolderAsync(Path.Combine(root, "not-collected-yet"));
            Check(popup.Message.Contains("not-collected-yet") && popup.Message.Contains("폴더") && viewModel.Status.StartsWith("폴더 열기 실패"), "missing archive folder reports error popup and keeps application running");
            Check(before.EquipmentCount == 2 && before.PcCount == 4 && before.Sources.Count(x => x.State == "이력 없음") == 3 && before.Sources[^1].State == "비활성", "monitor configured sources and no-history/disabled states without database");
            var delayed = new DelayedFolderService();
            var delayedPopup = new RecordingDialog();
            var delayedVm = new DatasetHub.Modules.CollectionMonitoring.CollectionMonitoringViewModel(service, new ConfigurationService(), active,
                delayed, delayedPopup, new FileLogger(), new EquipmentTests.TestConfirmation(), new Prism.Events.EventAggregator());
            var oldRequest = delayedVm.OpenFolderAsync("slow");
            Check(delayedVm.Status.Contains("확인 중") && !delayedVm.OpenFolderCommand.CanExecute("slow"), "pending folder shows progress and disables repeated path requests");
            await delayedVm.OpenFolderAsync("slow");
            await delayedVm.OpenFolderAsync("fast");
            delayed.CompleteFailure(); await oldRequest;
            Check(delayed.SlowStarts == 1 && delayedPopup.Message == "" && delayedVm.Status.Contains("fast"), "healthy folder opens independently; stale failure does not interrupt newer request");
            await delayedVm.OpenFolderAsync("slow");
            Check(delayedPopup.Message.Contains("slow"), "failure for the current request still shows an error popup");
            // Previous schema: no SourceModifiedUtc, no execution tables, one retained error.
            using (var db = new SqliteConnection($"Data Source={options.DatabasePath};Pooling=False"))
            {
                db.Open(); using var cmd = db.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE Files(MachineId TEXT NOT NULL,PcId TEXT NOT NULL,RelativePath TEXT NOT NULL,Status TEXT NOT NULL,Size INTEGER,Sha256 TEXT,Error TEXT,Attempts INTEGER NOT NULL DEFAULT 1,UpdatedUtc TEXT NOT NULL,PRIMARY KEY(MachineId,PcId,RelativePath));
                    INSERT INTO Files VALUES('LEGACY','PC','old.log','Collected',10,NULL,NULL,1,'2026-01-01T00:00:00.0000000Z');
                    INSERT INTO Files VALUES('LEGACY','PC','failed.log','Failed',NULL,NULL,'legacy file failure',1,'2026-01-01T00:00:00.0000000Z');
                    CREATE TABLE ScanErrors(Id INTEGER PRIMARY KEY,MachineId TEXT NOT NULL,PcId TEXT NOT NULL,Path TEXT NOT NULL,Error TEXT NOT NULL,UpdatedUtc TEXT NOT NULL);
                    INSERT INTO ScanErrors VALUES(1,'M1','OFFLINE','old','legacy error','2026-01-01T00:00:00.0000000Z');
                    """; cmd.ExecuteNonQuery();
            }
            Check((await service.ReadAsync(path, TimeSpan.Zero)).Sources[0].State == "이력 없음", "old database readable without fabricated run dates");
            Check((await service.ErrorsAsync(path,"M1","OFFLINE")).Single().Operation == "기존 이력", "legacy scan errors visible before migration");
            await new Collector(options).RunAllAsync();
            Check((await service.ErrorsAsync(path,"LEGACY","PC")).Single().Error == "legacy file failure", "migration preserves previously retained file errors");
            var first = await service.ReadAsync(path, TimeSpan.Zero); var dual = first.Sources[0];
            Check(dual.State == "정상" && dual.LastAttemptUtc != null && dual.LastSuccessUtc != null && dual.Log.Copied == 1 && dual.Log.Bytes == 5 && dual.Image.Deferred == 1, "real attempt timestamps and separate log/image metrics");
            Check(first.Sources[1].State == "정상" && first.Sources[1].Log.Found == 0 && first.Sources[2].State == "실패", "zero-new-file success distinct from source failure");
            Check((await service.ErrorsAsync(path,"M1","OFFLINE")).Count == 2, "migration retains legacy errors and appends run-linked failure");
            await new Collector(options).RunAllAsync();
            var second = await service.ReadAsync(path, TimeSpan.Zero);
            Check(second.Sources[0].Image.Copied == 1 && second.Sources[0].Image.Bytes == 3 && second.Sources[0].Log.Unchanged == 1 && second.Sources[0].Log.Bytes == 0, "image transfer and unchanged log statistics");
            Check(second.Sources[2].ConsecutiveFailures == 2 && second.Sources[0].LastFailure == "", "monitor counts only the current failure streak");
            Directory.CreateDirectory(Path.Combine(root,"offline"));
            await new Collector(options).RunAllAsync();
            var recovered = await service.ReadAsync(path, TimeSpan.Zero);
            Check(recovered.Sources[2].State == "정상" && recovered.Sources[2].LastError.Length > 0 && recovered.Sources[2].ConsecutiveFailures == 0 && recovered.Sources[2].LastFailure.Length > 0, "failure recovery retains historical error but restores normal status");
            var journal = new ReliabilityJournal(options.DatabasePath);
            journal.Fault("M1", "DUAL", "Missing:test", "known pending file missing");
            var unresolved = (await service.ReadAsync(path, TimeSpan.Zero)).Sources[0];
            Check(unresolved.State == "실패" && unresolved.CollectionState == "정상" && unresolved.Incident.Contains("pending file"),
                "completed scan cannot hide an unresolved missing file");
            journal.Resolve("M1", "DUAL", "Missing:test");
            Check((await service.ReadAsync(path, TimeSpan.Zero)).Sources[0].State == "정상", "resolved incident restores healthy state");
            var recent = (await service.ReadAsync(path, TimeSpan.Zero, includeEvents: true)).Events;
            Check(recent.Any(e => e.Type == "failure" && e.Message.Contains("pending file")) &&
                recent.Any(e => e.Type == "recovered" && e.PcId == "DUAL") && recent.Any(e => e.PcId == "OFFLINE"),
                "web feed retains both failure and recovery and includes other PCs");
            schedules.Start(options.DatabasePath); schedules.Waiting(options.DatabasePath, DateTime.UtcNow.AddMinutes(-10));
            // A due time later than the successful scan represents a missed subsequent cycle.
            using (var db = new SqliteConnection($"Data Source={options.DatabasePath};Pooling=False"))
            {
                db.Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "UPDATE SourceCollectionRuns SET CompletedUtc='2020-01-01T00:00:00.0000000Z' WHERE Outcome='Success'"; cmd.ExecuteNonQuery();
                cmd.CommandText = "SELECT COUNT(*) FROM Files WHERE MachineId='LEGACY' AND RelativePath='old.log'"; Check(Convert.ToInt32(cmd.ExecuteScalar()) == 1, "automatic schema migration preserves existing file history");
            }
            Check((await service.ReadAsync(path, TimeSpan.Zero)).Sources[0].State == "지연", "delay only while active Desktop schedule misses completion deadline");
            schedules.Stop(options.DatabasePath);
            Check((await service.ReadAsync(path, TimeSpan.Zero)).Sources[0].State == "정상", "stopped or restarted Desktop does not imply communication outage");
            options.Equipments[0].Pcs.Add(new SourcePc { PcId = "NEW", SourceRoot = empty }); options.Equipments[1].Enabled = true; await Save();
            Check((await service.ReadAsync(path, TimeSpan.Zero)).Sources.All(x => x.PcId != "NEW"), "editing JSON alone does not change active configuration");
            active.Path = path;
            var changed = await service.ReadAsync(path, TimeSpan.Zero);
            Check(changed.PcCount == 5 && changed.Sources.Single(x=>x.PcId=="NEW").State == "이력 없음" && changed.Sources.Single(x=>x.PcId=="DISABLED").State == "이력 없음", "equipment settings changes reflected by monitoring");
            var lastFull = changed.LastFullRunUtc;
            await service.RetryAsync(path,"M2","DISABLED",new DateOnly(2026,11,3),new DateOnly(2026,11,3),default);
            Check((await service.ReadAsync(path,TimeSpan.Zero)).Sources.Single(x=>x.PcId=="DISABLED").State == "정상" && (await service.ReadAsync(path,TimeSpan.Zero)).LastFullRunUtc == lastFull, "selective retry reuses engine without altering full-run timestamp");
            using (var locked = new FileStream(options.DatabasePath+".collector.lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { await service.RetryAsync(path,"M2",null,new DateOnly(2026,11,3),new DateOnly(2026,11,3),default); throw new Exception("concurrent collection accepted"); }
                catch (IOException) { Check(true,"manual retry respects existing collector lock"); }
            }
            // Observe the database while a real source is running, before completing it.
            var observedRunning = false;
            await new Collector(options, p =>
            {
                if (observedRunning) return;
                observedRunning = service.ReadAsync(path,TimeSpan.Zero).GetAwaiter().GetResult().Sources.Any(x=>x.State=="수집 중");
            }).RunAllAsync();
            Check(observedRunning,"active collector run visible through SQLite without archive traversal");
            using var cancel = new CancellationTokenSource();
            try { await new Collector(options, _=>cancel.Cancel()).RunAllAsync(cancel.Token); }
            catch (OperationCanceledException) { }
            Check((await service.RunsAsync(path,"M1","DUAL"))[0].Outcome == "Cancelled", "cancelled run recorded separately from communication failure");
            using (var db = new SqliteConnection($"Data Source={options.DatabasePath};Pooling=False"))
            {
                db.Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "UPDATE SourceCollectionRuns SET Outcome='Running' WHERE Outcome='Cancelled'"; cmd.ExecuteNonQuery();
            }
            Check((await service.ReadAsync(path,TimeSpan.Zero)).Sources[0].State == "중단", "stale running record without writer lock shown interrupted");
            await new Collector(options).RunAllAsync();
            Check((await service.RunsAsync(path,"M1","DUAL")).Any(x=>x.Outcome=="Interrupted"),"next writer reconciles interrupted run without deleting history");
            Console.WriteLine("All monitoring checks passed.");
        }
        finally { Directory.Delete(root,true); }
    }
    private sealed class DelayedFolderService : IDataFolderService
    {
        private readonly TaskCompletionSource pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SlowStarts { get; private set; }
        public Task OpenAsync(string path) { if (path != "slow") return Task.CompletedTask; SlowStarts++; return pending.Task; }
        public void CompleteFailure() => pending.SetException(new IOException("controlled SMB timeout"));
    }
    private sealed class RecordingDialog : IAppDialog
    {
        public string Message { get; private set; } = "";
        public void ShowError(string message) => Message = message;
    }
}
