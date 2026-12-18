using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PicPaste.Logging;

namespace PicPaste.Thumbnails;

/// <summary>
/// Plays an animated GIF in one WPF Image. Only the selected GIF plays; everything else shows its still thumbnail.
/// Frames are composited once (handling frame offsets and the common disposal modes) and then cycled with a timer.
/// Cloud-only files are never animated, so selecting one doesn't download it.
/// </summary>
public sealed class GifPlayer
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private Image? _target;
    private ImageSource? _restore;
    private List<(BitmapSource Frame, TimeSpan Delay)> _frames = new();
    private int _index;
    private static readonly Dictionary<string, List<(BitmapSource, TimeSpan)>> Cache = new(StringComparer.OrdinalIgnoreCase);

    public GifPlayer()
    {
        _timer.Tick += (_, _) => Advance();
    }

    /// <summary>Starts playing the GIF in the given Image (stopping whatever played before).</summary>
    public void Play(Image target, string path)
    {
        Stop();
        var frames = LoadFrames(path);
        if (frames is null || frames.Count < 2) return;
        _target = target;
        _restore = target.Source;
        _frames = frames;
        _index = 0;
        target.Source = frames[0].Frame;
        _timer.Interval = frames[0].Delay;
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        // Only put the still back if the Image is still showing our animation (it may have been reused for another item).
        if (_target is not null && _frames.Exists(f => ReferenceEquals(f.Frame, _target.Source))) _target.Source = _restore;
        _frames = new();
        _target = null;
        _restore = null;
    }

    private void Advance()
    {
        if (_target is null || _frames.Count == 0) { _timer.Stop(); return; }
        _index = (_index + 1) % _frames.Count;
        _target.Source = _frames[_index].Frame;
        _timer.Interval = _frames[_index].Delay;
    }

    private static List<(BitmapSource Frame, TimeSpan Delay)>? LoadFrames(string path)
    {
        if (Cache.TryGetValue(path, out var cached)) return cached;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count < 2) return null;

            int width = decoder.Frames[0].PixelWidth, height = decoder.Frames[0].PixelHeight;
            if (decoder.Metadata is BitmapMetadata md)
            {
                width = Math.Max(width, ReadUShort(md, "/logscrdesc/Width"));
                height = Math.Max(height, ReadUShort(md, "/logscrdesc/Height"));
            }

            var result = new List<(BitmapSource, TimeSpan)>();
            BitmapSource? previous = null;
            int prevDisposal = 0;
            Int32Rect prevRect = default;
            foreach (var frame in decoder.Frames)
            {
                var meta = frame.Metadata as BitmapMetadata;
                int left = ReadUShort(meta, "/imgdesc/Left"), top = ReadUShort(meta, "/imgdesc/Top");
                int delayCs = ReadUShort(meta, "/grctlext/Delay");
                int disposal = ReadByte(meta, "/grctlext/Disposal");

                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    if (previous is not null && prevDisposal != 2) dc.DrawImage(previous, new Rect(0, 0, width, height));
                    else if (previous is not null && prevDisposal == 2)
                    {
                        // Disposal 2: clear the previous frame's area to transparent.
                        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude,
                            new RectangleGeometry(new Rect(0, 0, width, height)),
                            new RectangleGeometry(new Rect(prevRect.X, prevRect.Y, prevRect.Width, prevRect.Height))));
                        dc.DrawImage(previous, new Rect(0, 0, width, height));
                        dc.Pop();
                    }
                    dc.DrawImage(frame, new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
                }
                var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);
                rtb.Freeze();

                // Disposal 3 ("restore previous") keeps the old canvas for the next frame.
                if (disposal != 3) previous = rtb;
                prevDisposal = disposal;
                prevRect = new Int32Rect(left, top, frame.PixelWidth, frame.PixelHeight);

                var delay = TimeSpan.FromMilliseconds(delayCs <= 1 ? 100 : delayCs * 10); // browsers treat 0/1 as 100 ms
                result.Add((rtb, delay));
            }
            if (Cache.Count > 20) Cache.Clear();
            Cache[path] = result;
            return result;
        }
        catch (Exception ex)
        {
            Log.Warn($"Can't animate {path}: {ex.Message}");
            return null;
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
