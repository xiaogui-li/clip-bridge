using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ClipBridge.Platform;

/// <summary>
/// 屏幕截图：抓取虚拟屏幕快照，弹出微信式选区覆盖层，确认后裁剪选区并编码为 PNG。
/// 调用方须在 STA 线程执行（WinForms 覆盖层要求），取消时返回 null。
/// </summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 16:34:40</since>
public static class ScreenCapture
{
    private static bool _visualStylesEnabled;

    /// <summary>
    /// 抓取屏幕并显示选区覆盖层，确认后返回选区 PNG 字节；用户取消返回 null。
    /// </summary>
    /// <returns>PNG 字节数组或 null。</returns>
    /// <author>xiaogui</author>
    /// <since>2026-11-30 16:34:42</since>
    public static byte[]? CaptureSelection()
    {
        // CLI 模式主线程未走 Application.Run，首次创建 WinForms 控件前补一次视觉样式初始化。
        if (!_visualStylesEnabled)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            _visualStylesEnabled = true;
        }

        Rectangle bounds = SystemInformation.VirtualScreen;
        if (bounds.Width < 1 || bounds.Height < 1)
            return null;

        using Bitmap backdrop = new(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (Graphics graphics = Graphics.FromImage(backdrop))
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        Rectangle region;
        using (ScreenCaptureOverlay overlay = new(backdrop))
        {
            if (overlay.ShowDialog() != DialogResult.OK)
                return null;
            region = overlay.SelectedRegion;
        }

        region = Rectangle.Intersect(region, new Rectangle(0, 0, backdrop.Width, backdrop.Height));
        if (region.Width < 1 || region.Height < 1)
            return null;

        using Bitmap crop = backdrop.Clone(region, backdrop.PixelFormat);
        using MemoryStream stream = new();
        crop.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
