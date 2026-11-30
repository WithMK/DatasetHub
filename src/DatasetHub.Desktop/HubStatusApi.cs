using DatasetHub.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace DatasetHub.Desktop;

// Loopback only: the Studio web host proxies this API on the same server PC.
internal sealed class HubStatusApi(ICollectionMonitoringService monitoring, IActiveCollectorConfiguration configuration, IAppLogger logger) : IDisposable
{
    private WebApplication? app;

    public async Task StartAsync()
    {
        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:5180");
            var host = builder.Build();
            host.MapGet("/api/hub/health", () => Results.Json(new { service = "DatasetHub", status = "ok", observedAt = DateTime.UtcNow }));
            host.MapGet("/api/hub/status", async () =>
            {
                try
                {
                    var snapshot = await monitoring.ReadAsync(configuration.Path, TimeSpan.FromMinutes(2));
                    var now = DateTime.UtcNow;
                    var events = new List<object>();
                    foreach (var source in snapshot.Sources.Where(row => row.LastError.Length > 0).Take(10))
                    {
                        var last = (await monitoring.ErrorsAsync(configuration.Path, source.MachineId, source.PcId)).FirstOrDefault();
                        if (last is not null) events.Add(new { id = $"{source.MachineId}/{source.PcId}/{last.OccurredUtc:O}", source.MachineId, source.PcId,
                            at = last.OccurredUtc, type = "failure", message = last.Error });
                    }
                    return Results.Json(new
                    {
                        id = "DatasetHub", state = "online", observedAt = now,
                        lastHeartbeatAt = snapshot.LastFullRunUtc,
                        pcs = snapshot.Sources.Select(row => new
                        {
                            row.MachineId, row.PcId, row.Target,
                            state = row.State switch { "정상" => "success", "수집 중" => "running", "지연" or "중단" => "warning", "실패" or "연결 실패" => "error", "비활성" => "inactive", "이력 없음" => "none", _ => "unknown" },
                            access = row.Connection switch { "접근 가능" => "available", "접근 실패" => "unavailable", _ => "unknown" },
                            lastAttemptAt = row.LastAttemptUtc, lastSuccessAt = row.LastSuccessUtc,
                            lastError = row.LastError.Length > 0 ? row.LastError : row.Incident,
                            recovery = row.Recovery, collectionState = row.CollectionState, connection = row.Connection,
                            connectionCheckedAt = row.ConnectionCheckedAt, connectionMessage = row.ConnectionMessage,
                            log = row.Log, image = row.Image
                        }),
                        events
                    });
                }
                catch (Exception error)
                {
                    logger.Write("Hub 상태 API 조회 실패", error);
                    return Results.Problem("설정 또는 수집 이력을 조회할 수 없습니다.", statusCode: 503);
                }
            });
            await host.StartAsync();
            app = host;
        }
        catch (Exception error) { logger.Write("Hub 상태 API 시작 실패 (127.0.0.1:5180)", error); }
    }

    public void Dispose() => app?.DisposeAsync().AsTask().GetAwaiter().GetResult();
}
