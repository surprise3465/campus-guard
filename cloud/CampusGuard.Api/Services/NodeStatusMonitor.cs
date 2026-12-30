using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusGuard.Api.Services;

/// <summary>
/// 周期巡检节点心跳，发现 online / offline / never_connected 状态变化时通过 SignalR 推送。
/// （心跳到达时由 IngestController 立即推送 NodeHeartbeat，离线状态由本服务兜底检测。）
/// </summary>
public sealed class NodeStatusMonitor : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<CampusGuardOptions> _options;
    private readonly RealtimeNotifier _notifier;
    private readonly ILogger<NodeStatusMonitor> _logger;
    private readonly Dictionary<Guid, string> _lastStatus = new();

    public NodeStatusMonitor(
        IServiceScopeFactory scopeFactory,
        IOptions<CampusGuardOptions> options,
        RealtimeNotifier notifier,
        ILogger<NodeStatusMonitor> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _notifier = notifier;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.Value.NodeMonitorIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EvaluateAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "节点状态巡检失败");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task EvaluateAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var threshold = _options.Value.NodeOfflineAfterSeconds;

        var nodes = await db.Nodes.AsNoTracking()
            .Select(n => new { n.Id, n.Name, n.LastHeartbeatAt })
            .ToListAsync(ct);

        foreach (var n in nodes)
        {
            var online = n.LastHeartbeatAt.HasValue
                && (now - n.LastHeartbeatAt.Value).TotalSeconds <= threshold;
            var status = !n.LastHeartbeatAt.HasValue
                ? "never_connected"
                : online ? "online" : "offline";

            if (_lastStatus.TryGetValue(n.Id, out var previous))
            {
                if (previous != status)
                {
                    _lastStatus[n.Id] = status;
                    await _notifier.NodeStatusChangedAsync(new NodeStatusChangedEvent
                    {
                        NodeId = n.Id,
                        Name = n.Name,
                        Status = status,
                        Online = online,
                        LastHeartbeatAt = n.LastHeartbeatAt.AsUtc(),
                    }, ct);
                }
            }
            else
            {
                // 首次见到该节点只建立基线，不广播
                _lastStatus[n.Id] = status;
            }
        }

        var aliveIds = nodes.Select(n => n.Id).ToHashSet();
        foreach (var id in _lastStatus.Keys.Where(k => !aliveIds.Contains(k)).ToList())
        {
            _lastStatus.Remove(id);
        }
    }
}
