namespace CampusGuard.Api.Data.Entities;

/// <summary>单条检测框。bbox 为归一化 [x, y, w, h]（0~1，相对原始帧）。</summary>
public class DetectionBox
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public DetectionEvent? Event { get; set; }

    public int? TrackId { get; set; }
    public int? ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public double BBoxX { get; set; }
    public double BBoxY { get; set; }
    public double BBoxW { get; set; }
    public double BBoxH { get; set; }
}
