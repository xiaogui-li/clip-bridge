using System.Runtime.InteropServices;

namespace ClipBridge.Platform;

/// <summary>
/// 热键校验：格式解析、两个热键互相冲突检测，以及系统级占用检测（尝试注册后立即注销）。
/// 系统占用检测会短暂抢占目标组合键，调用方应在配置保存前调用，避免影响正在运行的发送端。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:35:58</since>
public static class HotkeyValidator
{
    /// <summary>热键校验结果。</summary>
    /// <param name="Ok">是否全部通过。</param>
    /// <param name="Message">结果说明。</param>
    /// <param name="Conflicts">冲突项：format / duplicate / occupied。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:00</since>
    public sealed record Result(bool Ok, string Message, string[] Conflicts);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    /// <summary>校验复制与截图热键：格式、互冲与系统占用，并给出可读提示。</summary>
    /// <param name="hotkey">复制热键。</param>
    /// <param name="screenshotHotkey">截图热键。</param>
    /// <param name="ownHotkeys">当前程序自身已注册、检测占用时应忽略的热键集合。</param>
    /// <returns>校验结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:34</since>
    public static Result Validate(string hotkey, string screenshotHotkey, IReadOnlyCollection<string>? ownHotkeys = null)
    {
        List<string> conflicts = [];
        if (!TryParse(hotkey, out uint copyMods, out uint copyVk))
            conflicts.Add("format-copy");
        if (!TryParse(screenshotHotkey, out uint shotMods, out uint shotVk))
            conflicts.Add("format-screenshot");
        if (conflicts.Count > 0)
            return new Result(false, "热键格式不正确，请使用形如 Ctrl+Shift+C 的组合键", conflicts.ToArray());

        if (copyMods == shotMods && copyVk == shotVk)
            conflicts.Add("duplicate");

        HashSet<string> owned = ownHotkeys is null
            ? []
            : new HashSet<string>(ownHotkeys, StringComparer.OrdinalIgnoreCase);
        bool copyFree = owned.Contains(hotkey.Trim()) || IsFree(copyMods, copyVk, 0x7A01);
        bool shotFree = owned.Contains(screenshotHotkey.Trim()) || IsFree(shotMods, shotVk, 0x7A02);
        if (!copyFree)
            conflicts.Add("occupied-copy");
        if (!shotFree)
            conflicts.Add("occupied-screenshot");

        if (conflicts.Count == 0)
            return new Result(true, "快捷键可用，无冲突", []);

        List<string> messages = [];
        if (conflicts.Contains("duplicate"))
            messages.Add("复制与截图热键不能相同");
        if (!copyFree)
            messages.Add("复制热键已被系统或其他程序占用");
        if (!shotFree)
            messages.Add("截图热键已被系统或其他程序占用");
        return new Result(false, string.Join("；", messages), conflicts.ToArray());
    }

    /// <summary>
    /// 校验复制、截图与增强粘贴三个热键：格式、两两互冲与系统占用，并给出可读提示。
    /// </summary>
    /// <param name="hotkey">复制热键。</param>
    /// <param name="screenshotHotkey">截图热键。</param>
    /// <param name="pasteHotkey">增强粘贴热键。</param>
    /// <param name="ownHotkeys">当前程序自身已注册、检测占用时应忽略的热键集合。</param>
    /// <returns>校验结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:05:20</since>
    public static Result ValidateAll(string hotkey, string screenshotHotkey, string pasteHotkey,
        IReadOnlyCollection<string>? ownHotkeys = null)
    {
        List<string> conflicts = [];
        if (!TryParse(hotkey, out uint copyMods, out uint copyVk))
            conflicts.Add("format-copy");
        if (!TryParse(screenshotHotkey, out uint shotMods, out uint shotVk))
            conflicts.Add("format-screenshot");
        if (!TryParse(pasteHotkey, out uint pasteMods, out uint pasteVk))
            conflicts.Add("format-paste");
        if (conflicts.Count > 0)
            return new Result(false, "热键格式不正确，请使用形如 Ctrl+Shift+C 的组合键", conflicts.ToArray());

        bool dupCopyShot = copyMods == shotMods && copyVk == shotVk;
        bool dupCopyPaste = copyMods == pasteMods && copyVk == pasteVk;
        bool dupShotPaste = shotMods == pasteMods && shotVk == pasteVk;
        if (dupCopyShot || dupCopyPaste || dupShotPaste) conflicts.Add("duplicate");

        HashSet<string> owned = ownHotkeys is null
            ? []
            : new HashSet<string>(ownHotkeys, StringComparer.OrdinalIgnoreCase);
        bool copyFree = owned.Contains(hotkey.Trim()) || IsFree(copyMods, copyVk, 0x7A01);
        bool shotFree = owned.Contains(screenshotHotkey.Trim()) || IsFree(shotMods, shotVk, 0x7A02);
        bool pasteFree = owned.Contains(pasteHotkey.Trim()) || IsFree(pasteMods, pasteVk, 0x7A04);
        if (!copyFree) conflicts.Add("occupied-copy");
        if (!shotFree) conflicts.Add("occupied-screenshot");
        if (!pasteFree) conflicts.Add("occupied-paste");

        if (conflicts.Count == 0)
            return new Result(true, "快捷键可用，无冲突", []);

        List<string> messages = [];
        if (conflicts.Contains("duplicate")) messages.Add("复制、截图与增强粘贴热键不能相同");
        if (!copyFree) messages.Add("复制热键已被系统或其他程序占用");
        if (!shotFree) messages.Add("截图热键已被系统或其他程序占用");
        if (!pasteFree) messages.Add("增强粘贴热键已被系统或其他程序占用");
        return new Result(false, string.Join("；", messages), conflicts.ToArray());
    }

    /// <summary>仅校验热键自身是否被占用，用于单键输入检查。</summary>
    /// <param name="hotkey">热键文本。</param>
    /// <returns>校验结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:04</since>
    public static Result CheckSingle(string hotkey)
    {
        if (!TryParse(hotkey, out uint mods, out uint vk))
            return new Result(false, "热键格式不正确，请使用形如 Ctrl+Shift+C 的组合键", ["format"]);
        bool free = IsFree(mods, vk, 0x7A03);
        return free
            ? new Result(true, "该快捷键可用", [])
            : new Result(false, "该快捷键已被系统或其他程序占用", ["occupied"]);
    }

    /// <summary>解析热键文本，非法时返回 false 而不抛异常。</summary>
    /// <param name="hotkey">热键文本。</param>
    /// <param name="modifiers">输出修饰键。</param>
    /// <param name="vk">输出虚拟键码。</param>
    /// <returns>是否合法。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:06</since>
    private static bool TryParse(string hotkey, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        try
        {
            (modifiers, vk) = HotKeyNative.ParseHotKey(hotkey);
            return !string.IsNullOrWhiteSpace(hotkey) && vk != 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>尝试注册并立即注销热键，判断是否空闲。</summary>
    /// <param name="modifiers">修饰键。</param>
    /// <param name="vk">虚拟键码。</param>
    /// <param name="id">临时热键标识。</param>
    /// <returns>热键是否空闲。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:08</since>
    private static bool IsFree(uint modifiers, uint vk, int id)
    {
        if (!RegisterHotKey(IntPtr.Zero, id, modifiers, vk))
            return false;
        UnregisterHotKey(IntPtr.Zero, id);
        return true;
    }
}
