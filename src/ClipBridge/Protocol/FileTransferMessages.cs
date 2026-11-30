using System.Text.Json.Serialization;

namespace ClipBridge.Protocol;

/// <summary>
/// 文件标记载荷：发送端复制文件/文件夹后发给接收端的轻量清单，只包含名称、相对路径与大小，
/// 不含文件内容也不含 sha256；真正传输时由 FileMeta 给出完整清单并在 End 帧附带哈希。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:50:20</since>
public sealed class FileOfferPayload
{
    [JsonPropertyName("offerId")]
    public string OfferId { get; set; } = string.Empty;

    [JsonPropertyName("senderId")]
    public string SenderId { get; set; } = string.Empty;

    [JsonPropertyName("machineName")]
    public string MachineName { get; set; } = string.Empty;

    [JsonPropertyName("rootName")]
    public string RootName { get; set; } = string.Empty;

    [JsonPropertyName("fileCount")]
    public int FileCount { get; set; }

    [JsonPropertyName("totalBytes")]
    public long TotalBytes { get; set; }
}

/// <summary>
/// 文件拉取请求载荷：接收端增强粘贴时发往标记来源端，携带 offerId 与断点续传已收字节表。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:50:22</since>
public sealed class FilePullRequestPayload
{
    [JsonPropertyName("offerId")]
    public string OfferId { get; set; } = string.Empty;

    [JsonPropertyName("machineName")]
    public string MachineName { get; set; } = string.Empty;

    [JsonPropertyName("resume")]
    public Dictionary<string, long> Resume { get; set; } = new();
}

/// <summary>
/// 文件清单元数据条目：相对路径、是否目录与文件字节数。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:50:24</since>
public sealed class FileMetaEntry
{
    [JsonPropertyName("relativePath")]
    public string RelativePath { get; set; } = string.Empty;

    [JsonPropertyName("isDirectory")]
    public bool IsDirectory { get; set; }

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

/// <summary>
/// 文件清单载荷：一次拉取的完整文件列表，推送端在 FileChunk 之前发送。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:50:26</since>
public sealed class FileMetaPayload
{
    [JsonPropertyName("offerId")]
    public string OfferId { get; set; } = string.Empty;

    [JsonPropertyName("files")]
    public List<FileMetaEntry> Files { get; set; } = [];
}

/// <summary>
/// 结束帧携带的整文件 sha256 表：键为相对路径，值为小写十六进制摘要。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:50:28</since>
public sealed class FileDigestPayload
{
    [JsonPropertyName("offerId")]
    public string OfferId { get; set; } = string.Empty;

    [JsonPropertyName("digests")]
    public Dictionary<string, string> Digests { get; set; } = new();
}

/// <summary>
/// 断点续传状态：记录目标目录与每个相对路径已确认落盘的字节数，按 offerId 分文件存储。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:50:30</since>
public sealed class FileResumeState
{
    [JsonPropertyName("offerId")]
    public string OfferId { get; set; } = string.Empty;

    [JsonPropertyName("targetDirectory")]
    public string TargetDirectory { get; set; } = string.Empty;

    [JsonPropertyName("received")]
    public Dictionary<string, long> Received { get; set; } = new();
}
