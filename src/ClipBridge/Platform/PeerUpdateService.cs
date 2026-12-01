using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClipBridge.Protocol;

namespace ClipBridge.Platform;

/// <summary>
/// 互联升级服务：在已互联的两端之间传输安装包，不依赖外网。
/// 推送端由 ReceiverHost 收到 PeerUpdateRequest 后委托本服务，从自身 updates/ 找当前版本安装包推送回去；
/// 拉取端由 UpdateService 在 origin=peer 时调用，连对端接收端拉包、校验 sha256 后落盘到自身 updates/。
/// 复用现有 ProtocolFrame / AckFrame / Fragmenter / HMAC，不另造协议。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 01:10:00</since>
public static class PeerUpdateService
{
    /// <summary>ACK：请求被接受或探测到有包。</summary>
    private const byte AckOk = 0;

    /// <summary>ACK：对端没有当前版本的安装包，不传输。</summary>
    private const byte AckNoPackage = 1;

    /// <summary>ACK：请求格式非法。</summary>
    private const byte AckBadRequest = 2;

    /// <summary>互联升级候选对端：由心跳注册表提取，含回连地址与共享密钥。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:08</since>
    public sealed class PeerCandidate
    {
        public string MachineName { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; }
        public string Version { get; set; } = string.Empty;
        public string Key { get; set; } = string.Empty;
    }

    /// <summary>互联升级请求载荷。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:10</since>
    public sealed class RequestPayload
    {
        public string AppVersion { get; set; } = string.Empty;
        public string MachineName { get; set; } = string.Empty;
        /// <summary>probe=仅探测有无安装包；download=探测并接收完整安装包。</summary>
        public string Mode { get; set; } = "probe";
    }

    /// <summary>安装包元信息载荷。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:12</since>
    private sealed class MetaPayload
    {
        public string Version { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public long Size { get; set; }
        public string Sha256 { get; set; } = string.Empty;
    }

