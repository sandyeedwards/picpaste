using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PicPaste.Core.Library;
using PicPaste.Logging;

namespace PicPaste.Library;

/// <summary>
/// Keeps an up-to-date snapshot of all images in the library folders.
/// READ-ONLY: this class never changes, moves or deletes a library file.
///
/// Updates come from three sources, because change notifications from network shares and
/// OneDrive/SharePoint folders are unreliable:
///   1. FileSystemWatcher (debounced so a burst of changes triggers one rescan),
///   2. a background rescan every 5 minutes,
///   3. <see cref="RefreshIfStale"/> when a picker opens.
/// Scans run on a background thread; <see cref="Changed"/> is raised on the UI thread.
/// </summary>
public sealed class LibraryService : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan PeriodicRescan = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);

    // Windows file attributes for OneDrive "Files On-Demand" placeholders that aren't downloaded.
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;

    private readonly Dispatcher _ui;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly DispatcherTimer _debounceTimer;
    private readonly DispatcherTimer _periodicTimer;
    private IReadOnlyList<string> _roots = Array.Empty<string>();
    private int _scanRunning;
    private bool _scanQueued;

    public LibraryService(Dispatcher ui)
    {
        _ui = ui;
        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = Debounce };
        _debounceTimer.Tick += (_, _) => { _debounceTimer.Stop(); RequestScan(); };
        _periodicTimer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = PeriodicRescan };
        _periodicTimer.Tick += (_, _) => RequestScan();
    }

    public LibrarySnapshot Snapshot { get; private set; } = LibrarySnapshot.Empty;

    /// <summary>True once the first scan finished.</summary>
    public bool IsReady { get; private set; }

    public IReadOnlyList<string> Roots => _roots;

    /// <summary>Raised on the UI thread with the new snapshot.</summary>
    public event Action<LibrarySnapshot>? Changed;

    /// <summary>Sets the folders to watch (creating the default one if needed) and starts a scan.</summary>
    public void SetRoots(IReadOnlyList<string> roots)
    {
        _roots = roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Watchers touch the disk (an offline network folder can take 20-60 s to answer), so set them up in the
        // background: the tray icon and hotkey must not wait for them.
        var roots2 = _roots;
        Task.Run(() => RebuildWatchers(roots2));
        _periodicTimer.Start();
        RequestScan();
    }

    /// <summary>Called when a picker opens: if the list is older than a minute, rescan in the background.</summary>
    public void RefreshIfStale()
    {
        if (DateTime.UtcNow - Snapshot.CreatedUtc > StaleAfter) RequestScan();
    }

    /// <summary>Starts a background scan. If one is running, another is queued to run right after it.</summary>
    public void RequestScan()
    {
        if (Interlocked.CompareExchange(ref _scanRunning, 1, 0) != 0)
        {
            _scanQueued = true;
            return;
        }
        var roots = _roots;
        Task.Run(() => Scan(roots)).ContinueWith(t =>
        {
            _ui.BeginInvoke(() =>
            {
                Interlocked.Exchange(ref _scanRunning, 0);
                if (t.Exception is not null) Log.Error("Library scan failed", t.Exception);
                else if (t.Result is { } snap) Publish(snap);
                if (_scanQueued) { _scanQueued = false; RequestScan(); }
            });
        }, TaskScheduler.Default);
    }

    private void Publish(LibrarySnapshot snap)
    {
        bool changedContent = !IsReady || !SameFiles(Snapshot, snap);
        Snapshot = snap;
        IsReady = true;
        if (changedContent)
        {
            Log.Info($"Library: {snap.Items.Count} images in {_roots.Count} folder(s)");
            Changed?.Invoke(snap);
        }
    }

    private static bool SameFiles(LibrarySnapshot a, LibrarySnapshot b)
    {
        if (a.Items.Count != b.Items.Count) return false;
        for (int i = 0; i < a.Items.Count; i++)
        {
            var x = a.Items[i];
            var y = b.Items[i];
            if (!x.FullPath.Equals(y.FullPath, StringComparison.OrdinalIgnoreCase) ||
                x.Size != y.Size || x.ModifiedUtc != y.ModifiedUtc || x.IsCloudOnly != y.IsCloudOnly) return false;
        }
        return true;
    }

    /// <summary>Walks every root (background thread). Unreadable folders are skipped and logged.</summary>
    private static LibrarySnapshot Scan(IReadOnlyList<string> roots)
    {
        var items = new List<LibraryItem>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            ReturnSpecialDirectories = false,
        };
        foreach (var root in roots)
        {
            try
            {
                var dir = new DirectoryInfo(root);
                if (!dir.Exists) { Log.Warn("Library folder not found: " + root); continue; }
                foreach (var f in dir.EnumerateFiles("*", options))
                {
                    if (!LibraryItem.IsSupported(f.Name)) continue;
                    var cloudOnly = (f.Attributes & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0;
                    items.Add(new LibraryItem(f.FullName, dir.FullName, f.Length, f.LastWriteTimeUtc, cloudOnly));
                }
            }
            catch (Exception ex) { Log.Warn($"Could not scan {root}: {ex.Message}"); }
        }
        return new LibrarySnapshot(items, DateTime.UtcNow);
    }

    private void RebuildWatchers(IReadOnlyList<string> roots)
    {
        lock (_watchers)
        {
        if (!ReferenceEquals(roots, _roots)) return;   // the folders changed again meanwhile; the newer call wins
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                var w = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                w.Created += OnFsEvent;
                w.Deleted += OnFsEvent;
                w.Renamed += OnFsEvent;
                w.Changed += OnFsEvent;
                w.Error += (_, e) => { Log.Warn("Folder watcher error: " + e.GetException().Message); OnFsEvent(null, null); };
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Warn($"Cannot watch {root}: {ex.Message} (periodic rescans still apply)"); }
        }
        }
    }

    // Watcher events arrive on thread-pool threads: restart the debounce timer on the UI thread.
    private void OnFsEvent(object? sender, FileSystemEventArgs? e) =>
        _ui.BeginInvoke(() => { _debounceTimer.Stop(); _debounceTimer.Start(); });

    public void Dispose()
    {
        _periodicTimer.Stop();
        _debounceTimer.Stop();
        lock (_watchers)
        {
            foreach (var w in _watchers) w.Dispose();
            _watchers.Clear();
        }
    }
}
