using System;

namespace Jellyfin.Plugin.Renamer.Storage;

/// <summary>
/// Represents a recorded rename execution batch.
/// </summary>
public class JournalBatch
{
    /// <summary>
    /// Gets or sets the unique batch identifier.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the ISO-8601 creation timestamp.
    /// </summary>
    public string Timestamp { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the trigger mechanism (e.g. "Manual", "ScheduledTask", "Realtime").
    /// </summary>
    public string TriggerType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the number of files and folders renamed.
    /// </summary>
    public int ItemCount { get; set; }

    /// <summary>
    /// Gets or sets the completion status (e.g. "Completed", "Failed", "RolledBack").
    /// </summary>
    public string Status { get; set; } = string.Empty;
}
