using System.Text;

namespace ClipBridge.Platform;

/// <summary>
/// 传输日志服务：把接收与发送的关键事件追加写入存储目录下的 logs 子目录。
/// 日志文件为 receiver.log 与 sender.log；目录跟随 AppSettings 的存储目录变化，
/// 因此迁移到安装目录外后日志也不会被解压覆盖。写入线程安全，读取只返回末尾若干行供页面预览。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 15:03:19</since>
public static class TransferLog
{
    /// <summary>日志子目录名，位于当前存储目录之下。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:20</since>
    private const string SubDirectory = "logs";

    /// <summary>接收端日志文件名。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:21</since>
    private const string ReceiverFileName = "receiver.log";

    /// <summary>发送端日志文件名。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:22</since>
    private const string SenderFileName = "sender.log";

    /// <summary>单文件保留的最大字节数，超限后从头部裁掉约三分之一。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:24</since>
    private const long MaxFileBytes = 2L * 1024 * 1024;

    /// <summary>写锁，保证多线程追加时行不交错。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:26</since>
    private static readonly object WriteGate = new();

    /// <summary>获取日志目录完整路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:27</since>
    public static string Directory => Path.Combine(StorageLocator.Resolve(), SubDirectory);

    /// <summary>记录接收端事件。</summary>
    /// <param name="message">日志正文。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:28</since>
    public static void Receive(string message) => Append(ReceiverFileName, "receiver", message);

    /// <summary>记录发送端事件。</summary>
    /// <param name="message">日志正文。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:29</since>
    public static void Send(string message) => Append(SenderFileName, "sender", message);

    /// <summary>
    /// 读取指定日志末尾若干行，供页面预览；文件不存在时返回空列表。
    /// </summary>
    /// <param name="kind">日志类型：receiver 或 sender。</param>
    /// <param name="maxLines">最多返回的行数。</param>
    /// <returns>日志信息对象，含路径、是否存在与末尾行数组。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:30</since>
    public static LogView ReadTail(string kind, int maxLines)
    {
        string fileName = ResolveFileName(kind, out string normalized);
        string path = Path.Combine(Directory, fileName);
        List<string> lines = [];
        bool exists = File.Exists(path);
        if (exists)
        {
            try
            {
                lines = ReadLastLines(path, Math.Clamp(maxLines, 1, 500));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[log] 读取日志失败（{path}）：{ex.Message}");
            }
        }
        return new LogView
        {
            Kind = normalized,
            Path = path,
            Directory = System.IO.Path.GetDirectoryName(path) ?? Directory,
            Exists = exists,
            Lines = lines
        };
    }

    /// <summary>
    /// 追加一行日志并重裁超限文件；异常只输出到控制台，不影响收发主流程。
    /// </summary>
    /// <param name="fileName">日志文件名。</param>
    /// <param name="prefix">日志前缀，便于区分角色。</param>
    /// <param name="message">日志正文。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:31</since>
    private static void Append(string fileName, string prefix, string message)
    {
        lock (WriteGate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                string path = Path.Combine(Directory, fileName);
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{prefix}] {message}";
                using (StreamWriter writer = new(path, true, Encoding.UTF8))
                    writer.WriteLine(line);
                TrimIfNeeded(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.Error.WriteLine($"[log] 写入日志失败（{fileName}）：{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 文件超过上限时保留后三分之二内容，避免日志无限增长且不必逐行读取全部历史。
    /// </summary>
    /// <param name="path">日志文件完整路径。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:32</since>
    private static void TrimIfNeeded(string path)
    {
        FileInfo info = new(path);
        if (!info.Exists || info.Length <= MaxFileBytes)
            return;
        string temp = path + ".trim";
        using (FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            long skip = info.Length - (MaxFileBytes * 2 / 3);
            input.Seek(skip, SeekOrigin.Begin);
            using FileStream output = new(temp, FileMode.Create, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
        File.Move(temp, path, true);
    }

    /// <summary>
    /// 读取文件末尾指定行：单文件上限 2 MB，直接整读再取尾部切片，简单可靠。
    /// </summary>
    /// <param name="path">日志文件完整路径。</param>
    /// <param name="maxLines">最多返回行数。</param>
    /// <returns>按时间正序排列的末尾行。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:03:34</since>
    private static List<string> ReadLastLines(string path, int maxLines)
    {
        string[] all = File.ReadAllLines(path);
        int start = Math.Max(0, all.Length - maxLines);
        return all[start..].ToList();
    }

    /// <summary>
    /// 把日志类型归一化并映射到文件名，未知类型按 receiver 处理。
    /// </summary>
    /// <param name="kind">原始类型文本。</param>
    /// <param name="normalized">归一化后的类型。</param>
    /// <returns>对应日志文件名。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:04:02</since>
    private static string ResolveFileName(string kind, out string normalized)
    {
        normalized = string.Equals(kind, "sender", StringComparison.OrdinalIgnoreCase) ? "sender" : "receiver";
        return normalized == "sender" ? SenderFileName : ReceiverFileName;
    }
}
