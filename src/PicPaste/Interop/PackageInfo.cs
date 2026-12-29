using System;
using System.Runtime.InteropServices;

namespace PicPaste.Interop;

/// <summary>
/// Tells whether PicPaste is running as an installed MSIX package (the signed Prologue build, installed from
/// the .appinstaller on the network share) or as the plain portable exe.
///
/// As a package, Windows handles a few things differently:
///   * updates come from App Installer (the share), so PicPaste's own updater stays off;
///   * "Start with Windows" uses the package's startup task, not the HKCU Run key;
///   * the exe lives in a read-only Program Files\WindowsApps folder.
/// </summary>
public static class PackageInfo
{
    private const int AppModelErrorNoPackage = 15700;
    private static readonly Lazy<bool> Packaged = new(Detect);

    public static bool IsPackaged => Packaged.Value;

    private static bool Detect()
    {
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            return result != AppModelErrorNoPackage;
        }
        catch
        {
            return false; // very old Windows without the API: certainly not packaged
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, char[]? packageFullName);
}
