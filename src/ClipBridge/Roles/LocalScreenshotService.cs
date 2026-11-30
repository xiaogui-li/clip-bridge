using System.Runtime.InteropServices;
using ClipBridge.Platform;

namespace ClipBridge.Roles;

/// <summary>
/// 本地截图服务：UI 进程启动即常驻，在专用 STA 线程注册截图热键并轮询消息，
/// 与发送端运行与否无关。热键触发后弹出微信式选区，确认则把 PNG 写入本机剪贴板，
/// 下载则保存到用户选定文件且不动剪贴板，取消则无副作用。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:50:20</since>
public sealed class LocalScreenshotService : IDisposable
{
    /// <summary>截图热键标识，避开发送端使用的 1/2/3/4。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:22</since>
    private const int HotKeyId = 5;

    private readonly AppSettings _settings;
    private Thread? _thread;
    private volatile bool _stopRequested;
    private volatile bool _captureRequested;

    /// <summary>获取截图服务是否正在运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:24</since>
    public bool IsRunning => _thread is not null && _thread.IsAlive;

    /// <summary>获取生效的截图热键文本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:26</since>
    public string Hotkey => _settings.ScreenshotHotkey;

    /// <summary>初始化本地截图服务。</summary>
    /// <param name="settings">应用配置，读取截图热键。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:28</since>
    public LocalScreenshotService(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    /// <summary>启动截图服务线程并注册热键。</summary>
    /// <returns>是否成功启动。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:30</since>
    public bool Start()
    {
        if (IsRunning) return false;
        _stopRequested = false;
        _thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "clipbridge-screenshot"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        Console.WriteLine($"[screenshot] 服务已启动，截图热键 {_settings.ScreenshotHotkey}");
        TransferLog.Send($"本地截图服务已启动，热键 {_settings.ScreenshotHotkey}");
        return true;
    }

    /// <summary>停止截图服务并注销热键。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:32</since>
    public void Stop()
    {
        if (!IsRunning) return;
        _stopRequested = true;
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        Console.WriteLine("[screenshot] 服务已停止");
        TransferLog.Send("本地截图服务已停止");
    }

    /// <summary>请求执行一次截图（供托盘菜单等外部调用），由服务线程在自己的 STA 上下文执行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 21:45:00</since>
    public void CaptureOnce()
    {
        if (IsRunning)
            _captureRequested = true;
    }

    /// <summary>截图服务线程主循环：注册热键、轮询消息、按动作处理截图结果。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:34</since>
    private void RunLoop()
    {
        (uint modifiers, uint vk) = HotKeyNative.ParseHotKey(_settings.ScreenshotHotkey);
        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, HotKeyId, modifiers, vk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[screenshot] 截图热键 {_settings.ScreenshotHotkey} 注册失败（错误码 {err}），3 秒后重试");
            TransferLog.Send($"截图热键 {_settings.ScreenshotHotkey} 注册失败（错误码 {err}，可能被占用），3 秒后重试；可在设置页改用其他组合键");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        if (_stopRequested)
        {
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, HotKeyId);
            return;
        }
        TransferLog.Send($"截图热键 {_settings.ScreenshotHotkey} 已注册");
        try
        {
            while (!_stopRequested)
            {
                if (_captureRequested)
                {
                    _captureRequested = false;
                    HandleCapture("托盘菜单截图");
                }
                if (HotKeyNative.PeekMessageW(out HotKeyNative.MSG msg, IntPtr.Zero, 0, 0, HotKeyNative.PM_REMOVE))
                {
                    if (msg.message == HotKeyNative.WM_HOTKEY && msg.wParam.ToInt32() == HotKeyId)
                    {
                        HandleCapture($"截图热键 {_settings.ScreenshotHotkey}");
                    }
                    HotKeyNative.TranslateMessage(ref msg);
                    HotKeyNative.DispatchMessageW(ref msg);
                }
                else
                {
                    Thread.Sleep(20);
                }
            }
        }
        finally
        {
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, HotKeyId);
        }
    }

    /// <summary>执行一次截图：调用覆盖层并按用户动作写剪贴板或保存文件，全程记录日志。</summary>
    /// <param name="source">触发来源描述，用于日志。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:36</since>
    private void HandleCapture(string source)
    {
        try
        {
            TransferLog.Send($"{source} 已触发，正在显示选区覆盖层");
            CaptureResult result = ScreenCapture.CaptureSelection();
            switch (result.Action)
            {
                case CaptureAction.Cancel:
                    TransferLog.Send("截图已取消，未写入剪贴板");
                    break;
                case CaptureAction.Clipboard:
                    if (result.Png is null || result.Png.Length == 0)
                    {
                        TransferLog.Send("截图选区无效，未写入剪贴板");
                        break;
                    }
                    ClipboardNative.SetImage(result.Png);
                    TransferLog.Send($"截图已写入剪贴板，PNG {result.Png.Length} 字节");
                    break;
                case CaptureAction.Download:
                    TransferLog.Send($"截图已保存到文件：{result.FilePath ?? "（未知路径）"}，未写入剪贴板");
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[screenshot] 截图处理失败：{ex.Message}");
            TransferLog.Send($"截图处理失败：{ex.Message}");
        }
    }

    /// <summary>释放资源，停止服务。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:38</since>
    public void Dispose() => Stop();
}
