using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Data.Entities;
using CampusGuard.Api.Options;
using CampusGuard.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusGuard.Api.Controllers;

[ApiController]
[Route("api/v1/cameras")]
public sealed class CamerasController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IOptions<CampusGuardOptions> _options;
    private readonly NodeConfigService _nodeConfig;

    public CamerasController(AppDbContext db, IOptions<CampusGuardOptions> options, NodeConfigService nodeConfig)
    {
        _db = db;
        _options = options;
        _nodeConfig = nodeConfig;
    }

    [HttpGet]
    public async Task<ActionResult<List<CameraDto>>> List([FromQuery] Guid? nodeId, [FromQuery] Guid? locationId)
    {
        var query = _db.Cameras.AsNoTracking()
            .Include(c => c.Node)
            .Include(c => c.Location)
            .AsQueryable();

        if (nodeId.HasValue) query = query.Where(c => c.NodeId == nodeId.Value);
        if (locationId.HasValue) query = query.Where(c => c.LocationId == locationId.Value);

        var cameras = await query
            .OrderBy(c => c.Node!.Name)
            .ThenBy(c => c.Channel)
            .ThenBy(c => c.Name)
            .ToListAsync();

        return Ok(cameras.Select(DtoMapper.ToDto).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CameraDto>> Get(Guid id)
    {
        var camera = await LoadAsync(id, asTracking: false);
        if (camera is null) return NotFound();
        return Ok(DtoMapper.ToDto(camera));
    }

    [HttpPost]
    public async Task<ActionResult<CameraDto>> Create(CameraRequest req)
    {
        var (status, error) = await ValidateAssignmentAsync(req.NodeId, req.LocationId, req.Channel, null);
        if (error is not null) return Problem(statusCode: status, title: "摄像头配置无效", detail: error);

        var now = DateTime.UtcNow;
        var camera = new Camera
        {
            Id = Guid.NewGuid(),
            Name = req.Name.Trim(),
            IpAddress = req.IpAddress.Trim(),
            Channel = req.Channel,
            Enabled = req.Enabled,
            Description = req.Description?.Trim(),
            NodeId = req.NodeId,
            LocationId = req.LocationId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Cameras.Add(camera);
        await _db.SaveChangesAsync();
        await _nodeConfig.BumpAsync(camera.NodeId, "camera");

        var created = await LoadAsync(camera.Id, asTracking: false);
        return CreatedAtAction(nameof(Get), new { id = camera.Id }, DtoMapper.ToDto(created!));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<CameraDto>> Update(Guid id, CameraRequest req)
    {
        var camera = await _db.Cameras.FirstOrDefaultAsync(c => c.Id == id);
        if (camera is null) return NotFound();

        var (status, error) = await ValidateAssignmentAsync(req.NodeId, req.LocationId, req.Channel, id);
        if (error is not null) return Problem(statusCode: status, title: "摄像头配置无效", detail: error);

        var oldNodeId = camera.NodeId;
        camera.Name = req.Name.Trim();
        camera.IpAddress = req.IpAddress.Trim();
        camera.Channel = req.Channel;
        camera.Enabled = req.Enabled;
        camera.Description = req.Description?.Trim();
        camera.NodeId = req.NodeId;
        camera.LocationId = req.LocationId;
        camera.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        await _nodeConfig.BumpManyAsync([oldNodeId, camera.NodeId], "camera");

        var updated = await LoadAsync(id, asTracking: false);
        return Ok(DtoMapper.ToDto(updated!));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var camera = await _db.Cameras.FirstOrDefaultAsync(c => c.Id == id);
        if (camera is null) return NotFound();

        if (await _db.Events.AnyAsync(e => e.CameraId == id))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "摄像头存在历史事件",
                detail: "为保证事件可追溯，存在事件的摄像头不能删除；可改为禁用（enabled=false）。");
        }

        var nodeId = camera.NodeId;
        _db.Cameras.Remove(camera);
        await _db.SaveChangesAsync();
        await _nodeConfig.BumpAsync(nodeId, "camera");
        return NoContent();
    }

    private Task<Camera?> LoadAsync(Guid id, bool asTracking)
    {
        var query = _db.Cameras
            .Include(c => c.Node)
            .Include(c => c.Location)
            .AsQueryable();
        if (!asTracking) query = query.AsNoTracking();
        return query.FirstOrDefaultAsync(c => c.Id == id);
    }

    /// <summary>校验节点/地点存在、单节点摄像头数量上限（默认 4）与通道唯一。</summary>
    private async Task<(int Status, string? Error)> ValidateAssignmentAsync(
        Guid nodeId, Guid locationId, int channel, Guid? excludeCameraId)
    {
        if (!await _db.Nodes.AnyAsync(n => n.Id == nodeId))
        {
            return (StatusCodes.Status400BadRequest, "nodeId 对应的节点不存在");
        }

        if (!await _db.Locations.AnyAsync(l => l.Id == locationId))
        {
            return (StatusCodes.Status400BadRequest, "locationId 对应的地点不存在");
        }

        var max = _options.Value.MaxCamerasPerNode;
        var siblings = _db.Cameras.Where(c => c.NodeId == nodeId);
        if (excludeCameraId.HasValue)
        {
            siblings = siblings.Where(c => c.Id != excludeCameraId.Value);
        }

        if (await siblings.CountAsync() >= max)
        {
            return (StatusCodes.Status409Conflict, $"该节点已绑定 {max} 个摄像头，达到上限（最多 {max} 路）");
        }

        if (await siblings.AnyAsync(c => c.Channel == channel))
        {
            return (StatusCodes.Status409Conflict, $"该节点下通道号 {channel} 已被其他摄像头占用");
        }

        return (StatusCodes.Status200OK, null);
    }
}
