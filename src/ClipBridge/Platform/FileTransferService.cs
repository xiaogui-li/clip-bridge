using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClipBridge.Protocol;
using ClipBridge.Roles;

namespace ClipBridge.Platform;

/// <summary>
/// 文件/文件夹标记传输服务。发送端复制文件后生成轻量标记（清单+大小，不含内容）发往接收端；
/// 接收端在资源管理器/桌面按增强粘贴键时才回连来源端按需拉取，文件流式落盘到当前位置，
/// 复用现有 ProtocolFrame/AckFrame/HMAC 通道，支持 sha256 校验、断点续传、进度与取消。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 02:02:00</since>
public static class FileTransferService
{
    private const byte AckOk = 0;
    private const byte AckNoOffer = 1;
    private const byte AckBadRequest = 2;
    private const int NetworkTimeoutMs = 30000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>当前标记（接收端视角）：来源端信息 + 清单，供增强粘贴键消费。</summary>
    private static FileOfferState? _currentOffer;
    private static readonly object OfferGate = new();

    /// <summary>当前活跃传输的取消令牌源。</summary>
    private static CancellationTokenSource? _activeCts;
    private static readonly object CancelGate = new();

    /// <summary>发送端缓存：offerId → 复制时原始路径列表，供对端回连拉取时展开。</summary>
    private static readonly Dictionary<string, IReadOnlyList<string>> KnownOffers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>最近一次拉取的断点字节表，供取消后落盘续传状态。</summary>
    private static Dictionary<string, long> _lastResume = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>标记元数据：接收端缓存的来源信息与清单条目。</summary>
    private sealed class FileOfferState
    {
        public string OfferId { get; init; } = string.Empty;
        public string MachineName { get; init; } = string.Empty;
        public List<FileMetaEntry> Files { get; init; } = [];
        public long TotalBytes { get; init; }
    }

