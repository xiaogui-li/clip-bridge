using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ClipBridge.Platform;
using ClipBridge.Protocol;

namespace ClipBridge.Roles;

/// <summary>
/// 接收端角色：常驻监听 TCP 端口，逐片校验并回 ACK，全部到齐后写入剪贴板。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 09:59:22</since>
public static class ReceiverRole
{
    /// <summary>
    /// 启动接收端监听，阻塞直到进程退出。
    /// </summary>
    /// <param name="port">监听端口。</param>
    /// <param name="key">共享密钥字符串。</param>
    /// <param name="outDir">文件落地目录（阶段2 使用）。</param>
    /// <param name="apiPort">状态 API 端口，0 表示不启动。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 10:46:30</since>
    public static void Run(int port, string key, string outDir, int apiPort = 47832)
    {
        ArgumentNullException.ThrowIfNull(key);
        byte[] keyBytes = Encoding.UTF8.GetBytes(key);
        TcpListener listener = new(IPAddress.Any, port);
        string webRoot = Path.Combine(AppContext.BaseDirectory, "dist");
        using StatusApi? api = apiPort > 0 ? new StatusApi(apiPort, webRoot) : null;
        try
        {
            listener.Start();
            api?.Start();
            Console.WriteLine($"[receiver] 已监听 0.0.0.0:{port}，输出目录 {outDir}");
            while (true)
            {
                TcpClient client = listener.AcceptTcpClient();
                _ = Task.Run(() => HandleClientAsync(client, keyBytes));
            }
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine($"[receiver] 监听失败：{ex.Message}");
            throw;
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// 处理单个连接：收帧、校验、回 ACK、重组、写剪贴板并回读校验，累计接收统计并输出内容预览。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:28:38</since>
    private static async Task HandleClientAsync(TcpClient client, byte[] keyBytes)
    {
        using (client)
        using (NetworkStream stream = client.GetStream())
        {
            try
            {
                Dictionary<uint, ProtocolFrame> pieces = [];
                PayloadType currentType = PayloadType.Text;
                int expectedCount = -1;
                bool finished = false;
                bool offerOnly = false;

                while (!finished)
                {
                    ProtocolFrame frame = await ProtocolFrame.ReadFromAsync(stream, keyBytes).ConfigureAwait(false);
                    if (frame.Type == PayloadType.End)
                    {
                        expectedCount = (int)frame.Sequence;
                        finished = true;
                        await SendAckAsync(stream, keyBytes, uint.MaxValue, 0).ConfigureAwait(false);
                        break;
                    }

                    if (frame.Type == PayloadType.Heartbeat)
                    {
                        try
                        {
                            HeartbeatPayload hb = HeartbeatPayload.FromBytes(frame.Payload);
                            string remoteIp = client.Client.RemoteEndPoint?.ToString()?.Split(':')[0] ?? "unknown";
                            SenderRegistry.Touch(hb, remoteIp);
                            await SendAckAsync(stream, keyBytes, frame.Sequence, 0).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[receiver] 心跳解析失败：{ex.Message}");
                            await SendAckAsync(stream, keyBytes, frame.Sequence, 1).ConfigureAwait(false);
                        }
                        continue;
                    }

                    if (frame.Type == PayloadType.PeerUpdateRequest)
                    {
                        await PeerUpdateService.ServeRequestAsync(stream, keyBytes, frame).ConfigureAwait(false);
                        return;
                    }
                    if (frame.Type == PayloadType.FilePullRequest)
                    {
                        await FileTransferService.ServePullRequestAsync(stream, keyBytes, frame,
                            FileTransferService.GetKnownPaths).ConfigureAwait(false);
                        return;
                    }
                    if (frame.Type == PayloadType.FileOffer)
                    {
                        try
                        {
                            FileOfferPayload offer = JsonSerializer.Deserialize<FileOfferPayload>(frame.Payload)
                                ?? throw new InvalidDataException("文件标记解析为空");
                            FileTransferService.AcceptOffer(offer);
                            offerOnly = true;
                            await SendAckAsync(stream, keyBytes, frame.Sequence, 0).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[receiver] 文件标记解析失败：{ex.Message}");
                            await SendAckAsync(stream, keyBytes, frame.Sequence, 2).ConfigureAwait(false);
                        }
                        continue;
                    }
                    if (frame.Type != PayloadType.Text && frame.Type != PayloadType.Image)
                    {
                        Console.Error.WriteLine($"[receiver] 暂不支持的类型 {(byte)frame.Type}，丢弃");
                        await SendAckAsync(stream, keyBytes, frame.Sequence, 2).ConfigureAwait(false);
                        continue;
                    }

                    currentType = frame.Type;
                    pieces[frame.Sequence] = frame;
                    Console.WriteLine($"[receiver] 收到分片 seq={frame.Sequence} len={frame.Payload.Length} type={frame.Type}");
                    await SendAckAsync(stream, keyBytes, frame.Sequence, 0).ConfigureAwait(false);
                }

                if (offerOnly) return;
                if (!Fragmenter.IsComplete(pieces, expectedCount, currentType))
                {
                    Console.Error.WriteLine($"[receiver] 分片不完整：期望 {expectedCount} 片，实收 {pieces.Count} 片，拒绝写入");
                    return;
                }

                byte[] combined = Fragmenter.Combine(pieces, expectedCount);
                TransferStats.RecordReceive(combined.Length);
                FileTransferService.ClearOffer();
                if (currentType == PayloadType.Image)
                {
                    ClipboardNative.SetImage(combined);
                    Console.WriteLine($"[receiver] 已写入图片剪贴板并回读校验通过，{combined.Length} 字节");
                    TransferLog.Receive($"写入图片剪贴板成功，{combined.Length} 字节");
                }
                else
                {
                    string text = Encoding.UTF8.GetString(combined);
                    ClipboardNative.SetText(text);
                    string preview = text.Length <= 40
                        ? text.Replace("\r", "\\r").Replace("\n", "\\n")
                        : text[..40].Replace("\r", "\\r").Replace("\n", "\\n") + "…";
                    Console.WriteLine($"[receiver] 已写入剪贴板并回读校验通过，字符数 {text.Length}，内容 \"{preview}\"");
                    TransferLog.Receive($"写入剪贴板成功，字符数 {text.Length}，字节数 {combined.Length}，内容 \"{preview}\"");
                }
            }
            catch (InvalidDataException ex)
            {
                Console.Error.WriteLine($"[receiver] 校验失败：{ex.Message}");
                TransferLog.Receive($"校验失败：{ex.Message}");
            }
            catch (EndOfStreamException ex)
            {
                Console.Error.WriteLine($"[receiver] 连接中断：{ex.Message}");
                TransferLog.Receive($"连接中断：{ex.Message}");
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"[receiver] IO 错误：{ex.Message}");
                TransferLog.Receive($"IO 错误：{ex.Message}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[receiver] 未处理异常：{ex}");
                TransferLog.Receive($"未处理异常：{ex.Message}");
            }
        }
    }

    /// <summary>发送一个 ACK 帧。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:28</since>
    private static async Task SendAckAsync(NetworkStream stream, byte[] keyBytes, uint seq, byte status)
    {
        byte[] ack = new AckFrame { Sequence = seq, Status = status }.Serialize(keyBytes);
        await stream.WriteAsync(ack).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }
}
