using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CampusGuard.Api.Services;

/// <summary>
/// 节点配置分发：生成有效配置（节点设置 + 摄像头 + 启用模型），
/// 并在配置变化时递增 configVersion、广播 NodeConfigChanged。
/// </summary>
public sealed class NodeConfigService
{
    private readonly AppDbContext _db;
    private readonly RealtimeNotifier _notifier;

    public NodeConfigService(AppDbContext db, RealtimeNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    public async Task<NodeConfigResponse?> GetConfigAsync(Guid nodeId, CancellationToken ct = default)
    {
        var node = await _db.Nodes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node is null) return null;

        var cameras = await _db.Cameras.AsNoTracking()
            .Include(c => c.Location)
            .Where(c => c.NodeId == nodeId)
            .OrderBy(c => c.Channel)
            .ToListAsync(ct);

        var models = await _db.Models.AsNoTracking()
            .Where(m => m.IsActive)
            .OrderBy(m => m.TaskType)
            .ThenBy(m => m.Name)
            .ThenBy(m => m.Version)
            .ToListAsync(ct);

        return new NodeConfigResponse
        {
            NodeId = node.Id,
            NodeName = node.Name,
            ConfigVersion = node.ConfigVersion,
            UpdatedAt = node.ConfigUpdatedAt.AsUtc(),
            ConfidenceThreshold = node.ConfidenceThreshold,
            EventCooldownSeconds = node.EventCooldownSeconds,
            Cameras = cameras.Select(c => new NodeConfigCamera
            {
                CameraId = c.Id,
                Name = c.Name,
                IpAddress = c.IpAddress,
                Channel = c.Channel,
                Enabled = c.Enabled,
                Location = new NodeConfigLocation
                {
                    Id = c.LocationId,
                    Name = c.Location?.Name ?? string.Empty,
                    X = c.Location?.X ?? 0,
                    Y = c.Location?.Y ?? 0,
                },
            }).ToList(),
            Models = models.Select(DtoMapper.ToConfigModel).ToList(),
        };
    }

    /// <summary>递增指定节点配置版本并广播。</summary>
    public async Task BumpAsync(Guid nodeId, string reason, CancellationToken ct = default)
    {
        var node = await _db.Nodes.FirstOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node is null) return;

        node.ConfigVersion++;
        node.ConfigUpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        await _notifier.NodeConfigChangedAsync(new NodeConfigChangedEvent
        {
            NodeId = node.Id,
            ConfigVersion = node.ConfigVersion,
            Reason = reason,
            ChangedAt = node.ConfigUpdatedAt.AsUtc(),
        }, ct);
    }

    public async Task BumpManyAsync(IEnumerable<Guid> nodeIds, string reason, CancellationToken ct = default)
    {
        foreach (var id in nodeIds.Distinct()) await BumpAsync(id, reason, ct);
    }

    /// <summary>地点坐标变化会影响该地点下所有摄像头所属节点的配置。</summary>
    public async Task BumpForLocationAsync(Guid locationId, string reason, CancellationToken ct = default)
    {
        var nodeIds = await _db.Cameras.AsNoTracking()
            .Where(c => c.LocationId == locationId)
            .Select(c => c.NodeId)
            .Distinct()
            .ToListAsync(ct);
        await BumpManyAsync(nodeIds, reason, ct);
    }

    /// <summary>模型目录是全局配置，任何模型变化都影响所有节点的有效配置。</summary>
    public async Task BumpAllAsync(string reason, CancellationToken ct = default)
    {
        var nodes = await _db.Nodes.ToListAsync(ct);
        if (nodes.Count == 0) return;

        var now = DateTime.UtcNow;
        foreach (var node in nodes)
        {
            node.ConfigVersion++;
            node.ConfigUpdatedAt = now;
        }
        await _db.SaveChangesAsync(ct);

        foreach (var node in nodes)
        {
            await _notifier.NodeConfigChangedAsync(new NodeConfigChangedEvent
            {
                NodeId = node.Id,
                ConfigVersion = node.ConfigVersion,
                Reason = reason,
                ChangedAt = now.AsUtc(),
            }, ct);
        }
    }
}
