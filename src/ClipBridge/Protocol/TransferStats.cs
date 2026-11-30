using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClipBridge.Platform;

namespace ClipBridge.Protocol;

/// <summary>
/// 单个 UTC 分钟内的传输增量快照，用于首页趋势图。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 22:14:00</since>
public sealed class TransferTrendBucket
{
    [JsonPropertyName("minuteUtc")]
    public DateTime MinuteUtc { get; set; }

    [JsonPropertyName("receiveCount")]
    public long ReceiveCount { get; set; }

    [JsonPropertyName("receiveBytes")]
    public long ReceiveBytes { get; set; }

    [JsonPropertyName("sendCount")]
    public long SendCount { get; set; }

    [JsonPropertyName("sendBytes")]
    public long SendBytes { get; set; }
}

/// <summary>
/// 传输统计快照：累计接收/发送的次数、字节数与最近时间。
/// 属性显式标注 camelCase，避免受序列化配置影响导致前端读不到字段。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 14:28:13</since>
public sealed class TransferStatsSnapshot
{
    /// <summary>成功写入剪贴板的次数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:16</since>
    [JsonPropertyName("receiveCount")]
    public long ReceiveCount { get; set; }

    /// <summary>累计接收的字节数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:18</since>
    [JsonPropertyName("receiveBytes")]
    public long ReceiveBytes { get; set; }

    /// <summary>最近一次成功接收的 UTC 时间，未接收过为 null。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:20</since>
    [JsonPropertyName("lastReceiveUtc")]
    public DateTime? LastReceiveUtc { get; set; }

    /// <summary>成功发送的次数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:22</since>
    [JsonPropertyName("sendCount")]
    public long SendCount { get; set; }

    /// <summary>累计发送的字节数。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:24</since>
    [JsonPropertyName("sendBytes")]
    public long SendBytes { get; set; }

    /// <summary>最近一次成功发送的 UTC 时间，未发送过为 null。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:26</since>
    [JsonPropertyName("lastSendUtc")]
    public DateTime? LastSendUtc { get; set; }
}

/// <summary>
/// 传输统计：接收端写入剪贴板与发送端发送成功时分别累计次数与字节数，
/// 并按 UTC 分钟桶记录最近 120 分钟的收发次数与字节。统计数据持久化在存储目录的
/// transfer-stats.json 中，进程重启后继续保留，供首页两个趋势图绘制。
/// UI 模式下两端同进程，可直接用静态实例汇总；CLI 模式各进程独立统计。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 23:04:00</since>
public static class TransferStats
{
    private const int TrendMinutes = 120;
    private const string FileName = "transfer-stats.json";

    /// <summary>配置文件序列化选项：忽略大小写，写出缩进便于人工核对。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:02</since>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>落盘格式：累计统计 + 最近 120 分钟的分钟桶。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:04</since>
    private sealed class StatsFile
    {
        [JsonPropertyName("receiveCount")] public long ReceiveCount { get; set; }
        [JsonPropertyName("receiveBytes")] public long ReceiveBytes { get; set; }
        [JsonPropertyName("lastReceiveUtc")] public DateTime? LastReceiveUtc { get; set; }
        [JsonPropertyName("sendCount")] public long SendCount { get; set; }
        [JsonPropertyName("sendBytes")] public long SendBytes { get; set; }
        [JsonPropertyName("lastSendUtc")] public DateTime? LastSendUtc { get; set; }
        [JsonPropertyName("buckets")] public List<TransferTrendBucket> Buckets { get; set; } = [];
    }

    private static readonly object Gate = new();
    private static string? _filePath;
    private static bool _initialized;
    private static readonly Dictionary<long, TransferTrendBucket> _buckets = new();
    private static long _receiveCount;
    private static long _receiveBytes;
    private static long _sendCount;
    private static long _sendBytes;
    private static DateTime? _lastReceiveUtc;
    private static DateTime? _lastSendUtc;
    private static long _lastPersistedMinute = -1;

