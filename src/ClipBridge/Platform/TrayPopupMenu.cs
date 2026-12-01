using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// 自绘深色托盘右键菜单：替代系统默认的白色 ContextMenuStrip，与 WebView2 界面深色主题一致。
/// 无边框圆角弹出层带系统阴影，支持悬停高亮、点击项回调、外部点击或 Esc 关闭，并自动约束在屏幕工作区内。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 21:40:00</since>
internal sealed class TrayPopupMenu : Form
{
    private sealed class MenuItem
    {
        public string Text = string.Empty;
        public Func<string>? StateText;
        public Func<Color>? StateColor;
        public Func<Color>? IconDotColor;
        public Action? OnClick;
        public Color ForeColor;
        public int IconKind;
        public bool IsSeparator;
        public bool KeepOpen;
    }

    private const int ItemHeight = 38;
    private const int SeparatorHeight = 9;
    private const int VerticalPadding = 5;
    private const int MenuWidth = 208;
    private const int IconLeft = 12;
    private const int IconSize = 16;
    private const int CornerRadius = 8;
    private const int AnimationFrames = 8;
    private const int OpenOffsetY = 10;
    private const int CloseOffsetY = 6;

    private static readonly Color BackgroundColor = Color.FromArgb(15, 23, 42);
    private static readonly Color BorderColor = Color.FromArgb(51, 65, 85);
    private static readonly Color HoverColor = Color.FromArgb(30, 41, 59);
    private static readonly Color NormalTextColor = Color.FromArgb(248, 250, 252);
    private static readonly Color DangerTextColor = Color.FromArgb(248, 113, 113);

    private readonly List<MenuItem> _items = new();
    private readonly List<Rectangle> _rowBounds = new();
    private readonly System.Windows.Forms.Timer _animationTimer;
    private int _hoverIndex = -1;
    private int _animationStep;
    private Point _targetLocation;
    private Point _animationStartLocation;
    private double _animationStartOpacity;
    private bool _opening;
    private bool _closing;

