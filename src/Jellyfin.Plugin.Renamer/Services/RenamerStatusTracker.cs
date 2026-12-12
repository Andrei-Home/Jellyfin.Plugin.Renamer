using System;
using Jellyfin.Plugin.Renamer.Model;

namespace Jellyfin.Plugin.Renamer.Services;

/// <summary>
/// Thread-safe singleton tracker for live rename progress and recent execution telemetry.
/// </summary>
public class RenamerStatusTracker
{
    private readonly object _sync = new();
    private RenamerStatusSnapshot _current = new();

    /// <summary>
    /// Marks the beginning of a rename execution run.
    /// </summary>
    public void BeginRun(string batchId, string triggerType)
    {
        lock (_sync)
        {
            _current = new RenamerStatusSnapshot
            {
                IsRunning = true,
                ActiveBatchId = batchId,
                TriggerType = triggerType,
                ProgressPercentage = 0,
                CurrentActivity = $"Starting {triggerType} batch...",
                LastStartedAtUtc = DateTime.UtcNow,
                LastCompletedAtUtc = _current.LastCompletedAtUtc
            };
        }
    }

    /// <summary>
    /// Updates progress during an active execution run.
    /// </summary>
    public void UpdateProgress(double percentage, string activity)
    {
        lock (_sync)
        {
            _current.ProgressPercentage = Math.Clamp(percentage, 0.0, 100.0);
            _current.CurrentActivity = activity;
        }
    }

    /// <summary>
    /// Marks completion of the execution run with final summary counts.
    /// </summary>
    public void CompleteRun(ExecutionSummary summary)
    {
        lock (_sync)
        {
            _current.IsRunning = false;
            _current.ProgressPercentage = 100.0;
            _current.CurrentActivity = summary.Errors.Count > 0 ? "Completed with errors" : "Idle";
            _current.LastCompletedAtUtc = DateTime.UtcNow;
            _current.LastRenamedCount = summary.RenamedCount;
            _current.LastSkippedCount = summary.SkippedCount;
            _current.LastErrorCount = summary.Errors.Count;
        }
    }

    /// <summary>
    /// Marks an aborted or failed run.
    /// </summary>
    public void FailRun(string errorMessage)
    {
        lock (_sync)
        {
            _current.IsRunning = false;
            _current.CurrentActivity = $"Failed: {errorMessage}";
            _current.LastCompletedAtUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Returns an immutable copy of the current status snapshot.
    /// </summary>
    public RenamerStatusSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            return new RenamerStatusSnapshot
            {
                IsRunning = _current.IsRunning,
                ActiveBatchId = _current.ActiveBatchId,
                TriggerType = _current.TriggerType,
                ProgressPercentage = _current.ProgressPercentage,
                CurrentActivity = _current.CurrentActivity,
                LastStartedAtUtc = _current.LastStartedAtUtc,
                LastCompletedAtUtc = _current.LastCompletedAtUtc,
                LastRenamedCount = _current.LastRenamedCount,
                LastSkippedCount = _current.LastSkippedCount,
                LastErrorCount = _current.LastErrorCount
            };
        }
    }
}
