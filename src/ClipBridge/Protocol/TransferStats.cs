using System.Text.Json.Serialization;

namespace ClipBridge.Protocol;

/// <summary>
/// 传输统计快照：累计接收/发送的次数、字节数与最近时间。
/// 属性显式标注 camelCase，避免受序列化配置影响导致前端读不到字段。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:28:13</since>
public sealed class TransferStatsSnapshot
{
    /// <summary>成功写入剪贴板的次数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:16</since>
    [JsonPropertyName("receiveCount")]
    public long ReceiveCount { get; set; }

    /// <summary>累计接收的字节数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:18</since>
    [JsonPropertyName("receiveBytes")]
    public long ReceiveBytes { get; set; }

    /// <summary>最近一次成功接收的 UTC 时间，未接收过为 null。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:20</since>
    [JsonPropertyName("lastReceiveUtc")]
    public DateTime? LastReceiveUtc { get; set; }

    /// <summary>成功发送的次数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:22</since>
    [JsonPropertyName("sendCount")]
    public long SendCount { get; set; }

    /// <summary>累计发送的字节数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:24</since>
    [JsonPropertyName("sendBytes")]
    public long SendBytes { get; set; }

    /// <summary>最近一次成功发送的 UTC 时间，未发送过为 null。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:26</since>
    [JsonPropertyName("lastSendUtc")]
    public DateTime? LastSendUtc { get; set; }
}

/// <summary>
/// 进程内传输统计：接收端写入剪贴板与发送端发送成功时分别累计次数与字节数。
/// UI 模式下两端同进程，可直接用静态实例汇总；CLI 模式各进程独立统计。
/// 进程重启后归零，符合"本次运行监控"的定位。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:28:28</since>
public static class TransferStats
{
    private static readonly object Gate = new();
    private static long _receiveCount;
    private static long _receiveBytes;
    private static long _sendCount;
    private static long _sendBytes;
    private static DateTime? _lastReceiveUtc;
    private static DateTime? _lastSendUtc;

    /// <summary>记录一次成功接收（写入剪贴板）。</summary>
    /// <param name="bytes">本次接收的字节数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:30</since>
    public static void RecordReceive(int bytes)
    {
        lock (Gate)
        {
            _receiveCount++;
            _receiveBytes += bytes;
            _lastReceiveUtc = DateTime.UtcNow;
        }
    }

    /// <summary>记录一次成功发送。</summary>
    /// <param name="bytes">本次发送的字节数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:32</since>
    public static void RecordSend(int bytes)
    {
        lock (Gate)
        {
            _sendCount++;
            _sendBytes += bytes;
            _lastSendUtc = DateTime.UtcNow;
        }
    }

    /// <summary>获取当前累计统计的独立副本。</summary>
    /// <returns>统计快照。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:34</since>
    public static TransferStatsSnapshot Snapshot()
    {
        lock (Gate)
        {
            return new TransferStatsSnapshot
            {
                ReceiveCount = _receiveCount,
                ReceiveBytes = _receiveBytes,
                LastReceiveUtc = _lastReceiveUtc,
                SendCount = _sendCount,
                SendBytes = _sendBytes,
                LastSendUtc = _lastSendUtc
            };
        }
    }
}