    /// <summary>创建自绘托盘菜单，采用无边框、置顶、不入任务栏的弹出层样式。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 21:40:02</since>
    public TrayPopupMenu()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = BackgroundColor;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        _animationTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _animationTimer.Tick += AnimationTick;
    }

    /// <summary>释放动画计时器，避免窗体关闭后残留回调。</summary>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _animationTimer.Stop();
        _animationTimer.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>创建带投影的窗口类样式，使弹出层具备系统级阴影。</summary>
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return cp;
        }
    }

    /// <summary>添加一个可点击菜单项。</summary>
    /// <param name="text">显示文字。</param>
    /// <param name="onClick">点击回调。</param>
    /// <param name="iconKind">图标类型：0=窗口，1=退出，2=发送端，3=接收端，4=截图，5=设置，6=开机自启动。</param>
    /// <param name="danger">是否使用危险色文字。</param>
    /// <param name="stateText">右侧状态文字提供器，每次重绘读取实时值，如"已开启"。</param>
    /// <param name="stateColor">右侧状态文字颜色提供器。</param>
    /// <param name="iconDotColor">图标右下角状态圆点颜色提供器（发送/接收箭头用）。</param>
    /// <param name="keepOpen">点击后是否保持菜单打开（用于收发开关连续切换）。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:43:59</since>
    public void AddItem(string text, Action onClick, int iconKind = 0, bool danger = false,
        Func<string>? stateText = null, Func<Color>? stateColor = null, bool keepOpen = false,
        Func<Color>? iconDotColor = null)
    {
        _items.Add(new MenuItem
        {
            Text = text,
            OnClick = onClick,
            IconKind = iconKind,
            ForeColor = danger ? DangerTextColor : NormalTextColor,
            StateText = stateText,
            StateColor = stateColor,
            IconDotColor = iconDotColor,
            KeepOpen = keepOpen
        });
    }

    /// <summary>添加分隔线。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 21:40:06</since>
    public void AddSeparator()
    {
        _items.Add(new MenuItem { IsSeparator = true });
    }

    /// <summary>在屏幕坐标附近弹出菜单，自动约束在工作区内并优先向上展开。</summary>
    /// <param name="anchor">锚点屏幕坐标（通常为光标位置）。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 21:40:08</since>
    public void ShowAt(Point anchor)
    {
        int height = VerticalPadding * 2;
        foreach (MenuItem item in _items)
            height += item.IsSeparator ? SeparatorHeight : ItemHeight;
        Size = new Size(MenuWidth, height);

        _rowBounds.Clear();
        int y = VerticalPadding;
        foreach (MenuItem item in _items)
        {
            if (item.IsSeparator)
            {
                _rowBounds.Add(new Rectangle(0, y, MenuWidth, SeparatorHeight));
                y += SeparatorHeight;
                continue;
            }
            _rowBounds.Add(new Rectangle(0, y, MenuWidth, ItemHeight));
            y += ItemHeight;
        }

        Rectangle work = Screen.FromPoint(anchor).WorkingArea;
        int x = Math.Clamp(anchor.X, work.Left, Math.Max(work.Left, work.Right - Width));
        int top = anchor.Y + Height <= work.Bottom ? anchor.Y : anchor.Y - Height;
        int py = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - Height));
        _targetLocation = new Point(x, py);

        using GraphicsPath path = CreateRoundPath(0, 0, Width, Height, CornerRadius);
        Region = new Region(path);

        _hoverIndex = -1;
        // 弹出动画：从目标位置下方 10px 淡入上移，约 128ms 结束。
        _closing = false;
        _opening = true;
        _animationStep = 0;
        _animationStartOpacity = 0;
        Location = new Point(_targetLocation.X, _targetLocation.Y + OpenOffsetY);
        Opacity = 0;
        Show();
        Activate();
        _animationStartLocation = Location;
        _animationTimer.Start();
    }

    /// <summary>带动画收起菜单（淡出 + 轻微下移）； Esc、失焦与普通菜单项点击共用。</summary>
    public void CloseWithAnimation()
    {
        if (IsDisposed || _closing) return;
        if (!Visible)
        {
            Close();
            return;
        }
        _opening = false;
        _closing = true;
        _animationStep = 0;
        _animationStartOpacity = Opacity;
        _animationStartLocation = Location;
        _animationTimer.Stop();
        _animationTimer.Start();
    }

    /// <summary>无动画立即关闭，供重复右键时替换旧菜单使用，避免两个动画叠加。</summary>
    public void CloseImmediately()
    {
        if (IsDisposed) return;
        _animationTimer.Stop();
        Close();
    }

    private void AnimationTick(object? sender, EventArgs e)
    {
        _animationStep++;
        double t = Math.Min(1.0, (double)_animationStep / AnimationFrames);
        // ease-out cubic：起步快、收尾缓，贴近系统菜单手感。
        double eased = 1 - Math.Pow(1 - t, 3);

        if (_opening)
        {
            Opacity = eased;
            int y = _animationStartLocation.Y +
                (int)Math.Round((_targetLocation.Y - _animationStartLocation.Y) * eased);
            Location = new Point(_targetLocation.X, y);
            if (t >= 1)
            {
                _animationTimer.Stop();
                _opening = false;
                Opacity = 1;
                Location = _targetLocation;
            }
            return;
        }

        if (!_closing) return;
        Opacity = _animationStartOpacity * (1 - eased);
        Point end = new(_targetLocation.X, _targetLocation.Y + CloseOffsetY);
        Location = new Point(
            _animationStartLocation.X + (int)Math.Round((end.X - _animationStartLocation.X) * eased),
            _animationStartLocation.Y + (int)Math.Round((end.Y - _animationStartLocation.Y) * eased));
        if (t >= 1)
        {
            _animationTimer.Stop();
            Close();
        }
    }

    private static GraphicsPath CreateRoundPath(int x, int y, int width, int height, int radius)
    {
        GraphicsPath path = new();
        int d = radius * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + width - d, y, d, d, 270, 90);
        path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
        path.AddArc(x, y + height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>绘制深色圆角背景、边框、分隔线与各菜单项。</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackgroundColor);

        using (GraphicsPath border = CreateRoundPath(0, 0, Width - 1, Height - 1, CornerRadius))
        using (Pen pen = new(BorderColor, 1))
            g.DrawPath(pen, border);

        using Font font = new("Microsoft YaHei UI", 9F);
        for (int i = 0; i < _items.Count; i++)
        {
            MenuItem item = _items[i];
            Rectangle row = _rowBounds[i];
            if (item.IsSeparator)
            {
                using Pen sep = new(BorderColor);
                int sy = row.Top + SeparatorHeight / 2;
                g.DrawLine(sep, IconLeft, sy, MenuWidth - IconLeft, sy);
                continue;
            }
            if (i == _hoverIndex)
            {
                using Brush hover = new SolidBrush(HoverColor);
                g.FillRectangle(hover, row);
            }
            Color? dotColor = item.IconDotColor?.Invoke();
            DrawIcon(g, item.IconKind, IconLeft, row.Top + (ItemHeight - IconSize) / 2, item.ForeColor, dotColor);
            TextRenderer.DrawText(g, item.Text, font,
                new Rectangle(IconLeft + IconSize + 10, row.Top, MenuWidth - IconLeft - IconSize - 16, ItemHeight),
                item.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            string? stateText = item.StateText?.Invoke();
            if (!string.IsNullOrEmpty(stateText))
            {
                Color stateColor = item.StateColor?.Invoke() ?? Color.FromArgb(148, 163, 184);
                using Font stateFont = new("Microsoft YaHei UI", 8F);
                TextRenderer.DrawText(g, stateText, stateFont,
                    new Rectangle(IconLeft + IconSize + 10, row.Top, MenuWidth - IconLeft - IconSize - 18, ItemHeight),
                    stateColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>按类型绘制菜单图标：窗口、退出、收发箭头、截图、设置与开机自启动。</summary>
    /// <param name="g">绘图上下文。</param>
    /// <param name="kind">图标类型，取值见 AddItem。</param>
    /// <param name="x">图标左上角 X 坐标。</param>
    /// <param name="y">图标左上角 Y 坐标。</param>
    /// <param name="color">线条颜色。</param>
    /// <param name="dotColor">收发箭头右下角的状态圆点颜色，可为空。</param>
    /// <author>xiaogui</author>
    /// <since>2026-12-01 12:44:02</since>
    private static void DrawIcon(Graphics g, int kind, int x, int y, Color color, Color? dotColor = null)
    {
        using Pen pen = new(color, 1.4f);
        switch (kind)
        {
            case 1:
                // 退出：开口圆环 + 竖线
                g.DrawArc(pen, x + 2, y + 2, 12, 12, -70, 280);
                g.DrawLine(pen, x + 8, y + 1, x + 8, y + 8);
                break;
            case 2:
                // 发送端：向上箭头
                g.DrawLine(pen, x + 8, y + 13, x + 8, y + 3);
                g.DrawLine(pen, x + 4, y + 7, x + 8, y + 3);
                g.DrawLine(pen, x + 12, y + 7, x + 8, y + 3);
                DrawStateDot(g, dotColor, x, y);
                break;
            case 3:
                // 接收端：向下箭头
                g.DrawLine(pen, x + 8, y + 3, x + 8, y + 13);
                g.DrawLine(pen, x + 4, y + 9, x + 8, y + 13);
                g.DrawLine(pen, x + 12, y + 9, x + 8, y + 13);
                DrawStateDot(g, dotColor, x, y);
                break;
            case 4:
                // 截图：四角取景框
                DrawCorner(pen, g, x + 1, y + 2, 1, 1);
                DrawCorner(pen, g, x + 15, y + 2, -1, 1);
                DrawCorner(pen, g, x + 1, y + 14, 1, -1);
                DrawCorner(pen, g, x + 15, y + 14, -1, -1);
                break;
            case 5:
                // 设置：齿轮（圆环 + 四向齿）
                g.DrawEllipse(pen, x + 4, y + 4, 8, 8);
                g.DrawLine(pen, x + 8, y + 1, x + 8, y + 3);
                g.DrawLine(pen, x + 8, y + 13, x + 8, y + 15);
                g.DrawLine(pen, x + 1, y + 8, x + 3, y + 8);
                g.DrawLine(pen, x + 13, y + 8, x + 15, y + 8);
                break;
            case 6:
                // 开机自启动：时钟（圆环 + 指针），表示随系统登录自动运行
                g.DrawEllipse(pen, x + 2, y + 2, 12, 12);
                g.DrawLine(pen, x + 8, y + 4, x + 8, y + 8);
                g.DrawLine(pen, x + 8, y + 8, x + 11, y + 8);
                break;
            default:
                // 窗口：外框 + 标题栏
                g.DrawRectangle(pen, x + 1, y + 2, 14, 12);
                g.DrawLine(pen, x + 1, y + 5, x + 15, y + 5);
                break;
        }
    }

    /// <summary>在箭头右下角绘制状态圆点：绿色为开启，红色为关闭；深色描边保证压在箭头上仍清晰。</summary>
    private static void DrawStateDot(Graphics g, Color? dotColor, int x, int y)
    {
        if (dotColor is null) return;
        RectangleF dot = new(x + 10.5f, y + 10.5f, 5f, 5f);
        using Brush brush = new SolidBrush(dotColor.Value);
        g.FillEllipse(brush, dot);
        using Pen outline = new(BackgroundColor, 0.8f);
        g.DrawEllipse(outline, dot);
    }

    private static void DrawCorner(Pen pen, Graphics g, int x, int y, int dx, int dy)
    {
        g.DrawLine(pen, x, y, x + 4 * dx, y);
        g.DrawLine(pen, x, y, x, y + 4 * dy);
    }

    private int HitTest(int mouseY)
    {
        for (int i = 0; i < _rowBounds.Count; i++)
        {
            if (_items[i].IsSeparator)
                continue;
            Rectangle row = _rowBounds[i];
            if (row.Top <= mouseY && mouseY < row.Bottom)
                return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = HitTest(e.Y);
        if (index != _hoverIndex)
        {
            _hoverIndex = index;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int index = HitTest(e.Y);
        if (index < 0 || index >= _items.Count) return;
        MenuItem item = _items[index];
        Action? action = item.OnClick;
        if (action is null) return;
        if (item.KeepOpen)
        {
            // 收发开关保持菜单打开，重绘以刷新右侧实时状态，便于连续切换。
            action();
            Invalidate();
        }
        else
        {
            CloseWithAnimation();
            action();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // 延迟关闭，避免弹出瞬间焦点尚未稳定而立即关闭。
        BeginInvoke(new Action(() =>
        {
            if (!IsDisposed && !_closing)
                CloseWithAnimation();
        }));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            CloseWithAnimation();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
