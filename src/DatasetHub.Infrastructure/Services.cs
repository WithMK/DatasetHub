using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using DatasetHub.Core;
using Prism.Events;
using Prism.Regions;
namespace DatasetHub.Infrastructure;
public sealed class MenuRegistry : IMenuRegistry
{
    private readonly ObservableCollection<MenuEntry> items = [];
    public ReadOnlyObservableCollection<MenuEntry> Items { get; }
    public MenuRegistry() => Items = new(items);
    public void Register(MenuEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Target) || items.Any(x => x.Target == entry.Target))
            throw new ArgumentException("화면 이름은 비어 있거나 중복될 수 없습니다.");
        items.Add(entry);
    }
}
public sealed class ConfigurationService : IConfigurationService
{
    public string DefaultPath
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            var root = dir.Parent?.Name.Equals("run", StringComparison.OrdinalIgnoreCase) == true ? dir.Parent.Parent!.FullName : dir.FullName;
            return Path.Combine(root, "config", "collector.local-example.json");
        }
    }
    public T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.GetFullPath(path)), new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    }) ?? throw new InvalidDataException("빈 설정 파일입니다.");
}
public sealed class ActiveCollectorConfiguration : IActiveCollectorConfiguration
{
    private sealed record Snapshot(string Path, string Json);
    private Snapshot? snapshot;
    private string path;
    private readonly string selectionPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DatasetHub", "active-collector.path");
    public ActiveCollectorConfiguration(IConfigurationService configuration)
    {
        path = configuration.DefaultPath;
        try
        {
            if (File.Exists(selectionPath)) path = File.ReadAllText(selectionPath).Trim();
            if (File.Exists(path)) Set(path, File.ReadAllText(path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        { System.Diagnostics.Trace.WriteLine("시작 설정 적용 실패: " + error); }
    }
    public string Path
    {
        get => Volatile.Read(ref snapshot)?.Path ?? Volatile.Read(ref path);
        set
        {
            var full = System.IO.Path.GetFullPath(value);
            Set(full, File.ReadAllText(full));
        }
    }
    public void Apply(string path, string json)
    {
        Set(path, json);
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(selectionPath)!);
            var temp = selectionPath + ".tmp";
            File.WriteAllText(temp, Path);
            File.Move(temp, selectionPath, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Trace.WriteLine("선택한 설정 경로 저장 실패: " + error); }
    }
    private void Set(string path, string json)
    {
        var full = System.IO.Path.GetFullPath(path);
        var options = JsonSerializer.Deserialize<CollectorOptions>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("빈 설정 파일입니다.");
        options.Validate(System.IO.Path.GetDirectoryName(full)!);
        Volatile.Write(ref snapshot, new Snapshot(full, json));
        Volatile.Write(ref this.path, full);
    }
    public T Read<T>()
    {
        var selected = Volatile.Read(ref snapshot) ?? throw new InvalidOperationException("설비 관리에서 실행 설정을 적용하세요.");
        return JsonSerializer.Deserialize<T>(selected.Json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow })
            ?? throw new InvalidDataException("빈 설정 파일입니다.");
    }
}
public sealed class FileLogger : IAppLogger
{
    private readonly object gate = new();
    public void Write(string message, Exception? error = null)
    {
        try
        {
            lock (gate)
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DatasetHub", "logs");
                Directory.CreateDirectory(root);
                File.AppendAllText(Path.Combine(root, $"desktop-{DateTime.Today:yyyyMMdd}.log"), $"{DateTime.Now:O} {message} {error}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.WriteLine(e); }
    }
}
public sealed class AppDialog : IAppDialog
{
    public void ShowError(string message) => MessageBox.Show(message, "DatasetHub", MessageBoxButton.OK, MessageBoxImage.Error);
}
public sealed class AppNavigation(IRegionManager regions, IAppLogger logger, IAppDialog dialogs, IEventAggregator events) : IAppNavigation
{
    public void Navigate(string target) => regions.RequestNavigate(RegionNames.Main, target, result =>
    {
        if (result.Result == true) events.GetEvent<StatusEvent>().Publish($"화면: {target}");
        else if (result.Error != null)
        {
            logger.Write($"화면 전환 실패: {target}", result.Error);
            dialogs.ShowError($"화면 전환 실패: {target}\n{result.Error?.Message}");
        }
    });
}
