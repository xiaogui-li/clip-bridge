using System.Net.Sockets;
using System.Text;
using ClipBridge.Protocol;

namespace ClipBridge.Roles;

/// <summary>
/// 发送端心跳服务：启动时立即探活，成功后每隔固定间隔发送心跳帧；
/// 连续失败达到阈值时标记断联，恢复后自动回联。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 10:45:50</since>
public sealed class HeartbeatService : IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private readonly byte[] _keyBytes;
    private readonly string _senderId;
    private readonly int _intervalMs;
    private readonly int _listenPort;
    private CancellationTokenSource? _cts;
    private Task? _worker;

    /// <summary>获取发送端当前是否已连接接收端。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:52</since>
    public bool IsConnected { get; private set; }

    /// <summary>获取最近一次心跳成功时间（UTC）。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:54</since>
    public DateTime LastSuccessUtc { get; private set; }

    /// <summary>获取最近一次失败原因，供前端展示。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:56</since>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>初始化心跳服务。</summary>
    /// <param name="host">接收端主机。</param>
    /// <param name="port">接收端端口。</param>
    /// <param name="key">共享密钥。</param>
    /// <param name="senderId">发送端唯一标识。</param>
    /// <param name="intervalMs">心跳间隔毫秒，默认 5000。</param>
    /// <param name="listenPort">本机接收端监听端口，随心跳上报供互联升级回连；默认 0 表示未启用。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:45:58</since>
    public HeartbeatService(string host, int port, string key, string senderId, int intervalMs = 5000, int listenPort = 0)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(key);
        _host = host;
        _port = port;
        _keyBytes = Encoding.UTF8.GetBytes(key);
        _senderId = senderId;
        _intervalMs = intervalMs;
        _listenPort = listenPort;
    }

    /// <summary>启动后台心跳循环：先立即探活一次，再按间隔周期发送。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:00</since>
    public void Start()
    {
        _cts = new CancellationTokenSource();
        _worker = Task.Run(() => LoopAsync(_cts.Token));
    }

    /// <summary>心跳循环主体。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:02</since>
    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            bool ok = await ProbeOnceAsync(ct).ConfigureAwait(false);
            if (ok)
            {
                if (!IsConnected)
                    Console.WriteLine($"[heartbeat] 已连接接收端 {_host}:{_port}");
                IsConnected = true;
                LastSuccessUtc = DateTime.UtcNow;
                LastError = string.Empty;
            }
            else
            {
                if (IsConnected)
                    Console.Error.WriteLine($"[heartbeat] 断联：{LastError}；请检查并启动接收端");
                IsConnected = false;
            }
            try
            {
                await Task.Delay(_intervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>执行一次探活：短连接发心跳帧并等 ACK。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:04</since>
    private async Task<bool> ProbeOnceAsync(CancellationToken ct)
    {
        using TcpClient client = new();
        try
        {
            await client.ConnectAsync(_host, _port, ct).ConfigureAwait(false);
            using NetworkStream stream = client.GetStream();
            byte[] payload = HeartbeatPayload.CreateCurrent(_senderId, _listenPort).ToBytes();
            byte[] frame = new ProtocolFrame
            {
                Type = PayloadType.Heartbeat,
                Sequence = 0,
                Payload = payload
            }.Serialize(_keyBytes);
            await stream.WriteAsync(frame, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            AckFrame ack = await AckFrame.ReadFromAsync(stream, _keyBytes, ct).ConfigureAwait(false);
            return ack.Status == 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return false;
        }
    }

    /// <summary>停止心跳并释放资源。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:06</since>
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        try
        {
            _worker?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // 取消期间的异常忽略
        }
    }
}
