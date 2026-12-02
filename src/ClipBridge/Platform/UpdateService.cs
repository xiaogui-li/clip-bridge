using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace ClipBridge.Platform;

/// <summary>
/// 应用更新服务：读取最新版本、下载安装包并暴露进度，下载完成后静默安装并重启应用。
/// 来源分两种：外网 Release（origin=github，默认 GitHub，可用 CLIPBRIDGE_UPDATE_URL 覆盖）与
/// 互联设备（origin=peer，由 SenderRegistry 心跳发现更高版本的对端，经 PeerUpdateService 传输安装包）。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-02 12:07:37</since>
public sealed class UpdateService
{
    /// <summary>默认更新源：GitHub 仓库最新 Release。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-02 12:07:38</since>
    private const string DefaultUpdateUrl = "https://api.github.com/repos/xiaogui-li/clip-bridge/releases/latest";

    /// <summary>覆盖更新源的环境变量名。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:04</since>
    private const string UpdateUrlVariable = "CLIPBRIDGE_UPDATE_URL";

    /// <summary>禁用安装的环境变量名，便于验证下载流程。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:06</since>
    private const string SkipInstallVariable = "CLIPBRIDGE_UPDATE_SKIP_INSTALL";

    private readonly object _gate = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly Action _exitApp;
    private readonly Func<string> _getPeerKey;
    private Task<UpdateInfo>? _checkTask;
    private Task? _downloadTask;
    private UpdateInfo? _result;
    private bool _checking;
    private bool _peerChecking;
    private bool _peerCheckTriggered;
    private bool _peerAutoDetected;
    private DownloadState _download = new();
    private PeerUpdateService.PeerCandidate? _peerCandidate;

    /// <summary>互联检查在收发服务启动后等待心跳注册表建立的延迟毫秒数（心跳周期 5 秒）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 10:45:48</since>
    private const int PeerCheckDelayMs = 6000;

    /// <summary>
    /// 初始化更新服务。
    /// </summary>
    /// <param name="exitApp">安装完成后退出当前应用的委托。</param>
    /// <param name="getPeerKey">读取本端发往互联对端的共享密钥的委托，默认取环境变量或常见默认值。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:08</since>
    public UpdateService(Action exitApp, Func<string>? getPeerKey = null)
    {
        _exitApp = exitApp;
        _getPeerKey = getPeerKey ?? (() => Environment.GetEnvironmentVariable("CLIPBRIDGE_SENDER_KEY") ?? "mysecret123");
    }

    /// <summary>
    /// 查询当前更新状态，供界面启动时与轮询时使用。
    /// checking 合并外网检查与互联检查两种进行中状态，确保前端能等到延迟触发的互联结果。
    /// </summary>
    /// <returns>检查状态与最新版本信息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 10:45:49</since>
    public object Status()
    {
        lock (_gate)
        {
            UpdateInfo? info = _result;
            return new
            {
                currentVersion = AppVersion.Current,
                checking = _checking || _peerChecking,
                hasUpdate = info?.HasUpdate ?? false,
                latestVersion = info?.LatestVersion ?? string.Empty,
                releaseNotes = info?.ReleaseNotes ?? string.Empty,
                downloadUrl = info?.DownloadUrl ?? string.Empty,
                assetName = info?.AssetName ?? string.Empty,
                origin = info?.Origin ?? string.Empty,
                peerName = info?.PeerName ?? string.Empty,
                peerVersion = info?.PeerVersion ?? string.Empty,
                peerHost = info?.PeerHost ?? string.Empty,
                checkedAtUtc = info?.CheckedAtUtc,
                message = info?.Message ?? string.Empty,
                checkError = info?.CheckError ?? string.Empty,
                peerAutoDetected = _peerAutoDetected
            };
        }
    }

