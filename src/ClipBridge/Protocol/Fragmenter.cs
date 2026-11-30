using System.Text;

namespace ClipBridge.Protocol;

/// <summary>
/// 分片与重组：把大内容切成不超过单帧上限的片段，接收端按 seq 重组。
/// 仅接受从 0 开始、连续无缺的序号，缺片时拒绝重组，避免半截内容落盘。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:59:04</since>
public static class Fragmenter
{
    /// <summary>把字节数组切分为分片列表。</summary>
    /// <param name="data">原始内容。</param>
    /// <param name="type">载荷类型。</param>
    /// <returns>按序号递增排列的帧列表；空内容返回单个空 payload 帧。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:06</since>
    public static List<ProtocolFrame> Split(byte[] data, PayloadType type)
    {
        ArgumentNullException.ThrowIfNull(data);
        List<ProtocolFrame> frames = [];
        if (data.Length == 0)
        {
            frames.Add(new ProtocolFrame { Type = type, Sequence = 0, Payload = [] });
            return frames;
        }
        int offset = 0;
        uint seq = 0;
        while (offset < data.Length)
        {
            int length = Math.Min(ProtocolConstants.MaxPayloadLength, data.Length - offset);
            byte[] part = new byte[length];
            Array.Copy(data, offset, part, 0, length);
            frames.Add(new ProtocolFrame { Type = type, Sequence = seq, Payload = part });
            offset += length;
            seq++;
        }
        return frames;
    }

    /// <summary>把字符串按 UTF-8 编码后切分为帧。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:08</since>
    public static List<ProtocolFrame> SplitText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Split(Encoding.UTF8.GetBytes(text), PayloadType.Text);
    }

    /// <summary>
    /// 校验分片序列完整性：序号必须从 0 连续到 count-1，且类型一致。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:10</since>
    public static bool IsComplete(IReadOnlyDictionary<uint, ProtocolFrame> pieces, int expectedCount, PayloadType type)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        if (pieces.Count != expectedCount)
            return false;
        for (uint i = 0; i < expectedCount; i++)
        {
            if (!pieces.TryGetValue(i, out ProtocolFrame? frame) || frame.Type != type)
                return false;
        }
        return true;
    }

    /// <summary>按序号拼接分片为原始字节。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:12</since>
    public static byte[] Combine(IReadOnlyDictionary<uint, ProtocolFrame> pieces, int expectedCount)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        using MemoryStream ms = new();
        for (uint i = 0; i < expectedCount; i++)
        {
            if (!pieces.TryGetValue(i, out ProtocolFrame? frame))
                throw new InvalidDataException($"缺少分片 {i}");
            ms.Write(frame.Payload);
        }
        return ms.ToArray();
    }
}
