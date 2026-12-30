using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CampusGuard.Api.Services;

/// <summary>事件接入（幂等 + 校验 + 模型关联）。单条与批量补传共用。</summary>
public sealed class EventIngestService
{
    private readonly AppDbContext _db;

    public EventIngestService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<(IngestEventResult Result, EventDto? Event)> IngestAsync(IngestEventRequest req, CancellationToken ct = default)
    {
        var result = new IngestEventResult { EventId = req.EventId };

        if (req.EventId == Guid.Empty)
        {
            result.Status = "error";
            result.Error = "event_id 不能为空";
            return (result, null);
        }

        if (await _db.Events.AnyAsync(e => e.Id == req.EventId, ct))
        {
            result.Status = "duplicate";
            return (result, null);
        }

        var camera = await _db.Cameras.AsNoTracking()
            .Include(c => c.Node)
            .Include(c => c.Location)
            .FirstOrDefaultAsync(c => c.Id == req.CameraId, ct);
        if (camera is null)
        {
            result.Status = "error";
            result.Error = "camera_id 未找到";
            return (result, null);
        }

        if (req.NodeId == Guid.Empty || camera.NodeId != req.NodeId)
        {
            result.Status = "error";
            result.Error = "node_id 与 camera_id 不匹配（摄像头不属于该节点）";
            return (result, null);
        }

        var detections = req.Detections ?? new List<IngestDetection>();
        for (var i = 0; i < detections.Count; i++)
        {
            var d = detections[i];
            if (string.IsNullOrWhiteSpace(d.ClassName))
            {
                result.Status = "error";
                result.Error = $"detections[{i}].class_name 不能为空";
                return (result, null);
            }

            if (d.Bbox is not { Length: 4 } || d.Bbox.Any(v => v < 0 || v > 1))
            {
                result.Status = "error";
                result.Error = $"detections[{i}].bbox 必须是 4 个 0~1 的归一化值";
                return (result, null);
            }

            if (d.Confidence < 0 || d.Confidence > 1)
            {
                result.Status = "error";
                result.Error = $"detections[{i}].confidence 必须在 0~1 之间";
                return (result, null);
            }
        }

        // 时间：timestamp_ns（Unix 纳秒）优先，否则用服务器当前 UTC
        var timestamp = DateTime.UtcNow;
        if (req.TimestampNs is > 0)
        {
            try
            {
                timestamp = DateTime.UnixEpoch.AddTicks(req.TimestampNs.Value / 100);
            }
            catch (ArgumentOutOfRangeException)
            {
                result.Status = "error";
                result.Error = "timestamp_ns 超出范围";
                return (result, null);
            }
        }

        // 模型关联：按 name + version 匹配已注册模型；未注册也允许入库，仅保留快照字段
        Guid? modelId = null;
        DetectionModel? model = null;
        var modelName = req.Model?.Name;
        var modelVersion = req.Model?.Version;
        var modelBackend = req.Model?.Backend ?? req.Model?.Precision;
        if (!string.IsNullOrWhiteSpace(modelName))
        {
            var query = _db.Models.AsNoTracking().Where(m => m.Name == modelName);
            if (!string.IsNullOrWhiteSpace(modelVersion))
            {
                query = query.Where(m => m.Version == modelVersion);
            }
            else
            {
                query = query.OrderByDescending(m => m.IsActive).ThenByDescending(m => m.UpdatedAt);
            }
            model = await query.FirstOrDefaultAsync(ct);
            if (model is not null)
            {
                modelId = model.Id;
                modelVersion ??= model.Version;
            }
        }

        var eventType = !string.IsNullOrWhiteSpace(req.Type)
            ? req.Type.Trim()
            : model?.TaskType ?? "unknown";

        var entity = new DetectionEvent
        {
            Id = req.EventId,
            EventType = eventType,
            NodeId = req.NodeId,
            CameraId = req.CameraId,
            ModelId = modelId,
            ModelName = string.IsNullOrWhiteSpace(modelName) ? null : modelName.Trim(),
            ModelVersion = string.IsNullOrWhiteSpace(modelVersion) ? null : modelVersion.Trim(),
            ModelBackend = string.IsNullOrWhiteSpace(modelBackend) ? null : modelBackend.Trim(),
            Timestamp = timestamp,
            FrameIndex = req.FrameIndex,
            InferenceMs = req.InferenceMs,
            SnapshotWidth = req.Thumb?.W,
            SnapshotHeight = req.Thumb?.H,
            ReviewStatus = ReviewStatuses.Pending,
            CreatedAt = DateTime.UtcNow,
            Detections = detections.Select(d => new DetectionBox
            {
                TrackId = d.TrackId,
                ClassId = d.ClassId,
                ClassName = d.ClassName.Trim(),
                Confidence = d.Confidence,
                BBoxX = d.Bbox![0],
                BBoxY = d.Bbox[1],
                BBoxW = d.Bbox[2],
                BBoxH = d.Bbox[3],
            }).ToList(),
        };

        if (req.ImageShape is { Length: >= 2 } shape)
        {
            entity.ImageHeight = shape[0];
            entity.ImageWidth = shape[1];
        }

        _db.Events.Add(entity);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // 并发补传时唯一键冲突：按幂等语义返回 duplicate
            _db.Entry(entity).State = EntityState.Detached;
            foreach (var box in entity.Detections)
            {
                _db.Entry(box).State = EntityState.Detached;
            }
            if (await _db.Events.AnyAsync(e => e.Id == req.EventId, ct))
            {
                result.Status = "duplicate";
                return (result, null);
            }
            throw;
        }

        result.Status = "created";
        entity.Node = camera.Node;
        entity.Camera = camera;
        return (result, EventDto.FromEntity(entity));
    }
}
