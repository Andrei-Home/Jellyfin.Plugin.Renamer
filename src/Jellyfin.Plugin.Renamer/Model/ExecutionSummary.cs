using System.Collections.Generic;

namespace Jellyfin.Plugin.Renamer.Model;

/// <summary>
/// Summary report of an executed rename batch.
/// </summary>
public class ExecutionSummary
{
    /// <summary>
    /// Gets or sets the batch identifier.
    /// </summary>
    public string BatchId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this execution was a dry-run.
    /// </summary>
    public bool IsDryRun { get; set; }

    /// <summary>
    /// Gets or sets the total number of items evaluated.
    /// </summary>
    public int TotalEvaluated { get; set; }

    /// <summary>
    /// Gets or sets the number of files/folders successfully renamed or planned.
    /// </summary>
    public int RenamedCount { get; set; }

    /// <summary>
    /// Gets or sets the number of items skipped due to policy or collision.
    /// </summary>
    public int SkippedCount { get; set; }

    /// <summary>
    /// Gets or sets the list of detailed planned or executed operations.
    /// </summary>
    public List<PlannedOperation> Operations { get; set; } = new();

    /// <summary>
    /// Gets or sets any error messages encountered during execution.
    /// </summary>
    public List<string> Errors { get; set; } = new();
}
