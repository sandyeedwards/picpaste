using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Threading;
using PicPaste.Core.Update;
using PicPaste.Interop;
using PicPaste.Logging;
using PicPaste.Settings;

namespace PicPaste.Update;

/// <summary>
/// Optional self-update. The update source holds two files:
///   version.txt  - first line the version (e.g. "1.2.0"), optionally a line "sha256=&lt;hash of PicPaste.exe&gt;"
///   PicPaste.exe - the new build
///
/// The source is, in order of preference:
///   1. "updateUrl" in picpaste.defaults.json (a web address),
///   2. "updateFolder" in picpaste.defaults.json (a network or synced folder),
///   3. the web address built into the exe at publish time (UpdateUrl in Directory.Build.props, or -p:UpdateUrl=…);
///      the GitHub release workflow sets this to the repository's "releases/latest/download" address.
///
/// Checked at startup and once a day. A newer exe is downloaded quietly to %LOCALAPPDATA%\PicPaste\update and its
/// checksum verified; only then does the tray menu show "Update available". Nothing pops up.
/// Installing: rename the running exe to .old, copy the new one in, start it, quit. The .old file is deleted
/// at the next start.
///
/// The MSIX package (the signed Prologue build) never uses this: Windows App Installer updates it from the
/// network share instead, and its exe folder is read-only.
/// </summary>
public sealed class UpdateService
{
    private static readonly HttpClient Http = CreateHttp();
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _timer;
    private bool _checking;

    public UpdateService(SettingsService settings, Dispatcher ui)
    {
        _settings = settings;
        _timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromHours(1) };
        _timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - (_settings.Current.LastUpdateCheckUtc ?? DateTime.MinValue) > TimeSpan.FromDays(1)) _ = CheckAsync();
        };
    }

    /// <summary>Where updates come from: a folder path or an http(s) address, or null if updates are off.</summary>
    public string? Source
    {
        get
        {
            var d = _settings.OfficeDefaults;
            if (!string.IsNullOrWhiteSpace(d.UpdateUrl)) return d.UpdateUrl.Trim();
            if (!string.IsNullOrWhiteSpace(d.UpdateFolder)) return Environment.ExpandEnvironmentVariables(d.UpdateFolder.Trim());
            return BuiltInUpdateUrl;
        }
    }

    /// <summary>The update address baked into the exe when it was published (AssemblyMetadata "UpdateUrl").</summary>
    public static string? BuiltInUpdateUrl =>
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateUrl")?.Value is { Length: > 0 } url ? url : null;

    private bool IsWeb => Source is { } s && (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                              s.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

    private static string StagingFolder => Path.Combine(Path.GetDirectoryName(AppPaths.TempFolder)!, "update");
    private static string StagedExe => Path.Combine(StagingFolder, UpdateInfo.ExeFileName);

    /// <summary>The newer version that is downloaded, verified and ready to install, or null.</summary>
    public Version? Available { get; private set; }

    public event Action? AvailabilityChanged;

    public void Start()
    {
        if (PackageInfo.IsPackaged) { Log.Info("Updates: handled by Windows App Installer (MSIX package)"); return; }
        if (Source is null) { Log.Info("Updates: no update source configured"); return; }
        Log.Info("Updates: checking " + Source);
        _timer.Start();
        _ = CheckAsync();
    }

    public async Task CheckAsync()
    {
        var source = Source;
        if (source is null || _checking) return;
        _checking = true;
        try
        {
            var versionText = await ReadTextAsync(source, UpdateInfo.VersionFileName);
            _settings.Update(s => s.LastUpdateCheckUtc = DateTime.UtcNow);
            var version = UpdateInfo.ParseVersionText(versionText);
            if (!UpdateInfo.IsNewer(version, App.Version)) return;
            if (Available == version) return;   // already staged

            // Download/copy the new exe in the background and verify it before offering it.
            var expectedHash = UpdateInfo.ParseSha256(versionText);
            if (IsWeb && expectedHash is null)
            {
                Log.Warn("Updates: version.txt on the web has no sha256 line; refusing to download an unverified exe");
                return;
            }
            Directory.CreateDirectory(StagingFolder);
            var partial = StagedExe + ".part";
            await CopyExeAsync(source, partial);
            var actualHash = await Task.Run(() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(partial))).ToLowerInvariant());
            if (expectedHash is not null && actualHash != expectedHash)
            {
                Log.Warn($"Updates: checksum mismatch for {version} (expected {expectedHash}, got {actualHash}); discarded");
                File.Delete(partial);
                return;
            }
            File.Move(partial, StagedExe, overwrite: true);

            Available = version;
            Log.Info($"Updates: {version} downloaded and ready");
            AvailabilityChanged?.Invoke();
        }
        catch (Exception ex) { Log.Warn("Update check failed: " + ex.Message); }
        finally { _checking = false; }
    }

    private async Task<string> ReadTextAsync(string source, string file)
    {
        if (IsWeb) return await Http.GetStringAsync(Combine(source, file));
        // File access on a network share can stall: keep it off the UI thread.
        return await Task.Run(() => File.ReadAllText(Path.Combine(source, file)));
    }

    private async Task CopyExeAsync(string source, string destination)
    {
        if (IsWeb)
        {
            using var response = await Http.GetAsync(Combine(source, UpdateInfo.ExeFileName), HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            await using var fs = File.Create(destination);
            await response.Content.CopyToAsync(fs);
        }
        else
        {
            await Task.Run(() => File.Copy(Path.Combine(source, UpdateInfo.ExeFileName), destination, overwrite: true));
        }
    }

    private static string Combine(string url, string file) => url.TrimEnd('/') + "/" + file;

    private static HttpClient CreateHttp()
    {
        // Uses the Windows proxy settings automatically. Redirects (GitHub release downloads) are followed.
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"PicPaste-Updater/{App.Version.ToString(3)}");
        return http;
    }

    /// <summary>Swaps in the downloaded exe and restarts. Returns false (and logs) on failure; the old exe is put back.</summary>
    public bool Install(Action beforeRestart)
    {
        if (Available is null || !File.Exists(StagedExe)) return false;
        var current = AppPaths.ExePath;
        var old = current + ".old";
        try
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(current, old);    // Windows allows renaming a running exe
            try
            {
                File.Copy(StagedExe, current, overwrite: false);
            }
            catch
            {
                File.Move(old, current);   // put the original back
                throw;
            }
            Log.Info($"Updated to {Available}; restarting");
            beforeRestart();
            Process.Start(new ProcessStartInfo(current, "--after-update") { UseShellExecute = false });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Update failed", ex);
            return false;
        }
    }

    /// <summary>Startup: delete the previous exe and any staged download (it's either installed or stale).</summary>
    public static void CleanupOldExe()
    {
        if (PackageInfo.IsPackaged) return;
        try
        {
            var old = AppPaths.ExePath + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch { /* still locked: try again next start */ }
        try { if (Directory.Exists(StagingFolder)) Directory.Delete(StagingFolder, true); } catch { }
    }
}
