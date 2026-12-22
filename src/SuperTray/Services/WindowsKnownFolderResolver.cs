using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SuperTray.Core.Interfaces;

namespace SuperTray.Services;

/// <summary>
/// Resolves Windows Known Folder GUIDs via <c>SHGetKnownFolderPath</c>.
/// </summary>
public sealed class WindowsKnownFolderResolver : IKnownFolderResolver
{
    private readonly ConcurrentDictionary<Guid, string?> _cache = new();

    /// <inheritdoc />
    public string? ResolveKnownFolder(Guid folderId)
    {
        if (folderId == Guid.Empty)
        {
            return null;
        }

        return _cache.GetOrAdd(folderId, ResolveKnownFolderCore);
    }

    private static string? ResolveKnownFolderCore(Guid folderId)
    {
        IntPtr ppszPath = IntPtr.Zero;
        try
        {
            Guid rfid = folderId;
            int hr = SHGetKnownFolderPath(ref rfid, 0, IntPtr.Zero, out ppszPath);
            if (hr != 0 || ppszPath == IntPtr.Zero)
            {
                return null;
            }

            string? path = Marshal.PtrToStringUni(ppszPath);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (ppszPath != IntPtr.Zero)
            {
                CoTaskMemFree(ppszPath);
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(
        ref Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoTaskMemFree(IntPtr pv);
}
