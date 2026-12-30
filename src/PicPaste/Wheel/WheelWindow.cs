using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PicPaste.Core.Layout;
using PicPaste.Core.Picker;
using PicPaste.Core.Wheel;
using PicPaste.Hotkey;
using PicPaste.Interop;
using PicPaste.Logging;
using PicPaste.Theme;
using PicPaste.Thumbnails;

namespace PicPaste.Wheel;

/// <summary>
/// The radial picker popup. Created once at startup and shown/hidden (never re-created) so it appears instantly.
///
/// Hold: keep the hotkey down, flick toward a slice, scroll to choose the image, release to paste
///       (release in the dead zone = cancel). The cursor is kept inside the wheel while holding.
/// Tap:  press+release under 250 ms and the wheel stays open: click a slice, or use 1–8 / ↑↓ / ←→ / scroll,
///       Enter pastes, Esc or clicking outside cancels.
/// </summary>
public sealed class WheelWindow : Window, IPicker
{
    private const double Margin_ = 36;   // room for a grown slice (x1.06) plus its glow around the 440 px disc
    private static readonly double WindowSize = WheelView.Diameter + Margin_ * 2;

    private readonly AppServices _app;
    private readonly WheelView _view = new();
    private readonly Grid _root;
    private readonly ScaleTransform _openScale = new(1, 1);
    private readonly DispatcherTimer _cursorTimer;
    private readonly HotkeyReleaseWatcher _release;
    private readonly WheelInteraction _interaction = new();
    private readonly GifPlayer _gif = new();

    private IReadOnlyList<ResolvedSlice> _slices = Array.Empty<ResolvedSlice>();
    private int[] _positions = Array.Empty<int>();
    private PickerContext? _ctx;
    private Native.POINT _lastCursor;
    private bool _keyboardChoice;
    private bool _pasting;
    /// <summary>Windows "Text size" factor applied to the whole wheel (capped at 130% so it fits on screen).</summary>
    private double _textScale = 1.0;
    /// <summary>True when the wheel, library or Pinned/Recent changed since the slices were last built.</summary>
    private bool _dirty = true;
    private int _opens;
    /// <summary>Counts opens, so a paste that finishes late never closes a wheel that was opened again since.</summary>
    private int _openId;

    /// <summary>
    /// What the empty centre says. The first line is the basic how-to; the rest are real, useful moves, one per
    /// open, so the wheel teaches its shortcuts over the first few days without a manual.
    /// </summary>
    private static readonly string[] IdleTips =
    {
        "Point at a slice.\nScroll for more · Esc",
        "Tip: press 1–8\nto jump to a slice",
        "Tip: scroll to flip\nthrough a slice",
        "Point at a slice.\nScroll for more · Esc",
        "Tip: tap the hotkey and\nthe wheel stays open",
        "Tip: right-click a slice\nto edit the wheel",
    };

    public WheelWindow(AppServices app)
    {
        _app = app;
        Title = "PicPaste wheel";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;   // we activate explicitly in Open()
        Width = WindowSize;
        Height = WindowSize;
        // The Fluent theme may give windows a backdrop; this popup draws its own translucent disc.
        Focusable = true;

        _root = new Grid { RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _openScale };
        _view.HorizontalAlignment = HorizontalAlignment.Center;
        _view.VerticalAlignment = VerticalAlignment.Center;
        _root.Children.Add(_view);
        Content = _root;

        _view.SliceClicked += OnSliceClicked;
        _view.SliceRightClicked += OnSliceRightClicked;

        _cursorTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
        _cursorTimer.Tick += (_, _) => PollCursor();
        _release = new HotkeyReleaseWatcher(Dispatcher);
        _release.Released += OnHotkeyReleased;

        Deactivated += (_, _) => { if (IsOpen && !_pasting) Close(); };
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += (_, e) => { e.Handled = true; if (!_pasting) CycleImage(e.Delta < 0 ? 1 : -1); };

        // Rebuild when the wheel, library or Pinned/Recent change while it's open (rare, but keeps it honest);
        // otherwise just remember to rebuild on the next open.
        _app.Wheel.Changed += () => { _dirty = true; if (IsOpen && !_pasting) Rebuild(); };
        _app.Library.Changed += _ => _dirty = true;
        _app.Usage.Changed += () => _dirty = true;
    }

    public bool IsOpen { get; private set; }

