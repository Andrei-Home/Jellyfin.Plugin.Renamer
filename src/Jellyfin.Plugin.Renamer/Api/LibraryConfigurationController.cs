using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Model;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Renamer.Api;

/// <summary>
/// REST controller for discovering Jellyfin libraries and persisting per-library renamer settings.
/// </summary>
[ApiController]
[Route("Plugins/Renamer")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class LibraryConfigurationController : ControllerBase
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryConfigurationController"/> class.
    /// </summary>
    public LibraryConfigurationController(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
    }

    /// <summary>
    /// Enumerates all Jellyfin virtual folders/libraries with collection type metadata, paths, and selection status.
    /// </summary>
    [HttpGet("Libraries")]
    [ProducesResponseType(typeof(IReadOnlyList<LibraryInfoDto>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<LibraryInfoDto>> GetLibraries()
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var virtualFolders = _libraryManager.GetVirtualFolders() ?? [];
        var results = new List<LibraryInfoDto>(virtualFolders.Count);

        foreach (var vf in virtualFolders)
        {
            _ = Guid.TryParse(vf.ItemId, out Guid libId);
            string idKey = libId.ToString();

            bool hasOverride = config.PerLibrarySettings.TryGetValue(idKey, out var libSettings) ||
                               config.PerLibrarySettings.TryGetValue(libId.ToString("N"), out libSettings);

            bool isSelected = config.EnabledLibraryIds.Contains(libId) &&
                              (!hasOverride || libSettings!.IsEnabled);

            var effectiveSettings = libSettings ?? new LibraryConfiguration { IsEnabled = isSelected };

            results.Add(new LibraryInfoDto
            {
                Id = libId,
                Name = vf.Name ?? "Unnamed Library",
                CollectionType = vf.CollectionType?.ToString().ToLowerInvariant() ?? "mixed",
                Locations = vf.Locations ?? Array.Empty<string>(),
                IsEnabled = isSelected,
                Settings = effectiveSettings
            });
        }

        return Ok(results);
    }

    /// <summary>
    /// Updates selected libraries and per-library configuration options.
    /// </summary>
    [HttpPost("Libraries")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult UpdateLibraries([FromBody] UpdateLibrariesRequest? request)
    {
        if (request == null)
        {
            return BadRequest("Request body is required.");
        }

        var plugin = Plugin.Instance;
        if (plugin == null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Plugin instance is not initialized.");
        }

        var config = plugin.Configuration;
        config.EnabledLibraryIds = request.EnabledLibraryIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        config.PerLibrarySettings = request.PerLibrarySettings ?? new Dictionary<string, LibraryConfiguration>();
        plugin.SaveConfiguration(config);

        return Ok(new
        {
            EnabledCount = config.EnabledLibraryIds.Count,
            OverrideCount = config.PerLibrarySettings.Count
        });
    }
}