    /// <summary>
    /// 收发服务启动成功后调度一次互联更新检查。延迟等待心跳注册表建立，避免服务刚启动时
    /// 对端心跳尚未到达而漏检；进程内只触发一次，自动恢复、HTTP 与托盘三条启动路径共享去重。
    /// 外网检查发现的更新优先保留，仅当外网无更新时才用互联结果替换。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 10:45:50</since>
    public void SchedulePeerCheck()
    {
        lock (_gate)
        {
            if (_peerCheckTriggered) return;
            _peerCheckTriggered = true;
            _peerChecking = true;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(PeerCheckDelayMs).ConfigureAwait(false);
                UpdateInfo? peerInfo = await TryPeerUpdateAsync().ConfigureAwait(false);
                if (peerInfo is null) return;
                CommitResult(peerInfo, peerAuto: true);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[update] 服务启动后互联检查失败：{ex.Message}");
            }
            finally
            {
                lock (_gate) _peerChecking = false;
            }
        });
    }

    /// <summary>
    /// 统一写回检查结果：互联自动探测到更新后，较慢返回的外网"无更新/失败"结果不得覆盖它。
    /// 手动或启动的外网检查结果正常覆盖，并清除互联自动标记以避免旧弹窗状态残留。
    /// </summary>
    /// <param name="info">本次检查得到的信息。</param>
    /// <param name="peerAuto">结果是否来自服务启动后的互联自动探测。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 10:45:51</since>
    private void CommitResult(UpdateInfo info, bool peerAuto)
    {
        lock (_gate)
        {
            if (!peerAuto && _peerAutoDetected && _result?.HasUpdate == true)
                return;
            _result = info;
            _peerAutoDetected = peerAuto && info.HasUpdate;
        }
    }

    /// <summary>
    /// 查询下载进度。
    /// </summary>
    /// <returns>下载或安装阶段、百分比与错误提示。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:12</since>
    public object Progress() => Snapshot(_download);

    /// <summary>
    /// 检查更新；强制检查会重新请求远端，启动检查复用正在进行的任务。
    /// </summary>
    /// <param name="force">是否忽略缓存重新检查。</param>
    /// <returns>更新信息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:14</since>
    public Task<UpdateInfo> CheckAsync(bool force = false)
    {
        lock (_gate)
        {
            if (!force && _checkTask is not null && !_checkTask.IsCompleted)
                return _checkTask;
            if (!force && _result is not null)
                return Task.FromResult(_result);
            _checkTask = CheckCoreAsync();
            return _checkTask;
        }
    }

    /// <summary>
    /// 启动下载；重复点击返回同一个下载任务状态。
    /// </summary>
    /// <returns>启动结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:16</since>
    public async Task<object> StartDownloadAsync()
    {
        UpdateInfo info;
        lock (_gate)
        {
            if (_downloadTask is not null && !_downloadTask.IsCompleted)
                return new { ok = true, started = false, reason = "downloading", progress = Snapshot(_download) };
            if (_download.Phase == "installing" || _download.Phase == "ready")
                return new { ok = true, started = false, reason = _download.Phase, progress = Snapshot(_download) };
            info = _result ?? new UpdateInfo();
        }

        if (!info.HasUpdate)
        {
            info = await CheckAsync(force: true).ConfigureAwait(false);
        }

        bool peerMode = string.Equals(info.Origin, "peer", StringComparison.Ordinal);
        if (!info.HasUpdate || (!peerMode && string.IsNullOrWhiteSpace(info.DownloadUrl)))
        {
            return new
            {
                ok = false,
                started = false,
                reason = "no-update",
                message = string.IsNullOrWhiteSpace(info.CheckError) ? "当前没有可下载的新版本" : info.CheckError
            };
        }

        lock (_gate)
        {
            if (_downloadTask is not null && !_downloadTask.IsCompleted)
                return new { ok = true, started = false, reason = "downloading", progress = Snapshot(_download) };
            _download = new DownloadState
            {
                Phase = "downloading",
                Percent = 0,
                FileName = info.AssetName,
                Origin = info.Origin,
                PeerName = info.PeerName
            };
            // 互联升级与外网升级共用同一套进度与安装链路，仅"取包"环节不同。
            _downloadTask = peerMode
                ? Task.Run(() => DownloadFromPeerAndInstallAsync(info))
                : Task.Run(() => DownloadAndInstallAsync(info));
            return new { ok = true, started = true, progress = Snapshot(_download) };
        }
    }

    /// <summary>
    /// 实际请求更新源并解析最新版本。
    /// </summary>
    /// <returns>更新信息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:18</since>
    private async Task<UpdateInfo> CheckCoreAsync()
    {
        lock (_gate)
        {
            _checking = true;
            // 手动/启动的外网检查会重置互联自动标记，避免旧的自动弹窗状态残留。
            _peerAutoDetected = false;
        }
        try
        {
            string url = Environment.GetEnvironmentVariable(UpdateUrlVariable) is { Length: > 0 } configured
                ? configured.Trim()
                : DefaultUpdateUrl;
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("ClipBridge-Updater");
            request.Headers.Accept.ParseAdd("application/json");
            using HttpResponseMessage response = await _http.SendAsync(request).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                UpdateInfo empty = new() { Message = "检查完成，暂无已发布的更新" };
                CommitResult(empty, peerAuto: false);
                return empty;
            }
            response.EnsureSuccessStatusCode();
            string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            UpdateInfo info = ParseRelease(json);
            info.HasUpdate = !string.IsNullOrWhiteSpace(info.LatestVersion)
                && IsNewer(info.LatestVersion, AppVersion.Current)
                && !string.IsNullOrWhiteSpace(info.DownloadUrl);
            info.Message = info.HasUpdate
                ? $"发现新版本 {info.LatestVersion}"
                : string.IsNullOrWhiteSpace(info.LatestVersion)
                    ? "检查完成，暂无已发布的更新"
                    : $"已是最新版本 {info.LatestVersion}";

            // 外网无更新时再查互联设备：云桌面可无外网，仅靠局域网对端提供安装包。
            if (!info.HasUpdate)
            {
                UpdateInfo? peerInfo = await TryPeerUpdateAsync().ConfigureAwait(false);
                if (peerInfo is not null)
                {
                    info = peerInfo;
                }
            }
            CommitResult(info, peerAuto: false);
            return info;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[update] 外网检查更新失败：{ex.Message}");
            // 外网不可用（无网络/DNS/被墙）时，互联设备仍可能可用，回退到 peer 来源。
            UpdateInfo? peerInfo = await TryPeerUpdateAsync().ConfigureAwait(false);
            if (peerInfo is not null)
            {
                CommitResult(peerInfo, peerAuto: false);
                return peerInfo;
            }
            UpdateInfo failed = new()
            {
                Message = "检查更新失败",
                CheckError = ex.Message
            };
            CommitResult(failed, peerAuto: false);
            return failed;
        }
        finally
        {
            lock (_gate) _checking = false;
        }
    }

    /// <summary>
    /// 探测互联设备：从心跳注册表找版本更高的在线对端，确认其 updates/ 有当前版本安装包后，
    /// 生成 origin=peer 的更新信息。没有更高版本对端或对方无包时返回 null。
    /// </summary>
    /// <returns>互联来源的更新信息，或 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:30</since>
    private async Task<UpdateInfo?> TryPeerUpdateAsync()
    {
        PeerUpdateService.PeerCandidate? peer = PeerUpdateService.FindNewerPeer(_getPeerKey);
        if (peer is null) return null;
        try
        {
            PeerUpdateService.PullResult probe = await PeerUpdateService.PullAsync(peer, "probe").ConfigureAwait(false);
            if (!probe.Ok || !probe.HasPackage)
            {
                Console.WriteLine($"[update] 互联对端 {peer.MachineName} 版本更高，但无可用安装包，忽略该比对结果");
                return null;
            }
            lock (_gate) _peerCandidate = peer;
            return new UpdateInfo
            {
                HasUpdate = true,
                Origin = "peer",
                LatestVersion = peer.Version,
                PeerName = peer.MachineName,
                PeerVersion = peer.Version,
                PeerHost = peer.Host,
                ReleaseNotes = $"互联设备 **{peer.MachineName}**（{peer.Host}）已是 {peer.Version}，其安装包可通过互联通道传输，无需外网。",
                Message = $"发现互联设备 {peer.MachineName} 的新版本 {peer.Version}"
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[update] 互联升级探测失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 下载安装包，完成后静默安装并重启应用。
    /// </summary>
    /// <param name="info">更新信息。</param>
    /// <returns>异步任务。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:20</since>
    private async Task DownloadAndInstallAsync(UpdateInfo info)
    {
        string? finalPath = null;
        bool useTemp = false;
        try
        {
            Uri uri = new(info.DownloadUrl, UriKind.Absolute);
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("安装包地址必须使用 HTTP/HTTPS");

            string extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            if (extension is not (".exe" or ".msi"))
                throw new InvalidOperationException("安装包仅支持 exe 或 msi 格式");

            // 正常情况下载到存储目录的 updates 子目录；不可写时回退到系统 TEMP。
            string storageDir = Path.Combine(StorageLocator.Resolve(), "updates");
            string tempDir = Path.Combine(Path.GetTempPath(), "ClipBridge", "updates");
            useTemp = !TryPrepareDirectory(storageDir);
            string directory = useTemp ? tempDir : storageDir;

            try
            {
                finalPath = await DownloadPackageAsync(info, uri, directory, extension).ConfigureAwait(false);
            }
            catch (Exception ex) when (!useTemp && ex is IOException or UnauthorizedAccessException)
            {
                // 存储目录下载失败，清理半成品并切换到 TEMP 重新下载。
                Console.Error.WriteLine($"[update] 存储目录下载失败，改用 TEMP：{ex.Message}");
                useTemp = true;
                directory = tempDir;
                Directory.CreateDirectory(directory);
                finalPath = await DownloadPackageAsync(info, uri, directory, extension).ConfigureAwait(false);
            }

            // 以当前安装包为准，清理该目录内其余安装包（含更高版本与 .download 残留）。
            PrunePackages(directory, finalPath);

            lock (_gate)
            {
                _download.Percent = 100;
                _download.BytesReceived = _download.TotalBytes;
                _download.FilePath = finalPath;
                _download.Source = useTemp ? "temp" : "storage";
                _download.Phase = "installing";
            }
            Install(finalPath, deleteAfterInstall: useTemp);
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _download.Phase = "error";
                _download.Error = ex.Message;
            }
            Console.Error.WriteLine($"[update] 下载或安装失败：{ex.Message}");
            // TEMP 场景：下载或安装失败都要删除安装包，避免残留；
            // 存储目录场景保留当前包（安装成功后亦保留），只由下载前的清理逻辑裁撤旧包。
            if (useTemp && finalPath is not null && File.Exists(finalPath))
                TryDeleteFile(finalPath);
        }
    }

    /// <summary>
    /// 从互联设备拉取安装包，落盘到自身 updates/、只保留当前包，再走与外网升级相同的安装与重启链路。
    /// 互联包与外网包同样保留在 updates/ 便于手动重装。
    /// </summary>
    /// <param name="info">互联来源的更新信息。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 11:04:05</since>
    private async Task DownloadFromPeerAndInstallAsync(UpdateInfo info)
    {
        string? finalPath = null;
        try
        {
            PeerUpdateService.PeerCandidate? peer;
            lock (_gate) peer = _peerCandidate;
            peer ??= PeerUpdateService.FindNewerPeer(_getPeerKey);
            if (peer is null)
                throw new InvalidOperationException("互联对端已离线，无法传输安装包");

            string directory = Path.Combine(StorageLocator.Resolve(), "updates");
            if (!TryPrepareDirectory(directory))
                throw new IOException("存储目录 updates/ 不可写，互联升级需要该目录落盘");

            PeerUpdateService.PullResult pull = await PeerUpdateService.PullAsync(peer, "download", (percent, received, total) =>
            {
                // 与外网下载保持一致：百分比与字节数同步写回，避免界面出现 0B/0B。
                lock (_gate)
                {
                    _download.Percent = percent;
                    _download.BytesReceived = received;
                    _download.TotalBytes = total;
                }
            }).ConfigureAwait(false);
            if (!pull.Ok || !pull.HasPackage)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(pull.Message) ? "互联安装包传输失败" : pull.Message);
            finalPath = pull.PackagePath;

            if (string.IsNullOrWhiteSpace(finalPath)
                || !finalPath.StartsWith(directory, StringComparison.OrdinalIgnoreCase)
                || !File.Exists(finalPath))
                throw new IOException("互联安装包落盘失败");

            // 与外网包一致：只保留当前包。
            PrunePackages(directory, finalPath);

            lock (_gate)
            {
                _download.Percent = 100;
                _download.TotalBytes = new FileInfo(finalPath).Length;
                _download.BytesReceived = _download.TotalBytes;
                _download.FilePath = finalPath;
                _download.FileName = Path.GetFileName(finalPath);
                _download.Source = "storage";
                _download.Phase = "installing";
            }
            Install(finalPath, deleteAfterInstall: false);
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _download.Phase = "error";
                _download.Error = ex.Message;
            }
            Console.Error.WriteLine($"[update] 互联升级失败：{ex.Message}");
            // 互联包落 storage，失败时清掉半成品，避免只留半截包。
            if (finalPath is not null && File.Exists(finalPath))
                TryDeleteFile(finalPath);
        }
    }

    /// <summary>
    /// 准备下载目录：可创建且可写时返回 true，否则交由调用方回退到 TEMP。
    /// </summary>
    /// <param name="directory">目标目录。</param>
    /// <returns>目录是否可用。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 00:10:00</since>
    private static bool TryPrepareDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, $".clipbridge-probe-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"[update] 存储目录不可用，改用 TEMP：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 下载单个安装包到指定目录，返回落盘后的完整路径；失败时清理半成品。
    /// </summary>
    /// <param name="info">更新信息。</param>
    /// <param name="uri">下载地址。</param>
    /// <param name="directory">目标目录。</param>
    /// <param name="extension">安装包扩展名。</param>
    /// <returns>安装包完整路径。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 00:10:02</since>
    private async Task<string> DownloadPackageAsync(UpdateInfo info, Uri uri, string directory, string extension)
    {
        Directory.CreateDirectory(directory);
        string fileName = $"clipbridge-{SanitizeVersion(info.LatestVersion)}-{Guid.NewGuid():N}{extension}";
        string finalPath = Path.Combine(directory, fileName);
        string tempPath = finalPath + ".download";
        try
        {
            long total;
            long received;
            using (HttpRequestMessage request = new(HttpMethod.Get, uri))
            {
                request.Headers.UserAgent.ParseAdd("ClipBridge-Updater");
                using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                total = response.Content.Headers.ContentLength ?? 0;
                await using Stream source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using FileStream target = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                byte[] buffer = new byte[64 * 1024];
                received = 0;
                int read;
                while ((read = await source.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    received += read;
                    int percent = total > 0
                        ? (int)Math.Min(99, received * 100 / total)
                        : 0;
                    lock (_gate)
                    {
                        _download.Percent = percent;
                        _download.BytesReceived = received;
                        _download.TotalBytes = total;
                    }
                }
                await target.FlushAsync().ConfigureAwait(false);
            }
            if (total > 0 && received < total)
                throw new IOException($"下载不完整：{received}/{total} 字节");
            File.Move(tempPath, finalPath, true);
            return finalPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            TryDeleteFile(finalPath);
            throw;
        }
    }

    /// <summary>
    /// 只保留当前安装包，删除目录内其余安装包与下载临时文件。
    /// </summary>
    /// <param name="directory">安装包目录。</param>
    /// <param name="keepPath">需要保留的当前安装包。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 00:10:04</since>
    private static void PrunePackages(string directory, string keepPath)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                if (string.Equals(file, keepPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                string ext = Path.GetExtension(file);
                if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(ext, ".msi", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".download", StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[update] 清理旧安装包失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 尽力删除单个文件，忽略失败。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 00:10:06</since>
    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[update] 删除文件失败：{path} - {ex.Message}");
        }
    }

    /// <summary>
    /// 启动静默安装，并写一个短生命周期脚本等待安装进程退出后重新打开应用。
    /// </summary>
    /// <param name="packagePath">安装包完整路径。</param>
    /// <param name="deleteAfterInstall">安装后是否删除安装包（TEMP 回退场景下为 true）。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:22</since>
    private void Install(string packagePath, bool deleteAfterInstall)
    {
        if (string.Equals(Environment.GetEnvironmentVariable(SkipInstallVariable), "1", StringComparison.Ordinal))
        {
            lock (_gate) _download.Phase = "ready";
            Console.WriteLine("[update] 已跳过安装（验证模式）");
            return;
        }

        string currentExe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "clipbridge.exe");
        Process installer = Process.Start(new ProcessStartInfo
        {
            FileName = packagePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? "msiexec.exe" : packagePath,
            Arguments = packagePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)
                ? $"/i \"{packagePath}\" /quiet /norestart"
                : "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS",
            UseShellExecute = true
        }) ?? throw new InvalidOperationException("无法启动安装程序");

        WriteRestartScript(installer.Id, Environment.ProcessId, currentExe,
            deleteAfterInstall ? packagePath : null);
        _ = Task.Run(() =>
        {
            Thread.Sleep(1200);
            _exitApp();
        });
    }

    /// <summary>
    /// 生成隐藏 PowerShell 脚本：等待安装进程结束后重新启动当前 exe，再删除自身。
    /// TEMP 回退场景额外在安装结束后删除安装包。
    /// </summary>
    /// <param name="installerPid">安装进程 PID。</param>
    /// <param name="appPid">当前应用进程 PID。</param>
    /// <param name="currentExe">当前 exe 路径。</param>
    /// <param name="packageToDelete">安装后需删除的安装包路径，无需删除时传 null。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:24</since>
    private static void WriteRestartScript(int installerPid, int appPid, string currentExe, string? packageToDelete)
    {
        string script = Path.Combine(Path.GetTempPath(), $"clipbridge-restart-{Guid.NewGuid():N}.ps1");
        string escapedExe = currentExe.Replace("'", "''");
        List<string> lines =
        [
            "$ErrorActionPreference = 'SilentlyContinue'",
            $"while (@(Get-Process -Id {installerPid},{appPid} -ErrorAction SilentlyContinue).Count -gt 0) {{ Start-Sleep -Milliseconds 700 }}"
        ];
        if (!string.IsNullOrWhiteSpace(packageToDelete))
        {
            string escapedPackage = packageToDelete.Replace("'", "''");
            lines.Add($"Remove-Item -LiteralPath '{escapedPackage}' -Force -ErrorAction SilentlyContinue");
        }
        lines.Add($"Start-Process -FilePath '{escapedExe}'");
        lines.Add("Remove-Item -LiteralPath $PSCommandPath -Force");
        string content = string.Join(Environment.NewLine, lines);
        File.WriteAllText(script, content);
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    /// <summary>
    /// 解析 Release JSON；兼容 GitHub 的 assets 数组、Gitee 的 assets 字符串和通用 version/notes/url 结构。
    /// </summary>
    /// <param name="json">更新源响应体。</param>
    /// <returns>解析后的更新信息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-02 12:07:40</since>
    private static UpdateInfo ParseRelease(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
        {
            if (root.GetArrayLength() == 0) return new UpdateInfo();
            root = root[0];
        }
        if (root.ValueKind != JsonValueKind.Object) return new UpdateInfo();

        string tag = ReadString(root, "tag_name", "tag", "version");
        string body = ReadString(root, "body", "notes", "releaseNotes", "changelog");
        string directUrl = ReadString(root, "browser_download_url", "downloadUrl", "url");
        string assetName = ReadString(root, "assetName", "fileName");

        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind != JsonValueKind.Null)
        {
            JsonElement assetArray = assets;
            JsonDocument? nested = null;
            try
            {
                if (assets.ValueKind == JsonValueKind.String)
                {
                    string text = assets.GetString() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(text))
                        nested = JsonDocument.Parse(text);
                    assetArray = nested?.RootElement ?? default;
                }
                if (assetArray.ValueKind == JsonValueKind.Array)
                {
                    (string url, string name) = PickAsset(assetArray);
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        directUrl = url;
                        assetName = name;
                    }
                }
            }
            catch (JsonException) { }
            finally { nested?.Dispose(); }
        }

        string normalizedUrl = directUrl.Trim();
        string normalizedName = assetName.Trim();
        if (string.IsNullOrWhiteSpace(normalizedName) && !string.IsNullOrWhiteSpace(normalizedUrl)
            && Uri.TryCreate(normalizedUrl, UriKind.Absolute, out Uri? parsedUrl))
        {
            normalizedName = Path.GetFileName(parsedUrl.AbsolutePath);
        }
        return new UpdateInfo
        {
            LatestVersion = ExtractVersion(tag),
            ReleaseNotes = body,
            DownloadUrl = normalizedUrl,
            AssetName = normalizedName
        };
    }

    /// <summary>
    /// 从 Release 附件中优先选择 x64 的 exe，其次 msi。
    /// </summary>
    /// <param name="assets">附件数组。</param>
    /// <returns>下载地址与文件名。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:28</since>
    private static (string Url, string Name) PickAsset(JsonElement assets)
    {
        List<(string Url, string Name)> candidates = [];
        foreach (JsonElement asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object) continue;
            string url = ReadString(asset, "browser_download_url", "browserDownloadUrl", "download_url", "url");
            string name = ReadString(asset, "name", "fileName");
            if (string.IsNullOrWhiteSpace(url)) continue;
            if (string.IsNullOrWhiteSpace(name) && Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed))
                name = Path.GetFileName(parsed.AbsolutePath);
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext is not (".exe" or ".msi")) continue;
            candidates.Add((url, name));
        }
        if (candidates.Count == 0) return (string.Empty, string.Empty);
        foreach ((string url, string name) in candidates)
            if (name.Contains("x64", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return (url, name);
        foreach ((string url, string name) in candidates)
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return (url, name);
        return candidates[0];
    }

    /// <summary>
    /// 读取多个可能的 JSON 字符串字段。
    /// </summary>
    /// <param name="element">JSON 对象。</param>
    /// <param name="names">候选字段名。</param>
    /// <returns>第一个非空字符串。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:30</since>
    private static string ReadString(JsonElement element, params string[] names)
    {
        foreach (string name in names)
        {
            if (!element.TryGetProperty(name, out JsonElement value)) continue;
            if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? string.Empty;
            if (value.ValueKind == JsonValueKind.Number) return value.GetRawText();
        }
        return string.Empty;
    }

    /// <summary>
    /// 从 tag 中提取三段版本号。
    /// </summary>
    /// <param name="tag">Release 标签。</param>
    /// <returns>版本号文本。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:32</since>
    private static string ExtractVersion(string tag)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(
            tag ?? string.Empty, @"\d+\.\d+\.\d+");
        return match.Success ? match.Value : string.Empty;
    }

    /// <summary>
    /// 判断远端版本是否高于当前版本。
    /// </summary>
    /// <param name="latest">远端版本。</param>
    /// <param name="current">当前版本。</param>
    /// <returns>是否需要更新。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:34</since>
    private static bool IsNewer(string latest, string current) =>
        Version.TryParse(latest, out Version? remote)
        && Version.TryParse(current, out Version? local)
        && remote > local;

    /// <summary>
    /// 生成文件名安全的版本片段。
    /// </summary>
    /// <param name="version">版本号。</param>
    /// <returns>文件名片段。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:36</since>
    private static string SanitizeVersion(string version)
    {
        char[] chars = version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray();
        return new string(chars);
    }

    /// <summary>
    /// 输出进度快照。
    /// </summary>
    /// <param name="state">内部进度状态。</param>
    /// <returns>界面进度对象。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:38</since>
    private static object Snapshot(DownloadState state) => new
    {
        phase = state.Phase,
        percent = state.Percent,
        bytesReceived = state.BytesReceived,
        totalBytes = state.TotalBytes,
        fileName = state.FileName,
        filePath = state.FilePath,
        source = state.Source,
        origin = state.Origin,
        peerName = state.PeerName,
        error = state.Error
    };

    /// <summary>更新检查结果。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:40</since>
    public sealed class UpdateInfo
    {
        public bool HasUpdate { get; set; }
        public string LatestVersion { get; set; } = string.Empty;
        public string ReleaseNotes { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public string AssetName { get; set; } = string.Empty;
        /// <summary>更新来源：github=外网 Release，peer=互联设备。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-12-02 12:07:41</since>
        public string Origin { get; set; } = "github";
        public string PeerName { get; set; } = string.Empty;
        public string PeerVersion { get; set; } = string.Empty;
        public string PeerHost { get; set; } = string.Empty;
        public DateTime? CheckedAtUtc { get; set; } = DateTime.UtcNow;
        public string Message { get; set; } = string.Empty;
        public string CheckError { get; set; } = string.Empty;
    }

    /// <summary>下载与安装进度。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:42</since>
    private sealed class DownloadState
    {
        public string Phase { get; set; } = "idle";
        public int Percent { get; set; }
        public long BytesReceived { get; set; }
        public long TotalBytes { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        /// <summary>更新来源：github 或 peer。</summary>
        /// <author>xiaogui</author>
        /// <since>2026-12-02 12:07:42</since>
        public string Origin { get; set; } = string.Empty;
        public string PeerName { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }
}
