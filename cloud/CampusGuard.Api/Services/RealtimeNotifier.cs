using CampusGuard.Api.Contracts;
using CampusGuard.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace CampusGuard.Api.Services;

/// <summary>SignalR 广播封装，集中管理推送事件名与负载。</summary>
public sealed class RealtimeNotifier
{
    private readonly IHubContext<AlertsHub> _hub;

    public RealtimeNotifier(IHubContext<AlertsHub> hub) => _hub = hub;

    public Task EventCreatedAsync(EventDto ev, CancellationToken ct = default)
        => _hub.Clients.All.SendAsync("EventCreated", ev, ct);

    public Task EventReviewedAsync(EventDto ev, CancellationToken ct = default)
        => _hub.Clients.All.SendAsync("EventReviewed", ev, ct);

    public Task EventDeletedAsync(Guid eventId, CancellationToken ct = default)
        => _hub.Clients.All.SendAsync("EventDeleted", eventId, ct);

    public Task NodeStatusChangedAsync(NodeStatusChangedEvent ev, CancellationToken ct = default)
        => _hub.Clients.All.SendAsync("NodeStatusChanged", ev, ct);

    public Task NodeHeartbeatAsync(NodeHeartbeatEvent ev, CancellationToken ct = default)
        => _hub.Clients.All.SendAsync("NodeHeartbeat", ev, ct);

    public Task NodeConfigChangedAsync(NodeConfigChangedEvent ev, CancellationToken ct = default)
        => _hub.Clients.All.SendAsync("NodeConfigChanged", ev, ct);
}
