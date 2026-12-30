namespace CampusGuard.Api.Data.Entities;

/// <summary>校园地点/地图点位。X/Y 为归一化坐标（0~1，相对校园平面图），供地图热点使用。</summary>
public class CampusLocation
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ICollection<Camera> Cameras { get; set; } = new List<Camera>();
}
