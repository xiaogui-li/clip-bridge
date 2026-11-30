using System.Security.Cryptography;
using System.Text.Json;

namespace ClipBridge.Platform;

/// <summary>
/// 应用运行时配置：集中管理接收端密钥、发送端目标 IP、密钥、端口与热键。
/// 配置文件默认在 exe 同目录，可通过设置页迁移到安装目录之外的目录；
/// 实际目录记录在用户目录指针文件中，解压升级覆盖安装目录后不会丢失。
/// 接收端密钥由接收方提供并可显式重新生成，所有发送方共用。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:39:34</since>
public sealed class AppSettings
{
    /// <summary>配置文件名，随存储目录一起迁移。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:20:02</since>
    private const string FileName = "clipbridge.settings.json";

    /// <summary>收发端口默认值：配置留空或非法时统一回退到 47831。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:00</since>
    public const int DefaultPort = 47831;

    /// <summary>JSON 序列化选项：忽略属性名大小写，兼容历史手工编辑文件。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:20:04</since>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>获取配置文件完整路径，随存储目录切换而更新。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:36</since>
    public string FilePath { get; private set; }

    /// <summary>获取或设置接收端密钥（接收方提供，多个发送方共用；可显式重新生成）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:00:46</since>
    public string ReceiverKey { get; set; }

    /// <summary>获取或设置发送端目标 IP（页面可配置）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:19:50</since>
    public string SenderTargetHost { get; set; }

    /// <summary>获取或设置发送端密钥（页面可配置，需与接收端一致）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 11:19:52</since>
    public string SenderKey { get; set; }

    /// <summary>获取或设置接收端监听端口，切换存储目录时允许从新文件重载。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:02</since>
    public int ReceiverPort { get; private set; }

    /// <summary>获取或设置发送端目标端口，切换存储目录时允许从新文件重载。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:38</since>
    public int SenderPort { get; private set; }

    /// <summary>获取或设置复制热键文本，切换存储目录时允许从新文件重载。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:40</since>
    public string Hotkey { get; private set; }

    /// <summary>获取或设置截图热键文本，切换存储目录时允许从新文件重载。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:40</since>
    public string ScreenshotHotkey { get; private set; }

    /// <summary>获取或设置增强粘贴热键文本，切换存储目录时允许从新文件重载。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:05:00</since>
    public string PasteHotkey { get; private set; }

    /// <summary>配置文件落盘格式：与公开属性一一对应。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:20:08</since>
    private sealed class SettingsFile
    {
        /// <summary>接收端密钥。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 12:20:10</since>
        public string ReceiverKey { get; set; } = string.Empty;

        /// <summary>发送端目标 IP。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 12:20:12</since>
        public string SenderHost { get; set; } = string.Empty;

        /// <summary>发送端密钥。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 12:20:14</since>
        public string SenderKey { get; set; } = string.Empty;

        /// <summary>接收端监听端口。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 22:55:04</since>
        public int ReceiverPort { get; set; }

        /// <summary>发送端目标端口。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 12:20:16</since>
        public int SenderPort { get; set; }

        /// <summary>复制热键文本。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 12:20:18</since>
        public string Hotkey { get; set; } = string.Empty;

        /// <summary>截图热键文本。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-11-30 16:35:42</since>
        public string ScreenshotHotkey { get; set; } = string.Empty;

        /// <summary>增强粘贴热键文本。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-12-01 02:05:02</since>
        public string PasteHotkey { get; set; } = string.Empty;
    }

