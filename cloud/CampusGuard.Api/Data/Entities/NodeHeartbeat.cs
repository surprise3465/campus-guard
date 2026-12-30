namespace CampusGuard.Api.Data.Entities;

/// <summary>节点心跳与健康快照（历史表，可按节点查最近 N 条做趋势）。</summary>
public class NodeHeartbeat
{
    public long Id { get; set; }
    public Guid NodeId { get; set; }
    public EdgeNode? Node { get; set; }

    public DateTime Timestamp { get; set; }
    public double? CpuUsagePercent { get; set; }
    public double? NpuUsagePercent { get; set; }
    public double? TemperatureC { get; set; }
    public double? MemoryUsagePercent { get; set; }
    public long? UptimeSeconds { get; set; }
    public double? InferenceFps { get; set; }
    public int? PendingUploads { get; set; }
    public string? AgentVersion { get; set; }
    public string? ExtraJson { get; set; }
}
