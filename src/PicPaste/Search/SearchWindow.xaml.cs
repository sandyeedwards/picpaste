using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PicPaste.Controls;
using PicPaste.Core.Layout;
using PicPaste.Core.Library;
using PicPaste.Core.Picker;
using PicPaste.Core.Search;
using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;
using PicPaste.Interop;
using PicPaste.Logging;

namespace PicPaste.Search;

/// <summary>
/// The search popup: a search box plus a virtualised thumbnail grid of the whole library.
/// Empty search shows Pinned, then Recent, then everything. Created once and reused.
/// </summary>
public partial class SearchWindow : Window, IPicker
{
    private const int RecentShown = 20;
    private const double BaseWidth = 420, BaseHeight = 480;
    private readonly AppServices _app;
    private PickerContext? _ctx;
    private bool _pasting;
    private bool _menuOpen;
    /// <summary>Counts opens, so a paste that finishes late never closes a popup that was opened again since.</summary>
    private int _openId;

    public SearchWindow(AppServices app)
    {
        _app = app;
        InitializeComponent();
        Results.Initialize(app.Thumbs);
        Results.ItemActivated += (item, shift) => Pick(item, copyOnly: shift);
        Results.ItemContextRequested += ShowItemMenu;
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { if (IsOpen && !_pasting && !_menuOpen) Close(); };
        _app.Library.Changed += _ => { if (IsOpen && !_pasting) Refresh(); };
    }

