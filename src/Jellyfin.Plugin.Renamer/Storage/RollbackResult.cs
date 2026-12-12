using System.Collections.Generic;

namespace Jellyfin.Plugin.Renamer.Storage;

/// <summary>
/// Summary report returned upon executing an undo/rollback operation.
/// </summary>
public class RollbackResult
{
    /// <summary>
    /// Gets or sets the target batch identifier rolled back.
    /// </summary>
    public string BatchId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the rollback completed successfully without critical errors.
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the number of files and directories successfully restored.
    /// </summary>
    public int RestoredCount { get; set; }

    /// <summary>
    /// Gets or sets any error or warning messages encountered during the rollback.
    /// </summary>
    public List<string> Errors { get; set; } = new();
}
