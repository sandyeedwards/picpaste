using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PicPaste.Logging;
using PicPaste.Theme;

namespace PicPaste.Thumbnails;

/// <summary>
/// Plays an animated GIF in one WPF Image. Only the selected GIF plays; everything else shows its still thumbnail.
///
/// Frames are decoded and composited on a background thread (frame offsets and the common disposal modes), scaled
/// down to thumbnail size, then cycled with a timer on the UI thread. Choosing another image cancels the work in
/// progress. Decoded animations are kept in a small shared cache capped by memory, not by count. Nothing plays
/// when Windows animation effects are off, and cloud-only files are never animated (callers check that).
/// </summary>
public sealed class GifPlayer
{
    /// <summary>Longest side of the played frames: thumbnail size, enough for the wheel hub and Search cells.</summary>
    private const int MaxSide = 256;
    private const int MaxFrames = 300;
    private const long CacheBudgetBytes = 48L * 1024 * 1024;

    private static readonly object CacheLock = new();
    private static readonly LinkedList<(string Path, List<(BitmapSource Frame, TimeSpan Delay)> Frames, long Bytes)> Cache = new();
    private static long _cacheBytes;

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private Image? _target;
    private ImageSource? _restore;
    private List<(BitmapSource Frame, TimeSpan Delay)> _frames = new();
    private int _index;
    private int _generation;   // bumps on every Play/Stop, so late background results are thrown away

    public GifPlayer()
    {
        _timer.Tick += (_, _) => Advance();
    }

    /// <summary>Starts playing the GIF in the given Image (stopping whatever played before). Returns at once.</summary>
    public void Play(Image target, string path)
    {
        Stop();
        if (!ThemeService.AnimationsEnabled) return;   // Windows "Animation effects" off (or high contrast)
        int generation = _generation;

        var cached = FromCache(path);
        if (cached is not null) { Start(target, cached); return; }

        var ui = target.Dispatcher;
        Task.Run(() => LoadFrames(path, () => generation != Volatile.Read(ref _generation)))
            .ContinueWith(t =>
            {
                if (t.Result is not { Count: >= 2 } frames) return;
                AddToCache(path, frames);
                ui.BeginInvoke(() => { if (generation == _generation) Start(target, frames); });
            }, TaskScheduler.Default);
    }

    public void Stop()
    {
        Interlocked.Increment(ref _generation);
        _timer.Stop();
        // Only put the still back if the Image is still showing our animation (it may have been reused for another item).
        if (_target is not null && _frames.Exists(f => ReferenceEquals(f.Frame, _target.Source))) _target.Source = _restore;
        _frames = new();
        _target = null;
        _restore = null;
    }

    private void Start(Image target, List<(BitmapSource Frame, TimeSpan Delay)> frames)
    {
        _target = target;
        _restore = target.Source;
        _frames = frames;
        _index = 0;
        target.Source = frames[0].Frame;
        _timer.Interval = frames[0].Delay;
        _timer.Start();
    }

    private void Advance()
    {
        if (_target is null || _frames.Count == 0) { _timer.Stop(); return; }
        _index = (_index + 1) % _frames.Count;
        _target.Source = _frames[_index].Frame;
        _timer.Interval = _frames[_index].Delay;
    }

    // ------------------------------------------------------------------ decoding (background thread)

    /// <summary>
    /// Decodes and composites every frame onto a full-size canvas held as plain bytes (thread-safe, no WPF
    /// visuals), and keeps a scaled-down copy of each. Returns null for still, damaged or cancelled files.
    /// </summary>
    private static List<(BitmapSource Frame, TimeSpan Delay)>? LoadFrames(string path, Func<bool> cancelled)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // BitmapCacheOption.None: frames are decoded one at a time as we read them, not all up front.
            var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
            if (decoder.Frames.Count < 2) return null;

            int width = decoder.Frames[0].PixelWidth, height = decoder.Frames[0].PixelHeight;
            if (decoder.Metadata is BitmapMetadata md)
            {
                width = Math.Max(width, ReadUShort(md, "/logscrdesc/Width"));
                height = Math.Max(height, ReadUShort(md, "/logscrdesc/Height"));
            }
            if (width <= 0 || height <= 0 || (long)width * height > 4096L * 4096) return null;
            double scale = Math.Min(1.0, (double)MaxSide / Math.Max(width, height));

