using System.Net.Sockets;
using System.Runtime.InteropServices;
using ClipBridge.Platform;

namespace ClipBridge.Roles;

/// <summary>
/// 可后台启停的发送端宿主：UI 模式下由页面控制启动/停止，
/// 在专用 STA 线程注册全局热键并轮询消息，热键触发时发送剪贴板文本。
/// 目标 IP 与密钥从 AppSettings 读取，配置变更经 Stop→Start 后生效。
/// 与命令行 SenderRole.RunHotkey 共用热键封装、心跳与发送逻辑；
/// 另提供 TrySendImage 供本地截图服务在发送端运行时把 PNG 回传本机接收端。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 17:53:20</since>
public sealed class SenderHost : IDisposable
{
    private const int SenderHotKeyId = 2;

    private readonly AppSettings _settings;
    private Thread? _thread;
    private volatile bool _stopRequested;
    private HeartbeatService? _heartbeat;
    private string _host = string.Empty;
    private string _key = string.Empty;
    private int _port;

    /// <summary>获取截图热键文本，仅供设置页展示；实际截图由本地截图服务独立处理。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:51:02</since>
    public string ScreenshotHotkeyDisplay => _settings.ScreenshotHotkey;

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

    /// <summary>
    /// 在本地截图服务完成截图后，若发送端正在运行则把 PNG 经图片载荷链路回传本机接收端。
    /// 使用发送端启动时读取的目标与密钥快照，避免并发改配置造成发送目标漂移；
    /// 任何异常都在此吞掉并记录日志，保证不影响截图写本地剪贴板的主流程。
    /// </summary>
    /// <param name="png">PNG 编码的图片字节。</param>
    /// <returns>回传是否成功（发送端未运行或发送失败均返回 false，失败详情见日志）。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 17:53:28</since>
    public bool TrySendImage(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (!IsRunning) return false;
        string host = _host;
        int port = _port;
        string key = _key;
        try
        {
            SenderRole.SendImageAsync(host, port, key, png).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sender-host] 截图回传本机失败：{ex.Message}");
            TransferLog.Send($"截图回传本机失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 发送端线程主循环：只注册复制热键、启动心跳，按热键模拟 Ctrl+C 后读取剪贴板文本发送。
    /// 文件标记链路已整体停用，不再读取剪贴板文件列表；截图由本地截图服务独立处理。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:10:16</since>
    private void RunLoop()
    {
        (uint copyModifiers, uint copyVk) = HotKeyNative.ParseHotKey(_settings.Hotkey);
        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, SenderHotKeyId, copyModifiers, copyVk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[sender-host] 复制热键 {_settings.Hotkey} 注册失败（错误码 {err}），3 秒后重试");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        if (_stopRequested)
        {
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, SenderHotKeyId);
            return;
        }

        string senderId = $"{Environment.MachineName}-{Environment.ProcessId}";
        // 随心跳上报本机接收端端口，使对端接收端能发现本端并回连请求互联升级包。
        using HeartbeatService heartbeat = new(_host, _port, _key, senderId, listenPort: _settings.ReceiverPort);
        _heartbeat = heartbeat;
        heartbeat.Start();
        try
        {
            while (!_stopRequested)
            {
                if (HotKeyNative.PeekMessageW(out HotKeyNative.MSG msg, IntPtr.Zero, 0, 0, HotKeyNative.PM_REMOVE))
                {
                    int hotkeyId = msg.message == HotKeyNative.WM_HOTKEY ? msg.wParam.ToInt32() : -1;
                    if (hotkeyId == SenderHotKeyId)
                    {
                        try
                        {
                            // 文件传输已整体停用：不再读剪贴板文件列表、不发文件标记，只走文本链路。
                            ClipboardShortcut.CopySelection(out bool clipboardChanged);
                            Console.WriteLine(clipboardChanged
                                ? "[sender-host] 已模拟 Ctrl+C 复制选中内容"
                                : "[sender-host] 模拟复制未改变剪贴板（可能无选中内容）");
                            TransferLog.Send($"热键触发：{(clipboardChanged ? "已" : "未")}模拟 Ctrl+C");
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
            _heartbeat = null;
        }
    }

    /// <summary>释放资源。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:20:46</since>
    public void Dispose() => Stop();
}
