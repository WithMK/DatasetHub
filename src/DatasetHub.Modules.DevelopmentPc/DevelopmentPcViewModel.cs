using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows.Threading;
using DatasetHub.Core;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Regions;

namespace DatasetHub.Modules.DevelopmentPc;

public sealed record DevelopmentPcEntry(string Name, string Ip);
public sealed record StudioHealth(string? Service, string? Status, DateTimeOffset ServerTime);

public sealed class DevelopmentPcRow(string name, string ip) : BindableBase
{
    private string status = "미확인", detail = "—";
    private DateTime? lastChecked;
    public string Name { get; } = name;
    public string Ip { get; } = ip;
    public string Status { get => status; set => SetProperty(ref status, value); }
    public string Detail { get => detail; set => SetProperty(ref detail, value); }
    public DateTime? LastChecked { get => lastChecked; set { if (SetProperty(ref lastChecked, value)) RaisePropertyChanged(nameof(LastCheckedDisplay)); } }
    public string LastCheckedDisplay => LastChecked?.ToString("yyyy-MM-dd HH:mm:ss") ?? "—";
}

public sealed class DevelopmentPcViewModel : BindableBase, INavigationAware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly IAppLogger logger;
    private string newName = "개발 PC", newIp = "", message = "IP를 등록하고 연결을 확인하세요.";
    private DevelopmentPcRow? selectedPc;
    private bool checking;

    public ObservableCollection<DevelopmentPcRow> Pcs { get; } = [];
    public string ConfigPath { get; }
    public string NewName { get => newName; set => SetProperty(ref newName, value); }
    public string NewIp { get => newIp; set => SetProperty(ref newIp, value); }
    public string Message { get => message; private set => SetProperty(ref message, value); }
    public DevelopmentPcRow? SelectedPc { get => selectedPc; set => SetProperty(ref selectedPc, value); }
    public DelegateCommand AddCommand { get; }
    public DelegateCommand RemoveCommand { get; }
    public DelegateCommand SaveCommand { get; }
    public DelegateCommand CheckAllCommand { get; }

    public DevelopmentPcViewModel(IConfigurationService configuration, IAppLogger logger)
    {
        this.logger = logger;
        ConfigPath = Path.Combine(Path.GetDirectoryName(configuration.DefaultPath)!, "development-pcs.json");
        AddCommand = new(Add);
        RemoveCommand = new(Remove);
        SaveCommand = new(Save);
        CheckAllCommand = new(async () => await CheckAllAsync());
        timer.Tick += async (_, _) => await CheckAllAsync();
        try
        {
            if (File.Exists(ConfigPath))
                foreach (var entry in JsonSerializer.Deserialize<List<DevelopmentPcEntry>>(File.ReadAllText(ConfigPath), JsonOptions) ?? [])
                    if (ValidIp(entry.Ip) && !Pcs.Any(row => row.Ip == entry.Ip)) Pcs.Add(new(entry.Name, entry.Ip));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Message = $"설정 파일을 읽지 못했습니다: {error.Message}";
            logger.Write("개발 PC 설정 읽기 실패", error);
        }
    }

    private static bool ValidIp(string ip) => IPAddress.TryParse(ip, out var address) &&
        address.AddressFamily == AddressFamily.InterNetwork && !address.Equals(IPAddress.Any) &&
        !IPAddress.IsLoopback(address) && address.GetAddressBytes()[0] < 224;

    private void Add()
    {
        var ip = NewIp.Trim();
        if (!ValidIp(ip)) { Message = "개발 PC의 유효한 IPv4 주소를 입력하세요(127.0.0.1 제외)."; return; }
        if (Pcs.Any(row => row.Ip == ip)) { Message = "이미 등록된 IP입니다."; return; }
        var name = NewName.Trim();
        Pcs.Add(new(string.IsNullOrEmpty(name) ? ip : name, ip));
        NewIp = "";
        Save();
    }

    private void Remove()
    {
        if (SelectedPc is null) { Message = "삭제할 PC를 선택하세요."; return; }
        Pcs.Remove(SelectedPc);
        SelectedPc = null;
        Save();
    }

    private void Save()
    {
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            temporary = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Pcs.Select(row => new DevelopmentPcEntry(row.Name, row.Ip)).ToList(), JsonOptions));
            File.Move(temporary, ConfigPath, true);
            Message = $"설정 저장 완료: {Pcs.Count}대";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Message = $"설정 저장 실패: {error.Message}";
            logger.Write("개발 PC 설정 저장 실패", error);
        }
        finally
        {
            try { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { logger.Write("개발 PC 임시 설정 정리 실패", error); }
        }
    }

    private async Task CheckAllAsync()
    {
        if (checking || Pcs.Count == 0) return;
        checking = true;
        try
        {
            foreach (var row in Pcs.ToArray())
            {
                if (!Pcs.Contains(row)) continue;
                row.Status = "확인 중";
                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    using var response = await Client.GetAsync($"http://{row.Ip}:5173/__studio/health", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    response.EnsureSuccessStatusCode();
                    var health = await response.Content.ReadFromJsonAsync<StudioHealth>(JsonOptions, timeout.Token);
                    if (health is null || health.Service != "EquipmentAIStudio preview" || health.Status != "ok")
                        throw new InvalidDataException("Studio 응답 형식이 아닙니다.");
                    row.Status = "연결 성공";
                    row.Detail = $"Studio 응답 · 서버 시각 {health.ServerTime.ToLocalTime():HH:mm:ss}";
                }
                catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
                {
                    row.Status = "연결 실패";
                    row.Detail = error is TaskCanceledException ? "4초 내 응답 없음 (IP, 포트, 방화벽 확인)" : error.Message;
                }
                row.LastChecked = DateTime.Now;
            }
            Message = $"연결 확인 완료: {Pcs.Count(row => row.Status == "연결 성공")} / {Pcs.Count}대 ({DateTime.Now:HH:mm:ss})";
        }
        finally { checking = false; }
    }

    public bool IsNavigationTarget(NavigationContext navigationContext) => true;
    public void OnNavigatedTo(NavigationContext navigationContext)
    {
        timer.Start();
        _ = CheckAllAsync();
    }
    public void OnNavigatedFrom(NavigationContext navigationContext) => timer.Stop();
}
