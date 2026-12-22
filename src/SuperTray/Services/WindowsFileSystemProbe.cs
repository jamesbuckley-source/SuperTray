using System.Diagnostics;
using SuperTray.Core.Interfaces;

namespace SuperTray.Services;

/// <summary>
/// Windows filesystem and PE version metadata probe for Safe Mode classification and app display naming.
/// </summary>
public sealed class WindowsFileSystemProbe : IFileSystemProbe
{
    /// <inheritdoc />
    public bool FileExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public bool IsFixedLocalDriveReady(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string trimmed = path.Trim();

            if (trimmed.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string? root;
            if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal) &&
                trimmed.Length >= 6 &&
                char.IsLetter(trimmed[4]) &&
                trimmed[5] == ':')
            {
                root = $"{trimmed[4]}:\\";
            }
            else
            {
                root = Path.GetPathRoot(trimmed);
            }

            if (string.IsNullOrWhiteSpace(root) ||
                root.StartsWith(@"\\", StringComparison.Ordinal) ||
                root.Length < 2 ||
                !char.IsLetter(root[0]) ||
                root[1] != ':')
            {
                return false;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady && drive.DriveType == DriveType.Fixed;
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public string? TryGetProductOrDescriptionName(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        try
        {
            if (!File.Exists(exePath))
            {
                return null;
            }

            FileVersionInfo info = FileVersionInfo.GetVersionInfo(exePath);

            if (!string.IsNullOrWhiteSpace(info.ProductName))
            {
                return info.ProductName.Trim();
            }

            if (!string.IsNullOrWhiteSpace(info.FileDescription))
            {
                return info.FileDescription.Trim();
            }

            return null;
        }
        catch
        {
            return null;
        }
    }
}
