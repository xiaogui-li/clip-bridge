using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// 自绘标题条窗口外壳：采用 electerm 在 Windows 上的同一策略——保留系统原生 thick frame
/// （缩放边框、投影、Aero Snap 与任务栏行为），仅用 WM_NCCALCSIZE 削掉原生标题条条带，
/// 标题文字与最小化/最大化/关闭按钮由本类自绘。最大化完全走系统原生路径，
/// 不会被判定为全屏应用，自动隐藏的任务栏仍可正常唤出。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:31:02</since>
public sealed class CustomWindow : Form
{
    private const int CaptionHeight = 42;
    private const int CaptionButtonWidth = 42;

    private const int HitCaption = 2;
    private const int WmNcHitTest = 0x0084;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int WmNcCalcSize = 0x0083;
    private const int DwmWindowCornerPreference = 19;
    private const int DwmCornerRound = 2;
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmBorderColor = 34;

    private static readonly Color ChromeBackground = Color.FromArgb(11, 18, 32);
    private static readonly Color ChromeBorder = Color.FromArgb(32, 44, 64);
    private static readonly Color ChromeHover = Color.FromArgb(30, 41, 59);
    private static readonly Color CaptionText = Color.FromArgb(148, 163, 184);

    /// <summary>WM_NCCALCSIZE 使用的矩形结构。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:06</since>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>WM_NCCALCSIZE 的参数结构，NewRect 为系统算出的客户区矩形。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:08</since>
    [StructLayout(LayoutKind.Sequential)]
    private struct NcCalcSizeParams
    {
        public NativeRect NewRect;
        public NativeRect OldRect;
        public NativeRect OldClientRect;
        public IntPtr Position;
    }

    private readonly Panel _captionBar;
    private readonly Label _titleLabel;
    private readonly PictureBox? _iconBox;
    private readonly ToolTip _tooltip = new();
    private Panel? _maximizeButton;
    private Label? _maximizeGlyph;
    private Control? _content;
    private readonly Action<WindowSnapshot>? _persist;
    private readonly Action? _onCloseRequested;
    private bool _allowClose;

    /// <summary>当前是否最大化，直接读取原生窗口状态，避免标记与实际状态不同步。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:12</since>
    private bool IsMaximized => WindowState == FormWindowState.Maximized;

    /// <summary>放行下一次真正的关闭；托盘菜单退出或确认退出时调用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:44</since>
    public void AllowClose() => _allowClose = true;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>创建自绘标题条及窗口按钮，并按上次保存的几何与最大化状态还原窗口。</summary>
    /// <param name="title">标题条显示的文字。</param>
    /// <param name="icon">窗口图标，可为 null。</param>
    /// <param name="initial">上次保存的窗口快照，X 为 int.MinValue 时按默认尺寸居中。</param>
    /// <param name="onPersist">窗口状态变化时的落盘回调。</param>
    /// <param name="onCloseRequested">用户请求关闭时的回调，由调用方决定退出、收起托盘或取消；为 null 时直接关闭。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:48</since>
    public CustomWindow(string title, Icon? icon, WindowSnapshot? initial = null,
        Action<WindowSnapshot>? onPersist = null, Action? onCloseRequested = null)
    {
        _onCloseRequested = onCloseRequested;
        Text = title;
        Icon = icon;
        FormBorderStyle = FormBorderStyle.Sizable;
        BackColor = ChromeBackground;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(720, 480);
        DoubleBuffered = true;
        _persist = onPersist;
        Bounds = ResolveInitialBounds(initial);
        if (initial?.Maximized == true)
            WindowState = FormWindowState.Maximized;

        _captionBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = CaptionHeight,
            BackColor = ChromeBackground
        };

        if (icon is not null)
        {
            Bitmap master = icon.ToBitmap();
            _iconBox = new PictureBox
            {
                Size = new Size(16, 16),
                Location = new Point(14, (CaptionHeight - 16) / 2),
                SizeMode = PictureBoxSizeMode.StretchImage,
                BackColor = ChromeBackground,
                Image = new Bitmap(master, new Size(16, 16))
            };
            master.Dispose();
            _iconBox.MouseDown += CaptionBarMouseDown;
            _captionBar.Controls.Add(_iconBox);
        }

        _titleLabel = new Label
        {
            Text = title,
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = Color.FromArgb(226, 232, 240),
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Location = new Point(_iconBox is null ? 14 : 38, (CaptionHeight - 20) / 2)
        };
        _titleLabel.MouseDown += CaptionBarMouseDown;
        _captionBar.Controls.Add(_titleLabel);

        AddCaptionButton("─", "最小化", () => WindowState = FormWindowState.Minimized);
        (Panel maximizePanel, Label maximizeGlyph) =
            AddCaptionButton("□", "最大化", ToggleMaximize);
        _maximizeButton = maximizePanel;
        _maximizeGlyph = maximizeGlyph;
        AddCaptionButton("✕", "关闭", RequestClose, danger: true);

