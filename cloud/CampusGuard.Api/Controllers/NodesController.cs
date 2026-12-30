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
[Route("api/v1/nodes")]
public sealed class NodesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IOptions<CampusGuardOptions> _options;
    private readonly NodeConfigService _nodeConfig;

    public NodesController(AppDbContext db, IOptions<CampusGuardOptions> options, NodeConfigService nodeConfig)
    {
        _db = db;
        _options = options;
        _nodeConfig = nodeConfig;
    }

    [HttpGet]
    public async Task<ActionResult<List<NodeDto>>> List()
    {
        var now = DateTime.UtcNow;
        var nodes = await _db.Nodes.AsNoTracking().OrderBy(n => n.Name).ToListAsync();
        var counts = await _db.Cameras.AsNoTracking()
            .GroupBy(c => c.NodeId)
            .Select(g => new { NodeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.NodeId, x => x.Count);
        var latest = await GetLatestHeartbeatsAsync(nodes.Select(n => n.Id).ToList());

        return Ok(nodes
            .Select(n => ToDto(n, counts.GetValueOrDefault(n.Id), latest.GetValueOrDefault(n.Id), now))
            .ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<NodeDetailDto>> Get(Guid id)
    {
        var node = await _db.Nodes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id);
        if (node is null) return NotFound();

        var cameras = await _db.Cameras.AsNoTracking()
            .Include(c => c.Node)
            .Include(c => c.Location)
            .Where(c => c.NodeId == id)
            .OrderBy(c => c.Channel)
            .ToListAsync();
        var latest = await GetLatestHeartbeatsAsync([id]);
        var dto = ToDetailDto(node, cameras, latest.GetValueOrDefault(id), DateTime.UtcNow);
        return Ok(dto);
    }

    [HttpPost]
    public async Task<ActionResult<NodeDto>> Create(CreateNodeRequest req)
    {
        var now = DateTime.UtcNow;
        var node = new EdgeNode
        {
            Id = Guid.NewGuid(),
            Name = req.Name.Trim(),
            Description = req.Description?.Trim(),
            ConfidenceThreshold = req.ConfidenceThreshold,
            EventCooldownSeconds = req.EventCooldownSeconds,
            ConfigVersion = 1,
            ConfigUpdatedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Nodes.Add(node);
        await _db.SaveChangesAsync();

        var dto = ToDto(node, 0, null, now);
        return CreatedAtAction(nameof(Get), new { id = node.Id }, dto);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<NodeDto>> Update(Guid id, UpdateNodeRequest req)
    {
        var node = await _db.Nodes.FirstOrDefaultAsync(n => n.Id == id);
        if (node is null) return NotFound();

        node.Name = req.Name.Trim();
        node.Description = req.Description?.Trim();
        node.ConfidenceThreshold = req.ConfidenceThreshold;
        node.EventCooldownSeconds = req.EventCooldownSeconds;
        node.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        // 配置变化：递增版本并通知大屏/管理台（节点下次心跳会看到新的 configVersion）
        await _nodeConfig.BumpAsync(id, "node");

        var count = await _db.Cameras.CountAsync(c => c.NodeId == id);
        var latest = await GetLatestHeartbeatsAsync([id]);
        return Ok(ToDto(node, count, latest.GetValueOrDefault(id), DateTime.UtcNow));
    }

    /// <summary>查看节点的有效配置（管理台调试用；与下发给边缘侧的配置一致）。</summary>
    [HttpGet("{id:guid}/config")]
    public async Task<ActionResult<NodeConfigResponse>> GetConfig(Guid id)
    {
        var config = await _nodeConfig.GetConfigAsync(id);
        if (config is null) return NotFound();
        return Ok(config);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var node = await _db.Nodes.FirstOrDefaultAsync(n => n.Id == id);
        if (node is null) return NotFound();

        if (await _db.Cameras.AnyAsync(c => c.NodeId == id))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "节点仍绑定摄像头",
                detail: "请先解绑或删除该节点下的摄像头。");
        }

        if (await _db.Events.AnyAsync(e => e.NodeId == id))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "节点存在历史事件",
                detail: "为保证事件可追溯，存在事件的节点不能删除。");
        }

        _db.Nodes.Remove(node);
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>节点历史健康记录（最近的在前）。</summary>
    [HttpGet("{id:guid}/health")]
    public async Task<ActionResult<List<HealthDto>>> Health(Guid id, [FromQuery] int limit = 50)
    {
        if (!await _db.Nodes.AnyAsync(n => n.Id == id)) return NotFound();

        limit = Math.Clamp(limit, 1, 500);
        var rows = await _db.NodeHeartbeats.AsNoTracking()
            .Where(h => h.NodeId == id)
            .OrderByDescending(h => h.Id)
            .Take(limit)
            .ToListAsync();

        return Ok(rows.Select(DtoMapper.ToDto).ToList());
    }

    private async Task<Dictionary<Guid, NodeHeartbeat>> GetLatestHeartbeatsAsync(List<Guid> nodeIds)
    {
        if (nodeIds.Count == 0) return new();

        var maxIds = await _db.NodeHeartbeats.AsNoTracking()
            .Where(h => nodeIds.Contains(h.NodeId))
            .GroupBy(h => h.NodeId)
            .Select(g => g.Max(h => h.Id))
            .ToListAsync();
        if (maxIds.Count == 0) return new();

        var rows = await _db.NodeHeartbeats.AsNoTracking()
            .Where(h => maxIds.Contains(h.Id))
            .ToListAsync();
        return rows.ToDictionary(h => h.NodeId);
    }

    private NodeDto ToDto(EdgeNode node, int cameraCount, NodeHeartbeat? latest, DateTime now)
    {
        var online = node.LastHeartbeatAt.HasValue
            && (now - node.LastHeartbeatAt.Value).TotalSeconds <= _options.Value.NodeOfflineAfterSeconds;

        var status = !node.LastHeartbeatAt.HasValue
            ? "never_connected"
            : online ? "online" : "offline";

        return new NodeDto
        {
            Id = node.Id,
            Name = node.Name,
            Description = node.Description,
            CreatedAt = node.CreatedAt.AsUtc(),
            UpdatedAt = node.UpdatedAt.AsUtc(),
            LastHeartbeatAt = node.LastHeartbeatAt.AsUtc(),
            Online = online,
            Status = status,
            CameraCount = cameraCount,
            ConfidenceThreshold = node.ConfidenceThreshold,
            EventCooldownSeconds = node.EventCooldownSeconds,
            ConfigVersion = node.ConfigVersion,
            ConfigUpdatedAt = node.ConfigUpdatedAt.AsUtc(),
            LatestHealth = latest is null ? null : DtoMapper.ToDto(latest),
        };
    }

    private NodeDetailDto ToDetailDto(EdgeNode node, List<Camera> cameras, NodeHeartbeat? latest, DateTime now)
    {
        var online = node.LastHeartbeatAt.HasValue
            && (now - node.LastHeartbeatAt.Value).TotalSeconds <= _options.Value.NodeOfflineAfterSeconds;
        var status = !node.LastHeartbeatAt.HasValue
            ? "never_connected"
            : online ? "online" : "offline";

        return new NodeDetailDto
        {
            Id = node.Id,
            Name = node.Name,
            Description = node.Description,
            CreatedAt = node.CreatedAt.AsUtc(),
            UpdatedAt = node.UpdatedAt.AsUtc(),
            LastHeartbeatAt = node.LastHeartbeatAt.AsUtc(),
            Online = online,
            Status = status,
            CameraCount = cameras.Count,
            ConfidenceThreshold = node.ConfidenceThreshold,
            EventCooldownSeconds = node.EventCooldownSeconds,
            ConfigVersion = node.ConfigVersion,
            ConfigUpdatedAt = node.ConfigUpdatedAt.AsUtc(),
            LatestHealth = latest is null ? null : DtoMapper.ToDto(latest),
            Cameras = cameras.Select(DtoMapper.ToDto).ToList(),
        };
    }
}