            var canvas = new byte[width * height * 4];
            var result = new List<(BitmapSource, TimeSpan)>();
            foreach (var frame in decoder.Frames)
            {
                if (cancelled() || result.Count >= MaxFrames) break;
                var meta = frame.Metadata as BitmapMetadata;
                int left = ReadUShort(meta, "/imgdesc/Left"), top = ReadUShort(meta, "/imgdesc/Top");
                int delayCs = ReadUShort(meta, "/grctlext/Delay");
                int disposal = ReadByte(meta, "/grctlext/Disposal");

                BitmapSource src = frame.Format == PixelFormats.Bgra32 ? frame : new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                int fw = src.PixelWidth, fh = src.PixelHeight;
                var pixels = new byte[fw * fh * 4];
                src.CopyPixels(pixels, fw * 4, 0);
                byte[]? before = disposal == 3 ? (byte[])canvas.Clone() : null;   // "restore previous"

                for (int y = 0; y < fh; y++)
                {
                    int cy = top + y;
                    if (cy < 0 || cy >= height) continue;
                    for (int x = 0; x < fw; x++)
                    {
                        int cx = left + x;
                        if (cx < 0 || cx >= width) continue;
                        int s = (y * fw + x) * 4;
                        if (pixels[s + 3] == 0) continue;   // transparent pixel: keep what's underneath
                        Buffer.BlockCopy(pixels, s, canvas, (cy * width + cx) * 4, 4);
                    }
                }

                result.Add((Snapshot(canvas, width, height, scale), TimeSpan.FromMilliseconds(delayCs <= 1 ? 100 : delayCs * 10)));

                if (disposal == 2)
                {
                    // "Restore to background": clear this frame's area to transparent for the next frame.
                    int x0 = Math.Max(0, left), x1 = Math.Min(width, left + fw);
                    for (int y = Math.Max(0, top); y < Math.Min(height, top + fh) && x1 > x0; y++)
                        Array.Clear(canvas, (y * width + x0) * 4, (x1 - x0) * 4);
                }
                else if (before is not null)
                {
                    canvas = before;
                }
            }
            return cancelled() ? null : result;
        }
        catch (Exception ex)
        {
            Log.Warn($"Can't animate {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>A frozen, scaled-down copy of the canvas (safe to hand to the UI thread).</summary>
    private static BitmapSource Snapshot(byte[] canvas, int width, int height, double scale)
    {
        BitmapSource full = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, canvas, width * 4);
        if (scale < 1.0)
        {
            var scaled = new TransformedBitmap(full, new ScaleTransform(scale, scale));
            int sw = scaled.PixelWidth, sh = scaled.PixelHeight;
            var small = new byte[sw * sh * 4];
            scaled.CopyPixels(small, sw * 4, 0);   // materialise once, so playback doesn't rescale every frame
            full = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgra32, null, small, sw * 4);
        }
        full.Freeze();
        return full;
    }

    // ------------------------------------------------------------------ cache (shared, memory-capped LRU)

    private static List<(BitmapSource Frame, TimeSpan Delay)>? FromCache(string path)
    {
        lock (CacheLock)
        {
            for (var node = Cache.First; node is not null; node = node.Next)
            {
                if (!string.Equals(node.Value.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                Cache.Remove(node);
                Cache.AddFirst(node);
                return node.Value.Frames;
            }
            return null;
        }
    }

    private static void AddToCache(string path, List<(BitmapSource Frame, TimeSpan Delay)> frames)
    {
        long bytes = 0;
        foreach (var (frame, _) in frames) bytes += (long)frame.PixelWidth * frame.PixelHeight * 4;
        if (bytes > CacheBudgetBytes / 2) return;   // one huge animation shouldn't push everything else out
        lock (CacheLock)
        {
            Cache.AddFirst((path, frames, bytes));
            _cacheBytes += bytes;
            while (_cacheBytes > CacheBudgetBytes && Cache.Last is { } last)
            {
                _cacheBytes -= last.Value.Bytes;
                Cache.RemoveLast();
            }
        }
    }

    private static int ReadUShort(BitmapMetadata? md, string query)
    {
        try { return md?.GetQuery(query) is ushort v ? v : 0; } catch { return 0; }
    }

    private static int ReadByte(BitmapMetadata? md, string query)
    {
        try { return md?.GetQuery(query) is byte v ? v : 0; } catch { return 0; }
    }
}
