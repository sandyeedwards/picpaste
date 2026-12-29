using System;
using System.Threading.Tasks;
using Microsoft.Win32;
using PicPaste.Interop;
using PicPaste.Logging;
using Windows.ApplicationModel;

namespace PicPaste.Settings;

/// <summary>
/// "Start with Windows".
///   * Portable exe: HKCU\Software\Microsoft\Windows\CurrentVersion\Run (no admin needed).
///   * MSIX package: the package's startup task (declared as "PicPasteStartup" in AppxManifest.template.xml).
///     A packaged app can't use the Run key (its registry writes are private to the package). The startup
///     task also shows in Task Manager / Settings > Apps > Startup, and if the user turns it off there,
///     only they can turn it back on.
/// </summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PicPaste";
    private const string StartupTaskId = "PicPasteStartup";

    private static string Command => $"\"{AppPaths.ExePath}\"";

    public static bool IsEnabled
    {
        get
        {
            if (PackageInfo.IsPackaged)
            {
                var state = TaskState();
                return state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            }
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string;
            }
            catch { return false; }
        }
    }

    /// <summary>Turns it on or off. Returns a message to show the user when Windows won't allow it, else null.</summary>
    public static string? Set(bool enabled)
    {
        if (PackageInfo.IsPackaged) return SetPackaged(enabled);
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.Error("Could not change Start with Windows", ex); }
        return null;
    }

    /// <summary>If the portable exe was moved, point the existing entry at the new location.</summary>
    public static void RefreshPathIfEnabled()
    {
        if (PackageInfo.IsPackaged) return; // Windows knows where the package is
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(ValueName) is string current &&
                !string.Equals(current, Command, StringComparison.OrdinalIgnoreCase))
                key.SetValue(ValueName, Command);
        }
        catch { }
    }

    // ---- MSIX startup task ------------------------------------------------------------------

    private static StartupTaskState? TaskState()
    {
        try { return Run(() => StartupTask.GetAsync(StartupTaskId).AsTask()).State; }
        catch (Exception ex) { Log.Warn("Could not read the startup task: " + ex.Message); return null; }
    }

    private static string? SetPackaged(bool enabled)
    {
        try
        {
            var task = Run(() => StartupTask.GetAsync(StartupTaskId).AsTask());
            if (!enabled)
            {
                task.Disable();
                return null;
            }
            var state = Run(() => task.RequestEnableAsync().AsTask());
            Log.Info("Start with Windows: " + state);
            return state switch
            {
                StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => null,
                StartupTaskState.DisabledByUser =>
                    "Start with Windows was turned off in Windows settings, so PicPaste can't turn it back on. " +
                    "Open Settings > Apps > Startup and switch PicPaste on there.",
                StartupTaskState.DisabledByPolicy => "Your organisation's settings don't allow PicPaste to start with Windows.",
                _ => null,
            };
        }
        catch (Exception ex)
        {
            Log.Error("Could not change Start with Windows", ex);
            return null;
        }
    }

    /// <summary>Waits for a Windows API call off the UI thread (blocking the UI thread on it could hang).</summary>
    private static T Run<T>(Func<Task<T>> call) => Task.Run(call).GetAwaiter().GetResult();
}
