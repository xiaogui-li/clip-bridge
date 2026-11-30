using System.Drawing;
using System.Runtime.InteropServices;

namespace ClipBridge.Platform;

/// <summary>
/// 窗口探测辅助：按 Z 序枚举可见顶层窗口，返回指定屏幕坐标下最上层窗口的矩形，
/// 供截图覆盖层实现微信式“随鼠标高亮窗口边界”的默认框选。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:48:01</since>
public static class WindowProbe
{
    /// <summary>枚举窗口回调委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:48:02</since>
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    /// <summary>矩形原生结构。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:48:03</since>
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    /// <summary>桌面与任务栏窗口类名：这些窗口覆盖全屏，命中后会把整个屏幕当成选区，需排除。</summary>
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Shell_SoftwareRendering"
    };

    /// <summary>读取窗口类名。</summary>
    private static string GetClassNameOf(IntPtr hWnd)
    {
        System.Text.StringBuilder buffer = new(256);
        int length = GetClassName(hWnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : string.Empty;
    }

    /// <summary>
    /// 查询屏幕坐标点下最上层的可见窗口矩形：按 Z 序从顶到底枚举，跳过自身进程、
    /// 隐藏窗口与过小窗口，命中第一个包含该点的窗口即返回。
    /// </summary>
    /// <param name="screenPoint">屏幕坐标点。</param>
    /// <param name="ownProcessId">需要排除的自身进程标识。</param>
    /// <returns>命中窗口的屏幕矩形；未命中返回 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:48:05</since>
    public static Rectangle? FindWindowAt(Point screenPoint, uint ownProcessId)
    {
        Rectangle? found = null;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == ownProcessId)
                return true;
            // 桌面/任务栏窗口几乎覆盖整屏，若被选中会导致选区=全屏、暗化蒙层不可见。
            if (ShellClasses.Contains(GetClassNameOf(hWnd)))
                return true;
            if (!GetWindowRect(hWnd, out RECT raw))
                return true;
            Rectangle rect = Rectangle.FromLTRB(raw.Left, raw.Top, raw.Right, raw.Bottom);
            if (rect.Width < 32 || rect.Height < 32 || !rect.Contains(screenPoint))
                return true;
            found = rect;
            return false;
        }, IntPtr.Zero);
        return found;
    }
}
