using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Data.Entities;
using CampusGuard.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusGuard.Api.Controllers;

[ApiController]
[Route("api/v1/locations")]
public sealed class LocationsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly NodeConfigService _nodeConfig;

    public LocationsController(AppDbContext db, NodeConfigService nodeConfig)
    {
        _db = db;
        _nodeConfig = nodeConfig;
    }

    [HttpGet]
    public async Task<ActionResult<List<LocationDto>>> List()
    {
        var locations = await _db.Locations.AsNoTracking().OrderBy(l => l.Name).ToListAsync();
        var counts = await _db.Cameras.AsNoTracking()
            .GroupBy(c => c.LocationId)
            .Select(g => new { LocationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.LocationId, x => x.Count);

        return Ok(locations.Select(l => DtoMapper.ToDto(l, counts.GetValueOrDefault(l.Id))).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<LocationDto>> Get(Guid id)
    {
        var location = await _db.Locations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (location is null) return NotFound();

        var count = await _db.Cameras.CountAsync(c => c.LocationId == id);
        return Ok(DtoMapper.ToDto(location, count));
    }

    [HttpPost]
    public async Task<ActionResult<LocationDto>> Create(LocationRequest req)
    {
        var now = DateTime.UtcNow;
        var location = new CampusLocation
        {
            Id = Guid.NewGuid(),
            Name = req.Name.Trim(),
            X = req.X,
            Y = req.Y,
            Description = req.Description?.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Locations.Add(location);
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = location.Id }, DtoMapper.ToDto(location, 0));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<LocationDto>> Update(Guid id, LocationRequest req)
    {
        var location = await _db.Locations.FirstOrDefaultAsync(x => x.Id == id);
        if (location is null) return NotFound();

        location.Name = req.Name.Trim();
        location.X = req.X;
        location.Y = req.Y;
        location.Description = req.Description?.Trim();
        location.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        // 地点坐标变化会影响该地点下摄像头所属节点的配置（地图坐标随配置下发）
        await _nodeConfig.BumpForLocationAsync(id, "location");

        var count = await _db.Cameras.CountAsync(c => c.LocationId == id);
        return Ok(DtoMapper.ToDto(location, count));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var location = await _db.Locations.FirstOrDefaultAsync(x => x.Id == id);
        if (location is null) return NotFound();

        if (await _db.Cameras.AnyAsync(c => c.LocationId == id))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "地点仍被摄像头引用",
                detail: "请先解绑或删除该地点下的摄像头。");
        }

        _db.Locations.Remove(location);
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
