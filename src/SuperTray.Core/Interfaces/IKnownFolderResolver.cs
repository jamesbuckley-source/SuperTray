namespace SuperTray.Core.Interfaces;

/// <summary>
/// Resolves Windows Known Folder GUIDs to filesystem directory paths.
/// </summary>
public interface IKnownFolderResolver
{
    /// <summary>
    /// Resolves a Known Folder GUID (for example, <c>FOLDERID_LocalAppData</c>) to its directory path, or <c>null</c> if unavailable.
    /// </summary>
    string? ResolveKnownFolder(Guid folderId);
}
