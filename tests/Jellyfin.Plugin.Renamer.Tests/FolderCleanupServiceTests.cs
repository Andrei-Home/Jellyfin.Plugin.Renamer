using System;
using System.IO;
using Jellyfin.Plugin.Renamer.Services;

namespace Jellyfin.Plugin.Renamer.Tests;

public class FolderCleanupServiceTests : IDisposable
{
    private readonly string _libraryRoot = Path.Combine(Path.GetTempPath(), $"folder_cleanup_{Guid.NewGuid():N}");
    private readonly FolderCleanupService _service = new();

    public FolderCleanupServiceTests()
    {
        Directory.CreateDirectory(_libraryRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_libraryRoot))
        {
            Directory.Delete(_libraryRoot, recursive: true);
        }
    }

    [Fact]
    public void Cleanup_DryRunReportsSmallFoldersWithoutDeletingThemOrTheLibraryRoot()
    {
        string smallFolder = Directory.CreateDirectory(Path.Combine(_libraryRoot, "small")).FullName;
        File.WriteAllBytes(Path.Combine(smallFolder, "sample.bin"), [1, 2, 3]);

        var result = _service.Cleanup([_libraryRoot], thresholdBytes: 10, dryRun: true);

        Assert.True(Directory.Exists(_libraryRoot));
        Assert.True(Directory.Exists(smallFolder));
        Assert.Equal(1, result.WouldDeleteCount);
        Assert.Equal(smallFolder, Assert.Single(result.Items).Path);
    }

    [Fact]
    public void Cleanup_DeletesOnlySubfoldersStrictlyBelowThreshold()
    {
        string smallFolder = Directory.CreateDirectory(Path.Combine(_libraryRoot, "small")).FullName;
        File.WriteAllBytes(Path.Combine(smallFolder, "small.bin"), [1, 2, 3]);
        string thresholdFolder = Directory.CreateDirectory(Path.Combine(_libraryRoot, "threshold")).FullName;
        File.WriteAllBytes(Path.Combine(thresholdFolder, "exact.bin"), new byte[10]);

        var result = _service.Cleanup([_libraryRoot], thresholdBytes: 10, dryRun: false);

        Assert.True(Directory.Exists(_libraryRoot));
        Assert.False(Directory.Exists(smallFolder));
        Assert.True(Directory.Exists(thresholdFolder));
        Assert.Equal(1, result.DeletedCount);
    }

    [Fact]
    public void Cleanup_DoesNotDeleteFolderContainingAnotherConfiguredLibraryRoot()
    {
        string container = Directory.CreateDirectory(Path.Combine(_libraryRoot, "container")).FullName;
        string nestedRoot = Directory.CreateDirectory(Path.Combine(container, "nested-library")).FullName;
        File.WriteAllBytes(Path.Combine(nestedRoot, "small.bin"), [1, 2]);

        var result = _service.Cleanup([_libraryRoot, nestedRoot], thresholdBytes: 10, dryRun: false);

        Assert.True(Directory.Exists(_libraryRoot));
        Assert.True(Directory.Exists(container));
        Assert.True(Directory.Exists(nestedRoot));
        Assert.DoesNotContain(result.Items, item => item.Path == container && item.Status == "Deleted");
    }
}
