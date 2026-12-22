namespace SuperTray.Core.Models;

/// <summary>
/// Summary report returned after restoring a <see cref="TraySnapshot"/> to the registry store.
/// </summary>
public sealed class SnapshotRestoreReport
{
    /// <summary>
    /// Gets or sets the number of existing or reconciled entries whose visibility was updated.
    /// </summary>
    public int UpdatedCount { get; set; }

    /// <summary>
    /// Gets or sets the number of deleted entries restored from the snapshot.
    /// </summary>
    public int RestoredDeletedCount { get; set; }

    /// <summary>
    /// Gets or sets the number of snapshot entries skipped (for example, deleted entries when restoration is disabled).
    /// </summary>
    public int SkippedCount { get; set; }
}
