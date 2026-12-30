using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Data.Entities;
using CampusGuard.Api.Options;
using CampusGuard.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusGuard.Api.Controllers;

/// <summary>边缘节点上行接口：事件上报（单条/批量补传）、快照上传、心跳。</summary>
[ApiController]
[Route("api/v1/ingest")]
public sealed class IngestController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly EventIngestService _ingest;
    private readonly NodeConfigService _nodeConfig;
    private readonly RealtimeNotifier _notifier;
    private readonly IOptions<CampusGuardOptions> _options;
    private readonly IWebHostEnvironment _env;

    public IngestController(
        AppDbContext db,
        EventIngestService ingest,
        NodeConfigService nodeConfig,
        RealtimeNotifier notifier,
        IOptions<CampusGuardOptions> options,
        IWebHostEnvironment env)
    {
        _db = db;
        _ingest = ingest;
        _nodeConfig = nodeConfig;
        _notifier = notifier;
        _options = options;
        _env = env;
    }

    [HttpPost("events")]
    public async Task<IActionResult> IngestEvent([FromBody] IngestEventRequest req)
    {
        if (req.SchemaVersion != 2)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "版本不支持", detail: "当前仅接受 schema_version=2");
        }

        var (result, eventDto) = await _ingest.IngestAsync(req);
        if (result.Status == "error")
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "事件校验失败", detail: result.Error);
        }

        if (result.Status == "duplicate")
        {
            return Ok(result);
        }

        if (eventDto is not null)
        {
            await _notifier.EventCreatedAsync(eventDto);
        }

        return Created($"/api/v1/events/{result.EventId}", result);
    }

    /// <summary>批量补传（离线缓存恢复后按序上报，单批最多 500 条）。幂等，重复事件返回 duplicate。</summary>
    [HttpPost("events/batch")]
    public async Task<ActionResult<IngestBatchResult>> IngestBatch([FromBody] List<IngestEventRequest> requests)
    {
        if (requests.Count > 500)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "批量过大", detail: "单批最多 500 条");
        }

        var summary = new IngestBatchResult();
        foreach (var req in requests)
        {
            if (req.SchemaVersion != 2)
            {
                summary.Results.Add(new IngestEventResult { EventId = req.EventId, Status = "error", Error = "仅支持 schema_version=2" });
                summary.Errors++;
                continue;
            }

            var (result, eventDto) = await _ingest.IngestAsync(req);
            summary.Results.Add(result);
            if (result.Status == "created")
            {
                summary.Created++;
                if (eventDto is not null)
                {
                    await _notifier.EventCreatedAsync(eventDto);
                }
            }
            else if (result.Status == "duplicate")
            {
                summary.Duplicate++;
            }
            else
            {
                summary.Errors++;
            }
        }

        return Ok(summary);
    }

    /// <summary>上传事件快照（multipart，字段名 file），保存到 wwwroot/uploads/events/{eventId}.{ext}。</summary>
    [HttpPost("events/{eventId:guid}/snapshot")]
    public async Task<ActionResult<SnapshotUploadResult>> UploadSnapshot(
        Guid eventId,
        IFormFile file,
        [FromForm] int? width = null,
        [FromForm] int? height = null)
    {
        var ev = await _db.Events.FirstOrDefaultAsync(e => e.Id == eventId);
        if (ev is null) return NotFound();

        if (file is null || file.Length == 0)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "文件为空", detail: "请上传非空图片文件");
        }

        if (file.Length > _options.Value.MaxSnapshotBytes)
        {
            return Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "文件过大",
                detail: $"单张快照不能超过 {_options.Value.MaxSnapshotBytes / 1024 / 1024} MB");
        }

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png"))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "不支持的图片格式", detail: "仅支持 .jpg / .jpeg / .png");
        }

        var relative = $"events/{eventId}{ext}";
        var dir = Path.Combine(_env.ContentRootPath, "wwwroot", "uploads", "events");
        Directory.CreateDirectory(dir);
        var fullPath = Path.Combine(dir, $"{eventId}{ext}");
        await using (var stream = System.IO.File.Create(fullPath))
        {
            await file.CopyToAsync(stream);
        }

        ev.SnapshotKey = relative;
        if (width.HasValue) ev.SnapshotWidth = width;
        if (height.HasValue) ev.SnapshotHeight = height;
        await _db.SaveChangesAsync();

        return Ok(new SnapshotUploadResult { EventId = eventId, SnapshotUrl = $"/uploads/{relative}" });
    }

    /// <summary>节点心跳与健康指标上报。</summary>
    [HttpPost("nodes/{nodeId:guid}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid nodeId, [FromBody] HeartbeatRequest req)
    {
        var node = await _db.Nodes.FirstOrDefaultAsync(n => n.Id == nodeId);
        if (node is null) return NotFound();

        var now = DateTime.UtcNow;
        var heartbeat = new NodeHeartbeat
        {
            NodeId = nodeId,
            Timestamp = now,
            CpuUsagePercent = req.CpuUsagePercent,
            NpuUsagePercent = req.NpuUsagePercent,
            TemperatureC = req.TemperatureC,
            MemoryUsagePercent = req.MemoryUsagePercent,
            UptimeSeconds = req.UptimeSeconds,
            InferenceFps = req.InferenceFps,
            PendingUploads = req.PendingUploads,
            AgentVersion = req.AgentVersion?.Trim(),
            ExtraJson = req.Extra?.GetRawText(),
        };

        _db.NodeHeartbeats.Add(heartbeat);
        node.LastHeartbeatAt = now;
        node.UpdatedAt = now;
        await _db.SaveChangesAsync();

        // 实时推送最新健康指标给大屏/管理台
        await _notifier.NodeHeartbeatAsync(new NodeHeartbeatEvent
        {
            NodeId = node.Id,
            Name = node.Name,
            LatestHealth = DtoMapper.ToDto(heartbeat),
        });

        // 返回当前配置版本：节点发现 configVersion 变化后拉取 /config
        return Ok(new
        {
            ok = true,
            nodeId,
            serverTime = now,
            configVersion = node.ConfigVersion,
            configUpdatedAt = node.ConfigUpdatedAt.AsUtc(),
        });
    }

    /// <summary>节点拉取当前有效配置（节点设置 + 绑定摄像头 + 启用模型）。</summary>
    [HttpGet("nodes/{nodeId:guid}/config")]
    public async Task<ActionResult<NodeConfigResponse>> GetConfig(Guid nodeId)
    {
        var config = await _nodeConfig.GetConfigAsync(nodeId);
        if (config is null) return NotFound();
        return Ok(config);
    }
}
