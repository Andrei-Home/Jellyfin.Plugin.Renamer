using System;

namespace Jellyfin.Plugin.Renamer.Model;

/// <summary>
/// Represents a proposed rename or move operation for an item or sidecar.
/// </summary>
public class PlannedOperation
{
    /// <summary>
    /// Gets or sets the unique item ID in Jellyfin.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the human-readable item title.
    /// </summary>
    public string ItemName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the current physical file/directory path.
    /// </summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the planned target path.
    /// </summary>
    public string TargetPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the operation classification.
    /// </summary>
    public RenameOperationType OperationType { get; set; }

    /// <summary>
    /// Gets or sets the metadata match verification status.
    /// </summary>
    public MetadataMatchStatus MatchStatus { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this item is currently in an active playback or transcoding session.
    /// </summary>
    public bool IsActiveInPlayback { get; set; }

    /// <summary>
    /// Gets or sets the detected hardlink count for the file.
    /// </summary>
    public int HardlinkCount { get; set; } = 1;

    /// <summary>
    /// Gets or sets the library ID that owns this item.
    /// </summary>
    public Guid LibraryId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the owning library is restricted to dry-run mode only.
    /// </summary>
    public bool IsDryRunOnlyLibrary { get; set; }

    /// <summary>
    /// Gets or sets whether this operation can safely proceed.
    /// </summary>
    public bool CanExecute { get; set; } = true;

    /// <summary>
    /// Gets or sets an informational status or reason if skipped or blocked.
    /// </summary>
    public string? StatusMessage { get; set; }
}
