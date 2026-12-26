using System;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Jellyfin.Plugin.Renamer.Model;
using Jellyfin.Plugin.Renamer.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.Renamer.Api;

/// <summary>
/// API for manually scanning and removing undersized library subfolders.
/// </summary>
[ApiController]
[Route("Plugins/Renamer")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class FolderCleanupApiController : ControllerBase
{
    private const long BytesPerMegabyte = 1024 * 1024;
    private readonly ILibraryManager _libraryManager;
    private readonly FolderCleanupService _cleanupService;

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderCleanupApiController"/> class.
    /// </summary>
    public FolderCleanupApiController(ILibraryManager libraryManager, FolderCleanupService cleanupService)
    {
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        _cleanupService = cleanupService ?? throw new ArgumentNullException(nameof(cleanupService));
    }

    /// <summary>
    /// Lists subfolders under the requested size or deletes them when dry-run is disabled.
    /// </summary>
    [HttpPost("CleanupFolders")]
    [ProducesResponseType(typeof(FolderCleanupSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<FolderCleanupSummary> CleanupFolders(
        [FromBody] FolderCleanupRequest? request,
        CancellationToken cancellationToken)
    {
        if (request == null || request.LibraryId == Guid.Empty || request.ThresholdMegabytes < 0)
        {
            return BadRequest("A library ID and a non-negative size threshold in MB are required.");
        }

        long thresholdBytes;
        try
        {
            thresholdBytes = checked(request.ThresholdMegabytes * BytesPerMegabyte);
        }
        catch (OverflowException)
        {
            return BadRequest("The size threshold is too large.");
        }

        var virtualFolder = (_libraryManager.GetVirtualFolders() ?? [])
            .FirstOrDefault(folder => Guid.TryParse(folder.ItemId, out Guid id) && id == request.LibraryId);
        if (virtualFolder == null)
        {
            return NotFound("The requested library was not found.");
        }

        var roots = virtualFolder.Locations?
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .ToArray() ?? [];
        if (roots.Length == 0)
        {
            return BadRequest("The requested library has no configured physical folders.");
        }

        try
        {
            return Ok(_cleanupService.Cleanup(roots, thresholdBytes, request.DryRun, cancellationToken));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}
