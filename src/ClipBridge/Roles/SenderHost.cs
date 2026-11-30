using System.Net.Sockets;
using System.Runtime.InteropServices;
using ClipBridge.Platform;

namespace ClipBridge.Roles;

/// <summary>
/// 可后台启停的发送端宿主：UI 模式下由页面控制启动/停止，
/// 在专用 STA 线程注册全局热键并轮询消息，热键触发时发送剪贴板文本。
/// 目标 IP 与密钥从 AppSettings 读取，配置变更经 Stop→Start 后生效。
/// 与命令行 SenderRole.RunHotkey 共用热键封装、心跳与发送逻辑。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 11:20:26</since>
public sealed class SenderHost : IDisposable
{
    private const int SenderHotKeyId = 2;
    private const int ScreenshotHotKeyId = 4;

    private readonly AppSettings _settings;
    private Thread? _thread;
    private volatile bool _stopRequested;
    private HeartbeatService? _heartbeat;
    private string _host = string.Empty;
    private string _key = string.Empty;
    private int _port;

    /// <summary>获取发送端是否正在运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:28</since>
    public bool IsRunning => _thread is not null && _thread.IsAlive;

    /// <summary>获取发送端是否已连接接收端。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:30</since>
    public bool IsConnected => _heartbeat?.IsConnected ?? false;

    /// <summary>获取最近一次心跳失败原因，供页面展示。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:32</since>
    public string LastError => _heartbeat?.LastError ?? string.Empty;

    /// <summary>获取当前生效的目标地址文本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:34</since>
    public string Target => IsRunning ? $"{_host}:{_port}" : $"{_settings.SenderTargetHost}:{_settings.SenderPort}";

    /// <summary>获取复制热键文本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:36</since>
    public string Hotkey => _settings.Hotkey;

    /// <summary>获取截图热键文本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:24</since>
    public string ScreenshotHotkey => _settings.ScreenshotHotkey;

    /// <summary>初始化发送端宿主。</summary>
    /// <param name="settings">应用运行时配置，启动时读取目标与密钥。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:38</since>
    public SenderHost(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    /// <summary>启动后台发送端线程，读取当前配置快照。</summary>
    /// <returns>是否成功启动。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:40</since>
    public bool Start()
    {
        if (IsRunning) return false;
        _host = _settings.SenderTargetHost;
        _port = _settings.SenderPort;
        _key = _settings.SenderKey;
        _stopRequested = false;
        _thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "clipbridge-sender-host"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        Console.WriteLine($"[sender-host] 已启动，目标 {_host}:{_port} 热键 {_settings.Hotkey}");
        TransferLog.Send($"发送端已启动，目标 {_host}:{_port}，热键 {_settings.Hotkey}");
        return true;
    }

    /// <summary>停止后台发送端，注销热键并等待线程收尾。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:42</since>
    public void Stop()
    {
        _stopRequested = true;
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        Console.WriteLine("[sender-host] 已停止");
        TransferLog.Send("发送端已停止");
    }

    /// <summary>发送端线程主循环：注册复制与截图两个热键、启动心跳，按热键分发文本或图片发送。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:26</since>
    private void RunLoop()
    {
        (uint copyModifiers, uint copyVk) = HotKeyNative.ParseHotKey(_settings.Hotkey);
        (uint shotModifiers, uint shotVk) = HotKeyNative.ParseHotKey(_settings.ScreenshotHotkey);
        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, SenderHotKeyId, copyModifiers, copyVk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[sender-host] 复制热键 {_settings.Hotkey} 注册失败（错误码 {err}），3 秒后重试");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, ScreenshotHotKeyId, shotModifiers, shotVk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[sender-host] 截图热键 {_settings.ScreenshotHotkey} 注册失败（错误码 {err}），3 秒后重试");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        if (_stopRequested)
        {
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, SenderHotKeyId);
            return;
        }

        string senderId = $"{Environment.MachineName}-{Environment.ProcessId}";
        using HeartbeatService heartbeat = new(_host, _port, _key, senderId);
        _heartbeat = heartbeat;
        heartbeat.Start();
        try
        {
            while (!_stopRequested)
            {
                if (HotKeyNative.PeekMessageW(out HotKeyNative.MSG msg, IntPtr.Zero, 0, 0, HotKeyNative.PM_REMOVE))
                {
                    int hotkeyId = msg.message == HotKeyNative.WM_HOTKEY ? msg.wParam.ToInt32() : -1;
                    if (hotkeyId == SenderHotKeyId || hotkeyId == ScreenshotHotKeyId)
                    {
                        try
                        {
                            if (hotkeyId == ScreenshotHotKeyId)
                            {
                                byte[]? png = ScreenCapture.CaptureSelection();
                                if (png is null)
                                {
                                    Console.WriteLine("[sender-host] 截图已取消");
                                    TransferLog.Send("截图已取消，未发送");
                                }
                                else
                                {
                                    SenderRole.SendImageAsync(_host, _port, _key, png).GetAwaiter().GetResult();
                                }
                            }
                            else
                            {
                                ClipboardShortcut.CopySelection(out bool clipboardChanged);
                                Console.WriteLine(clipboardChanged
                                    ? "[sender-host] 已模拟 Ctrl+C 复制选中内容"
                                    : "[sender-host] 模拟复制后剪贴板未变化（可能无选中内容），发送当前剪贴板内容");
                                string text = ClipboardNative.GetText();
                                if (string.IsNullOrEmpty(text))
                                {
                                    Console.WriteLine("[sender-host] 剪贴板为空，跳过");
                                    TransferLog.Send("热键触发但剪贴板为空，已跳过");
                                }
                                else
                                {
                                    SenderRole.SendAsync(_host, _port, _key, text).GetAwaiter().GetResult();
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[sender-host] 发送失败：{ex.Message}");
                            TransferLog.Send($"发送失败：{ex.Message}");
                        }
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
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, SenderHotKeyId);
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, ScreenshotHotKeyId);
            _heartbeat = null;
        }
    }

    /// <summary>释放资源。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:46</since>
    public void Dispose() => Stop();
}
