namespace CampusGuard.Api.Data.Entities;

public static class ReviewStatuses
{
    public const string Pending = "pending";
    public const string Confirmed = "confirmed";
    public const string Rejected = "rejected";
    public static readonly string[] All = [Pending, Confirmed, Rejected];
}

/// <summary>
/// 检测事件（Schema v2 落库）。Id 即边缘生成的 event_id，用于幂等补传。
/// EventType 为通用任务类型字符串，不绑定具体模型，天然支持武器/烟火等多模型共存。
/// </summary>
public class DetectionEvent
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = string.Empty;

    public Guid NodeId { get; set; }
    public EdgeNode? Node { get; set; }

    public Guid CameraId { get; set; }
    public Camera? Camera { get; set; }

    public Guid? ModelId { get; set; }
    public DetectionModel? Model { get; set; }
    public string? ModelName { get; set; }
    public string? ModelVersion { get; set; }
    public string? ModelBackend { get; set; }

    public DateTime Timestamp { get; set; }
    public int? FrameIndex { get; set; }
    public int? ImageWidth { get; set; }
    public int? ImageHeight { get; set; }
    public double? InferenceMs { get; set; }

    /// <summary>快照相对 wwwroot 的路径，如 events/{eventId}.jpg。</summary>
    public string? SnapshotKey { get; set; }
    public int? SnapshotWidth { get; set; }
    public int? SnapshotHeight { get; set; }

    public string ReviewStatus { get; set; } = ReviewStatuses.Pending;
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewedBy { get; set; }
    public string? ReviewNote { get; set; }

    public DateTime CreatedAt { get; set; }

    public ICollection<DetectionBox> Detections { get; set; } = new List<DetectionBox>();
}
