using System.Drawing;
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

    /// <summary>当前打开的自绘托盘菜单，重复右键时先关闭旧的。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 21:40:10</since>
    private static TrayPopupMenu? _trayMenu;

    /// <summary>托盘菜单用的接收端/发送端/截图服务委托，由 Program 在装配时注入。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 21:45:02</since>
    private static Func<bool>? _isReceiverRunning;
    private static Action? _startReceiver;
    private static Action? _stopReceiver;
    private static Func<bool>? _isSenderRunning;
    private static Action? _startSender;
    private static Action? _stopSender;
    private static Action? _captureScreenshot;

    /// <summary>查询开机自启动是否指向当前 exe 的委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:47</since>
    private static Func<bool>? _isAutoStartEnabled;

    /// <summary>修改开机自启动状态的委托。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:48</since>
    private static Func<bool, object?>? _setAutoStart;

    /// <summary>注入托盘菜单快捷开关所需的服务委托，含收发、截图与开机自启动。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:50</since>
    public static void ConfigureTrayActions(
        Func<bool> isReceiverRunning, Action startReceiver, Action stopReceiver,
        Func<bool> isSenderRunning, Action startSender, Action stopSender,
        Action captureScreenshot, Func<bool> isAutoStartEnabled, Func<bool, object?> setAutoStart)
    {
        _isReceiverRunning = isReceiverRunning;
        _startReceiver = startReceiver;
        _stopReceiver = stopReceiver;
        _isSenderRunning = isSenderRunning;
        _startSender = startSender;
        _stopSender = stopSender;
        _captureScreenshot = captureScreenshot;
        _isAutoStartEnabled = isAutoStartEnabled;
        _setAutoStart = setAutoStart;
    }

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
        // 右键使用自绘深色菜单，替代系统默认白色 ContextMenuStrip；双击仍直接唤出窗口。
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right)
                ShowTrayMenu();
        };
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

    /// <summary>在光标处弹出自绘深色托盘菜单，含收发与自启动快捷开关、截图、设置与退出。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:53</since>
    private static void ShowTrayMenu()
    {
        if (_trayMenu is { IsDisposed: false })
            _trayMenu.CloseImmediately();
        TrayPopupMenu menu = new();
        menu.AddItem("显示窗口", ShowFromTray, iconKind: 0);
        menu.AddSeparator();
        // 收发开关点击后保持菜单打开，状态由提供器实时读取，便于连续切换。
        menu.AddItem("发送端", ToggleSender, iconKind: 2,
            stateText: () => StateText(_isSenderRunning?.Invoke() ?? false),
            stateColor: () => StateColor(_isSenderRunning?.Invoke() ?? false),
            iconDotColor: () => StateDotColor(_isSenderRunning?.Invoke() ?? false),
            keepOpen: true);
        menu.AddItem("接收端", ToggleReceiver, iconKind: 3,
            stateText: () => StateText(_isReceiverRunning?.Invoke() ?? false),
            stateColor: () => StateColor(_isReceiverRunning?.Invoke() ?? false),
            iconDotColor: () => StateDotColor(_isReceiverRunning?.Invoke() ?? false),
            keepOpen: true);
        menu.AddSeparator();
        // 自启动开关同样保持菜单打开，右侧状态实时读取注册表，便于连续切换。
        menu.AddItem("开机自启动", ToggleAutoStart, iconKind: 6,
            stateText: () => StateText(_isAutoStartEnabled?.Invoke() ?? false),
            stateColor: () => StateColor(_isAutoStartEnabled?.Invoke() ?? false),
            keepOpen: true);
        menu.AddItem("截图", () => _captureScreenshot?.Invoke(), iconKind: 4);
        menu.AddItem("设置", ShowSettingsPage, iconKind: 5);
        menu.AddSeparator();
        menu.AddItem("退出应用", ExitApplication, iconKind: 1, danger: true);
        _trayMenu = menu;
        menu.ShowAt(Cursor.Position);
    }

    private static string StateText(bool running) => running ? "已开启" : "已关闭";

    private static Color StateColor(bool running) => running
        ? Color.FromArgb(74, 222, 128)
        : Color.FromArgb(148, 163, 184);

    /// <summary>托盘菜单图标右下角状态圆点：开启绿色、关闭红色。</summary>
    private static Color StateDotColor(bool running) => running
        ? Color.FromArgb(74, 222, 128)
        : Color.FromArgb(248, 113, 113);

    private static void ToggleSender()
    {
        if (_isSenderRunning?.Invoke() ?? false)
            _stopSender?.Invoke();
        else
            _startSender?.Invoke();
    }

    private static void ToggleReceiver()
    {
        if (_isReceiverRunning?.Invoke() ?? false)
            _stopReceiver?.Invoke();
        else
            _startReceiver?.Invoke();
    }

    /// <summary>反转开机自启动状态；当前状态每次从注册表读取，避免菜单与实际值不同步。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:56</since>
    private static void ToggleAutoStart()
    {
        bool enabled = _isAutoStartEnabled?.Invoke() ?? false;
        _setAutoStart?.Invoke(!enabled);
    }

    /// <summary>唤出窗口并切到设置页，前端通过 window.__clipbridgeNavigate 暴露导航入口。</summary>
    private static void ShowSettingsPage()
    {
        ShowFromTray();
        _ = ShowSettingsPageDelayedAsync();
    }

    private static async Task ShowSettingsPageDelayedAsync()
    {
        await Task.Delay(600).ConfigureAwait(false);
        InvokeOnUi(() =>
        {
            if (_webView is null || _webView.IsDisposed || _webView.CoreWebView2 is null)
                return;
            _ = _webView.ExecuteScriptAsync("window.__clipbridgeNavigate && window.__clipbridgeNavigate('settings');");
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
