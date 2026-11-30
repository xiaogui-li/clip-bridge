using System.Reflection;

namespace ClipBridge.Platform;

/// <summary>
/// Web 资源管理器：把编译期嵌入的 Vue dist 资源解压到临时目录，
/// 供 StatusApi 以静态文件方式提供。进程退出时自动清理。
/// 资源 LogicalName 形如 Web.dist.index.html / Web.dist.assets.index-XXXX.js。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 10:54:20</since>
public sealed class WebAssets : IDisposable
{
    private const string Prefix = "Web.dist.";
    private readonly string _tempRoot;

    /// <summary>获取解压后的静态文件根目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:54:22</since>
    public string WebRoot => _tempRoot;

    /// <summary>初始化并把嵌入资源解压到进程临时目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:54:24</since>
    public WebAssets()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "clipbridge-web-" + Environment.ProcessId);
        Directory.CreateDirectory(_tempRoot);
        Assembly assembly = Assembly.GetExecutingAssembly();
        foreach (string name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal))
                continue;
            string relative = name[Prefix.Length..].Replace('\\', '/');
            string target = Path.Combine(_tempRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using Stream source = assembly.GetManifestResourceStream(name)!;
            using FileStream dest = File.Create(target);
            source.CopyTo(dest);
        }
    }

    /// <summary>清理临时目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:54:26</since>
    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, true); } catch (IOException) { }
    }
}
