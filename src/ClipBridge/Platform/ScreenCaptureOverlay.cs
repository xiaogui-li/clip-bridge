using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// 微信式屏幕选区覆盖层：全屏显示暗化快照，未按下鼠标时高亮光标所在应用窗口并随移动实时变化，
/// 单击即确认当前高亮窗口为选区并弹出工具条；按住左键拖动则自由框选，松开后同样弹出工具条。
/// 选区确认后锁定，移动鼠标不再改变，点"重选"恢复窗口探测。
/// 工具条提供确定（写入剪贴板）、下载（保存到文件）、重选与取消；Esc 取消。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:49:05</since>
internal sealed class ScreenCaptureOverlay : Form
{
    private readonly Image _backdrop;
    private readonly uint _ownProcessId;
    private Point? _dragStart;
    private Rectangle _selection;
    private bool _dragging;
    private bool _confirmed;
    private const int ToolbarButtonWidth = 64;
    private const int ToolbarPadding = 6;
    private readonly Panel _toolbar;
    private readonly Label _sizeLabel;

    /// <summary>获取确认或下载时的选区，坐标相对虚拟屏幕左上角。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:07</since>
    public Rectangle SelectedRegion { get; private set; }

    /// <summary>获取用户选择的动作，关闭后供调用方决定写剪贴板还是保存文件。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:09</since>
    public CaptureAction Action { get; private set; } = CaptureAction.Cancel;

    /// <summary>获取下载保存的完整路径；非下载动作为 null。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:11</since>
    public string? SavedFilePath { get; private set; }

    /// <summary>创建覆盖层。</summary>
    /// <param name="backdrop">屏幕快照，尺寸与虚拟屏幕一致。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:15</since>
    public ScreenCaptureOverlay(Image backdrop)
    {
        _backdrop = backdrop;
        _ownProcessId = (uint)Environment.ProcessId;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;

        _sizeLabel = new Label
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            ForeColor = Color.FromArgb(226, 232, 240),
            Font = new Font("Segoe UI", 10f),
            Visible = false
        };
        Controls.Add(_sizeLabel);

        _toolbar = new Panel
        {
            BackColor = Color.FromArgb(15, 23, 42),
            Size = new Size(ToolbarButtonWidth * 4 + ToolbarPadding * 2, 44),
            Visible = false
        };
        // 微信式按钮顺序：保存（左）→ 确定 → 重选 → 取消（右），确定写剪贴板，保存弹路径框不写剪贴板。
        _toolbar.Controls.Add(MakeButton("保存", Color.FromArgb(74, 222, 128), DownloadSelection, 0));
        _toolbar.Controls.Add(MakeButton("确定", Color.FromArgb(56, 189, 248), ConfirmClipboard, 1));
        _toolbar.Controls.Add(MakeButton("重选", Color.FromArgb(148, 163, 184), ResetSelection, 2));
        _toolbar.Controls.Add(MakeButton("取消", Color.FromArgb(248, 113, 113), CancelCapture, 3));
        Controls.Add(_toolbar);

