using System.Collections.Generic;
using Jellyfin.Plugin.Renamer.Engine;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class TemplateFormatterTests
{
    [Fact]
    public void Format_SimpleTokens_SubstitutesCorrectly()
    {
        var tokens = new Dictionary<string, string>
        {
            ["Title"] = "Inception",
            ["Year"] = "2010"
        };

        string result = TemplateFormatter.Format("{Title} ({Year})", tokens);

        Assert.Equal("Inception (2010)", result);
    }

    [Fact]
    public void Format_EpisodeNumber_AppliesZeroPadding()
    {
        var tokens = new Dictionary<string, string>
        {
            ["SeriesName"] = "Breaking Bad",
            ["SeasonNumber"] = "1",
            ["EpisodeNumber"] = "7",
            ["EpisodeTitle"] = "A No-Rough-Stuff-Type Deal"
        };

        string template = "{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle}";
        string result = TemplateFormatter.Format(template, tokens);

        Assert.Equal("Breaking Bad - S01E07 - A No-Rough-Stuff-Type Deal", result);
    }

    [Fact]
    public void Format_CaseModifiers_TransformsCorrectly()
    {
        var tokens = new Dictionary<string, string>
        {
            ["Title"] = "the dark knight",
            ["Year"] = "2008"
        };

        Assert.Equal("THE DARK KNIGHT (2008)", TemplateFormatter.Format("{Title:upper} ({Year})", tokens));
        Assert.Equal("the dark knight (2008)", TemplateFormatter.Format("{Title:lower} ({Year})", tokens));
        Assert.Equal("The Dark Knight (2008)", TemplateFormatter.Format("{Title:title} ({Year})", tokens));
    }

    [Fact]
    public void Format_MissingTokenInBrackets_CleansEmptyBrackets()
    {
        var tokens = new Dictionary<string, string>
        {
            ["Title"] = "Dune",
            ["Year"] = "2021"
            // Resolution is omitted
        };

        string template = "{Title} ({Year}) [{Resolution}]";
        string result = TemplateFormatter.Format(template, tokens);

        Assert.Equal("Dune (2021)", result);
    }

    [Fact]
    public void Format_SpaceReplacement_ReplacesWithDotOrUnderscore()
    {
        var tokens = new Dictionary<string, string>
        {
            ["Title"] = "Interstellar",
            ["Year"] = "2014"
        };

        string resultDot = TemplateFormatter.Format("{Title} ({Year})", tokens, spaceReplacement: ".");
        Assert.Equal("Interstellar.(2014)", resultDot);

        string resultUnderscore = TemplateFormatter.Format("{Title} ({Year})", tokens, spaceReplacement: "_");
        Assert.Equal("Interstellar_(2014)", resultUnderscore);
    }

    [Theory]
    [InlineData("Pirates 2 (2008)", "2008", "{Title} ({Year})", "Pirates 2 (2008)")]
    [InlineData("Pirates 2 [2008]", "2008", "{Title} ({Year})", "Pirates 2 (2008)")]
    [InlineData("Pirates 2 (2008) (2008)", "2008", "{Title} ({Year})", "Pirates 2 (2008)")]
    [InlineData("Pirates 2 (2008)", "2008", "{Title} [{Resolution}] ({Year})", "Pirates 2 [1080p] (2008)")]
    [InlineData("1984", "1984", "{Title} ({Year})", "1984 (1984)")]
    [InlineData("Dracula 2000", "2000", "{Title} ({Year})", "Dracula 2000 (2000)")]
    [InlineData("Woodstock (1969)", "2019", "{Title} ({Year})", "Woodstock (1969) (2019)")]
    public void Format_TitleAlreadyContainingYear_PreventsDuplicateYear(
        string title,
        string year,
        string template,
        string expected)
    {
        var tokens = new Dictionary<string, string>
        {
            ["Title"] = title,
            ["Year"] = year,
            ["Resolution"] = "1080p"
        };

        string result = TemplateFormatter.Format(template, tokens);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Format_SeriesNameWithDisambiguationYear_DeduplicatesWhenYearReferencedAndPreservesOtherwise()
    {
        var tokens = new Dictionary<string, string>
        {
            ["SeriesName"] = "Doctor Who (2005)",
            ["Year"] = "2005",
            ["SeriesYear"] = "2005",
            ["SeasonNumber"] = "1",
            ["EpisodeNumber"] = "1",
            ["EpisodeTitle"] = "Rose"
        };

        Assert.Equal("Doctor Who (2005)", TemplateFormatter.Format("{SeriesName} ({Year})", tokens));
        Assert.Equal(
            "Doctor Who (2005) - S01E01 - Rose",
            TemplateFormatter.Format("{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle}", tokens));
    }
}
