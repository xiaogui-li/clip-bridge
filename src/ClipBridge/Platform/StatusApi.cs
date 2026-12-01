using System.Net;
using System.Text;
using System.Text.Json;
using ClipBridge.Protocol;

namespace ClipBridge.Platform;

/// <summary>
/// 轻量状态 API：基于 HttpListener 提供 /api/status 与静态页面，仅监听回环地址。
/// 不引入 ASP.NET Core，保持单文件体积可控。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:05:22</since>
public sealed class StatusApi : IDisposable
{
    /// <summary>侧栏 Gitee 图标打开的项目主页，固定地址避免外部输入跳转到任意站点。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 15:30:18</since>
    private const string GiteeProjectUrl = "https://gitee.com/li-zeye/clip-bridge";

    private readonly HttpListener _listener = new();
    private readonly string _webRoot;
    private readonly Func<bool>? _isReceiverRunning;
    private readonly Func<bool>? _startReceiver;
    private readonly Action? _stopReceiver;
    private readonly Func<bool>? _isSenderRunning;
    private readonly Func<bool>? _startSender;
    private readonly Action? _stopSender;
    private readonly Func<object?>? _getSenderInfo;
    private readonly Func<object?>? _getReceivers;
    private readonly Func<object?>? _getConfig;
    private readonly Func<string, string, int, bool>? _saveSenderConfig;
    private readonly Func<int, object?>? _saveReceiverPort;
    private readonly Func<string, string, string, object?>? _saveHotkeys;
    private readonly Func<bool>? _cancelFileTransfer;
    private readonly Func<string[], object>? _sendFileOffer;
    private readonly Func<string, object>? _pullFiles;

    /// <summary>查询开机自启动是否指向当前 exe 的委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:34</since>
    private readonly Func<bool>? _getAutoStart;

    /// <summary>开启或关闭开机自启动的委托，返回操作结果与提示。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:35</since>
    private readonly Func<bool, object?>? _setAutoStart;

    private readonly Func<string[]>? _getOwnHotkeys;
    private readonly Func<string>? _regenerateReceiverKey;
    private readonly Func<object?>? _getStorage;
    private readonly Func<string, object?>? _changeStorage;
    private readonly Action<string>? _openStorage;
    private readonly Func<string, object?>? _browseStorage;

    /// <summary>查询界面状态（窗口与侧栏）的委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:23</since>
    private readonly Func<object?>? _getUiState;

    /// <summary>保存侧栏布局与关闭行为的委托，返回落盘结果。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:30</since>
    private readonly Func<int, bool, int, object?>? _saveUiState;

    /// <summary>真正退出应用的委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:01:12</since>
    private readonly Action? _exitApp;

    /// <summary>把窗口收起到系统托盘的委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:01:14</since>
    private readonly Action? _minimizeToTray;

    /// <summary>唤出已有窗口的委托，供单实例唤醒使用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:30</since>
    private readonly Action? _showApp;
    private readonly UpdateService? _updateService;
    private CancellationTokenSource? _cts;
    private Task? _worker;

