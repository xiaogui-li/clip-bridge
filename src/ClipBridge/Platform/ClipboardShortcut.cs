using System.Runtime.InteropServices;

namespace ClipBridge.Platform;

/// <summary>
/// 热键触发时的"模拟复制"辅助类：向当前前台窗口发送 Ctrl+C，
/// 让选中的文本真正进入剪贴板，再通过剪贴板序列号确认是否发生变化。
/// 解决"按 Ctrl+Shift+C 时没有先把内容放进剪贴板，导致发送端读到旧内容"的问题；
/// 若剪贴板未变化（无选中内容），仍返回旧内容以兼容"先 Ctrl+C 再按热键"的用法。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 13:58:17</since>
public static class ClipboardShortcut
{
    private const int VK_CONTROL = 0x11;
    private const int VK_C = 0x43;
    private const int VK_V = 0x56;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int WaitTimeoutMs = 700;

    /// <summary>模拟按键事件到当前前台窗口。</summary>
    /// <param name="vk">虚拟键码。</param>
    /// <param name="flags">按下或抬起标志。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:20</since>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);

    /// <summary>获取剪贴板序列号：剪贴板内容每次变化都会递增。</summary>
    /// <returns>当前序列号。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:22</since>
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    /// <summary>查询虚拟键当前是否处于按下状态。</summary>
    /// <param name="vk">虚拟键码。</param>
    /// <returns>按键状态位。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:24</since>
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    /// <summary>
    /// 模拟 Ctrl+C 把前台窗口的选中内容复制进剪贴板，并等待剪贴板序列号变化。
    /// 若 Ctrl 本来已被按下（热键通常如此），只补发 C 键，避免误释放用户按着的 Ctrl。
    /// </summary>
    /// <param name="clipboardChanged">剪贴板是否真的发生了变化。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:26</since>
    public static void CopySelection(out bool clipboardChanged)
    {
        uint before = GetClipboardSequenceNumber();
        bool ctrlAlreadyDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        try
        {
            if (!ctrlAlreadyDown)
                KeyDown(VK_CONTROL);
            KeyDown(VK_C);
            Thread.Sleep(40);
            KeyUp(VK_C);
        }
        finally
        {
            if (!ctrlAlreadyDown)
                KeyUp(VK_CONTROL);
        }

        DateTime deadline = DateTime.UtcNow.AddMilliseconds(WaitTimeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(30);
            if (GetClipboardSequenceNumber() != before)
            {
                clipboardChanged = true;
                return;
            }
        }
        clipboardChanged = false;
    }

    /// <summary>
    /// 向当前前台窗口发送 Ctrl+V，实现增强粘贴键在无文件标记或前台非资源管理器/桌面时的
    /// 普通粘贴退化：把系统剪贴板里的文本/图片按目标应用原生方式粘贴。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:00:10</since>
    public static void PasteSelection()
    {
        bool ctrlAlreadyDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
        try
        {
            if (!ctrlAlreadyDown)
                KeyDown(VK_CONTROL);
            KeyDown(VK_V);
            Thread.Sleep(40);
            KeyUp(VK_V);
        }
        finally
        {
            if (!ctrlAlreadyDown)
                KeyUp(VK_CONTROL);
        }
    }

    /// <summary>发送按键按下事件。</summary>
    /// <param name="vk">虚拟键码。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:28</since>
    private static void KeyDown(int vk) =>
        keybd_event((byte)vk, 0, 0, UIntPtr.Zero);

    /// <summary>发送按键抬起事件。</summary>
    /// <param name="vk">虚拟键码。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 13:58:30</since>
    private static void KeyUp(int vk) =>
        keybd_event((byte)vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
}