        _captionBar.MouseDown += CaptionBarMouseDown;
        _captionBar.DoubleClick += CaptionBarDoubleClick;
        Controls.Add(_captionBar);

        _captionBar.Resize += (_, _) => LayoutCaptionButtons();
        Resize += (_, _) =>
        {
            LayoutCaptionButtons();
            LayoutContent();
        };
        ResizeEnd += (_, _) => PersistWindow();
        LayoutCaptionButtons();
        LayoutContent();
    }

    /// <summary>把保存的窗口几何映射到当前显示环境，坐标失效时回退到屏幕居中。</summary>
    /// <param name="snapshot">保存的窗口快照。</param>
    /// <returns>可安全应用的窗口边界。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:01</since>
    private static Rectangle ResolveInitialBounds(WindowSnapshot? snapshot)
    {
        Rectangle work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        if (snapshot is not null && snapshot.X != int.MinValue && snapshot.Y != int.MinValue)
        {
            Rectangle saved = new(snapshot.X, snapshot.Y, snapshot.Width, snapshot.Height);
            if (saved.Width >= 720 && saved.Height >= 480
                && Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(saved)))
                return saved;
        }
        int width = Math.Max(snapshot?.Width ?? 1080, 720);
        int height = Math.Max(snapshot?.Height ?? 720, 480);
        return new Rectangle(
            work.X + Math.Max(0, (work.Width - width) / 2),
            work.Y + Math.Max(0, (work.Height - height) / 2),
            width, height);
    }

    /// <summary>
    /// 创建一个自绘标题条按钮，统一 hover 配色与点击行为。
    /// </summary>
    /// <param name="glyph">按钮字符。</param>
    /// <param name="tip">鼠标悬停提示。</param>
    /// <param name="onClick">点击动作。</param>
    /// <param name="danger">是否使用关闭按钮的红色 hover。</param>
    /// <returns>按钮容器与其内部字形标签，供状态切换时更新。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:01:30</since>
    private (Panel Button, Label Text) AddCaptionButton(
        string glyph, string tip, Action onClick, bool danger = false)
    {
        Label text = new()
        {
            Text = glyph,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.Transparent,
            ForeColor = CaptionText,
            Font = new Font("Segoe UI Symbol", 11f),
            Cursor = Cursors.Hand
        };
        Panel button = new()
        {
            Tag = "caption-button",
            Size = new Size(CaptionButtonWidth, CaptionHeight),
            BackColor = ChromeBackground,
            Cursor = Cursors.Hand
        };
        _tooltip.SetToolTip(button, tip);
        _tooltip.SetToolTip(text, tip);

        void Enter()
        {
            button.BackColor = danger ? Color.FromArgb(120, 30, 30) : ChromeHover;
            text.ForeColor = danger ? Color.FromArgb(254, 202, 202) : Color.FromArgb(226, 232, 240);
        }
        void Leave()
        {
            button.BackColor = ChromeBackground;
            text.ForeColor = CaptionText;
        }

        // Dock=Fill 的 Label 覆盖整个按钮，点击与悬停都落在它上面；
        // 父 Panel 的 Click/MouseEnter 不会从子控件冒泡，必须同时给 Label 绑定。
        button.MouseEnter += (_, _) => Enter();
        button.MouseLeave += (_, _) => Leave();
        button.Click += (_, _) => onClick();
        text.MouseEnter += (_, _) => Enter();
        text.MouseLeave += (_, _) => Leave();
        text.Click += (_, _) => onClick();

        button.Controls.Add(text);
        _captionBar.Controls.Add(button);
        return (button, text);
    }

    /// <summary>把内容控件铺进客户区，标题条之上不再需要四边留白。</summary>
    /// <param name="content">要承载的内容控件。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:22</since>
    public void SetContent(Control content)
    {
        _content = content;
        Controls.Add(content);
        content.BringToFront();
        LayoutContent();
    }

    /// <summary>按当前窗口尺寸重算内容区位置。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:24</since>
    private void LayoutContent()
    {
        if (_content is null)
            return;
        int height = Math.Max(1, ClientSize.Height - CaptionHeight);
        _content.SetBounds(0, CaptionHeight, Math.Max(1, ClientSize.Width), height);
    }

    /// <summary>标题条按钮靠右排列，窗口缩放时跟随。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 15:47:01</since>
    private void LayoutCaptionButtons()
    {
        List<Panel> buttons = _captionBar.Controls
            .OfType<Panel>()
            .Where(control => Equals(control.Tag, "caption-button"))
            .ToList();
        for (int i = 0; i < buttons.Count; i++)
        {
            buttons[i].Location = new Point(
                _captionBar.ClientSize.Width - (buttons.Count - i) * CaptionButtonWidth, 0);
        }
    }

    /// <summary>在标题条空白处按下左键时移交系统做原生拖动。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:03</since>
    private void CaptionBarMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || IsMaximized)
            return;
        ReleaseCapture();
        SendMessage(Handle, WmNcLeftButtonDown, (IntPtr)HitCaption, IntPtr.Zero);
    }

    /// <summary>双击标题条空白处切换最大化；按钮区域交给按钮自身的单击处理。</summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:30</since>
    private void CaptionBarDoubleClick(object? sender, EventArgs e)
    {
        Point point = _captionBar.PointToClient(Cursor.Position);
        if (_captionBar.Controls.OfType<Panel>()
            .Any(control => Equals(control.Tag, "caption-button") && control.Bounds.Contains(point)))
            return;
        ToggleMaximize();
    }

    /// <summary>切换最大化与还原，同步按钮字形并立即落盘窗口状态。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:05</since>
    private void ToggleMaximize()
    {
        WindowState = IsMaximized ? FormWindowState.Normal : FormWindowState.Maximized;
        UpdateMaximizeCaption();
        PersistWindow();
    }

    /// <summary>把最大化按钮在 □ / ❐ 之间切换，并同步 ToolTip。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:07</since>
    private void UpdateMaximizeCaption()
    {
        if (_maximizeGlyph is null || _maximizeButton is null)
            return;
        string glyph = IsMaximized ? "❐" : "□";
        string tip = IsMaximized ? "还原" : "最大化";
        _maximizeGlyph.Text = glyph;
        _tooltip.SetToolTip(_maximizeGlyph, tip);
        _tooltip.SetToolTip(_maximizeButton, tip);
    }

    /// <summary>把当前窗口几何写入状态文件；最小化时跳过，保留上次记录。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:09</since>
    private void PersistWindow()
    {
        if (_persist is null || WindowState == FormWindowState.Minimized)
            return;
        Rectangle bounds = IsMaximized ? RestoreBounds : Bounds;
        if (bounds.Width < MinimumSize.Width || bounds.Height < MinimumSize.Height)
            return;
        _persist(new WindowSnapshot(bounds.X, bounds.Y, bounds.Width, bounds.Height, IsMaximized));
    }

    /// <summary>窗口尺寸变化后同步最大化字形。</summary>
    /// <param name="e">事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:05:11</since>
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateMaximizeCaption();
    }

    /// <summary>请求关闭：把决策交给调用方；未注入委托时直接关闭。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:59:52</since>
    private void RequestClose()
    {
        if (_onCloseRequested is null)
        {
            AllowClose();
            Close();
            return;
        }
        _onCloseRequested();
    }

    /// <summary>
    /// 关闭前保存窗口状态；未放行且关闭源来自用户时取消，改由调用方按配置决定退出或收起托盘。
    /// 最小化关闭时保留文件中原有记录。
    /// </summary>
    /// <param name="e">事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:00:04</since>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            // 延迟到下一轮消息循环，避免在 FormClosing 中同步重入 Close()。
            BeginInvoke(RequestClose);
            return;
        }
        PersistWindow();
        base.OnFormClosing(e);
    }

    /// <summary>句柄创建后应用深色圆角与深色边框，与页面主题一致。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:34</since>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int corner = DwmCornerRound;
        _ = DwmSetWindowAttribute(Handle, DwmWindowCornerPreference, ref corner, sizeof(int));
        int dark = 1;
        _ = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
        int border = 0x20120B;
        _ = DwmSetWindowAttribute(Handle, DwmBorderColor, ref border, sizeof(int));
    }

    /// <summary>
    /// 保留系统 thick frame，只削掉原生标题条；标题区交给系统拖动，四边缩放交由原生边框处理。
    /// 最大化不再手工约束工作区，系统按普通窗口处理，自动隐藏任务栏可正常唤出。
    /// </summary>
    /// <param name="m">待处理的 Windows 消息。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:31:40</since>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcCalcSize && m.WParam != IntPtr.Zero)
        {
            base.WndProc(ref m);
            NcCalcSizeParams info = Marshal.PtrToStructure<NcCalcSizeParams>(m.LParam);
            info.NewRect.Top -= SystemInformation.CaptionHeight;
            Marshal.StructureToPtr(info, m.LParam, false);
            m.Result = IntPtr.Zero;
            return;
        }

        if (m.Msg == WmNcHitTest && !IsMaximized)
        {
            int raw = m.LParam.ToInt32();
            int x = unchecked((short)(raw & 0xFFFF));
            int y = unchecked((short)((raw >> 16) & 0xFFFF));
            Point point = PointToClient(new Point(x, y));
            if (point.Y >= 0 && point.Y < CaptionHeight)
            {
                m.Result = (IntPtr)HitCaption;
                return;
            }
        }
        base.WndProc(ref m);
    }
}