    /// <summary>Alt+F4 etc. must never really close this window: it is reused for the app's whole life.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!App.IsShuttingDown) { e.Cancel = true; Close(); }
        base.OnClosing(e);
    }

    /// <summary>
    /// Shows the window once off-screen at startup (without activating it) so the first real open is fast:
    /// the window handle, layered surface and JIT-compiled code are all ready.
    /// </summary>
    public void WarmUp()
    {
        Rebuild();
        Left = -10000;
        Top = -10000;
        Opacity = 0;
        Show();
        Hide();
        Opacity = 1;
    }

    // ------------------------------------------------------------------ open / close

    public void Open(PickerContext context)
    {
        var started = DateTime.UtcNow;
        _ctx = context;
        _app.Library.RefreshIfStale();
        if (_dirty) Rebuild(); else ResetToCovers();   // nothing changed: reuse the slices already drawn

        // Follow Windows "Text size" (the wheel scales as a whole, capped at 130%).
        _textScale = Math.Min(TextScale.Factor, 1.3);
        Width = Height = WindowSize * _textScale;
        _view.LayoutTransform = new ScaleTransform(_textScale, _textScale);

        // Place centred on the cursor, fully on the cursor's monitor.
        var cursor = WindowPlacer.Cursor();
        var monitor = WindowPlacer.MonitorAt(cursor);
        int size = (int)Math.Round(WindowSize * _textScale * monitor.Scale);
        var rect = ScreenPlacement.CenterOn(cursor.X, cursor.Y, size, size, monitor.WorkArea);
        WindowPlacer.MoveTo(this, rect);

        _lastCursor = cursor;
        _keyboardChoice = false;
        _pasting = false;
        _view.ResetLight();
        _view.ResetHubMotion();
        _opens++;
        _openId++;
        Opacity = 1;
        IsOpen = true;
        Show();
        WindowPlacer.MoveTo(this, rect);   // again: Show() may restore WPF's own (off-screen warm-up) position
        Activate();
        Focus();
        AnimateOpen();

        _interaction.Start(context.PressedAtUtc);
        _release.Start(_app.Settings.Hotkey);
        WindowPlacer.ClipCursorTo(this);   // hold mode: keep the flick inside the wheel
        _cursorTimer.Start();
        Log.Info($"Wheel opened in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms");
    }

    public new void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _cursorTimer.Stop();
        _release.Stop();
        _gif.Stop();
        _view.ResetLight();
        WindowPlacer.ReleaseCursor();
        Hide();
    }

    private void AnimateOpen()
    {
        if (!ThemeService.AnimationsEnabled)
        {
            // Clear anything a previous send-off left behind, then show at full size at once.
            _root.BeginAnimation(OpacityProperty, null);
            _openScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _openScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _root.Opacity = 1; _openScale.ScaleX = _openScale.ScaleY = 1;
            return;
        }
        var d = new Duration(TimeSpan.FromMilliseconds(110));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
        _openScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1, d) { EasingFunction = ease });
        _openScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, d) { EasingFunction = ease });
    }

    /// <summary>Resolves the slices from the current wheel/library/usage and redraws.</summary>
    private void Rebuild()
    {
        _dirty = false;
        // No disk checks here (`_ => false`): this runs when the hotkey is pressed, and a pinned or recent image on a
        // disconnected share would otherwise hang the open while Windows waits for the network.
        _slices = WheelResolver.Resolve(_app.Wheel.Layout, _app.Library.Snapshot, _app.Usage.Data, _ => false);
        _positions = _slices.Select(s => Math.Min(s.CoverIndex, Math.Max(0, s.Images.Count - 1))).ToArray();

        var visuals = new List<SliceVisualData>();
        for (int i = 0; i < _slices.Count; i++)
        {
            var s = _slices[i];
            visuals.Add(new SliceVisualData
            {
                Label = s.Label,
                Count = s.Images.Count,
                Position = _positions[i],
                IsPlaceholder = s.IsEmpty,
                Image = ThumbOf(i, _positions[i]),
            });
        }
        _view.SetSlices(visuals);
        ShowHub();
    }

    /// <summary>Back to how a fresh open looks: no highlight, every slice showing its cover.</summary>
    private void ResetToCovers()
    {
        for (int i = 0; i < _slices.Count; i++)
        {
            int cover = Math.Min(_slices[i].CoverIndex, Math.Max(0, _slices[i].Images.Count - 1));
            if (_positions[i] == cover) continue;
            _positions[i] = cover;
            _view.UpdateSliceImage(i, ThumbOf(i, cover), cover);
        }
        _view.SetHighlight(-1);
        ShowHub();
    }

    /// <summary>Thumbnail for slice i, image k. Returns the cached one or null, and fills it in when ready.</summary>
    private ImageSource? ThumbOf(int sliceIndex, int imageIndex)
    {
        var images = _slices[sliceIndex].Images;
        if (imageIndex < 0 || imageIndex >= images.Count || images[imageIndex].Item is not { } item) return null;
        var cached = _app.Thumbs.TryGetCached(item);
        if (cached is not null) return cached;
        var slices = _slices;
        _app.Thumbs.Get(item, bmp =>
        {
            if (bmp is null || !ReferenceEquals(slices, _slices)) return;
            if (_positions[sliceIndex] == imageIndex)
            {
                _view.UpdateSliceImage(sliceIndex, bmp, imageIndex);
                if (_view.Highlight == sliceIndex) ShowHub();
            }
        });
        return null;
    }

    // ------------------------------------------------------------------ highlighting

    private void PollCursor()
    {
        var p = WindowPlacer.Cursor();
        bool moved = p.X != _lastCursor.X || p.Y != _lastCursor.Y;
        _lastCursor = p;
        if (!moved) return;

        var (cx, cy) = WindowPlacer.CenterOf(this);
        double scale = WindowPlacer.ScaleOf(this) * _textScale;   // screen pixels per wheel unit
        double dx = (p.X - cx) / scale, dy = (p.Y - cy) / scale;
        int slice = WheelGeometry.SliceAt(dx, dy, _slices.Count, _view.DeadZone);

        // Mouse movement outside the dead zone picks a slice. Back in the dead zone clears it,
        // unless the slice was picked with the keyboard and the mouse is just drifting near the middle.
        if (slice >= 0)
        {
            _keyboardChoice = false;
            _view.PointAt(WheelGeometry.AngleDegrees(dx, dy));   // the flick light tracks the hand continuously
            SetHighlight(slice);
        }
        else if (!_keyboardChoice)
        {
            _view.PointNone();
            SetHighlight(-1);
        }
    }

    private void SetHighlight(int index)
    {
        if (index == _view.Highlight) return;
        _view.SetHighlight(index);
        ShowHub();
    }

    private void ShowHub()
    {
        _gif.Stop();
        int i = _view.Highlight;
        if (i < 0 || i >= _slices.Count)
        {
            // Nothing highlighted: the centre teaches the wheel instead of sitting empty.
            bool allEmpty = _slices.All(s => s.IsEmpty);
            _view.SetHub(null, "", "", "", allEmpty
                ? "No images yet.\nRight-click to edit the wheel."
                : IdleTips[_opens % IdleTips.Length]);
            return;
        }
        var s = _slices[i];
        if (s.IsEmpty)
        {
            _view.SetHub(null, "", s.Label, "", "Empty slice.\nClick to add images.");
            return;
        }
        int pos = _positions[i];
        var img = s.Images[pos];
        _view.SetHub(ThumbOf(i, pos), img.Name, s.Label, $"{pos + 1} / {s.Images.Count}");
        if (img.Item is { IsGif: true, IsCloudOnly: false }) _gif.Play(_view.HubImage, img.Path);
    }

    private void CycleImage(int delta)
    {
        int i = _view.Highlight;
        if (i < 0 || i >= _slices.Count || _slices[i].Images.Count < 2) return;
        _positions[i] = WheelGeometry.Cycle(_positions[i], delta, _slices[i].Images.Count);
        _view.UpdateSliceImage(i, ThumbOf(i, _positions[i]), _positions[i]);
        ShowHub();
        _view.NudgeHub(delta);
    }

    // ------------------------------------------------------------------ input

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_pasting) { e.Handled = true; return; }   // e.g. a held Enter repeating after the paste started
        var key = e.Key == Key.System ? e.SystemKey : e.Key;   // with Alt held, WPF reports Key.System
        int n = _slices.Count;
        switch (key)
        {
            case >= Key.D1 and <= Key.D8 when key - Key.D1 < n:
                KeyboardHighlight(key - Key.D1); break;
            case >= Key.NumPad1 and <= Key.NumPad8 when key - Key.NumPad1 < n:
                KeyboardHighlight(key - Key.NumPad1); break;
            case Key.Down: KeyboardHighlight(WheelGeometry.Step(_view.Highlight, 1, n)); break;
            case Key.Up: KeyboardHighlight(WheelGeometry.Step(_view.Highlight, -1, n)); break;
            case Key.Right: CycleImage(1); break;
            case Key.Left: CycleImage(-1); break;
            case Key.Enter: PasteHighlighted(); break;
            case Key.Escape: Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void KeyboardHighlight(int index)
    {
        _keyboardChoice = true;
        _view.PointAtSlice(index);   // the light glides round the ring to the chosen slice
        SetHighlight(index);
    }

    private void OnHotkeyReleased(DateTime when)
    {
        if (!IsOpen || _pasting) return;
        var action = _interaction.OnHotkeyReleased(when, HighlightedImage() is not null);
        switch (action)
        {
            case ReleaseAction.StayOpen:
                WindowPlacer.ReleaseCursor();   // tap mode: free the mouse so the person can click outside
                break;
            case ReleaseAction.Paste:
                PasteHighlighted();
                break;
            default:
                Close();
                break;
        }
    }

    private void OnSliceClicked(int index)
    {
        if (_pasting) return;
        if (index >= _slices.Count) return;
        if (_slices[index].IsEmpty)
        {
            // Empty slice: go straight to that slice in the editor, so the next step is obvious.
            Close();
            _app.Commands.OpenWheelEditor(index);
            return;
        }
        SetHighlight(index);
        PasteHighlighted();
    }

    private void OnSliceRightClicked(int index)
    {
        var item = new MenuItem { Header = "Edit wheel…" };
        item.Click += (_, _) => { Close(); _app.Commands.OpenWheelEditor(index); };
        var menu = new ContextMenu { Items = { item }, PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        // The menu takes over: letting go of the hotkey now must not paste, and the mouse must be free to reach it.
        _release.Stop();
        _cursorTimer.Stop();
        WindowPlacer.ReleaseCursor();
        menu.IsOpen = true;
    }

    private bool _sendOffDone;

    /// <summary>
    /// 140 ms: the wheel fades and folds in while the centre image shrinks toward the mouse. Runs in parallel with
    /// the paste (focus goes back to your app at the same time), then the window hides. Off when Windows
    /// animations are off.
    /// </summary>
    private bool PlaySendOff()
    {
        _sendOffDone = false;
        if (!ThemeService.AnimationsEnabled) return false;
        var d = new Duration(TimeSpan.FromMilliseconds(140));
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var p = WindowPlacer.Cursor();
        var (cx, cy) = WindowPlacer.CenterOf(this);
        double scale = WindowPlacer.ScaleOf(this) * _textScale;
        _view.FreezeLight();   // the light stays and fades with the wheel (no one-frame blink)
        _view.SendOff(new Vector((p.X - cx) / scale, (p.Y - cy) / scale), d);
        // The cover lifts at once (linear: half gone by 70 ms) so the spot where the paste lands is visible
        // quickly; the image's shrink-and-travel and the fold keep their accelerating ease-in.
        var fade = new DoubleAnimation(1, 0, d);
        fade.Completed += (_, _) =>
        {
            _sendOffDone = true;
            if (!IsOpen && IsVisible) Hide();
        };
        _root.BeginAnimation(OpacityProperty, fade);
        _openScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.94, d) { EasingFunction = ease });
        _openScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.94, d) { EasingFunction = ease });
        return true;
    }

    private ResolvedImage? HighlightedImage()
    {
        int i = _view.Highlight;
        if (i < 0 || i >= _slices.Count || _slices[i].IsEmpty) return null;
        return _slices[i].Images[_positions[i]];
    }

    private async void PasteHighlighted()
    {
        if (_pasting || HighlightedImage() is not { Item: { } item } || _ctx is null) return;
        int openId = _openId;
        _pasting = true;
        _cursorTimer.Stop();
        _release.Stop();
        _gif.Stop();
        WindowPlacer.ReleaseCursor();
        bool sendOff = PlaySendOff();   // the picked image visibly goes; never delays the paste
        if (!sendOff) Opacity = 0;      // animations off: invisible at once, still focused until the keys are up
        try
        {
            await _app.Paste.PasteAsync(item, _ctx, hideUi: () =>
            {
                if (openId != _openId) return;          // the wheel was opened again meanwhile: leave it alone
                IsOpen = false;
                if (!sendOff || _sendOffDone) Hide();   // else hidden when the send-off finishes
            });
        }
        finally
        {
            _pasting = false;
            if (openId == _openId)
            {
                IsOpen = false;
                Opacity = 1;
                // Let the send-off finish (its Completed handler hides the window) rather than cutting it short.
                if (IsVisible && (!sendOff || _sendOffDone)) Hide();
            }
        }
    }
}
