using System;
using System.Collections.Generic;
using System.Net.Mime;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Engine;
using Jellyfin.Plugin.Renamer.Model;
using Jellyfin.Plugin.Renamer.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Renamer.Api;

/// <summary>
/// REST controller for previewing, validating, executing, and monitoring media rename runs.
/// </summary>
[ApiController]
[Route("Plugins/Renamer")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class RenameApiController : ControllerBase
{
    private static readonly HashSet<string> KnownTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "Title", "OriginalTitle", "Year", "SeriesName", "SeriesYear",
        "SeasonNumber", "Season", "EpisodeNumber", "Episode", "EpisodeTitle",
        "CollectionName", "PartType", "PartNumber", "PartSuffix",
        "Resolution", "VideoCodec", "AudioCodec", "AudioChannels", "DynamicRange",
        "ImdbId", "TmdbId", "TvdbId"
    };

    private static readonly Regex TokenScanRegex = new(@"\{(?<token>[A-Za-z0-9_]+)(?::(?<format>[^}]+))?\}", RegexOptions.Compiled);

    private readonly RenameEngineService _renameEngine;
    private readonly RenamerStatusTracker _statusTracker;

    /// <summary>
    /// Initializes a new instance of the <see cref="RenameApiController"/> class.
    /// </summary>
    public RenameApiController(RenameEngineService renameEngine, RenamerStatusTracker statusTracker)
    {
        _renameEngine = renameEngine ?? throw new ArgumentNullException(nameof(renameEngine));
        _statusTracker = statusTracker ?? throw new ArgumentNullException(nameof(statusTracker));
    }

    /// <summary>
    /// Returns planned rename operations with safety status badges without mutating files on disk.
    /// </summary>
    [HttpPost("Preview")]
    [ProducesResponseType(typeof(IReadOnlyList<PlannedOperation>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PlannedOperation>>> Preview(
        [FromBody] RenamePreviewRequest? request,
        CancellationToken cancellationToken)
    {
        var operations = await _renameEngine.PreviewAsync(
            targetLibraryIds: request?.LibraryIds,
            cancellationToken: cancellationToken,
            targetItemIds: request?.ItemIds).ConfigureAwait(false);

        return Ok(operations);
    }

    /// <summary>
    /// Executes renaming on specified or configured libraries/items.
    /// </summary>
    [HttpPost("Execute")]
    [ProducesResponseType(typeof(ExecutionSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ExecutionSummary>> Execute(
        [FromBody] RenameExecuteRequest? request,
        CancellationToken cancellationToken)
    {
        if (_statusTracker.GetSnapshot().IsRunning)
        {
            return Conflict(new { Message = "A rename batch is already running." });
        }

        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        bool dryRun = request?.DryRun ?? config.DefaultDryRun;

        var summary = await _renameEngine.ExecuteAsync(
            targetLibraryIds: request?.LibraryIds,
            dryRun: dryRun,
            triggerType: "Manual",
            progress: null,
            cancellationToken: cancellationToken,
            targetItemIds: request?.ItemIds).ConfigureAwait(false);

        return Ok(summary);
    }

    /// <summary>
    /// Reports live active progress and most recent execution telemetry.
    /// </summary>
    [HttpGet("Status")]
    [ProducesResponseType(typeof(RenamerStatusSnapshot), StatusCodes.Status200OK)]
    public ActionResult<RenamerStatusSnapshot> GetStatus()
    {
        return Ok(_statusTracker.GetSnapshot());
    }

    /// <summary>
    /// Validates template token syntax and returns a formatted sample output.
    /// </summary>
    [HttpPost("ValidateTemplate")]
    [ProducesResponseType(typeof(TemplateValidationResponse), StatusCodes.Status200OK)]
    public ActionResult<TemplateValidationResponse> ValidateTemplate([FromBody] TemplateValidationRequest? request)
    {
        string template = request?.Template ?? string.Empty;
        var response = new TemplateValidationResponse { IsValid = true };

        if (string.IsNullOrWhiteSpace(template))
        {
            response.IsValid = false;
            response.Warnings.Add("Template cannot be empty.");
            return Ok(response);
        }

        // Check balanced braces
        int depth = 0;
        foreach (char c in template)
        {
            if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth < 0)
                {
                    break;
                }
            }
        }

        if (depth != 0)
        {
            response.IsValid = false;
            response.Warnings.Add("Unbalanced '{' or '}' braces in template.");
            return Ok(response);
        }

        foreach (Match match in TokenScanRegex.Matches(template))
        {
            string tokenName = match.Groups["token"].Value;
            if (!KnownTokens.Contains(tokenName))
            {
                response.Warnings.Add($"Unrecognized token '{{{tokenName}}}' will evaluate to empty.");
            }
        }

        var sampleTokens = BuildSampleTokens(request?.IsEpisode == true);
        string spaceRep = request?.SpaceReplacement ?? Plugin.Instance?.Configuration.SpaceReplacement ?? " ";
        string illegalRep = request?.IllegalCharacterReplacement ?? Plugin.Instance?.Configuration.IllegalCharacterReplacement ?? "-";

        if (request?.IsFolderTemplate == true)
        {
            string[] segments = template.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            var formattedSegs = new List<string>(segments.Length);
            foreach (var seg in segments)
            {
                string formatted = TemplateFormatter.Format(seg, sampleTokens, spaceRep);
                if (!string.IsNullOrEmpty(formatted))
                {
                    formattedSegs.Add(formatted);
                }
            }

            response.SampleOutput = PathSanitizer.SanitizeRelativePath(string.Join("/", formattedSegs), illegalRep);
        }
        else
        {
            string formatted = TemplateFormatter.Format(template, sampleTokens, spaceRep) + ".mkv";
            response.SampleOutput = PathSanitizer.SanitizeFileName(formatted, illegalRep);
        }

        return Ok(response);
    }

    private static IReadOnlyDictionary<string, string> BuildSampleTokens(bool isEpisode)
    {
        if (isEpisode)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SeriesName"] = "Severance",
                ["SeriesYear"] = "2022",
                ["Year"] = "2022",
                ["SeasonNumber"] = "1",
                ["Season"] = "1",
                ["EpisodeNumber"] = "1",
                ["Episode"] = "1",
                ["EpisodeTitle"] = "Good News About Hell",
                ["Title"] = "Good News About Hell",
                ["OriginalTitle"] = "Good News About Hell",
                ["Resolution"] = "2160p",
                ["VideoCodec"] = "HEVC",
                ["AudioCodec"] = "EAC3",
                ["AudioChannels"] = "5.1",
                ["DynamicRange"] = "DV",
                ["ImdbId"] = "tt11280740",
                ["TmdbId"] = "95396",
                ["TvdbId"] = "371980"
            };
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Title"] = "Dune: Part Two",
            ["OriginalTitle"] = "Dune: Part Two",
            ["Year"] = "2024",
            ["CollectionName"] = "Dune Collection",
            ["Resolution"] = "2160p",
            ["VideoCodec"] = "HEVC",
            ["AudioCodec"] = "TrueHD",
            ["AudioChannels"] = "7.1",
            ["DynamicRange"] = "HDR",
            ["ImdbId"] = "tt15239678",
            ["TmdbId"] = "693134"
        };
    }
}