    /// <summary>
    /// 从当前生效的存储目录加载配置；首次运行自动落盘。
    /// 若自定义目录还没有配置文件而安装目录存在旧文件，则自动复制旧配置，避免升级后设置丢失。
    /// </summary>
    /// <param name="receiverKey">默认接收端密钥。</param>
    /// <param name="senderHost">默认发送端目标 IP。</param>
    /// <param name="senderKey">默认发送端密钥。</param>
    /// <param name="receiverPort">默认接收端监听端口。</param>
    /// <param name="senderPort">默认发送端目标端口。</param>
    /// <param name="hotkey">默认复制热键文本。</param>
    /// <param name="screenshotHotkey">默认截图热键文本。</param>
    /// <param name="pasteHotkey">默认增强粘贴热键文本。</param>
    /// <returns>已加载或已初始化的配置实例。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:06</since>
    public static AppSettings Load(string receiverKey, string senderHost, string senderKey,
        int receiverPort, int senderPort, string hotkey, string screenshotHotkey, string pasteHotkey)
    {
        string storageDir = StorageLocator.Resolve();
        string filePath = Path.Combine(storageDir, FileName);
        bool existed = File.Exists(filePath);

        if (!existed)
        {
            string legacy = Path.Combine(StorageLocator.DefaultDirectory, FileName);
            if (!string.Equals(legacy, filePath, StringComparison.OrdinalIgnoreCase) && File.Exists(legacy))
            {
                try
                {
                    Directory.CreateDirectory(storageDir);
                    File.Copy(legacy, filePath, true);
                    existed = true;
                    Console.WriteLine($"[settings] 已自动复制安装目录旧配置到 {filePath}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"[settings] 旧配置迁移失败：{ex.Message}");
                }
            }
        }

        SettingsFile file = ReadFile(filePath);
        AppSettings settings = new(
            string.IsNullOrWhiteSpace(file.ReceiverKey) ? receiverKey : file.ReceiverKey,
            string.IsNullOrWhiteSpace(file.SenderHost) ? senderHost : file.SenderHost,
            string.IsNullOrWhiteSpace(file.SenderKey) ? senderKey : file.SenderKey,
            NormalizePort(file.ReceiverPort, receiverPort),
            NormalizePort(file.SenderPort, senderPort),
            string.IsNullOrWhiteSpace(file.Hotkey) ? hotkey : file.Hotkey,
            string.IsNullOrWhiteSpace(file.ScreenshotHotkey) ? screenshotHotkey : file.ScreenshotHotkey,
            string.IsNullOrWhiteSpace(file.PasteHotkey) ? pasteHotkey : file.PasteHotkey,
            filePath);

        // 旧版配置文件可能缺少新增字段（如 ReceiverPort），加载时用默认值补齐并立即落盘，
        // 确保存储目录中的文件始终包含当前程序使用的全部配置项。
        bool needsMigration = existed && (
            string.IsNullOrWhiteSpace(file.ReceiverKey)
            || string.IsNullOrWhiteSpace(file.SenderHost)
            || string.IsNullOrWhiteSpace(file.SenderKey)
            || file.ReceiverPort < 1 || file.ReceiverPort > 65535
            || file.SenderPort < 1 || file.SenderPort > 65535
            || string.IsNullOrWhiteSpace(file.Hotkey)
            || string.IsNullOrWhiteSpace(file.ScreenshotHotkey)
            || string.IsNullOrWhiteSpace(file.PasteHotkey));
        if (!existed || needsMigration)
            settings.Save();
        Console.WriteLine($"[settings] 配置已加载：{filePath}");
        return settings;
    }

    /// <summary>初始化应用配置。</summary>
    /// <param name="receiverKey">接收端密钥。</param>
    /// <param name="senderHost">发送端目标 IP。</param>
    /// <param name="senderKey">发送端密钥。</param>
    /// <param name="receiverPort">接收端监听端口。</param>
    /// <param name="senderPort">发送端目标端口。</param>
    /// <param name="hotkey">复制热键文本。</param>
    /// <param name="screenshotHotkey">截图热键文本。</param>
    /// <param name="pasteHotkey">增强粘贴热键文本。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:08</since>
    public AppSettings(string receiverKey, string senderHost, string senderKey,
        int receiverPort, int senderPort, string hotkey, string screenshotHotkey, string pasteHotkey)
        : this(receiverKey, senderHost, senderKey, receiverPort, senderPort, hotkey, screenshotHotkey, pasteHotkey,
            Path.Combine(StorageLocator.DefaultDirectory, FileName))
    {
    }

    /// <summary>初始化应用配置并指定配置文件路径。</summary>
    /// <param name="receiverKey">接收端密钥。</param>
    /// <param name="senderHost">发送端目标 IP。</param>
    /// <param name="senderKey">发送端密钥。</param>
    /// <param name="receiverPort">接收端监听端口。</param>
    /// <param name="senderPort">发送端目标端口。</param>
    /// <param name="hotkey">复制热键文本。</param>
    /// <param name="screenshotHotkey">截图热键文本。</param>
    /// <param name="pasteHotkey">增强粘贴热键文本。</param>
    /// <param name="filePath">配置文件完整路径。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:10</since>
    private AppSettings(string receiverKey, string senderHost, string senderKey,
        int receiverPort, int senderPort, string hotkey, string screenshotHotkey, string pasteHotkey, string filePath)
    {
        ArgumentNullException.ThrowIfNull(receiverKey);
        ArgumentNullException.ThrowIfNull(senderHost);
        ArgumentNullException.ThrowIfNull(senderKey);
        ArgumentNullException.ThrowIfNull(hotkey);
        ArgumentNullException.ThrowIfNull(screenshotHotkey);
        ArgumentNullException.ThrowIfNull(pasteHotkey);
        ArgumentNullException.ThrowIfNull(filePath);
        ReceiverKey = receiverKey;
        SenderTargetHost = senderHost;
        SenderKey = senderKey;
        ReceiverPort = NormalizePort(receiverPort, DefaultPort);
        SenderPort = NormalizePort(senderPort, DefaultPort);
        Hotkey = hotkey;
        ScreenshotHotkey = screenshotHotkey;
        PasteHotkey = pasteHotkey;
        FilePath = filePath;
    }

    /// <summary>把端口文本或数值规整到 1~65535，非法时回退到默认值。</summary>
    /// <param name="port">待规整端口。</param>
    /// <param name="fallback">回退端口。</param>
    /// <returns>合法端口。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:12</since>
    private static int NormalizePort(int port, int fallback)
        => port >= 1 && port <= 65535 ? port : (fallback >= 1 && fallback <= 65535 ? fallback : DefaultPort);

    /// <summary>
    /// 更新发送端目标 IP、密钥与端口，发生变化时立即落盘。
    /// </summary>
    /// <param name="host">新目标 IP。</param>
    /// <param name="key">新密钥。</param>
    /// <param name="port">新目标端口，留空或非法时使用默认值。</param>
    /// <returns>配置是否与更新前不同。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:14</since>
    public bool UpdateSender(string host, string key, int port)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(key);
        host = host.Trim();
        int normalized = NormalizePort(port, DefaultPort);
        bool changed = !string.Equals(SenderTargetHost, host, StringComparison.Ordinal)
            || !string.Equals(SenderKey, key, StringComparison.Ordinal)
            || SenderPort != normalized;
        SenderTargetHost = host;
        SenderKey = key;
        SenderPort = normalized;
        if (changed)
            Save();
        return changed;
    }

