using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using PicPaste.Core.Wheel;

namespace PicPaste.Wheel;

/// <summary>What one slice shows.</summary>
public sealed class SliceVisualData
{
    public string Label { get; init; } = "";
    public ImageSource? Image { get; set; }
    public int Count { get; init; }
    public int Position { get; set; }
    public bool IsPlaceholder { get; init; }
}

/// <summary>
/// Draws the radial wheel: a translucent disc, 4–8 wedge slices (cover thumbnail, label, dots for how many
/// images the slice holds), and a centre hub with a large preview of the highlighted image.
/// An original design: rounded wedges with small gaps, soft accent glow on the highlighted slice.
/// Used by both the popup wheel and the wheel editor's live preview.
/// </summary>
public sealed class WheelView : Canvas
{
    public const double Diameter = 440;
    public const double Radius = Diameter / 2;
    public const double HubRadius = 92;
    private const double RingInner = HubRadius + 6;
    private const double GapDegrees = 1.6;
    /// <summary>Where each slice's cover + label + dots group is centred (middle of the ring).</summary>
    private const double ContentRadius = 154;

    private readonly List<SliceGroup> _slices = new();
    private readonly Image _hubImage;
    private readonly TextBlock _hubName;
    private readonly TextBlock _hubInfo;
    /// <summary>Holds the two hub labels. Created ONCE and re-added on every rebuild (a WPF element can only
    /// have one parent, so the labels must never be put into a second, new panel).</summary>
    private readonly StackPanel _hubTexts = new() { Width = 150 };
    private readonly TextBlock _hubHint;
    /// <summary>Invisible text that screen readers read out when the highlighted slice or image changes.</summary>
    private readonly TextBlock _announce = PicPaste.Interop.Announcer.CreateLiveRegion();
    private int _highlight = -1;

    /// <summary>Read hub changes out to screen readers (the real wheel). Off for the editor's preview.</summary>
    public bool AnnounceChanges { get; set; } = true;

    // ---- Flick light: a soft accent beam that follows the mouse around the ring --------------
    private readonly Path _light = new() { IsHitTestVisible = false, Opacity = 0 };
    private readonly RotateTransform _lightRotate = new(0, Radius, Radius);
    private double _lightAngle, _lightTarget, _lightOpacityTarget;
    private bool _lightRendering;
    private TimeSpan _lastFrame;

    private sealed class SliceGroup
    {
        public required Canvas Root;
        public required Path Wedge;
        public required Border Thumb;
        public required Image ThumbImage;
        public required TextBlock Plus;
        public required TextBlock Label;
        public required StackPanel Dots;
        public required SliceVisualData Data;
    }

