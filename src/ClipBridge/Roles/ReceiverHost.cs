using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ClipBridge.Platform;
using ClipBridge.Protocol;

namespace ClipBridge.Roles;

/// <summary>
/// 可后台启停的接收端宿主：UI 模式下由页面控制启动/停止，
/// 与 ReceiverRole.Run 共用同一套帧处理逻辑。密钥在每次连接时动态读取，
/// 因此页面重新生成密钥后无需重启监听即可对新连接生效。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 12:01:10</since>
public sealed class ReceiverHost : IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _worker;
    private readonly Func<string> _getKey;
    private int _port;

    /// <summary>获取接收端是否正在运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:55:02</since>
    public bool IsRunning => _worker is not null && !_worker.IsCompleted;

    /// <summary>获取当前监听端口。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:18</since>
    public int Port => _port;

    /// <summary>更新监听端口，运行期间不允许修改，需先 Stop。</summary>
    /// <param name="port">新监听端口。</param>
    /// <returns>是否更新成功。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:55:20</since>
    public bool UpdatePort(int port)
    {
        if (IsRunning || port < 1 || port > 65535)
            return false;
        _port = port;
        return true;
    }

    /// <summary>初始化接收端宿主。</summary>
    /// <param name="port">监听端口。</param>
    /// <param name="getKey">读取当前接收端密钥的委托，每次连接时调用。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:01:14</since>
    public ReceiverHost(int port, Func<string> getKey)
    {
        ArgumentNullException.ThrowIfNull(getKey);
        _port = port;
        _getKey = getKey;
    }

    /// <summary>启动后台监听。</summary>
    /// <returns>是否成功启动。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:55:06</since>
    public bool Start()
    {
        if (IsRunning) return false;
        try
        {
            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.Start();
            _cts = new CancellationTokenSource();
            _worker = Task.Run(() => LoopAsync(_cts.Token));
            Console.WriteLine($"[receiver-host] 已启动，监听 {_port}");
            TransferLog.Receive($"接收端已启动，监听端口 {_port}");
            return true;
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine($"[receiver-host] 启动失败：{ex.Message}");
            _listener = null;
            return false;
        }
    }

    /// <summary>停止监听。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:55:08</since>
    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
        try { _worker?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _cts?.Dispose();
        _cts = null;
        _worker = null;
        Console.WriteLine("[receiver-host] 已停止");
        TransferLog.Receive("接收端已停止");
    }

    /// <summary>监听循环，每个新连接读取一次密钥快照，使重新生成的密钥立即生效。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:01:18</since>
    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            byte[] keyBytes = Encoding.UTF8.GetBytes(_getKey());
            _ = Task.Run(() => HandleClientAsync(client, keyBytes));
        }
    }

    /// <summary>处理单个连接：与 ReceiverRole 相同的帧逻辑，同时支持 Text 与 Image 帧写入剪贴板并回读校验；空探测连接静默忽略，累计传输统计并打印内容预览。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 19:52:10</since>
    private static async Task HandleClientAsync(TcpClient client, byte[] keyBytes)
    {
        using (client)
        using (NetworkStream stream = client.GetStream())
        {
            try
            {
                Dictionary<uint, ProtocolFrame> pieces = [];
                PayloadType type = PayloadType.Text;
                int expected = -1;
                bool finished = false;
                bool offerOnly = false;
                while (!finished)
                {
                    ProtocolFrame frame = await ProtocolFrame.ReadFromAsync(stream, keyBytes).ConfigureAwait(false);
                    if (frame.Type == PayloadType.Heartbeat)
                    {
                        HeartbeatPayload hb = HeartbeatPayload.FromBytes(frame.Payload);
                        string ip = client.Client.RemoteEndPoint?.ToString()?.Split(':')[0] ?? "unknown";
                        SenderRegistry.Touch(hb, ip);
                        await SendAck(stream, keyBytes, frame.Sequence, 0).ConfigureAwait(false);
                        continue;
                    }
                    if (frame.Type == PayloadType.End)
                    {
                        expected = (int)frame.Sequence;
                        finished = true;
                        await SendAck(stream, keyBytes, uint.MaxValue, 0).ConfigureAwait(false);
                        break;
                    }
                    // 互联升级请求：委托 PeerUpdateService 在同一连接上推送当前版本安装包，
                    // 之后本连接专用于升级传输，不再走剪贴板重组逻辑。
                    if (frame.Type == PayloadType.PeerUpdateRequest)
                    {
                        await PeerUpdateService.ServeRequestAsync(stream, keyBytes, frame).ConfigureAwait(false);
                        return;
                    }
                    // 文件拉取请求：委托 FileTransferService 在同一连接上流式推送标记对应的文件。
                    if (frame.Type == PayloadType.FilePullRequest)
                    {
                        await FileTransferService.ServePullRequestAsync(stream, keyBytes, frame,
                            FileTransferService.GetKnownPaths).ConfigureAwait(false);
                        return;
                    }
                    // 文件标记：轻量登记到单一槽，不动剪贴板；发送端与接收端为同一进程，
                    // 标记帧经此连接送达后等待接收端增强粘贴键触发拉取。
                    if (frame.Type == PayloadType.FileOffer)
                    {
                        try
                        {
                            FileOfferPayload offer = JsonSerializer.Deserialize<FileOfferPayload>(frame.Payload)
                                ?? throw new InvalidDataException("文件标记解析为空");
                            FileTransferService.AcceptOffer(offer);
                            offerOnly = true;
                            await SendAck(stream, keyBytes, frame.Sequence, 0).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[receiver-host] 文件标记解析失败：{ex.Message}");
                            await SendAck(stream, keyBytes, frame.Sequence, 2).ConfigureAwait(false);
                        }
                        continue;
                    }
                    if (frame.Type != PayloadType.Text && frame.Type != PayloadType.Image)
                    {
                        Console.Error.WriteLine($"[receiver-host] 暂不支持的类型 {(byte)frame.Type}，丢弃");
                        await SendAck(stream, keyBytes, frame.Sequence, 2).ConfigureAwait(false);
                        continue;
                    }
                    pieces[frame.Sequence] = frame;
                    type = frame.Type;
                    await SendAck(stream, keyBytes, frame.Sequence, 0).ConfigureAwait(false);
                }
                // 文件标记是轻量单帧，其后 End 帧只用于结束连接，不走剪贴板重组，
                // 否则会把刚登记的标记当成空文本写回并清掉。
                if (!offerOnly && Fragmenter.IsComplete(pieces, expected, type))
                {
                    byte[] combined = Fragmenter.Combine(pieces, expected);
                    TransferStats.RecordReceive(combined.Length);
                    // 新文本/图片内容到达：清除文件标记，增强粘贴不再拉旧文件。
                    FileTransferService.ClearOffer();
                    if (type == PayloadType.Image)
                    {
                        ClipboardNative.SetImage(combined);
                        Console.WriteLine($"[receiver-host] 已写入图片剪贴板并回读校验通过，{combined.Length} 字节");
                        TransferLog.Receive($"写入图片剪贴板成功，{combined.Length} 字节");
                    }
                    else
                    {
                        string text = Encoding.UTF8.GetString(combined);
                        ClipboardNative.SetText(text);
                        string preview = text.Length <= 40
                            ? text.Replace("\r", "\\r").Replace("\n", "\\n")
                            : text[..40].Replace("\r", "\\r").Replace("\n", "\\n") + "…";
                        Console.WriteLine($"[receiver-host] 已写入剪贴板并回读校验通过，字符数 {text.Length}，内容 \"{preview}\"");
                        TransferLog.Receive($"写入剪贴板成功，字符数 {text.Length}，字节数 {combined.Length}，内容 \"{preview}\"");
                    }
                }
            }
            catch (EndOfStreamException ex) when (ex.Message.Contains("实际读到 0 字节", StringComparison.Ordinal))
            {
                // 端口探测/健康检查产生的空连接：对端握手后未发数据即关闭，属正常噪声，静默忽略避免刷屏。
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[receiver-host] 连接处理失败：{ex.Message}");
                TransferLog.Receive($"连接处理失败：{ex.Message}");
            }
        }
    }

    /// <summary>发送 ACK。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:55:14</since>
    private static async Task SendAck(NetworkStream stream, byte[] key, uint seq, byte status)
    {
        byte[] bytes = new AckFrame { Sequence = seq, Status = status }.Serialize(key);
        await stream.WriteAsync(bytes).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>释放资源。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:55:16</since>
    public void Dispose() => Stop();
}