    /// <summary>
    /// 更新接收端监听端口，发生变化时立即落盘。
    /// </summary>
    /// <param name="port">新监听端口，留空或非法时使用默认值。</param>
    /// <returns>配置是否与更新前不同。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:16</since>
    public bool UpdateReceiverPort(int port)
    {
        int normalized = NormalizePort(port, DefaultPort);
        bool changed = ReceiverPort != normalized;
        ReceiverPort = normalized;
        if (changed)
            Save();
        return changed;
    }

    /// <summary>
    /// 更新复制、截图与增强粘贴热键，发生变化时立即落盘。
    /// </summary>
    /// <param name="hotkey">新复制热键。</param>
    /// <param name="screenshotHotkey">新截图热键。</param>
    /// <param name="pasteHotkey">新增强粘贴热键。</param>
    /// <returns>配置是否与更新前不同。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:50</since>
    public bool UpdateHotkeys(string hotkey, string screenshotHotkey, string pasteHotkey)
    {
        ArgumentNullException.ThrowIfNull(hotkey);
        ArgumentNullException.ThrowIfNull(screenshotHotkey);
        ArgumentNullException.ThrowIfNull(pasteHotkey);
        hotkey = hotkey.Trim();
        screenshotHotkey = screenshotHotkey.Trim();
        pasteHotkey = pasteHotkey.Trim();
        bool changed = !string.Equals(Hotkey, hotkey, StringComparison.Ordinal)
            || !string.Equals(ScreenshotHotkey, screenshotHotkey, StringComparison.Ordinal)
            || !string.Equals(PasteHotkey, pasteHotkey, StringComparison.Ordinal);
        Hotkey = hotkey;
        ScreenshotHotkey = screenshotHotkey;
        PasteHotkey = pasteHotkey;
        if (changed)
            Save();
        return changed;
    }

