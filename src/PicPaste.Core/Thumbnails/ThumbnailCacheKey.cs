using System.Security.Cryptography;
using System.Text;

namespace PicPaste.Core.Thumbnails;

/// <summary>
/// Cache key for a thumbnail: path (case-insensitive) + last-modified time + size + pixel size.
/// If the file changes, its modified time or size changes, so the old cache entry is simply never used again.
/// </summary>
public readonly record struct ThumbnailCacheKey(string Path, DateTime ModifiedUtc, long Size, int PixelSize)
{
    /// <summary>Key used by the in-memory cache.</summary>
    public string MemoryKey =>
        $"{Path.ToLowerInvariant()}|{ModifiedUtc.ToUniversalTime().Ticks}|{Size}|{PixelSize}";

    /// <summary>File name used by the disk cache (SHA-1 hex of the key, so any path becomes a safe name).</summary>
    public string FileName
    {
        get
        {
            var hash = SHA1.HashData(Encoding.UTF8.GetBytes(MemoryKey));
            return Convert.ToHexString(hash).ToLowerInvariant() + ".png";
        }
    }
}
