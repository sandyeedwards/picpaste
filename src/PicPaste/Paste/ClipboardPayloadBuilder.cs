using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PicPaste.Core.Library;
using PicPaste.Core.Paste;
using PicPaste.Interop;

namespace PicPaste.Paste;

/// <summary>
/// Turns an image file into clipboard data according to a <see cref="ClipboardFormatPlan"/>.
/// The decision of WHICH formats to use lives in ClipboardFormatPlan.For (PicPaste.Core) — change it there.
/// This class only knows HOW to produce each format. Safe to run on a background thread.
/// </summary>
public static class ClipboardPayloadBuilder
{
    private static readonly uint PngFormat = Native.RegisterClipboardFormat("PNG");
    private static readonly uint PreferredDropEffect = Native.RegisterClipboardFormat("Preferred DropEffect");

    public static List<ClipboardEntry> Build(LibraryItem item, ClipboardFormatPlan plan)
    {
        var entries = new List<ClipboardEntry>();

        // Reading the file here is what downloads a OneDrive cloud-only file (only when pasting).
        byte[] fileBytes = ReadAllBytesShared(item.FullPath);

        BitmapSource? still = null;
        byte[]? pngBytes = null;
        if (plan.Dib || plan.Png || plan.FileDropAsTempPng)
        {
            still = DecodeFirstFrame(fileBytes);
            pngBytes = item.Extension == ".png" ? fileBytes : EncodePng(still);
        }

        // Order matters a little: apps usually take the first format they understand.
        if (plan.Png && pngBytes is not null) entries.Add(new ClipboardEntry(PngFormat, pngBytes));
        if (plan.Dib && still is not null) entries.Add(new ClipboardEntry(Native.CF_DIBV5, ToDibV5(still)));
        if (plan.FileDrop)
        {
            var dropPath = item.FullPath;
            if (plan.FileDropAsTempPng && pngBytes is not null)
                dropPath = WriteTempPng(item, pngBytes);
            entries.Add(new ClipboardEntry(Native.CF_HDROP, ToHDrop(dropPath)));
            entries.Add(new ClipboardEntry(PreferredDropEffect, BitConverter.GetBytes(1)));   // DROPEFFECT_COPY
        }
        return entries;
    }

    private static byte[] ReadAllBytesShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Decodes the first frame with WIC (this includes the WebP codec built into Windows) as 32-bit BGRA.</summary>
    private static BitmapSource DecodeFirstFrame(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        if (frame.Format != PixelFormats.Bgra32) frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var copy = new WriteableBitmap(frame);   // materialise so the stream can close
        copy.Freeze();
        return copy;
    }

    private static byte[] EncodePng(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// CF_DIBV5: BITMAPV5HEADER (124 bytes) + bottom-up 32-bit BGRA pixels with a real alpha mask, so transparency
    /// survives in apps that read DIBV5. Windows synthesises CF_DIB/CF_BITMAP from this for older apps.
    /// </summary>
    private static byte[] ToDibV5(BitmapSource bmp)
    {
        int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        bmp.CopyPixels(pixels, stride, 0);

        const int headerSize = 124;
        var data = new byte[headerSize + pixels.Length];
        using (var bw = new BinaryWriter(new MemoryStream(data)))
        {
            bw.Write(headerSize);          // bV5Size
            bw.Write(w);                   // bV5Width
            bw.Write(h);                   // bV5Height (positive = bottom-up)
            bw.Write((short)1);            // bV5Planes
            bw.Write((short)32);           // bV5BitCount
            bw.Write(3);                   // bV5Compression = BI_BITFIELDS
            bw.Write(pixels.Length);       // bV5SizeImage
            bw.Write(2835); bw.Write(2835); // 72 DPI in pixels per metre
            bw.Write(0); bw.Write(0);      // ClrUsed, ClrImportant
            bw.Write(0x00FF0000);          // red mask
            bw.Write(0x0000FF00);          // green mask
            bw.Write(0x000000FF);          // blue mask
            bw.Write(unchecked((int)0xFF000000)); // alpha mask
            bw.Write(0x73524742);          // bV5CSType = LCS_sRGB
            bw.Write(new byte[36]);        // endpoints (unused for sRGB)
            bw.Write(0); bw.Write(0); bw.Write(0); // gamma R,G,B
            bw.Write(4);                   // bV5Intent = LCS_GM_IMAGES
            bw.Write(0); bw.Write(0); bw.Write(0); // profile data, size, reserved
        }
        // Flip rows: DIBs are stored bottom-up.
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(pixels, y * stride, data, headerSize + (h - 1 - y) * stride, stride);
        return data;
    }

    /// <summary>CF_HDROP: DROPFILES header (20 bytes, Unicode) followed by a double-null-terminated path list.</summary>
    private static byte[] ToHDrop(string path)
    {
        var files = Encoding.Unicode.GetBytes(path + "\0\0");
        var data = new byte[20 + files.Length];
        BitConverter.GetBytes(20).CopyTo(data, 0);   // pFiles: offset of the list
        BitConverter.GetBytes(1).CopyTo(data, 16);   // fWide = TRUE
        files.CopyTo(data, 20);
        return data;
    }

    /// <summary>Writes a temporary PNG copy (for WEBP/BMP file drops) under %LOCALAPPDATA%\PicPaste\temp.</summary>
    private static string WriteTempPng(LibraryItem item, byte[] png)
    {
        var dir = Path.Combine(AppPaths.TempFolder, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, item.NameWithoutExtension + ".png");
        File.WriteAllBytes(path, png);
        return path;
    }
}