    public bool IsOpen { get; private set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.IsShuttingDown) { e.Cancel = true; Close(); }
        base.OnClosing(e);
    }

    /// <summary>Show once off-screen at startup so the first real open is fast.</summary>
    public void WarmUp()
    {
        Refresh();
        Left = -10000; Top = -10000;
        Opacity = 0;
        Show();
        Hide();
        Opacity = 1;
    }

    public void Open(PickerContext context)
    {
        var started = DateTime.UtcNow;
        _ctx = context;
        _pasting = false;
        _app.Library.RefreshIfStale();
        _openId++;
        // Clearing the box refreshes the grid by itself (TextChanged); only refresh here when it was already empty.
        if (Query.Text.Length > 0) Query.Text = "";
        else Refresh();

        // Follow Windows "Text size", capped at 150% so the popup stays a popup.
        double textScale = Math.Min(PicPaste.Theme.TextScale.Factor, 1.5);
        Width = BaseWidth * textScale;
        Height = BaseHeight * textScale;
        ((FrameworkElement)Content).LayoutTransform = new System.Windows.Media.ScaleTransform(textScale, textScale);

        var cursor = WindowPlacer.Cursor();
        var monitor = WindowPlacer.MonitorAt(cursor);
        int w = (int)Math.Round(Width * monitor.Scale), h = (int)Math.Round(Height * monitor.Scale);
        var rect = ScreenPlacement.BesideCursor(cursor.X, cursor.Y, w, h, monitor.WorkArea);
        WindowPlacer.MoveTo(this, rect);

        IsOpen = true;
        Opacity = 1;
        Show();
        WindowPlacer.MoveTo(this, rect);   // again: Show() may restore WPF's own (off-screen warm-up) position
        Activate();
        Query.Focus();
        Keyboard.Focus(Query);
        Log.Info($"Search opened in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms");
    }

    public new void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Results.StopAnimation();
        Hide();
    }

    private void Query_TextChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded) Refresh();
    }

    /// <summary>Rebuilds the grid for the current query.</summary>
    private void Refresh()
    {
        var library = _app.Library.Snapshot;
        int columns = AppSettings.ColumnsFor(_app.Settings.Current.ThumbnailSize);
        var q = Query.Text.Trim();

        EmptyPanel.Visibility = library.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        List<ThumbSection> sections;
        if (q.Length == 0)
        {
            var pinned = Existing(_app.Usage.Data.Pinned, library);
            var recent = Existing(_app.Usage.Data.Recent, library)
                .Where(r => !pinned.Contains(r)).Take(RecentShown).ToList();
            sections = new()
            {
                new ThumbSection("Pinned", pinned),
                new ThumbSection("Recent", recent),
                new ThumbSection(pinned.Count + recent.Count > 0 ? "All images" : null, library.Items),
            };
        }
        else
        {
            sections = new() { new ThumbSection(null, FuzzySearch.Filter(library.Items, q, i => i.SearchText)) };
        }
        Results.SetSections(sections, columns);
        NoMatches.Visibility = q.Length > 0 && Results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static List<LibraryItem> Existing(IEnumerable<ImageRef> refs, LibrarySnapshot library) =>
        refs.Select(r => WheelResolver.ResolveRef(r, library, _ => false).Item)
            .OfType<LibraryItem>()
            .Distinct()
            .ToList();

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_pasting) { e.Handled = true; return; }
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        // With something typed, Left/Right move the text cursor in the search box (to fix a typo); Up/Down still
        // move through the results. With the box empty, all four arrows move through the grid.
        bool editingText = Query.Text.Length > 0 && Query.IsKeyboardFocused;
        switch (e.Key)
        {
            case Key.Left when !editingText: Results.MoveSelection(-1, 0); break;
            case Key.Right when !editingText: Results.MoveSelection(1, 0); break;
            case Key.Up: Results.MoveSelection(0, -1); break;
            case Key.Down: Results.MoveSelection(0, 1); break;
            case Key.Enter: Results.ActivateSelected(shift); break;
            case Key.Escape: Close(); break;
            // The keyboard way into the item menu (Copy, Show in folder, Pin, Add to wheel slice).
            case Key.Apps:
            case Key.System when shift && e.SystemKey == Key.F10:   // WPF reports F10 as a system key
                if (Results.SelectedItem is { } selected) ShowItemMenu(selected, Results);
                break;
            default: return;
        }
        e.Handled = true;
    }

    private async void Pick(LibraryItem item, bool copyOnly)
    {
        if (_ctx is null || _pasting) return;
        int openId = _openId;
        _pasting = true;
        Results.StopAnimation();
        try
        {
            if (copyOnly)
            {
                // Copy: stay visible a moment and say so, since nothing gets pasted to show it worked.
                await _app.Paste.PasteAsync(item, _ctx, hideUi: () => { }, copyOnly: true);
                var hint = Footer.Text;
                Footer.Text = $"Copied \"{item.FileName}\" - paste it with Ctrl+V";
                Footer.SetResourceReference(TextBlock.ForegroundProperty, "PP.Text");
                await System.Threading.Tasks.Task.Delay(900);
                Footer.Text = hint;
                Footer.SetResourceReference(TextBlock.ForegroundProperty, "PP.SubText");
                if (openId == _openId) { IsOpen = false; Hide(); }
                return;
            }
            Opacity = 0;   // invisible now, focused until the keys are up (see PasteService)
            await _app.Paste.PasteAsync(item, _ctx, hideUi: () => { if (openId == _openId) { IsOpen = false; Hide(); } }, copyOnly);
        }
        finally
        {
            _pasting = false;
            if (openId == _openId)
            {
                IsOpen = false;
                Opacity = 1;
                if (IsVisible) Hide();
            }
        }
    }

    private void ShowItemMenu(LibraryItem item, FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor };
        menu.Items.Add(MenuItem("Copy (don't paste)", () => Pick(item, copyOnly: true)));
        menu.Items.Add(MenuItem("Show in folder", () => { Close(); _app.Commands.ShowInFolder(item.FullPath); }));
        bool pinned = _app.Usage.IsPinned(item.FullPath);
        menu.Items.Add(MenuItem(pinned ? "Unpin" : "Pin to top", () =>
        {
            if (pinned) _app.Usage.Unpin(item.FullPath); else _app.Usage.Pin(item);
            Refresh();
        }));

        // Wheel-only: "Add to wheel slice ▸"
        if (PickerUiRules.ShowWheelUi(_app.Settings.Current.PickerStyle))
        {
            var add = new MenuItem { Header = "Add to wheel slice" };
            var layout = _app.Wheel.Layout;
            int i = 0;
            foreach (var slice in layout.VisibleSlices)
            {
                int index = i++;
                var label = WheelResolver.DisplayLabel(slice);
                if (label.Length == 0) label = $"Slice {index + 1}";
                var sub = MenuItem(label, () => _app.Wheel.Edit(l =>
                {
                    var s = l.Slices[index];
                    if (!s.Images.Any(x => x.Path.Equals(item.FullPath, StringComparison.OrdinalIgnoreCase)))
                        s.Images.Add(ImageRef.From(item));
                }));
                if (slice.Type != SliceType.Manual)
                {
                    sub.IsEnabled = false;
                    sub.Header = label + " (automatic)";
                }
                add.Items.Add(sub);
            }
            menu.Items.Add(new Separator());
            menu.Items.Add(add);
        }

        _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (IsOpen && !IsActive) Activate();
        };
        menu.IsOpen = true;
    }

    private static MenuItem MenuItem(string header, Action onClick)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => onClick();
        return m;
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.Commands.OpenLibraryFolder();
    }
}
