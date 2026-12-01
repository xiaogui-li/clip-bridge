using Microsoft.Win32;

namespace ClipBridge.Platform;

/// <summary>
/// Windows 开机自启动管理：通过当前用户注册表的 Run 项登记或移除本程序。
/// 启动命令始终取当前进程的 exe 完整路径，解压升级到任意目录后重新开启即可覆盖旧路径；
/// 只写用户注册表，不往安装目录落文件，避免解压覆盖导致设置丢失。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 12:43:20</since>
public static class AutoStartService
{
    /// <summary>当前用户自启动项所在的注册表路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:22</since>
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>自启动项名称，避免与其他产品的启动项冲突。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:23</since>
    private const string EntryName = "ClipBridge";

    /// <summary>
    /// 判断开机自启动是否已指向当前 exe。启动项不存在、指向其他路径或注册表读取失败时均返回 false。
    /// </summary>
    /// <returns>当前 exe 是否已在用户登录时自动启动。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:25</since>
    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return CommandMatches(key?.GetValue(EntryName) as string);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 开启或关闭开机自启动：开启时把当前 exe 路径写入 Run 项（已有旧路径会被覆盖），关闭时删除该值。
    /// 仅影响当前用户；注册表不可写时返回失败原因，不抛出异常。
    /// </summary>
    /// <param name="enabled">true 开启，false 关闭。</param>
    /// <returns>操作结果：是否成功、当前是否已启用、给界面展示的说明。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:28</since>
    public static (bool Ok, bool Enabled, string Message) SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, true)
                ?? throw new InvalidOperationException("无法打开当前用户的自启动注册表项");
            if (enabled)
            {
                string exePath = Environment.ProcessPath ?? string.Empty;
                if (string.IsNullOrWhiteSpace(exePath))
                    return (false, false, "无法获取当前程序路径，开启失败");
                key.SetValue(EntryName, $"\"{exePath}\"", RegistryValueKind.String);
                return (true, true, "已开启开机自启动");
            }
            if (key.GetValue(EntryName) is not null)
                key.DeleteValue(EntryName, false);
            return (true, false, "已关闭开机自启动");
        }
        catch (Exception ex)
        {
            return (false, IsEnabled(), "写入开机自启动设置失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 比较注册表启动命令是否指向当前 exe：去掉包裹引号后按完整路径忽略大小写比较。
    /// </summary>
    /// <param name="command">注册表中保存的启动命令。</param>
    /// <returns>命令与当前 exe 一致时返回 true。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:31</since>
    private static bool CommandMatches(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        string exePath = Environment.ProcessPath ?? string.Empty;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        return string.Equals(command.Trim().Trim('"'), exePath, StringComparison.OrdinalIgnoreCase);
    }
}
