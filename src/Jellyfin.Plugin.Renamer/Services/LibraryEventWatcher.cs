using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Safety;
using Jellyfin.Plugin.Renamer.Storage;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Renamer.Services;

/// <summary>
/// Background hosted service listening for newly added or updated library items to trigger event-driven renaming.
/// </summary>
public class LibraryEventWatcher : IHostedService
{
    private readonly ILibraryManager _libraryManager;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SqliteJournalManager _journalManager;
    private readonly RenameEngineService? _renameEngine;
    private readonly ILogger<LibraryEventWatcher> _logger;
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _debounceTimers = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryEventWatcher"/> class.
    /// </summary>
    public LibraryEventWatcher(
        ILibraryManager libraryManager,
        IServiceScopeFactory scopeFactory,
        SqliteJournalManager journalManager,
        ILogger<LibraryEventWatcher> logger,
        RenameEngineService? renameEngine = null)
    {
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _journalManager = journalManager ?? throw new ArgumentNullException(nameof(journalManager));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _renameEngine = renameEngine;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Run journal retention cleanup on startup
        var config = Plugin.Instance?.Configuration;
        if (config != null && config.JournalRetentionDays > 0)
        {
            try
            {
                int pruned = _journalManager.PruneOlderThan(TimeSpan.FromDays(config.JournalRetentionDays));
                if (pruned > 0)
                {
                    _logger.LogInformation("Startup journal retention pruned {PrunedRows} expired records.", pruned);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Startup journal pruning encountered an error.");
            }
        }

        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        _logger.LogInformation("LibraryEventWatcher started and listening for library events.");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;

        foreach (var cts in _debounceTimers.Values)
        {
            cts.Cancel();
            cts.Dispose();
        }
        _debounceTimers.Clear();

        return Task.CompletedTask;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        var item = e.Item;
        if (item is not (Movie or Episode))
        {
            return;
        }

        if (_renameEngine != null && _renameEngine.IsSyncingItem(item.Id))
        {
            return;
        }

        var config = Plugin.Instance?.Configuration;
        if (config == null || !config.EnableRealtimeRenaming)
        {
            return;
        }

        var libContext = LibraryScopeFilter.ResolveLibraryContext(item, _libraryManager);
        if (!LibraryScopeFilter.IsLibraryInScope(libContext.LibraryId, config, null, out _))
        {
            return;
        }

        Guid itemId = item.Id;

        // Cancel previous pending timer for this item
        if (_debounceTimers.TryRemove(itemId, out var existingCts))
        {
            existingCts.Cancel();
            existingCts.Dispose();
        }

        var cts = new CancellationTokenSource();
        _debounceTimers[itemId] = cts;

        int delaySeconds = Math.Max(5, config.RealtimeDebounceSeconds);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cts.Token).ConfigureAwait(false);

                if (cts.Token.IsCancellationRequested)
                {
                    return;
                }

                _debounceTimers.TryRemove(itemId, out _);

                using var scope = _scopeFactory.CreateScope();
                var engine = scope.ServiceProvider.GetRequiredService<RenameEngineService>();

                _logger.LogInformation("Triggering real-time rename for item {ItemId} ({ItemName})", itemId, item.Name);
                await engine.ExecuteAsync(
                    targetLibraryIds: null,
                    dryRun: false,
                    triggerType: "EventDriven",
                    cancellationToken: cts.Token,
                    targetItemIds: [itemId]).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Debounce cancelled by a subsequent update
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing real-time rename for item {ItemId}", itemId);
            }
            finally
            {
                cts.Dispose();
            }
        });
    }
}
