using System.Text.Json;
using System.Text.Json.Serialization;

namespace PicPaste.Core.Settings;

/// <summary>
/// Tiny helper for reading and writing the app's JSON files.
/// Reads never throw (a corrupt file gives back null so callers fall back to defaults).
/// Writes go to a temp file first and then replace the original, so a crash can't leave half a file.
/// </summary>
public static class JsonStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Last read error (for logging by the caller); null when the last read worked.</summary>
    public static string? LastError { get; private set; }

    public static T? TryRead<T>(string path) where T : class
    {
        LastError = null;
        try
        {
            if (!File.Exists(path)) return null;
            return Deserialize<T>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            LastError = $"{path}: {ex.Message}";
            return null;
        }
    }

    public static T? Deserialize<T>(string json) where T : class
    {
        LastError = null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static void Write<T>(string path, T value)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Serialize(value));
        File.Move(tmp, path, overwrite: true);
    }
}
