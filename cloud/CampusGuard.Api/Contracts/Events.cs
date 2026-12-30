using System.ComponentModel.DataAnnotations;
using CampusGuard.Api.Data.Entities;

namespace CampusGuard.Api.Contracts;

public sealed class DetectionDto
{
    public long Id { get; set; }
    public int? TrackId { get; set; }
    public int? ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public double Confidence { get; set; }
    /// <summary>归一化 bbox [x, y, w, h]（0~1）。</summary>
    public double[] Bbox { get; set; } = Array.Empty<double>();
}

public sealed class ModelRefDto
{
    public Guid? Id { get; set; }
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Backend { get; set; }
}

public sealed class EventDto
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = string.Empty;

    public Guid NodeId { get; set; }
    public string NodeName { get; set; } = string.Empty;

    public Guid CameraId { get; set; }
    public string CameraName { get; set; } = string.Empty;

    public Guid LocationId { get; set; }
    public string LocationName { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }

    public DateTime Timestamp { get; set; }
    public int? FrameIndex { get; set; }
    public int? ImageWidth { get; set; }
    public int? ImageHeight { get; set; }
    public double? InferenceMs { get; set; }

    public ModelRefDto? Model { get; set; }
    public string ReviewStatus { get; set; } = ReviewStatuses.Pending;
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewedBy { get; set; }
    public string? ReviewNote { get; set; }

    /// <summary>快照相对路径，如 /uploads/events/{eventId}.jpg；未上传时为 null。</summary>
    public string? SnapshotUrl { get; set; }
    public int? SnapshotWidth { get; set; }
    public int? SnapshotHeight { get; set; }

    public DateTime CreatedAt { get; set; }
    public List<DetectionDto> Detections { get; set; } = new();

    public static EventDto FromEntity(DetectionEvent e) => new()
    {
        Id = e.Id,
        EventType = e.EventType,
        NodeId = e.NodeId,
        NodeName = e.Node?.Name ?? string.Empty,
        CameraId = e.CameraId,
        CameraName = e.Camera?.Name ?? string.Empty,
        LocationId = e.Camera?.LocationId ?? Guid.Empty,
        LocationName = e.Camera?.Location?.Name ?? string.Empty,
        X = e.Camera?.Location?.X ?? 0,
        Y = e.Camera?.Location?.Y ?? 0,
        Timestamp = e.Timestamp.AsUtc(),
        FrameIndex = e.FrameIndex,
        ImageWidth = e.ImageWidth,
        ImageHeight = e.ImageHeight,
        InferenceMs = e.InferenceMs,
        Model = e.ModelName is null && e.ModelVersion is null && e.ModelBackend is null
            ? null
            : new ModelRefDto
            {
                Id = e.ModelId,
                Name = e.ModelName,
                Version = e.ModelVersion,
                Backend = e.ModelBackend,
            },
        ReviewStatus = e.ReviewStatus,
        ReviewedAt = e.ReviewedAt.AsUtc(),
        ReviewedBy = e.ReviewedBy,
        ReviewNote = e.ReviewNote,
        SnapshotUrl = string.IsNullOrEmpty(e.SnapshotKey) ? null : $"/uploads/{e.SnapshotKey}",
        SnapshotWidth = e.SnapshotWidth,
        SnapshotHeight = e.SnapshotHeight,
        CreatedAt = e.CreatedAt.AsUtc(),
        Detections = e.Detections
            .OrderBy(d => d.Id)
            .Select(d => new DetectionDto
            {
                Id = d.Id,
                TrackId = d.TrackId,
                ClassId = d.ClassId,
                ClassName = d.ClassName,
                Confidence = d.Confidence,
                Bbox = [d.BBoxX, d.BBoxY, d.BBoxW, d.BBoxH],
            })
            .ToList(),
    };
}

public sealed class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int Total { get; set; }
}

public sealed class ReviewRequest
{
    [Required]
    public string Status { get; set; } = string.Empty;

    [MaxLength(128)]
    public string? ReviewedBy { get; set; }

    [MaxLength(512)]
    public string? Note { get; set; }
}

public sealed class HotspotCameraDto
{
    public Guid CameraId { get; set; }
    public string CameraName { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class HotspotPointDto
{
    public Guid LocationId { get; set; }
    public string LocationName { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public int Count { get; set; }
    public List<HotspotCameraDto> Cameras { get; set; } = new();
}

public sealed class HotspotsResponse
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public List<HotspotPointDto> Points { get; set; } = new();
}
