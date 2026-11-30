using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// Win32 剪贴板封装：直接调用 user32/kernel32，避开 WinForms 剪贴板的线程约束。
/// 所有写入统一调度到专用 STA 线程执行并回读校验，修复后台线程池写入后日志报成功
/// 但本机剪贴板未实际更新的问题；图片写入复用同一 STA 线程的 OLE 剪贴板。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 12:19:23</since>
public static class ClipboardNative
{
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("ole32.dll")]
    private static extern int OleInitialize(IntPtr pvReserved);

    [DllImport("ole32.dll")]
    private static extern void OleUninitialize();

    /// <summary>剪贴板写入任务基类，供文本与图片共用同一串行队列。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:50</since>
    private abstract record ClipboardWork;

    /// <summary>文本写入任务：携带文本与回读结果完成源。</summary>
    /// <param name="Text">待写文本。</param>
    /// <param name="Completion">回读文本完成源。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:52</since>
    private sealed record TextWork(string Text, TaskCompletionSource<string> Completion) : ClipboardWork;

    /// <summary>图片写入任务：携带 PNG 字节与校验结果完成源。</summary>
    /// <param name="Png">PNG 字节。</param>
    /// <param name="Completion">校验结果完成源。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:54</since>
    private sealed record ImageWork(byte[] Png, TaskCompletionSource<bool> Completion) : ClipboardWork;

    /// <summary>文件列表读取任务：在 STA 线程读取 CF_HDROP 并返回路径数组。</summary>
    /// <param name="Completion">读取结果完成源。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:00:00</since>
    private sealed record FileListReadWork(TaskCompletionSource<string[]> Completion) : ClipboardWork;

    /// <summary>写入任务队列，由后台线程投递、STA 线程消费。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:33</since>
    private static readonly BlockingCollection<ClipboardWork> WorkQueue = new();

    /// <summary>专用 STA 线程：剪贴板写入在其上执行，保证 COM/OLE 初始化与线程模型一致。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:35</since>
    private static readonly Thread StaThread = new(StaLoop)
    {
        IsBackground = true,
        Name = "clipboard-sta"
    };

    /// <summary>初始化 STA 剪贴板线程。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:37</since>
    static ClipboardNative()
    {
        StaThread.SetApartmentState(ApartmentState.STA);
        StaThread.Start();
    }

    /// <summary>读取剪贴板 Unicode 文本，失败显式抛异常。</summary>
    /// <returns>剪贴板文本；为空时返回空串。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:16</since>
    public static string GetText() => ReadClipboard();

    /// <summary>
    /// 在 STA 线程读取剪贴板文件拖放列表（CF_HDROP）。复制文件/文件夹时 Windows 放入的是
    /// 文件列表而非文本，必须走 OLE 剪贴板接口读取；无文件列表时返回空数组。
    /// </summary>
    /// <returns>绝对路径数组；剪贴板不含文件列表时为空数组。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:00:02</since>
    public static string[] GetFileDropList()
    {
        TaskCompletionSource<string[]> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorkQueue.Add(new FileListReadWork(completion));
        return completion.Task.GetAwaiter().GetResult();
    }

    /// <summary>
    /// 把文本写入剪贴板：调度到 STA 线程，重试并在写入后回读校验，
    /// 回读不一致时抛异常，杜绝"日志成功但剪贴板未变"的假阳性。
    /// </summary>
    /// <param name="text">待写入文本。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:39</since>
    public static void SetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        TaskCompletionSource<string> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorkQueue.Add(new TextWork(text, completion));
        string actual = completion.Task.GetAwaiter().GetResult();
        if (!string.Equals(actual, text, StringComparison.Ordinal))
            throw new InvalidOperationException($"剪贴板回读校验失败：期望 {text.Length} 字符，实际 {actual.Length} 字符");
    }

    /// <summary>
    /// 把 PNG 图片写入剪贴板：调度到 STA 线程用 OLE 剪贴板写入，
    /// 写入后回读图片并按尺寸比对，校验失败抛异常。
    /// </summary>
    /// <param name="png">PNG 编码的图片字节。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:56</since>
    public static void SetImage(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (png.Length == 0)
            throw new ArgumentException("图片字节为空", nameof(png));
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorkQueue.Add(new ImageWork(png, completion));
        if (!completion.Task.GetAwaiter().GetResult())
            throw new InvalidOperationException("剪贴板图片回读校验失败");
    }

    /// <summary>STA 线程消费队列，按任务类型分发写入与校验，再把结果交还调用方。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:58</since>
    private static void StaLoop()
    {
        int hr = OleInitialize(IntPtr.Zero);
        try
        {
            foreach (ClipboardWork work in WorkQueue.GetConsumingEnumerable())
            {
                switch (work)
                {
                    case TextWork text:
                        try
                        {
                            text.Completion.SetResult(WriteAndVerify(text.Text));
                        }
                        catch (Exception ex)
                        {
                            text.Completion.SetException(ex);
                        }
                        break;
                    case ImageWork image:
                        try
                        {
                            image.Completion.SetResult(WriteAndVerifyImage(image.Png));
                        }
                        catch (Exception ex)
                        {
                            image.Completion.SetException(ex);
                        }
                        break;
                    case FileListReadWork fileList:
                        try
                        {
                            fileList.Completion.SetResult(ReadFileDropList());
                        }
                        catch (Exception ex)
                        {
                            fileList.Completion.SetException(ex);
                        }
                        break;
                }
            }
        }
        finally
        {
            if (hr == 0 || hr == 1)
                OleUninitialize();
        }
    }

    /// <summary>写入图片并回读校验，失败或尺寸不一致时退避重试三次。</summary>
    /// <param name="png">PNG 字节。</param>
    /// <returns>回读尺寸是否一致。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:35:00</since>
    private static bool WriteAndVerifyImage(byte[] png)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using MemoryStream stream = new(png);
                using Bitmap bitmap = new(stream);
                Clipboard.SetImage(bitmap);
                using Image? back = Clipboard.GetImage();
                if (back is not null && back.Width == bitmap.Width && back.Height == bitmap.Height)
                    return true;
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException)
            {
                Console.Error.WriteLine($"[clipboard] 图片写入失败（第 {attempt} 次）：{ex.Message}");
            }
            if (attempt < 3)
                Thread.Sleep(100 * attempt);
        }
        return false;
    }

    /// <summary>写入并回读校验，失败或不一致时退避重试三次。</summary>
    /// <param name="text">待写入文本。</param>
    /// <returns>最后一次回读得到的文本。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:43</since>
    private static string WriteAndVerify(string text)
    {
        string actual = string.Empty;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            WriteClipboard(text);
            actual = ReadClipboard();
            if (string.Equals(actual, text, StringComparison.Ordinal))
                return actual;
            if (attempt < 3)
                Thread.Sleep(100 * attempt);
        }
        return actual;
    }

    /// <summary>执行一次原始 Win32 剪贴板写入。</summary>
    /// <param name="text">待写入文本。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:45</since>
    private static void WriteClipboard(string text)
    {
        OpenWithRetry();
        try
        {
            if (!EmptyClipboard())
                throw new InvalidOperationException("EmptyClipboard 失败：" + Marshal.GetLastWin32Error());

            byte[] bytes = Encoding.Unicode.GetBytes(text + '\0');
            IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
            if (hMem == IntPtr.Zero)
                throw new InvalidOperationException("GlobalAlloc 失败：" + Marshal.GetLastWin32Error());
            IntPtr ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
                throw new InvalidOperationException("GlobalLock 失败：" + Marshal.GetLastWin32Error());
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            GlobalUnlock(hMem);

            if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
                throw new InvalidOperationException("SetClipboardData 失败：" + Marshal.GetLastWin32Error());
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>读取剪贴板 Unicode 文本的原始实现。</summary>
    /// <returns>剪贴板文本；为空时返回空串。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 12:19:47</since>
    private static string ReadClipboard()
    {
        OpenWithRetry();
        try
        {
            IntPtr hMem = GetClipboardData(CF_UNICODETEXT);
            if (hMem == IntPtr.Zero)
                return string.Empty;
            IntPtr ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
                throw new InvalidOperationException("GlobalLock 失败：" + Marshal.GetLastWin32Error());
            try
            {
                return Marshal.PtrToStringUni(ptr) ?? string.Empty;
            }
            finally
            {
                GlobalUnlock(hMem);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// 通过 OLE 剪贴板读取 CF_HDROP 文件列表，返回绝对路径数组；剪贴板不含文件列表时返回空数组。
    /// 必须在 STA 线程（StaLoop）中执行。
    /// </summary>
    /// <returns>绝对路径数组。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:00:04</since>
    private static string[] ReadFileDropList()
    {
        try
        {
            return Clipboard.ContainsFileDropList()
                ? Clipboard.GetFileDropList().Cast<string>().ToArray()
                : [];
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine($"[clipboard] 读取文件列表失败：{ex.Message}");
            return [];
        }
    }

    /// <summary>OpenClipboard 三次退避重试，仍失败则显式抛异常。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 09:59:20</since>
    private static void OpenWithRetry()
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
                return;
            if (attempt == 3)
                throw new InvalidOperationException($"OpenClipboard 连续 3 次失败，最后错误码 {Marshal.GetLastWin32Error()}");
            Thread.Sleep(50 * attempt);
        }
    }
}
