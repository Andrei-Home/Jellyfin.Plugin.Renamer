using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Renamer.Api;
using Jellyfin.Plugin.Renamer.Engine;
using Jellyfin.Plugin.Renamer.Model;
using Jellyfin.Plugin.Renamer.Safety;
using Jellyfin.Plugin.Renamer.Services;
using Jellyfin.Plugin.Renamer.Storage;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class ApiControllersTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteJournalManager _journal;
    private readonly RenamerStatusTracker _tracker;
    private readonly ILibraryManager _libraryManager;
    private readonly RenameEngineService _engine;

    public ApiControllersTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"renamer_api_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _journal = new SqliteJournalManager(Path.Combine(_tempDir, "journal.db"));
        _tracker = new RenamerStatusTracker();
        _libraryManager = Substitute.For<ILibraryManager>();
        var sessionManager = Substitute.For<ISessionManager>();
        var hardlinkDetector = Substitute.For<IHardlinkDetector>();

        _engine = new RenameEngineService(
            _libraryManager,
            sessionManager,
            new TokenResolver(),
            hardlinkDetector,
            _journal,
            NullLogger<RenameEngineService>.Instance,
            _tracker);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Fact]
    public void ValidateTemplate_DetectsUnbalancedBracesAndUnknownTokens()
    {
        var controller = new RenameApiController(_engine, _tracker);

        var invalidRes = controller.ValidateTemplate(new TemplateValidationRequest
        {
            Template = "{Title ({Year})"
        });
        var invalidBody = Assert.IsType<TemplateValidationResponse>(Assert.IsType<OkObjectResult>(invalidRes.Result).Value);
        Assert.False(invalidBody.IsValid);

        var warnRes = controller.ValidateTemplate(new TemplateValidationRequest
        {
            Template = "{Title} ({Year}) [{UnknownCustomToken}]"
        });
        var warnBody = Assert.IsType<TemplateValidationResponse>(Assert.IsType<OkObjectResult>(warnRes.Result).Value);
        Assert.True(warnBody.IsValid);
        Assert.Single(warnBody.Warnings);
        Assert.Equal("Dune- Part Two (2024).mkv", warnBody.SampleOutput);
    }

    [Fact]
    public async Task Execute_WhenRunAlreadyActive_Returns409Conflict()
    {
        _tracker.BeginRun("active123", "Manual");
        var controller = new RenameApiController(_engine, _tracker);

        var result = await controller.Execute(new RenameExecuteRequest { DryRun = true }, CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [Fact]
    public void LibraryConfigurationController_GetLibraries_MapsVirtualFolders()
    {
        Guid libId = Guid.NewGuid();
        _libraryManager.GetVirtualFolders().Returns([
            new VirtualFolderInfo
            {
                ItemId = libId.ToString(),
                Name = "4K Movies",
                CollectionType = CollectionTypeOptions.movies,
                Locations = ["/mnt/movies4k"]
            }
        ]);

        var controller = new LibraryConfigurationController(_libraryManager);
        var actionResult = controller.GetLibraries();

        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var libs = Assert.IsAssignableFrom<System.Collections.Generic.IReadOnlyList<LibraryInfoDto>>(okResult.Value);
        Assert.Single(libs);
        Assert.Equal(libId, libs[0].Id);
        Assert.Equal("4K Movies", libs[0].Name);
        Assert.Equal("movies", libs[0].CollectionType);
    }

    [Fact]
    public void CleanupFolders_DefaultsToDryRunForSelectedLibrary()
    {
        Guid libraryId = Guid.NewGuid();
        string libraryRoot = Path.Combine(_tempDir, "cleanup_library");
        string smallFolder = Directory.CreateDirectory(Path.Combine(libraryRoot, "small")).FullName;
        File.WriteAllText(Path.Combine(smallFolder, "sample.bin"), "small");
        _libraryManager.GetVirtualFolders().Returns([
            new VirtualFolderInfo
            {
                ItemId = libraryId.ToString(),
                Name = "Cleanup Library",
                Locations = [libraryRoot]
            }
        ]);

        var controller = new FolderCleanupApiController(_libraryManager, new FolderCleanupService());
        var action = controller.CleanupFolders(
            new FolderCleanupRequest { LibraryId = libraryId, ThresholdMegabytes = 1 },
            CancellationToken.None);

        var summary = Assert.IsType<FolderCleanupSummary>(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.True(summary.DryRun);
        Assert.Equal(1, summary.WouldDeleteCount);
        Assert.True(Directory.Exists(libraryRoot));
        Assert.True(Directory.Exists(smallFolder));
    }

    [Fact]
    public async Task Preview_OnlyReturnsDiffsForSelectedLibrariesAndHonorsEmptySelection()
    {
        Guid selectedLibId = Guid.NewGuid();
        Guid unselectedLibId = Guid.NewGuid();
        string selectedDir = Path.Combine(_tempDir, "selected_movies");
        string unselectedDir = Path.Combine(_tempDir, "unselected_movies");
        Directory.CreateDirectory(selectedDir);
        Directory.CreateDirectory(unselectedDir);

        string selectedPath = Path.Combine(selectedDir, "Dune.2021.mkv");
        string unselectedPath = Path.Combine(unselectedDir, "Arrival.2016.mkv");
        File.WriteAllText(selectedPath, "selected");
        File.WriteAllText(unselectedPath, "unselected");

        _libraryManager.GetVirtualFolders().Returns([
            new VirtualFolderInfo
            {
                ItemId = selectedLibId.ToString(),
                Name = "Selected Movies",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [selectedDir]
            },
            new VirtualFolderInfo
            {
                ItemId = unselectedLibId.ToString(),
                Name = "Unselected Movies",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [unselectedDir]
            }
        ]);

        var selectedMovie = new MediaBrowser.Controller.Entities.Movies.Movie
        {
            Id = Guid.NewGuid(),
            Name = "Dune",
            ProductionYear = 2021,
            Path = selectedPath,
            ProviderIds = new System.Collections.Generic.Dictionary<string, string> { ["Imdb"] = "tt1160419" }
        };
        var unselectedMovie = new MediaBrowser.Controller.Entities.Movies.Movie
        {
            Id = Guid.NewGuid(),
            Name = "Arrival",
            ProductionYear = 2016,
            Path = unselectedPath,
            ProviderIds = new System.Collections.Generic.Dictionary<string, string> { ["Imdb"] = "tt2543164" }
        };

        _libraryManager.GetItemList(Arg.Any<MediaBrowser.Controller.Entities.InternalItemsQuery>())
            .Returns([selectedMovie, unselectedMovie]);

        var controller = new RenameApiController(_engine, _tracker);

        // Empty selection returns no operations
        var emptyResult = await controller.Preview(
            new RenamePreviewRequest { LibraryIds = [] },
            CancellationToken.None);
        var emptyOps = Assert.IsAssignableFrom<System.Collections.Generic.IReadOnlyList<PlannedOperation>>(
            Assert.IsType<OkObjectResult>(emptyResult.Result).Value);
        Assert.Empty(emptyOps);

        // Single selected library omits items from unselected library
        var selectedResult = await controller.Preview(
            new RenamePreviewRequest { LibraryIds = [selectedLibId] },
            CancellationToken.None);
        var selectedOps = Assert.IsAssignableFrom<System.Collections.Generic.IReadOnlyList<PlannedOperation>>(
            Assert.IsType<OkObjectResult>(selectedResult.Result).Value);
        var op = Assert.Single(selectedOps);
        Assert.Equal(selectedMovie.Id, op.ItemId);
        Assert.Equal(selectedLibId, op.LibraryId);
    }
}
