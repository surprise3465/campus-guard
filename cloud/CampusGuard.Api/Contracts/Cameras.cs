using System.ComponentModel.DataAnnotations;

namespace CampusGuard.Api.Contracts;

public sealed class CameraDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public int Channel { get; set; }
    public bool Enabled { get; set; }
    public string? Description { get; set; }
    public Guid NodeId { get; set; }
    public string NodeName { get; set; } = string.Empty;
    public Guid LocationId { get; set; }
    public string LocationName { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class CameraRequest
{
    [Required, MaxLength(128)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(64)]
    public string IpAddress { get; set; } = string.Empty;

    [Required]
    public Guid NodeId { get; set; }

    [Required]
    public Guid LocationId { get; set; }

    [Range(0, 1024)]
    public int Channel { get; set; }

    public bool Enabled { get; set; } = true;

    [MaxLength(512)]
    public string? Description { get; set; }
}
