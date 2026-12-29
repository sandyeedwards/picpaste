using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PicPaste.Core.Library;
using PicPaste.Core.Picker;
using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;
using PicPaste.Hotkey;
using PicPaste.Library;

namespace PicPaste.Settings;

/// <summary>
/// The one settings window. Every control saves immediately (no OK/Apply). Picker style is at the top;
/// wheel-only settings hide when Search is chosen.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppServices _app;
    private readonly HotkeyManager _hotkey;
    private bool _loading;

    public SettingsWindow(AppServices app, HotkeyManager hotkey)
    {
        _app = app;
        _hotkey = hotkey;
        InitializeComponent();
        PicPaste.Theme.TextScale.Apply(this);   // follow Windows "Text size"
        for (int n = WheelLayout.MinSlices; n <= WheelLayout.MaxSlices; n++) SliceCountBox.Items.Add(n);
        VersionText.Text = "PicPaste " + App.Version.ToString(3);
        _app.Settings.Changed += OnSettingsChanged;
        _app.Wheel.Changed += Load;
        Closed += (_, _) =>
        {
            _app.Settings.Changed -= OnSettingsChanged;
            _app.Wheel.Changed -= Load;
            EnsureHotkeyRegistered();
        };
        Load();
    }

    private void OnSettingsChanged(AppSettings oldValue, AppSettings newValue) => Load();

    /// <summary>Shows a warning at the top (e.g. "the hotkey is taken").</summary>
    public void ShowBanner(string text)
    {
        BannerText.Text = text;
        Banner.Visibility = Visibility.Visible;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var s = _app.Settings.Current;
            StyleWheel.IsChecked = s.PickerStyle == PickerStyle.Wheel;
            StyleSearch.IsChecked = s.PickerStyle == PickerStyle.Search;
            bool wheel = PickerUiRules.ShowWheelUi(s.PickerStyle);
            WheelSettings.Visibility = wheel ? Visibility.Visible : Visibility.Hidden;
            StyleHint.Text = wheel
                ? "A radial menu you organise yourself. Hold the hotkey and flick, or tap it and click."
                : "A search box and a thumbnail grid of your whole library.";

            if (!HotkeyBox.IsKeyboardFocused) HotkeyBox.Text = _app.Settings.Hotkey.ToString();
            FolderList.ItemsSource = s.LibraryFolders.ToList();
            ThumbSizeBox.SelectedIndex = (int)s.ThumbnailSize;
            SliceCountBox.SelectedItem = _app.Wheel.Layout.SliceCount;
            RestoreClipboard.IsChecked = s.RestorePreviousClipboard;
            StartWithWindows.IsChecked = StartupRegistration.IsEnabled;
        }
        finally { _loading = false; }
    }

    private void Style_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var style = StyleSearch.IsChecked == true ? PickerStyle.Search : PickerStyle.Wheel;
        _app.Settings.Update(s => s.PickerStyle = style);   // takes effect immediately
    }

    // ------------------------------------------------------------------ hotkey

    // While the box has focus the global hotkey is released, so pressing it here is captured as a key press.
    private void HotkeyBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _hotkey.Unregister();
        HotkeyBox.Text = "Press a key combination…";
        HotkeyMessage.Text = "";
    }

    private void HotkeyBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        EnsureHotkeyRegistered();
        HotkeyBox.Text = _app.Settings.Hotkey.ToString();
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab) { e.Handled = false; return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;   // wait for the actual key

        var mods = HotkeyModifiers.None;
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
        if (m.HasFlag(ModifierKeys.Windows) || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods |= HotkeyModifiers.Win;

        var spec = new HotkeySpec(mods, KeyInterop.VirtualKeyFromKey(key));
        if (!spec.IsValid)
        {
            HotkeyMessage.Text = "Use at least one of Ctrl, Alt or Win plus another key.";
            return;
        }
        if (!_hotkey.Register(spec))
        {
            HotkeyMessage.Text = $"{spec} is already used by another app. Try a different combination.";
            return;
        }
        _app.Settings.Update(s => s.Hotkey = spec.ToString());
        HotkeyBox.Text = spec.ToString();
        HotkeyMessage.Text = "Saved.";
        Banner.Visibility = Visibility.Collapsed;
        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, this);
    }

    private void ResetHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (_hotkey.Register(HotkeySpec.Default))
        {
            _app.Settings.Update(s => s.Hotkey = HotkeySpec.Default.ToString());
            HotkeyMessage.Text = "Saved.";
        }
        else HotkeyMessage.Text = $"{HotkeySpec.Default} is already used by another app.";
        HotkeyBox.Text = _app.Settings.Hotkey.ToString();
    }

    private void EnsureHotkeyRegistered()
    {
        if (!_hotkey.IsRegistered) _hotkey.Register(_app.Settings.Hotkey);
    }

    // ------------------------------------------------------------------ library folders

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        // Start in Pictures (not wherever Windows last browsed, which may be a project folder).
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var dlg = new OpenFolderDialog
        {
            Title = "Add a library folder (local, network or OneDrive/SharePoint)",
            InitialDirectory = Directory.Exists(AppPaths.DefaultLibrary) ? AppPaths.DefaultLibrary : pictures,
        };
        if (dlg.ShowDialog(this) != true) return;
        var folder = dlg.FolderName;
        if (_app.Settings.Current.LibraryFolders.Any(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase))) return;

        // A wrong pick (project folder, whole drive, folder with no images) leaves the wheel empty
        // or makes PicPaste scan far too much, so check first and ask.
        Cursor = Cursors.Wait;
        FolderCheckResult check;
        try { check = await LibraryFolderProbe.CheckAsync(folder); }
        finally { Cursor = null; }

        if (!check.IsOk)
        {
            Logging.Log.Info($"Library folder check: {check.Verdict} for {folder}");
            var answer = MessageBox.Show(this, check.Message + "\n\nAdd it anyway?", "PicPaste",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }
        _app.Settings.Update(s => s.LibraryFolders.Add(folder));
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FolderList.SelectedItem is not string folder) return;
        if (_app.Settings.Current.LibraryFolders.Count <= 1)
        {
            HotkeyMessage.Text = "";
            MessageBox.Show(this, "Keep at least one library folder.", "PicPaste", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _app.Settings.Update(s => s.LibraryFolders.Remove(folder));
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FolderList.SelectedItem is string folder && Directory.Exists(folder))
            System.Diagnostics.Process.Start("explorer.exe", $"\"{folder}\"");
        else _app.Commands.OpenLibraryFolder();
    }

    // ------------------------------------------------------------------ other options

    private void ThumbSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThumbSizeBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _app.Settings.Update(s => s.ThumbnailSize = Enum.Parse<ThumbnailSize>(tag));
    }

    private void SliceCount_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SliceCountBox.SelectedItem is not int n) return;
        _app.Wheel.Edit(l => l.SliceCount = n);
    }

    private void EditWheel_Click(object sender, RoutedEventArgs e) => _app.Commands.OpenWheelEditor();

    private void Restore_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _app.Settings.Update(s => s.RestorePreviousClipboard = RestoreClipboard.IsChecked == true);
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (StartupRegistration.Set(StartWithWindows.IsChecked == true) is { } problem)
        {
            MessageBox.Show(this, problem, "PicPaste", MessageBoxButton.OK, MessageBoxImage.Information);
            _loading = true;
            StartWithWindows.IsChecked = StartupRegistration.IsEnabled;
            _loading = false;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
