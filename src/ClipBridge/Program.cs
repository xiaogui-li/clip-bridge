using System.Diagnostics;
using ClipBridge.Platform;
using ClipBridge.Protocol;
using ClipBridge.Roles;

namespace ClipBridge;

/// <summary>
/// ClipBridge 单一 exe 入口：按 --role 切换到 receiver / sender 两条完全隔离的初始化路径。
/// 同一进程只启用一个角色，协议层与剪贴板层由两个角色共享。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:59:40</since>
public static class Program
{
    /// <summary>程序主入口，解析参数并分发到对应角色；UI 模式从生效存储目录加载持久化配置，并向状态接口注入发送端视角的接收端列表。同步入口确保 [STAThread] 对 WinForms/WebView2 生效。</summary>
    /// <param name="args">命令行参数。</param>
    /// <returns>退出码：0 正常，非 0 表示参数或运行错误。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:26</since>
    [STAThread]
    public static int Main(string[] args)
    {
        Dictionary<string, string> options = ParseArgs(args);
        string role = options.GetValueOrDefault("role", "ui");

        switch (role.ToLowerInvariant())
        {
            case "receiver":
            {
                int port = GetInt(options, "port", 47831);
                string key = GetRequired(options, "key");
                string outDir = options.GetValueOrDefault("out-dir", "./inbox");
                int apiPort = GetInt(options, "api-port", 47832);
                Directory.CreateDirectory(outDir);
                ReceiverRole.Run(port, key, outDir, apiPort);
                return 0;
            }
            case "sender":
            {
                string host = GetRequired(options, "host");
                int port = GetInt(options, "port", 47831);
                string key = GetRequired(options, "key");
                string mode = options.GetValueOrDefault("mode", "hotkey");
                if (mode == "test")
                {
                    string text = GetRequired(options, "text");
                    SenderRole.RunTestAsync(host, port, key, text).GetAwaiter().GetResult();
                    return 0;
                }
                string hotkey = options.GetValueOrDefault("hotkey", "Ctrl+Shift+C");
                string screenshotHotkey = options.GetValueOrDefault("screenshot-hotkey", "Ctrl+Shift+A");
                SenderRole.RunHotkey(host, port, key, hotkey, screenshotHotkey);
                return 0;
            }
            case "ui":
            {
                int apiPort = GetInt(options, "api-port", 47832);
                // 单实例：已有界面进程时只唤醒它的窗口，不再启动第二个实例抢占端口与热键。
                using SingleInstanceGuard guard = new();
                if (!guard.Acquired)
                {
                    bool awakened = SingleInstanceGuard.NotifyExisting(apiPort, 47832);
                    Console.WriteLine(awakened
                        ? "[ui] 已有界面实例在运行，已请求唤出窗口，本进程退出。"
                        : "[ui] 已有界面实例在运行，但唤醒请求未成功，本进程退出。");
                    return 0;
                }
                int recvPort = GetInt(options, "port", 47831);
                string key = options.GetValueOrDefault("key", "mysecret123");
                string targetHost = options.GetValueOrDefault("target-host", "127.0.0.1");
                string hotkey = options.GetValueOrDefault("hotkey", "Ctrl+Shift+C");
                string screenshotHotkey = options.GetValueOrDefault("screenshot-hotkey", "Ctrl+Shift+A");
                string pasteHotkey = options.GetValueOrDefault("paste-hotkey", "Ctrl+Alt+V");
                using WebAssets assets = new();
                UiStateStore uiState = new();
                // 趋势图分钟桶与累计统计落在存储目录，启动时先加载历史数据。
                TransferStats.Initialize();
                AppSettings settings = AppSettings.Load(key, targetHost, key, recvPort, AppSettings.DefaultPort,
                    hotkey, screenshotHotkey, pasteHotkey);
                // 统一配置快照：状态、热键保存、存储迁移与端口保存共用，避免遗漏字段。
                object CurrentConfig() => new
                {
                    receiverKey = settings.ReceiverKey,
                    senderHost = settings.SenderTargetHost,
                    senderKey = settings.SenderKey,
                    receiverPort = settings.ReceiverPort,
                    senderPort = settings.SenderPort,
                    hotkey = settings.Hotkey,
                    screenshotHotkey = settings.ScreenshotHotkey,
                    pasteHotkey = settings.PasteHotkey,
                    configFile = settings.FilePath
                };
                using ReceiverHost receiver = new(settings.ReceiverPort, () => settings.ReceiverKey);
                using SenderHost sender = new(settings);
                // 本地截图服务与发送端解耦：UI 进程启动即常驻，截图写入本机剪贴板或另存文件。
                using LocalScreenshotService screenshot = new(settings);
                screenshot.Start();
                // 增强粘贴服务：UI 进程启动即常驻，资源管理器/桌面有文件标记时按需拉取，否则普通粘贴。
                // 回连来源端使用本端发送端密钥（两端默认密钥一致，与互联升级相同约定）。
                using EnhancedPasteHost pasteHost = new(settings.PasteHotkey, () => settings.SenderKey);
                pasteHost.Start();
                // 每次界面进程启动即异步检查更新；结果缓存在服务中，页面启动后读取并按需弹窗。
                // 互联升级回连对端接收端时使用本端发送端密钥（两端默认密钥一致）。
                UpdateService updateService = new(() => UiRole.ExitApplication(), () => settings.SenderKey);
                _ = updateService.CheckAsync();

                // 收发启停状态持久化：HTTP 与托盘两条启停路径都经包装委托落盘，下次启动自动恢复。
                UiState restored = uiState.Load();
                void PersistRunning() => uiState.UpdateRunning(sender.IsRunning, receiver.IsRunning);
                // 互联更新只在收发服务真正启动后才调度一次探测：外网检查仍在启动时立即执行，二者互不干扰。
                bool StartReceiverPersisted()
                {
                    bool ok = receiver.Start();
                    PersistRunning();
                    if (ok) updateService.SchedulePeerCheck();
                    return ok;
                }
                void StopReceiverPersisted() { receiver.Stop(); PersistRunning(); }
                bool StartSenderPersisted()
                {
                    bool ok = sender.Start();
                    PersistRunning();
                    if (ok) updateService.SchedulePeerCheck();
                    return ok;
                }
                void StopSenderPersisted() { sender.Stop(); PersistRunning(); }
                bool autoStartedService = false;
                if (restored.ReceiverRunning)
                {
                    // 快速重启时 47831 可能尚未完全释放，Start 内部捕获 SocketException 返回 false；
                    // 用递增间隔重试最多 5 次（约 4.8 秒），避免自动恢复因系统端口延迟而失效。
                    for (int attempt = 0; attempt < 5 && !receiver.IsRunning; attempt++)
                    {
                        try { receiver.Start(); }
                        catch (Exception ex) { Console.Error.WriteLine($"[ui] 恢复接收端失败：{ex.Message}"); }
                        if (!receiver.IsRunning)
                            Thread.Sleep(400 * (attempt + 1));
                    }
                    autoStartedService = receiver.IsRunning;
                }
                if (restored.SenderRunning)
                {
                    try { sender.Start(); }
                    catch (Exception ex) { Console.Error.WriteLine($"[ui] 恢复发送端失败：{ex.Message}"); }
                    autoStartedService = autoStartedService || sender.IsRunning;
                }
                PersistRunning();
                // 自动恢复成功后同样触发一次互联探测；进程级去重保证不重复检查。
                if (autoStartedService) updateService.SchedulePeerCheck();

                using StatusApi api = new(apiPort, assets.WebRoot,
                    () => receiver.IsRunning,
                    StartReceiverPersisted,
                    StopReceiverPersisted,
                    () => sender.IsRunning,
                    StartSenderPersisted,
                    StopSenderPersisted,
                    () => new
                    {
                        connected = sender.IsConnected,
                        target = sender.Target,
                        hotkey = sender.Hotkey,
                        lastError = sender.LastError
                    },
                    () => new[]
                    {
                        new
                        {
                            receiverId = $"{settings.SenderTargetHost}:{settings.SenderPort}",
                            host = settings.SenderTargetHost,
                            port = settings.SenderPort,
                            connected = sender.IsConnected,
                            target = sender.Target,
                            lastError = sender.LastError
                        }
                    },
                    () => CurrentConfig(),
                    (host, newKey, port) =>
                    {
                        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(newKey))
                            return false;
                        bool changed = settings.UpdateSender(host, newKey, port);
                        if (changed && sender.IsRunning)
                        {
                            sender.Stop();
                            sender.Start();
                        }
                        return changed;
                    },
                    port =>
                    {
                        bool wasRunning = receiver.IsRunning;
                        bool portChanged = receiver.Port != (port >= 1 && port <= 65535 ? port : AppSettings.DefaultPort);
                        if (portChanged && wasRunning)
                            receiver.Stop();
                        bool changed = settings.UpdateReceiverPort(port);
                        if (portChanged)
                            receiver.UpdatePort(settings.ReceiverPort);
                        if (portChanged && wasRunning)
                        {
                            for (int attempt = 0; attempt < 5 && !receiver.IsRunning; attempt++)
                            {
                                try { receiver.Start(); }
                                catch (Exception ex) { Console.Error.WriteLine($"[ui] 端口变更后重启接收端失败：{ex.Message}"); }
                                if (!receiver.IsRunning)
                                    Thread.Sleep(400 * (attempt + 1));
                            }
                        }
                        PersistRunning();
                        return new
                        {
                            ok = true,
                            changed,
                            receiverPort = settings.ReceiverPort,
                            config = CurrentConfig()
                        };
                    },
                    (hotkeyValue, screenshotValue, pasteValue) =>
                    {
                        string oldCopy = settings.Hotkey;
                        string oldShot = settings.ScreenshotHotkey;
                        bool changed = settings.UpdateHotkeys(hotkeyValue, screenshotValue, pasteValue);
                        bool copyChanged = changed && !string.Equals(oldCopy, settings.Hotkey, StringComparison.OrdinalIgnoreCase);
                        bool shotChanged = changed && !string.Equals(oldShot, settings.ScreenshotHotkey, StringComparison.OrdinalIgnoreCase);
                        if (copyChanged && sender.IsRunning)
                        {
                            sender.Stop();
                            sender.Start();
                        }
                        if (shotChanged && screenshot.IsRunning)
                        {
                            screenshot.Stop();
                            screenshot.Start();
                        }
                        if (changed) pasteHost.UpdateHotkey(settings.PasteHotkey);
                        return new
                        {
                            ok = true,
                            changed,
                            requiresRestart = false,
                            config = CurrentConfig()
                        };
                    },
                                    // 截图服务常驻，其热键始终算作自身已注册；复制热键仅发送端运行时计入。
                                    () =>
                                    {
                                        List<string> own = [settings.ScreenshotHotkey, settings.PasteHotkey];
                                        if (sender.IsRunning)
                                            own.Add(settings.Hotkey);
                                        return own.ToArray();
                                    },
                    () => settings.RegenerateReceiverKey(),
                    () => settings.GetStorageInfo(),
                    path =>
                    {
                        StorageChangeResult result = settings.ChangeStorageDirectory(path);
                        if (result.Ok)
                            TransferStats.ChangeStorage(result.Directory);
                        bool needRestart = result.RequiresRestart
                            || (result.ValuesChanged && (receiver.IsRunning || sender.IsRunning));
                        return new
                        {
                            ok = result.Ok,
                            message = result.Message,
                            requiresRestart = needRestart,
                            moved = result.Moved,
                            backupPath = result.BackupPath,
                            pointerPersisted = result.PointerPersisted,
                            valuesChanged = result.ValuesChanged,
                            storage = settings.GetStorageInfo(),
                            config = CurrentConfig()
                        };
                    },
                    path =>
                    {
                        ProcessStartInfo psi = new("explorer.exe") { UseShellExecute = true };
                        psi.ArgumentList.Add(path);
                        Process.Start(psi);
                    },
                    path =>
                    {
                        string? picked = UiRole.BrowseFolder(path);
                        return new
                        {
                            ok = !string.IsNullOrEmpty(picked),
                            path = picked ?? string.Empty,
                            cancelled = string.IsNullOrEmpty(picked)
                        };
                    },
                    () => uiState.Current,
                    (width, collapsed, closeBehavior) =>
                    {
                        if (width != int.MinValue)
                            uiState.UpdateSidebar(width, collapsed);
                        if (closeBehavior != int.MinValue)
                            uiState.UpdateCloseBehavior(closeBehavior);
                        return new { ok = true, uiState = uiState.Current };
                    },
                    () => UiRole.ExitApplication(),
                    () => UiRole.MinimizeToTray(),
                    () => UiRole.ShowFromTray(),
                    updateService,
                    () => FileTransferService.Cancel(),
                    paths =>
                    {
                        try
                        {
                            string sid = $"{Environment.MachineName}-{Environment.ProcessId}";
                            FileTransferService.SendOfferAsync(settings.SenderTargetHost, settings.SenderPort,
                                settings.SenderKey, paths, sid).GetAwaiter().GetResult();
                            return new { ok = true, paths = paths.Length };
                        }
                        catch (Exception ex) { return new { ok = false, message = ex.Message }; }
                    },
                    target =>
                    {
                        FileTransferService.PullOutcome outcome =
                            FileTransferService.PullAsync(target, () => settings.SenderKey).GetAwaiter().GetResult();
                        return new
                        {
                            ok = outcome.Ok,
                            cancelled = outcome.Cancelled,
                            verifiedFiles = outcome.VerifiedFiles,
                            targetDirectory = outcome.TargetDirectory,
                            message = outcome.Message
                        };
                    });
                api.Start();
                string url = options.GetValueOrDefault("url", $"http://127.0.0.1:{apiPort}/");
                // 托盘菜单快捷开关直接复用 UI 内嵌的收发服务与截图服务，避免走 HTTP 绕行。
                UiRole.ConfigureTrayActions(
                    () => receiver.IsRunning, () => StartReceiverPersisted(), StopReceiverPersisted,
                    () => sender.IsRunning, () => StartSenderPersisted(), StopSenderPersisted,
                    () => screenshot.CaptureOnce());
                UiRole.Run(url, stateStore: uiState);
                return 0;
            }
            default:
                Console.Error.WriteLine($"[main] 未知角色 {role}");
                PrintUsage();
                return 1;
        }
    }

    /// <summary>把 --key value / --key=value 两种形式统一解析为字典。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:44</since>
    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
                continue;
            string name = arg[2..];
            if (name.Contains('='))
            {
                int eq = name.IndexOf('=');
                result[name[..eq]] = name[(eq + 1)..];
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                result[name] = args[++i];
            }
            else
            {
                result[name] = string.Empty;
            }
        }
        return result;
    }

    /// <summary>读取必填参数，缺失时显式报错。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:46</since>
    private static string GetRequired(Dictionary<string, string> options, string name)
    {
        if (!options.TryGetValue(name, out string? value) || string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"缺少必填参数 --{name}");
        return value;
    }

    /// <summary>读取整数参数，非法时显式报错。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:48</since>
    private static int GetInt(Dictionary<string, string> options, string name, int defaultValue)
    {
        if (!options.TryGetValue(name, out string? value) || string.IsNullOrWhiteSpace(value))
            return defaultValue;
        if (!int.TryParse(value, out int result))
            throw new ArgumentException($"参数 --{name} 不是合法整数：{value}");
        return result;
    }

    /// <summary>打印命令行用法。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:18</since>
    private static void PrintUsage()
    {
        Console.Error.WriteLine("""
            ClipBridge — 跨机剪贴板桥（单一 exe，--role 切换角色）

            用法:
              clipbridge.exe --role receiver --port 47831 --key <共享密钥> --out-dir ./inbox
              clipbridge.exe --role sender --host <本机IP> --port 47831 --key <共享密钥> [--hotkey Ctrl+Shift+C] [--screenshot-hotkey Ctrl+Shift+A]
              clipbridge.exe --role sender --mode test --text "hello" --host 127.0.0.1 --port 47831 --key <共享密钥>
              clipbridge.exe --role ui [--api-port 47832] [--url http://127.0.0.1:47832/]
            """);
    }
}
