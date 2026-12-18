namespace PicPaste.Core.Paste;

/// <summary>
/// Which clipboard formats to put on the clipboard for one paste.
/// THIS IS THE ONE PLACE to adjust formats per file type or per target app.
/// </summary>
public sealed record ClipboardFormatPlan
{
    /// <summary>CF_DIBV5: 32-bit bitmap with alpha. Windows synthesises CF_DIB / CF_BITMAP from it for older apps.</summary>
    public bool Dib { get; init; }

    /// <summary>Registered "PNG" format: lossless with transparency; preferred by Office, Chromium, Electron apps.</summary>
    public bool Png { get; init; }

    /// <summary>CF_HDROP file list (+ "Preferred DropEffect" = copy). Lets chat apps upload the real file.</summary>
    public bool FileDrop { get; init; }

    /// <summary>For the file drop, use a temporary PNG copy instead of the original (WEBP / BMP aren't accepted everywhere).</summary>
    public bool FileDropAsTempPng { get; init; }

    /// <summary>For GIFs: the still image formats (Dib/Png) contain only the first frame.</summary>
    public bool StillIsFirstFrame { get; init; }

    /// <summary>
    /// Decides the formats from the file extension and the target app's process name (e.g. "outlook").
    /// </summary>
    public static ClipboardFormatPlan For(string extension, string? targetProcessName)
    {
        var ext = extension.ToLowerInvariant();
        var app = (targetProcessName ?? "").ToLowerInvariant();
        if (app.EndsWith(".exe")) app = app[..^4];

        ClipboardFormatPlan plan = ext switch
        {
            // GIF: the file drop keeps the animation in apps that accept files (Teams, Slack, browsers);
            // the first frame as a still is the fallback for apps that only take bitmaps.
            ".gif" => new() { FileDrop = true, Dib = true, Png = true, StillIsFirstFrame = true },

            // WEBP/BMP: many apps reject these as files, so the file drop points to a temporary PNG.
            ".webp" or ".bmp" => new() { Dib = true, Png = true, FileDrop = true, FileDropAsTempPng = true },

            // PNG/JPG: bitmap + PNG + the original file.
            _ => new() { Dib = true, Png = true, FileDrop = true },
        };

        // ---- Per-app adjustments ----
        // Outlook and Word turn a pasted file drop into an attachment / embedded file object.
        // Leaving the file out makes them paste the image inline instead.
        // (For GIFs this means Outlook/Word get a still image. Remove "or winword" etc. to change.)
        if (app is "outlook" or "olk" or "winword")
            plan = plan with { FileDrop = false };

        return plan;
    }
}