    /// <summary>传输进度快照。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:02</since>
    public sealed class ProgressSnapshot
    {
        public bool Active { get; set; }
        public string Phase { get; set; } = "idle";
        public int Percent { get; set; }
        public long ReceivedBytes { get; set; }
        public long TotalBytes { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string TargetDirectory { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
        public bool Cancelled { get; set; }
    }

    private static ProgressSnapshot _progress = new();
    private static readonly object ProgressGate = new();

    /// <summary>获取当前传输进度快照。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:04</since>
    public static ProgressSnapshot Progress()
    {
        lock (ProgressGate)
        {
            return new ProgressSnapshot
            {
                Active = _progress.Active,
                Phase = _progress.Phase,
                Percent = _progress.Percent,
                ReceivedBytes = _progress.ReceivedBytes,
                TotalBytes = _progress.TotalBytes,
                FileName = _progress.FileName,
                TargetDirectory = _progress.TargetDirectory,
                Message = _progress.Message,
                Error = _progress.Error,
                Cancelled = _progress.Cancelled
            };
        }
    }

    /// <summary>取消当前传输；无活跃传输时无副作用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:06</since>
    public static bool Cancel()
    {
        lock (CancelGate)
        {
            if (_activeCts is null || _activeCts.IsCancellationRequested)
                return false;
            _activeCts.Cancel();
            return true;
        }
    }

    private static void SetProgress(Action<ProgressSnapshot> mutate)
    {
        lock (ProgressGate)
            mutate(_progress);
    }

    private static void ResetProgress()
    {
        lock (ProgressGate)
            _progress = new ProgressSnapshot();
    }

    // ---------------------------------------------------------------------
    // 发送端：复制文件 → 生成标记并发送
    // ---------------------------------------------------------------------

    /// <summary>
    /// 发送端热键捕获到文件列表后调用：递归展开目录生成清单，先向接收端发轻量标记，
    /// 标记不含文件内容也不预哈希。清单项以选中项的共同父目录为根保留相对结构。
    /// 展开后无有效条目时写日志说明原因，不再静默返回。
    /// </summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="paths">剪贴板中的文件或文件夹绝对路径。</param>
    /// <param name="senderId">本发送端标识。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 09:21:21</since>
    public static async Task SendOfferAsync(string host, int port, string key, IReadOnlyList<string> paths, string senderId)
    {
        ArgumentNullException.ThrowIfNull(paths);
        List<FileMetaEntry> entries = BuildEntries(paths);
        if (entries.Count == 0)
        {
            Console.Error.WriteLine($"[file-offer] 剪贴板有 {paths.Count} 个路径但展开后无有效文件：{string.Join(" | ", paths)}");
            TransferLog.Send($"文件标记未发送：{paths.Count} 个路径均不可访问或为空目录（{string.Join(" | ", paths)}）");
            return;
        }

        FileOfferPayload offer = new()
        {
            OfferId = Guid.NewGuid().ToString("N"),
            SenderId = senderId,
            MachineName = Environment.MachineName,
            RootName = DescribeRoot(paths),
            FileCount = entries.Count(e => !e.IsDirectory),
            TotalBytes = entries.Sum(e => e.Size)
        };
        lock (OfferGate)
            KnownOffers[offer.OfferId] = paths.ToArray();
        byte[] offerBytes = JsonSerializer.SerializeToUtf8Bytes(offer, JsonOptions);
        // 标记随心跳通道所在的接收端端口发送，接收端登记后等待增强粘贴触发拉取。
        await SenderRole.SendRawPayloadAsync(host, port, key, PayloadType.FileOffer, offerBytes).ConfigureAwait(false);
        Console.WriteLine($"[file-offer] 已发送标记：{offer.RootName}，{offer.FileCount} 个文件，{offer.TotalBytes} 字节");
        TransferLog.Send($"发送文件标记 {offer.RootName}，{offer.FileCount} 个文件，{offer.TotalBytes} 字节");
    }

    /// <summary>递归展开选中路径为清单元数据， Commons 根为所有选中项的共同父目录。</summary>
    private static List<FileMetaEntry> BuildEntries(IReadOnlyList<string> paths)
    {
        List<(string Full, bool IsDir, long Size)> collected = [];
        // 根必须基于原始选中项计算：复制单个文件夹时根取其父目录，才能在目标位置保留文件夹本身；
        // 若用展开后的全部条目算根，根会落在被复制文件夹上，导致相对路径丢失该文件夹名。
        List<string> selected = [];
        foreach (string raw in paths)
        {
            string? path = NormalizePath(raw);
            if (path is null || !File.Exists(path) && !Directory.Exists(path)) continue;
            selected.Add(path);
            if (Directory.Exists(path))
            {
                collected.Add((path.TrimEnd(Path.DirectorySeparatorChar), true, 0));
                try
                {
                    foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        collected.Add((file, false, new FileInfo(file).Length));
                    foreach (string dir in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories))
                        collected.Add((dir.TrimEnd(Path.DirectorySeparatorChar), true, 0));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"[file-offer] 枚举目录失败 {path}：{ex.Message}");
                }
            }
            else
            {
                collected.Add((path, false, new FileInfo(path).Length));
            }
        }
        if (collected.Count == 0) return [];

