using Microsoft.AspNetCore.SignalR;

namespace CampusGuard.Api.Hubs;

/// <summary>
/// 前端实时通知 Hub（大屏 / 管理台订阅）。
/// 服务端主动推送的事件：EventCreated / EventReviewed / EventDeleted /
/// NodeStatusChanged / NodeHeartbeat / NodeConfigChanged。
/// 边缘节点配置通过心跳 configVersion + GET /api/v1/ingest/nodes/{id}/config 拉取，
/// 不依赖 SignalR 连接（断网也能用本地缓存运行）。
/// </summary>
public sealed class AlertsHub : Hub
{
}
