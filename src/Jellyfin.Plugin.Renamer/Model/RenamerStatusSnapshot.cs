using System;

namespace Jellyfin.Plugin.Renamer.Model;

/// <summary>
/// Represents the current execution status of the renamer engine.
/// </summary>
public class RenamerStatusSnapshot
{
    /// <summary>
    /// Gets or sets a value indicating whether a rename execution batch is currently running.
    /// </summary>
    public bool IsRunning { get; set; }

    /// <summary>
    /// Gets or sets the active or most recent batch identifier.
    /// </summary>
    public string? ActiveBatchId { get; set; }

    /// <summary>
    /// Gets or sets the trigger source of the active or most recent run.
    /// </summary>
    public string? TriggerType { get; set; }

    /// <summary>
    /// Gets or sets the completion percentage (0 to 100).
    /// </summary>
    public double ProgressPercentage { get; set; }

    /// <summary>
    /// Gets or sets the current human-readable status message.
    /// </summary>
    public string CurrentActivity { get; set; } = "Idle";

    /// <summary>
    /// Gets or sets the UTC timestamp of when the last run started.
    /// </summary>
    public DateTime? LastStartedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the UTC timestamp of when the last run completed.
    /// </summary>
    public DateTime? LastCompletedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the number of items renamed in the latest run.
    /// </summary>
    public int LastRenamedCount { get; set; }

    /// <summary>
    /// Gets or sets the number of items skipped in the latest run.
    /// </summary>
    public int LastSkippedCount { get; set; }

    /// <summary>
    /// Gets or sets the number of errors in the latest run.
    /// </summary>
    public int LastErrorCount { get; set; }
}
