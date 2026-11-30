using System.Text.Json;

namespace ClipBridge.Platform;

/// <summary>
/// 持久化界面状态：窗口最大化与否、正常状态几何、侧栏展开宽度与折叠状态、关闭窗口行为。
/// 文件随配置存放于当前生效存储目录，切换目录时由配置迁移逻辑一并搬走。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:59:10</since>
public sealed class UiStateStore
{
    /// <summary>界面状态文件名，位于当前生效存储目录内。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:18</since>
    public const string FileName = "ui-state.json";

    /// <summary>JSON 选项：忽略属性名大小写，输出可读缩进。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:20</since>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>并发写入保护，HTTP 线程与 UI 线程可能同时更新不同字段。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:22</since>
    private readonly object _gate = new();

    /// <summary>内存中的当前状态，避免每次读取都访问磁盘。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:24</since>
    private UiState _current = new();

    /// <summary>状态文件路径，每次访问都重新解析存储目录，兼容运行中切换目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:26</since>
    private static string FilePath => Path.Combine(StorageLocator.Resolve(), FileName);

    /// <summary>从存储目录读取界面状态；文件缺失或损坏时返回默认值。</summary>
    /// <returns>当前界面状态的独立副本。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:28</since>
    public UiState Load()
    {
        lock (_gate)
        {
            string path = FilePath;
            if (File.Exists(path))
            {
                try
                {
                    UiState? loaded = JsonSerializer.Deserialize<UiState>(File.ReadAllText(path), JsonOptions);
                    if (loaded is not null)
                        _current = loaded;
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"[ui-state] 状态读取失败，使用默认值：{ex.Message}");
                }
            }
            return Copy(_current);
        }
    }

    /// <summary>获取当前界面状态的独立副本，供状态接口输出。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:30</since>
    public UiState Current
    {
        get
        {
            lock (_gate)
                return Copy(_current);
        }
    }

    /// <summary>保存窗口几何与最大化状态；最小化时调用方不得触发本方法。</summary>
    /// <param name="snapshot">窗口快照，宽高为正常状态尺寸。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:32</since>
    public void ApplyWindow(WindowSnapshot snapshot)
    {
        lock (_gate)
        {
            _current.X = snapshot.X;
            _current.Y = snapshot.Y;
            _current.Width = snapshot.Width;
            _current.Height = snapshot.Height;
            _current.Maximized = snapshot.Maximized;
            SaveLocked();
        }
    }

    /// <summary>保存侧栏宽度与折叠状态，窗口状态字段保持不变。</summary>
    /// <param name="width">展开时的侧栏宽度，自动限制在 168~360。</param>
    /// <param name="collapsed">是否收起菜单。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:34</since>
    public void UpdateSidebar(int width, bool collapsed)
    {
        lock (_gate)
        {
            _current.SidebarWidth = Math.Clamp(width, 168, 360);
            _current.SidebarCollapsed = collapsed;
            SaveLocked();
        }
    }

    /// <summary>保存关闭窗口时的行为；非法值回退为每次询问，其他字段保持不变。</summary>
    /// <param name="behavior">关闭行为：0 询问、1 退出、2 收起到托盘。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:12</since>
    public void UpdateCloseBehavior(int behavior)
    {
        lock (_gate)
        {
            _current.CloseBehavior = behavior is >= 0 and <= 2 ? behavior : CloseBehaviors.Ask;
            SaveLocked();
        }
    }

    /// <summary>保存发送端与接收端的启停状态，供下次启动自动恢复；其他字段保持不变。</summary>
    /// <param name="senderRunning">发送端是否运行。</param>
    /// <param name="receiverRunning">接收端是否运行。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:32:00</since>
    public void UpdateRunning(bool senderRunning, bool receiverRunning)
    {
        lock (_gate)
        {
            if (_current.SenderRunning == senderRunning && _current.ReceiverRunning == receiverRunning)
                return;
            _current.SenderRunning = senderRunning;
            _current.ReceiverRunning = receiverRunning;
            SaveLocked();
        }
    }

    /// <summary>复制状态对象，避免调用方修改内存缓存。</summary>
    /// <param name="source">源状态。</param>
    /// <returns>字段一致的独立副本。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:36</since>
    private static UiState Copy(UiState source) => new()
    {
        X = source.X,
        Y = source.Y,
        Width = source.Width,
        Height = source.Height,
        Maximized = source.Maximized,
        SidebarWidth = source.SidebarWidth,
        SidebarCollapsed = source.SidebarCollapsed,
        CloseBehavior = source.CloseBehavior,
        SenderRunning = source.SenderRunning,
        ReceiverRunning = source.ReceiverRunning
    };

    /// <summary>原子写入当前状态到存储目录；目录不可写时只记录错误，不影响程序运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:38</since>
    private void SaveLocked()
    {
        try
        {
            string path = FilePath;
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_current, JsonOptions));
            File.Move(temp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"[ui-state] 状态写入失败：{ex.Message}");
        }
    }
}

/// <summary>界面状态落盘格式：窗口几何、最大化标记与侧栏布局。</summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:04:14</since>
public sealed class UiState
{
    /// <summary>正常状态下窗口左上角 X；int.MinValue 表示尚未记录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:40</since>
    public int X { get; set; } = int.MinValue;

    /// <summary>正常状态下窗口左上角 Y。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:42</since>
    public int Y { get; set; } = int.MinValue;

    /// <summary>正常状态下窗口宽度。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:44</since>
    public int Width { get; set; } = 1080;

    /// <summary>正常状态下窗口高度。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:46</since>
    public int Height { get; set; } = 720;

    /// <summary>上次退出时窗口是否处于最大化。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:48</since>
    public bool Maximized { get; set; }

    /// <summary>侧栏展开时的宽度。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:50</since>
    public int SidebarWidth { get; set; } = 208;

    /// <summary>侧栏是否收起。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:04:52</since>
    public bool SidebarCollapsed { get; set; }

    /// <summary>点击窗口关闭按钮时的行为，取值见 CloseBehaviors。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:16</since>
    public int CloseBehavior { get; set; }

    /// <summary>上次退出时发送端是否运行，下次启动自动恢复。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:32:02</since>
    public bool SenderRunning { get; set; }

    /// <summary>上次退出时接收端是否运行，下次启动自动恢复。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:32:04</since>
    public bool ReceiverRunning { get; set; }
}

/// <summary>窗口关闭行为取值：询问、直接退出、收起到系统托盘。</summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:59:20</since>
public static class CloseBehaviors
{
    /// <summary>每次关闭时弹窗询问。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:22</since>
    public const int Ask = 0;

    /// <summary>直接退出应用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:24</since>
    public const int Exit = 1;

    /// <summary>收起到系统托盘，后台继续运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:26</since>
    public const int Tray = 2;
}

/// <summary>窗口几何快照：宽高始终是正常状态尺寸，最大化单独用标记表示。</summary>
/// <param name="X">窗口左上角 X。</param>
/// <param name="Y">窗口左上角 Y。</param>
/// <param name="Width">正常状态宽度。</param>
/// <param name="Height">正常状态高度。</param>
/// <param name="Maximized">是否最大化。</param>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:04:16</since>
public sealed record WindowSnapshot(int X, int Y, int Width, int Height, bool Maximized);
