using System.Text;

namespace ClipBridge.Platform;

/// <summary>
/// 存储目录定位器：把实际配置目录记录在用户目录的指针文件中，
/// 避免安装目录被 zip 解压覆盖后固化配置丢失。
/// 优先级：CLIPBRIDGE_STORAGE_DIR 环境变量 > 用户目录指针文件 > exe 所在目录。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:38:34</since>
public static class StorageLocator
{
    /// <summary>指针文件名，位于 %APPDATA%\ClipBridge 下，不属于安装目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:50</since>
    private const string PointerFileName = "storage-path.txt";

    /// <summary>可强制覆盖存储目录的环境变量名，便于绿色部署或无用户目录场景。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:52</since>
    private const string EnvironmentVariableName = "CLIPBRIDGE_STORAGE_DIR";

    /// <summary>获取默认存储目录，即 exe 所在工作目录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:46</since>
    public static string DefaultDirectory => AppContext.BaseDirectory;

    /// <summary>获取用户目录中的指针文件完整路径。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:48</since>
    public static string PointerFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClipBridge", PointerFileName);

    /// <summary>
    /// 解析当前生效的存储目录。环境变量与指针文件都指向无效目录时回退到安装目录。
    /// </summary>
    /// <returns>已验证存在且可写的绝对路径。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:36</since>
    public static string Resolve()
    {
        string? env = Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (!string.IsNullOrWhiteSpace(env)
            && TryNormalize(env, out string envDir, out _)
            && EnsureWritable(envDir, out _))
        {
            return envDir;
        }

        try
        {
            if (File.Exists(PointerFilePath))
            {
                // 指针文件由 Persist 以带 BOM 的 UTF-8 写入，部分 .NET 运行时不会自动去掉
                // U+FEFF，导致路径解析失败并回退到 exe 目录；显式剥离 BOM 后存储目录才稳定。
                string text = File.ReadAllText(PointerFilePath, Encoding.UTF8)
                    .Trim().Trim('\uFEFF').Trim();
                if (!string.IsNullOrWhiteSpace(text)
                    && TryNormalize(text, out string savedDir, out _)
                    && EnsureWritable(savedDir, out _))
                {
                    return savedDir;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[storage] 读取指针文件失败：{ex.Message}");
        }

        return DefaultDirectory;
    }

    /// <summary>
    /// 把用户输入的路径规范化为绝对路径，并去掉首尾引号。
    /// </summary>
    /// <param name="raw">原始路径文本。</param>
    /// <param name="directory">规范化后的绝对路径。</param>
    /// <param name="error">失败原因。</param>
    /// <returns>路径是否合法。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:38</since>
    public static bool TryNormalize(string? raw, out string directory, out string error)
    {
        directory = string.Empty;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "目录不能为空";
            return false;
        }

        string text = raw.Trim().Trim('\uFEFF').Trim().Trim('"').Trim('\'');
        try
        {
            directory = Path.GetFullPath(text);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "目录路径不合法：" + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 确保目录存在且可写；通过写入并删除临时文件实测，而不是只看权限位。
    /// </summary>
    /// <param name="directory">待检查目录。</param>
    /// <param name="error">失败原因。</param>
    /// <returns>目录是否可写。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:40</since>
    public static bool EnsureWritable(string directory, out string error)
    {
        error = string.Empty;
        string probe = Path.Combine(directory, ".clipbridge-write-test");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = "目录不可写：" + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 把生效目录原子写入用户目录指针文件，使下次启动继续使用自定义目录。
    /// </summary>
    /// <param name="directory">待持久化的绝对路径。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:42</since>
    public static void Persist(string directory)
    {
        string path = PointerFilePath;
        string? parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);
        string temp = path + ".tmp";
        // 无 BOM 写入：避免部分运行时读取时把 U+FEFF 当作路径首字符导致解析失败。
        File.WriteAllText(temp, directory, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }

    /// <summary>
    /// 判断目录是否为默认安装目录（即尚未自定义存储位置）。
    /// </summary>
    /// <param name="directory">待判断目录。</param>
    /// <returns>是否为默认目录。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:38:44</since>
    public static bool IsDefault(string directory) =>
        string.Equals(Path.GetFullPath(directory), Path.GetFullPath(DefaultDirectory), StringComparison.OrdinalIgnoreCase);
}