    public WheelView()
    {
        Width = Diameter;
        Height = Diameter;
        ClipToBounds = false;
        Background = Brushes.Transparent;   // so the whole disc area receives mouse events
        System.Windows.Automation.AutomationProperties.SetName(this,
            "Image wheel. Point at a slice or press 1 to 8, scroll or use the arrow keys to flip through its images, Enter pastes, Escape closes.");

        var disc = new Ellipse { Width = Diameter, Height = Diameter, StrokeThickness = 1 };
        disc.SetResourceReference(Shape.FillProperty, "PP.SurfaceTranslucent");
        disc.SetResourceReference(Shape.StrokeProperty, "PP.Border");
        Children.Add(disc);

        // The beam is drawn pointing up and turned with _lightRotate. A horizontal opacity mask makes it brightest
        // on its centre line and fade out sideways, so it reads as light, not as a second highlight shape.
        _light.SetResourceReference(Shape.FillProperty, "PP.Accent");
        _light.RenderTransform = _lightRotate;
        _light.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.0),
                new GradientStop(Color.FromArgb(150, 0, 0, 0), 0.5),
                new GradientStop(Color.FromArgb(0, 0, 0, 0), 1.0),
            },
        };

        // Hub (drawn last, on top of the slices).
        _hubImage = new Image { Width = 92, Height = 92, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(_hubImage, BitmapScalingMode.HighQuality);
        _hubName = MakeText(12, FontWeights.SemiBold, "PP.Text", 150);
        _hubInfo = MakeText(12, FontWeights.Normal, "PP.SubText", 150);
        _hubName.TextAlignment = TextAlignment.Center;
        _hubInfo.TextAlignment = TextAlignment.Center;
        _hubTexts.Children.Add(_hubName);
        _hubTexts.Children.Add(_hubInfo);
        _hubHint = MakeText(12, FontWeights.Normal, "PP.SubText", 140);
        _hubHint.TextWrapping = TextWrapping.Wrap;
        _hubHint.TextAlignment = TextAlignment.Center;
    }

    /// <summary>Raised when a slice is clicked (left button): slice index.</summary>
    public event Action<int>? SliceClicked;
    /// <summary>Raised when a slice is right-clicked: slice index.</summary>
    public event Action<int>? SliceRightClicked;

    /// <summary>Distance from the centre (in DIPs) inside which nothing is selected.</summary>
    public double DeadZone => 38;

    public int SliceCount => _slices.Count;
    public int Highlight => _highlight;

    /// <summary>Rebuilds all slices.</summary>
    public void SetSlices(IReadOnlyList<SliceVisualData> slices)
    {
        Children.RemoveRange(1, Children.Count - 1);
        _slices.Clear();
        _highlight = -1;
        int n = slices.Count;
        if (n > 0)
        {
            // Beam a little wider than one slice, across the ring (under the covers and labels).
            double half = 360.0 / n * 0.75;
            _light.Data = Wedge(-half, half, RingInner, Radius - 4);
            Children.Add(_light);
        }
        for (int i = 0; i < n; i++)
        {
            var g = BuildSlice(i, n, slices[i]);
            _slices.Add(g);
            Children.Add(g.Root);
            UpdateSliceImage(i, slices[i].Image, slices[i].Position);
        }
        AddHub();
        SetHub(null, "", "", "");
    }

    /// <summary>Highlights one slice (grows slightly + accent glow), or none with -1.</summary>
    public void SetHighlight(int index)
    {
        if (index == _highlight) return;
        if (_highlight >= 0 && _highlight < _slices.Count) ApplyStyle(_slices[_highlight], false);
        _highlight = index;
        if (index >= 0 && index < _slices.Count)
        {
            ApplyStyle(_slices[index], true);
            // Bring to front so the grown slice overlaps its neighbours, but keep the hub on top.
            var root = _slices[index].Root;
            Children.Remove(root);
            Children.Insert(Children.Count - 5, root);   // hub, image, texts, hint and the live region stay on top
        }
    }

    /// <summary>Updates the image a slice shows (when scrolling through it).</summary>
    public void UpdateSliceImage(int index, ImageSource? image, int position)
    {
        if (index < 0 || index >= _slices.Count) return;
        var g = _slices[index];
        g.Data.Image = image;
        g.Data.Position = position;
        g.ThumbImage.Source = image;
        g.Plus.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        BuildDots(g);
    }

    /// <summary>Centre hub: big preview, file name, slice name and "2 / 7".</summary>
    public void SetHub(ImageSource? image, string fileName, string sliceName, string position, string? hint = null)
    {
        _hubImage.Source = image;
        _hubName.Text = fileName;
        _hubInfo.Text = string.IsNullOrEmpty(position) ? sliceName : $"{sliceName}  ·  {position}";
        _hubHint.Text = hint ?? "";
        _hubHint.Visibility = string.IsNullOrEmpty(hint) ? Visibility.Collapsed : Visibility.Visible;
        _hubImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;

        string spoken = !string.IsNullOrEmpty(fileName)
            ? $"{sliceName}: {fileName}{(string.IsNullOrEmpty(position) ? "" : ", " + position.Replace(" / ", " of "))}"
            : string.IsNullOrEmpty(sliceName) ? (hint ?? "").Replace("\n", " ") : $"{sliceName}. {(hint ?? "").Replace("\n", " ")}";
        if (AnnounceChanges) PicPaste.Interop.Announcer.Announce(_announce, spoken);
    }

    public void SetHubImage(ImageSource? image)
    {
        _hubImage.Source = image;
        _hubImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public Image HubImage => _hubImage;

    /// <summary>Which slice a point (relative to this control) is over, or -1 in the hub / dead zone.</summary>
    public int SliceAtPoint(Point p, double deadZone = HubRadius)
    {
        if (_slices.Count == 0) return -1;
        return WheelGeometry.SliceAt(p.X - Radius, p.Y - Radius, _slices.Count, deadZone);
    }

    // ------------------------------------------------------------------ flick light

    /// <summary>The mouse points in this direction (degrees, 0 = up, clockwise) outside the dead zone.</summary>
    public void PointAt(double angleDegrees) => SetLight(angleDegrees, 1);

    /// <summary>A slice was chosen with the keyboard: the light settles on its centre line.</summary>
    public void PointAtSlice(int index)
    {
        if (index < 0 || index >= _slices.Count) { PointNone(); return; }
        SetLight(PicPaste.Core.Wheel.WheelGeometry.SliceCenterAngle(index, _slices.Count), 1);
    }

    /// <summary>The mouse is back in the middle (or the wheel closed): the light fades out where it is.</summary>
    public void PointNone() => SetLight(_lightTarget, 0);

    /// <summary>Stops the light where it is (paste send-off): it then fades out with the rest of the wheel.</summary>
    public void FreezeLight() => StopLight();

    /// <summary>Hides the light at once (when the wheel opens again).</summary>
    public void ResetLight()
    {
        StopLight();
        _lightOpacityTarget = 0;
        _light.Opacity = 0;
    }

    private void SetLight(double angle, double opacity)
    {
        bool wasDark = _light.Opacity < 0.02;
        _lightTarget = angle;
        _lightOpacityTarget = opacity;
        if (!Theme.ThemeService.AnimationsEnabled)
        {
            // Windows animations off (or high contrast): no moving light; the slice highlight carries the state.
            _light.Opacity = 0;
            return;
        }
        if (wasDark && opacity > 0) { _lightAngle = angle; _lightRotate.Angle = angle; }   // appear in place, don't sweep in
        if (!_lightRendering)
        {
            _lightRendering = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnLightFrame;
        }
    }

    /// <summary>One frame of the light: ease toward the pointer; stop redrawing once it has settled.</summary>
    private void OnLightFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = _lastFrame == TimeSpan.Zero ? 1.0 / 60 : Math.Min(0.05, (now - _lastFrame).TotalSeconds);
        if (dt <= 0) return;   // WPF can report the same frame twice
        _lastFrame = now;

        _lightAngle = PicPaste.Core.Wheel.WheelMotion.ApproachAngle(_lightAngle, _lightTarget, dt);
        _lightRotate.Angle = _lightAngle;
        // Fade in quickly, fade out a touch slower so the light doesn't flicker when the mouse crosses the middle.
        double tau = _lightOpacityTarget > _light.Opacity ? 0.03 : 0.06;
        _light.Opacity = PicPaste.Core.Wheel.WheelMotion.Approach(_light.Opacity, _lightOpacityTarget, dt, tau);

        bool settled = Math.Abs(PicPaste.Core.Wheel.WheelMotion.ShortestDelta(_lightAngle, _lightTarget)) < 0.1 &&
                       Math.Abs(_light.Opacity - _lightOpacityTarget) < 0.01;
        if (settled)
        {
            _lightRotate.Angle = _lightTarget;
            _light.Opacity = _lightOpacityTarget;
            StopLight();
        }
    }

    private void StopLight()
    {
        if (!_lightRendering) return;
        _lightRendering = false;
        CompositionTarget.Rendering -= OnLightFrame;
    }

    /// <summary>
    /// Paste send-off: the centre image shrinks toward the mouse (<paramref name="toward"/>, relative to the wheel
    /// centre) while the window fades, so every paste visibly "goes". Runs alongside the paste, never before it.
    /// </summary>
    public void SendOff(Vector toward, Duration duration)
    {
        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform();
        _hubImage.RenderTransformOrigin = new Point(0.5, 0.5);
        _hubImage.RenderTransform = new TransformGroup { Children = { scale, move } };
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };   // exits accelerate away
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0.4, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 0.4, duration) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, toward.X * 0.7, duration) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, toward.Y * 0.7, duration) { EasingFunction = ease });
    }

    /// <summary>Puts the centre image back after a send-off or slide (when the wheel opens again).</summary>
    public void ResetHubMotion()
    {
        _hubImage.BeginAnimation(OpacityProperty, null);
        _hubImage.Opacity = 1;
        _hubImage.RenderTransform = Transform.Identity;
    }

    /// <summary>
    /// The centre image just changed by scrolling: it slides in from the scroll direction (a few points) and fades
    /// up, so the order of a slice's images can be felt. 120 ms; skipped when Windows animations are off.
    /// </summary>
    public void NudgeHub(int direction)
    {
        if (!Theme.ThemeService.AnimationsEnabled || direction == 0) return;
        var shift = _hubImage.RenderTransform as TranslateTransform ?? new TranslateTransform();
        _hubImage.RenderTransform = shift;
        var d = TimeSpan.FromMilliseconds(120);
        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 };
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(10 * direction, 0, d) { EasingFunction = ease });
        _hubImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, d) { EasingFunction = ease });
    }

    // ------------------------------------------------------------------ input

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var p = e.GetPosition(this);
        if (Math.Sqrt(Math.Pow(p.X - Radius, 2) + Math.Pow(p.Y - Radius, 2)) > Radius + 10) return;
        var i = SliceAtPoint(p);
        if (i >= 0) SliceClicked?.Invoke(i);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var i = SliceAtPoint(e.GetPosition(this));
        if (i >= 0) { SliceRightClicked?.Invoke(i); e.Handled = true; }
    }

    // ------------------------------------------------------------------ building

    private SliceGroup BuildSlice(int i, int n, SliceVisualData data)
    {
        var root = new Canvas { Width = Diameter, Height = Diameter, IsHitTestVisible = false };
        root.RenderTransform = new ScaleTransform(1, 1, Radius, Radius);

        double span = 360.0 / n;
        double center = WheelGeometry.SliceCenterAngle(i, n);
        var wedge = new Path
        {
            Data = Wedge(center - span / 2 + GapDegrees / 2, center + span / 2 - GapDegrees / 2, RingInner, Radius - 4),
            StrokeThickness = 1,
        };
        wedge.SetResourceReference(Shape.StrokeProperty, "PP.Border");
        root.Children.Add(wedge);

        // Cover, label and dots form one group centred in the slice. Its size comes from the slice's width at
        // ContentRadius, so labels stay inside their own wedge at every slice count (4-8) instead of running
        // over the cover or past the rim.
        double chord = 2 * ContentRadius * Math.Sin(Math.PI / n);
        double d = Math.Min(64, chord * 0.48);
        double labelWidth = Math.Min(96, chord * 0.85);

        // The cover is a rounded tile showing the whole image (Uniform), so wide logos and screenshots
        // aren't cropped the way a circle crops them.
        var thumbImage = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(thumbImage, BitmapScalingMode.HighQuality);
        var plus = MakeText(d * 0.34, FontWeights.Normal, "PP.SubText", d);
        plus.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        plus.Text = "\uE710";   // Add
        plus.TextAlignment = TextAlignment.Center;
        plus.VerticalAlignment = VerticalAlignment.Center;
        var thumb = new Border
        {
            Width = d, Height = d, CornerRadius = new CornerRadius(d * 0.22), BorderThickness = new Thickness(1),
            Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Grid { Children = { thumbImage, plus } },
        };
        thumb.SetResourceReference(Border.BackgroundProperty, "PP.HoverFill");
        thumb.SetResourceReference(Border.BorderBrushProperty, "PP.Border");

        var label = MakeText(12, FontWeights.SemiBold, "PP.Text", labelWidth);
        label.Text = data.IsPlaceholder && string.IsNullOrEmpty(data.Label) ? "Add images" : data.Label;
        label.Width = labelWidth;
        label.TextAlignment = TextAlignment.Center;
        label.Margin = new Thickness(0, 4, 0, 0);
        label.HorizontalAlignment = HorizontalAlignment.Center;

        // Dots: how many images the slice holds (and which one is showing).
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 13, Margin = new Thickness(0, 3, 0, 0) };

        var group = new StackPanel { Width = labelWidth, Children = { thumb, label, dots } };
        group.Measure(new Size(labelWidth, double.PositiveInfinity));
        var (gx, gy) = WheelGeometry.PointOnAxis(i, n, ContentRadius);
        SetLeft(group, Radius + gx - labelWidth / 2);
        SetTop(group, Radius + gy - group.DesiredSize.Height / 2);
        root.Children.Add(group);

        var g = new SliceGroup { Root = root, Wedge = wedge, Thumb = thumb, ThumbImage = thumbImage, Plus = plus, Label = label, Dots = dots, Data = data };
        ApplyStyle(g, false);
        return g;
    }

    private void BuildDots(SliceGroup g)
    {
        g.Dots.Children.Clear();
        int count = g.Data.Count;
        if (count <= 1) return;
        if (count <= 9)
        {
            for (int k = 0; k < count; k++)
            {
                var dot = new Ellipse { Width = 5, Height = 5, Margin = new Thickness(1.5, 0, 1.5, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, k == g.Data.Position ? "PP.Accent" : "PP.SubText");
                if (k != g.Data.Position) dot.Opacity = 0.55;
                g.Dots.Children.Add(dot);
            }
        }
        else
        {
            var t = MakeText(11, FontWeights.SemiBold, "PP.SubText", 60);
            t.Text = $"{g.Data.Position + 1}/{count}";
            g.Dots.Children.Add(t);
        }
    }

    private void ApplyStyle(SliceGroup g, bool highlighted)
    {
        var scale = (ScaleTransform)g.Root.RenderTransform;
        double to = highlighted ? 1.06 : 1.0;
        if (Theme.ThemeService.AnimationsEnabled && highlighted)
        {
            // Grow in 110 ms with a gentle deceleration. Losing the highlight snaps back to size at once, together
            // with the fill and glow, so the old slice never pokes past the rim uncoloured; the light carries the motion.
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 },
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        }
        else
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = to;
        }
        g.Wedge.SetResourceReference(Shape.FillProperty, highlighted ? "PP.SliceHover" : "PP.SliceFill");
        if (highlighted && !SystemParameters.HighContrast && TryFindResource("PP.AccentColor") is Color accent)
            g.Wedge.Effect = new DropShadowEffect { Color = accent, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.85 };
        else
            g.Wedge.Effect = null;
        g.Label.SetResourceReference(TextBlock.ForegroundProperty, highlighted ? "PP.SliceHoverText" : "PP.SubText");
    }

    private void AddHub()
    {
        var hub = new Ellipse { Width = HubRadius * 2, Height = HubRadius * 2, StrokeThickness = 1 };
        hub.SetResourceReference(Shape.FillProperty, "PP.Surface");
        hub.SetResourceReference(Shape.StrokeProperty, "PP.Border");
        SetLeft(hub, Radius - HubRadius);
        SetTop(hub, Radius - HubRadius);
        Children.Add(hub);

        SetLeft(_hubImage, Radius - _hubImage.Width / 2);
        SetTop(_hubImage, Radius - 70);
        Children.Add(_hubImage);

        SetLeft(_hubTexts, Radius - 75);
        SetTop(_hubTexts, Radius + 26);
        Children.Add(_hubTexts);

        SetLeft(_hubHint, Radius - 70);
        SetTop(_hubHint, Radius - 20);
        _hubHint.Width = 140;
        Children.Add(_hubHint);

        SetLeft(_announce, Radius);
        SetTop(_announce, Radius);
        Children.Add(_announce);
    }

    private static Geometry Wedge(double fromDeg, double toDeg, double r1, double r2)
    {
        var (ax, ay) = WheelGeometry.Polar(fromDeg, r2);
        var (bx, by) = WheelGeometry.Polar(toDeg, r2);
        var (cx, cy) = WheelGeometry.Polar(toDeg, r1);
        var (dx, dy) = WheelGeometry.Polar(fromDeg, r1);
        bool large = toDeg - fromDeg > 180;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(Radius + ax, Radius + ay), true, true);
            ctx.ArcTo(new Point(Radius + bx, Radius + by), new Size(r2, r2), 0, large, SweepDirection.Clockwise, true, true);
            ctx.LineTo(new Point(Radius + cx, Radius + cy), true, true);
            ctx.ArcTo(new Point(Radius + dx, Radius + dy), new Size(r1, r1), 0, large, SweepDirection.Counterclockwise, true, true);
        }
        geo.Freeze();
        return geo;
    }

    private static TextBlock MakeText(double size, FontWeight weight, string brushKey, double maxWidth)
    {
        var t = new TextBlock
        {
            FontSize = size,
            FontWeight = weight,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = maxWidth,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }
}
