using System.Windows.Forms;
using ClipBridge.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ClipBridge.Roles;

/// <summary>
/// UI 角色：WebView2 宿主窗口，加载本机状态 API 页面。
/// 与接收端同机运行，界面只做在本机侧；云桌面侧保持零界面。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:05:17</since>
public static class UiRole
{
    /// <summary>持有 UI 线程的窗口引用，供其他线程切回 STA 弹对话框。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:50:19</since>
    private static volatile Form? _uiForm;

    /// <summary>持有自绘窗口引用，供关闭决策与托盘恢复使用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:20</since>
    private static CustomWindow? _window;

    /// <summary>持有 WebView2 引用，供关闭确认弹窗调用前端脚本。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:22</since>
    private static WebView2? _webView;

    /// <summary>持有界面状态存储，供关闭行为决策读取配置。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:24</since>
    private static UiStateStore? _stateStore;

    /// <summary>系统托盘图标，收起托盘后提供恢复与退出入口。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:26</since>
    private static NotifyIcon? _trayIcon;

    /// <summary>标记 UI 窗口已进入消息循环。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:50:21</since>
    private static readonly ManualResetEventSlim _formReady = new(false);

    /// <summary>
    /// 在 UI STA 线程上弹出 Windows 文件夹选择框，供设置页挑选存储目录。
    /// 对话框必须依附 UI 线程，不能在 HttpListener 的线程池回调里直接创建。
    /// </summary>
    /// <param name="initialPath">对话框初始目录，不存在时由系统选默认位置。</param>
    /// <returns>用户选中的目录；取消或窗口未就绪时返回 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 14:50:13</since>
    public static string? BrowseFolder(string initialPath)
    {
        if (!_formReady.Wait(TimeSpan.FromSeconds(10)))
            return null;
        Form? form = _uiForm;
        if (form is null || form.IsDisposed)
            return null;

        string? selected = null;
        form.Invoke(() =>
        {
            using FolderBrowserDialog dialog = new()
            {
                Description = "选择配置存储目录",
                ShowNewFolderButton = true
            };
            if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
                dialog.SelectedPath = initialPath;
            if (dialog.ShowDialog(form) == DialogResult.OK)
                selected = dialog.SelectedPath;
        });
        return selected;
    }

