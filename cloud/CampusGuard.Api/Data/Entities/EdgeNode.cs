namespace CampusGuard.Api.Data.Entities;

/// <summary>RK3588 边缘节点。节点本身不归属地点，靠 GUID 标识与管理。</summary>
public class EdgeNode
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>边缘推理置信度阈值（随配置下发）。</summary>
    public double ConfidenceThreshold { get; set; } = 0.25;

    /// <summary>同目标事件冷却秒数（随配置下发）。</summary>
    public int EventCooldownSeconds { get; set; } = 5;

    /// <summary>配置版本号：节点/摄像头/模型配置变化时递增，节点心跳据此判断是否需要重新拉取配置。</summary>
    public int ConfigVersion { get; set; } = 1;
    public DateTime ConfigUpdatedAt { get; set; }

    public DateTime? LastHeartbeatAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ICollection<Camera> Cameras { get; set; } = new List<Camera>();
    public ICollection<NodeHeartbeat> Heartbeats { get; set; } = new List<NodeHeartbeat>();
    public ICollection<DetectionEvent> Events { get; set; } = new List<DetectionEvent>();
}
