namespace ClipBridge.Protocol;

/// <summary>
/// 协议常量：帧标识、版本、类型枚举与长度上限。
/// 帧格式：magic(4) | version(1) | type(1) | typeTag(1) | seq(4) | payloadLength(4) | payload(N) | hmac(32)
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:58:12</since>
public static class ProtocolConstants
{
    /// <summary>帧起始魔数，固定 4 字节。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:14</since>
    public static readonly byte[] Magic = [0x43, 0x4C, 0x50, 0x42]; // "CLPB"

    /// <summary>当前协议版本号。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:16</since>
    public const byte Version = 1;

    /// <summary>帧头固定长度：magic(4)+version(1)+type(1)+typeTag(1)+seq(4)+payloadLength(4)。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:18</since>
    public const int HeaderLength = 15;

    /// <summary>HMAC-SHA256 摘要长度。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:20</since>
    public const int HmacLength = 32;

    /// <summary>单帧 payload 上限（64 KB 减去帧头与摘要的预留空间）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:22</since>
    public const int MaxPayloadLength = 64 * 1024 - HeaderLength - HmacLength;

    /// <summary>文件分片帧载荷头长度：fileIndex(4) + chunkSeq(4)。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:50:08</since>
    public const int FileChunkHeaderLength = 8;

    /// <summary>单个文件分片可携带的最大文件字节数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:50:10</since>
    public const int FileChunkDataLength = MaxPayloadLength - FileChunkHeaderLength;

    /// <summary>ACK 帧固定长度：magic(4)+version(1)+type(1)+seq(4)+status(1)+hmac(32)。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:24</since>
    public const int AckLength = 43;
}

/// <summary>载荷类型枚举，新增类型只需追加枚举值并注册处理器。</summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:58:26</since>
public enum PayloadType : byte
{
    /// <summary>ACK 确认帧。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:28</since>
    Ack = 0,

    /// <summary>纯文本内容。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:30</since>
    Text = 1,

    /// <summary>文件列表。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:32</since>
    File = 2,

    /// <summary>图片。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:34</since>
    Image = 3,

    /// <summary>心跳探活帧，携带发送端标识，接收端据此维护在线列表。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:10</since>
    Heartbeat = 4,

    /// <summary>互联升级请求帧：低版本端发往高版本端接收端，请求推送当前版本安装包。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:00</since>
    PeerUpdateRequest = 5,

    /// <summary>互联升级包元信息帧：携带版本号、文件名、大小与 sha256。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:02</since>
    PeerMeta = 6,

    /// <summary>互联升级包数据分片帧，配合 End 帧标记结束。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:04</since>
    PeerChunk = 7,

    /// <summary>文件标记帧：发送端复制文件/文件夹后发往接收端的轻量清单，不含文件内容。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:50:00</since>
    FileOffer = 8,

    /// <summary>文件拉取请求帧：接收端增强粘贴时发往标记来源端，请求推送标记对应的文件。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:50:02</since>
    FilePullRequest = 9,

    /// <summary>文件清单帧：推送端在文件数据前发送，含每个文件的相对路径、大小与 sha256。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:50:04</since>
    FileMeta = 10,

    /// <summary>文件数据分片帧：payload 前 8 字节为 fileIndex 与 chunkSeq，其后为文件字节。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:50:06</since>
    FileChunk = 11,

    /// <summary>结束帧，标记一次传输的所有分片已发完。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:58:36</since>
    End = 0xFF
}
