using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using PicPaste.Interop;
using PicPaste.Logging;

namespace PicPaste.Paste;

/// <summary>One clipboard format and its raw bytes.</summary>
public sealed record ClipboardEntry(uint Format, byte[] Data);

/// <summary>
/// Raw Win32 clipboard access. We use the Win32 API directly (not WPF's Clipboard class) because we need exact
/// control over formats, the "keep out of clipboard history" markers, and the sequence number.
/// </summary>
public sealed class ClipboardService
{
    private const long MaxSnapshotBytes = 128L * 1024 * 1024;   // don't try to copy giant clipboards

    private readonly IntPtr _owner;

    /// <summary>Formats Windows uses to keep content out of Win+V history and cloud sync.</summary>
    private static readonly uint ExcludeFromMonitoring = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint CanIncludeInHistory = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint CanUploadToCloud = Native.RegisterClipboardFormat("CanUploadToCloudClipboard");

    /// <param name="owner">A window we own. OpenClipboard(NULL) + EmptyClipboard would make SetClipboardData fail.</param>
    public ClipboardService(IntPtr owner) => _owner = owner;

    public static uint SequenceNumber => Native.GetClipboardSequenceNumber();

    /// <summary>
    /// Replaces the clipboard with the given entries. If <paramref name="temporary"/> is true, the content is
    /// marked so it stays out of clipboard history and cloud clipboard.
    /// Returns the clipboard sequence number after writing (0 on failure).
    /// </summary>
    public uint Write(IReadOnlyList<ClipboardEntry> entries, bool temporary)
    {
        if (!Open()) { Log.Warn("Clipboard is busy (another app has it open)"); return 0; }
        try
        {
            Native.EmptyClipboard();
            foreach (var e in entries) SetData(e.Format, e.Data);
            if (temporary)
            {
                SetData(ExcludeFromMonitoring, BitConverter.GetBytes(0));
                SetData(CanIncludeInHistory, BitConverter.GetBytes(0));
                SetData(CanUploadToCloud, BitConverter.GetBytes(0));
            }
        }
        finally { Native.CloseClipboard(); }
        return SequenceNumber;
    }

    /// <summary>
    /// Copies everything currently on the clipboard that can be copied safely as plain memory.
    /// Skipped: GDI handles (bitmaps, palettes, metafiles), owner-drawn/private formats, and text formats that
    /// Windows synthesises anyway. Returns null if the clipboard couldn't be read.
    /// </summary>
    public List<ClipboardEntry>? Snapshot()
    {
        if (!Open()) return null;
        var list = new List<ClipboardEntry>();
        try
        {
            var formats = new List<uint>();
            for (uint f = Native.EnumClipboardFormats(0); f != 0; f = Native.EnumClipboardFormats(f)) formats.Add(f);
            bool hasUnicode = formats.Contains(Native.CF_UNICODETEXT);
            long total = 0;
            foreach (var f in formats)
            {
                if (!IsSafeToCopy(f, hasUnicode)) continue;
                var h = Native.GetClipboardData(f);
                if (h == IntPtr.Zero) continue;
                var size = (long)(ulong)Native.GlobalSize(h);
                if (size <= 0 || total + size > MaxSnapshotBytes) continue;
                var p = Native.GlobalLock(h);
                if (p == IntPtr.Zero) continue;
                try
                {
                    var bytes = new byte[size];
                    Marshal.Copy(p, bytes, 0, (int)size);
                    list.Add(new ClipboardEntry(f, bytes));
                    total += size;
                }
                finally { Native.GlobalUnlock(h); }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Clipboard snapshot failed: " + ex.Message);
            return null;
        }
        finally { Native.CloseClipboard(); }
        return list;
    }

    private static bool IsSafeToCopy(uint f, bool hasUnicode)
    {
        if (f is Native.CF_BITMAP or Native.CF_METAFILEPICT or Native.CF_PALETTE or Native.CF_ENHMETAFILE
            or Native.CF_OWNERDISPLAY or Native.CF_DSPBITMAP or Native.CF_DSPMETAFILEPICT or Native.CF_DSPENHMETAFILE)
            return false;
        if (f is >= Native.CF_PRIVATEFIRST and <= Native.CF_PRIVATELAST) return false;
        if (f is >= Native.CF_GDIOBJFIRST and <= Native.CF_GDIOBJLAST) return false;
        if (hasUnicode && f is Native.CF_TEXT or Native.CF_OEMTEXT) return false;   // synthesised from Unicode
        if (f == ExcludeFromMonitoring || f == CanIncludeInHistory || f == CanUploadToCloud) return false;
        // OLE bookkeeping formats point at a COM data object inside the other app; copying the bytes would
        // restore a dangling reference, so leave them out (the real data formats are still restored).
        if (f >= 0xC000)
        {
            var name = new System.Text.StringBuilder(128);
            Native.GetClipboardFormatName(f, name, name.Capacity);
            if (name.ToString() is "DataObject" or "Ole Private Data" or "OlePrivateData") return false;
        }
        return true;
    }

    private bool Open()
    {
        // Other apps (and clipboard managers) open the clipboard briefly: retry for ~0.5 s.
        for (int i = 0; i < 25; i++)
        {
            if (Native.OpenClipboard(_owner)) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    private static void SetData(uint format, byte[] data)
    {
        var h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)Math.Max(1, data.Length));
        if (h == IntPtr.Zero) return;
        var p = Native.GlobalLock(h);
        try { Marshal.Copy(data, 0, p, data.Length); }
        finally { Native.GlobalUnlock(h); }
        // On success the system owns the memory; on failure we must free it.
        if (Native.SetClipboardData(format, h) == IntPtr.Zero) Native.GlobalFree(h);
    }
}
