using System.IO;
using System.Text;
using Jellyfin.Plugin.Renamer.Engine;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class PathSanitizerTests
{
    [Theory]
    [InlineData("Movie: Title / Subtitle * [2024]", "-", "Movie- Title - Subtitle - [2024]")]
    [InlineData("What If...?", "_", "What If")]
    [InlineData("Star Wars: Episode IV <A New Hope>", "-", "Star Wars- Episode IV -A New Hope")]
    public void SanitizeComponentName_RemovesOrReplacesIllegalChars(string input, string replacement, string expected)
    {
        string result = PathSanitizer.SanitizeComponentName(input, replacement);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void SanitizeComponentName_HandlesWindowsReservedNames()
    {
        Assert.Equal("_CON", PathSanitizer.SanitizeComponentName("CON"));
        Assert.Equal("_NUL", PathSanitizer.SanitizeComponentName("NUL"));
        Assert.Equal("_aux", PathSanitizer.SanitizeComponentName("aux"));
    }

    [Fact]
    public void SanitizeFileName_PreservesValidExtension()
    {
        string input = "Mission: Impossible - Dead Reckoning (2023).mkv";
        string result = PathSanitizer.SanitizeFileName(input, "-");

        Assert.Equal("Mission- Impossible - Dead Reckoning (2023).mkv", result);
    }

    [Fact]
    public void SanitizeRelativePath_CleansEachSegment()
    {
        string input = "Show: Title / Season: 01";
        string result = PathSanitizer.SanitizeRelativePath(input, "-");

        Assert.Contains("Show- Title", result);
        Assert.Contains("Season- 01", result);
    }

    [Fact]
    public void CombineWithinMaxPath_LongFileName_TruncatesTo260PreservingExtension()
    {
        string dir = "/mnt/media/tv/Some Really Long Series Title (2024)/Season 01";
        string longFile = new string('A', 240) + ".en.srt";

        string combined = PathSanitizer.CombineWithinMaxPath(dir, longFile, ".en.srt", maxPathLength: 260);

        Assert.True(combined.Length <= 260, $"Expected length <= 260, got {combined.Length}");
        Assert.EndsWith(".en.srt", combined);
        Assert.StartsWith(dir + Path.DirectorySeparatorChar, combined);
    }

    [Fact]
    public void SanitizeFileName_MultiByteUnicode_StaysWithin255Utf8Bytes()
    {
        // Each CJK character is 3 bytes in UTF-8; 120 chars = 360 bytes (> 255 byte Linux NAME_MAX)
        string cjkStem = new string('映', 120);
        string sanitized = PathSanitizer.SanitizeFileName(cjkStem + ".mkv");

        Assert.EndsWith(".mkv", sanitized);
        Assert.True(Encoding.UTF8.GetByteCount(sanitized) <= 255);
    }

    [Theory]
    [InlineData("Pirates 2 (2008) (2008).mkv", "Pirates 2 (2008).mkv")]
    [InlineData("Pirates.2.(2008).(2008).mkv", "Pirates.2.(2008).mkv")]
    [InlineData("Pirates_2_(2008)_(2008).mkv", "Pirates_2_(2008).mkv")]
    [InlineData("Pirates 2 [2008] (2008).mkv", "Pirates 2 (2008).mkv")]
    [InlineData("1984 (1984).mkv", "1984 (1984).mkv")]
    public void SanitizeFileName_DuplicateYearTags_CollapsesRepeatedYear(string input, string expected)
    {
        string result = PathSanitizer.SanitizeFileName(input);
        Assert.Equal(expected, result);
    }
}
