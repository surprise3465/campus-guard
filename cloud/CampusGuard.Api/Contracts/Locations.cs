using System.ComponentModel.DataAnnotations;

namespace CampusGuard.Api.Contracts;

public sealed class LocationDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>归一化坐标 0~1（相对校园平面图）。</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int CameraCount { get; set; }
}

public sealed class LocationRequest
{
    [Required, MaxLength(128)]
    public string Name { get; set; } = string.Empty;

    [Range(0, 1)]
    public double X { get; set; }

    [Range(0, 1)]
    public double Y { get; set; }

    [MaxLength(512)]
    public string? Description { get; set; }
}
