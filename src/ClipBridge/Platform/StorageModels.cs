namespace ClipBridge.Platform;

/// <summary>
/// 日志预览数据：供配置页展示单个日志文件的末尾若干行与完整文件路径。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 15:04:03</since>
public sealed class LogView
{
    /// <summary>获取或设置日志类型（receiver / sender）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:04:05</since>
    public string Kind { get; set; } = string.Empty;

    /// <summary>获取或设置日志文件完整路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:04:06</since>
    public string Path { get; set; } = string.Empty;

    /// <summary>获取或设置日志文件所在目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:04:07</since>
    public string Directory { get; set; } = string.Empty;

    /// <summary>获取或设置日志文件是否已存在。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:04:08</since>
    public bool Exists { get; set; }

    /// <summary>获取或设置末尾日志行集合。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:04:10</since>
    public List<string> Lines { get; set; } = [];
}

/// <summary>
/// 存储目录状态：供设置页展示当前配置文件位置及是否已被自定义。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:38:54</since>
public sealed class StorageInfo
{
    /// <summary>获取或设置当前生效的配置目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:56</since>
    public string Directory { get; set; } = string.Empty;

    /// <summary>获取或设置当前配置文件完整路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:58</since>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>获取或设置默认安装目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:00</since>
    public string DefaultDirectory { get; set; } = string.Empty;

    /// <summary>获取或设置是否已离开默认安装目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:02</since>
    public bool Custom { get; set; }

    /// <summary>获取或设置用户目录指针文件路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:04</since>
    public string PointerPath { get; set; } = string.Empty;

    /// <summary>获取或设置指针文件是否已存在。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:06</since>
    public bool PointerExists { get; set; }

    /// <summary>获取或设置配置文件是否存在。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:08</since>
    public bool Exists { get; set; }

    /// <summary>获取或设置当前目录是否可写。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:10</since>
    public bool Writable { get; set; }
}

/// <summary>
/// 存储目录切换结果：包含迁移细节与是否需要重启的判定。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:39:12</since>
public sealed class StorageChangeResult
{
    /// <summary>获取或设置操作是否成功。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:14</since>
    public bool Ok { get; set; }

    /// <summary>获取或设置面向用户的说明文本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:16</since>
    public string Message { get; set; } = string.Empty;

    /// <summary>获取或设置切换后的目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:18</since>
    public string Directory { get; set; } = string.Empty;

    /// <summary>获取或设置切换后的配置文件路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:20</since>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>获取或设置是否实际移动了配置文件。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:22</since>
    public bool Moved { get; set; }

    /// <summary>获取或设置旧配置的备份路径，目标目录已有同名文件时生成。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:24</since>
    public string BackupPath { get; set; } = string.Empty;

    /// <summary>获取或设置用户目录指针是否写入成功。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:26</since>
    public bool PointerPersisted { get; set; }

    /// <summary>获取或设置切换后内存配置值是否发生变化。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:28</since>
    public bool ValuesChanged { get; set; }

    /// <summary>获取或设置是否需要重启程序使配置完全生效。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:30</since>
    public bool RequiresRestart { get; set; }

    /// <summary>
    /// 构造一个失败结果。
    /// </summary>
    /// <param name="message">失败原因。</param>
    /// <returns>失败结果对象。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:32</since>
    public static StorageChangeResult Failure(string message) => new() { Ok = false, Message = message };
}
