using System.Text.Json;
using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data.Entities;

namespace CampusGuard.Api.Services;

public static class DtoMapper
{
    public static CameraDto ToDto(Camera c) => new()
    {
        Id = c.Id,
        Name = c.Name,
        IpAddress = c.IpAddress,
        Channel = c.Channel,
        Enabled = c.Enabled,
        Description = c.Description,
        NodeId = c.NodeId,
        NodeName = c.Node?.Name ?? string.Empty,
        LocationId = c.LocationId,
        LocationName = c.Location?.Name ?? string.Empty,
        X = c.Location?.X ?? 0,
        Y = c.Location?.Y ?? 0,
        CreatedAt = c.CreatedAt.AsUtc(),
        UpdatedAt = c.UpdatedAt.AsUtc(),
    };

    public static LocationDto ToDto(CampusLocation l, int cameraCount) => new()
    {
        Id = l.Id,
        Name = l.Name,
        X = l.X,
        Y = l.Y,
        Description = l.Description,
        CreatedAt = l.CreatedAt.AsUtc(),
        UpdatedAt = l.UpdatedAt.AsUtc(),
        CameraCount = cameraCount,
    };

    public static ModelDto ToDto(DetectionModel m) => new()
    {
        Id = m.Id,
        Name = m.Name,
        Version = m.Version,
        TaskType = m.TaskType,
        Format = m.Format,
        Precision = m.Precision,
        InputSize = m.InputSize,
        Labels = ParseLabels(m.LabelsJson),
        Sha256 = m.Sha256,
        IsActive = m.IsActive,
        Description = m.Description,
        CreatedAt = m.CreatedAt.AsUtc(),
        UpdatedAt = m.UpdatedAt.AsUtc(),
    };

    public static NodeConfigModel ToConfigModel(DetectionModel m) => new()
    {
        ModelId = m.Id,
        Name = m.Name,
        Version = m.Version,
        TaskType = m.TaskType,
        Format = m.Format,
        Precision = m.Precision,
        InputSize = m.InputSize,
        Labels = ParseLabels(m.LabelsJson),
        Sha256 = m.Sha256,
    };

    public static HealthDto ToDto(NodeHeartbeat h) => new()
    {
        Id = h.Id,
        Timestamp = h.Timestamp.AsUtc(),
        CpuUsagePercent = h.CpuUsagePercent,
        NpuUsagePercent = h.NpuUsagePercent,
        TemperatureC = h.TemperatureC,
        MemoryUsagePercent = h.MemoryUsagePercent,
        UptimeSeconds = h.UptimeSeconds,
        InferenceFps = h.InferenceFps,
        PendingUploads = h.PendingUploads,
        AgentVersion = h.AgentVersion,
    };

    public static List<string> ParseLabels(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public static string SerializeLabels(IEnumerable<string>? labels)
    {
        var list = (labels ?? Enumerable.Empty<string>())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Trim())
            .Distinct()
            .ToList();
        return JsonSerializer.Serialize(list);
    }
}
