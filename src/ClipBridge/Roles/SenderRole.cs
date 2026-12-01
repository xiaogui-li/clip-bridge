using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using ClipBridge.Platform;
using ClipBridge.Protocol;

namespace ClipBridge.Roles;

/// <summary>
/// 发送端角色：热键触发读取剪贴板并短连接发送；test 模式用指定文本自测协议闭环。
/// 命令行模式由 Main 调用，UI 模式下的可启停宿主见 SenderHost。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 11:11:30</since>
public static class SenderRole
{
    private const int HotKeyId = 1;
    private const int ScreenshotHotKeyId = 3;

    /// <summary>当前发送端心跳服务实例，供 UI 查询连接状态。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:10</since>
    public static HeartbeatService? CurrentHeartbeat { get; private set; }

    /// <summary>退出标志：Ctrl+C 时置位，主循环据此优雅退出并注销热键。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:29:20</since>
    private static volatile bool _stopRequested;

    /// <summary>test 模式：用指定文本向接收端发送一次，验证协议闭环。</summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="text">待发送文本。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:32</since>
    public static async Task RunTestAsync(string host, int port, string key, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        await SendAsync(host, port, key, text).ConfigureAwait(false);
    }

    /// <summary>
    /// 命令行热键模式：注册复制与截图两个组合键后常驻轮询消息队列，
    /// 复制键优先读取剪贴板已有文件并发送轻量标记，无文件时才模拟 Ctrl+C 发送文本；
    /// 截图键弹出选区覆盖层截图并发送图片；Ctrl+C 置退出标志并优雅退出。
    /// </summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="hotkey">复制热键字符串，形如 Ctrl+Shift+C。</param>
    /// <param name="screenshotHotkey">截图热键字符串，形如 Ctrl+Shift+A。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 09:20:36</since>
    public static void RunHotkey(string host, int port, string key, string hotkey, string screenshotHotkey)
    {
        (uint copyModifiers, uint copyVk) = HotKeyNative.ParseHotKey(hotkey);
        (uint shotModifiers, uint shotVk) = HotKeyNative.ParseHotKey(screenshotHotkey);

        ConsoleCancelEventHandler cancelHandler = OnCancelKeyPress;
        Console.CancelKeyPress += cancelHandler;
        _stopRequested = false;

        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, HotKeyId, copyModifiers, copyVk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[sender] 复制热键 {hotkey} 注册失败（错误码 {err}，可能被占用），3 秒后重试；可用 --hotkey 覆盖，Ctrl+C 退出。");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, ScreenshotHotKeyId, shotModifiers, shotVk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[sender] 截图热键 {screenshotHotkey} 注册失败（错误码 {err}，可能被占用），3 秒后重试；可用 --screenshot-hotkey 覆盖。");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        if (_stopRequested)
        {
            Console.CancelKeyPress -= cancelHandler;
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, HotKeyId);
            return;
        }

        Console.WriteLine($"[sender] 常驻服务已启动，复制热键 {hotkey}，截图热键 {screenshotHotkey}，按 Ctrl+C 退出。");

        string senderId = $"{Environment.MachineName}-{Environment.ProcessId}";
        using HeartbeatService heartbeat = new(host, port, key, senderId);
        CurrentHeartbeat = heartbeat;
        heartbeat.Start();

        try
        {
            while (!_stopRequested)
            {
                if (HotKeyNative.PeekMessageW(out HotKeyNative.MSG msg, IntPtr.Zero, 0, 0, HotKeyNative.PM_REMOVE))
                {
                    int hotkeyId = msg.message == HotKeyNative.WM_HOTKEY ? msg.wParam.ToInt32() : -1;
                    if (hotkeyId == HotKeyId || hotkeyId == ScreenshotHotKeyId)
                    {
                        try
                        {
                            if (!heartbeat.IsConnected)
                            {
                                Console.Error.WriteLine("[sender] 当前断联，发送可能失败；请检查并启动接收端");
                            }
                            if (hotkeyId == ScreenshotHotKeyId)
                            {
                                CaptureResult capture = ScreenCapture.CaptureSelection();
                                if (capture.Action == CaptureAction.Download)
                                {
                                    Console.WriteLine($"[sender] 截图已保存到文件：{capture.FilePath ?? "（未知路径）"}，未发送");
                                    TransferLog.Send($"截图已保存到文件 {capture.FilePath ?? "（未知路径）"}，未发送");
                                }
                                else if (capture.Action != CaptureAction.Clipboard || capture.Png is null || capture.Png.Length == 0)
                                {
                                    Console.WriteLine("[sender] 截图已取消或选区无效");
                                    TransferLog.Send("截图已取消或选区无效，未发送");
                                }
                                else
                                {
                                    SendImageAsync(host, port, key, capture.Png).GetAwaiter().GetResult();
                                }
                            }
                            else
                            {
                                // 先读剪贴板已有文件：用户通常已按 Ctrl+C 复制文件，此时不能再模拟 Ctrl+C，
                                // 否则前台非资源管理器时会覆盖文件列表，退化成发送残留文本。
                                string[] files = ClipboardNative.GetFileDropList();
                                bool simulatedCopy = false;
                                if (files.Length == 0)
                                {
                                    ClipboardShortcut.CopySelection(out bool clipboardChanged);
                                    simulatedCopy = true;
                                    Console.WriteLine(clipboardChanged
                                        ? "[sender] 剪贴板无文件，已模拟 Ctrl+C 复制选中内容"
                                        : "[sender] 剪贴板无文件且模拟复制未改变剪贴板（可能无选中内容）");
                                    files = ClipboardNative.GetFileDropList();
                                }
                                TransferLog.Send($"热键触发：剪贴板文件 {files.Length} 项，{(simulatedCopy ? "已" : "未")}模拟 Ctrl+C");
                                if (files.Length > 0)
                                {
                                    FileTransferService.SendOfferAsync(host, port, key, files, senderId).GetAwaiter().GetResult();
                                }
                                else
                                {
                                    string text = ClipboardNative.GetText();
                                    if (string.IsNullOrEmpty(text))
                                    {
                                        Console.WriteLine("[sender] 剪贴板为空，跳过");
                                        TransferLog.Send("热键触发但剪贴板为空，已跳过");
                                    }
                                    else
                                    {
                                        SendAsync(host, port, key, text).GetAwaiter().GetResult();
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[sender] 发送失败：{ex.Message}");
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
            Console.CancelKeyPress -= cancelHandler;
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, HotKeyId);
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, ScreenshotHotKeyId);
            CurrentHeartbeat = null;
            Console.WriteLine("[sender] 已退出，热键已释放。");
        }
    }

    /// <summary>Ctrl+C 处理器：取消默认终止，仅置退出标志让主循环优雅收尾。</summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">取消键按下事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:29:30</since>
    private static void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true;
        _stopRequested = true;
        Console.WriteLine("[sender] 收到 Ctrl+C，正在退出……");
    }

    /// <summary>建立短连接，把文本按 UTF-8 分片发送并累计统计（供命令行与 UI 宿主共用）。</summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="text">待发送文本。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:40</since>
    internal static async Task SendAsync(string host, int port, string key, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] payload = Encoding.UTF8.GetBytes(text);
        string preview = text.Length <= 40
            ? text.Replace("\r", "\\r").Replace("\n", "\\n")
            : text[..40].Replace("\r", "\\r").Replace("\n", "\\n") + "…";
        await SendFramesAsync(host, port, key, payload, PayloadType.Text, $"字符数 {text.Length}，内容 \"{preview}\"").ConfigureAwait(false);
    }

    /// <summary>
    /// 建立短连接，把单个轻量载荷（如文件标记、拉取请求）作为单帧发送并以 End 帧收尾，
    /// 供不走 Fragmenter 拼接的小消息复用；不累计传输字节统计。
    /// </summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="type">载荷类型。</param>
    /// <param name="payload">载荷字节。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:03:00</since>
    internal static async Task SendRawPayloadAsync(string host, int port, string key, PayloadType type, byte[] payload)
    {
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        using TcpClient client = new();
        await client.ConnectAsync(host, port).ConfigureAwait(false);
        using NetworkStream stream = client.GetStream();
        byte[] frame = new ProtocolFrame { Type = type, Sequence = 0, Payload = payload }.Serialize(keyBytes);
        await stream.WriteAsync(frame).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
        AckFrame ack = await AckFrame.ReadFromAsync(stream, keyBytes).ConfigureAwait(false);
        if (ack.Status != 0)
            throw new InvalidOperationException($"载荷 {type} 被接收端拒绝，状态码 {ack.Status}");
        byte[] end = new ProtocolFrame { Type = PayloadType.End, Sequence = 0, Payload = [] }.Serialize(keyBytes);
        await stream.WriteAsync(end).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
        AckFrame endAck = await AckFrame.ReadFromAsync(stream, keyBytes).ConfigureAwait(false);
        if (endAck.Status != 0)
            throw new InvalidOperationException("结束帧未被接收端确认");
    }

    /// <summary>建立短连接，把截图 PNG 分片发送并累计统计。</summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="png">PNG 编码的图片字节。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:16</since>
    internal static async Task SendImageAsync(string host, int port, string key, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        await SendFramesAsync(host, port, key, png, PayloadType.Image, $"图片 {png.Length} 字节").ConfigureAwait(false);
    }

    /// <summary>
    /// 建立短连接，按指定类型逐片发送并等待 ACK，最后发 End 帧；成功后累计发送统计与日志。
    /// </summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="payload">原始字节内容。</param>
    /// <param name="type">载荷类型。</param>
    /// <param name="description">日志描述。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:18</since>
    private static async Task SendFramesAsync(string host, int port, string key, byte[] payload,
        PayloadType type, string description)
    {
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        List<ProtocolFrame> frames = Fragmenter.Split(payload, type);

        using TcpClient client = new();
        try
        {
            await client.ConnectAsync(host, port).ConfigureAwait(false);
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine($"[sender] 连接 {host}:{port} 失败：{ex.Message}");
            TransferLog.Send($"连接 {host}:{port} 失败：{ex.Message}");
            throw;
        }

        using NetworkStream stream = client.GetStream();
        foreach (ProtocolFrame frame in frames)
        {
            byte[] bytes = frame.Serialize(keyBytes);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
            AckFrame ack = await AckFrame.ReadFromAsync(stream, keyBytes).ConfigureAwait(false);
            if (ack.Status != 0)
            {
                TransferLog.Send($"分片 {frame.Sequence} 被接收端拒绝，状态码 {ack.Status}");
                throw new InvalidOperationException($"分片 {frame.Sequence} 被拒，状态码 {ack.Status}");
            }
            Console.WriteLine($"[sender] 分片 {frame.Sequence} 已确认");
        }

        byte[] end = new ProtocolFrame { Type = PayloadType.End, Sequence = (uint)frames.Count, Payload = [] }.Serialize(keyBytes);
        await stream.WriteAsync(end).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
        AckFrame endAck = await AckFrame.ReadFromAsync(stream, keyBytes).ConfigureAwait(false);
        if (endAck.Status != 0)
        {
            TransferLog.Send($"结束帧未被接收端确认，状态码 {endAck.Status}");
            throw new InvalidOperationException("结束帧未被确认");
        }
        TransferStats.RecordSend(payload.Length);
        Console.WriteLine($"[sender] 发送完成，共 {frames.Count} 片，{description}");
        TransferLog.Send($"发送成功 → {host}:{port}，共 {frames.Count} 片，{description}");
    }
}
