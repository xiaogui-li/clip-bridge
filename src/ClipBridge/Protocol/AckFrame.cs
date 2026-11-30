using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ClipBridge.Protocol;

/// <summary>
/// ACK 确认帧：magic(4) | version(1) | type(1) | seq(4) | status(1) | hmac(32)，固定 43 字节。
/// 接收端每收到一个分片即回 ACK，发送端收到 ACK 后才继续下一片。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:58:54</since>
public sealed class AckFrame
{
    /// <summary>获取被确认分片的序号。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:56</since>
    public uint Sequence { get; init; }

    /// <summary>获取状态码：0=成功，非 0=失败原因码。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:58</since>
    public byte Status { get; init; }

    /// <summary>将 ACK 帧序列化为固定长度字节。</summary>
    /// <param name="key">共享密钥字节。</param>
    /// <returns>43 字节 ACK 帧。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:00</since>
    public byte[] Serialize(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        byte[] buffer = new byte[ProtocolConstants.AckLength];
        ProtocolConstants.Magic.CopyTo(buffer, 0);
        buffer[4] = ProtocolConstants.Version;
        buffer[5] = (byte)PayloadType.Ack;
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(6, 4), Sequence);
        buffer[10] = Status;
        byte[] hmac = HMACSHA256.HashData(key, buffer.AsSpan(0, 11));
        hmac.CopyTo(buffer, 11);
        return buffer;
    }

    /// <summary>从网络流读取并校验一个 ACK 帧。</summary>
    /// <param name="stream">网络流。</param>
    /// <param name="key">共享密钥字节。</param>
    /// <returns>解析出的 ACK 帧。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:02</since>
    public static async Task<AckFrame> ReadFromAsync(Stream stream, byte[] key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(key);
        byte[] buffer = new byte[ProtocolConstants.AckLength];
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct).ConfigureAwait(false);
            if (n == 0)
                throw new EndOfStreamException("等待 ACK 时连接关闭");
            read += n;
        }
        if (!buffer.AsSpan(0, 4).SequenceEqual(ProtocolConstants.Magic))
            throw new InvalidDataException("ACK 帧魔数不匹配");
        if (buffer[4] != ProtocolConstants.Version || (PayloadType)buffer[5] != PayloadType.Ack)
            throw new InvalidDataException("ACK 帧类型非法");
        byte[] expected = HMACSHA256.HashData(key, buffer.AsSpan(0, 11));
        if (!CryptographicOperations.FixedTimeEquals(expected, buffer.AsSpan(11, ProtocolConstants.HmacLength)))
            throw new InvalidDataException("ACK 帧 HMAC 校验失败");
        return new AckFrame
        {
            Sequence = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(6, 4)),
            Status = buffer[10]
        };
    }
}