    /// <summary>获取统计文件完整路径；首次访问时从存储目录加载已有数据。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:06</since>
    public static string FilePath
    {
        get
        {
            EnsureInitialized();
            return _filePath ?? Path.Combine(StorageLocator.Resolve(), FileName);
        }
    }

    /// <summary>显式初始化统计文件，UI 启动时调用，确保文件先于页面读取存在。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:08</since>
    public static void Initialize() => EnsureInitialized();

    /// <summary>存储目录切换后把统计文件一并迁移，并继续写入新目录。</summary>
    /// <param name="directory">新的存储目录。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:10</since>
    public static void ChangeStorage(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return;
        EnsureInitialized();
        lock (Gate)
        {
            string target = Path.Combine(directory, FileName);
            if (!string.Equals(target, _filePath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    if (File.Exists(_filePath!) && !File.Exists(target))
                        File.Move(_filePath!, target);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine($"[stats] 统计文件迁移失败：{ex.Message}");
                }
                _filePath = target;
            }
            SaveLocked();
        }
    }

    /// <summary>首次使用时解析存储目录并加载历史统计；文件不存在则立即创建一个空文件。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:12</since>
    private static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (Gate)
        {
            if (_initialized) return;
            _filePath = Path.Combine(StorageLocator.Resolve(), FileName);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
                if (File.Exists(_filePath))
                {
                    StatsFile file = JsonSerializer.Deserialize<StatsFile>(
                        File.ReadAllText(_filePath), JsonOptions) ?? new StatsFile();
                    _receiveCount = file.ReceiveCount;
                    _receiveBytes = file.ReceiveBytes;
                    _lastReceiveUtc = file.LastReceiveUtc;
                    _sendCount = file.SendCount;
                    _sendBytes = file.SendBytes;
                    _lastSendUtc = file.LastSendUtc;
                    long current = MinuteKey(DateTime.UtcNow);
                    foreach (TransferTrendBucket bucket in file.Buckets)
                    {
                        long key = MinuteKey(bucket.MinuteUtc);
                        if (key < current - TrendMinutes + 1 || key > current) continue;
                        bucket.MinuteUtc = new DateTime(key * TimeSpan.TicksPerMinute, DateTimeKind.Utc);
                        _buckets[key] = bucket;
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[stats] 统计文件读取失败，使用空数据：{ex.Message}");
            }
            _initialized = true;
            SaveLocked();
        }
    }

    /// <summary>把当前统计与分钟桶原子写入存储目录；调用方须持有 Gate。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 23:04:14</since>
    private static void SaveLocked()
    {
        if (string.IsNullOrEmpty(_filePath)) return;
        try
        {
            StatsFile file = new()
            {
                ReceiveCount = _receiveCount,
                ReceiveBytes = _receiveBytes,
                LastReceiveUtc = _lastReceiveUtc,
                SendCount = _sendCount,
                SendBytes = _sendBytes,
                LastSendUtc = _lastSendUtc,
                Buckets = _buckets.Values.OrderBy(b => b.MinuteUtc).ToList()
            };
            string temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, _filePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[stats] 统计文件写入失败（{_filePath}）：{ex.Message}");
        }
    }

    private static long MinuteKey(DateTime utc) => utc.Ticks / TimeSpan.TicksPerMinute;

    private static TransferTrendBucket GetOrCreateBucket(long key)
    {
        if (!_buckets.TryGetValue(key, out TransferTrendBucket? bucket))
        {
            bucket = new TransferTrendBucket
            {
                MinuteUtc = new DateTime(key * TimeSpan.TicksPerMinute, DateTimeKind.Utc)
            };
            _buckets[key] = bucket;
        }
        return bucket;
    }

