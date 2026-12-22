using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SuperTray.Core.Models;
using Windows.Storage.Streams;

namespace SuperTray.Services;

/// <summary>
/// Loads WinUI 3 <see cref="ImageSource"/> icons from registry PNG snapshots or fallback Win32 executable icons
/// with an in-memory cache keyed by subkey name and snapshot hash.
/// Must be called on the UI thread (<c>DispatcherQueue</c>).
/// </summary>
public sealed class WindowsIconLoader
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;

    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Clears all cached icon instances. Call on full catalog refresh.
    /// </summary>
    public void ClearCache()
    {
        _cache.Clear();
    }

    /// <summary>
    /// Loads the icon for <paramref name="entry"/> from its PNG snapshot or executable file on disk,
    /// returning <c>null</c> if neither source succeeds. Must be invoked on the UI thread.
    /// </summary>
    public async Task<ImageSource?> LoadIconAsync(TrayIconEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        string cacheKey = BuildCacheKey(entry);
        if (_cache.TryGetValue(cacheKey, out ImageSource? cached))
        {
            return cached;
        }

        ImageSource? loaded = null;

        if (HasPngSignature(entry.IconSnapshotPng))
        {
            loaded = await TryLoadPngAsync(entry.IconSnapshotPng!).ConfigureAwait(true);
        }

        if (loaded is null &&
            !string.IsNullOrWhiteSpace(entry.ResolvedExecutablePath) &&
            File.Exists(entry.ResolvedExecutablePath))
        {
            loaded = TryLoadExecutableIcon(entry.ResolvedExecutablePath);
        }

        _cache[cacheKey] = loaded;
        return loaded;
    }

    private static string BuildCacheKey(TrayIconEntry entry)
    {
        string snapshotHash = entry.IconSnapshotPng is { Length: > 0 }
            ? Convert.ToHexString(SHA256.HashData(entry.IconSnapshotPng))
            : "none";

        return $"{entry.SubKeyName}|{snapshotHash}|{entry.ResolvedExecutablePath}";
    }

    private static bool HasPngSignature(byte[]? bytes)
    {
        return bytes is { Length: >= 8 }
            && bytes[0] == 0x89
            && bytes[1] == 0x50
            && bytes[2] == 0x4E
            && bytes[3] == 0x47;
    }

    private static async Task<ImageSource?> TryLoadPngAsync(byte[] pngBytes)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(pngBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);

            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? TryLoadExecutableIcon(string exePath)
    {
        IntPtr hIcon = IntPtr.Zero;
        IntPtr hdc = IntPtr.Zero;
        var iconInfo = default(ICONINFO);

        try
        {
            var shfi = new SHFILEINFOW();
            IntPtr result = SHGetFileInfoW(
                exePath,
                0,
                ref shfi,
                (uint)Marshal.SizeOf<SHFILEINFOW>(),
                ShgfiIcon | ShgfiLargeIcon);

            hIcon = shfi.hIcon;
            if (result == IntPtr.Zero || hIcon == IntPtr.Zero)
            {
                return null;
            }

            if (!GetIconInfo(hIcon, out iconInfo))
            {
                return null;
            }

            IntPtr targetBitmap = iconInfo.hbmColor != IntPtr.Zero ? iconInfo.hbmColor : iconInfo.hbmMask;
            if (targetBitmap == IntPtr.Zero)
            {
                return null;
            }

            if (GetObjectBitmap(targetBitmap, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0)
            {
                return null;
            }

            int width = bm.bmWidth;
            int height = iconInfo.hbmColor != IntPtr.Zero ? bm.bmHeight : bm.bmHeight / 2;
            if (width <= 0 || height <= 0 || width > 512 || height > 512)
            {
                return null;
            }

            hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                return null;
            }

            byte[] pixels = new byte[width * height * 4];
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height, // Top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb
            };

            if (iconInfo.hbmColor != IntPtr.Zero)
            {
                int lines = GetDIBits(hdc, iconInfo.hbmColor, 0, (uint)height, pixels, ref bmi, DibRgbColors);
                if (lines <= 0)
                {
                    return null;
                }

                bool hasAlpha = false;
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] != 0)
                    {
                        hasAlpha = true;
                        break;
                    }
                }

                if (!hasAlpha && iconInfo.hbmMask != IntPtr.Zero)
                {
                    ApplyMaskAlpha(hdc, iconInfo.hbmMask, width, height, pixels);
                }
                else if (hasAlpha)
                {
                    PremultiplyAlpha(pixels);
                }
            }
            else
            {
                // Monochrome fallback: invert mask region for visible pixels.
                int lines = GetDIBits(hdc, iconInfo.hbmMask, 0, (uint)height, pixels, ref bmi, DibRgbColors);
                if (lines <= 0)
                {
                    return null;
                }

                for (int i = 0; i < pixels.Length; i += 4)
                {
                    bool isTransparent = pixels[i] != 0;
                    if (isTransparent)
                    {
                        pixels[i] = 0;
                        pixels[i + 1] = 0;
                        pixels[i + 2] = 0;
                        pixels[i + 3] = 0;
                    }
                    else
                    {
                        pixels[i] = 255;
                        pixels[i + 1] = 255;
                        pixels[i + 2] = 255;
                        pixels[i + 3] = 255;
                    }
                }
            }

            var writeableBitmap = new WriteableBitmap(width, height);
            using Stream pixelStream = writeableBitmap.PixelBuffer.AsStream();
            pixelStream.Write(pixels, 0, pixels.Length);
            writeableBitmap.Invalidate();
            return writeableBitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (iconInfo.hbmColor != IntPtr.Zero)
            {
                DeleteObject(iconInfo.hbmColor);
            }

            if (iconInfo.hbmMask != IntPtr.Zero)
            {
                DeleteObject(iconInfo.hbmMask);
            }

            if (hdc != IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }

            if (hIcon != IntPtr.Zero)
            {
                DestroyIcon(hIcon);
            }
        }
    }

    private static void ApplyMaskAlpha(IntPtr hdc, IntPtr hbmMask, int width, int height, byte[] pixels)
    {
        byte[] maskPixels = new byte[width * height * 4];
        var maskBmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BiRgb
        };

        int maskLines = GetDIBits(hdc, hbmMask, 0, (uint)height, maskPixels, ref maskBmi, DibRgbColors);
        if (maskLines <= 0)
        {
            for (int i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
            return;
        }

        for (int i = 0; i < pixels.Length; i += 4)
        {
            bool maskedOut = maskPixels[i] != 0 || maskPixels[i + 1] != 0 || maskPixels[i + 2] != 0;
            if (maskedOut)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
                pixels[i + 3] = 0;
            }
            else
            {
                pixels[i + 3] = 255;
            }
        }
    }

    private static void PremultiplyAlpha(byte[] pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = pixels[i + 3];
            if (alpha == 0)
            {
                pixels[i] = 0;
                pixels[i + 1] = 0;
                pixels[i + 2] = 0;
            }
            else if (alpha < 255)
            {
                pixels[i] = (byte)((pixels[i] * alpha + 127) / 255);
                pixels[i + 1] = (byte)((pixels[i + 1] * alpha + 127) / 255);
                pixels[i + 2] = (byte)((pixels[i + 2] * alpha + 127) / 255);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFOW psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW", SetLastError = true)]
    private static extern int GetObjectBitmap(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint start,
        uint cLines,
        [Out] byte[]? lpvBits,
        ref BITMAPINFOHEADER lpbmi,
        uint usage);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
