using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PicPaste.Core.Library;
using PicPaste.Thumbnails;

namespace PicPaste.Controls;

/// <summary>One thumbnail in the grid.</summary>
public sealed class ThumbCell : INotifyPropertyChanged
{
    private ImageSource? _thumb;
    private bool _selected;

    public ThumbCell(LibraryItem item, int index, int row, int col, bool missing = false)
    {
        Item = item;
        Index = index;
        Row = row;
        Col = col;
        IsMissing = missing;
    }

    public LibraryItem Item { get; }
    public int Index { get; }
    public int Row { get; }
    public int Col { get; }
    public bool IsMissing { get; }
    public string ToolTip => IsMissing ? Item.FileName + " (missing)" : Item.FileName;

    /// <summary>The Image element currently showing this cell (null when scrolled out of view).</summary>
    public Image? ImageElement { get; set; }

    public ImageSource? Thumb { get => _thumb; set { _thumb = value; Changed(); } }
    public bool IsSelected { get => _selected; set { if (_selected != value) { _selected = value; Changed(); } } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One row: either a section header or up to N cells.</summary>
public sealed class ThumbRow
{
    public bool IsHeader { get; init; }
    public string Header { get; init; } = "";
    public List<ThumbCell> Cells { get; init; } = new();

    /// <summary>What screen readers say for the row (WPF reads list items through ToString).</summary>
    public override string ToString() => IsHeader ? Header : string.Join(", ", Cells.Select(c => c.ToolTip));
}

/// <summary>A section of the grid ("Pinned", "Recent", …). Header null = no header row.</summary>
public sealed record ThumbSection(string? Header, IReadOnlyList<LibraryItem> Items, Func<LibraryItem, bool>? IsMissing = null);

/// <summary>
/// Virtualised thumbnail grid with its own selection, keyboard movement, hover highlighting, and
/// "only the selected GIF plays". Used by the search popup and the wheel editor.
/// </summary>
public partial class ThumbGrid : UserControl
{
    public static readonly DependencyProperty CellSizeProperty =
        DependencyProperty.Register(nameof(CellSize), typeof(double), typeof(ThumbGrid), new PropertyMetadata(90.0));

    public static readonly DataFormat DragFormat = DataFormats.GetDataFormat("PicPaste.LibraryItems");

    private readonly List<ThumbRow> _rows = new();
    private readonly List<ThumbCell> _cells = new();
    private readonly GifPlayer _gif = new();
    private ThumbnailService? _thumbs;
    private int _columns = 4;
    private int _selected = -1;
    private Point _lastMouse;
    private Point? _dragStart;

    public ThumbGrid()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateCellSize();
        Unloaded += (_, _) => _gif.Stop();   // never keep animating (and holding the window) after it's gone
    }

    public double CellSize
    {
        get => (double)GetValue(CellSizeProperty);
        set => SetValue(CellSizeProperty, value);
    }

    /// <summary>Allow dragging thumbnails out (wheel editor).</summary>
    public bool AllowDrag { get; set; }

    /// <summary>
    /// Hovering selects (Search, where Enter pastes the hovered image). Off in the editor, where the buttons below
    /// the grid act on the selection and the mouse crosses other thumbnails on its way to them.
    /// </summary>
    public bool SelectOnHover { get; set; } = true;

    /// <summary>Clicked (or Enter): item, and whether Shift was held.</summary>
    public event Action<LibraryItem, bool>? ItemActivated;
    /// <summary>Right-clicked: item and the element to anchor a menu to.</summary>
    public event Action<LibraryItem, FrameworkElement>? ItemContextRequested;
    public event Action<LibraryItem?>? SelectionChanged;

    public LibraryItem? SelectedItem => _selected >= 0 && _selected < _cells.Count ? _cells[_selected].Item : null;
    public int Count => _cells.Count;

    public void Initialize(ThumbnailService thumbs) => _thumbs = thumbs;

    /// <summary>Replaces the contents. Selection goes to the first item.</summary>
    public void SetSections(IEnumerable<ThumbSection> sections, int columns)
    {
        _gif.Stop();
        _columns = Math.Max(1, columns);
        _rows.Clear();
        _cells.Clear();
        foreach (var section in sections)
        {
            if (section.Items.Count == 0) continue;
            if (section.Header is not null) _rows.Add(new ThumbRow { IsHeader = true, Header = section.Header });
            ThumbRow? row = null;
            for (int i = 0; i < section.Items.Count; i++)
            {
                if (i % _columns == 0)
                {
                    row = new ThumbRow();
                    _rows.Add(row);
                }
                var item = section.Items[i];
                var cell = new ThumbCell(item, _cells.Count, _rows.Count - 1, i % _columns, section.IsMissing?.Invoke(item) ?? false);
                cell.Thumb = _thumbs?.PeekCached(item);   // don't reorder the cache just by listing
                row!.Cells.Add(cell);
                _cells.Add(cell);
            }
        }
        Rows.ItemsSource = null;
        Rows.ItemsSource = _rows;
        UpdateCellSize();
        _selected = -1;
        Select(_cells.Count > 0 ? 0 : -1);
        if (_rows.Count > 0) Rows.ScrollIntoView(_rows[0]);
    }

    /// <summary>Moves the selection with the arrow keys: dx = left/right, dy = up/down (rows).</summary>
    public void MoveSelection(int dx, int dy)
    {
        if (_cells.Count == 0) return;
        if (_selected < 0) { Select(0); return; }
        if (dx != 0)
        {
            Select(Math.Clamp(_selected + dx, 0, _cells.Count - 1));
            return;
        }
        var cur = _cells[_selected];
        // Find the nearest cell in the next/previous image row (skipping header rows), same column if possible.
        int r = cur.Row + dy;
        while (r >= 0 && r < _rows.Count && _rows[r].IsHeader) r += dy;
        if (r < 0 || r >= _rows.Count) return;
        var cells = _rows[r].Cells;
        Select(cells[Math.Min(cur.Col, cells.Count - 1)].Index);
    }

    public void ActivateSelected(bool shift)
    {
        if (SelectedItem is { } item && !_cells[_selected].IsMissing) ItemActivated?.Invoke(item, shift);
    }

    public void StopAnimation() => _gif.Stop();

    private void Select(int index)
    {
        if (index == _selected) return;
        if (_selected >= 0 && _selected < _cells.Count) _cells[_selected].IsSelected = false;
        _gif.Stop();
        _selected = index;
        if (index >= 0)
        {
            var cell = _cells[index];
            cell.IsSelected = true;
            Rows.ScrollIntoView(_rows[cell.Row]);
            PlayIfGif(cell);
            PicPaste.Interop.Announcer.Announce(LiveRegion, $"{cell.ToolTip}, {index + 1} of {_cells.Count}");
        }
        SelectionChanged?.Invoke(SelectedItem);
    }

    // Only the selected GIF animates; cloud-only files are never downloaded just to animate them.
    private void PlayIfGif(ThumbCell cell)
    {
        if (cell.Item.IsGif && !cell.Item.IsCloudOnly && !cell.IsMissing && cell.ImageElement is { } img)
            _gif.Play(img, cell.Item.FullPath);
    }

    private void UpdateCellSize()
    {
        double available = Math.Max(100, ActualWidth - SystemParameters.VerticalScrollBarWidth - 4);
        CellSize = Math.Floor(available / _columns) - 4;   // 4 = cell margin
    }

    // ------------------------------------------------------------------ cell events

    private static ThumbCell? CellOf(object sender) => (sender as FrameworkElement)?.DataContext as ThumbCell;

    private void Cell_Loaded(object sender, RoutedEventArgs e)
    {
        if (CellOf(sender) is not { } cell) return;
        cell.ImageElement = (sender as Border)?.Child as Image;
        if (cell.Thumb is null && _thumbs is not null)
            _thumbs.Get(cell.Item, bmp => { if (bmp is not null) cell.Thumb = bmp; });
        if (cell.IsSelected) PlayIfGif(cell);
    }

    private void Cell_Unloaded(object sender, RoutedEventArgs e)
    {
        if (CellOf(sender) is { } cell) cell.ImageElement = null;
    }

    private void Rows_MouseMove(object sender, MouseEventArgs e) => _lastMouse = e.GetPosition(this);

    private void Cell_MouseEnter(object sender, MouseEventArgs e)
    {
        // Ignore "enter" caused by the list scrolling under a still mouse (keyboard navigation).
        var p = e.GetPosition(this);
        if ((p - _lastMouse).Length < 1) return;
        _lastMouse = p;
        if (SelectOnHover && CellOf(sender) is { } cell) Select(cell.Index);
    }

    private void Cell_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _dragStart = AllowDrag ? e.GetPosition(this) : null;

    private void Cell_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed || CellOf(sender) is not { } cell) return;
        var d = e.GetPosition(this) - start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        var data = new DataObject(DragFormat.Name, new[] { cell.Item });
        DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
    }

    private void Cell_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        if (CellOf(sender) is not { } cell || cell.IsMissing) return;
        Select(cell.Index);
        ItemActivated?.Invoke(cell.Item, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void Cell_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (CellOf(sender) is not { } cell) return;
        Select(cell.Index);
        ItemContextRequested?.Invoke(cell.Item, (FrameworkElement)sender);
        e.Handled = true;
    }
}