    private static void PruneBuckets(long currentKey)
    {
        long oldest = currentKey - TrendMinutes + 1;
        foreach (long key in _buckets.Keys.Where(key => key < oldest).ToList())
            _buckets.Remove(key);
    }

    /// <summary>记录一次成功接收（写入剪贴板）。</summary>
    /// <param name="bytes">本次接收的字节数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:30</since>
    public static void RecordReceive(int bytes)
    {
        EnsureInitialized();
        lock (Gate)
        {
            _receiveCount++;
            _receiveBytes += bytes;
            _lastReceiveUtc = DateTime.UtcNow;
            TransferTrendBucket bucket = GetOrCreateBucket(MinuteKey(_lastReceiveUtc.Value));
            bucket.ReceiveCount++;
            bucket.ReceiveBytes += bytes;
            PruneBuckets(MinuteKey(_lastReceiveUtc.Value));
            SaveLocked();
        }
    }

    /// <summary>记录一次成功发送。</summary>
    /// <param name="bytes">本次发送的字节数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:32</since>
    public static void RecordSend(int bytes)
    {
        EnsureInitialized();
        lock (Gate)
        {
            _sendCount++;
            _sendBytes += bytes;
            _lastSendUtc = DateTime.UtcNow;
            TransferTrendBucket bucket = GetOrCreateBucket(MinuteKey(_lastSendUtc.Value));
            bucket.SendCount++;
            bucket.SendBytes += bytes;
            PruneBuckets(MinuteKey(_lastSendUtc.Value));
            SaveLocked();
        }
    }

    /// <summary>
    /// 获取最近若干分钟的滚动分钟桶快照，缺失分钟以零值补齐，便于前端直接绘制连续时间轴。
    /// 数据持久化在存储目录，重启后按最近 120 分钟继续展示。
    /// </summary>
    /// <param name="minutes">返回分钟数，上限为 120。</param>
    /// <returns>按时间升序排列的分钟桶快照。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:14:04</since>
    public static List<TransferTrendBucket> SnapshotTrend(int minutes = TrendMinutes)
    {
        EnsureInitialized();
        int count = Math.Clamp(minutes, 1, TrendMinutes);
        lock (Gate)
        {
            long current = MinuteKey(DateTime.UtcNow);
            PruneBuckets(current);
            // 每个时段（UTC 分钟）都补齐零值桶并立即落盘，确保存储文件始终包含完整滚动窗口。
            if (_lastPersistedMinute != current)
            {
                for (long key = current - TrendMinutes + 1; key <= current; key++)
                    GetOrCreateBucket(key);
                _lastPersistedMinute = current;
                SaveLocked();
            }
            List<TransferTrendBucket> result = new(count);
            for (long key = current - count + 1; key <= current; key++)
            {
                if (!_buckets.TryGetValue(key, out TransferTrendBucket? source))
                {
                    result.Add(new TransferTrendBucket
                    {
                        MinuteUtc = new DateTime(key * TimeSpan.TicksPerMinute, DateTimeKind.Utc)
                    });
                    continue;
                }
                result.Add(new TransferTrendBucket
                {
                    MinuteUtc = source.MinuteUtc,
                    ReceiveCount = source.ReceiveCount,
                    ReceiveBytes = source.ReceiveBytes,
                    SendCount = source.SendCount,
                    SendBytes = source.SendBytes
                });
            }
            return result;
        }
    }

    /// <summary>获取当前累计统计的独立副本。</summary>
    /// <returns>统计快照。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:34</since>
    public static TransferStatsSnapshot Snapshot()
    {
        EnsureInitialized();
        lock (Gate)
        {
            return new TransferStatsSnapshot
            {
                ReceiveCount = _receiveCount,
                ReceiveBytes = _receiveBytes,
                LastReceiveUtc = _lastReceiveUtc,
                SendCount = _sendCount,
                SendBytes = _sendBytes,
                LastSendUtc = _lastSendUtc
            };
        }
    }
}