    /// <summary>
    /// 在显式 STA 线程上启动 WebView2 窗口，阻塞到窗口关闭。
    /// WebView2 的 COM 初始化要求 STA；即使入口线程模式异常也能正常工作。
    /// </summary>
    /// <param name="url">要加载的回环地址。</param>
    /// <param name="width">无历史几何时的默认宽度。</param>
    /// <param name="height">无历史几何时的默认高度。</param>
    /// <param name="stateStore">界面状态存储，可为 null。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:18</since>
    public static void Run(string url, int width = 1080, int height = 720, UiStateStore? stateStore = null)
    {
        Exception? failure = null;
        Thread uiThread = new(() =>
        {
            try
            {
                RunOnStaThread(url, width, height, stateStore);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.IsBackground = false;
        uiThread.Start();
        uiThread.Join();
        if (failure is not null)
        {
            throw failure;
        }
    }

    /// <summary>
    /// 从嵌入资源加载窗口图标，与 exe 文件图标保持一致；拆包发布时无需依赖外部 ico 文件。
    /// </summary>
    /// <returns>窗口图标；加载失败时返回 null，窗口使用系统默认图标。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:43:49</since>
    private static Icon? LoadWindowIcon()
    {
        using Stream? stream = typeof(UiRole).Assembly.GetManifestResourceStream("ClipBridge.clipbridge.ico");
        return stream is null ? null : new Icon(stream);
    }

    /// <summary>
    /// 在 STA 线程内部创建 WinForms 窗口、WebView2 控件与系统托盘图标并进入消息循环。
    /// </summary>
    /// <param name="url">要加载的回环地址。</param>
    /// <param name="width">无历史几何时的默认宽度。</param>
    /// <param name="height">无历史几何时的默认高度。</param>
    /// <param name="stateStore">界面状态存储，可为 null。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:21:02</since>
    private static void RunOnStaThread(string url, int width, int height, UiStateStore? stateStore)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        _stateStore = stateStore;
        UiState saved = stateStore?.Load() ?? new UiState();
        bool hasGeometry = saved.X != int.MinValue && saved.Y != int.MinValue;
        WindowSnapshot snapshot = new(
            saved.X, saved.Y,
            hasGeometry ? saved.Width : width,
            hasGeometry ? saved.Height : height,
            saved.Maximized);
        Icon? loadedIcon = LoadWindowIcon();
        Icon icon = loadedIcon ?? SystemIcons.Application;
        using CustomWindow form = new("clipbridge.", icon, snapshot,
            state => stateStore?.ApplyWindow(state), OnCloseRequested);
        WebView2 webView = new()
        {
            DefaultBackgroundColor = Color.FromArgb(15, 23, 42)
        };
        form.SetContent(webView);
        _window = form;
        _webView = webView;

        using NotifyIcon tray = new()
        {
            Icon = icon,
            Text = "ClipBridge · 跨机剪贴板桥",
            // 启动即注册到托盘并全程保持可见，退出应用时才由 ExitApplication 隐藏。
            Visible = true
        };
        ContextMenuStrip trayMenu = new();
        trayMenu.Items.Add("显示窗口", null, (_, _) => ShowFromTray());
        trayMenu.Items.Add("退出应用", null, (_, _) => ExitApplication());
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (_, _) => ShowFromTray();
        _trayIcon = tray;

        form.Load += async (_, _) =>
        {
            try
            {
                await webView.EnsureCoreWebView2Async();
                // 禁用 Ctrl（含 Ctrl+Shift）+鼠标滚轮缩放页面，避免误操作改变界面布局。
                webView.CoreWebView2.Settings.IsZoomControlEnabled = false;
                webView.CoreWebView2.Navigate(url);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"WebView2 初始化失败（{ex.GetType().Name}）：{ex.Message}",
                    "ClipBridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        _uiForm = form;
        form.FormClosed += (_, _) =>
        {
            _uiForm = null;
            _window = null;
            _webView = null;
            tray.Visible = false;
        };
        _formReady.Set();
        Application.Run(form);
    }

    /// <summary>
    /// 关闭请求入口：按持久化的关闭行为决定弹窗询问、直接退出或收起托盘。
    /// 询问模式通过前端弹窗完成，用户在前端选择后调用对应 API。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:42</since>
    private static void OnCloseRequested()
    {
        int behavior = _stateStore?.Load().CloseBehavior ?? CloseBehaviors.Ask;
        if (behavior == CloseBehaviors.Exit)
        {
            ExitApplication();
            return;
        }
        if (behavior == CloseBehaviors.Tray)
        {
            MinimizeToTray();
            return;
        }
        InvokeOnUi(() =>
        {
            if (_webView is not null && _webView.CoreWebView2 is not null)
                _ = _webView.ExecuteScriptAsync(
                    "window.__clipbridgeClosePrompt && window.__clipbridgeClosePrompt();");
            else
                ExitApplication();
        });
    }

    /// <summary>把委托切回 UI 线程执行；窗口未就绪时直接执行。</summary>
    /// <param name="action">要在 UI 线程执行的动作。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:46</since>
    private static void InvokeOnUi(Action action)
    {
        Form? form = _uiForm;
        if (form is null || form.IsDisposed)
        {
            action();
            return;
        }
        if (form.InvokeRequired)
            form.Invoke(action);
        else
            action();
    }

    /// <summary>真正退出应用：放行关闭、隐藏托盘并关闭主窗口。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:50</since>
    public static void ExitApplication()
    {
        InvokeOnUi(() =>
        {
            if (_trayIcon is not null)
                _trayIcon.Visible = false;
            if (_window is not null && !_window.IsDisposed)
            {
                _window.AllowClose();
                _window.Close();
            }
            else
            {
                Application.ExitThread();
            }
        });
    }

    /// <summary>把窗口收起到系统托盘，后台服务继续运行。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:54</since>
    public static void MinimizeToTray()
    {
        InvokeOnUi(() =>
        {
            if (_window is null || _window.IsDisposed)
                return;
            _window.Hide();
            if (_trayIcon is not null)
                _trayIcon.Visible = true;
        });
    }

    /// <summary>
    /// 从系统托盘恢复窗口到正常状态并激活，供托盘菜单、双击图标及单实例唤醒共用。
    /// 延迟 500ms 唤出，让文件资源管理器等前台窗口的前台锁自然过期后再显示，
    /// 避免窗口被压在下面；托盘图标全程可见，只在真正退出应用时隐藏。
    /// </summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:34:02</since>
    public static void ShowFromTray()
    {
        _ = ShowFromTrayDelayedAsync();
    }

    /// <summary>
    /// 延迟唤出窗口并激活，切回 UI 线程执行以免跨线程操作控件。
    /// </summary>
    /// <returns>异步任务。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:34:04</since>
    private static async Task ShowFromTrayDelayedAsync()
    {
        await Task.Delay(500).ConfigureAwait(false);
        InvokeOnUi(() =>
        {
            if (_window is null || _window.IsDisposed)
                return;
            _window.Show();
            _window.WindowState = FormWindowState.Normal;
            _window.Activate();
        });
    }
}