    /// <summary>统一 JSON 序列化选项：属性名转 camelCase，与前端字段命名保持一致。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:56</since>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>初始化状态 API。</summary>
    /// <param name="port">HTTP 端口。</param>
    /// <param name="webRoot">静态文件根目录（Vue dist）。</param>
    /// <param name="isReceiverRunning">查询接收端运行状态的委托。</param>
    /// <param name="startReceiver">启动接收端的委托。</param>
    /// <param name="stopReceiver">停止接收端的委托。</param>
    /// <param name="isSenderRunning">查询发送端运行状态的委托。</param>
    /// <param name="startSender">启动发送端的委托。</param>
    /// <param name="stopSender">停止发送端的委托。</param>
    /// <param name="getSenderInfo">查询发送端连接详情的委托。</param>
    /// <param name="getReceivers">查询本机发送端视角下的接收端列表的委托。</param>
    /// <param name="getConfig">查询应用配置的委托。</param>
    /// <param name="saveSenderConfig">保存发送端目标、密钥与端口的委托，返回是否发生变化。</param>
    /// <param name="saveReceiverPort">保存接收端监听端口的委托，返回保存结果。</param>
    /// <param name="saveHotkeys">保存复制、截图与增强粘贴热键的委托，返回保存结果。</param>
    /// <param name="getOwnHotkeys">查询本程序当前已注册热键的委托，用于占用检测时排除自身。</param>
    /// <param name="regenerateReceiverKey">重新生成接收端密钥的委托，返回新密钥。</param>
    /// <param name="getStorage">查询当前存储目录状态的委托。</param>
    /// <param name="changeStorage">切换并迁移存储目录的委托，返回迁移结果。</param>
    /// <param name="openStorage">在资源管理器中打开指定目录的委托。</param>
    /// <param name="browseStorage">弹出 Windows 目录选择框的委托，返回选中路径。</param>
    /// <param name="getUiState">查询界面状态的委托。</param>
    /// <param name="saveUiState">保存侧栏布局与关闭行为的委托。</param>
    /// <param name="exitApp">真正退出应用的委托。</param>
    /// <param name="minimizeToTray">把窗口收起到系统托盘的委托。</param>
    /// <param name="showApp">唤出已有窗口的委托，供单实例唤醒使用。</param>
    /// <param name="updateService">应用更新服务，提供检查与下载进度接口。</param>
    /// <param name="getAutoStart">查询开机自启动状态的委托。</param>
    /// <param name="setAutoStart">修改开机自启动状态的委托。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:38</since>
    public StatusApi(int port, string webRoot, Func<bool>? isReceiverRunning = null,
        Func<bool>? startReceiver = null, Action? stopReceiver = null,
        Func<bool>? isSenderRunning = null, Func<bool>? startSender = null,
        Action? stopSender = null, Func<object?>? getSenderInfo = null,
        Func<object?>? getReceivers = null, Func<object?>? getConfig = null, Func<string, string, int, bool>? saveSenderConfig = null,
        Func<int, object?>? saveReceiverPort = null, Func<string, string, string, object?>? saveHotkeys = null, Func<string[]>? getOwnHotkeys = null,
        Func<string>? regenerateReceiverKey = null, Func<object?>? getStorage = null,
        Func<string, object?>? changeStorage = null, Action<string>? openStorage = null,
        Func<string, object?>? browseStorage = null, Func<object?>? getUiState = null,
        Func<int, bool, int, object?>? saveUiState = null,
        Action? exitApp = null, Action? minimizeToTray = null, Action? showApp = null,
        UpdateService? updateService = null, Func<bool>? cancelFileTransfer = null,
        Func<string[], object>? sendFileOffer = null, Func<string, object>? pullFiles = null,
        Func<bool>? getAutoStart = null, Func<bool, object?>? setAutoStart = null)
    {
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _webRoot = webRoot;
        _isReceiverRunning = isReceiverRunning;
        _startReceiver = startReceiver;
        _stopReceiver = stopReceiver;
        _isSenderRunning = isSenderRunning;
        _startSender = startSender;
        _stopSender = stopSender;
        _getSenderInfo = getSenderInfo;
        _getReceivers = getReceivers;
        _getConfig = getConfig;
        _saveSenderConfig = saveSenderConfig;
        _saveReceiverPort = saveReceiverPort;
        _saveHotkeys = saveHotkeys;
        _getOwnHotkeys = getOwnHotkeys;
        _regenerateReceiverKey = regenerateReceiverKey;
        _getStorage = getStorage;
        _changeStorage = changeStorage;
        _openStorage = openStorage;
        _browseStorage = browseStorage;
        _getUiState = getUiState;
        _saveUiState = saveUiState;
        _exitApp = exitApp;
        _minimizeToTray = minimizeToTray;
        _showApp = showApp;
        _updateService = updateService;
        _cancelFileTransfer = cancelFileTransfer;
        _sendFileOffer = sendFileOffer;
        _pullFiles = pullFiles;
        _getAutoStart = getAutoStart;
        _setAutoStart = setAutoStart;
    }

