namespace CampusGuard.Api.Data.Entities;

/// <summary>摄像头（Demo 阶段为构造的虚拟摄像头，逻辑上挂在某个 RK3588 节点下，绑定一个地点）。</summary>
public class Camera
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    /// <summary>节点上的通道号（0~3），节点内唯一。</summary>
    public int Channel { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Description { get; set; }

    public Guid NodeId { get; set; }
    public EdgeNode? Node { get; set; }

    public Guid LocationId { get; set; }
    public CampusLocation? Location { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ICollection<DetectionEvent> Events { get; set; } = new List<DetectionEvent>();
}
