using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace ClipBridge.Platform;

/// <summary>
/// 应用更新服务：从 Release 接口读取最新版本、下载安装包并暴露进度，下载完成后静默安装并重启应用。
/// 默认读取 Gitee Release；可通过 CLIPBRIDGE_UPDATE_URL 覆盖为兼容的 JSON 接口。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 23:42:00</since>
public sealed class UpdateService
{
    /// <summary>默认更新源：仓库最新 Release。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:02</since>
    private const string DefaultUpdateUrl = "https://gitee.com/api/v5/repos/li-zeye/clip-bridge/releases/latest";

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
    private Task<UpdateInfo>? _checkTask;
    private Task? _downloadTask;
    private UpdateInfo? _result;
    private bool _checking;
    private DownloadState _download = new();

    /// <summary>
    /// 初始化更新服务。
    /// </summary>
    /// <param name="exitApp">安装完成后退出当前应用的委托。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:08</since>
    public UpdateService(Action exitApp)
    {
        _exitApp = exitApp;
    }

    /// <summary>
    /// 查询当前更新状态，供界面启动时与轮询时使用。
    /// </summary>
    /// <returns>检查状态与最新版本信息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:10</since>
    public object Status()
    {
        lock (_gate)
        {
            UpdateInfo? info = _result;
            return new
            {
                currentVersion = AppVersion.Current,
                checking = _checking,
                hasUpdate = info?.HasUpdate ?? false,
                latestVersion = info?.LatestVersion ?? string.Empty,
                releaseNotes = info?.ReleaseNotes ?? string.Empty,
                downloadUrl = info?.DownloadUrl ?? string.Empty,
                assetName = info?.AssetName ?? string.Empty,
                checkedAtUtc = info?.CheckedAtUtc,
                message = info?.Message ?? string.Empty,
                checkError = info?.CheckError ?? string.Empty
            };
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

        if (!info.HasUpdate || string.IsNullOrWhiteSpace(info.DownloadUrl))
        {
            info = await CheckAsync(force: true).ConfigureAwait(false);
        }

        if (!info.HasUpdate || string.IsNullOrWhiteSpace(info.DownloadUrl))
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
                FileName = info.AssetName
            };
            _downloadTask = Task.Run(() => DownloadAndInstallAsync(info));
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
        lock (_gate) _checking = true;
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
                lock (_gate) _result = empty;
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
            lock (_gate) _result = info;
            return info;
        }
        catch (Exception ex)
        {
            UpdateInfo failed = new()
            {
                Message = "检查更新失败",
                CheckError = ex.Message
            };
            lock (_gate) _result = failed;
            Console.Error.WriteLine($"[update] 检查更新失败：{ex.Message}");
            return failed;
        }
        finally
        {
            lock (_gate) _checking = false;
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
    /// 解析 Release JSON；兼容 Gitee 的 assets 字符串和通用 version/notes/url 结构。
    /// </summary>
    /// <param name="json">更新源响应体。</param>
    /// <returns>解析后的更新信息。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:42:26</since>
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
        public string Error { get; set; } = string.Empty;
    }
}
