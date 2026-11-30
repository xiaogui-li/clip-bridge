namespace ClipBridge.Platform;

/// <summary>截图覆盖层的用户动作：取消、确认放入剪贴板、下载保存到文件。</summary>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:48:20</since>
public enum CaptureAction
{
    /// <summary>用户取消截图。</summary>
    Cancel,

    /// <summary>用户确认，PNG 应写入剪贴板。</summary>
    Clipboard,

    /// <summary>用户选择下载，PNG 应保存到本地文件且不写剪贴板。</summary>
    Download
}

/// <summary>一次截图的最终结果：动作、PNG 字节与下载文件完整路径。</summary>
/// <param name="Action">用户选择的动作。</param>
/// <param name="Png">裁剪后的 PNG 字节，取消时为 null。</param>
/// <param name="FilePath">下载保存的完整路径，非下载动作为 null。</param>
/// <author>xiaogui</author>
/// <since>2026-11-30 17:48:22</since>
public sealed record CaptureResult(CaptureAction Action, byte[]? Png, string? FilePath);
