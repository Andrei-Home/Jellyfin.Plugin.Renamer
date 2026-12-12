using System;
using System.IO;
using Jellyfin.Plugin.Renamer.Safety;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class SidecarFileFinderTests : IDisposable
{
    private readonly string _testDir;

    public SidecarFileFinderTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"sidecar_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try { Directory.Delete(_testDir, true); } catch {}
        }
    }

    [Fact]
    public void FindSidecars_DiscoversSubtitlesAndNfo()
    {
        string mediaFile = Path.Combine(_testDir, "Dune (2021).mkv");
        string srtFile = Path.Combine(_testDir, "Dune (2021).en.srt");
        string nfoFile = Path.Combine(_testDir, "Dune (2021).nfo");
        string unrelated = Path.Combine(_testDir, "OtherMovie.srt");

        File.WriteAllText(mediaFile, "media");
        File.WriteAllText(srtFile, "subtitles");
        File.WriteAllText(nfoFile, "<xml></xml>");
        File.WriteAllText(unrelated, "unrelated");

        var allowedExtensions = new[] { ".srt", ".nfo" };
        var sidecars = SidecarFileFinder.FindSidecars(mediaFile, allowedExtensions);

        Assert.Equal(2, sidecars.Count);
        Assert.Contains(sidecars, s => s.FullPath == srtFile && s.RelativeSuffix == ".en.srt");
        Assert.Contains(sidecars, s => s.FullPath == nfoFile && s.RelativeSuffix == ".nfo");
    }
}
