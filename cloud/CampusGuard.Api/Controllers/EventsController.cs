using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Data.Entities;
using CampusGuard.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusGuard.Api.Controllers;

[ApiController]
[Route("api/v1/events")]
public sealed class EventsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly RealtimeNotifier _notifier;

    public EventsController(AppDbContext db, IWebHostEnvironment env, RealtimeNotifier notifier)
    {
        _db = db;
        _env = env;
        _notifier = notifier;
    }

    /// <summary>事件分页查询（支持节点/摄像头/事件类型/类别/复核状态/时间范围过滤）。</summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<EventDto>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? nodeId = null,
        [FromQuery] Guid? cameraId = null,
        [FromQuery] string? eventType = null,
        [FromQuery] string? label = null,
        [FromQuery] string? reviewStatus = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.Events.AsNoTracking().AsQueryable();
        if (nodeId.HasValue) query = query.Where(e => e.NodeId == nodeId.Value);
        if (cameraId.HasValue) query = query.Where(e => e.CameraId == cameraId.Value);
        if (!string.IsNullOrWhiteSpace(eventType)) query = query.Where(e => e.EventType == eventType);
        if (!string.IsNullOrWhiteSpace(reviewStatus)) query = query.Where(e => e.ReviewStatus == reviewStatus);
        if (!string.IsNullOrWhiteSpace(label)) query = query.Where(e => e.Detections.Any(d => d.ClassName == label));
        if (from.HasValue)
        {
            var fromUtc = from.Value.UtcDateTime;
            query = query.Where(e => e.Timestamp >= fromUtc);
        }
        if (to.HasValue)
        {
            var toUtc = to.Value.UtcDateTime;
            query = query.Where(e => e.Timestamp <= toUtc);
        }

        var total = await query.CountAsync();
        var events = await WithGraph(query)
            .OrderByDescending(e => e.Timestamp)
            .ThenByDescending(e => e.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new PagedResult<EventDto>
        {
            Items = events.Select(EventDto.FromEntity).ToList(),
            Page = page,
            PageSize = pageSize,
            Total = total,
        });
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<EventDto>> Get(Guid id)
    {
        var ev = await WithGraph(_db.Events.AsNoTracking()).FirstOrDefaultAsync(e => e.Id == id);
        if (ev is null) return NotFound();
        return Ok(EventDto.FromEntity(ev));
    }

    /// <summary>人工复核：pending / confirmed / rejected。</summary>
    [HttpPatch("{id:guid}/review")]
    public async Task<ActionResult<EventDto>> Review(Guid id, ReviewRequest req)
    {
        var ev = await _db.Events.FirstOrDefaultAsync(e => e.Id == id);
        if (ev is null) return NotFound();

        var status = req.Status.Trim().ToLowerInvariant();
        if (!ReviewStatuses.All.Contains(status))
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "复核状态无效",
                detail: $"允许值：{string.Join(", ", ReviewStatuses.All)}");
        }

        ev.ReviewStatus = status;
        ev.ReviewedAt = DateTime.UtcNow;
        ev.ReviewedBy = req.ReviewedBy?.Trim();
        ev.ReviewNote = req.Note?.Trim();
        await _db.SaveChangesAsync();

        var updated = await WithGraph(_db.Events.AsNoTracking()).FirstOrDefaultAsync(e => e.Id == id);
        var dto = EventDto.FromEntity(updated!);
        await _notifier.EventReviewedAsync(dto);
        return Ok(dto);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var ev = await _db.Events.FirstOrDefaultAsync(e => e.Id == id);
        if (ev is null) return NotFound();

        var snapshotKey = ev.SnapshotKey;
        _db.Events.Remove(ev);
        await _db.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(snapshotKey))
        {
            var path = Path.Combine(_env.ContentRootPath, "wwwroot", snapshotKey.Replace('/', Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }

        await _notifier.EventDeletedAsync(id);
        return NoContent();
    }

    /// <summary>地图热点：按时间范围聚合各地点的事件数（附摄像头明细），供大屏热点脉冲/追踪。</summary>
    [HttpGet("hotspots")]
    public async Task<ActionResult<HotspotsResponse>> Hotspots(
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? eventType = null,
        [FromQuery] Guid? nodeId = null)
    {
        var toUtc = to?.UtcDateTime ?? DateTime.UtcNow;
        var fromUtc = from?.UtcDateTime ?? toUtc.AddHours(-24);
        if (fromUtc > toUtc)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "时间范围无效", detail: "from 不能晚于 to");
        }

        var query = _db.Events.AsNoTracking().Where(e => e.Timestamp >= fromUtc && e.Timestamp <= toUtc);
        if (!string.IsNullOrWhiteSpace(eventType)) query = query.Where(e => e.EventType == eventType);
        if (nodeId.HasValue) query = query.Where(e => e.NodeId == nodeId.Value);

        var rows = await query.Select(e => new
        {
            e.Camera!.LocationId,
            LocationName = e.Camera.Location!.Name,
            e.Camera.Location.X,
            e.Camera.Location.Y,
            e.CameraId,
            CameraName = e.Camera.Name,
        }).ToListAsync();

        var points = rows
            .GroupBy(r => r.LocationId)
            .Select(g => new HotspotPointDto
            {
                LocationId = g.Key,
                LocationName = g.First().LocationName,
                X = g.First().X,
                Y = g.First().Y,
                Count = g.Count(),
                Cameras = g.GroupBy(r => r.CameraId)
                    .Select(cg => new HotspotCameraDto
                    {
                        CameraId = cg.Key,
                        CameraName = cg.First().CameraName,
                        Count = cg.Count(),
                    })
                    .OrderByDescending(c => c.Count)
                    .ToList(),
            })
            .OrderByDescending(p => p.Count)
            .ToList();

        return Ok(new HotspotsResponse
        {
            From = fromUtc.AsUtc(),
            To = toUtc.AsUtc(),
            Points = points,
        });
    }

    private static IQueryable<DetectionEvent> WithGraph(IQueryable<DetectionEvent> query)
        => query
            .Include(e => e.Node)
            .Include(e => e.Camera).ThenInclude(c => c!.Location)
            .Include(e => e.Detections);
}
