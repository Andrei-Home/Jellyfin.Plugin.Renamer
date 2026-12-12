using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Renamer.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.Renamer.ScheduledTasks;

/// <summary>
/// Background scheduled task for executing periodic automated media library renames.
/// </summary>
public class LibraryRenameTask : IScheduledTask
{
    private readonly RenameEngineService _renameEngine;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryRenameTask"/> class.
    /// </summary>
    public LibraryRenameTask(RenameEngineService renameEngine)
    {
        _renameEngine = renameEngine ?? throw new ArgumentNullException(nameof(renameEngine));
    }

    /// <inheritdoc />
    public string Name => "Rename Media Library";

    /// <inheritdoc />
    public string Key => "JellyfinLibraryRenamerTask";

    /// <inheritdoc />
    public string Description => "Standardizes, reorganizes, and renames files and sidecars in enabled media libraries.";

    /// <inheritdoc />
    public string Category => "Library";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        return _renameEngine.ExecuteAsync(
            targetLibraryIds: null,
            dryRun: false,
            triggerType: "ScheduledTask",
            progress: progress,
            cancellationToken: cancellationToken);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return
        [
            new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.WeeklyTrigger,
                DayOfWeek = DayOfWeek.Sunday,
                TimeOfDayTicks = TimeSpan.FromHours(3).Ticks
            }
        ];
    }
}
