using System.Text;
using System.Text.Json;

namespace ClipBridge.Protocol;

/// <summary>
/// 心跳载荷：发送端标识、机器名、时间戳。用 JSON 序列化，便于后续扩展字段。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 10:45:14</since>
public sealed class HeartbeatPayload
{
    /// <summary>获取发送端唯一标识（机器名 + 进程启动时间哈希）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:16</since>
    public string SenderId { get; set; } = string.Empty;

    /// <summary>获取发送端机器名。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:18</since>
    public string MachineName { get; set; } = string.Empty;

    /// <summary>获取发送时的 UTC 时间戳（Unix 毫秒）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:20</since>
    public long TimestampMs { get; set; }

    /// <summary>序列化为 UTF-8 字节。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:22</since>
    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this);

    /// <summary>从 UTF-8 字节反序列化，格式非法时抛异常。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:24</since>
    public static HeartbeatPayload FromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return JsonSerializer.Deserialize<HeartbeatPayload>(data)
               ?? throw new InvalidDataException("heartbeat payload 反序列化为空");
    }

    /// <summary>生成当前机器的心跳载荷。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:26</since>
    public static HeartbeatPayload CreateCurrent(string senderId) => new()
    {
        SenderId = senderId,
        MachineName = Environment.MachineName,
        TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
    };
}
