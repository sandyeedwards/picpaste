using PicPaste.Core.Settings;

namespace PicPaste.Core.Wheel;

/// <summary>Reads and writes wheel.json (and exported/imported wheel files). Never throws on read.</summary>
public static class WheelFile
{
    /// <summary>Loads a wheel file. Returns null if it doesn't exist or can't be parsed.</summary>
    public static WheelLayout? Load(string path) => JsonStore.TryRead<WheelLayout>(path)?.Normalize();

    public static WheelLayout? Parse(string json) => JsonStore.Deserialize<WheelLayout>(json)?.Normalize();

    public static void Save(string path, WheelLayout layout) => JsonStore.Write(path, layout);
}
