using System;
using System.Collections.Generic;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Model;
using Jellyfin.Plugin.Renamer.Services;
using Jellyfin.Plugin.Renamer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Renamer.Api;

/// <summary>
/// REST controller for querying transaction journal batches, rolling back runs, and pruning expired records.
/// </summary>
[ApiController]
[Route("Plugins/Renamer")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class JournalApiController : ControllerBase
{
    private readonly SqliteJournalManager _journalManager;
    private readonly RenameEngineService _renameEngine;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalApiController"/> class.
    /// </summary>
    public JournalApiController(SqliteJournalManager journalManager, RenameEngineService renameEngine)
    {
        _journalManager = journalManager ?? throw new ArgumentNullException(nameof(journalManager));
        _renameEngine = renameEngine ?? throw new ArgumentNullException(nameof(renameEngine));
    }

    /// <summary>
    /// Retrieves recent transaction journal batches.
    /// </summary>
    [HttpGet("Journal")]
    [ProducesResponseType(typeof(IReadOnlyList<JournalBatch>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<JournalBatch>> GetJournalBatches([FromQuery] int limit = 50)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);
        return Ok(_journalManager.GetBatches(clampedLimit));
    }

    /// <summary>
    /// Retrieves individual file/folder move entries for a specific transaction batch.
    /// </summary>
    [HttpGet("Journal/{batchId}")]
    [ProducesResponseType(typeof(IReadOnlyList<JournalEntry>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<IReadOnlyList<JournalEntry>> GetBatchEntries([FromRoute] string batchId)
    {
        if (string.IsNullOrWhiteSpace(batchId))
        {
            return BadRequest("BatchId is required.");
        }

        return Ok(_journalManager.GetBatchEntries(batchId));
    }

    /// <summary>
    /// Rolls back all file and directory moves from a specified journal batch in reverse order.
    /// </summary>
    [HttpPost("Undo")]
    [ProducesResponseType(typeof(RollbackResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RollbackResult>> UndoBatch(
        [FromBody] UndoBatchRequest? request,
        [FromQuery] string? batchId,
        CancellationToken cancellationToken)
    {
        string? effectiveBatchId = !string.IsNullOrWhiteSpace(request?.BatchId)
            ? request.BatchId
            : batchId;

        if (string.IsNullOrWhiteSpace(effectiveBatchId))
        {
            return BadRequest("BatchId is required.");
        }

        var result = await _renameEngine.RollbackBatchAsync(effectiveBatchId, cancellationToken).ConfigureAwait(false);
        return Ok(result);
    }

    /// <summary>
    /// Manually triggers journal retention cleanup for batches exceeding the configured retention period.
    /// </summary>
    [HttpPost("Journal/Prune")]
    [ProducesResponseType(typeof(PruneJournalResponse), StatusCodes.Status200OK)]
    public ActionResult<PruneJournalResponse> PruneJournal([FromBody] PruneJournalRequest? request)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        int days = request?.RetentionDays ?? config.JournalRetentionDays;

        int pruned = 0;
        if (days > 0)
        {
            pruned = _journalManager.PruneOlderThan(TimeSpan.FromDays(days));
        }

        return Ok(new PruneJournalResponse
        {
            PrunedCount = pruned,
            RetentionDays = days
        });
    }
}
