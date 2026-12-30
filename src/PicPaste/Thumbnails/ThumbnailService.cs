using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PicPaste.Core.Library;
using PicPaste.Core.Thumbnails;
using PicPaste.Interop;
using PicPaste.Logging;

namespace PicPaste.Thumbnails;

/// <summary>
/// Thumbnails from the Windows Shell thumbnail provider (IShellItemImageFactory).
/// Using the shell means OneDrive cloud-only files get their thumbnail from OneDrive's own provider
/// without downloading the full file; the full file is only fetched when it is pasted.
///
/// Three levels: in-memory LRU cache → disk cache (%LOCALAPPDATA%\PicPaste\thumbs, PNG files keyed by
/// path + modified time + size) → shell extraction on background STA threads.
/// </summary>
public sealed class ThumbnailService : IDisposable
{
    /// <summary>One size for everything: big enough for the large search grid and the wheel hub at 200% DPI.</summary>
    public const int PixelSize = 256;
    /// <summary>
    /// Memory budget for thumbnails kept ready (about 240 at 256 px). Enough for every wheel cover plus what Search
    /// shows; older ones fall back to the fast disk cache. Capped by bytes so a day of browsing stays small.
    /// </summary>
    private const long MemoryBudgetBytes = 64L * 1024 * 1024;
    private const int WorkerCount = 2;

    private readonly Dispatcher _ui;
    private readonly string _diskFolder;
    private readonly Dictionary<string, LinkedListNode<(string Key, BitmapSource Image)>> _memory = new();
    private readonly LinkedList<(string Key, BitmapSource Image)> _lru = new();
    private long _memoryBytes;
    private readonly object _memGate = new();
    private readonly BlockingCollection<Request> _queue = new(new ConcurrentStack<Request>()); // newest first: what's on screen now
    private readonly ConcurrentDictionary<string, List<Action<BitmapSource?>>> _pending = new();
    private readonly List<Thread> _workers = new();

    private sealed record Request(LibraryItem Item, ThumbnailCacheKey Key);

    public ThumbnailService(Dispatcher ui, string diskFolder)
    {
        _ui = ui;
        _diskFolder = diskFolder;
        Directory.CreateDirectory(diskFolder);
        for (int i = 0; i < WorkerCount; i++)
        {
            // Shell thumbnail providers expect an STA COM apartment.
            var t = new Thread(WorkerLoop) { IsBackground = true, Name = "Thumbnails" + i, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            _workers.Add(t);
        }
    }

    /// <summary>Placeholder shown while a thumbnail loads, or when none can be made.</summary>
    public static ImageSource? Placeholder => null;

    public static ThumbnailCacheKey KeyFor(LibraryItem item) => new(item.FullPath, item.ModifiedUtc, item.Size, PixelSize);

    /// <summary>Returns the thumbnail if it's already in memory (instant), otherwise null; marks it recently used.</summary>
    public BitmapSource? TryGetCached(LibraryItem item) => Lookup(item, promote: true);

    /// <summary>
    /// Like <see cref="TryGetCached"/> but without marking it used. For filling whole grids, so listing the library
    /// doesn't reorder the cache and push the wheel's covers out.
    /// </summary>
    public BitmapSource? PeekCached(LibraryItem item) => Lookup(item, promote: false);

    private BitmapSource? Lookup(LibraryItem item, bool promote)
    {
        var key = KeyFor(item).MemoryKey;
        lock (_memGate)
        {
            if (!_memory.TryGetValue(key, out var node)) return null;
            if (promote)
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
            }
            return node.Value.Image;
        }
    }

    /// <summary>
    /// Gets a thumbnail. The callback runs on the UI thread (immediately if cached in memory),
    /// with null if no thumbnail could be made.
    /// </summary>
    public void Get(LibraryItem item, Action<BitmapSource?> onReady)
    {
        var cached = TryGetCached(item);
        if (cached is not null) { onReady(cached); return; }

        var key = KeyFor(item);
        bool first = false;
        _pending.AddOrUpdate(key.MemoryKey,
            _ => { first = true; return new List<Action<BitmapSource?>> { onReady }; },
            (_, list) => { lock (list) list.Add(onReady); return list; });
        if (first) _queue.Add(new Request(item, key));
    }

    /// <summary>Warms the cache for a set of items (e.g. every image on the wheel) so the picker opens instantly.</summary>
    public void Preload(IEnumerable<LibraryItem> items)
    {
        foreach (var item in items)
            if (TryGetCached(item) is null) Get(item, _ => { });
    }