        // 从后台线程弹出时同样受 Windows 前台锁定影响，显示后强制抢前台并激活。
        Shown += (_, _) =>
        {
            ForegroundWindow.BringToFront(Handle);
            Activate();
            UpdateHoverAtCursor();
        };
    }

    /// <summary>创建工具条按钮。</summary>
    /// <param name="text">按钮文字。</param>
    /// <param name="color">文字颜色。</param>
    /// <param name="onClick">点击动作。</param>
    /// <param name="index">按钮在工具条中的序号，用于定位。</param>
    /// <returns>按钮控件。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 20:24:10</since>
    private static Button MakeButton(string text, Color color, Action onClick, int index)
    {
        Button button = new()
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(15, 23, 42),
            ForeColor = color,
            Size = new Size(ToolbarButtonWidth, 44),
            Location = new Point(ToolbarPadding + index * ToolbarButtonWidth, 0),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>确认放入剪贴板：选区有效时提交结果并关闭。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:19</since>
    private void ConfirmClipboard()
    {
        if (!TryCommitSelection())
            return;
        Action = CaptureAction.Clipboard;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>下载选区：先弹出保存对话框选路径，成功后提交下载结果并关闭，不写剪贴板。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:21</since>
    private void DownloadSelection()
    {
        if (!TryCommitSelection())
            return;
        try
        {
            using SaveFileDialog dialog = new()
            {
                Title = "保存截图",
                Filter = "PNG 图片 (*.png)|*.png",
                FileName = $"clipbridge-{DateTime.Now:yyyyMMdd-HHmmss}.png",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.FileName))
                return;
            byte[]? png = CropSelection();
            if (png is null)
                return;
            File.WriteAllBytes(dialog.FileName, png);
            SavedFilePath = dialog.FileName;
            Action = CaptureAction.Download;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show($"保存截图失败：{ex.Message}", "ClipBridge", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>取消截图并关闭。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:23</since>
    private void CancelCapture()
    {
        Action = CaptureAction.Cancel;
        DialogResult = DialogResult.Cancel;
        Close();
    }

    /// <summary>校验当前选区有效并写入 SelectedRegion。</summary>
    /// <returns>选区有效返回 true。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:25</since>
    private bool TryCommitSelection()
    {
        if (_selection.Width < 1 || _selection.Height < 1)
            return false;
        SelectedRegion = Rectangle.Intersect(_selection,
            new Rectangle(0, 0, _backdrop.Width, _backdrop.Height));
        return SelectedRegion.Width >= 1 && SelectedRegion.Height >= 1;
    }

    /// <summary>按当前选区从快照裁剪出 PNG 字节。</summary>
    /// <returns>PNG 字节；选区无效返回 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:27</since>
    private byte[]? CropSelection()
    {
        Rectangle region = Rectangle.Intersect(SelectedRegion,
            new Rectangle(0, 0, _backdrop.Width, _backdrop.Height));
        if (region.Width < 1 || region.Height < 1)
            return null;
        using Bitmap full = new(_backdrop.Width, _backdrop.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(full))
            g.DrawImageUnscaled(_backdrop, 0, 0);
        using Bitmap crop = full.Clone(region, full.PixelFormat);
        using MemoryStream stream = new();
        crop.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    /// <summary>根据光标位置探测最上层窗口，更新高亮框与选区。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:29</since>
    private void UpdateHoverAtCursor()
    {
        if (_dragging || _confirmed)
            return;
        Point screen = Cursor.Position;
        Rectangle? window = WindowProbe.FindWindowAt(screen, _ownProcessId);
        if (window is null)
        {
            // 桌面空白处或最大化窗口（其客户区与屏幕同幅）无可用窗口矩形时，回退为整屏选区。
            _selection = new Rectangle(0, 0, _backdrop.Width, _backdrop.Height);
        }
        else
        {
            _selection = new Rectangle(window.Value.Left - Bounds.Left, window.Value.Top - Bounds.Top,
                window.Value.Width, window.Value.Height);
            // 窗口可能带不可见边框而略大于虚拟屏幕，裁剪避免选区越界。
            _selection = Rectangle.Intersect(_selection, new Rectangle(0, 0, _backdrop.Width, _backdrop.Height));
            if (_selection.Width < 1 || _selection.Height < 1)
                _selection = new Rectangle(0, 0, _backdrop.Width, _backdrop.Height);
        }
        _sizeLabel.Visible = false;
        Invalidate();
    }

    /// <summary>绘制快照、暗化蒙层、高亮选区与尺寸提示。</summary>
    /// <param name="e">绘制事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:31</since>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawImageUnscaled(_backdrop, 0, 0);
        using (Brush dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            e.Graphics.FillRectangle(dim, ClientRectangle);
        if (_selection.Width > 0 && _selection.Height > 0)
        {
            e.Graphics.DrawImage(_backdrop, _selection, _selection, GraphicsUnit.Pixel);
            using Pen border = new(Color.FromArgb(56, 189, 248), 2f);
            e.Graphics.DrawRectangle(border, _selection);
        }
    }

    /// <summary>按下右键退出截图；按下左键：记录锚点准备拖拽，若为确认后再次点击则先解除锁定重新框选。</summary>
    /// <param name="e">鼠标事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 22:31:20</since>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // 右键随时退出截图状态，与 Esc 等价；微信截图同样支持右键取消。
        if (e.Button == MouseButtons.Right)
        {
            CancelCapture();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        _toolbar.Visible = false;
        _sizeLabel.Visible = false;
        _confirmed = false;
        // 保留当前高亮窗口作为单击确认的候选；仅当真正拖拽时才在 OnMouseMove 覆盖它。
        _dragStart = e.Location;
        _dragging = true;
        Invalidate();
    }

    /// <summary>拖动中以按下点为左上角、当前位置为右下角更新选区与尺寸提示；未按下时高亮光标所在窗口。</summary>
    /// <param name="e">鼠标事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:35</since>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _dragStart is null)
        {
            UpdateHoverAtCursor();
            return;
        }
        Point start = _dragStart.Value;
        int dx = Math.Abs(e.X - start.X);
        int dy = Math.Abs(e.Y - start.Y);
        // 小于阈值视为单击抖动，保留当前高亮窗口选区供单击确认。
        if (dx < 4 && dy < 4)
            return;
        int x = Math.Min(start.X, e.X);
        int y = Math.Min(start.Y, e.Y);
        int width = dx;
        int height = dy;
        _selection = new Rectangle(x, y, width, height);
        _sizeLabel.Text = $"{width} × {height}";
        _sizeLabel.Location = new Point(Math.Clamp(x, 0, ClientSize.Width - 90),
            Math.Clamp(y - 24, 0, ClientSize.Height - 24));
        _sizeLabel.Visible = true;
        Invalidate();
    }

    /// <summary>
    /// 松开鼠标：单击（几乎无位移）直接确认当前高亮窗口，拖拽结束则确认自由框选；
    /// 选区有效时显示工具条并锁定，无效则恢复窗口探测。
    /// </summary>
    /// <param name="e">鼠标事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 20:18:22</since>
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_dragging) return;
        _dragging = false;
        _dragStart = null;
        if (_selection.Width < 2 || _selection.Height < 2)
        {
            UpdateHoverAtCursor();
            return;
        }
        _confirmed = true;
        // 微信式：工具条固定对齐虚拟屏幕右下角，与选区位置无关。
        _toolbar.Location = new Point(
            Math.Max(0, ClientSize.Width - _toolbar.Width - 16),
            Math.Max(0, ClientSize.Height - _toolbar.Height - 16));
        _toolbar.Visible = true;
        Invalidate();
    }

    /// <summary>清空选区并隐藏工具条，恢复窗口探测，供“重选”使用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:39</since>
    private void ResetSelection()
    {
        _selection = Rectangle.Empty;
        _dragStart = null;
        _dragging = false;
        _confirmed = false;
        _toolbar.Visible = false;
        _sizeLabel.Visible = false;
        UpdateHoverAtCursor();
    }

    /// <summary>Esc 取消截图。</summary>
    /// <param name="e">按键事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:41</since>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
            CancelCapture();
    }

    /// <summary>释放工具条、尺寸标签与暂存图片资源。</summary>
    /// <param name="disposing">是否释放托管资源。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:49:43</since>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolbar.Dispose();
            _sizeLabel.Dispose();
        }
        base.Dispose(disposing);
    }
}
