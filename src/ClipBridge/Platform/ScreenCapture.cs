using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// 屏幕截图：抓取虚拟屏幕快照，弹出微信式选区覆盖层，确认后按用户动作返回 PNG（写剪贴板）
/// 或保存路径（下载）。调用方须在 STA 线程执行（WinForms 覆盖层要求）。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:50:02</since>
public static class ScreenCapture
{
    private static bool _visualStylesEnabled;

    /// <summary>
    /// 抓取屏幕并显示选区覆盖层，返回用户动作与结果：确认带 PNG、下载带文件路径、取消均为 null。
    /// </summary>
    /// <returns>截图结果。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 17:50:04</since>
    public static CaptureResult CaptureSelection()
    {
        // 只初始化视觉样式；SetCompatibleTextRenderingDefault 在 UI 模式下已由 UiRole 调用，
        // 重复调用会抛 InvalidOperationException 导致截图静默失败，故此处不再调用。
        if (!_visualStylesEnabled)
        {
            Application.EnableVisualStyles();
            _visualStylesEnabled = true;
        }

        Rectangle bounds = SystemInformation.VirtualScreen;
        if (bounds.Width < 1 || bounds.Height < 1)
            return new CaptureResult(CaptureAction.Cancel, null, null);

        using Bitmap backdrop = new(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(backdrop))
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        using (ScreenCaptureOverlay overlay = new(backdrop))
        {
            if (overlay.ShowDialog() != DialogResult.OK)
                return new CaptureResult(CaptureAction.Cancel, null, null);
            byte[]? png = null;
            if (overlay.Action == CaptureAction.Clipboard)
            {
                Rectangle region = Rectangle.Intersect(overlay.SelectedRegion,
                    new Rectangle(0, 0, backdrop.Width, backdrop.Height));
                if (region.Width >= 1 && region.Height >= 1)
                {
                    using Bitmap crop = backdrop.Clone(region, backdrop.PixelFormat);
                    using MemoryStream stream = new();
                    crop.Save(stream, ImageFormat.Png);
                    png = stream.ToArray();
                }
            }
            if (overlay.Action == CaptureAction.Download && png is null)
            {
                // 下载动作已在覆盖层内写盘，无需再次裁剪；用空数组标记成功以保留动作语义。
                png = [];
            }
            return new CaptureResult(overlay.Action, png, overlay.SavedFilePath);
        }
    }
}
