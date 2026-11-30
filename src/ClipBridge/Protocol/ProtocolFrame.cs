using System.Buffers.Binary;
using System.Security.Cryptography;

namespace ClipBridge.Protocol;

/// <summary>
/// 协议帧的序列化/反序列化与 HMAC-SHA256 校验。
/// 帧布局：magic(4) | version(1) | type(1) | typeTag(1) | seq(4) | payloadLength(4) | payload(N) | hmac(32)
/// HMAC 覆盖从 magic 起始到 payload 结束的全部字节。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:58:38</since>
public sealed class ProtocolFrame
{
    /// <summary>获取载荷类型。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:40</since>
    public PayloadType Type { get; init; }

    /// <summary>获取子类型标签（预留给同类型下的细化格式，当前为 0）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:42</since>
    public byte TypeTag { get; init; }

    /// <summary>获取分片序号。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:44</since>
    public uint Sequence { get; init; }

    /// <summary>获取载荷字节。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:46</since>
    public byte[] Payload { get; init; } = [];

    /// <summary>
    /// 将当前帧序列化为字节数组，并附加 HMAC-SHA256 摘要。
    /// </summary>
    /// <param name="key">共享密钥的 UTF-8 字节。</param>
    /// <returns>可直接写入网络流的完整帧字节。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:48</since>
    public byte[] Serialize(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Payload.Length > ProtocolConstants.MaxPayloadLength)
            throw new ArgumentException($"payload 超过单帧上限 {ProtocolConstants.MaxPayloadLength}", nameof(Payload));

        int total = ProtocolConstants.HeaderLength + Payload.Length + ProtocolConstants.HmacLength;
        byte[] buffer = new byte[total];
        ProtocolConstants.Magic.CopyTo(buffer, 0);
        buffer[4] = ProtocolConstants.Version;
        buffer[5] = (byte)Type;
        buffer[6] = TypeTag;
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(7, 4), Sequence);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(11, 4), Payload.Length);
        Payload.CopyTo(buffer, ProtocolConstants.HeaderLength);

        int signedLength = ProtocolConstants.HeaderLength + Payload.Length;
        byte[] hmac = HMACSHA256.HashData(key, buffer.AsSpan(0, signedLength));
        hmac.CopyTo(buffer, signedLength);
        return buffer;
    }

    /// <summary>
    /// 从网络流读取并解析一帧，先验魔数与版本，再验 HMAC。
    /// </summary>
    /// <param name="stream">已建立的网络流。</param>
    /// <param name="key">共享密钥的 UTF-8 字节。</param>
    /// <returns>解析成功的帧；校验失败抛出 <see cref="InvalidDataException"/>。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:50</since>
    public static async Task<ProtocolFrame> ReadFromAsync(Stream stream, byte[] key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(key);

        byte[] header = new byte[ProtocolConstants.HeaderLength];
        await ReadExactlyAsync(stream, header, ct).ConfigureAwait(false);

        if (!header.AsSpan(0, 4).SequenceEqual(ProtocolConstants.Magic))
            throw new InvalidDataException("帧魔数不匹配");
        if (header[4] != ProtocolConstants.Version)
            throw new InvalidDataException($"不支持的协议版本 {header[4]}");

        int payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(11, 4));
        if (payloadLength < 0 || payloadLength > ProtocolConstants.MaxPayloadLength)
            throw new InvalidDataException($"非法的 payload 长度 {payloadLength}");

        byte[] body = new byte[payloadLength + ProtocolConstants.HmacLength];
        await ReadExactlyAsync(stream, body, ct).ConfigureAwait(false);

        int signedLength = ProtocolConstants.HeaderLength + payloadLength;
        byte[] fullFrame = new byte[signedLength + ProtocolConstants.HmacLength];
        header.CopyTo(fullFrame, 0);
        body.CopyTo(fullFrame, ProtocolConstants.HeaderLength);

        byte[] expected = HMACSHA256.HashData(key, fullFrame.AsSpan(0, signedLength));
        if (!CryptographicOperations.FixedTimeEquals(expected, fullFrame.AsSpan(signedLength, ProtocolConstants.HmacLength)))
            throw new InvalidDataException("HMAC 校验失败：密钥不一致或帧被篡改");

        byte[] payload = new byte[payloadLength];
        body.AsSpan(0, payloadLength).CopyTo(payload);

        return new ProtocolFrame
        {
            Type = (PayloadType)header[5],
            TypeTag = header[6],
            Sequence = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(7, 4)),
            Payload = payload
        };
    }

    /// <summary>
    /// 精确读取指定长度的字节，流提前关闭时抛异常而非静默返回。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:52</since>
    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct).ConfigureAwait(false);
            if (n == 0)
                throw new EndOfStreamException($"连接提前关闭：期望 {buffer.Length} 字节，实际读到 {read} 字节");
            read += n;
        }
    }
}
