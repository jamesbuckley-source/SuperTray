using System.Runtime.InteropServices;

namespace SuperTray.Services;

/// <summary>
/// Detects whether the application is running inside an MSIX package container or as an unpackaged portable executable.
/// </summary>
public static class PackageEnvironment
{
    private const int ErrorSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;
    private const int AppModelErrorNoPackage = 15700;

    private static readonly Lazy<bool> CachedIsPackaged = new(DetectIsPackaged);

    /// <summary>
    /// Gets a human-readable packaging mode label (<c>"MSIX"</c> or <c>"Portable"</c>).
    /// </summary>
    public static string PackageModeLabel => IsPackaged() ? "MSIX" : "Portable";

    /// <summary>
    /// Returns <c>true</c> if the current process has MSIX package identity; otherwise <c>false</c>.
    /// </summary>
    public static bool IsPackaged() => CachedIsPackaged.Value;

    private static bool DetectIsPackaged()
    {
        try
        {
            uint length = 256;
            char[] buffer = new char[length];
            int result = GetCurrentPackageFullName(ref length, buffer);

            if (result == ErrorInsufficientBuffer && length > 0)
            {
                buffer = new char[length];
                result = GetCurrentPackageFullName(ref length, buffer);
            }

            if (result == ErrorSuccess)
            {
                return true;
            }

            if (result == AppModelErrorNoPackage)
            {
                return false;
            }

            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(
        ref uint packageFullNameLength,
        [Out] char[]? packageFullName);
}