    /// <summary>启动监听与请求处理循环。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:18</since>
    public void Start()
    {
        _listener.Start();
        _cts = new CancellationTokenSource();
        _worker = Task.Run(() => LoopAsync(_cts.Token));
        Console.WriteLine($"[api] 状态接口已启动 http://127.0.0.1:{_listener.Prefixes.First().Split(':')[2].TrimEnd('/')}");
    }

    /// <summary>请求处理循环。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:20</since>
    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (HttpListenerException) { break; }
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    /// <summary>处理单个请求：API 返回 JSON，其余返回静态文件；状态接口用单次快照保证计数与列表一致，同时输出按 IP 去重的发送端列表与发送端视角下的接收端列表，并附带配置、传输统计、存储目录状态与开机自启动状态；另提供日志预览、打开日志目录、界面状态读写、热键校验/保存、开机自启动读写、Gitee 项目跳转与应用退出/收起托盘接口。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 15:30:19</since>
    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            string path = Uri.UnescapeDataString(ctx.Request.Url?.AbsolutePath ?? "/");
            if (path == "/api/status")
            {
                List<SenderStatus> senders = SenderRegistry.Snapshot();
                object payload = new
                {
                    appVersion = AppVersion.Current,
                    installerFileName = AppVersion.InstallerFileName("x64"),
                    serverTimeUtc = DateTime.UtcNow,
                    receiverRunning = _isReceiverRunning?.Invoke() ?? true,
                    senderRunning = _isSenderRunning?.Invoke() ?? false,
                    senderInfo = _getSenderInfo?.Invoke(),
                    onlineCount = senders.Count(s => s.IsOnline),
                    senders,
                    receivers = _getReceivers?.Invoke() ?? Array.Empty<object>(),
                    config = _getConfig?.Invoke(),
                    stats = TransferStats.Snapshot(),
                    statsFile = TransferStats.FilePath,
                    trend = TransferStats.SnapshotTrend(),
                    storage = _getStorage?.Invoke(),
                    fileTransfer = FileTransferService.Progress(),
                    fileOffer = FileTransferService.CurrentOffer(),
                    autoStart = _getAutoStart?.Invoke() ?? false
                };
                await WriteJsonAsync(ctx, payload).ConfigureAwait(false);
            }
            else if (path == "/api/receiver/start" && ctx.Request.HttpMethod == "POST")
            {
                bool ok = _startReceiver?.Invoke() ?? false;
                await WriteJsonAsync(ctx, new { ok, receiverRunning = _isReceiverRunning?.Invoke() ?? false }).ConfigureAwait(false);
            }
            else if (path == "/api/receiver/stop" && ctx.Request.HttpMethod == "POST")
            {
                _stopReceiver?.Invoke();
                await WriteJsonAsync(ctx, new { ok = true, receiverRunning = false }).ConfigureAwait(false);
            }
            else if (path == "/api/sender/start" && ctx.Request.HttpMethod == "POST")
            {
                bool ok = _startSender?.Invoke() ?? false;
                await WriteJsonAsync(ctx, new
                {
                    ok,
                    senderRunning = _isSenderRunning?.Invoke() ?? false,
                    senderInfo = _getSenderInfo?.Invoke()
                }).ConfigureAwait(false);
            }
            else if (path == "/api/sender/stop" && ctx.Request.HttpMethod == "POST")
            {
                _stopSender?.Invoke();
                await WriteJsonAsync(ctx, new { ok = true, senderRunning = false }).ConfigureAwait(false);
            }
            else if (path == "/api/config" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, _getConfig?.Invoke() ?? new { }).ConfigureAwait(false);
            }
            else if (path == "/api/config/sender" && ctx.Request.HttpMethod == "POST")
            {
                (string host, string key, int port) = await ReadSenderConfigAsync(ctx).ConfigureAwait(false);
                bool changed = _saveSenderConfig?.Invoke(host, key, port) ?? false;
                await WriteJsonAsync(ctx, new
                {
                    ok = true,
                    changed,
                    config = _getConfig?.Invoke()
                }).ConfigureAwait(false);
            }
            else if (path == "/api/config/receiver-port" && ctx.Request.HttpMethod == "POST")
            {
                int port = await ReadPortAsync(ctx, "port").ConfigureAwait(false);
                object result = _saveReceiverPort?.Invoke(port)
                    ?? new { ok = false, message = "后端未配置接收端口保存" };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/hotkeys/check" && ctx.Request.HttpMethod == "POST")
            {
                (string hotkey, string screenshotHotkey, string pasteHotkey) = await ReadHotkeysAsync(ctx).ConfigureAwait(false);
                string[] own = _getOwnHotkeys?.Invoke() ?? [];
                HotkeyValidator.Result result = HotkeyValidator.ValidateAll(hotkey, screenshotHotkey, pasteHotkey, own);
                await WriteJsonAsync(ctx, new
                {
                    ok = result.Ok,
                    message = result.Message,
                    conflicts = result.Conflicts
                }).ConfigureAwait(false);
            }
            else if (path == "/api/config/hotkeys" && ctx.Request.HttpMethod == "POST")
            {
                (string hotkey, string screenshotHotkey, string pasteHotkey) = await ReadHotkeysAsync(ctx).ConfigureAwait(false);
                string[] own = _getOwnHotkeys?.Invoke() ?? [];
                HotkeyValidator.Result check = HotkeyValidator.ValidateAll(hotkey, screenshotHotkey, pasteHotkey, own);
                if (!check.Ok)
                {
                    await WriteJsonAsync(ctx, new
                    {
                        ok = false,
                        message = check.Message,
                        conflicts = check.Conflicts,
                        config = _getConfig?.Invoke()
                    }).ConfigureAwait(false);
                }
                else
                {
                    object result = _saveHotkeys?.Invoke(hotkey, screenshotHotkey, pasteHotkey)
                        ?? new { ok = false, message = "后端未配置热键保存" };
                    await WriteJsonAsync(ctx, result).ConfigureAwait(false);
                }
            }
            else if (path == "/api/config/receiver-key/regenerate" && ctx.Request.HttpMethod == "POST")
            {
                string newKey = _regenerateReceiverKey?.Invoke() ?? string.Empty;
                await WriteJsonAsync(ctx, new
                {
                    ok = !string.IsNullOrEmpty(newKey),
                    receiverKey = newKey,
                    config = _getConfig?.Invoke()
                }).ConfigureAwait(false);
            }
            else if (path == "/api/storage" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, _getStorage?.Invoke() ?? new { }).ConfigureAwait(false);
            }
            else if (path == "/api/storage/change" && ctx.Request.HttpMethod == "POST")
            {
                string target = await ReadSingleStringAsync(ctx, "path").ConfigureAwait(false);
                object result = _changeStorage?.Invoke(target) ?? new { ok = false, message = "后端未配置存储目录迁移" };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/storage/open" && ctx.Request.HttpMethod == "POST")
            {
                string target = await ReadSingleStringAsync(ctx, "path").ConfigureAwait(false);
                try
                {
                    _openStorage?.Invoke(target);
                    await WriteJsonAsync(ctx, new { ok = true }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    await WriteJsonAsync(ctx, new { ok = false, message = ex.Message }).ConfigureAwait(false);
                }
            }
            else if (path == "/api/storage/browse" && ctx.Request.HttpMethod == "POST")
            {
                string initial = await ReadSingleStringAsync(ctx, "path").ConfigureAwait(false);
                object result = _browseStorage?.Invoke(initial) ?? new { ok = false, path = string.Empty, cancelled = true };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/logs" && ctx.Request.HttpMethod == "GET")
            {
                string kind = ctx.Request.QueryString["kind"] ?? "receiver";
                int lines = int.TryParse(ctx.Request.QueryString["lines"], out int parsed) ? parsed : 120;
                await WriteJsonAsync(ctx, TransferLog.ReadTail(kind, lines)).ConfigureAwait(false);
            }
            else if (path == "/api/logs/open" && ctx.Request.HttpMethod == "POST")
            {
                string kind = await ReadSingleStringAsync(ctx, "kind").ConfigureAwait(false);
                string directory = TransferLog.ReadTail(kind, 1).Directory;
                try
                {
                    _openStorage?.Invoke(directory);
                    await WriteJsonAsync(ctx, new { ok = true, directory }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    await WriteJsonAsync(ctx, new { ok = false, directory, message = ex.Message }).ConfigureAwait(false);
                }
            }
            else if (path == "/api/ui-state" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, _getUiState?.Invoke() ?? new { }).ConfigureAwait(false);
            }
            else if (path == "/api/ui-state" && ctx.Request.HttpMethod == "POST")
            {
                (int width, bool collapsed, int closeBehavior) = await ReadUiStateAsync(ctx).ConfigureAwait(false);
                object result = _saveUiState?.Invoke(width, collapsed, closeBehavior)
                    ?? new { ok = false, message = "后端未配置界面状态存储" };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/autostart" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, new { enabled = _getAutoStart?.Invoke() ?? false }).ConfigureAwait(false);
            }
            else if (path == "/api/autostart" && ctx.Request.HttpMethod == "POST")
            {
                bool enabled = await ReadAutoStartAsync(ctx).ConfigureAwait(false);
                object result = _setAutoStart?.Invoke(enabled)
                    ?? new { ok = false, message = "后端未配置开机自启动管理" };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/update/status" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, _updateService?.Status() ?? new { checking = false, hasUpdate = false }).ConfigureAwait(false);
            }
            else if (path == "/api/update/check" && ctx.Request.HttpMethod == "POST")
            {
                bool force = !string.Equals(ctx.Request.QueryString["force"], "0", StringComparison.Ordinal);
                UpdateService.UpdateInfo? info = _updateService is null
                    ? null
                    : await _updateService.CheckAsync(force).ConfigureAwait(false);
                await WriteJsonAsync(ctx, new
                {
                    ok = info is not null,
                    hasUpdate = info?.HasUpdate ?? false,
                    latestVersion = info?.LatestVersion ?? string.Empty,
                    releaseNotes = info?.ReleaseNotes ?? string.Empty,
                    origin = info?.Origin ?? string.Empty,
                    peerName = info?.PeerName ?? string.Empty,
                    peerVersion = info?.PeerVersion ?? string.Empty,
                    peerHost = info?.PeerHost ?? string.Empty,
                    message = info?.Message ?? "后端未配置更新服务",
                    checkError = info?.CheckError ?? string.Empty
                }).ConfigureAwait(false);
            }
            else if (path == "/api/update/download" && ctx.Request.HttpMethod == "POST")
            {
                object result = _updateService is null
                    ? new { ok = false, started = false, reason = "not-configured", message = "后端未配置更新服务" }
                    : await _updateService.StartDownloadAsync().ConfigureAwait(false);
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/update/progress" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, _updateService?.Progress() ?? new { phase = "idle", percent = 0 }).ConfigureAwait(false);
            }
            else if (path == "/api/file-transfer/progress" && ctx.Request.HttpMethod == "GET")
            {
                await WriteJsonAsync(ctx, new
                {
                    progress = FileTransferService.Progress(),
                    offer = FileTransferService.CurrentOffer()
                }).ConfigureAwait(false);
            }
            else if (path == "/api/file-transfer/cancel" && ctx.Request.HttpMethod == "POST")
            {
                bool cancelled = _cancelFileTransfer?.Invoke() ?? false;
                await WriteJsonAsync(ctx, new { ok = cancelled }).ConfigureAwait(false);
            }
            else if (path == "/api/file-transfer/offer" && ctx.Request.HttpMethod == "POST")
            {
                string[] paths = await ReadPathsAsync(ctx).ConfigureAwait(false);
                object result = _sendFileOffer?.Invoke(paths)
                    ?? new { ok = false, message = "后端未配置文件标记发送" };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/file-transfer/pull" && ctx.Request.HttpMethod == "POST")
            {
                string target = await ReadSingleStringAsync(ctx, "path").ConfigureAwait(false);
                object result = _pullFiles?.Invoke(target)
                    ?? new { ok = false, message = "后端未配置文件拉取" };
                await WriteJsonAsync(ctx, result).ConfigureAwait(false);
            }
            else if (path == "/api/app/exit" && ctx.Request.HttpMethod == "POST")
            {
                await WriteJsonAsync(ctx, new { ok = true }).ConfigureAwait(false);
                // 响应写完后异步退出，避免关闭监听导致客户端收不到应答。
                _ = Task.Run(() => _exitApp?.Invoke());
            }
            else if (path == "/api/app/tray" && ctx.Request.HttpMethod == "POST")
            {
                _minimizeToTray?.Invoke();
                await WriteJsonAsync(ctx, new { ok = true }).ConfigureAwait(false);
            }
            else if (path == "/api/app/show" && ctx.Request.HttpMethod == "POST")
            {
                // 单实例唤醒：把已运行实例的窗口调回前台，供二次启动的进程调用。
                _showApp?.Invoke();
                await WriteJsonAsync(ctx, new { ok = true }).ConfigureAwait(false);
            }
            else if (path == "/api/app/open-gitee" && ctx.Request.HttpMethod == "GET")
            {
                // 交给系统默认浏览器打开，避免 WebView2 内跳转覆盖本地应用页面。
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(GiteeProjectUrl) { UseShellExecute = true });
                await WriteJsonAsync(ctx, new { ok = true }).ConfigureAwait(false);
            }
            else
            {
                await ServeStaticAsync(ctx, path).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[api] 请求处理失败：{ex.Message}");
            ctx.Response.StatusCode = 500;
        }
        finally
        {
            ctx.Response.Close();
        }
    }

    /// <summary>从请求体读取发送端配置（JSON：host / key / port）。port 留空时返回 0，由配置层回退默认值。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <returns>目标 IP、密钥与端口。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:24</since>
    private static async Task<(string Host, string Key, int Port)> ReadSenderConfigAsync(HttpListenerContext ctx)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        JsonElement root = doc.RootElement;
        string host = root.TryGetProperty("host", out JsonElement h) ? h.GetString() ?? string.Empty : string.Empty;
        string key = root.TryGetProperty("key", out JsonElement k) ? k.GetString() ?? string.Empty : string.Empty;
        int port = 0;
        if (root.TryGetProperty("port", out JsonElement p))
        {
            if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int number))
                port = number;
            else if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out int parsed))
                port = parsed;
        }
        return (host, key, port);
    }

    /// <summary>从请求体读取复制、截图与增强粘贴热键（JSON：hotkey / screenshotHotkey / pasteHotkey）。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <returns>复制热键、截图热键与增强粘贴热键。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:36:12</since>
    private static async Task<(string Hotkey, string ScreenshotHotkey, string PasteHotkey)> ReadHotkeysAsync(HttpListenerContext ctx)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        JsonElement root = doc.RootElement;
        string hotkey = root.TryGetProperty("hotkey", out JsonElement h) ? h.GetString() ?? string.Empty : string.Empty;
        string screenshot = root.TryGetProperty("screenshotHotkey", out JsonElement s) ? s.GetString() ?? string.Empty : string.Empty;
        string paste = root.TryGetProperty("pasteHotkey", out JsonElement p) ? p.GetString() ?? string.Empty : string.Empty;
        return (hotkey, screenshot, paste);
    }

    /// <summary>从请求体读取单个字符串字段（如存储目录路径）。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <param name="name">字段名。</param>
    /// <returns>字段文本，缺失时为空串。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:40:12</since>
    private static async Task<string> ReadSingleStringAsync(HttpListenerContext ctx, string name)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        return doc.RootElement.TryGetProperty(name, out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
    }

    /// <summary>从请求体读取 paths 字符串数组（JSON：paths）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:06:00</since>
    private static async Task<string[]> ReadPathsAsync(HttpListenerContext ctx)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        if (!doc.RootElement.TryGetProperty("paths", out JsonElement value) || value.ValueKind != JsonValueKind.Array)
            return [];
        return value.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
    }

    /// <summary>从请求体读取端口字段，支持数字与字符串两种 JSON 形式；缺失或非法返回 0。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <param name="name">字段名。</param>
    /// <returns>端口数值。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:26</since>
    private static async Task<int> ReadPortAsync(HttpListenerContext ctx, string name)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        if (!doc.RootElement.TryGetProperty(name, out JsonElement value))
            return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
            return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out int parsed))
            return parsed;
        return 0;
    }

    /// <summary>从请求体读取界面状态字段（sidebarWidth / sidebarCollapsed / closeBehavior）。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <returns>侧栏宽度、折叠状态与关闭行为；缺失的整数字段返回 int.MinValue。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:36</since>
    private static async Task<(int Width, bool Collapsed, int CloseBehavior)> ReadUiStateAsync(HttpListenerContext ctx)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        JsonElement root = doc.RootElement;
        int width = root.TryGetProperty("sidebarWidth", out JsonElement w) && w.TryGetInt32(out int parsedWidth)
            ? parsedWidth
            : int.MinValue;
        bool collapsed = root.TryGetProperty("sidebarCollapsed", out JsonElement c)
            && c.ValueKind == JsonValueKind.True;
        int closeBehavior = root.TryGetProperty("closeBehavior", out JsonElement b) && b.TryGetInt32(out int parsedBehavior)
            ? parsedBehavior
            : int.MinValue;
        return (width, collapsed, closeBehavior);
    }

    /// <summary>从请求体读取开机自启动开关字段（enabled）。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <returns>请求开启时返回 true；字段缺失、非布尔真或请求体为空时返回 false。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:44</since>
    private static async Task<bool> ReadAutoStartAsync(HttpListenerContext ctx)
    {
        using StreamReader reader = new(ctx.Request.InputStream, ctx.Request.ContentEncoding);
        string body = await reader.ReadToEndAsync().ConfigureAwait(false);
        using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        return doc.RootElement.TryGetProperty("enabled", out JsonElement value)
            && value.ValueKind == JsonValueKind.True;
    }

    /// <summary>输出 JSON 响应，属性名统一 camelCase 以匹配前端字段。</summary>
    /// <param name="ctx">HTTP 上下文。</param>
    /// <param name="payload">待序列化对象。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:20:00</since>
    private static async Task WriteJsonAsync(HttpListenerContext ctx, object payload)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
    }

    /// <summary>提供静态文件，路径限定在 webRoot 内，默认 index.html。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:24</since>
    private async Task ServeStaticAsync(HttpListenerContext ctx, string path)
    {
        string rel = path.TrimStart('/');
        if (string.IsNullOrWhiteSpace(rel))
            rel = "index.html";
        string full = Path.GetFullPath(Path.Combine(_webRoot, rel));
        string root = Path.GetFullPath(_webRoot);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            ctx.Response.StatusCode = 404;
            byte[] missing = Encoding.UTF8.GetBytes("Not Found");
            ctx.Response.ContentLength64 = missing.Length;
            await ctx.Response.OutputStream.WriteAsync(missing).ConfigureAwait(false);
            return;
        }
        string ext = Path.GetExtension(full).ToLowerInvariant();
        ctx.Response.ContentType = ext switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
        byte[] content = await File.ReadAllBytesAsync(full).ConfigureAwait(false);
        ctx.Response.ContentLength64 = content.Length;
        await ctx.Response.OutputStream.WriteAsync(content).ConfigureAwait(false);
    }

    /// <summary>停止监听。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:26</since>
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _listener.Stop();
        _listener.Close();
        try { _worker?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }
}
