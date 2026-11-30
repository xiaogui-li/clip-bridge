using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace ClipBridge.Protocol;

/// <summary>
/// 发送端在线状态：由接收端根据心跳维护。
/// 每个字段显式标注 camelCase 序列化名，避免不同序列化配置下前端读到 undefined。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 13:58:36</since>
public sealed class SenderStatus
{
    /// <summary>获取发送端唯一标识。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:38</since>
    [JsonPropertyName("senderId")]
    public string SenderId { get; set; } = string.Empty;

    /// <summary>获取发送端机器名。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:40</since>
    [JsonPropertyName("machineName")]
    public string MachineName { get; set; } = string.Empty;

    /// <summary>获取发送端来源 IP。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:42</since>
    [JsonPropertyName("remoteIp")]
    public string RemoteIp { get; set; } = string.Empty;

    /// <summary>获取发送端上报的 ClipBridge 版本（三段式），空表示对端为旧版。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:10</since>
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>获取发送端接收服务监听端口，供互联升级回连；0 表示未上报。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:12</since>
    [JsonPropertyName("listenPort")]
    public int ListenPort { get; set; }

    /// <summary>获取最近一次心跳的 UTC 时间。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:44</since>
    [JsonPropertyName("lastSeenUtc")]
    public DateTime LastSeenUtc { get; set; }

    /// <summary>获取是否在线（由心跳新鲜度计算）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:46</since>
    [JsonPropertyName("isOnline")]
    public bool IsOnline { get; set; }
}

/// <summary>
/// 发送端注册中心（接收端单例）：按 SenderId 维护发送端列表，
/// 超过超时阈值未收到心跳的条目标记为离线。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 10:45:40</since>
public static class SenderRegistry
{
    private static readonly ConcurrentDictionary<string, SenderStatus> Entries = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>收到心跳时登记或刷新发送端状态。</summary>
    /// <param name="payload">心跳载荷。</param>
    /// <param name="remoteIp">来源 IP。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:42</since>
    public static void Touch(HeartbeatPayload payload, string remoteIp)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Entries.AddOrUpdate(payload.SenderId,
            _ => new SenderStatus
            {
                SenderId = payload.SenderId,
                MachineName = payload.MachineName,
                RemoteIp = remoteIp,
                Version = payload.Version,
                ListenPort = payload.ListenPort,
                LastSeenUtc = DateTime.UtcNow,
                IsOnline = true
            },
            (_, old) =>
            {
                old.MachineName = payload.MachineName;
                old.RemoteIp = remoteIp;
                old.Version = payload.Version;
                old.ListenPort = payload.ListenPort;
                old.LastSeenUtc = DateTime.UtcNow;
                old.IsOnline = true;
                return old;
            });
    }

    /// <summary>刷新所有条目的在线标记，超时未心跳者置为离线。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:44</since>
    public static void Refresh()
    {
        DateTime now = DateTime.UtcNow;
        foreach (SenderStatus entry in Entries.Values)
            entry.IsOnline = now - entry.LastSeenUtc <= Timeout;
    }

    /// <summary>
    /// 获取当前发送端列表的独立副本快照（供 API 输出）。
    /// 返回副本而非内部对象引用，避免心跳线程并发改写导致 API 输出字段与在线计数不一致。
    /// </summary>
    /// <returns>与内部状态解耦的快照列表。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:10:54</since>
    public static List<SenderStatus> Snapshot()
    {
        Refresh();
        return Entries.Values
            .OrderBy(e => e.MachineName)
            .Select(e => new SenderStatus
            {
                SenderId = e.SenderId,
                MachineName = e.MachineName,
                RemoteIp = e.RemoteIp,
                Version = e.Version,
                ListenPort = e.ListenPort,
                LastSeenUtc = e.LastSeenUtc,
                IsOnline = e.IsOnline
            })
            .ToList();
    }
}
