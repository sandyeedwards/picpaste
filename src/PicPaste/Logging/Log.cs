using System;
using System.IO;
using System.Text;

namespace PicPaste.Logging;

/// <summary>
/// Small rolling text log in %LOCALAPPDATA%\PicPaste\logs.
/// picpaste.log rolls to picpaste.1.log … picpaste.3.log at 1 MB, so it never uses more than ~4 MB.
/// Thread-safe; never throws.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private const int KeepFiles = 3;
    private static readonly object Gate = new();
    private static string? _path;

    public static void Init(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, "picpaste.log");
        }
        catch { /* logging must never break the app */ }
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} [{Environment.CurrentManagedThreadId}] {message}{Environment.NewLine}";
        System.Diagnostics.Debug.Write(line);
        if (_path is null) return;
        lock (Gate)
        {
            try
            {
                var fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > MaxBytes) Roll();
                File.AppendAllText(_path, line, Encoding.UTF8);
            }
            catch { /* ignore */ }
        }
    }

    private static void Roll()
    {
        var dir = Path.GetDirectoryName(_path)!;
        string Name(int i) => Path.Combine(dir, i == 0 ? "picpaste.log" : $"picpaste.{i}.log");
        File.Delete(Name(KeepFiles));
        for (int i = KeepFiles - 1; i >= 0; i--)
            if (File.Exists(Name(i))) File.Move(Name(i), Name(i + 1), overwrite: true);
    }
}
