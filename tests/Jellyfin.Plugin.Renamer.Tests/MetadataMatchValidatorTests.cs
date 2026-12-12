using System.Collections.Generic;
using Jellyfin.Plugin.Renamer.Engine;
using Jellyfin.Plugin.Renamer.Model;
using MediaBrowser.Controller.Entities.Movies;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class MetadataMatchValidatorTests
{
    [Fact]
    public void EvaluateMatch_WithImdbId_ReturnsMatched()
    {
        var movie = new Movie
        {
            Name = "Avatar",
            ProviderIds = new Dictionary<string, string>
            {
                ["Imdb"] = "tt0499549"
            }
        };

        var status = MetadataMatchValidator.EvaluateMatch(movie);
        Assert.Equal(MetadataMatchStatus.Matched, status);
    }

    [Fact]
    public void EvaluateMatch_NoProviderIds_ReturnsUnmatched()
    {
        var movie = new Movie
        {
            Name = "Avatar.2009.1080p.x264",
            ProviderIds = new Dictionary<string, string>()
        };

        var status = MetadataMatchValidator.EvaluateMatch(movie);
        Assert.Equal(MetadataMatchStatus.Unmatched, status);
    }
}
