using System.Reflection;
using System.Text.RegularExpressions;

namespace ClipBridge.Platform;

/// <summary>
/// 应用版本信息：对外统一使用三段式 x.y.z，取自程序集 Version/InformationalVersion，
/// 避免界面展示版本与发布包版本各写一份。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 23:14:10</since>
public static class AppVersion
{
    /// <summary>无法从程序集读取时的回退值，需与 csproj 的 Version 保持一致。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:14:12</since>
    private const string Fallback = "0.0.3";

    /// <summary>当前应用版本（三段式）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:14:14</since>
    public static string Current { get; } = Resolve();

    /// <summary>带架构的安装包文件名，如 clipbridge-win-x64-1.0.0.exe。</summary>
    /// <param name="arch">目标架构，如 x64。</param>
    /// <returns>安装包文件名。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:14:16</since>
    public static string InstallerFileName(string arch)
    {
        string normalized = string.IsNullOrWhiteSpace(arch) ? "x64" : arch.Trim().ToLowerInvariant();
        return $"clipbridge-win-{normalized}-{Current}.exe";
    }

    /// <summary>从程序集元数据解析三段式版本号，忽略 +commit 之类的后缀。</summary>
    /// <returns>三段式版本字符串。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:14:18</since>
    private static string Resolve()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            Match match = Regex.Match(informational, @"\d+\.\d+\.\d+");
            if (match.Success) return match.Value;
        }
        Version? version = assembly.GetName().Version;
        return version is null ? Fallback : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
