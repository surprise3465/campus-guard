using System.Text.Json.Serialization;

namespace CampusGuard.Api.Contracts;

/// <summary>
/// 边缘上报事件（Schema v2，snake_case 字段名与报告 §3.3 对齐）。
/// node_id / camera_id 均为 GUID；event_id 为幂等键。
/// </summary>
public sealed class IngestEventRequest
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; set; } = 2;

    [JsonPropertyName("event_id")]
    public Guid EventId { get; set; }

    /// <summary>事件类型（如 weapon_detection / fire_smoke_detection），缺省时按匹配到的模型 TaskType 回填。</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    [JsonPropertyName("node_id")]
    public Guid NodeId { get; set; }

    [JsonPropertyName("camera_id")]
    public Guid CameraId { get; set; }

    [JsonPropertyName("frame_index")]
    public int? FrameIndex { get; set; }

    [JsonPropertyName("timestamp_ns")]
    public long? TimestampNs { get; set; }

    /// <summary>[height, width, channels]</summary>
    [JsonPropertyName("image_shape")]
    public int[]? ImageShape { get; set; }

    [JsonPropertyName("model")]
    public IngestModelInfo? Model { get; set; }

    [JsonPropertyName("inference_ms")]
    public double? InferenceMs { get; set; }

    [JsonPropertyName("detections")]
    public List<IngestDetection>? Detections { get; set; }

    [JsonPropertyName("thumb")]
    public IngestThumb? Thumb { get; set; }
}

public sealed class IngestModelInfo
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("backend")]
    public string? Backend { get; set; }

    [JsonPropertyName("precision")]
    public string? Precision { get; set; }
}

public sealed class IngestDetection
{
    [JsonPropertyName("track_id")]
    public int? TrackId { get; set; }

    [JsonPropertyName("class_id")]
    public int? ClassId { get; set; }

    [JsonPropertyName("class_name")]
    public string ClassName { get; set; } = string.Empty;

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    /// <summary>归一化 [x, y, w, h]（0~1）。</summary>
    [JsonPropertyName("bbox")]
    public double[]? Bbox { get; set; }
}

public sealed class IngestThumb
{
    [JsonPropertyName("key")]
    public string? Key { get; set; }

    [JsonPropertyName("w")]
    public int? W { get; set; }

    [JsonPropertyName("h")]
    public int? H { get; set; }
}

public sealed class IngestEventResult
{
    public Guid EventId { get; set; }
    /// <summary>created / duplicate / error</summary>
    public string Status { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public sealed class IngestBatchResult
{
    public List<IngestEventResult> Results { get; set; } = new();
    public int Created { get; set; }
    public int Duplicate { get; set; }
    public int Errors { get; set; }
}

public sealed class SnapshotUploadResult
{
    public Guid EventId { get; set; }
    public string SnapshotUrl { get; set; } = string.Empty;
}
