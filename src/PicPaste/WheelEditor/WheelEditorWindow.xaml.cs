using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PicPaste.Controls;
using PicPaste.Core.Library;
using PicPaste.Core.Search;
using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;
using PicPaste.Logging;
using PicPaste.Wheel;

namespace PicPaste.WheelEditor;

/// <summary>One row in the slice's image list.</summary>
public sealed class EditorImage : INotifyPropertyChanged
{
    private ImageSource? _thumb;
    public required ResolvedImage Image { get; init; }
    public bool IsCover { get; init; }
    public bool CanRemove { get; init; }
    public string Display => (IsCover ? "★ " : "") + Image.Name + (Image.Missing ? "  (missing)" : "");
    public string ToolTip => Image.Missing ? $"Can't find {Image.Path}. It is skipped on the wheel." : Image.Path;
    public double Opacity => Image.Missing ? 0.4 : 1.0;
    public Visibility RemoveVisibility => CanRemove ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? Thumb { get => _thumb; set { _thumb = value; PropertyChanged?.Invoke(this, new(nameof(Thumb))); } }
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>What screen readers say for the row (WPF reads list items through ToString).</summary>
    public override string ToString() =>
        Image.Name + (IsCover ? ", cover" : "") + (Image.Missing ? ", missing" : "");
}

/// <summary>
/// Wheel editor: live wheel preview (left), selected slice details (middle), library browser (right).
/// Every change saves immediately to wheel.json. Undo goes back one change at a time.
/// </summary>
public partial class WheelEditorWindow : Window
{
    public static readonly RoutedCommand UndoCommand = new();
    private const string SliceDragFormat = "PicPaste.SliceIndex";
    private const string ImageDragFormat = "PicPaste.ImageIndex";
    private const int MaxUndo = 50;

    private readonly AppServices _app;
    private readonly WheelView _preview = new();
    private readonly Stack<(WheelLayout Layout, List<ImageRef> Pinned)> _undo = new();
    private IReadOnlyList<ResolvedSlice> _resolved = Array.Empty<ResolvedSlice>();
    private int _selectedSlice;
    /// <summary>Which image of the selected slice the preview shows after scrolling (-1 = its cover).</summary>
    private int _previewPos = -1;
    private bool _updatingUi;
    private bool _labelUndoPushed;
    private Point? _sliceDragStart;
    private int _sliceDragIndex = -1;
    private Point? _imageDragStart;

    public WheelEditorWindow(AppServices app)
    {
        _app = app;
        InitializeComponent();
        PicPaste.Theme.TextScale.Apply(this);   // follow Windows "Text size"

        // Never open bigger than the screen (a 1080p laptop at 150% has only about 1280x690 points to work with).
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width * 0.95);
        Height = Math.Min(Height, work.Height * 0.95);
        PreviewHost.Child = _preview;
        _preview.AnnounceChanges = false;   // the editor's own fields speak; the preview would talk over typing
        _labelTimer.Tick += (_, _) => FlushLabel();
        _preview.SliceClicked += i => SelectSlice(i);
        LibraryGrid.Initialize(app.Thumbs);
        LibraryGrid.ItemContextRequested += ShowLibraryMenu;
        LibraryGrid.SelectionChanged += _ => UpdatePinButton();

        for (int n = WheelLayout.MinSlices; n <= WheelLayout.MaxSlices; n++) SliceCountBox.Items.Add(n);
        ResetButton.Content = app.Wheel.HasOfficeDefault ? "Reset to office default" : "Reset wheel";
        ResetButton.ToolTip = app.Wheel.HasOfficeDefault
            ? "Replace this wheel with the office's default wheel"
            : "No office default is set up, so this restores the standard first-run wheel";

        _app.Wheel.Changed += OnDataChanged;
        _app.Usage.Changed += OnDataChanged;
        _app.Library.Changed += OnLibraryChanged;
        Closed += (_, _) =>
        {
            FlushLabel();
            LibraryGrid.StopAnimation();   // a playing GIF would otherwise keep this closed window alive
            _app.Wheel.Changed -= OnDataChanged;
            _app.Usage.Changed -= OnDataChanged;
            _app.Library.Changed -= OnLibraryChanged;
        };

