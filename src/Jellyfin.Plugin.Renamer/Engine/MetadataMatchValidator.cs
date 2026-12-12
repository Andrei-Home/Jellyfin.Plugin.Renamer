using System;
using Jellyfin.Plugin.Renamer.Model;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.Renamer.Engine;

/// <summary>
/// Validates whether an item possesses verified external metadata provider IDs.
/// </summary>
public static class MetadataMatchValidator
{
    private static readonly string[] RecognizedProviderKeys =
    {
        "Imdb", "imdb",
        "Tmdb", "tmdb",
        "Tvdb", "tvdb",
        "Zap2It", "zap2it"
    };

    /// <summary>
    /// Evaluates the match status for the given item.
    /// </summary>
    /// <param name="item">The Jellyfin library item.</param>
    /// <returns>The evaluated <see cref="MetadataMatchStatus"/>.</returns>
    public static MetadataMatchStatus EvaluateMatch(BaseItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.ProviderIds == null || item.ProviderIds.Count == 0)
        {
            return MetadataMatchStatus.Unmatched;
        }

        foreach (var key in RecognizedProviderKeys)
        {
            if (item.ProviderIds.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                return MetadataMatchStatus.Matched;
            }
        }

        return MetadataMatchStatus.Unmatched;
    }
}
