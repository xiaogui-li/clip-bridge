using System.Drawing;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// 微信式屏幕选区覆盖层：全屏显示暗化快照，鼠标拖拽框选矩形，松开后弹出确认工具条。
/// 确认返回 DialogResult.OK 并把选区写入 SelectedRegion；取消或按 Esc 返回 Cancel。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:34:12</since>
internal sealed class ScreenCaptureOverlay : Form
{
    private readonly Image _backdrop;
    private Point? _dragStart;
    private Rectangle _selection;
    private bool _dragging;
    private readonly Panel _toolbar;
    private readonly Label _sizeLabel;

    /// <summary>获取确认后的选区，坐标相对虚拟屏幕左上角。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:14</since>
    public Rectangle SelectedRegion { get; private set; }

    /// <summary>创建覆盖层。</summary>
    /// <param name="backdrop">屏幕快照，尺寸与虚拟屏幕一致。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:16</since>
    public ScreenCaptureOverlay(Image backdrop)
    {
        _backdrop = backdrop;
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
            Size = new Size(168, 40),
            Visible = false
        };
        _toolbar.Controls.Add(MakeButton("确定", Color.FromArgb(56, 189, 248), () =>
        {
            if (_selection.Width >= 1 && _selection.Height >= 1)
            {
                SelectedRegion = _selection;
                DialogResult = DialogResult.OK;
                Close();
            }
        }));
        _toolbar.Controls.Add(MakeButton("重选", Color.FromArgb(148, 163, 184), ResetSelection));
        _toolbar.Controls.Add(MakeButton("取消", Color.FromArgb(248, 113, 113), () =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }));
        Controls.Add(_toolbar);
    }

    /// <summary>创建工具条按钮。</summary>
    /// <param name="text">按钮文字。</param>
    /// <param name="color">文字颜色。</param>
    /// <param name="onClick">点击动作。</param>
    /// <returns>按钮控件。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:20</since>
    private static Button MakeButton(string text, Color color, Action onClick)
    {
        Button button = new()
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(15, 23, 42),
            ForeColor = color,
            Size = new Size(52, 40),
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>绘制快照、暗化蒙层、高亮选区与尺寸提示。</summary>
    /// <param name="e">绘制事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:22</since>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawImageUnscaled(_backdrop, 0, 0);
        using (Brush dim = new SolidBrush(Color.FromArgb(80, 0, 0, 0)))
            e.Graphics.FillRectangle(dim, ClientRectangle);
        if (_selection.Width > 0 && _selection.Height > 0)
        {
            e.Graphics.DrawImage(_backdrop, _selection, _selection, GraphicsUnit.Pixel);
            using Pen border = new(Color.FromArgb(56, 189, 248), 2f);
            e.Graphics.DrawRectangle(border, _selection);
        }
    }

    /// <summary>按下左键开始框选，同时隐藏工具条。</summary>
    /// <param name="e">鼠标事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:24</since>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _toolbar.Visible = false;
        _sizeLabel.Visible = false;
        _dragStart = e.Location;
        _dragging = true;
        _selection = Rectangle.Empty;
        Invalidate();
    }

    /// <summary>拖动过程中更新选区与尺寸提示。</summary>
    /// <param name="e">鼠标事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:26</since>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging || _dragStart is null) return;
        Point start = _dragStart.Value;
        int x = Math.Min(start.X, e.X);
        int y = Math.Min(start.Y, e.Y);
        int width = Math.Abs(e.X - start.X);
        int height = Math.Abs(e.Y - start.Y);
        _selection = new Rectangle(x, y, width, height);
        _sizeLabel.Text = $"{width} × {height}";
        _sizeLabel.Location = new Point(Math.Clamp(x, 0, ClientSize.Width - 90),
            Math.Clamp(y - 24, 0, ClientSize.Height - 24));
        _sizeLabel.Visible = width > 4 && height > 4;
        Invalidate();
    }

    /// <summary>松开鼠标结束框选，有效选区则显示工具条。</summary>
    /// <param name="e">鼠标事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:28</since>
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_dragging) return;
        _dragging = false;
        if (_selection.Width < 2 || _selection.Height < 2)
        {
            _selection = Rectangle.Empty;
            _sizeLabel.Visible = false;
            return;
        }
        int barX = Math.Clamp(_selection.X, 4, Math.Max(4, ClientSize.Width - _toolbar.Width - 4));
        int barY = _selection.Y + _selection.Height + 8;
        if (barY + _toolbar.Height > ClientSize.Height)
            barY = Math.Max(4, _selection.Y - _toolbar.Height - 8);
        _toolbar.Location = new Point(barX, barY);
        _toolbar.Visible = true;
    }

    /// <summary>清空选区并隐藏工具条，供“重选”使用。</summary>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:30</since>
    private void ResetSelection()
    {
        _selection = Rectangle.Empty;
        _dragStart = null;
        _toolbar.Visible = false;
        _sizeLabel.Visible = false;
        Invalidate();
    }

    /// <summary>Esc 取消截图。</summary>
    /// <param name="e">按键事件参数。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:32</since>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    /// <summary>释放工具条与尺寸标签资源。</summary>
    /// <param name="disposing">是否释放托管资源。</param>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:34</since>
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
