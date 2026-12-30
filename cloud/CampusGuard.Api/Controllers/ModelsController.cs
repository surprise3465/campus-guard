using CampusGuard.Api.Contracts;
using CampusGuard.Api.Data;
using CampusGuard.Api.Data.Entities;
using CampusGuard.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusGuard.Api.Controllers;

[ApiController]
[Route("api/v1/models")]
public sealed class ModelsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly NodeConfigService _nodeConfig;

    public ModelsController(AppDbContext db, NodeConfigService nodeConfig)
    {
        _db = db;
        _nodeConfig = nodeConfig;
    }

    [HttpGet]
    public async Task<ActionResult<List<ModelDto>>> List([FromQuery] string? taskType, [FromQuery] bool? isActive)
    {
        var query = _db.Models.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(taskType)) query = query.Where(m => m.TaskType == taskType);
        if (isActive.HasValue) query = query.Where(m => m.IsActive == isActive.Value);

        var models = await query
            .OrderBy(m => m.TaskType)
            .ThenBy(m => m.Name)
            .ThenByDescending(m => m.UpdatedAt)
            .ToListAsync();

        return Ok(models.Select(DtoMapper.ToDto).ToList());
    }

    [HttpGet("task-types")]
    public async Task<ActionResult<List<TaskTypeDto>>> ListTaskTypes()
    {
        var models = await _db.Models.AsNoTracking().ToListAsync();
        var result = models
            .GroupBy(m => m.TaskType)
            .Select(g => new TaskTypeDto
            {
                TaskType = g.Key,
                ModelCount = g.Count(),
                Labels = g.SelectMany(m => DtoMapper.ParseLabels(m.LabelsJson))
                    .Distinct()
                    .OrderBy(l => l)
                    .ToList(),
            })
            .OrderBy(t => t.TaskType)
            .ToList();

        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ModelDto>> Get(Guid id)
    {
        var model = await _db.Models.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id);
        if (model is null) return NotFound();
        return Ok(DtoMapper.ToDto(model));
    }

    [HttpPost]
    public async Task<ActionResult<ModelDto>> Create(ModelRequest req)
    {
        var name = req.Name.Trim();
        var version = req.Version.Trim();
        if (await _db.Models.AnyAsync(m => m.Name == name && m.Version == version))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "模型已存在",
                detail: $"模型 {name} / {version} 已注册。");
        }

        var now = DateTime.UtcNow;
        var model = new DetectionModel
        {
            Id = Guid.NewGuid(),
            Name = name,
            Version = version,
            TaskType = req.TaskType.Trim(),
            Format = req.Format?.Trim(),
            Precision = req.Precision?.Trim(),
            InputSize = req.InputSize?.Trim(),
            LabelsJson = DtoMapper.SerializeLabels(req.Labels),
            Sha256 = req.Sha256?.Trim(),
            IsActive = req.IsActive,
            Description = req.Description?.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Models.Add(model);
        await _db.SaveChangesAsync();
        await _nodeConfig.BumpAllAsync("models");
        return CreatedAtAction(nameof(Get), new { id = model.Id }, DtoMapper.ToDto(model));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ModelDto>> Update(Guid id, ModelRequest req)
    {
        var model = await _db.Models.FirstOrDefaultAsync(m => m.Id == id);
        if (model is null) return NotFound();

        var name = req.Name.Trim();
        var version = req.Version.Trim();
        if (await _db.Models.AnyAsync(m => m.Id != id && m.Name == name && m.Version == version))
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "模型已存在",
                detail: $"模型 {name} / {version} 已注册。");
        }

        model.Name = name;
        model.Version = version;
        model.TaskType = req.TaskType.Trim();
        model.Format = req.Format?.Trim();
        model.Precision = req.Precision?.Trim();
        model.InputSize = req.InputSize?.Trim();
        model.LabelsJson = DtoMapper.SerializeLabels(req.Labels);
        model.Sha256 = req.Sha256?.Trim();
        model.IsActive = req.IsActive;
        model.Description = req.Description?.Trim();
        model.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _nodeConfig.BumpAllAsync("models");
        return Ok(DtoMapper.ToDto(model));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var model = await _db.Models.FirstOrDefaultAsync(m => m.Id == id);
        if (model is null) return NotFound();

        // 事件的 ModelId 会被置空（OnDelete SetNull），事件中的模型名称/版本快照仍保留
        _db.Models.Remove(model);
        await _db.SaveChangesAsync();
        await _nodeConfig.BumpAllAsync("models");
        return NoContent();
    }
}
