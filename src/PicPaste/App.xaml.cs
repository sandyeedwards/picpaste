using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PicPaste.Core.Picker;
using PicPaste.Core.Settings;
using PicPaste.Core.Wheel;
using PicPaste.Hotkey;
using PicPaste.Interop;
using PicPaste.Library;
using PicPaste.Logging;
using PicPaste.Paste;
using PicPaste.Search;
using PicPaste.Settings;
using PicPaste.Theme;
using PicPaste.Thumbnails;
using PicPaste.Tray;
using PicPaste.Update;
using PicPaste.Wheel;
using PicPaste.WheelEditor;
using PicPaste.Welcome;

namespace PicPaste;

/// <summary>
/// Composition root: creates every service and window once at startup, wires them together, and owns the
/// tray menu. Windows are shown/hidden, never re-created (except Settings/Editor/Welcome, which are rare).
/// </summary>
public partial class App : Application, IAppCommands
{
    private const string MutexName = @"Local\PicPaste.SingleInstance";
    private const string ShowSettingsEventName = @"Local\PicPaste.ShowSettings";

    /// <summary>True while quitting, so the reusable popups allow themselves to really close.</summary>
    public static bool IsShuttingDown { get; private set; }

    public static Version Version => typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0);

    private Mutex? _mutex;
    private EventWaitHandle? _showSettingsSignal;
    private RegisteredWaitHandle? _signalWait;
    private MessageWindow? _messageWindow;
    private HotkeyManager? _hotkey;
    private TrayIcon? _tray;
    private AppServices? _services;
    private WheelWindow? _wheel;
    private SearchWindow? _search;
    private PickerRouter? _router;
    private UpdateService? _update;
    private LibraryService? _library;
    private ThumbnailService? _thumbs;
    private SettingsWindow? _settingsWindow;
    private WheelEditorWindow? _editorWindow;
    private bool _errorBalloonShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.EnsureFolders();
        Log.Init(AppPaths.LogFolder);
        InstallExceptionHandlers();
        Log.Info($"PicPaste {Version} starting ({AppPaths.ExePath}){(Interop.PackageInfo.IsPackaged ? " as an MSIX package" : "")}");

        if (!AcquireSingleInstance(e.Args.Contains("--after-update")))
        {
            Shutdown();
            return;
        }

        try { Start(); }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            MessageBox.Show("PicPaste couldn't start:\n\n" + ex.Message + "\n\nDetails are in " + AppPaths.LogFolder,
                "PicPaste", MessageBoxButton.OK, MessageBoxImage.Error);
            Quit();
        }
    }

    private void Start()
    {
        AppPaths.CleanTemp();
        UpdateService.CleanupOldExe();

        // ---- data
        var settings = new SettingsService();
        var theme = new ThemeService(this);
        foreach (var folder in settings.LibraryFolders.Where(f => f.Equals(AppPaths.DefaultLibrary, StringComparison.OrdinalIgnoreCase)))
            Directory.CreateDirectory(folder);   // only the default folder is created; shared ones must already exist
        var usage = new UsageStore();
        var wheelStore = new WheelStore(settings.OfficeDefaults);
        _library = new LibraryService(Dispatcher);
        _thumbs = new ThumbnailService(Dispatcher, AppPaths.ThumbFolder);

        // ---- Windows plumbing
        _messageWindow = new MessageWindow();
        _tray = new TrayIcon(_messageWindow);
        var clipboard = new ClipboardService(_messageWindow.Handle);
        var paste = new PasteService(clipboard, settings, usage, Notify);

        _services = new AppServices
        {
            Ui = Dispatcher,
            Settings = settings,
            Usage = usage,
            Wheel = wheelStore,
            Library = _library,
            Thumbs = _thumbs,
            Paste = paste,
            Theme = theme,
            Commands = this,
        };

        // ---- pickers (created once, reused)
        _wheel = new WheelWindow(_services);
        _search = new SearchWindow(_services);
        _router = new PickerRouter(() => settings.Current.PickerStyle, _wheel, _search);

        // ---- library: first scan creates the first-run wheel; every scan re-links moved files and warms thumbnails
        _library.Changed += snapshot =>
        {
            wheelStore.EnsureCreated(snapshot);
            wheelStore.Relink(snapshot);
            usage.Relink(snapshot);
            PreloadWheelThumbnails();
        };
        wheelStore.Changed += PreloadWheelThumbnails;
        _library.SetRoots(settings.LibraryFolders);
        settings.Changed += OnSettingsChanged;

        // ---- tray
        _tray.MenuFactory = BuildTrayMenu;
        _tray.Show();

        // ---- hotkey
        _hotkey = new HotkeyManager(_messageWindow);
        _hotkey.Pressed += (foreground, when) => OnHotkeyPressed(foreground, when);
        bool hotkeyOk = _hotkey.Register(settings.Hotkey);

        // ---- warm up the popups when idle, so the first open is as fast as the rest
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { _wheel.WarmUp(); _search.WarmUp(); });

        // ---- second launch of the exe → open Settings here
        _showSettingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
        _signalWait = ThreadPool.RegisterWaitForSingleObject(_showSettingsSignal,
            (_, _) => Dispatcher.BeginInvoke(OpenSettings), null, Timeout.Infinite, false);

        StartupRegistration.RefreshPathIfEnabled();

        // ---- updates (only if the office defaults file names an update folder)
        _update = new UpdateService(settings, Dispatcher);
        _update.Start();

        // ---- first run
        if (!settings.Current.WelcomeShown)
        {
            settings.Update(s => s.WelcomeShown = true);
            OpenLibraryFolder();
            new WelcomeWindow(settings.Hotkey.ToString(), settings.LibraryFolders.FirstOrDefault() ?? AppPaths.DefaultLibrary, OpenLibraryFolder).Show();
        }

        if (!hotkeyOk)
        {
            OpenSettings();
            _settingsWindow?.ShowBanner($"{settings.Hotkey} is already used by another app. Click the hotkey box below and press a different combination.");
        }
        Log.Info("Started");
    }

    /// <summary>Hotkey pressed: open the chosen picker. Failures are logged and reported, never silent.</summary>
    private void OnHotkeyPressed(IntPtr foreground, DateTime when)
    {
        Log.Info($"Hotkey pressed ({_services?.Settings.Current.PickerStyle})");
        try
        {
            _router?.OnHotkey(new PickerContext(foreground, when));
        }
        catch (Exception ex)
        {
            Log.Error("Opening the picker failed", ex);
            WindowPlacer.ReleaseCursor();
            try { _router?.OnStyleChanged(); } catch { /* closes whatever half-opened */ }
            Notify("PicPaste couldn't open: " + ex.Message);
        }
    }

    private void OnSettingsChanged(AppSettings old, AppSettings now)
    {
        if (old.PickerStyle != now.PickerStyle)
        {
            Log.Info($"Picker style changed to {now.PickerStyle}");
            _router?.OnStyleChanged();
        }
        if (!old.LibraryFolders.SequenceEqual(now.LibraryFolders))
            _library?.SetRoots(_services!.Settings.LibraryFolders);
    }

    private void PreloadWheelThumbnails()
    {
        if (_services is null) return;
        var slices = WheelResolver.Resolve(_services.Wheel.Layout, _services.Library.Snapshot, _services.Usage.Data, _ => false);
        // Covers first (what the wheel shows on open), then the rest of each slice, within the memory budget.
        var covers = slices.Select(s => s.Cover?.Item).OfType<Core.Library.LibraryItem>();
        var rest = slices.SelectMany(s => s.Images).Select(i => i.Item).OfType<Core.Library.LibraryItem>();
        _services.Thumbs.Preload(covers.Concat(rest).Distinct().Take(150));
    }

    // ------------------------------------------------------------------ tray menu

    private ContextMenu BuildTrayMenu()
    {
        var menu = new ContextMenu();
        var s = _services!.Settings.Current;

        if (PickerUiRules.ShowWheelUi(s.PickerStyle))
            menu.Items.Add(Item("Edit wheel…", () => OpenWheelEditor()));
        menu.Items.Add(Item("Open library folder", OpenLibraryFolder));
        menu.Items.Add(Item("Settings", OpenSettings));

        var startup = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = StartupRegistration.IsEnabled };
        startup.Click += (_, _) => { if (StartupRegistration.Set(startup.IsChecked) is { } problem) Notify(problem); };
        menu.Items.Add(startup);

        if (_update?.Available is { } v)
            menu.Items.Add(Item($"Update available ({v.ToString(3)})", InstallUpdate));

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quit", Quit));
        return menu;
    }

    private static MenuItem Item(string header, Action onClick)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => onClick();
        return m;
    }

    private void InstallUpdate()
    {
        if (_update is null) return;
        if (!_update.Install(beforeRestart: ReleaseForRestart))
            Notify("The update couldn't be installed. Details are in the log.");
        else
            Quit();
    }

    // ------------------------------------------------------------------ IAppCommands

    public void OpenWheelEditor(int selectSlice = -1)
    {
        if (_services is null) return;
        if (_editorWindow is not { IsLoaded: true })
        {
            _editorWindow = new WheelEditorWindow(_services);
            _editorWindow.Closed += (_, _) => _editorWindow = null;
            _editorWindow.Show();
        }
        if (selectSlice >= 0) _editorWindow.ShowSlice(selectSlice);
        if (_editorWindow.WindowState == WindowState.Minimized) _editorWindow.WindowState = WindowState.Normal;
        _editorWindow.Activate();
    }

    public void OpenSettings()
    {
        if (_services is null || _hotkey is null) return;
        if (_settingsWindow is { IsLoaded: true })
        {
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_services, _hotkey);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void OpenLibraryFolder()
    {
        var folder = _services?.Settings.LibraryFolders.FirstOrDefault() ?? AppPaths.DefaultLibrary;
        try
        {
            if (folder.Equals(AppPaths.DefaultLibrary, StringComparison.OrdinalIgnoreCase)) Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn($"Couldn't open {folder}: {ex.Message}"); }
    }

    public void ShowInFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn($"Couldn't show {path}: {ex.Message}"); }
    }

    public void Notify(string message) => _tray?.Balloon(message);

    // ------------------------------------------------------------------ lifetime

    /// <summary>
    /// Only one copy runs. A second launch signals the first one to open Settings, then exits.
    /// After a self-update the new exe waits for the old one to finish quitting.
    /// </summary>
    private bool AcquireSingleInstance(bool afterUpdate)
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (createdNew) return true;
        if (afterUpdate)
        {
            try { if (_mutex.WaitOne(TimeSpan.FromSeconds(20))) return true; }
            catch (AbandonedMutexException) { return true; }
        }
        Log.Info("Already running: asking the running copy to open Settings");
        try
        {
            using var signal = EventWaitHandle.OpenExisting(ShowSettingsEventName);
            signal.Set();
        }
        catch { /* the other copy is still starting */ }
        _mutex.Dispose();
        _mutex = null;
        return false;
    }

    /// <summary>Lets go of the hotkey, tray icon and mutex so a freshly started copy can take over.</summary>
    private void ReleaseForRestart()
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _signalWait?.Unregister(null);
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        _mutex = null;
    }

    private void Quit()
    {
        IsShuttingDown = true;
        Log.Info("Quitting");
        WindowPlacer.ReleaseCursor();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _library?.Dispose();
        _thumbs?.Dispose();
        _signalWait?.Unregister(null);
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Global safety net: log everything, keep running when possible, never vanish silently.</summary>
    private void InstallExceptionHandlers()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;   // keep the app alive
            if (!_errorBalloonShown)
            {
                _errorBalloonShown = true;
                Notify("Something went wrong. PicPaste is still running; details are in the log.");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Error("Fatal exception", e.ExceptionObject as Exception);
            try
            {
                WindowPlacer.ReleaseCursor();
                MessageBox.Show("PicPaste hit an unexpected error and has to close.\n\nDetails are in:\n" + AppPaths.LogFolder,
                    "PicPaste", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        };
    }
}
