using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private const double ThumbRadius = 150;
    private const double LabelRadius = 199;
    private const double DotsRadius = 110;

    private readonly List<SliceGroup> _slices = new();
    private readonly Image _hubImage;
    private readonly TextBlock _hubName;
    private readonly TextBlock _hubInfo;
    /// <summary>Holds the two hub labels. Created ONCE and re-added on every rebuild (a WPF element can only
    /// have one parent, so the labels must never be put into a second, new panel).</summary>
    private readonly StackPanel _hubTexts = new() { Width = 150 };
    private readonly TextBlock _hubHint;
    private int _highlight = -1;

    private sealed class SliceGroup
    {
        public required Canvas Root;
        public required Path Wedge;
        public required Ellipse Thumb;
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

        var disc = new Ellipse { Width = Diameter, Height = Diameter, StrokeThickness = 1 };
        disc.SetResourceReference(Shape.FillProperty, "PP.SurfaceTranslucent");
        disc.SetResourceReference(Shape.StrokeProperty, "PP.Border");
        Children.Add(disc);

        // Hub (drawn last, on top of the slices).
        _hubImage = new Image { Width = 92, Height = 92, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(_hubImage, BitmapScalingMode.HighQuality);
        _hubName = MakeText(12, FontWeights.SemiBold, "PP.Text", 150);
        _hubInfo = MakeText(11, FontWeights.Normal, "PP.SubText", 150);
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
            Children.Insert(Children.Count - 4, root);
        }
    }

    /// <summary>Updates the image a slice shows (when scrolling through it).</summary>
    public void UpdateSliceImage(int index, ImageSource? image, int position)
    {
        if (index < 0 || index >= _slices.Count) return;
        var g = _slices[index];
        g.Data.Image = image;
        g.Data.Position = position;
        if (image is null) g.Thumb.SetResourceReference(Shape.FillProperty, "PP.HoverFill");
        else g.Thumb.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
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

        // Cover thumbnail in a circle; its size depends on how wide the slice is.
        double chord = 2 * ThumbRadius * Math.Sin(Math.PI / n);
        double d = Math.Min(78, chord * 0.62);
        var (tx, ty) = WheelGeometry.PointOnAxis(i, n, ThumbRadius);
        var thumb = new Ellipse { Width = d, Height = d, StrokeThickness = 1.5 };
        thumb.SetResourceReference(Shape.StrokeProperty, "PP.Border");
        SetLeft(thumb, Radius + tx - d / 2);
        SetTop(thumb, Radius + ty - d / 2);
        root.Children.Add(thumb);

        var plus = MakeText(d * 0.45, FontWeights.Light, "PP.SubText", d);
        plus.Text = "+";
        plus.TextAlignment = TextAlignment.Center;
        plus.Width = d;
        SetLeft(plus, Radius + tx - d / 2);
        SetTop(plus, Radius + ty - d * 0.36);
        root.Children.Add(plus);

        // Label near the rim.
        double labelWidth = Math.Min(130, 2 * LabelRadius * Math.Sin(Math.PI / n) * 0.85);
        var label = MakeText(12, FontWeights.SemiBold, "PP.Text", labelWidth);
        label.Text = data.IsPlaceholder && string.IsNullOrEmpty(data.Label) ? "Add images" : data.Label;
        label.Width = labelWidth;
        label.TextAlignment = TextAlignment.Center;
        var (lx, ly) = WheelGeometry.PointOnAxis(i, n, LabelRadius);
        SetLeft(label, Radius + lx - labelWidth / 2);
        SetTop(label, Radius + ly - 9);
        root.Children.Add(label);

        // Dots: how many images the slice holds (and which one is showing).
        var dots = new StackPanel { Orientation = Orientation.Horizontal };
        var (dx, dy) = WheelGeometry.PointOnAxis(i, n, DotsRadius);
        dots.Tag = (Radius + dx, Radius + dy);
        root.Children.Add(dots);

        var g = new SliceGroup { Root = root, Wedge = wedge, Thumb = thumb, Plus = plus, Label = label, Dots = dots, Data = data };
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
                var dot = new Ellipse { Width = 5, Height = 5, Margin = new Thickness(1.5, 0, 1.5, 0) };
                dot.SetResourceReference(Shape.FillProperty, k == g.Data.Position ? "PP.Accent" : "PP.SubText");
                if (k != g.Data.Position) dot.Opacity = 0.55;
                g.Dots.Children.Add(dot);
            }
        }
        else
        {
            var t = MakeText(10, FontWeights.SemiBold, "PP.SubText", 60);
            t.Text = $"{g.Data.Position + 1}/{count}";
            g.Dots.Children.Add(t);
        }
        g.Dots.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var (cx, cy) = ((double, double))g.Dots.Tag;
        SetLeft(g.Dots, cx - g.Dots.DesiredSize.Width / 2);
        SetTop(g.Dots, cy - g.Dots.DesiredSize.Height / 2);
    }

    private void ApplyStyle(SliceGroup g, bool highlighted)
    {
        var scale = (ScaleTransform)g.Root.RenderTransform;
        scale.ScaleX = scale.ScaleY = highlighted ? 1.06 : 1.0;
        g.Wedge.SetResourceReference(Shape.FillProperty, highlighted ? "PP.SliceHover" : "PP.SliceFill");
        if (highlighted && !SystemParameters.HighContrast && TryFindResource("PP.AccentColor") is Color accent)
            g.Wedge.Effect = new DropShadowEffect { Color = accent, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.85 };
        else
            g.Wedge.Effect = null;
        g.Label.SetResourceReference(TextBlock.ForegroundProperty, highlighted ? "PP.Text" : "PP.SubText");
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