    /// <summary>
    /// 重新生成接收端密钥（24 位 URL 安全随机串）并立即落盘，供多个发送方共用。
    /// 注意：调用后所有仍使用旧密钥的发送方会校验失败，调用方必须先向用户告警。
    /// </summary>
    /// <returns>新生成的接收端密钥。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:20:26</since>
    public string RegenerateReceiverKey()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(18);
        ReceiverKey = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        Save();
        return ReceiverKey;
    }

    /// <summary>
    /// 切换配置存储目录：先把当前配置落盘，再移动或采用目标目录的已有配置，
    /// 最后把新目录写入用户目录指针文件，使解压覆盖安装目录后依然生效。
    /// </summary>
    /// <param name="rawDirectory">用户输入的目标目录。</param>
    /// <returns>迁移结果与是否需要重启的判定。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:38</since>
    public StorageChangeResult ChangeStorageDirectory(string rawDirectory)
    {
        if (!StorageLocator.TryNormalize(rawDirectory, out string target, out string error))
            return StorageChangeResult.Failure(error);
        if (!StorageLocator.EnsureWritable(target, out error))
            return StorageChangeResult.Failure(error);

        string currentDir = Path.GetDirectoryName(FilePath) ?? StorageLocator.DefaultDirectory;
        string newPath = Path.Combine(target, FileName);
        bool same = string.Equals(newPath, FilePath, StringComparison.OrdinalIgnoreCase);
        bool moved = false;
        string backup = string.Empty;

        if (!same)
        {
            Save();
            if (File.Exists(FilePath))
            {
                if (File.Exists(newPath))
                {
                    backup = Path.Combine(currentDir, FileName + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    File.Copy(FilePath, backup, true);
                }
                else
                {
                    File.Move(FilePath, newPath);
                    moved = true;
                }
            }
        }

        bool uiStateMoved = false;
        if (!same)
        {
            string oldUiState = Path.Combine(currentDir, UiStateStore.FileName);
            string newUiState = Path.Combine(target, UiStateStore.FileName);
            if (!string.Equals(oldUiState, newUiState, StringComparison.OrdinalIgnoreCase) && File.Exists(oldUiState))
            {
                try
                {
                    if (File.Exists(newUiState))
                    {
                        string uiBackup = Path.Combine(currentDir,
                            UiStateStore.FileName + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                        File.Copy(oldUiState, uiBackup, true);
                    }
                    else
                    {
                        File.Move(oldUiState, newUiState);
                        uiStateMoved = true;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"[storage] 界面状态迁移失败：{ex.Message}");
                }
            }
        }

        bool pointerOk = true;
        try
        {
            StorageLocator.Persist(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            pointerOk = false;
            error = ex.Message;
            Console.Error.WriteLine($"[storage] 指针写入失败：{ex.Message}");
        }

        string oldKey = ReceiverKey;
        string oldHost = SenderTargetHost;
        string oldSenderKey = SenderKey;
        int oldReceiverPort = ReceiverPort;
        int oldPort = SenderPort;
        string oldHotkey = Hotkey;
        string oldScreenshotHotkey = ScreenshotHotkey;
        string oldPasteHotkey = PasteHotkey;

        FilePath = newPath;
        if (!File.Exists(FilePath))
            Save();

        SettingsFile loaded = ReadFile(FilePath);
        ReceiverKey = string.IsNullOrWhiteSpace(loaded.ReceiverKey) ? ReceiverKey : loaded.ReceiverKey;
        SenderTargetHost = string.IsNullOrWhiteSpace(loaded.SenderHost) ? SenderTargetHost : loaded.SenderHost;
        SenderKey = string.IsNullOrWhiteSpace(loaded.SenderKey) ? SenderKey : loaded.SenderKey;
        ReceiverPort = NormalizePort(loaded.ReceiverPort, ReceiverPort);
        SenderPort = NormalizePort(loaded.SenderPort, SenderPort);
        Hotkey = string.IsNullOrWhiteSpace(loaded.Hotkey) ? Hotkey : loaded.Hotkey;
        ScreenshotHotkey = string.IsNullOrWhiteSpace(loaded.ScreenshotHotkey) ? ScreenshotHotkey : loaded.ScreenshotHotkey;
        PasteHotkey = string.IsNullOrWhiteSpace(loaded.PasteHotkey) ? PasteHotkey : loaded.PasteHotkey;

        bool valuesChanged = !string.Equals(oldKey, ReceiverKey, StringComparison.Ordinal)
            || !string.Equals(oldHost, SenderTargetHost, StringComparison.Ordinal)
            || !string.Equals(oldSenderKey, SenderKey, StringComparison.Ordinal)
            || oldReceiverPort != ReceiverPort
            || oldPort != SenderPort
            || !string.Equals(oldHotkey, Hotkey, StringComparison.Ordinal)
            || !string.Equals(oldScreenshotHotkey, ScreenshotHotkey, StringComparison.Ordinal)
            || !string.Equals(oldPasteHotkey, PasteHotkey, StringComparison.Ordinal);

        string message;
        if (same)
            message = "存储目录未变化，配置位置保持不变。";
        else if (moved)
            message = $"配置已迁移到 {FilePath}，新目录已写入用户目录指针文件。";
        else if (!string.IsNullOrEmpty(backup))
            message = $"目标目录已有配置文件，已采用该文件；原配置备份在 {backup}。";
        else
            message = $"存储目录已切换到 {target}。";

        if (uiStateMoved)
            message += " 界面状态文件已一并迁移。";
        if (!pointerOk)
            message += " 指针写入失败，下次启动可能仍读取旧目录，请手动重启程序确认。";

        return new StorageChangeResult
        {
            Ok = true,
            Message = message,
            Directory = target,
            FilePath = FilePath,
            Moved = moved,
            BackupPath = backup,
            PointerPersisted = pointerOk,
            ValuesChanged = valuesChanged,
            RequiresRestart = !pointerOk || valuesChanged
        };
    }

    /// <summary>
    /// 组装当前存储目录状态供设置页展示。
    /// </summary>
    /// <returns>存储目录状态对象。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:46</since>
    public StorageInfo GetStorageInfo()
    {
        string dir = Path.GetDirectoryName(FilePath) ?? StorageLocator.DefaultDirectory;
        string pointer = StorageLocator.PointerFilePath;
        return new StorageInfo
        {
            Directory = dir,
            FilePath = FilePath,
            DefaultDirectory = StorageLocator.DefaultDirectory,
            Custom = !StorageLocator.IsDefault(dir),
            PointerPath = pointer,
            PointerExists = File.Exists(pointer),
            Exists = File.Exists(FilePath),
            Writable = StorageLocator.EnsureWritable(dir, out _)
        };
    }

    /// <summary>
    /// 读取配置文件；文件缺失或内容损坏时返回空对象，由调用方用默认值兜底。
    /// </summary>
    /// <param name="path">配置文件路径。</param>
    /// <returns>反序列化后的配置对象。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:39:48</since>
    private static SettingsFile ReadFile(string path)
    {
        if (!File.Exists(path))
            return new SettingsFile();
        try
        {
            return JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(path), JsonOptions) ?? new SettingsFile();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[settings] 配置读取失败，使用默认值：{ex.Message}");
            return new SettingsFile();
        }
    }

    /// <summary>把当前配置原子写入当前存储目录；目录不可写时只记录错误，不影响本次运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:52</since>
    private void Save()
    {
        SettingsFile file = new()
        {
            ReceiverKey = ReceiverKey,
            SenderHost = SenderTargetHost,
            SenderKey = SenderKey,
            ReceiverPort = ReceiverPort,
            SenderPort = SenderPort,
            Hotkey = Hotkey,
            ScreenshotHotkey = ScreenshotHotkey,
            PasteHotkey = PasteHotkey
        };
        try
        {
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[settings] 配置写入失败（{FilePath}）：{ex.Message}");
        }
    }
}
