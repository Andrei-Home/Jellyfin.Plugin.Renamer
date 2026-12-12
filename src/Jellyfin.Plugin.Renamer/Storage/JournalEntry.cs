namespace Jellyfin.Plugin.Renamer.Storage;

/// <summary>
/// Represents an individual file or directory move recorded in the journal.
/// </summary>
public class JournalEntry
{
    /// <summary>
    /// Gets or sets the primary key ID.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Gets or sets the owning batch ID.
    /// </summary>
    public string BatchId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Jellyfin item ID.
    /// </summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the original source path prior to move.
    /// </summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the target destination path.
    /// </summary>
    public string TargetPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this entry represents a directory move.
    /// </summary>
    public bool IsDirectory { get; set; }

    /// <summary>
    /// Gets or sets the execution timestamp.
    /// </summary>
    public string Timestamp { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this operation was subsequently rolled back.
    /// </summary>
    public bool RolledBack { get; set; }
}