    /// <summary>拉取结果。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:14</since>
    public sealed class PullResult
    {
        public bool Ok { get; set; }
        public bool HasPackage { get; set; }
        public string PackagePath { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// 从在线发送端中找出版本更高、且已上报监听端口的对端，作为互联升级候选。
    /// 版本来自对端心跳；未上报版本或端口者（旧端）跳过。
    /// </summary>
    /// <param name="getKey">读取本端发往对端的共享密钥的委托，用于回连对端接收端。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:16</since>
    public static PeerCandidate? FindNewerPeer(Func<string> getKey)
    {
        foreach (SenderStatus status in SenderRegistry.Snapshot())
        {
            if (!status.IsOnline
                || string.IsNullOrWhiteSpace(status.Version)
                || string.IsNullOrWhiteSpace(status.RemoteIp)
                || status.ListenPort <= 0)
            {
                continue;
            }
            if (!Version.TryParse(status.Version, out Version? remote)
                || !Version.TryParse(AppVersion.Current, out Version? local)
                || remote <= local)
            {
                continue;
            }
            return new PeerCandidate
            {
                MachineName = status.MachineName,
                Host = status.RemoteIp,
                Port = status.ListenPort,
                Version = status.Version,
                Key = getKey()
            };
        }
        return null;
    }

    /// <summary>
    /// 在当前存储目录 updates/ 下查找与本机当前版本匹配、且未被占用的安装包。
    /// 高版本端升上来时该包由外网更新下载保留，正是互联升级要转发的包。
    /// </summary>
    /// <returns>可用的安装包完整路径；没有则返回 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:18</since>
    public static string? FindCurrentPackage()
    {
        string directory = Path.Combine(StorageLocator.Resolve(), "updates");
        if (!Directory.Exists(directory)) return null;
        string prefix = $"clipbridge-{Sanitize(AppVersion.Current)}-";
        List<string> candidates = Directory.EnumerateFiles(directory)
            .Where(path =>
            {
                string name = Path.GetFileName(path);
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
                string ext = Path.GetExtension(path);
                return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".msi", StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
        foreach (string candidate in candidates)
        {
            if (IsFileUsable(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// 推送端入口：由 ReceiverHost 收到 PeerUpdateRequest 帧后调用，在同一连接上把当前版本安装包推回去。
    /// probe 模式只回 ACK 标明有无包；download 模式依次回 PeerMeta + PeerChunk + End，每帧等 ACK。
    /// </summary>
    /// <param name="stream">已建立的网络流。</param>
    /// <param name="key">共享密钥字节。</param>
    /// <param name="requestFrame">已读取的请求帧。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 01:10:20</since>
    public static async Task ServeRequestAsync(NetworkStream stream, byte[] key, ProtocolFrame requestFrame)
    {
        RequestPayload request;
        try
        {
            request = JsonSerializer.Deserialize<RequestPayload>(requestFrame.Payload) ?? new RequestPayload();
        }
        catch (JsonException)
        {
            await SendAckAsync(stream, key, requestFrame.Sequence, AckBadRequest).ConfigureAwait(false);
            return;
        }

        string? package = FindCurrentPackage();
        if (package is null)
        {
            Console.WriteLine("[peer-update] 收到互联升级请求，但本机 updates/ 无当前版本安装包，忽略传输");
            await SendAckAsync(stream, key, requestFrame.Sequence, AckNoPackage).ConfigureAwait(false);
            return;
        }

        await SendAckAsync(stream, key, requestFrame.Sequence, AckOk).ConfigureAwait(false);
        if (string.Equals(request.Mode, "probe", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            byte[] data = await File.ReadAllBytesAsync(package).ConfigureAwait(false);
            string sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            MetaPayload meta = new()
            {
                Version = AppVersion.Current,
                FileName = Path.GetFileName(package),
                Size = data.Length,
                Sha256 = sha256
            };
            byte[] metaBytes = JsonSerializer.SerializeToUtf8Bytes(meta);
            await SendFrameAsync(stream, key, PayloadType.PeerMeta, 0, metaBytes).ConfigureAwait(false);
            AckFrame metaAck = await AckFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
            if (metaAck.Status != AckOk) return;

            List<ProtocolFrame> frames = Fragmenter.Split(data, PayloadType.PeerChunk);
            foreach (ProtocolFrame frame in frames)
            {
                byte[] bytes = frame.Serialize(key);
                await stream.WriteAsync(bytes).ConfigureAwait(false);
                AckFrame ack = await AckFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
                if (ack.Status != AckOk)
                {
                    Console.Error.WriteLine($"[peer-update] 分片 {frame.Sequence} 被对端拒绝，中止推送");
                    return;
                }
            }
            byte[] end = new ProtocolFrame
            {
                Type = PayloadType.End,
                Sequence = (uint)frames.Count,
                Payload = []
            }.Serialize(key);
            await stream.WriteAsync(end).ConfigureAwait(false);
            Console.WriteLine($"[peer-update] 已推送安装包 {Path.GetFileName(package)}，{data.Length} 字节，{frames.Count} 片");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[peer-update] 推送安装包失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 拉取端：连对端接收端，探测或拉取安装包。download 模式校验 sha256 后落盘到自身 updates/。
    /// </summary>
    /// <param name="peer">互联升级候选对端。</param>
    /// <param name="mode">probe=仅探测；download=拉取完整包。</param>
    /// <param name="onProgress">传输进度回调（百分比、已接收字节数、总字节数）。</param>
    /// <returns>拉取结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 11:03:58</since>
    public static async Task<PullResult> PullAsync(PeerCandidate peer, string mode, Action<int, long, long>? onProgress = null)
    {
        if (peer is null) throw new ArgumentNullException(nameof(peer));
        using TcpClient client = new();
        try
        {
            await client.ConnectAsync(peer.Host, peer.Port).ConfigureAwait(false);
            using NetworkStream stream = client.GetStream();
            byte[] key = Encoding.UTF8.GetBytes(peer.Key);

            RequestPayload request = new()
            {
                AppVersion = AppVersion.Current,
                MachineName = Environment.MachineName,
                Mode = mode
            };
            byte[] requestBytes = JsonSerializer.SerializeToUtf8Bytes(request);
            await SendFrameAsync(stream, key, PayloadType.PeerUpdateRequest, 0, requestBytes).ConfigureAwait(false);

            AckFrame ack = await AckFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
            if (ack.Status == AckNoPackage)
                return new PullResult { Ok = true, HasPackage = false, Message = "对端 updates/ 暂无当前版本的安装包" };
            if (ack.Status != AckOk)
                return new PullResult { Ok = false, Message = $"对端拒绝互联升级请求（状态 {ack.Status}）" };
            if (string.Equals(mode, "probe", StringComparison.OrdinalIgnoreCase))
                return new PullResult { Ok = true, HasPackage = true, Message = "对端有可用安装包" };

            ProtocolFrame metaFrame = await ProtocolFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
            if (metaFrame.Type != PayloadType.PeerMeta)
                throw new InvalidDataException($"期望安装包元信息帧，实际 {(byte)metaFrame.Type}");
            MetaPayload? meta = JsonSerializer.Deserialize<MetaPayload>(metaFrame.Payload);
            if (meta is null || meta.Size <= 0)
                throw new InvalidDataException("安装包元信息不完整");
            await SendAckAsync(stream, key, metaFrame.Sequence, AckOk).ConfigureAwait(false);

            Dictionary<uint, ProtocolFrame> pieces = [];
            int expected = -1;
            long received = 0;
            while (true)
            {
                ProtocolFrame frame = await ProtocolFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
                if (frame.Type == PayloadType.End)
                {
                    expected = (int)frame.Sequence;
                    await SendAckAsync(stream, key, uint.MaxValue, AckOk).ConfigureAwait(false);
                    break;
                }
                if (frame.Type != PayloadType.PeerChunk)
                {
                    await SendAckAsync(stream, key, frame.Sequence, AckBadRequest).ConfigureAwait(false);
                    continue;
                }
                pieces[frame.Sequence] = frame;
                received += frame.Payload.Length;
                await SendAckAsync(stream, key, frame.Sequence, AckOk).ConfigureAwait(false);
                if (meta.Size > 0)
                    onProgress?.Invoke((int)Math.Min(99, received * 100 / meta.Size), received, meta.Size);
            }

            if (!Fragmenter.IsComplete(pieces, expected, PayloadType.PeerChunk))
                throw new InvalidDataException("互联安装包分片不完整，拒绝落盘");
            byte[] data = Fragmenter.Combine(pieces, expected);
            string sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            if (!string.Equals(sha256, meta.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("互联安装包 sha256 校验失败，拒绝落盘");

            string directory = Path.Combine(StorageLocator.Resolve(), "updates");
            Directory.CreateDirectory(directory);
            string extension = Path.GetExtension(meta.FileName);
            if (!extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                && !extension.Equals(".msi", StringComparison.OrdinalIgnoreCase))
                extension = ".exe";
            string fileName = $"clipbridge-{Sanitize(meta.Version)}-{Guid.NewGuid():N}{extension}";
            string finalPath = Path.Combine(directory, fileName);
            string tempPath = finalPath + ".download";
            try
            {
                await File.WriteAllBytesAsync(tempPath, data).ConfigureAwait(false);
                File.Move(tempPath, finalPath, true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
            Console.WriteLine($"[peer-update] 互联安装包已落盘 {finalPath}，{data.Length} 字节，sha256 校验通过");
            return new PullResult { Ok = true, HasPackage = true, PackagePath = finalPath, Message = "互联安装包传输完成" };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[peer-update] 拉取安装包失败：{ex.Message}");
            return new PullResult { Ok = false, Message = ex.Message };
        }
    }

    /// <summary>发送一帧。</summary>
    private static async Task SendFrameAsync(NetworkStream stream, byte[] key, PayloadType type, uint sequence, byte[] payload)
    {
        byte[] bytes = new ProtocolFrame { Type = type, Sequence = sequence, Payload = payload }.Serialize(key);
        await stream.WriteAsync(bytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>发送 ACK。</summary>
    private static async Task SendAckAsync(NetworkStream stream, byte[] key, uint sequence, byte status)
    {
        byte[] bytes = new AckFrame { Sequence = sequence, Status = status }.Serialize(key);
        await stream.WriteAsync(bytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>判断文件是否未被占用（以独占方式打开验证）。</summary>
    private static bool IsFileUsable(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return stream.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>尽力删除单个文件，忽略失败。</summary>
    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[peer-update] 删除文件失败：{path} - {ex.Message}");
        }
    }

    /// <summary>生成文件名安全的版本片段。</summary>
    private static string Sanitize(string version)
    {
        char[] chars = version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray();
        return new string(chars);
    }
}