        RefreshAll();
        RefreshLibrary();
    }

    // ------------------------------------------------------------------ refresh

    private void OnDataChanged() => RefreshAll();
    private void OnLibraryChanged(LibrarySnapshot _) { RefreshAll(); RefreshLibrary(); }

    private void RefreshAll()
    {
        _updatingUi = true;
        try
        {
            var layout = _app.Wheel.Layout;
            _resolved = WheelResolver.Resolve(layout, _app.Library.Snapshot, _app.Usage.Data, _ => false);   // no disk checks on the UI thread
            _selectedSlice = Math.Clamp(_selectedSlice, 0, layout.SliceCount - 1);
            SliceCountBox.SelectedItem = layout.SliceCount;
            UndoButton.IsEnabled = _undo.Count > 0;
            RefreshPreview();
            RefreshDetails();
        }
        finally { _updatingUi = false; }
    }

    private bool _previewRefreshQueued;

    /// <summary>
    /// A cover thumbnail arrived: redraw the preview once, after the current burst of arrivals, instead of once per
    /// thumbnail (each redraw would ask again for every cover still loading).
    /// </summary>
    private void QueuePreviewRefresh()
    {
        if (_previewRefreshQueued) return;
        _previewRefreshQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            _previewRefreshQueued = false;
            if (_previewPos < 0) RefreshPreview();   // don't jump back to the cover while someone is scrolling
        });
    }

    private void RefreshPreview()
    {
        _previewPos = -1;
        var visuals = _resolved.Select(s => new SliceVisualData
        {
            Label = s.Label,
            Count = s.Images.Count,
            Position = s.CoverIndex,
            IsPlaceholder = s.IsEmpty,
            Image = s.Cover?.Item is { } item ? ThumbFor(item, QueuePreviewRefresh) : null,
        }).ToList();
        _preview.SetSlices(visuals);
        _preview.SetHighlight(_selectedSlice);
        var sel = _resolved[_selectedSlice];
        _preview.SetHub(sel.Cover?.Item is { } c ? _app.Thumbs.TryGetCached(c) : null,
            sel.Cover?.Name ?? "", sel.Label.Length > 0 ? sel.Label : $"Slice {_selectedSlice + 1}",
            sel.Images.Count switch { 0 => "", 1 => "1 image", int n => $"{n} images" },
            sel.IsEmpty ? "Drag images here" : null);
    }

    private void RefreshDetails()
    {
        var resolved = _resolved[_selectedSlice];
        var slice = resolved.Source;
        SlicePicker.ItemsSource = _resolved
            .Select((s, i) => s.Label.Length > 0 ? $"Slice {i + 1} – {s.Label}" : $"Slice {i + 1}")
            .ToList();
        SlicePicker.SelectedIndex = _selectedSlice;
        if (LabelBox.Text != slice.Label) LabelBox.Text = slice.Label;
        TypeBox.SelectedIndex = (int)slice.Type;

        FolderPanel.Visibility = slice.Type == SliceType.Folder ? Visibility.Visible : Visibility.Collapsed;
        FolderBox.ItemsSource = _app.Library.Snapshot.AllFolders.Union(slice.Folder is null ? Array.Empty<string>() : new[] { slice.Folder }).ToList();
        FolderBox.SelectedItem = slice.Folder;
        SortBox.SelectedIndex = (int)slice.Sort;

        TypeHint.Text = slice.Type switch
        {
            SliceType.Manual => "Drag images here or onto the wheel. Drag in the list to reorder. Delete or ✕ removes.",
            SliceType.Folder => "Fills automatically from the folder and updates when its files change.",
            SliceType.Recent => "Fills automatically with the last 10 images you pasted.",
            SliceType.Pinned => "Shows images you pin (right-click in Search or in the library here).",
            _ => "",
        };

        bool manual = slice.Type == SliceType.Manual;
        bool pinned = slice.Type == SliceType.Pinned;
        var coverPath = resolved.Cover?.Path;
        var rows = resolved.AllImages.Select(img => new EditorImage
        {
            Image = img,
            IsCover = slice.Cover is not null && img.Path.Equals(coverPath, StringComparison.OrdinalIgnoreCase),
            CanRemove = manual || pinned,
        }).ToList();
        foreach (var row in rows)
            if (row.Image.Item is { } item) row.Thumb = ThumbFor(item, () => { if (row.Image.Item is { } i2) row.Thumb = _app.Thumbs.TryGetCached(i2); });
        ImagesList.ItemsSource = rows;

        CoverImage.Source = resolved.Cover?.Item is { } ci ? _app.Thumbs.TryGetCached(ci) : null;
        UseFirstButton.IsEnabled = slice.Cover is not null;
    }

    private ImageSource? ThumbFor(LibraryItem item, Action whenLoaded)
    {
        var cached = _app.Thumbs.TryGetCached(item);
        if (cached is null) _app.Thumbs.Get(item, bmp => { if (bmp is not null && IsLoaded) whenLoaded(); });
        return cached;
    }

    private void RefreshLibrary()
    {
        var q = LibQuery.Text.Trim();
        var items = FuzzySearch.Filter(_app.Library.Snapshot.Items, q, i => i.SearchText);
        LibraryGrid.SetSections(new[] { new ThumbSection(null, items) },
            AppSettings.ColumnsFor(_app.Settings.Current.ThumbnailSize));
        UpdatePinButton();
    }

    private void UpdatePinButton() =>
        PinButton.Content = LibraryGrid.SelectedItem is { } i && _app.Usage.IsPinned(i.FullPath) ? "Unpin" : "Pin";

    /// <summary>Selects a slice from outside (the wheel's empty slice or right-click "Edit wheel…").</summary>
    public void ShowSlice(int index) => SelectSlice(index);

    private void SelectSlice(int index)
    {
        FlushLabel();   // save a label still being typed for the slice we're leaving
        _selectedSlice = index;
        _labelUndoPushed = false;
        RefreshAll();
    }

    // ------------------------------------------------------------------ changes + undo

    /// <summary>Records an undo step, then applies a change to the wheel (which saves it).</summary>
    private void Change(Action<WheelLayout> change)
    {
        PushUndo();
        _app.Wheel.Edit(change);
    }

    private void PushUndo()
    {
        _undo.Push((_app.Wheel.Layout.Clone(), _app.Usage.Data.Pinned.ToList()));
        if (_undo.Count > MaxUndo)
        {
            var keep = _undo.Take(MaxUndo).Reverse().ToList();
            _undo.Clear();
            foreach (var k in keep) _undo.Push(k);
        }
        UndoButton.IsEnabled = true;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Undo_Executed(object sender, ExecutedRoutedEventArgs e) => Undo();

    private void Undo()
    {
        if (_undo.Count == 0) return;
        var (layout, pinned) = _undo.Pop();
        var usage = _app.Usage.Data.Clone();
        usage.Pinned = pinned;
        _app.Usage.Replace(usage);
        _app.Wheel.Set(layout);
        _labelUndoPushed = false;
    }

    private Slice Current(WheelLayout l) => l.Slices[_selectedSlice];

    // ------------------------------------------------------------------ toolbar

    private void SliceCount_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || SliceCountBox.SelectedItem is not int n || n == _app.Wheel.Layout.SliceCount) return;
        Change(l => l.SliceCount = n);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        PushUndo();
        _app.Wheel.Set(_app.Wheel.OfficeOrGeneratedDefault(_app.Library.Snapshot));
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PicPaste wheel (*.json)|*.json", Title = "Import wheel" };
        if (dlg.ShowDialog(this) != true) return;
        PushUndo();
        if (!_app.Wheel.Import(dlg.FileName, _app.Library.Snapshot))
        {
            _undo.Pop();
            MessageBox.Show(this, "That file isn't a PicPaste wheel.", "Import wheel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "PicPaste wheel (*.json)|*.json", FileName = "my-wheel.json", Title = "Export wheel" };
        if (dlg.ShowDialog(this) != true) return;
        try { _app.Wheel.Export(dlg.FileName); }
        catch (Exception ex)
        {
            Log.Error("Export failed", ex);
            MessageBox.Show(this, "Couldn't save the file:\n" + ex.Message, "Export wheel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ------------------------------------------------------------------ slice details

    private void Label_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => _labelUndoPushed = false;

    // Typing a label saves once the person pauses (400 ms), on leaving the box, or on switching slices, instead of
    // writing wheel.json and rebuilding the whole editor on every keystroke.
    private readonly System.Windows.Threading.DispatcherTimer _labelTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private string? _labelText;
    private int _labelSlice = -1;

    private void Label_Changed(object sender, TextChangedEventArgs e)
    {
        if (_updatingUi) return;
        if (!_labelUndoPushed) { PushUndo(); _labelUndoPushed = true; }   // one undo step per editing session
        _labelText = LabelBox.Text;
        _labelSlice = _selectedSlice;
        _labelTimer.Stop();
        _labelTimer.Start();
    }

    private void Label_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => FlushLabel();

    private void FlushLabel()
    {
        _labelTimer.Stop();
        if (_labelText is not { } text || _labelSlice < 0) return;
        int slice = _labelSlice;
        _labelText = null;
        _app.Wheel.Edit(l => { if (slice < l.Slices.Count) l.Slices[slice].Label = text; });
    }

    private void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || TypeBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var type = Enum.Parse<SliceType>(tag);
        Change(l =>
        {
            var s = Current(l);
            s.Type = type;
            if (type == SliceType.Folder && string.IsNullOrEmpty(s.Folder))
                s.Folder = _app.Library.Snapshot.TopFolders.FirstOrDefault();
        });
    }

    private void Folder_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || FolderBox.SelectedItem is not string folder) return;
        Change(l => Current(l).Folder = folder);
    }

    private void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || SortBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        Change(l => Current(l).Sort = Enum.Parse<FolderSort>(tag));
    }

    private void UseFirst_Click(object sender, RoutedEventArgs e) => Change(l => Current(l).Cover = null);

    private void SetCover_Click(object sender, RoutedEventArgs e)
    {
        if (ImagesList.SelectedItem is not EditorImage { Image.Missing: false } row) return;
        Change(l => Current(l).Cover = new ImageRef(row.Image.Path, row.Image.Name, row.Image.Item?.Size ?? 0));
    }

    private void RemoveImage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is EditorImage row) Remove(row);
    }

    /// <summary>"Remove" only applies to hand-picked and pinned images; folder and recent slices fill themselves.</summary>
    private void ImagesMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu { Items.Count: > 1 } menu && menu.Items[1] is MenuItem remove)
            remove.IsEnabled = ImagesList.SelectedItem is EditorImage { CanRemove: true };
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        if (ImagesList.SelectedItem is EditorImage row) Remove(row);
    }

    private void Images_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && ImagesList.SelectedItem is EditorImage row) { Remove(row); e.Handled = true; return; }

        // Alt+Up / Alt+Down: the keyboard way to reorder a hand-picked slice (as dragging does with the mouse).
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers != ModifierKeys.Alt || key is not (Key.Up or Key.Down)) return;
        e.Handled = true;
        int from = ImagesList.SelectedIndex;
        var slice = _app.Wheel.Layout.Slices[_selectedSlice];
        if (slice.Type != SliceType.Manual || from < 0) return;
        int to = from + (key == Key.Up ? -1 : 1);
        if (to < 0 || to >= slice.Images.Count) return;
        Change(l =>
        {
            var list = Current(l).Images;
            var item = list[from];
            list.RemoveAt(from);
            list.Insert(to, item);
        });
        ImagesList.SelectedIndex = to;
        (ImagesList.ItemContainerGenerator.ContainerFromIndex(to) as ListBoxItem)?.Focus();
    }

    private void SlicePicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingUi || SlicePicker.SelectedIndex < 0 || SlicePicker.SelectedIndex == _selectedSlice) return;
        SelectSlice(SlicePicker.SelectedIndex);
    }

    private void MoveSliceEarlier_Click(object sender, RoutedEventArgs e) => MoveSlice(-1);
    private void MoveSliceLater_Click(object sender, RoutedEventArgs e) => MoveSlice(+1);

    /// <summary>Swaps the selected slice with its neighbour round the wheel (wrapping), keeping it selected.</summary>
    private void MoveSlice(int delta)
    {
        int count = _app.Wheel.Layout.SliceCount;
        int from = _selectedSlice, to = ((from + delta) % count + count) % count;
        Change(l => (l.Slices[from], l.Slices[to]) = (l.Slices[to], l.Slices[from]));
        _selectedSlice = to;
        RefreshAll();
    }

    /// <summary>Arrow keys in the library search box move through the grid; Enter adds the image to the slice.</summary>
    private void LibQuery_KeyDown(object sender, KeyEventArgs e)
    {
        bool editingText = LibQuery.Text.Length > 0;
        switch (e.Key)
        {
            case Key.Up: LibraryGrid.MoveSelection(0, -1); break;
            case Key.Down: LibraryGrid.MoveSelection(0, 1); break;
            case Key.Left when !editingText: LibraryGrid.MoveSelection(-1, 0); break;
            case Key.Right when !editingText: LibraryGrid.MoveSelection(1, 0); break;
            case Key.Enter: AddSelected_Click(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Remove(EditorImage row)
    {
        if (!row.CanRemove) return;
        var type = _app.Wheel.Layout.Slices[_selectedSlice].Type;
        if (type == SliceType.Pinned)
        {
            PushUndo();
            _app.Usage.Unpin(row.Image.Path);
            return;
        }
        int index = ImagesListIndex(row);
        Change(l =>
        {
            var s = Current(l);
            if (index >= 0 && index < s.Images.Count) s.Images.RemoveAt(index);
            if (s.Cover is not null && s.Cover.Path.Equals(row.Image.Path, StringComparison.OrdinalIgnoreCase)) s.Cover = null;
        });
    }

    private int ImagesListIndex(EditorImage row) =>
        (ImagesList.ItemsSource as List<EditorImage>)?.IndexOf(row) ?? -1;

    /// <summary>Adds library images to a slice. Pinned slice = pin them. Folder/Recent slices can't take images.</summary>
    private void AddToSlice(int sliceIndex, IEnumerable<LibraryItem> items, int insertAt = -1)
    {
        var slice = _app.Wheel.Layout.Slices[sliceIndex];
        var list = items.ToList();
        if (list.Count == 0) return;
        if (slice.Type == SliceType.Pinned)
        {
            PushUndo();
            foreach (var i in Enumerable.Reverse(list)) _app.Usage.Pin(i);
            return;
        }
        if (slice.Type != SliceType.Manual)
        {
            _app.Commands.Notify($"\"{WheelResolver.DisplayLabel(slice)}\" fills itself automatically. Change its type to Manual to pick images.");
            return;
        }
        Change(l =>
        {
            var s = l.Slices[sliceIndex];
            int pos = insertAt < 0 || insertAt > s.Images.Count ? s.Images.Count : insertAt;
            foreach (var item in list)
            {
                if (s.Images.Any(x => x.Path.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase))) continue;
                s.Images.Insert(pos++, ImageRef.From(item));
            }
        });
    }

    // ------------------------------------------------------------------ drag & drop: wheel preview

    /// <summary>
    /// Scrolling over the preview flips through a slice's images, just like on the real wheel. Scrolling over a
    /// different slice selects it first; over the centre it flips the selected slice.
    /// </summary>
    private void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_resolved.Count == 0) return;
        int over = _preview.SliceAtPoint(e.GetPosition(_preview));
        if (over >= 0 && over != _selectedSlice) SelectSlice(over);

        var s = _resolved[_selectedSlice];
        if (s.Images.Count < 2) return;
        int delta = e.Delta < 0 ? 1 : -1;
        _previewPos = WheelGeometry.Cycle(_previewPos < 0 ? s.CoverIndex : _previewPos, delta, s.Images.Count);
        var image = s.Images[_previewPos];
        int slice = _selectedSlice, pos = _previewPos;
        var thumb = image.Item is { } item
            ? ThumbFor(item, () => { if (_selectedSlice == slice && _previewPos == pos) { _preview.UpdateSliceImage(slice, _app.Thumbs.TryGetCached(item), pos); _preview.SetHubImage(_app.Thumbs.TryGetCached(item)); } })
            : null;
        _preview.UpdateSliceImage(_selectedSlice, thumb, _previewPos);
        _preview.SetHub(thumb, image.Name, s.Label.Length > 0 ? s.Label : $"Slice {_selectedSlice + 1}",
            $"{_previewPos + 1} / {s.Images.Count}");
        _preview.NudgeHub(delta);
    }

    private void Preview_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_preview);
        _sliceDragIndex = _preview.SliceAtPoint(p);
        _sliceDragStart = _sliceDragIndex >= 0 ? p : null;
    }

    private void Preview_MouseMove(object sender, MouseEventArgs e)
    {
        if (_sliceDragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(_preview) - start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance * 2 &&
            Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        _sliceDragStart = null;
        DragDrop.DoDragDrop(PreviewHost, new DataObject(SliceDragFormat, _sliceDragIndex), DragDropEffects.Move);
    }

    private void Preview_DragOver(object sender, DragEventArgs e)
    {
        int target = _preview.SliceAtPoint(e.GetPosition(_preview));
        e.Effects = target < 0 ? DragDropEffects.None
            : e.Data.GetDataPresent(SliceDragFormat) ? DragDropEffects.Move
            : e.Data.GetDataPresent(ThumbGrid.DragFormat.Name) ? DragDropEffects.Copy
            : DragDropEffects.None;
        if (target >= 0) _preview.SetHighlight(target);
        e.Handled = true;
    }

    private void Preview_DragLeave(object sender, DragEventArgs e) => _preview.SetHighlight(_selectedSlice);

    private void Preview_Drop(object sender, DragEventArgs e)
    {
        _preview.SetHighlight(_selectedSlice);   // drop-target highlight off, whatever happens next
        int target = _preview.SliceAtPoint(e.GetPosition(_preview));
        if (target < 0) return;
        if (e.Data.GetData(SliceDragFormat) is int from && from != target)
        {
            // Move a slice to another position around the wheel.
            Change(l =>
            {
                var s = l.Slices[from];
                l.Slices.RemoveAt(from);
                l.Slices.Insert(target, s);
            });
            _selectedSlice = target;
            RefreshAll();
        }
        else if (e.Data.GetData(ThumbGrid.DragFormat.Name) is LibraryItem[] items)
        {
            _selectedSlice = target;
            AddToSlice(target, items);
            RefreshAll();
        }
    }

    // ------------------------------------------------------------------ drag & drop: image list (reorder / add)

    private void Images_MouseDown(object sender, MouseButtonEventArgs e) =>
        _imageDragStart = e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(ImagesList, d) is ListBoxItem
            ? e.GetPosition(ImagesList) : null;

    private void Images_MouseMove(object sender, MouseEventArgs e)
    {
        if (_imageDragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(ImagesList) - start;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        _imageDragStart = null;
        if (_app.Wheel.Layout.Slices[_selectedSlice].Type != SliceType.Manual) return;
        if (ImagesList.SelectedItem is not EditorImage row) return;
        DragDrop.DoDragDrop(ImagesList, new DataObject(ImageDragFormat, ImagesListIndex(row)), DragDropEffects.Move);
    }

    private void Images_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(ImageDragFormat) ? DragDropEffects.Move
            : e.Data.GetDataPresent(ThumbGrid.DragFormat.Name) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Images_Drop(object sender, DragEventArgs e)
    {
        int dropIndex = DropIndex(e);
        if (e.Data.GetData(ImageDragFormat) is int from)
        {
            Change(l =>
            {
                var list = Current(l).Images;
                if (from < 0 || from >= list.Count) return;
                var item = list[from];
                list.RemoveAt(from);
                int to = dropIndex < 0 ? list.Count : Math.Min(dropIndex > from ? dropIndex - 1 : dropIndex, list.Count);
                list.Insert(to, item);
            });
        }
        else if (e.Data.GetData(ThumbGrid.DragFormat.Name) is LibraryItem[] items)
        {
            AddToSlice(_selectedSlice, items, dropIndex);
        }
    }

    /// <summary>Index of the list row under the drop point (insert before it), or -1 for "at the end".</summary>
    private int DropIndex(DragEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(ImagesList, d) is ListBoxItem container)
        {
            int index = ImagesList.ItemContainerGenerator.IndexFromContainer(container);
            if (e.GetPosition(container).Y > container.ActualHeight / 2) index++;
            return index;
        }
        return -1;
    }

    // ------------------------------------------------------------------ library browser

    private void LibQuery_Changed(object sender, TextChangedEventArgs e)
    {
        LibPlaceholder.Visibility = LibQuery.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) RefreshLibrary();
    }

    private void AddSelected_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryGrid.SelectedItem is { } item) AddToSlice(_selectedSlice, new[] { item });
    }

    private void PinSelected_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryGrid.SelectedItem is not { } item) return;
        TogglePin(item);
    }

    private void TogglePin(LibraryItem item)
    {
        PushUndo();
        if (_app.Usage.IsPinned(item.FullPath)) _app.Usage.Unpin(item.FullPath); else _app.Usage.Pin(item);
        UpdatePinButton();
    }

    private void ShowLibraryMenu(LibraryItem item, FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor };
        var add = new MenuItem { Header = $"Add to slice {_selectedSlice + 1}" };
        add.Click += (_, _) => AddToSlice(_selectedSlice, new[] { item });
        var pin = new MenuItem { Header = _app.Usage.IsPinned(item.FullPath) ? "Unpin" : "Pin to top" };
        pin.Click += (_, _) => TogglePin(item);
        var show = new MenuItem { Header = "Show in folder" };
        show.Click += (_, _) => _app.Commands.ShowInFolder(item.FullPath);
        menu.Items.Add(add);
        menu.Items.Add(pin);
        menu.Items.Add(show);
        menu.IsOpen = true;
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e) => _app.Commands.OpenLibraryFolder();
}