        string root = CommonRoot(selected);
        List<FileMetaEntry> entries = [];
        foreach ((string full, bool isDir, long size) in collected)
        {
            string rel = Path.GetRelativePath(root, full).Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(rel) || rel == ".") continue;
            entries.Add(new FileMetaEntry { RelativePath = rel, IsDirectory = isDir, Size = isDir ? 0 : size });
        }
        return entries.OrderBy(e => e.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>规范化路径：相对路径转绝对路径，非法的返回 null。</summary>
    private static string? NormalizePath(string raw)
    {
        try
        {
            return Path.GetFullPath(raw.Trim().Trim('"'));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>取所有绝对路径的共同父目录作为相对路径根。</summary>
    private static string CommonRoot(List<string> paths)
    {
        if (paths.Count == 1)
            return Path.GetDirectoryName(paths[0]) ?? Path.GetPathRoot(paths[0]) ?? "C:\\";
        string[] first = paths[0].Split(Path.DirectorySeparatorChar);
        int index = 0;
        while (index < first.Length
               && paths.All(p => p.Split(Path.DirectorySeparatorChar).Length > index
                                 && string.Equals(p.Split(Path.DirectorySeparatorChar)[index], first[index], StringComparison.OrdinalIgnoreCase)))
            index++;
        string root = string.Join(Path.DirectorySeparatorChar, first.Take(Math.Max(1, index)));
        return Directory.Exists(root) ? root : (Path.GetDirectoryName(paths[0]) ?? "C:\\");
    }

    /// <summary>生成标记的展示名称。</summary>
    private static string DescribeRoot(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1) return Path.GetFileName(paths[0].TrimEnd('\\', '/'));
        return $"{paths.Count} 个项目";
    }

    // ---------------------------------------------------------------------
    // 接收端：登记标记 / 文本图片到达时清除标记
    // ---------------------------------------------------------------------

    /// <summary>接收端登记来自发送端的轻量标记；单一槽，新标记直接覆盖旧标记。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:20</since>
    public static void AcceptOffer(FileOfferPayload offer, FileMetaPayload? meta = null)
    {
        ArgumentNullException.ThrowIfNull(offer);
        List<FileMetaEntry> files = meta?.Files ??
            Enumerable.Range(0, Math.Max(0, offer.FileCount))
                .Select(_ => new FileMetaEntry { RelativePath = string.Empty, Size = 0 })
                .ToList();
        lock (OfferGate)
        {
            _currentOffer = new FileOfferState
            {
                OfferId = offer.OfferId,
                MachineName = offer.MachineName,
                Files = files,
                TotalBytes = offer.TotalBytes
            };
        }
        Console.WriteLine($"[file-offer] 已登记标记：{offer.RootName}，来源 {offer.MachineName}");
        TransferLog.Receive($"登记文件标记 {offer.RootName}（{offer.MachineName}），等待增强粘贴");
    }

    /// <summary>按 offerId 取回发送端复制时缓存的原始路径列表，供 ServePullRequestAsync 使用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:26</since>
    public static IReadOnlyList<string>? GetKnownPaths(string offerId)
    {
        lock (OfferGate)
            return KnownOffers.TryGetValue(offerId, out IReadOnlyList<string>? paths) ? paths : null;
    }

    /// <summary>收到文本或图片时清除文件标记：新内容取代旧标记，增强粘贴不再拉旧文件。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:22</since>
    public static void ClearOffer()
    {
        bool had;
        lock (OfferGate)
        {
            had = _currentOffer is not null;
            _currentOffer = null;
        }
        if (had)
        {
            Console.WriteLine("[file-offer] 新文本/图片内容到达，文件标记已失效");
            TransferLog.Receive("收到新文本/图片内容，文件标记已清除");
        }
    }

    /// <summary>获取当前文件标记（供状态接口与增强粘贴键读取）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:24</since>
    public static object? CurrentOffer()
    {
        lock (OfferGate)
        {
            if (_currentOffer is null) return null;
            return new
            {
                offerId = _currentOffer.OfferId,
                machineName = _currentOffer.MachineName,
                fileCount = _currentOffer.Files.Count,
                totalBytes = _currentOffer.TotalBytes
            };
        }
    }

    // ---------------------------------------------------------------------
    // 接收端：增强粘贴 → 回连来源端拉取并落盘
    // ---------------------------------------------------------------------

    /// <summary>
    /// 接收端在资源管理器/桌面按增强粘贴键时调用：从当前标记取来源端，经心跳注册表拿到
    /// 对端地址与监听端口，短连接发 FilePullRequest，流式接收文件并直接写入目标目录。
    /// </summary>
    /// <param name="targetDirectory">文件落地目录（当前资源管理器/桌面路径）。</param>
    /// <param name="getKey">读取发往对端的共享密钥委托。</param>
    /// <returns>拉取结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:30</since>
    public static async Task<PullOutcome> PullAsync(string targetDirectory, Func<string> getKey)
    {
        string? offerId;
        string? machineName;
        lock (OfferGate)
        {
            offerId = _currentOffer?.OfferId;
            machineName = _currentOffer?.MachineName;
        }
        if (offerId is null)
            return new PullOutcome { Ok = false, Message = "当前无文件标记" };

        SenderStatus? peer = SenderRegistry.Snapshot()
            .FirstOrDefault(s => s.IsOnline
                && string.Equals(s.MachineName, machineName, StringComparison.OrdinalIgnoreCase)
                && s.ListenPort > 0
                && !string.IsNullOrWhiteSpace(s.RemoteIp));
        if (peer is null)
            return new PullOutcome { Ok = false, Message = $"标记来源 {machineName} 当前不在线或未提供接收端口" };

        CancellationTokenSource cts = new();
        lock (CancelGate) _activeCts = cts;
        SetProgress(p =>
        {
            p.Active = true;
            p.Phase = "connecting";
            p.TargetDirectory = targetDirectory;
            p.Message = $"连接 {machineName} 拉取文件…";
            p.Cancelled = false;
            p.Error = string.Empty;
        });
        try
        {
            return await PullCoreAsync(peer.RemoteIp, peer.ListenPort, getKey(), offerId, targetDirectory, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            lock (OfferGate)
                SaveResume(offerId, targetDirectory, _lastResume);
            SetProgress(p => { p.Active = false; p.Phase = "cancelled"; p.Cancelled = true; p.Message = "传输已取消，可再次增强粘贴续传"; });
            TransferLog.Receive("文件传输已取消，断点已保存，可再次增强粘贴续传");
            return new PullOutcome { Ok = false, Cancelled = true, Message = "传输已取消" };
        }
        catch (Exception ex)
        {
            SetProgress(p => { p.Active = false; p.Phase = "error"; p.Error = ex.Message; p.Message = "传输失败：" + ex.Message; });
            Console.Error.WriteLine($"[file-pull] 拉取失败：{ex}");
            TransferLog.Receive($"文件拉取失败：{ex.Message}");
            return new PullOutcome { Ok = false, Message = ex.Message };
        }
        finally
        {
            lock (CancelGate)
            {
                if (ReferenceEquals(_activeCts, cts)) _activeCts = null;
            }
            cts.Dispose();
        }
    }

    private static async Task<PullOutcome> PullCoreAsync(string host, int port, string key, string offerId,
        string targetDirectory, CancellationToken ct)
    {
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        using TcpClient client = new();
        await client.ConnectAsync(host, port, ct).ConfigureAwait(false);
        using NetworkStream stream = client.GetStream();
        stream.ReadTimeout = NetworkTimeoutMs;
        stream.WriteTimeout = NetworkTimeoutMs;

        FileResumeState resume = LoadResume(offerId, targetDirectory);
        lock (OfferGate)
            _lastResume = new Dictionary<string, long>(resume.Received, StringComparer.OrdinalIgnoreCase);
        FilePullRequestPayload request = new()
        {
            OfferId = offerId,
            MachineName = Environment.MachineName,
            Resume = resume.Received
        };
        await SendFrameAsync(stream, keyBytes, PayloadType.FilePullRequest, 0,
            JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions)).ConfigureAwait(false);

        AckFrame ack = await AckFrame.ReadFromAsync(stream, keyBytes, ct).ConfigureAwait(false);
        if (ack.Status == AckNoOffer)
            return new PullOutcome { Ok = false, Message = "来源端已无该文件标记" };
        if (ack.Status != AckOk)
            return new PullOutcome { Ok = false, Message = $"来源端拒绝拉取请求（状态 {ack.Status}）" };

        ProtocolFrame metaFrame = await ProtocolFrame.ReadFromAsync(stream, keyBytes, ct).ConfigureAwait(false);
        if (metaFrame.Type != PayloadType.FileMeta)
            throw new InvalidDataException($"期望文件清单帧，实际 {(byte)metaFrame.Type}");
        FileMetaPayload meta = JsonSerializer.Deserialize<FileMetaPayload>(metaFrame.Payload, JsonOptions)
            ?? throw new InvalidDataException("文件清单解析为空");
        await SendAckAsync(stream, keyBytes, metaFrame.Sequence, AckOk).ConfigureAwait(false);

        string fullTarget = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(fullTarget);
        Dictionary<string, string> safePaths = new(StringComparer.OrdinalIgnoreCase);
        foreach (FileMetaEntry entry in meta.Files)
        {
            string rel = ValidateRelative(entry.RelativePath);
            string full = Path.GetFullPath(Path.Combine(fullTarget, rel));
            if (!full.StartsWith(fullTarget + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(full, fullTarget, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"清单路径越界：{entry.RelativePath}");
            // 键统一用清单里的原始相对路径（正斜杠），与 FileChunk 查找、sha256 摘要表保持一致。
            safePaths[entry.RelativePath] = full;
            if (entry.IsDirectory) Directory.CreateDirectory(full);
        }

        long totalBytes = meta.Files.Where(f => !f.IsDirectory).Sum(f => f.Size);
        Dictionary<int, FileMetaEntry> byIndex = meta.Files.Where(f => !f.IsDirectory).Select((f, i) => (i, f))
            .ToDictionary(x => x.i, x => x.f);
        Dictionary<int, long> receivedByIndex = [];
        SetProgress(p =>
        {
            p.Active = true;
            p.Phase = "downloading";
            p.TotalBytes = totalBytes;
            p.ReceivedBytes = resume.Received.Values.Sum();
            p.Percent = totalBytes > 0 ? (int)Math.Min(99, p.ReceivedBytes * 100 / totalBytes) : 0;
        });

        Dictionary<string, long> confirmed = new(resume.Received, StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            ProtocolFrame frame = await ProtocolFrame.ReadFromAsync(stream, keyBytes, ct).ConfigureAwait(false);
            if (frame.Type == PayloadType.End)
            {
                FileDigestPayload digest = JsonSerializer.Deserialize<FileDigestPayload>(frame.Payload, JsonOptions)
                    ?? new FileDigestPayload();
                await SendAckAsync(stream, keyBytes, uint.MaxValue, AckOk).ConfigureAwait(false);
                return await FinalizeFilesAsync(meta, digest, safePaths, fullTarget, offerId, p =>
                {
                    SetProgress(x => { x.Phase = "verifying"; x.Message = p; });
                }).ConfigureAwait(false);
            }
            if (frame.Type != PayloadType.FileChunk || frame.Payload.Length < ProtocolConstants.FileChunkHeaderLength)
            {
                await SendAckAsync(stream, keyBytes, frame.Sequence, AckBadRequest).ConfigureAwait(false);
                continue;
            }
            int fileIndex = BinaryPrimitives.ReadInt32LittleEndian(frame.Payload.AsSpan(0, 4));
            int chunkSeq = BinaryPrimitives.ReadInt32LittleEndian(frame.Payload.AsSpan(4, 4));
            if (!byIndex.TryGetValue(fileIndex, out FileMetaEntry? entry))
            {
                await SendAckAsync(stream, keyBytes, frame.Sequence, AckBadRequest).ConfigureAwait(false);
                continue;
            }
            string rel = entry.RelativePath;
            string temp = safePaths[rel] + ".download";
            long offset = (long)chunkSeq * ProtocolConstants.FileChunkDataLength;
            byte[] data = frame.Payload.AsSpan(ProtocolConstants.FileChunkHeaderLength).ToArray();
            long prev = receivedByIndex.GetValueOrDefault(fileIndex, confirmed.GetValueOrDefault(rel, 0));
            using (FileStream fs = new(temp, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                fs.Seek(offset, SeekOrigin.Begin);
                await fs.WriteAsync(data, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
            }
            long newEnd = Math.Max(prev, offset + data.Length);
            receivedByIndex[fileIndex] = newEnd;
            confirmed[rel] = newEnd;
            lock (OfferGate)
                _lastResume = new Dictionary<string, long>(confirmed, StringComparer.OrdinalIgnoreCase);
            await SendAckAsync(stream, keyBytes, frame.Sequence, AckOk).ConfigureAwait(false);
            SetProgress(p =>
            {
                p.ReceivedBytes = confirmed.Values.Sum();
                p.Percent = totalBytes > 0 ? (int)Math.Min(99, p.ReceivedBytes * 100 / totalBytes) : 0;
                p.FileName = rel;
            });
        }
    }

    /// <summary>收齐后逐文件复算 sha256 并与结束帧摘要比对，通过后原子改名为最终文件。</summary>
    private static async Task<PullOutcome> FinalizeFilesAsync(FileMetaPayload meta, FileDigestPayload digest,
        Dictionary<string, string> safePaths, string fullTarget, string offerId, Action<string> onPhase)
    {
        int verified = 0;
        foreach (FileMetaEntry entry in meta.Files.Where(f => !f.IsDirectory))
        {
            string rel = entry.RelativePath;
            string temp = safePaths[rel] + ".download";
            string final = safePaths[rel];
            if (!File.Exists(temp))
                throw new InvalidDataException($"缺少文件临时数据：{rel}");
            FileInfo info = new(temp);
            if (info.Length != entry.Size)
                throw new InvalidDataException($"文件大小不符：{rel}，期望 {entry.Size}，实际 {info.Length}");
            if (!digest.Digests.TryGetValue(rel, out string? expected) || string.IsNullOrWhiteSpace(expected))
                throw new InvalidDataException($"结束帧缺少文件摘要：{rel}");
            string actual;
            using (FileStream fs = new(temp, FileMode.Open, FileAccess.Read, FileShare.None))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(temp);
                throw new InvalidDataException($"文件 sha256 校验失败：{rel}");
            }
            string? parent = Path.GetDirectoryName(final);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.Move(temp, final, true);
            verified++;
        }
        DeleteResume(offerId);
        lock (OfferGate) _currentOffer = null;
        SetProgress(p =>
        {
            p.Active = false;
            p.Phase = "done";
            p.Percent = 100;
            p.Message = $"已粘贴 {verified} 个文件到 {fullTarget}";
        });
        Console.WriteLine($"[file-pull] 已完成：{verified} 个文件落盘 {fullTarget}，sha256 校验通过");
        TransferLog.Receive($"文件拉取完成：{verified} 个文件落盘 {fullTarget}，sha256 校验通过");
        return new PullOutcome { Ok = true, VerifiedFiles = verified, TargetDirectory = fullTarget, Message = $"已粘贴 {verified} 个文件" };
    }

    // ---------------------------------------------------------------------
    // 发送端：接收 FilePullRequest → 在同一连接流式推送文件
    // ---------------------------------------------------------------------

    /// <summary>
    /// 来源端 ReceiverHost 收到 FilePullRequest 后委托本服务：按 offerId 重新展开本地清单，
    /// 逐文件流式分片推送，边读边算 sha256，结束帧附带整文件摘要表。
    /// </summary>
    /// <param name="stream">已建立的网络流。</param>
    /// <param name="key">共享密钥字节。</param>
    /// <param name="requestFrame">已读取的请求帧。</param>
    /// <param name="knownPaths">发送端复制时缓存的 offerId → 原始路径列表。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:40</since>
    public static async Task ServePullRequestAsync(NetworkStream stream, byte[] key, ProtocolFrame requestFrame,
        Func<string, IReadOnlyList<string>?> knownPaths)
    {
        FilePullRequestPayload request;
        try
        {
            request = JsonSerializer.Deserialize<FilePullRequestPayload>(requestFrame.Payload, JsonOptions) ?? new FilePullRequestPayload();
        }
        catch (JsonException)
        {
            await SendAckAsync(stream, key, requestFrame.Sequence, AckBadRequest).ConfigureAwait(false);
            return;
        }
        IReadOnlyList<string>? paths = knownPaths(request.OfferId);
        if (paths is null || paths.Count == 0)
        {
            Console.WriteLine($"[file-serve] 收到拉取请求，但标记 {request.OfferId} 已失效，忽略");
            await SendAckAsync(stream, key, requestFrame.Sequence, AckNoOffer).ConfigureAwait(false);
            return;
        }

        List<FileMetaEntry> entries = BuildEntries(paths);
        await SendAckAsync(stream, key, requestFrame.Sequence, AckOk).ConfigureAwait(false);
        FileMetaPayload meta = new() { OfferId = request.OfferId, Files = entries };
        await SendFrameAsync(stream, key, PayloadType.FileMeta, 0,
            JsonSerializer.SerializeToUtf8Bytes(meta, JsonOptions)).ConfigureAwait(false);
        AckFrame metaAck = await AckFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
        if (metaAck.Status != AckOk) return;

        Dictionary<string, string> digests = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, long> resume = new(request.Resume, StringComparer.OrdinalIgnoreCase);
        int fileIndex = 0;
        // fileIndex 必须与清单中非目录项的顺序逐一对应，缺失文件也要占住序号，避免续传错位。
        foreach (FileMetaEntry entry in entries.Where(e => !e.IsDirectory))
        {
            int currentIndex = fileIndex++;
            string full = Path.GetFullPath(Path.Combine(CommonRoot(paths.ToList()), entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!File.Exists(full)) continue;
            long skipBytes = resume.TryGetValue(entry.RelativePath, out long done) ? Math.Max(0, done) : 0;
            int skipChunks = (int)(skipBytes / ProtocolConstants.FileChunkDataLength);
            string sha;
            int seq = skipChunks;
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (FileStream fs = new(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] buffer = new byte[ProtocolConstants.FileChunkDataLength];
                int read;
                int chunkIndex = 0;
                while ((read = await fs.ReadAsync(buffer.AsMemory(0, ProtocolConstants.FileChunkDataLength)).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    if (chunkIndex++ < skipChunks) continue;
                    byte[] payload = new byte[ProtocolConstants.FileChunkHeaderLength + read];
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0, 4), currentIndex);
                    BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4, 4), seq);
                    Buffer.BlockCopy(buffer, 0, payload, ProtocolConstants.FileChunkHeaderLength, read);
                    await SendFrameAsync(stream, key, PayloadType.FileChunk, (uint)seq, payload).ConfigureAwait(false);
                    AckFrame ack = await AckFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
                    if (ack.Status != AckOk)
                    {
                        Console.Error.WriteLine($"[file-serve] 分片被拒：{entry.RelativePath} seq={seq}");
                        return;
                    }
                    seq++;
                }
                sha = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
            digests[entry.RelativePath] = sha;
        }
        FileDigestPayload digestPayload = new() { OfferId = request.OfferId, Digests = digests };
        await SendFrameAsync(stream, key, PayloadType.End, 0,
            JsonSerializer.SerializeToUtf8Bytes(digestPayload, JsonOptions)).ConfigureAwait(false);
        // 等接收端对 End 帧确认后再关闭连接，避免接收端写 ACK 时连接已释放。
        AckFrame endAck = await AckFrame.ReadFromAsync(stream, key).ConfigureAwait(false);
        if (endAck.Status != AckOk)
            Console.Error.WriteLine($"[file-serve] 结束帧未被确认，状态 {endAck.Status}");
        Console.WriteLine($"[file-serve] 已推送标记 {request.OfferId} 的 {fileIndex} 个文件");
    }

    // ---------------------------------------------------------------------
    // 断点状态与工具
    // ---------------------------------------------------------------------

    private static string ResumeDirectory => Path.Combine(StorageLocator.Resolve(), "inbox", ".resume");

    private static FileResumeState LoadResume(string offerId, string targetDirectory)
    {
        string path = Path.Combine(ResumeDirectory, $"{offerId}.json");
        try
        {
            if (!File.Exists(path)) return new FileResumeState { OfferId = offerId, TargetDirectory = targetDirectory };
            FileResumeState state = JsonSerializer.Deserialize<FileResumeState>(File.ReadAllText(path), JsonOptions)
                ?? new FileResumeState();
            if (!string.Equals(state.TargetDirectory, targetDirectory, StringComparison.OrdinalIgnoreCase))
                return new FileResumeState { OfferId = offerId, TargetDirectory = targetDirectory };
            return state;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new FileResumeState { OfferId = offerId, TargetDirectory = targetDirectory };
        }
    }

    private static void DeleteResume(string offerId)
    {
        try
        {
            string path = Path.Combine(ResumeDirectory, $"{offerId}.json");
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[file-pull] 删除断点状态失败：{ex.Message}");
        }
    }

    /// <summary>保存当前断点状态，供取消后再次增强粘贴续传。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:50</since>
    public static void SaveResume(string offerId, string targetDirectory, Dictionary<string, long> received)
    {
        try
        {
            Directory.CreateDirectory(ResumeDirectory);
            FileResumeState state = new() { OfferId = offerId, TargetDirectory = targetDirectory, Received = received };
            File.WriteAllText(Path.Combine(ResumeDirectory, $"{offerId}.json"),
                JsonSerializer.Serialize(state, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[file-pull] 写入断点状态失败：{ex.Message}");
        }
    }

    private static string ValidateRelative(string rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) throw new InvalidDataException("清单含空相对路径");
        string normalized = rel.Replace('\\', '/');
        if (Path.IsPathRooted(normalized) || normalized.Contains(':', StringComparison.Ordinal))
            throw new InvalidDataException($"清单路径非法：{rel}");
        string[] parts = normalized.Split('/');
        if (parts.Any(p => p == ".." || p == "."))
            throw new InvalidDataException($"清单路径含越界段：{rel}");
        return string.Join(Path.DirectorySeparatorChar, parts);
    }

    private static async Task SendFrameAsync(NetworkStream stream, byte[] key, PayloadType type, uint sequence, byte[] payload)
    {
        byte[] bytes = new ProtocolFrame { Type = type, Sequence = sequence, Payload = payload }.Serialize(key);
        await stream.WriteAsync(bytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static async Task SendAckAsync(NetworkStream stream, byte[] key, uint sequence, byte status)
    {
        byte[] bytes = new AckFrame { Sequence = sequence, Status = status }.Serialize(key);
        await stream.WriteAsync(bytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[file-pull] 删除临时文件失败：{path} - {ex.Message}");
        }
    }

    /// <summary>拉取结果。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:02:52</since>
    public sealed class PullOutcome
    {
        public bool Ok { get; set; }
        public bool Cancelled { get; set; }
        public int VerifiedFiles { get; set; }
        public string TargetDirectory { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }
}
