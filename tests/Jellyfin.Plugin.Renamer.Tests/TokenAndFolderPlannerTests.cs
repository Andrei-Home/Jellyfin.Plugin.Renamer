using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Engine;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class TokenAndFolderPlannerTests
{
    [Fact]
    public void TokenResolver_MovieWithTechnicalStreams_Extracts4kHdrAndCodecTokens()
    {
        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Dune: Part Two",
            OriginalTitle = "Dune: Part Two",
            ProductionYear = 2024,
            Path = "/media/movies/dune2.mkv",
            ProviderIds = new Dictionary<string, string>
            {
                ["Imdb"] = "tt15239678",
                ["Tmdb"] = "693134"
            }
        };

        var streams = new List<MediaStream>
        {
            new()
            {
                Type = MediaStreamType.Video,
                Width = 3840,
                Height = 2160,
                Codec = "hevc",
                ColorTransfer = "smpte2084",
                ColorPrimaries = "bt2020",
                Hdr10PlusPresentFlag = true
            },
            new()
            {
                Type = MediaStreamType.Audio,
                Codec = "truehd",
                Channels = 8
            }
        };

        var resolver = new TokenResolver();
        var tokens = resolver.ResolveTokens(movie, streams);

        Assert.Equal("Dune: Part Two", tokens["Title"]);
        Assert.Equal("2024", tokens["Year"]);
        Assert.Equal("2160p", tokens["Resolution"]);
        Assert.Equal("HEVC", tokens["VideoCodec"]);
        Assert.Equal("HDR10+", tokens["DynamicRange"]);
        Assert.Equal("TrueHD", tokens["AudioCodec"]);
        Assert.Equal("7.1", tokens["AudioChannels"]);
        Assert.Equal("tt15239678", tokens["ImdbId"]);
        Assert.Equal("693134", tokens["TmdbId"]);
    }

    [Theory]
    [InlineData("/movies/Lord.of.the.Rings.cd1.mkv", "cd", "1", "cd1")]
    [InlineData("/movies/Kill_Bill_part2.mkv", "part", "2", "part2")]
    [InlineData("/movies/Ben-Hur (Disc 1).mkv", "disc", "1", "disc1")]
    public void TokenResolver_MultiPartMoviePaths_ExtractsPartTokens(
        string path,
        string expectedType,
        string expectedNum,
        string expectedSuffix)
    {
        var movie = new Movie { Name = "MultiPart Film", ProductionYear = 2001, Path = path };
        var resolver = new TokenResolver();

        var tokens = resolver.ResolveTokens(movie);

        Assert.Equal(expectedType, tokens["PartType"]);
        Assert.Equal(expectedNum, tokens["PartNumber"]);
        Assert.Equal(expectedSuffix, tokens["PartSuffix"]);
    }

    [Fact]
    public void TokenResolverAndFormatter_MultiEpisodeAndSpecials_FormatsCorrectly()
    {
        var multiEp = new Episode
        {
            Name = "Pilot Parts 1 & 2",
            SeriesName = "Lost",
            ParentIndexNumber = 1,
            IndexNumber = 1,
            IndexNumberEnd = 2,
            ProductionYear = 2004
        };

        var specialEp = new Episode
        {
            Name = "Christmas Special",
            SeriesName = "Doctor Who",
            ParentIndexNumber = 0,
            AirsBeforeSeasonNumber = 2,
            IndexNumber = 4
        };

        var resolver = new TokenResolver();
        var multiTokens = resolver.ResolveTokens(multiEp);
        var specialTokens = resolver.ResolveTokens(specialEp);

        string formattedMulti = TemplateFormatter.Format(
            "{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle}",
            multiTokens);
        string formattedMulti3 = TemplateFormatter.Format(
            "{SeriesName} - S{Season:00}E{Episode:000}",
            multiTokens);
        string formattedSpecial = TemplateFormatter.Format(
            "{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle}",
            specialTokens);

        Assert.Equal("Lost - S01E01-E02 - Pilot Parts 1 & 2", formattedMulti);
        Assert.Equal("Lost - S01E001-E002", formattedMulti3);
        Assert.Equal("Doctor Who - S00E04 - Christmas Special", formattedSpecial);
    }

    [Fact]
    public void FolderRestructurePlanner_MovieAndEpisode_RespectsTogglesAndOverrides()
    {
        var config = new PluginConfiguration
        {
            MovieFolderTemplate = "{Title} ({Year}) [imdbid-{ImdbId}]",
            SeriesFolderTemplate = "{SeriesName} ({Year})",
            SeasonFolderTemplate = "Season {SeasonNumber:00}"
        };

        var movie = new Movie { Name = "Arrival", Path = "/library/movies/raw/arrival.mkv" };
        var movieTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Title"] = "Arrival",
            ["Year"] = "2016",
            ["ImdbId"] = "tt2543164"
        };

        var moviePlan = FolderRestructurePlanner.PlanTargetDirectory(movie, movieTokens, config, "/library/movies");
        Assert.Equal(Path.Combine("/library/movies", "Arrival (2016) [imdbid-tt2543164]"), moviePlan.TargetDirectory);

        config.EnableMovieFolderRenaming = false;
        var disabledMoviePlan = FolderRestructurePlanner.PlanTargetDirectory(movie, movieTokens, config, "/library/movies");
        Assert.Equal("/library/movies/raw", disabledMoviePlan.TargetDirectory);

        var episode = new Episode { Name = "Ep1", Path = "/library/tv/raw_show/ep1.mkv" };
        var epTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SeriesName"] = "Andor",
            ["SeriesYear"] = "2022",
            ["Year"] = "2025",
            ["SeasonNumber"] = "2"
        };

        var epPlan = FolderRestructurePlanner.PlanTargetDirectory(episode, epTokens, config, "/library/tv");
        Assert.Equal(Path.Combine("/library/tv", "Andor (2022)", "Season 02"), epPlan.TargetDirectory);
    }

    [Fact]
    public void PluginConfiguration_XmlSerializer_RoundTripsPerLibrarySettings()
    {
        Guid libId = Guid.NewGuid();
        var original = new PluginConfiguration
        {
            EnabledLibraryIds = [libId],
            PerLibrarySettings = new Dictionary<string, LibraryConfiguration>
            {
                [libId.ToString()] = new LibraryConfiguration
                {
                    IsEnabled = true,
                    DryRunOnly = true,
                    ExcludedSubfolders = ["_incoming", "extras"],
                    CustomMovieFileTemplate = "{Title} [{VideoCodec}]"
                }
            }
        };

        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var sw = new StringWriter();
        serializer.Serialize(sw, original);

        using var sr = new StringReader(sw.ToString());
        var deserialized = (PluginConfiguration)serializer.Deserialize(sr)!;

        Assert.Single(deserialized.EnabledLibraryIds);
        Assert.Equal(libId, deserialized.EnabledLibraryIds[0]);
        Assert.True(deserialized.PerLibrarySettings.TryGetValue(libId.ToString(), out var restoredLib));
        Assert.True(restoredLib!.DryRunOnly);
        Assert.Equal(["_incoming", "extras"], restoredLib.ExcludedSubfolders);
        Assert.Equal("{Title} [{VideoCodec}]", restoredLib.CustomMovieFileTemplate);
    }
}
