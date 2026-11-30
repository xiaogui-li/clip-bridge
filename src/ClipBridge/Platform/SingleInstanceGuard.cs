namespace ClipBridge.Platform;

/// <summary>
/// UI 单实例守卫：用命名互斥体保证同一用户会话只运行一个界面进程；
/// 后启动的进程检测到已有实例后，通过回环状态 API 请求唤出已有窗口并自行退出。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:21:10</since>
public sealed class SingleInstanceGuard : IDisposable
{
    /// <summary>
    /// 互斥体名称；Local 前缀限定在当前用户会话。默认全局单实例；
    /// 设置 CLIPBRIDGE_INSTANCE_TAG 时追加后缀，允许同机并行多个隔离实例（联调/测试用）。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:12</since>
    private static string MutexName =>
        @"Local\ClipBridge_UI_SingleInstance"
        + (Environment.GetEnvironmentVariable("CLIPBRIDGE_INSTANCE_TAG") is { Length: > 0 } tag
            ? "_" + tag
            : string.Empty);

    /// <summary>当前进程持有的互斥体；未取得所有权时为 null。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:14</since>
    private Mutex? _mutex;

    /// <summary>当前进程是否为唯一实例。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:16</since>
    public bool Acquired { get; }

    /// <summary>
    /// 尝试取得单实例所有权；命中被遗弃的互斥体时视为取得，避免残留句柄阻止启动。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:18</since>
    public SingleInstanceGuard()
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(false, MutexName, out _);
        }
        catch (UnauthorizedAccessException)
        {
            // 同名对象被其他安全描述符占用时放行，避免界面完全无法启动。
            Acquired = true;
            return;
        }

        bool acquired;
        try
        {
            acquired = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (acquired)
        {
            _mutex = mutex;
            Acquired = true;
        }
        else
        {
            mutex.Dispose();
            Acquired = false;
        }
    }

    /// <summary>
    /// 请求已有实例唤出窗口：依次尝试传入的 API 端口和默认端口，任一成功即返回 true。
    /// </summary>
    /// <param name="ports">候选回环 API 端口。</param>
    /// <returns>是否收到已有实例的成功应答。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:20</since>
    public static bool NotifyExisting(params int[] ports)
    {
        using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(2) };
        foreach (int port in ports.Distinct())
        {
            try
            {
                HttpResponseMessage response = client
                    .PostAsync($"http://127.0.0.1:{port}/api/app/show", null)
                    .GetAwaiter().GetResult();
                if (response.IsSuccessStatusCode)
                    return true;
            }
            catch
            {
                // 端口未监听或已有实例正在退出，继续尝试下一个候选端口。
            }
        }
        return false;
    }

    /// <summary>释放单实例所有权，供进程正常退出时使用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:22</since>
    public void Dispose()
    {
        Mutex? mutex = Interlocked.Exchange(ref _mutex, null);
        mutex?.Dispose();
    }
}
