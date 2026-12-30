namespace CampusGuard.Api.Options;

public sealed class CampusGuardOptions
{
    public const string SectionName = "CampusGuard";

    /// <summary>单个 RK3588 节点最多绑定的摄像头数（Demo 阶段 1 对 1~4，默认按上限 4 约束）。</summary>
    public int MaxCamerasPerNode { get; set; } = 4;

    /// <summary>超过该秒数未收到心跳即判定离线。</summary>
    public int NodeOfflineAfterSeconds { get; set; } = 30;

    /// <summary>单张事件快照最大字节数（默认 5 MB）。</summary>
    public long MaxSnapshotBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>节点状态巡检周期（秒），用于发现心跳超时离线并推送 SignalR。</summary>
    public int NodeMonitorIntervalSeconds { get; set; } = 2;
}
