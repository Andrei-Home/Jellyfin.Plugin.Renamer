using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Renamer.Configuration;

namespace Jellyfin.Plugin.Renamer.Model;

/// <summary>
/// Represents a discovered Jellyfin virtual folder/library and its renamer configuration status.
/// </summary>
public class LibraryInfoDto
{
    /// <summary>
    /// Gets or sets the library unique identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the display name of the library.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Jellyfin collection type (e.g., movies, tvshows, mixed).
    /// </summary>
    public string CollectionType { get; set; } = "mixed";

    /// <summary>
    /// Gets or sets the underlying physical directory locations configured for this library.
    /// </summary>
    public IReadOnlyList<string> Locations { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets a value indicating whether renaming is enabled for this library.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets per-library configuration overrides.
    /// </summary>
    public LibraryConfiguration Settings { get; set; } = new();
}

/// <summary>
/// Payload for updating library selection and per-library configuration overrides.
/// </summary>
public class UpdateLibrariesRequest
{
    /// <summary>
    /// Gets or sets the list of enabled library IDs.
    /// </summary>
    public List<Guid> EnabledLibraryIds { get; set; } = new();

    /// <summary>
    /// Gets or sets per-library settings keyed by library GUID string.
    /// </summary>
    public Dictionary<string, LibraryConfiguration> PerLibrarySettings { get; set; } = new();
}

/// <summary>
/// Request body for previewing rename operations.
/// </summary>
public class RenamePreviewRequest
{
    /// <summary>
    /// Gets or sets an optional subset of library IDs to preview.
    /// </summary>
    public List<Guid>? LibraryIds { get; set; }

    /// <summary>
    /// Gets or sets an optional subset of specific item IDs to preview.
    /// </summary>
    public List<Guid>? ItemIds { get; set; }
}

/// <summary>
/// Request body for executing rename operations.
/// </summary>
public class RenameExecuteRequest
{
    /// <summary>
    /// Gets or sets an optional subset of library IDs to process.
    /// </summary>
    public List<Guid>? LibraryIds { get; set; }

    /// <summary>
    /// Gets or sets an optional subset of specific item IDs to process.
    /// </summary>
    public List<Guid>? ItemIds { get; set; }

    /// <summary>
    /// Gets or sets an optional explicit dry-run override; defaults to plugin configuration when null.
    /// </summary>
    public bool? DryRun { get; set; }
}

/// <summary>
/// Request body for rolling back a transaction batch.
/// </summary>
public class UndoBatchRequest
{
    /// <summary>
    /// Gets or sets the batch identifier to revert.
    /// </summary>
    public string BatchId { get; set; } = string.Empty;
}

/// <summary>
/// Request body for manually pruning journal history.
/// </summary>
public class PruneJournalRequest
{
    /// <summary>
    /// Gets or sets optional retention window in days; falls back to configured JournalRetentionDays when null.
    /// </summary>
    public int? RetentionDays { get; set; }
}

/// <summary>
/// Response payload for manual journal retention pruning.
/// </summary>
public class PruneJournalResponse
{
    /// <summary>
    /// Gets or sets the number of records removed.
    /// </summary>
    public int PrunedCount { get; set; }

    /// <summary>
    /// Gets or sets the effective retention period in days.
    /// </summary>
    public int RetentionDays { get; set; }
}

/// <summary>
/// Request for finding or deleting library subfolders below a size threshold.
/// </summary>
public class FolderCleanupRequest
{
    /// <summary>
    /// Gets or sets the Jellyfin library identifier.
    /// </summary>
    public Guid LibraryId { get; set; }

    /// <summary>
    /// Gets or sets the maximum folder size in megabytes; folders strictly smaller than this are selected.
    /// </summary>
    public long ThresholdMegabytes { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether to report candidates without deleting them.
    /// </summary>
    public bool DryRun { get; set; } = true;
}

/// <summary>
/// Result of a library folder cleanup scan.
/// </summary>
public class FolderCleanupSummary
{
    /// <summary>
    /// Gets or sets a value indicating whether this was a dry run.
    /// </summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// Gets or sets the configured threshold in bytes.
    /// </summary>
    public long ThresholdBytes { get; set; }

    /// <summary>
    /// Gets the folders that were selected, deleted, or could not be processed.
    /// </summary>
    public List<FolderCleanupItem> Items { get; } = new();

    /// <summary>
    /// Gets the count of folders that were removed.
    /// </summary>
    public int DeletedCount => Items.Count(item => item.Status == "Deleted");

    /// <summary>
    /// Gets the count of folders that would be removed in dry-run mode.
    /// </summary>
    public int WouldDeleteCount => Items.Count(item => item.Status == "WouldDelete");

    /// <summary>
    /// Gets the count of folders that could not be processed.
    /// </summary>
    public int ErrorCount => Items.Count(item => item.Status == "Failed");
}

/// <summary>
/// Describes a folder considered by the cleanup scan.
/// </summary>
public class FolderCleanupItem
{
    /// <summary>
    /// Gets or sets the full path of the folder.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the recursive size in bytes when it could be calculated.
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the result status: WouldDelete, Deleted, or Failed.
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the failure detail when processing could not complete.
    /// </summary>
    public string? Message { get; set; }
}

/// <summary>
/// Request body for live template validation and sample formatting.
/// </summary>
public class TemplateValidationRequest
{
    /// <summary>
    /// Gets or sets the template string to validate.
    /// </summary>
    public string Template { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the template is a folder path template (allowing directory separators).
    /// </summary>
    public bool IsFolderTemplate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether sample tokens should represent a TV episode rather than a movie.
    /// </summary>
    public bool IsEpisode { get; set; }

    /// <summary>
    /// Gets or sets optional whitespace replacement string.
    /// </summary>
    public string? SpaceReplacement { get; set; }

    /// <summary>
    /// Gets or sets optional illegal character replacement string.
    /// </summary>
    public string? IllegalCharacterReplacement { get; set; }
}

/// <summary>
/// Response payload for template validation and sample preview.
/// </summary>
public class TemplateValidationResponse
{
    /// <summary>
    /// Gets or sets a value indicating whether the template syntax is valid.
    /// </summary>
    public bool IsValid { get; set; }

    /// <summary>
    /// Gets or sets the rendered sample filename or folder path.
    /// </summary>
    public string SampleOutput { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets any unrecognized tokens or syntax warnings.
    /// </summary>
    public List<string> Warnings { get; set; } = new();
}
