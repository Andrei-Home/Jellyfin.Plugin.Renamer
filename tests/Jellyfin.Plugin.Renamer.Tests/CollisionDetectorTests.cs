using Jellyfin.Plugin.Renamer.Safety;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class CollisionDetectorTests
{
    [Fact]
    public void ValidateTarget_SameSourceAndTarget_ReturnsFalseIdentical()
    {
        var detector = new CollisionDetector();
        bool valid = detector.ValidateTarget("/movies/film.mkv", "/movies/film.mkv", out var reason);

        Assert.False(valid);
        Assert.Contains("identical", reason);
    }

    [Fact]
    public void ValidateTarget_TwoItemsTargetSamePath_DetectsBatchCollision()
    {
        var detector = new CollisionDetector();

        bool first = detector.ValidateTarget("/src/one.mkv", "/target/out.mkv", out var reason1);
        Assert.True(first);
        Assert.Null(reason1);

        bool second = detector.ValidateTarget("/src/two.mkv", "/target/out.mkv", out var reason2);
        Assert.False(second);
        Assert.Contains("collision", reason2);
    }

    [Fact]
    public void ValidateTarget_PathExceeding260Chars_ReturnsFalse()
    {
        var detector = new CollisionDetector(maxPathLength: 260);
        string deepTarget = "/" + new string('d', 255) + "/file.mkv";

        bool valid = detector.ValidateTarget("/src/file.mkv", deepTarget, out var reason);

        Assert.False(valid);
        Assert.Contains("exceeds filesystem safe path limit", reason);
    }
}
