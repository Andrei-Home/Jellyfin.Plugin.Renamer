using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Engine;
using Jellyfin.Plugin.Renamer.Model;
using Jellyfin.Plugin.Renamer.Safety;
using Jellyfin.Plugin.Renamer.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Renamer.Services;

/// <summary>
/// Core orchestrator for planning, simulating, and executing media library renaming operations.
/// </summary>
public class RenameEngineService
{
    private readonly ILibraryManager _libraryManager;
    private readonly ISessionManager _sessionManager;
    private readonly ITokenResolver _tokenResolver;
    private readonly IHardlinkDetector _hardlinkDetector;
    private readonly SqliteJournalManager _journalManager;
    private readonly RenamerStatusTracker _statusTracker;
    private readonly ActivePlaySessionGuard _sessionGuard;
    private readonly ILogger<RenameEngineService> _logger;
    private readonly SemaphoreSlim _executionLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, byte> _activeItemSyncs = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RenameEngineService"/> class.
    /// </summary>
    public RenameEngineService(
        ILibraryManager libraryManager,
        ISessionManager sessionManager,
        ITokenResolver tokenResolver,
        IHardlinkDetector hardlinkDetector,
        SqliteJournalManager journalManager,
        ILogger<RenameEngineService> logger,
        RenamerStatusTracker? statusTracker = null)
    {
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _sessionManager = sessionManager ?? throw new ArgumentNullException(nameof(sessionManager));
        _tokenResolver = tokenResolver ?? throw new ArgumentNullException(nameof(tokenResolver));
        _hardlinkDetector = hardlinkDetector ?? throw new ArgumentNullException(nameof(hardlinkDetector));
        _journalManager = journalManager ?? throw new ArgumentNullException(nameof(journalManager));
        _statusTracker = statusTracker ?? new RenamerStatusTracker();
        _sessionGuard = new ActivePlaySessionGuard(_sessionManager);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Generates a preview diff of actionable rename operations without modifying any files on disk.
    /// </summary>
    public Task<IReadOnlyList<PlannedOperation>> PreviewAsync(
        IReadOnlyList<Guid>? targetLibraryIds = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<Guid>? targetItemIds = null,
        PluginConfiguration? configurationOverride = null)
    {
        var config = configurationOverride ?? Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var evaluated = EvaluateCandidateOperations(config, targetLibraryIds, targetItemIds, cancellationToken);
        var actionable = evaluated.Where(IsActionable).ToList();

        return Task.FromResult<IReadOnlyList<PlannedOperation>>(actionable);
    }

    /// <summary>
    /// Returns true while the engine is updating an item's library record in-place, allowing event watchers to ignore self-triggered updates.
    /// </summary>
    public bool IsSyncingItem(Guid itemId) => _activeItemSyncs.ContainsKey(itemId);

    /// <summary>
    /// Executes renaming on library items with full safety checks and transaction journaling.
    /// </summary>
    public async Task<ExecutionSummary> ExecuteAsync(
        IReadOnlyList<Guid>? targetLibraryIds = null,
        bool dryRun = true,
        string triggerType = "Manual",
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<Guid>? targetItemIds = null,
        PluginConfiguration? configurationOverride = null)
    {
        var config = configurationOverride ?? Plugin.Instance?.Configuration ?? new PluginConfiguration();
        string batchId = Guid.NewGuid().ToString("N");

        var summary = new ExecutionSummary
        {
            BatchId = batchId,
            IsDryRun = dryRun
        };

        await _executionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _statusTracker.BeginRun(batchId, dryRun ? $"{triggerType} (DryRun)" : triggerType);

            try
            {
                var plannedOperations = EvaluateCandidateOperations(
                    config,
                    targetLibraryIds,
                    targetItemIds,
                    cancellationToken);
                var executableOps = plannedOperations.Where(IsActionable).ToList();

                summary.TotalEvaluated = plannedOperations.Count;

                if (dryRun)
                {
                    summary.Operations = executableOps;
                    summary.RenamedCount = executableOps.Count;
                    summary.SkippedCount = plannedOperations.Count - executableOps.Count;
                    _statusTracker.CompleteRun(summary);
                    return summary;
                }

                summary.Operations = plannedOperations;
                if (executableOps.Count == 0)
                {
                    summary.SkippedCount = plannedOperations.Count;
                    _statusTracker.CompleteRun(summary);
                    return summary;
                }

                _journalManager.CreateBatch(batchId, triggerType);

                int dryRunOnlySkipped = plannedOperations.Count(o => o.CanExecute && o.IsDryRunOnlyLibrary);
                int completed = 0;
                bool anyFolderRestructured = false;
                var movedMediaItems = new List<(Guid ItemId, string TargetPath)>();
                var failedMediaItems = new HashSet<Guid>();

                foreach (var op in executableOps)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _statusTracker.UpdateProgress(
                        (double)completed / Math.Max(1, executableOps.Count) * 100.0,
                        $"Moving {Path.GetFileName(op.SourcePath)}");

                    if (op.OperationType == RenameOperationType.SidecarFile && failedMediaItems.Contains(op.ItemId))
                    {
                        summary.Errors.Add($"Skipped sidecar '{op.SourcePath}' because primary media file move failed.");
                        summary.SkippedCount++;
                        completed++;
                        progress?.Report((double)completed / Math.Max(1, executableOps.Count) * 100.0);
                        continue;
                    }

                    try
                    {
                        if (!File.Exists(op.SourcePath))
                        {
                            if (op.OperationType == RenameOperationType.MediaFile)
                            {
                                failedMediaItems.Add(op.ItemId);
                            }

                            summary.Errors.Add($"Source file no longer exists: {op.SourcePath}");
                            summary.SkippedCount++;
                            completed++;
                            progress?.Report((double)completed / Math.Max(1, executableOps.Count) * 100.0);
                            continue;
                        }

                        string? sourceDir = Path.GetDirectoryName(op.SourcePath);
                        string? targetDir = Path.GetDirectoryName(op.TargetPath);
                        if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                        {
                            Directory.CreateDirectory(targetDir);
                            anyFolderRestructured = true;
                        }
                        else if (!string.Equals(sourceDir, targetDir, StringComparison.OrdinalIgnoreCase))
                        {
                            anyFolderRestructured = true;
                        }

                        // Sidecar target availability was verified at batch start by CollisionDetector;
                        // allow overwrite for sidecars in case a background saver auto-generated an NFO mid-move.
                        bool overwriteTarget = op.OperationType == RenameOperationType.SidecarFile;
                        File.Move(op.SourcePath, op.TargetPath, overwriteTarget);

                        _journalManager.RecordOperation(
                            batchId,
                            op.ItemId,
                            op.SourcePath,
                            op.TargetPath,
                            op.OperationType == RenameOperationType.ParentFolder);

                        if (op.OperationType == RenameOperationType.MediaFile)
                        {
                            movedMediaItems.Add((op.ItemId, op.TargetPath));
                        }

                        summary.RenamedCount++;

                        string stopAtRoot = ResolveStopRootForOperation(op);
                        TryPruneEmptyDirectories(sourceDir, stopAtRoot);
                    }
                    catch (Exception ex)
                    {
                        if (op.OperationType == RenameOperationType.MediaFile)
                        {
                            failedMediaItems.Add(op.ItemId);
                        }

                        _logger.LogError(ex, "Error renaming {SourcePath} to {TargetPath}", op.SourcePath, op.TargetPath);
                        summary.Errors.Add($"Error moving '{op.SourcePath}' -> '{op.TargetPath}': {ex.Message}");
                        summary.SkippedCount++;
                    }

                    completed++;
                    progress?.Report((double)completed / Math.Max(1, executableOps.Count) * 100.0);
                }

                // Sync moved media paths with Jellyfin only after all media and sidecar files (e.g. .nfo)
                // have been moved on disk, preventing Jellyfin's NfoSaver from writing a new .nfo at the
                // destination before the existing .nfo sidecar is moved.
                foreach (var moved in movedMediaItems)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await SyncMovedItemWithLibraryAsync(moved.ItemId, moved.TargetPath, cancellationToken).ConfigureAwait(false);
                }

                if (anyFolderRestructured && summary.RenamedCount > 0)
                {
                    TryQueueLibraryScan();
                }

                summary.SkippedCount += plannedOperations.Count(o => !o.CanExecute) + dryRunOnlySkipped;
                string status = summary.Errors.Count == 0 ? "Completed" : "CompletedWithErrors";
                _journalManager.CompleteBatch(batchId, summary.RenamedCount, status);

                if (config.JournalRetentionDays > 0)
                {
                    _journalManager.PruneOlderThan(TimeSpan.FromDays(config.JournalRetentionDays));
                }

                _statusTracker.CompleteRun(summary);
                return summary;
            }
            catch (Exception ex)
            {
                _statusTracker.FailRun(ex.Message);
                throw;
            }
        }
        finally
        {
            _executionLock.Release();
        }
    }

    /// <summary>
    /// Rolls back a journal batch and synchronizes restored file paths back into <see cref="ILibraryManager"/>.
    /// </summary>
    public async Task<RollbackResult> RollbackBatchAsync(string batchId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);

        await _executionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entriesBeforeRollback = _journalManager.GetBatchEntries(batchId);
            var result = _journalManager.RollbackBatch(batchId);

            foreach (var entry in entriesBeforeRollback.Where(e => !e.RolledBack && !e.IsDirectory))
            {
                if (Guid.TryParse(entry.ItemId, out Guid itemId) && File.Exists(entry.SourcePath))
                {
                    var item = _libraryManager.GetItemById(itemId);
                    if (item != null && string.Equals(item.Path, entry.TargetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        await SyncMovedItemWithLibraryAsync(itemId, entry.SourcePath, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            if (result.RestoredCount > 0)
            {
                TryQueueLibraryScan();
            }

            return result;
        }
        finally
        {
            _executionLock.Release();
        }
    }

    private static bool IsActionable(PlannedOperation operation)
    {
        return operation.CanExecute && !operation.IsDryRunOnlyLibrary;
    }

    private List<PlannedOperation> EvaluateCandidateOperations(
        PluginConfiguration config,
        IReadOnlyList<Guid>? targetLibraryIds,
        IReadOnlyList<Guid>? targetItemIds,
        CancellationToken cancellationToken)
    {
        if (!LibraryScopeFilter.HasAnyLibraryInScope(config, targetLibraryIds))
        {
            return [];
        }

        var collisionDetector = new CollisionDetector();
        var operations = new List<PlannedOperation>();

        var items = QueryCandidateItems(targetItemIds);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var itemOps = PlanItemOperations(item, config, targetLibraryIds, collisionDetector);
            operations.AddRange(itemOps);
        }

        return operations;
    }

    private IEnumerable<BaseItem> QueryCandidateItems(IReadOnlyList<Guid>? targetItemIds)
    {
        if (targetItemIds != null && targetItemIds.Count > 0)
        {
            var resolved = new List<BaseItem>(targetItemIds.Count);
            foreach (var id in targetItemIds)
            {
                var item = _libraryManager.GetItemById(id);
                if (item is Movie or Episode)
                {
                    resolved.Add(item);
                }
            }

            return resolved;
        }

        var query = new InternalItemsQuery
        {
            MediaTypes = [MediaType.Video],
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            Recursive = true
        };

        var allItems = _libraryManager.GetItemList(query);
        return allItems.Where(i => i is Movie or Episode);
    }

    private IReadOnlyList<PlannedOperation> PlanItemOperations(
        BaseItem item,
        PluginConfiguration config,
        IReadOnlyList<Guid>? targetLibraryIds,
        CollisionDetector collisionDetector)
    {
        var ops = new List<PlannedOperation>();

        if (string.IsNullOrWhiteSpace(item.Path))
        {
            return ops;
        }

        var libContext = LibraryScopeFilter.ResolveLibraryContext(item, _libraryManager);
        Guid libraryId = libContext.LibraryId;

        // 1. Ignore items belonging to libraries that are not selected/enabled
        if (!LibraryScopeFilter.IsLibraryInScope(libraryId, config, targetLibraryIds, out _))
        {
            return ops;
        }

        if (!File.Exists(item.Path))
        {
            return ops;
        }

        string libraryRoot = libContext.LibraryRootPath;
        var libOverride = FindLibraryConfiguration(config, libraryId);
        bool isDryRunOnlyLib = libOverride?.DryRunOnly == true;

        // 1b. Subfolder Exclusion Check within an enabled library
        if (LibraryScopeFilter.IsSubfolderExcluded(item.Path, libraryId, config, out var exclusionReason))
        {
            ops.Add(new PlannedOperation
            {
                ItemId = item.Id,
                LibraryId = libraryId,
                ItemName = item.Name ?? "Unnamed",
                SourcePath = item.Path,
                TargetPath = item.Path,
                OperationType = RenameOperationType.MediaFile,
                IsDryRunOnlyLibrary = isDryRunOnlyLib,
                CanExecute = false,
                StatusMessage = exclusionReason
            });
            return ops;
        }

        // 2. Metadata Match Validation
        var matchStatus = MetadataMatchValidator.EvaluateMatch(item);
        if (config.RequireMetadataMatch && matchStatus != MetadataMatchStatus.Matched)
        {
            ops.Add(new PlannedOperation
            {
                ItemId = item.Id,
                LibraryId = libraryId,
                ItemName = item.Name ?? "Unnamed",
                SourcePath = item.Path,
                TargetPath = item.Path,
                OperationType = RenameOperationType.MediaFile,
                MatchStatus = matchStatus,
                IsDryRunOnlyLibrary = isDryRunOnlyLib,
                CanExecute = false,
                StatusMessage = "Skipped: Missing external metadata match (IMDb/TMDb/TVDb)."
            });
            return ops;
        }

        // 3. Active Playback Guard
        string? activeUser = null;
        bool isPlaying = config.EnableActivePlaybackGuard && _sessionGuard.IsActive(item, out activeUser);
        if (isPlaying)
        {
            ops.Add(new PlannedOperation
            {
                ItemId = item.Id,
                LibraryId = libraryId,
                ItemName = item.Name ?? "Unnamed",
                SourcePath = item.Path,
                TargetPath = item.Path,
                OperationType = RenameOperationType.MediaFile,
                MatchStatus = matchStatus,
                IsActiveInPlayback = true,
                IsDryRunOnlyLibrary = isDryRunOnlyLib,
                CanExecute = false,
                StatusMessage = $"Skipped: Currently in active playback by {activeUser}."
            });
            return ops;
        }

        // 4. Token Resolution & Target Path Calculation
        var tokens = _tokenResolver.ResolveTokens(item);

        string template = item is Movie
            ? (!string.IsNullOrWhiteSpace(libOverride?.CustomMovieFileTemplate)
                ? libOverride.CustomMovieFileTemplate
                : config.MovieFileTemplate)
            : (!string.IsNullOrWhiteSpace(libOverride?.CustomEpisodeFileTemplate)
                ? libOverride.CustomEpisodeFileTemplate
                : config.EpisodeFileTemplate);

        string extension = Path.GetExtension(item.Path);
        string formattedStem = TemplateFormatter.Format(template, tokens, config.SpaceReplacement);

        // Preserve multi-part suffix (e.g. cd1, part1, disc1) when not explicitly referenced in template
        if (item is Movie &&
            tokens.TryGetValue("PartSuffix", out var partSuffix) &&
            !string.IsNullOrWhiteSpace(partSuffix) &&
            !template.Contains("{PartNumber", StringComparison.OrdinalIgnoreCase) &&
            !template.Contains("{PartSuffix", StringComparison.OrdinalIgnoreCase))
        {
            string sep = string.IsNullOrEmpty(config.SpaceReplacement) || config.SpaceReplacement == " "
                ? " - "
                : config.SpaceReplacement;
            formattedStem = $"{formattedStem}{sep}{partSuffix}";
        }

        string sanitizedFileName = PathSanitizer.SanitizeFileName(formattedStem + extension, config.IllegalCharacterReplacement);
        var folderPlan = FolderRestructurePlanner.PlanTargetDirectory(item, tokens, config, libraryRoot, libOverride);
        string targetFilePath = PathSanitizer.CombineWithinMaxPath(folderPlan.TargetDirectory, sanitizedFileName, extension);

        // 5. Hardlink & Cross-Filesystem Seeding Protection
        int hardlinks = _hardlinkDetector.GetHardlinkCount(item.Path);
        if (hardlinks > 1)
        {
            if (config.HardlinkAction == HardlinkAction.WarnAndSkip)
            {
                _logger.LogWarning("Skipping hardlinked file {SourcePath} ({Hardlinks} links)", item.Path, hardlinks);
                ops.Add(new PlannedOperation
                {
                    ItemId = item.Id,
                    LibraryId = libraryId,
                    ItemName = item.Name ?? "Unnamed",
                    SourcePath = item.Path,
                    TargetPath = item.Path,
                    OperationType = RenameOperationType.MediaFile,
                    MatchStatus = matchStatus,
                    HardlinkCount = hardlinks,
                    IsDryRunOnlyLibrary = isDryRunOnlyLib,
                    CanExecute = false,
                    StatusMessage = $"Skipped: {hardlinks} hardlinks detected (potential torrent seeding lock)."
                });
                return ops;
            }

            if (config.HardlinkAction == HardlinkAction.Skip)
            {
                ops.Add(new PlannedOperation
                {
                    ItemId = item.Id,
                    LibraryId = libraryId,
                    ItemName = item.Name ?? "Unnamed",
                    SourcePath = item.Path,
                    TargetPath = item.Path,
                    OperationType = RenameOperationType.MediaFile,
                    MatchStatus = matchStatus,
                    HardlinkCount = hardlinks,
                    IsDryRunOnlyLibrary = isDryRunOnlyLib,
                    CanExecute = false,
                    StatusMessage = $"Skipped: {hardlinks} hardlinks detected."
                });
                return ops;
            }

            if (config.HardlinkAction == HardlinkAction.RenameInPlace &&
                !_hardlinkDetector.AreOnSameVolume(item.Path, targetFilePath))
            {
                ops.Add(new PlannedOperation
                {
                    ItemId = item.Id,
                    LibraryId = libraryId,
                    ItemName = item.Name ?? "Unnamed",
                    SourcePath = item.Path,
                    TargetPath = targetFilePath,
                    OperationType = RenameOperationType.MediaFile,
                    MatchStatus = matchStatus,
                    HardlinkCount = hardlinks,
                    IsDryRunOnlyLibrary = isDryRunOnlyLib,
                    CanExecute = false,
                    StatusMessage = $"Blocked: Cross-filesystem move would break {hardlinks} hardlinks."
                });
                return ops;
            }
        }

        // 6. Filesystem Permission Pre-check
        if (!PermissionValidator.ValidatePermissions(item.Path, targetFilePath, out var permReason))
        {
            ops.Add(new PlannedOperation
            {
                ItemId = item.Id,
                LibraryId = libraryId,
                ItemName = item.Name ?? "Unnamed",
                SourcePath = item.Path,
                TargetPath = targetFilePath,
                OperationType = RenameOperationType.MediaFile,
                MatchStatus = matchStatus,
                HardlinkCount = hardlinks,
                IsDryRunOnlyLibrary = isDryRunOnlyLib,
                CanExecute = false,
                StatusMessage = permReason
            });
            return ops;
        }

        // 7. Collision & Path Length Check
        bool canExecute = collisionDetector.ValidateTarget(item.Path, targetFilePath, out var collisionReason);
        string? statusMsg = collisionReason;
        if (canExecute && isDryRunOnlyLib)
        {
            statusMsg = "Dry-Run Only library: previewed without disk writes.";
        }

        var primaryOp = new PlannedOperation
        {
            ItemId = item.Id,
            LibraryId = libraryId,
            ItemName = item.Name ?? "Unnamed",
            SourcePath = item.Path,
            TargetPath = targetFilePath,
            OperationType = RenameOperationType.MediaFile,
            MatchStatus = matchStatus,
            HardlinkCount = hardlinks,
            IsDryRunOnlyLibrary = isDryRunOnlyLib,
            CanExecute = canExecute,
            StatusMessage = statusMsg
        };
        ops.Add(primaryOp);

        // 8. Sidecar File Discovery
        if (canExecute)
        {
            var sidecars = SidecarFileFinder.FindSidecars(item.Path, config.SidecarExtensions);
            string baseTargetName = Path.GetFileNameWithoutExtension(Path.GetFileName(targetFilePath));

            foreach (var sc in sidecars)
            {
                string targetSidecarName = baseTargetName + sc.RelativeSuffix;
                string sanitizedSidecarName = PathSanitizer.SanitizeFileName(targetSidecarName, config.IllegalCharacterReplacement);
                string targetSidecarPath = PathSanitizer.CombineWithinMaxPath(
                    folderPlan.TargetDirectory,
                    sanitizedSidecarName,
                    sc.RelativeSuffix);

                string? scReason;
                bool scCanExecute = PermissionValidator.ValidatePermissions(sc.FullPath, targetSidecarPath, out scReason) &&
                                    collisionDetector.ValidateTarget(sc.FullPath, targetSidecarPath, out scReason);

                ops.Add(new PlannedOperation
                {
                    ItemId = item.Id,
                    LibraryId = libraryId,
                    ItemName = Path.GetFileName(sc.FullPath),
                    SourcePath = sc.FullPath,
                    TargetPath = targetSidecarPath,
                    OperationType = RenameOperationType.SidecarFile,
                    MatchStatus = matchStatus,
                    IsDryRunOnlyLibrary = isDryRunOnlyLib,
                    CanExecute = scCanExecute,
                    StatusMessage = scCanExecute && isDryRunOnlyLib
                        ? "Dry-Run Only library: previewed without disk writes."
                        : scReason
                });
            }
        }

        return ops;
    }

    private static LibraryConfiguration? FindLibraryConfiguration(PluginConfiguration config, Guid libraryId)
    {
        if (libraryId == Guid.Empty || config.PerLibrarySettings.Count == 0)
        {
            return null;
        }

        if (config.PerLibrarySettings.TryGetValue(libraryId.ToString(), out var libConfig) ||
            config.PerLibrarySettings.TryGetValue(libraryId.ToString("N"), out libConfig))
        {
            return libConfig;
        }

        return null;
    }

    private async Task SyncMovedItemWithLibraryAsync(Guid itemId, string newPath, CancellationToken cancellationToken)
    {
        _activeItemSyncs[itemId] = 0;
        try
        {
            var item = _libraryManager.GetItemById(itemId);
            if (item == null)
            {
                return;
            }

            item.Path = newPath;

            BaseItem? parent = null;
            try
            {
                parent = item.ParentId != Guid.Empty
                    ? _libraryManager.GetItemById(item.ParentId)
                    : (BaseItem.LibraryManager != null ? item.GetParent() : null);
            }
            catch
            {
                parent = null;
            }

            await _libraryManager.UpdateItemAsync(
                item,
                parent!,
                ItemUpdateType.MetadataEdit,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not update library record in-place for item {ItemId}; queuing incremental scan.", itemId);
            TryQueueLibraryScan();
        }
        finally
        {
            _activeItemSyncs.TryRemove(itemId, out _);
        }
    }

    private void TryQueueLibraryScan()
    {
        try
        {
            _libraryManager.QueueLibraryScan();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "QueueLibraryScan skipped.");
        }
    }

    private string ResolveStopRootForOperation(PlannedOperation op)
    {
        var item = _libraryManager.GetItemById(op.ItemId);
        if (item != null)
        {
            var ctx = LibraryScopeFilter.ResolveLibraryContext(item, _libraryManager);
            if (!string.IsNullOrWhiteSpace(ctx.LibraryRootPath))
            {
                return ctx.LibraryRootPath;
            }
        }

        return string.Empty;
    }

    private static void TryPruneEmptyDirectories(string? startDir, string? stopAtRootDir)
    {
        if (string.IsNullOrEmpty(startDir))
        {
            return;
        }

        string? normalizedStop = !string.IsNullOrWhiteSpace(stopAtRootDir)
            ? Path.GetFullPath(stopAtRootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : null;

        string? current = startDir;
        while (!string.IsNullOrEmpty(current) && Directory.Exists(current))
        {
            string normCurrent = Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (normalizedStop != null &&
                (string.Equals(normCurrent, normalizedStop, StringComparison.OrdinalIgnoreCase) ||
                 !normCurrent.StartsWith(normalizedStop + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                break;
            }

            try
            {
                if (Directory.EnumerateFileSystemEntries(current).Any())
                {
                    break;
                }

                Directory.Delete(current, false);
                current = Path.GetDirectoryName(normCurrent);
            }
            catch
            {
                break;
            }
        }
    }
}
