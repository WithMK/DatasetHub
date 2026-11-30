using DatasetHub.Core;
using System.Net.Http;
using System.IO;
using Prism.Ioc;
using Prism.Regions;
using Prism.Events;
using System.Windows.Threading;
using DatasetHub.Desktop;

if (args.Length == 3 && args[0] == "--reliability-child") { await ReliabilityTests.ChildAsync(args[1], args[2]); return; }

var current = "previous.json";
void Set(string path) => current = path;
if (ConfigFilePicker.Select(new Stub(false, "new.json"), Set) || current != "previous.json") throw new Exception("Cancel changed path.");
if (ConfigFilePicker.Select(new Stub(null, "new.json"), Set) || current != "previous.json") throw new Exception("Close changed path.");
if (ConfigFilePicker.Select(new Stub(true, ""), Set) || current != "previous.json") throw new Exception("Empty filename changed path.");
if (!ConfigFilePicker.Select(new Stub(true, "new.json"), Set) || current != "new.json") throw new Exception("Selection failed.");
Console.WriteLine("PASS file dialog cancel/close/selection");
// Exercise the actual WPF modal cancel path on an STA thread.
Exception? windowError = null;
var uiThread = new Thread(() =>
{
    try
    {
        var dialog = new ConfigPathWindow("previous.json");
        dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(dialog.CancelSelection);
        if (dialog.ShowDialog() != false) throw new Exception("WPF modal cancel did not return false.");
        // App.xaml targets the concrete App type. A derived host loads the same theme directly.
        var app = new TestApp { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
        app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
        {
            Source = new Uri("/DatasetHub.Shell;component/Theme.xaml", UriKind.Relative)
        });
        app.Startup += (_, _) => app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
        {
            try
            {
                var menu = app.Container.Resolve<IMenuRegistry>();
                if (menu.Items.Count != 3) throw new Exception("Static modules did not register menus.");
                // The test EXE runs under bin/ rather than the Desktop run/ folder.
                app.Container.Resolve<IActiveCollectorConfiguration>().Path = Path.GetFullPath("config/collector.local-example.json");
                using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) })
                {
                    HttpResponseMessage? health = null;
                    for (var attempt = 0; attempt < 20; attempt++)
                    {
                        try { health = await http.GetAsync("http://127.0.0.1:5180/api/hub/health"); break; }
                        catch (HttpRequestException) { await Task.Delay(100); }
                    }
                    if (health?.IsSuccessStatusCode != true || !(await health.Content.ReadAsStringAsync()).Contains("DatasetHub"))
                        throw new Exception("Loopback Hub health API unavailable.");
                    using var status = await http.GetAsync("http://127.0.0.1:5180/api/hub/status");
                    if (!status.IsSuccessStatusCode || !(await status.Content.ReadAsStringAsync()).Contains("\"pcs\""))
                        throw new Exception("Collector monitoring API unavailable.");
                    Console.WriteLine("PASS local Hub API health and collector status");
                }
                try { menu.Register(menu.Items[0]); throw new Exception("Duplicate menu accepted."); }
                catch (ArgumentException) { }
                var regions = app.Container.Resolve<IRegionManager>();
                object Navigate(string target)
                {
                    bool? success = null;
                    regions.RequestNavigate(RegionNames.Main, target, result => success = result.Result);
                    if (success != true) throw new Exception("Navigation failed: " + target);
                    return regions.Regions[RegionNames.Main].ActiveViews.Single();
                }
                var first = (System.Windows.FrameworkElement)Navigate("Collector");
                if (first.DataContext is not CollectorViewModel) throw new Exception("Collector auto wiring failed.");
                if (menu.Items.Any(item => item.Target == "FrameworkExample")) throw new Exception("Example menu should be hidden.");
                app.Container.Resolve<IEventAggregator>().GetEvent<StatusEvent>().Publish("모니터링 공통 상태 이벤트 확인");
                // UIThread events are posted to the dispatcher; drain before asserting.
                app.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                var shell = (DatasetHub.Shell.ShellViewModel)app.MainWindow.DataContext;
                if (!shell.Status.Contains("모니터링 공통 상태")) throw new Exception("EventAggregator did not update Shell.");
                var returned = (System.Windows.FrameworkElement)Navigate("Collector");
                if (!ReferenceEquals(first.DataContext, returned.DataContext)) throw new Exception("Collector state lost on navigation.");
                var equipment = (System.Windows.FrameworkElement)Navigate("Equipment");
                if (equipment.DataContext is not DatasetHub.Modules.Equipment.EquipmentViewModel) throw new Exception("Equipment auto wiring failed.");
                Navigate("Collector");
                await EquipmentTests.RunAsync(app, regions);
                await MonitoringTests.RunAsync();
                await ReliabilityTests.RunAsync();
                var monitoring = (System.Windows.FrameworkElement)Navigate("CollectionMonitoringView");
                if (monitoring.DataContext is not DatasetHub.Modules.CollectionMonitoring.CollectionMonitoringViewModel) throw new Exception("Monitoring wiring failed.");
                Navigate("Collector");
                Console.WriteLine("PASS Prism modules, duplicate menu guard, Region navigation, DI, auto wiring, events, retained collector state");
            }
            catch (Exception e) { windowError = e; }
            finally { app.Shutdown(); }
        }));
        app.Run();
    }
    catch (Exception e) { windowError = e; }
});
uiThread.SetApartmentState(ApartmentState.STA);
uiThread.Start();
if (!uiThread.Join(TimeSpan.FromSeconds(180))) throw new Exception("WPF modal dialog failed to close.");
if (windowError != null) throw windowError;
Console.WriteLine("PASS WPF modal cancel closes selector only");

record Stub(bool? Result, string FileName) : IConfigFileDialog
{
    public bool? Show() => Result;
}
sealed class TestApp : App
{
    protected override void RegisterTypes(IContainerRegistry registry)
    {
        base.RegisterTypes(registry);
        registry.RegisterInstance<IConfirmationService>(new EquipmentTests.TestConfirmation());
    }
}

