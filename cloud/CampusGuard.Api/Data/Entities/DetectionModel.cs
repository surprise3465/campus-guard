namespace CampusGuard.Api.Data.Entities;

/// <summary>
/// 模型注册信息。TaskType 为自由字符串（如 weapon_detection / fire_smoke_detection），
/// LabelsJson 存该模型支持的类别列表；未来接入烟雾火灾等新模型无需改表结构。
/// </summary>
public class DetectionModel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string TaskType { get; set; } = string.Empty;
    public string? Format { get; set; }
    public string? Precision { get; set; }
    public string? InputSize { get; set; }
    public string LabelsJson { get; set; } = "[]";
    public string? Sha256 { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public ICollection<DetectionEvent> Events { get; set; } = new List<DetectionEvent>();
}