    private void WorkerLoop()
    {
        foreach (var req in _queue.GetConsumingEnumerable())
        {
            BitmapSource? image = null;
            try { image = LoadFromDisk(req.Key) ?? Extract(req.Item, req.Key); }
            catch (Exception ex) { Log.Warn($"Thumbnail failed for {req.Item.FullPath}: {ex.Message}"); }

            if (image is not null) AddToMemory(req.Key.MemoryKey, image);
            if (_pending.TryRemove(req.Key.MemoryKey, out var callbacks))
            {
                _ui.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    List<Action<BitmapSource?>> copy;
                    lock (callbacks) copy = new(callbacks);
                    foreach (var cb in copy)
                        try { cb(image); } catch (Exception ex) { Log.Error("Thumbnail callback failed", ex); }
                });
            }
        }
    }

    private void AddToMemory(string key, BitmapSource image)
    {
        lock (_memGate)
        {
            if (_memory.ContainsKey(key)) return;
            var node = _lru.AddFirst((key, image));
            _memory[key] = node;
            _memoryBytes += BytesOf(image);
            while (_memoryBytes > MemoryBudgetBytes && _lru.Count > 1)
            {
                var last = _lru.Last!;
                _memoryBytes -= BytesOf(last.Value.Image);
                _memory.Remove(last.Value.Key);
                _lru.RemoveLast();
            }
        }
    }

    private static long BytesOf(BitmapSource image) => (long)image.PixelWidth * image.PixelHeight * 4;

    private BitmapSource? LoadFromDisk(ThumbnailCacheKey key)
    {
        var path = Path.Combine(_diskFolder, key.FileName);
        if (!File.Exists(path)) return null;
        try
        {
            using var fs = File.OpenRead(path);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = fs;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            try { File.Delete(path); } catch { }
            return null;
        }
    }

    private BitmapSource? Extract(LibraryItem item, ThumbnailCacheKey key)
    {
        // THUMBNAILONLY: a real thumbnail, never the generic file-type icon. For cloud-only files the OneDrive
        // provider serves its own cached/cloud thumbnail rather than downloading the file.
        var bmp = ShellThumbnail(item.FullPath, Native.SIIGBF_THUMBNAILONLY | Native.SIIGBF_BIGGERSIZEOK)
                  ?? (item.IsCloudOnly ? null : DecodeDirect(item.FullPath));
        if (bmp is null) return null;

        // Save to disk cache (ignore failures: the cache is only an optimisation).
        try
        {
            var path = Path.Combine(_diskFolder, key.FileName);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        catch { }
        return bmp;
    }

    /// <summary>Fallback for local files when the shell has no thumbnail (e.g. WebP without a shell extension).</summary>
    private static BitmapSource? DecodeDirect(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = PixelSize;
            img.StreamSource = fs;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception ex)
        {
            Log.Warn($"Can't read image {path}: {ex.Message}");
            return null;
        }
    }

    private static BitmapSource? ShellThumbnail(string path, int flags)
    {
        var iid = typeof(Native.IShellItemImageFactory).GUID;
        if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var factory) != 0 || factory is null)
            return null;
        IntPtr hbmp = IntPtr.Zero;
        try
        {
            if (factory.GetImage(new Native.SIZE { cx = PixelSize, cy = PixelSize }, flags, out hbmp) != 0 || hbmp == IntPtr.Zero)
                return null;
            return HBitmapToSource(hbmp);
        }
        finally
        {
            if (hbmp != IntPtr.Zero) Native.DeleteObject(hbmp);
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// Copies a 32-bit HBITMAP into a frozen WPF bitmap, keeping the alpha channel
    /// (Imaging.CreateBitmapSourceFromHBitmap would drop it and give black backgrounds).
    /// </summary>
    private static BitmapSource? HBitmapToSource(IntPtr hbmp)
    {
        if (Native.GetObject(hbmp, Marshal.SizeOf<Native.BITMAP>(), out var bm) == 0) return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0) return null;

        var header = new Native.BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h,          // negative = top-down rows
            biPlanes = 1,
            biBitCount = 32,
        };
        var pixels = new byte[w * h * 4];
        var hdc = Native.GetDC(IntPtr.Zero);
        try
        {
            var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                if (Native.GetDIBits(hdc, hbmp, 0, (uint)h, handle.AddrOfPinnedObject(), ref header, 0) == 0) return null;
            }
            finally { handle.Free(); }
        }
        finally { Native.ReleaseDC(IntPtr.Zero, hdc); }

        // Some providers return 32-bit images with an empty alpha channel: treat those as opaque.
        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) { hasAlpha = true; break; }
        var format = hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;

        var src = BitmapSource.Create(w, h, 96, 96, format, null, pixels, w * 4);
        src.Freeze();
        return src;
    }

    public void Dispose() => _queue.CompleteAdding();
}
