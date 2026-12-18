namespace PicPaste.Core.Update;

/// <summary>Reads the version.txt in the update folder and compares versions.</summary>
public static class UpdateInfo
{
    public const string VersionFileName = "version.txt";
    public const string ExeFileName = "PicPaste.exe";

    /// <summary>Parses "1.2.3" (optionally with a leading "v" and trailing text on later lines).</summary>
    public static Version? ParseVersionText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var first = text.Trim().Split('\n')[0].Trim().TrimStart('v', 'V');
        return Version.TryParse(first, out var v) ? Normalize(v) : null;
    }

    /// <summary>
    /// Optional checksum line in version.txt: "sha256=&lt;64 hex chars&gt;". Returns the lower-case hex, or null.
    /// The updater refuses a downloaded exe whose SHA-256 doesn't match.
    /// </summary>
    public static string? ParseSha256(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("sha256", StringComparison.OrdinalIgnoreCase)) continue;
            var hex = line[6..].TrimStart(' ', '=', ':').Trim().ToLowerInvariant();
            return hex.Length == 64 && hex.All(Uri.IsHexDigit) ? hex : null;
        }
        return null;
    }

    public static bool IsNewer(Version? available, Version current) =>
        available is not null && Normalize(available) > Normalize(current);

    // Treat missing parts as 0 so "1.2" == "1.2.0.0".
    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
