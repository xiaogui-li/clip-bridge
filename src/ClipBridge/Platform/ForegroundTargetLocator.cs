using System.Runtime.InteropServices;
using System.Text;

namespace ClipBridge.Platform;

/// <summary>
/// 前台窗口目标目录解析：增强粘贴键按下时，判断当前前台是资源管理器窗口还是桌面，
/// 解析出文件应落地的位置。资源管理器通过 Shell.Application COM 取当前文件夹路径，
/// 桌面返回用户桌面目录；其他应用返回 null，调用方据此退化为普通 Ctrl+V。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-12-01 02:01:00</since>
public static class ForegroundTargetLocator
{
    private const string CabinetWClass = "CabinetWClass"; // 资源管理器窗口类
    private const string ProbeClass = "Progman";          // 桌面窗口类
    private const string WorkerClass = "WorkerW";         // 桌面工作层窗口类

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    /// <summary>
    /// 解析前台窗口对应的落地目录。仅资源管理器与桌面可解析，其余返回 null。
    /// </summary>
    /// <returns>目标目录绝对路径；非文件位置返回 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:01:02</since>
    public static string? Resolve()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        StringBuilder sb = new(256);
        GetClassName(hwnd, sb, sb.Capacity);
        string className = sb.ToString();
        if (string.Equals(className, CabinetWClass, StringComparison.Ordinal))
            return ResolveExplorerFolder(hwnd);
        if (string.Equals(className, ProbeClass, StringComparison.Ordinal)
            || string.Equals(className, WorkerClass, StringComparison.Ordinal))
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
        return null;
    }

    /// <summary>
    /// 通过 Shell.Application COM 枚举已打开窗口，按 HWND 匹配取出当前文件夹路径。
    /// COM 枚举必须在 STA 线程执行；本方法由增强粘贴宿主在 STA 线程调用。
    /// </summary>
    /// <param name="hwnd">前台资源管理器窗口句柄。</param>
    /// <returns>当前文件夹路径；解析失败返回 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 02:01:04</since>
    private static string? ResolveExplorerFolder(IntPtr hwnd)
    {
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            object shell = Activator.CreateInstance(shellType)!;
            object windows = shellType.InvokeMember("Windows",
                System.Reflection.BindingFlags.GetProperty, null, shell, null)!;
            int count = Convert.ToInt32(windows.GetType().InvokeMember("Count",
                System.Reflection.BindingFlags.GetProperty, null, windows, null));
            for (int i = 0; i < count; i++)
            {
                object window = windows.GetType().InvokeMember("Item",
                    System.Reflection.BindingFlags.InvokeMethod, null, windows, [i])!;
                int handle = Convert.ToInt32(window.GetType().InvokeMember("HWND",
                    System.Reflection.BindingFlags.GetProperty, null, window, null));
                if (handle != hwnd.ToInt32()) continue;
                object document = window.GetType().InvokeMember("Document",
                    System.Reflection.BindingFlags.GetProperty, null, window, null)!;
                object folder = document.GetType().InvokeMember("Folder",
                    System.Reflection.BindingFlags.GetProperty, null, document, null)!;
                object self = folder.GetType().InvokeMember("Self",
                    System.Reflection.BindingFlags.GetProperty, null, folder, null)!;
                string? path = self.GetType().InvokeMember("Path",
                    System.Reflection.BindingFlags.GetProperty, null, self, null) as string;
                return string.IsNullOrWhiteSpace(path) ? null : path;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[paste] 解析资源管理器路径失败：{ex.Message}");
        }
        return null;
    }
}
