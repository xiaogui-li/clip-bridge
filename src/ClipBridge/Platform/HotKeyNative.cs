using System.Runtime.InteropServices;

namespace ClipBridge.Platform;

/// <summary>
/// Win32 全局热键注册与消息轮询封装，供命令行发送端与 UI 宿主共用。
/// 热键绑定到注册线程的消息队列，调用方须在同一线程执行 PeekMessageW 循环。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 11:11:08</since>
public static class HotKeyNative
{
    /// <summary>Alt 修饰键。</summary>
    public const int MOD_ALT = 0x0001;

    /// <summary>Ctrl 修饰键。</summary>
    public const int MOD_CONTROL = 0x0002;

    /// <summary>Shift 修饰键。</summary>
    public const int MOD_SHIFT = 0x0004;

    /// <summary>热键消息。</summary>
    public const int WM_HOTKEY = 0x0312;

    /// <summary>PeekMessageW 取走消息标志。</summary>
    public const uint PM_REMOVE = 0x0001;

    /// <summary>注册全局热键。</summary>
    /// <param name="hWnd">关联窗口句柄，零表示线程队列。</param>
    /// <param name="id">热键标识。</param>
    /// <param name="fsModifiers">修饰键组合。</param>
    /// <param name="vk">虚拟键码。</param>
    /// <returns>是否注册成功。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:10</since>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    /// <summary>注销全局热键。</summary>
    /// <param name="hWnd">注册时关联的窗口句柄。</param>
    /// <param name="id">热键标识。</param>
    /// <returns>是否注销成功。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:12</since>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>非阻塞轮询线程消息队列。</summary>
    /// <param name="lpMsg">输出消息。</param>
    /// <param name="hWnd">窗口句柄。</param>
    /// <param name="wMsgFilterMin">消息下限。</param>
    /// <param name="wMsgFilterMax">消息上限。</param>
    /// <param name="wRemoveMsg">取走标志。</param>
    /// <returns>是否有消息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:14</since>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PeekMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    /// <summary>翻译消息（供消息循环调用）。</summary>
    /// <param name="lpMsg">消息。</param>
    /// <returns>是否翻译。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:16</since>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TranslateMessage(ref MSG lpMsg);

    /// <summary>分派消息（供消息循环调用）。</summary>
    /// <param name="lpMsg">消息。</param>
    /// <returns>分派结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:18</since>
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    /// <summary>Win32 MSG 结构。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:20</since>
    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        /// <summary>窗口句柄。</summary>
        public IntPtr hwnd;

        /// <summary>消息编号。</summary>
        public uint message;

        /// <summary>字参数。</summary>
        public IntPtr wParam;

        /// <summary>长参数。</summary>
        public IntPtr lParam;

        /// <summary>消息时间。</summary>
        public uint time;

        /// <summary>鼠标 X。</summary>
        public int pt_x;

        /// <summary>鼠标 Y。</summary>
        public int pt_y;
    }

    /// <summary>解析热键字符串为 Win32 修饰键与虚拟键码。</summary>
    /// <param name="hotkey">形如 Ctrl+Shift+C。</param>
    /// <returns>修饰键与虚拟键码。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:11:22</since>
    public static (uint Modifiers, uint VirtualKey) ParseHotKey(string hotkey)
    {
        ArgumentNullException.ThrowIfNull(hotkey);
        string[] parts = hotkey.Split('+', StringSplitOptions.TrimEntries);
        uint modifiers = 0;
        uint vk = 0;
        foreach (string part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL": modifiers |= MOD_CONTROL; break;
                case "ALT": modifiers |= MOD_ALT; break;
                case "SHIFT": modifiers |= MOD_SHIFT; break;
                default:
                    vk = (uint)char.ToUpperInvariant(part[0]);
                    break;
            }
        }
        if (vk == 0)
            throw new ArgumentException($"无法解析热键：{hotkey}", nameof(hotkey));
        return (modifiers, vk);
    }
}
