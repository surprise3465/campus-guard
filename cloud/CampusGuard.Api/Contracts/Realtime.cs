namespace CampusGuard.Api.Contracts;

/// <summary>SignalR 推送：节点离线/上线状态变化。</summary>
public sealed class NodeStatusChangedEvent
{
    public Guid NodeId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>online / offline / never_connected</summary>
    public string Status { get; set; } = string.Empty;
    public bool Online { get; set; }
    public DateTime? LastHeartbeatAt { get; set; }
}

/// <summary>SignalR 推送：节点心跳与最新健康指标。</summary>
public sealed class NodeHeartbeatEvent
{
    public Guid NodeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public HealthDto LatestHealth { get; set; } = new();
}

/// <summary>SignalR 推送：节点配置发生变化（节点设置 / 摄像头绑定 / 模型启用）。</summary>
public sealed class NodeConfigChangedEvent
{
    public Guid NodeId { get; set; }
    public int ConfigVersion { get; set; }
    /// <summary>node / camera / location / models</summary>
    public string Reason { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; }
}
