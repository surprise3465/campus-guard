using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace CampusGuard.Api.Contracts;

public class NodeDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastHeartbeatAt { get; set; }
    public bool Online { get; set; }
    /// <summary>online / offline / never_connected</summary>
    public string Status { get; set; } = "never_connected";
    public int CameraCount { get; set; }
    public double ConfidenceThreshold { get; set; }
    public int EventCooldownSeconds { get; set; }
    public int ConfigVersion { get; set; }
    public DateTime ConfigUpdatedAt { get; set; }
    public HealthDto? LatestHealth { get; set; }
}

public sealed class NodeDetailDto : NodeDto
{
    public List<CameraDto> Cameras { get; set; } = new();
}

public sealed class CreateNodeRequest
{
    [Required, MaxLength(128)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(512)]
    public string? Description { get; set; }

    [Range(0, 1)]
    public double ConfidenceThreshold { get; set; } = 0.25;

    [Range(0, 3600)]
    public int EventCooldownSeconds { get; set; } = 5;
}

public sealed class UpdateNodeRequest
{
    [Required, MaxLength(128)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(512)]
    public string? Description { get; set; }

    [Range(0, 1)]
    public double ConfidenceThreshold { get; set; } = 0.25;

    [Range(0, 3600)]
    public int EventCooldownSeconds { get; set; } = 5;
}

public sealed class HealthDto
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; }
    public double? CpuUsagePercent { get; set; }
    public double? NpuUsagePercent { get; set; }
    public double? TemperatureC { get; set; }
    public double? MemoryUsagePercent { get; set; }
    public long? UptimeSeconds { get; set; }
    public double? InferenceFps { get; set; }
    public int? PendingUploads { get; set; }
    public string? AgentVersion { get; set; }
}

/// <summary>边缘节点心跳上报体。</summary>
public sealed class HeartbeatRequest
{
    [Range(0, 100)]
    public double? CpuUsagePercent { get; set; }

    [Range(0, 100)]
    public double? NpuUsagePercent { get; set; }

    [Range(-50, 150)]
    public double? TemperatureC { get; set; }

    [Range(0, 100)]
    public double? MemoryUsagePercent { get; set; }

    [Range(0, long.MaxValue)]
    public long? UptimeSeconds { get; set; }

    [Range(0, 10000)]
    public double? InferenceFps { get; set; }

    [Range(0, int.MaxValue)]
    public int? PendingUploads { get; set; }

    [MaxLength(64)]
    public string? AgentVersion { get; set; }

    public JsonElement? Extra { get; set; }
}
