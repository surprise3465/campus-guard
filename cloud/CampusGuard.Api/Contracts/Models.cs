using System.ComponentModel.DataAnnotations;

namespace CampusGuard.Api.Contracts;

public sealed class ModelDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    /// <summary>任务类型，如 weapon_detection / fire_smoke_detection；未来新模型可自由扩展。</summary>
    public string TaskType { get; set; } = string.Empty;
    public string? Format { get; set; }
    public string? Precision { get; set; }
    public string? InputSize { get; set; }
    public List<string> Labels { get; set; } = new();
    public string? Sha256 { get; set; }
    public bool IsActive { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class ModelRequest
{
    [Required, MaxLength(128)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(64)]
    public string Version { get; set; } = string.Empty;

    [Required, MaxLength(64)]
    public string TaskType { get; set; } = string.Empty;

    [MaxLength(32)]
    public string? Format { get; set; }

    [MaxLength(32)]
    public string? Precision { get; set; }

    [MaxLength(32)]
    public string? InputSize { get; set; }

    public List<string>? Labels { get; set; }

    [MaxLength(64)]
    public string? Sha256 { get; set; }

    public bool IsActive { get; set; } = true;

    [MaxLength(512)]
    public string? Description { get; set; }
}

/// <summary>任务类型汇总，供前端动态生成筛选项（新增模型类型无需改前端硬编码）。</summary>
public sealed class TaskTypeDto
{
    public string TaskType { get; set; } = string.Empty;
    public List<string> Labels { get; set; } = new();
    public int ModelCount { get; set; }
}
