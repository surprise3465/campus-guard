namespace CampusGuard.Api.Contracts;

/// <summary>下发给 RK3588 边缘节点的有效配置（节点设置 + 绑定摄像头 + 启用的模型）。</summary>
public sealed class NodeConfigResponse
{
    public Guid NodeId { get; set; }
    public string NodeName { get; set; } = string.Empty;
    public int ConfigVersion { get; set; }
    public DateTime UpdatedAt { get; set; }
    public double ConfidenceThreshold { get; set; }
    public int EventCooldownSeconds { get; set; }
    public List<NodeConfigCamera> Cameras { get; set; } = new();
    public List<NodeConfigModel> Models { get; set; } = new();
}

public sealed class NodeConfigCamera
{
    public Guid CameraId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public int Channel { get; set; }
    public bool Enabled { get; set; }
    public NodeConfigLocation Location { get; set; } = new();
}

public sealed class NodeConfigLocation
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class NodeConfigModel
{
    public Guid ModelId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string TaskType { get; set; } = string.Empty;
    public string? Format { get; set; }
    public string? Precision { get; set; }
    public string? InputSize { get; set; }
    public List<string> Labels { get; set; } = new();
    public string? Sha256 { get; set; }
}
