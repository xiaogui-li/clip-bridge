using System.Runtime.InteropServices;

namespace ClipBridge.Platform;

/// <summary>
/// 窗口置前辅助：通过临时 TopMost 与 AttachThreadInput 绕过 Windows 前台锁定，
/// 让后台线程唤出的窗口能够压过文件资源管理器等当前前台窗口。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:30:02</since>
public static class ForegroundWindow
{
    /// <summary>把指定窗口设为前台窗口。</summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <returns>是否设置成功。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:04</since>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>把窗口提升到同属窗口的顶层。</summary>
    /// <param name="hWnd">目标窗口句柄。</param>
    /// <returns>是否提升成功。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:05</since>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    /// <summary>获取当前前台窗口句柄。</summary>
    /// <returns>前台窗口句柄。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:06</since>
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>获取创建指定窗口的线程标识。</summary>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="processId">进程标识输出，传 IntPtr.Zero 时忽略。</param>
    /// <returns>线程标识。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:07</since>
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);

    /// <summary>把一个线程的输入队列附加到另一个线程，用于跨线程抢前台。</summary>
    /// <param name="idAttach">被附加线程。</param>
    /// <param name="idAttachTo">目标线程。</param>
    /// <param name="fAttach">true 附加，false 分离。</param>
    /// <returns>是否操作成功。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:08</since>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    /// <summary>获取当前线程标识。</summary>
    /// <returns>当前线程标识。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:09</since>
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>
    /// 强制把窗口置前并激活：临时附加前台线程的输入队列后再调用 SetForegroundWindow，
    /// 可解决后台进程唤出窗口仍被资源管理器等前台窗口压住的问题。
    /// </summary>
    /// <param name="hWnd">要置前的窗口句柄。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:30:10</since>
    public static void BringToFront(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
            return;
        IntPtr foreground = GetForegroundWindow();
        if (foreground == hWnd)
            return;

        uint currentThread = GetCurrentThreadId();
        uint foregroundThread = GetWindowThreadProcessId(foreground, IntPtr.Zero);
        bool attached = foregroundThread != 0 && foregroundThread != currentThread
            && AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached)
                AttachThreadInput(currentThread, foregroundThread, false);
        }
    }
}
