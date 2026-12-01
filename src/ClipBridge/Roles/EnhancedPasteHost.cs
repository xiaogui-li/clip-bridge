using System.Runtime.InteropServices;
using ClipBridge.Platform;

namespace ClipBridge.Roles;

/// <summary>
/// 增强粘贴宿主：UI 进程常驻，在专用 STA 线程注册可配置全局热键。
/// 按下时若前台是资源管理器/桌面且当前有文件标记，则回连来源端按按需拉取文件到当前目录；
/// 否则退化为普通 Ctrl+V 粘贴系统剪贴板内容（文本/图片/无标记时的文件均走原生粘贴）。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 02:04:00</since>
public sealed class EnhancedPasteHost : IDisposable
{
    private const int PasteHotKeyId = 4;

    private readonly Func<string> _getKey;
    private Thread? _thread;
    private volatile bool _stopRequested;

    /// <summary>获取增强粘贴键显示文本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:02</since>
    public string Hotkey { get; private set; }

    /// <summary>获取宿主是否正在运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:04</since>
    public bool IsRunning => _thread is not null && _thread.IsAlive;

    /// <summary>初始化增强粘贴宿主。</summary>
    /// <param name="hotkey">增强粘贴热键文本。</param>
    /// <param name="getKey">读取发往对端共享密钥的委托。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:06</since>
    public EnhancedPasteHost(string hotkey, Func<string> getKey)
    {
        ArgumentNullException.ThrowIfNull(getKey);
        Hotkey = hotkey;
        _getKey = getKey;
    }

    /// <summary>启动后台 STA 线程注册热键并监听。</summary>
    /// <returns>是否成功启动。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:08</since>
    public bool Start()
    {
        if (IsRunning) return false;
        _stopRequested = false;
        _thread = new Thread(RunLoop) { IsBackground = true, Name = "clipbridge-enhanced-paste" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        Console.WriteLine($"[paste-host] 已启动，增强粘贴热键 {Hotkey}");
        TransferLog.Receive($"增强粘贴服务已启动，热键 {Hotkey}");
        return true;
    }

    /// <summary>停止宿主并注销热键。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:10</since>
    public void Stop()
    {
        _stopRequested = true;
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
    }

    /// <summary>更新增强粘贴热键；运行期间调用会先停止再用新热键重启。</summary>
    /// <param name="hotkey">新热键文本。</param>
    /// <returns>是否发生变化。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:12</since>
    public bool UpdateHotkey(string hotkey)
    {
        bool changed = !string.Equals(Hotkey, hotkey, StringComparison.OrdinalIgnoreCase);
        bool wasRunning = IsRunning;
        if (wasRunning) Stop();
        Hotkey = hotkey;
        if (wasRunning) Start();
        return changed;
    }

    /// <summary>热键消息循环：STA 线程上注册热键并轮询，触发增强粘贴。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:14</since>
    private void RunLoop()
    {
        (uint modifiers, uint vk) = HotKeyNative.ParseHotKey(Hotkey);
        while (!HotKeyNative.RegisterHotKey(IntPtr.Zero, PasteHotKeyId, modifiers, vk) && !_stopRequested)
        {
            int err = Marshal.GetLastWin32Error();
            Console.Error.WriteLine($"[paste-host] 增强粘贴热键 {Hotkey} 注册失败（错误码 {err}），3 秒后重试");
            for (int i = 0; i < 30 && !_stopRequested; i++)
                Thread.Sleep(100);
        }
        if (_stopRequested)
        {
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, PasteHotKeyId);
            return;
        }
        try
        {
            while (!_stopRequested)
            {
                if (HotKeyNative.PeekMessageW(out HotKeyNative.MSG msg, IntPtr.Zero, 0, 0, HotKeyNative.PM_REMOVE))
                {
                    if (msg.message == HotKeyNative.WM_HOTKEY && msg.wParam.ToInt32() == PasteHotKeyId)
                    {
                        try { Trigger(); }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[paste-host] 增强粘贴失败：{ex.Message}");
                            TransferLog.Receive($"增强粘贴失败：{ex.Message}");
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
            HotKeyNative.UnregisterHotKey(IntPtr.Zero, PasteHotKeyId);
        }
    }

    /// <summary>
    /// 执行一次增强粘贴：解析前台目录，有标记则按需拉取，否则普通 Ctrl+V。
    /// 关键分支同时写入落盘日志，避免 UI 模式下控制台不可见导致文件传输"不好用但日志无异常"。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 09:21:39</since>
    private void Trigger()
    {
        string? target = ForegroundTargetLocator.Resolve();
        object? offer = FileTransferService.CurrentOffer();
        TransferLog.Receive($"增强粘贴热键触发：前台目录 {target ?? "（非资源管理器/桌面）"}，文件标记 {(offer is null ? "无" : "有")}");
        if (target is not null && offer is not null)
        {
            Console.WriteLine($"[paste-host] 增强粘贴：检测到文件标记，目标目录 {target}");
            FileTransferService.PullOutcome outcome = FileTransferService.PullAsync(target, _getKey).GetAwaiter().GetResult();
            Console.WriteLine($"[paste-host] 拉取结果：{outcome.Message}");
            TransferLog.Receive($"增强粘贴拉取至 {target}：{outcome.Message}");
            return;
        }
        ClipboardShortcut.PasteSelection();
        Console.WriteLine("[paste-host] 无文件标记或前台非文件位置，已执行普通粘贴");
        TransferLog.Receive("无文件标记或前台非文件位置，增强粘贴已退化为普通 Ctrl+V");
    }

    /// <summary>释放资源。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:04:18</since>
    public void Dispose() => Stop();
}
