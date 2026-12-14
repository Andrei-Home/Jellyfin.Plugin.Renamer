using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Renamer.Configuration;
using Jellyfin.Plugin.Renamer.Engine;
using Jellyfin.Plugin.Renamer.Model;
using Jellyfin.Plugin.Renamer.Safety;
using Jellyfin.Plugin.Renamer.Services;
using Jellyfin.Plugin.Renamer.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class RenameEngineEdgeCaseTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _libraryRoot;
    private readonly string _dbPath;
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly ILibraryManager _libraryManager;
    private readonly ISessionManager _sessionManager;
    private readonly IHardlinkDetector _hardlinkDetector;
    private readonly SqliteJournalManager _journal;
    private readonly RenamerStatusTracker _statusTracker;

    public RenameEngineEdgeCaseTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"renamer_engine_{Guid.NewGuid():N}");
        _libraryRoot = Path.Combine(_rootDir, "library");
        _dbPath = Path.Combine(_rootDir, "journal.db");
        Directory.CreateDirectory(_libraryRoot);

        _libraryManager = Substitute.For<ILibraryManager>();
        _libraryManager.GetVirtualFolders().Returns([
            new VirtualFolderInfo
            {
                ItemId = _libraryId.ToString(),
                Name = "Test Media",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [_libraryRoot]
            }
        ]);

        _sessionManager = Substitute.For<ISessionManager>();
        _sessionManager.Sessions.Returns(Array.Empty<SessionInfo>());

        _hardlinkDetector = Substitute.For<IHardlinkDetector>();
        _hardlinkDetector.GetHardlinkCount(Arg.Any<string>()).Returns(1);
        _hardlinkDetector.AreOnSameVolume(Arg.Any<string>(), Arg.Any<string>()).Returns(true);

        _journal = new SqliteJournalManager(_dbPath);
        _statusTracker = new RenamerStatusTracker();
    }

    public void Dispose()
    {
        if (Directory.Exists(_rootDir))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(_rootDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                        {
                            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                        }
                    }
                    catch { }
                }

                foreach (var file in Directory.EnumerateFiles(_rootDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }
                    catch { }
                }

                Directory.Delete(_rootDir, true);
            }
            catch { }
        }
    }

    private RenameEngineService CreateEngine(IHardlinkDetector? detectorOverride = null)
    {
        return new RenameEngineService(
            _libraryManager,
            _sessionManager,
            new TokenResolver(),
            detectorOverride ?? _hardlinkDetector,
            _journal,
            NullLogger<RenameEngineService>.Instance,
            _statusTracker);
    }

    private PluginConfiguration CreateEnabledLibraryConfig()
    {
        return new PluginConfiguration
        {
            EnabledLibraryIds = [_libraryId]
        };
    }

    [Fact]
    public async Task ExecuteAsync_ActivePlaybackLock_SkipsStreamingItem()
    {
        string srcFile = Path.Combine(_libraryRoot, "The.Matrix.1999.mkv");
        File.WriteAllText(srcFile, "streamed video");

        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "The Matrix",
            ProductionYear = 1999,
            Path = srcFile,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0133093" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([movie]);

        var activeSession = new SessionInfo(_sessionManager, NullLogger.Instance)
        {
            UserName = "andrei",
            NowPlayingItem = new BaseItemDto { Id = movie.Id }
        };
        _sessionManager.Sessions.Returns([activeSession]);

        var config = CreateEnabledLibraryConfig();
        config.EnableActivePlaybackGuard = true;

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(
            dryRun: false,
            configurationOverride: config);

        Assert.Equal(0, summary.RenamedCount);
        Assert.Equal(1, summary.SkippedCount);
        Assert.Single(summary.Operations);
        Assert.True(summary.Operations[0].IsActiveInPlayback);
        Assert.Contains("andrei", summary.Operations[0].StatusMessage);
        Assert.True(File.Exists(srcFile));
    }

    [Fact]
    public async Task ExecuteAsync_UnmatchedItemWithoutExternalIds_SkipsAutoRename()
    {
        string srcFile = Path.Combine(_libraryRoot, "Unknown.Scene.Release.2026.1080p.mkv");
        File.WriteAllText(srcFile, "unscraped video");

        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Unknown.Scene.Release.2026.1080p",
            Path = srcFile,
            ProviderIds = new Dictionary<string, string>()
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([movie]);

        var config = CreateEnabledLibraryConfig();
        config.RequireMetadataMatch = true;

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(
            dryRun: false,
            configurationOverride: config);

        Assert.Equal(0, summary.RenamedCount);
        Assert.Equal(1, summary.SkippedCount);
        Assert.Equal(MetadataMatchStatus.Unmatched, summary.Operations[0].MatchStatus);
        Assert.True(File.Exists(srcFile));
    }

    [Fact]
    public async Task ExecuteAsync_HardlinksAndCrossFilesystemMove_EnforcesSeedingPolicies()
    {
        string srcFile = Path.Combine(_libraryRoot, "Seeded.Film.2023.mkv");
        string seedLink = Path.Combine(_rootDir, "torrents_seed.mkv");
        File.WriteAllText(srcFile, "torrent payload");

        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Oppenheimer",
            ProductionYear = 2023,
            Path = srcFile,
            ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "872585" }
        };
        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([movie]);
        _libraryManager.GetItemById(movie.Id).Returns(movie);

        // 1. Cross-filesystem move blocked even under RenameInPlace
        _hardlinkDetector.GetHardlinkCount(srcFile).Returns(2);
        _hardlinkDetector.AreOnSameVolume(srcFile, Arg.Any<string>()).Returns(false);

        var renameInPlaceConfig = CreateEnabledLibraryConfig();
        renameInPlaceConfig.HardlinkAction = HardlinkAction.RenameInPlace;

        var crossMountEngine = CreateEngine();
        var blockedSummary = await crossMountEngine.ExecuteAsync(
            dryRun: false,
            configurationOverride: renameInPlaceConfig);

        Assert.Equal(0, blockedSummary.RenamedCount);
        Assert.Contains("Cross-filesystem", blockedSummary.Operations[0].StatusMessage);
        Assert.True(File.Exists(srcFile));

        // 2. Real OS hardlink on Linux: detector finds nlink == 2, WarnAndSkip skips, RenameInPlace on same mount preserves link
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            using var lnProc = Process.Start("ln", [srcFile, seedLink]);
            lnProc?.WaitForExit(2000);

            var realDetector = new HardlinkDetector();
            Assert.Equal(2, realDetector.GetHardlinkCount(srcFile));

            var warnAndSkipConfig = CreateEnabledLibraryConfig();
            warnAndSkipConfig.HardlinkAction = HardlinkAction.WarnAndSkip;

            var realEngine = CreateEngine(realDetector);
            var skipSummary = await realEngine.ExecuteAsync(
                dryRun: false,
                configurationOverride: warnAndSkipConfig);
            Assert.Equal(0, skipSummary.RenamedCount);
            Assert.True(File.Exists(srcFile));

            var inPlaceSummary = await realEngine.ExecuteAsync(
                dryRun: false,
                configurationOverride: renameInPlaceConfig);
            Assert.Equal(1, inPlaceSummary.RenamedCount);

            string movedPath = inPlaceSummary.Operations[0].TargetPath;
            Assert.True(File.Exists(movedPath));
            Assert.True(File.Exists(seedLink));
            Assert.Equal(2, realDetector.GetHardlinkCount(movedPath));
        }
    }

    [Fact]
    public async Task ExecuteAsync_MultiPartMoviesAndEpisodeWithSidecars_RenamesSyncsAndRollsBack()
    {
        // Multi-part movie (cd1 & cd2) should not collide
        string rawMovieDir = Path.Combine(_libraryRoot, "raw_lotr");
        Directory.CreateDirectory(rawMovieDir);
        string cd1 = Path.Combine(rawMovieDir, "LOTR.2001.cd1.mkv");
        string cd2 = Path.Combine(rawMovieDir, "LOTR.2001.cd2.mkv");
        File.WriteAllText(cd1, "part1");
        File.WriteAllText(cd2, "part2");

        var moviePart1 = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "The Fellowship of the Ring",
            ProductionYear = 2001,
            Path = cd1,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0120737" }
        };
        var moviePart2 = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "The Fellowship of the Ring",
            ProductionYear = 2001,
            Path = cd2,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0120737" }
        };

        // Multi-episode TV file + subtitle sidecar
        string rawTvDir = Path.Combine(_libraryRoot, "raw_tv");
        Directory.CreateDirectory(rawTvDir);
        string epFile = Path.Combine(rawTvDir, "lost.s01e01e02.mkv");
        string epSub = Path.Combine(rawTvDir, "lost.s01e01e02.en.srt");
        File.WriteAllText(epFile, "episode");
        File.WriteAllText(epSub, "subtitle");

        var episode = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Pilot",
            SeriesName = "Lost",
            ProductionYear = 2004,
            ParentIndexNumber = 1,
            IndexNumber = 1,
            IndexNumberEnd = 2,
            Path = epFile,
            ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "73739" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([moviePart1, moviePart2, episode]);
        _libraryManager.GetItemById(moviePart1.Id).Returns(moviePart1);
        _libraryManager.GetItemById(moviePart2.Id).Returns(moviePart2);
        _libraryManager.GetItemById(episode.Id).Returns(episode);

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(dryRun: false, configurationOverride: CreateEnabledLibraryConfig());

        // 2 movie parts + 1 episode + 1 subtitle sidecar = 4 renamed files
        Assert.Empty(summary.Errors);
        Assert.Equal(4, summary.RenamedCount);

        string expectedFolder = Path.Combine(_libraryRoot, "The Fellowship of the Ring (2001)");
        Assert.True(File.Exists(Path.Combine(expectedFolder, "The Fellowship of the Ring (2001) - cd1.mkv")));
        Assert.True(File.Exists(Path.Combine(expectedFolder, "The Fellowship of the Ring (2001) - cd2.mkv")));

        string expectedEpFolder = Path.Combine(_libraryRoot, "Lost (2004)", "Season 01");
        Assert.True(File.Exists(Path.Combine(expectedEpFolder, "Lost - S01E01-E02 - Pilot.mkv")));
        Assert.True(File.Exists(Path.Combine(expectedEpFolder, "Lost - S01E01-E02 - Pilot.en.srt")));

        // Orphaned raw directories pruned while libraryRoot remains intact
        Assert.False(Directory.Exists(rawMovieDir));
        Assert.False(Directory.Exists(rawTvDir));
        Assert.True(Directory.Exists(_libraryRoot));

        // Verify library item path was updated in-place
        Assert.Equal(Path.Combine(expectedEpFolder, "Lost - S01E01-E02 - Pilot.mkv"), episode.Path);

        // Rollback batch and verify files & library item paths are restored
        var rollback = await engine.RollbackBatchAsync(summary.BatchId, CancellationToken.None);
        Assert.True(rollback.Success);
        Assert.Equal(4, rollback.RestoredCount);
        Assert.True(File.Exists(cd1));
        Assert.True(File.Exists(cd2));
        Assert.True(File.Exists(epFile));
        Assert.True(File.Exists(epSub));
        Assert.Equal(epFile, episode.Path);
    }

    [Fact]
    public async Task ExecuteAsync_LongPathOver260Chars_TruncatesGracefullyAndMoves()
    {
        string srcFile = Path.Combine(_libraryRoot, "short.mkv");
        File.WriteAllText(srcFile, "long title video");

        var ep = new Episode
        {
            Id = Guid.NewGuid(),
            Name = new string('X', 240),
            SeriesName = "Series With Moderate Title",
            ProductionYear = 2024,
            ParentIndexNumber = 1,
            IndexNumber = 5,
            Path = srcFile,
            ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "12345" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([ep]);
        _libraryManager.GetItemById(ep.Id).Returns(ep);

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(dryRun: false, configurationOverride: CreateEnabledLibraryConfig());

        Assert.Equal(1, summary.RenamedCount);
        string targetPath = summary.Operations[0].TargetPath;
        Assert.True(targetPath.Length <= 260, $"Expected targetPath <= 260 chars, got {targetPath.Length}");
        Assert.EndsWith(".mkv", targetPath);
        Assert.True(File.Exists(targetPath));
    }

    [Fact]
    public async Task PreviewAndExecute_ReadOnlyFileAndRestrictedDirectory_BlocksBeforeDiskMutation()
    {
        // 1. Read-only file attribute check (cross-platform)
        string roFile = Path.Combine(_libraryRoot, "readonly_movie.mkv");
        File.WriteAllText(roFile, "readonly content");
        File.SetAttributes(roFile, FileAttributes.ReadOnly);

        var roMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "ReadOnly Film",
            ProductionYear = 2020,
            Path = roFile,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt9999991" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([roMovie]);

        var engine = CreateEngine();
        var roSummary = await engine.ExecuteAsync(dryRun: false, configurationOverride: CreateEnabledLibraryConfig());

        Assert.Equal(0, roSummary.RenamedCount);
        Assert.False(roSummary.Operations[0].CanExecute);
        Assert.Contains("read-only", roSummary.Operations[0].StatusMessage, StringComparison.OrdinalIgnoreCase);

        File.SetAttributes(roFile, FileAttributes.Normal);

        // 2. Restricted Unix directory permissions (0555 - no write bits)
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            string lockedDir = Path.Combine(_libraryRoot, "locked_folder");
            Directory.CreateDirectory(lockedDir);
            string lockedFile = Path.Combine(lockedDir, "locked.mkv");
            File.WriteAllText(lockedFile, "locked");
            File.SetUnixFileMode(lockedDir, UnixFileMode.UserRead | UnixFileMode.UserExecute);

            var lockedMovie = new Movie
            {
                Id = Guid.NewGuid(),
                Name = "Locked Folder Film",
                ProductionYear = 2021,
                Path = lockedFile,
                ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt9999992" }
            };
            _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([lockedMovie]);

            var lockedSummary = await engine.ExecuteAsync(dryRun: false, configurationOverride: CreateEnabledLibraryConfig());

            Assert.Equal(0, lockedSummary.RenamedCount);
            Assert.False(lockedSummary.Operations[0].CanExecute);
            Assert.Contains("Permission denied", lockedSummary.Operations[0].StatusMessage);
        }
    }

    [Fact]
    public async Task ExecuteAsync_DryRunOnlyLibraryAndExcludedSubfolder_ProtectsSensitivePaths()
    {
        string incomingDir = Path.Combine(_libraryRoot, "_incoming");
        Directory.CreateDirectory(incomingDir);
        string excludedFile = Path.Combine(incomingDir, "raw.mkv");
        string normalFile = Path.Combine(_libraryRoot, "normal.mkv");
        File.WriteAllText(excludedFile, "excluded");
        File.WriteAllText(normalFile, "normal");

        var excludedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Excluded Film",
            ProductionYear = 2022,
            Path = excludedFile,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt1111111" }
        };
        var dryOnlyMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Protected Library Film",
            ProductionYear = 2022,
            Path = normalFile,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt2222222" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([excludedMovie, dryOnlyMovie]);

        var config = new PluginConfiguration
        {
            EnabledLibraryIds = [_libraryId],
            PerLibrarySettings = new Dictionary<string, LibraryConfiguration>
            {
                [_libraryId.ToString()] = new LibraryConfiguration
                {
                    IsEnabled = true,
                    DryRunOnly = true,
                    ExcludedSubfolders = ["_incoming"]
                }
            }
        };

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(dryRun: false, configurationOverride: config);

        // Both files untouched on disk because one is in _incoming and the library is DryRunOnly
        Assert.Equal(0, summary.RenamedCount);
        Assert.Equal(2, summary.SkippedCount);
        Assert.True(File.Exists(excludedFile));
        Assert.True(File.Exists(normalFile));
    }

    [Fact]
    public async Task PreviewAndExecute_ExcludesDisabledAndUnselectedLibraries()
    {
        Guid disabledLibraryId = Guid.NewGuid();
        string disabledLibraryRoot = Path.Combine(_rootDir, "disabled_library");
        Directory.CreateDirectory(disabledLibraryRoot);

        _libraryManager.GetVirtualFolders().Returns([
            new VirtualFolderInfo
            {
                ItemId = _libraryId.ToString("N"),
                Name = "Enabled Movies",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [_libraryRoot]
            },
            new VirtualFolderInfo
            {
                ItemId = disabledLibraryId.ToString("N"),
                Name = "Disabled Archive",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [disabledLibraryRoot]
            }
        ]);

        string enabledFile = Path.Combine(_libraryRoot, "enabled.movie.2024.mkv");
        string disabledFile = Path.Combine(disabledLibraryRoot, "disabled.movie.2024.mkv");
        File.WriteAllText(enabledFile, "enabled");
        File.WriteAllText(disabledFile, "disabled");

        var enabledMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Enabled Film",
            ProductionYear = 2024,
            Path = enabledFile,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt3333333" }
        };
        var disabledMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Disabled Film",
            ProductionYear = 2024,
            Path = disabledFile,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt4444444" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([enabledMovie, disabledMovie]);

        var engine = CreateEngine();

        // 1. Fresh/default config with 0 enabled libraries produces 0 preview/dry-run diffs
        var unconfiguredPreview = await engine.PreviewAsync(configurationOverride: new PluginConfiguration());
        Assert.Empty(unconfiguredPreview);

        var unconfiguredDryRun = await engine.ExecuteAsync(dryRun: true, configurationOverride: new PluginConfiguration());
        Assert.Empty(unconfiguredDryRun.Operations);
        Assert.Equal(0, unconfiguredDryRun.TotalEvaluated);
        Assert.Equal(0, unconfiguredDryRun.RenamedCount);

        // 2. Saved config enabling only _libraryId excludes disabledLibraryId from Preview & Dry-Run Diff
        var singleEnabledConfig = new PluginConfiguration
        {
            EnabledLibraryIds = [_libraryId],
            PerLibrarySettings = new Dictionary<string, LibraryConfiguration>
            {
                [_libraryId.ToString()] = new LibraryConfiguration { IsEnabled = true },
                [disabledLibraryId.ToString()] = new LibraryConfiguration { IsEnabled = false }
            }
        };

        var scopedPreview = await engine.PreviewAsync(configurationOverride: singleEnabledConfig);
        var onlyOp = Assert.Single(scopedPreview);
        Assert.Equal(enabledMovie.Id, onlyOp.ItemId);
        Assert.Equal(_libraryId, onlyOp.LibraryId);

        var scopedDryRun = await engine.ExecuteAsync(dryRun: true, configurationOverride: singleEnabledConfig);
        Assert.Single(scopedDryRun.Operations);
        Assert.Equal(1, scopedDryRun.TotalEvaluated);
        Assert.Equal(1, scopedDryRun.RenamedCount);
        Assert.Equal(0, scopedDryRun.SkippedCount);

        // 3. Explicit empty targetLibraryIds (UI "Deselect All" before saving) returns 0 diffs even when saved config had _libraryId enabled
        var deselectedPreview = await engine.PreviewAsync(
            targetLibraryIds: Array.Empty<Guid>(),
            configurationOverride: singleEnabledConfig);
        Assert.Empty(deselectedPreview);

        // 4. Explicit targetLibraryIds selecting disabledLibraryId in UI before saving previews only that selected library
        var switchedSelectionPreview = await engine.PreviewAsync(
            targetLibraryIds: [disabledLibraryId],
            configurationOverride: singleEnabledConfig);
        var switchedOp = Assert.Single(switchedSelectionPreview);
        Assert.Equal(disabledMovie.Id, switchedOp.ItemId);
        Assert.Equal(disabledLibraryId, switchedOp.LibraryId);
    }

    [Fact]
    public async Task ExecuteAsync_TitleAndSeriesNameContainingYear_DoesNotDuplicateYearInFolderOrFileName()
    {
        string movieSrc = Path.Combine(_libraryRoot, "pirates2_raw.mkv");
        string epSrc = Path.Combine(_libraryRoot, "dw_s01e01.mkv");
        File.WriteAllText(movieSrc, "movie");
        File.WriteAllText(epSrc, "episode");

        var movieWithYearInTitle = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Pirates 2 (2008)",
            ProductionYear = 2008,
            Path = movieSrc,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0449088" }
        };

        var episodeWithYearInSeries = new Episode
        {
            Id = Guid.NewGuid(),
            Name = "Rose",
            SeriesName = "Doctor Who (2005)",
            ProductionYear = 2005,
            ParentIndexNumber = 1,
            IndexNumber = 1,
            Path = epSrc,
            ProviderIds = new Dictionary<string, string> { ["Tvdb"] = "78804" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>())
            .Returns([movieWithYearInTitle, episodeWithYearInSeries]);
        _libraryManager.GetItemById(movieWithYearInTitle.Id).Returns(movieWithYearInTitle);
        _libraryManager.GetItemById(episodeWithYearInSeries.Id).Returns(episodeWithYearInSeries);

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(dryRun: false, configurationOverride: CreateEnabledLibraryConfig());

        Assert.Empty(summary.Errors);
        Assert.Equal(2, summary.RenamedCount);

        string expectedMoviePath = Path.Combine(_libraryRoot, "Pirates 2 (2008)", "Pirates 2 (2008).mkv");
        string expectedEpisodePath = Path.Combine(_libraryRoot, "Doctor Who (2005)", "Season 01", "Doctor Who (2005) - S01E01 - Rose.mkv");

        Assert.True(File.Exists(expectedMoviePath));
        Assert.True(File.Exists(expectedEpisodePath));
    }

    [Fact]
    public async Task PreviewAndDryRun_ReturnsOnlyActionableFiles()
    {
        Guid dryRunLibId = Guid.NewGuid();
        string dryRunLibRoot = Path.Combine(_rootDir, "dryrun_only_lib");
        Directory.CreateDirectory(dryRunLibRoot);

        _libraryManager.GetVirtualFolders().Returns([
            new VirtualFolderInfo
            {
                ItemId = _libraryId.ToString(),
                Name = "Active Movies",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [_libraryRoot]
            },
            new VirtualFolderInfo
            {
                ItemId = dryRunLibId.ToString(),
                Name = "Protected DryRun Movies",
                CollectionType = CollectionTypeOptions.movies,
                Locations = [dryRunLibRoot]
            }
        ]);

        // 1. Already properly named (SourcePath == TargetPath) -> non-actionable
        string alreadyNamedDir = Path.Combine(_libraryRoot, "Inception (2010)");
        Directory.CreateDirectory(alreadyNamedDir);
        string alreadyNamedPath = Path.Combine(alreadyNamedDir, "Inception (2010).mkv");
        File.WriteAllText(alreadyNamedPath, "already named");

        // 2. Unmatched item -> non-actionable
        string unmatchedPath = Path.Combine(_libraryRoot, "unmatched_raw.mkv");
        File.WriteAllText(unmatchedPath, "unmatched");

        // 3. Excluded subfolder item -> non-actionable
        string incomingDir = Path.Combine(_libraryRoot, "_incoming");
        Directory.CreateDirectory(incomingDir);
        string excludedPath = Path.Combine(incomingDir, "excluded_raw.mkv");
        File.WriteAllText(excludedPath, "excluded");

        // 4. Dry-Run Only library item -> non-actionable
        string dryRunOnlyPath = Path.Combine(dryRunLibRoot, "dryrun_raw.mkv");
        File.WriteAllText(dryRunOnlyPath, "dryrun");

        // 5. Genuinely actionable item needing rename
        string actionablePath = Path.Combine(_libraryRoot, "gladiator.2000.raw.mkv");
        File.WriteAllText(actionablePath, "actionable");

        var alreadyNamedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Inception",
            ProductionYear = 2010,
            Path = alreadyNamedPath,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt1375666" }
        };
        var unmatchedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Unmatched",
            ProductionYear = 2024,
            Path = unmatchedPath,
            ProviderIds = new Dictionary<string, string>()
        };
        var excludedMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Excluded",
            ProductionYear = 2024,
            Path = excludedPath,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt5555555" }
        };
        var dryRunLibMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Protected",
            ProductionYear = 2024,
            Path = dryRunOnlyPath,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt6666666" }
        };
        var actionableMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Gladiator",
            ProductionYear = 2000,
            Path = actionablePath,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt0172495" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>())
            .Returns([alreadyNamedMovie, unmatchedMovie, excludedMovie, dryRunLibMovie, actionableMovie]);

        var config = new PluginConfiguration
        {
            EnabledLibraryIds = [_libraryId, dryRunLibId],
            RequireMetadataMatch = true,
            PerLibrarySettings = new Dictionary<string, LibraryConfiguration>
            {
                [_libraryId.ToString()] = new LibraryConfiguration
                {
                    IsEnabled = true,
                    ExcludedSubfolders = ["_incoming"]
                },
                [dryRunLibId.ToString()] = new LibraryConfiguration
                {
                    IsEnabled = true,
                    DryRunOnly = true
                }
            }
        };

        var engine = CreateEngine();

        var previewOps = await engine.PreviewAsync(configurationOverride: config);
        var singlePreviewOp = Assert.Single(previewOps);
        Assert.Equal(actionableMovie.Id, singlePreviewOp.ItemId);
        Assert.True(singlePreviewOp.CanExecute);
        Assert.False(singlePreviewOp.IsDryRunOnlyLibrary);

        var dryRunSummary = await engine.ExecuteAsync(dryRun: true, configurationOverride: config);
        var singleDryRunOp = Assert.Single(dryRunSummary.Operations);
        Assert.Equal(actionableMovie.Id, singleDryRunOp.ItemId);
        Assert.Equal(5, dryRunSummary.TotalEvaluated);
        Assert.Equal(1, dryRunSummary.RenamedCount);
        Assert.Equal(4, dryRunSummary.SkippedCount);
    }

    [Fact]
    public async Task ExecuteAsync_WhenLibraryUpdateTriggersNfoSaver_MovesExistingNfoSidecarWithoutCollision()
    {
        string rawVideo = Path.Combine(_libraryRoot, "Zombie Nation_Television X_480p.mp4");
        string rawNfo = Path.Combine(_libraryRoot, "Zombie Nation_Television X_480p.nfo");
        const string originalNfoXml = "<movie><title>Zombie Nation</title><year>2020</year></movie>";
        File.WriteAllText(rawVideo, "video-bytes");
        File.WriteAllText(rawNfo, originalNfoXml);

        var movie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Zombie Nation",
            ProductionYear = 2020,
            Path = rawVideo,
            ProviderIds = new Dictionary<string, string> { ["Imdb"] = "tt1234567" }
        };

        _libraryManager.GetItemList(Arg.Any<InternalItemsQuery>()).Returns([movie]);
        _libraryManager.GetItemById(movie.Id).Returns(movie);

        // Simulate Jellyfin's NfoSaver writing a .nfo file at item.Path during UpdateItemAsync
        _libraryManager.UpdateItemAsync(
                Arg.Any<BaseItem>(),
                Arg.Any<BaseItem>(),
                Arg.Any<ItemUpdateType>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var updated = callInfo.ArgAt<BaseItem>(0);
                string savedNfoPath = Path.ChangeExtension(updated.Path, ".nfo")!;
                if (!File.Exists(savedNfoPath))
                {
                    string? dir = Path.GetDirectoryName(savedNfoPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    File.WriteAllText(savedNfoPath, "<movie><title>Auto-saved by Jellyfin NfoSaver</title></movie>");
                }

                return Task.CompletedTask;
            });

        var engine = CreateEngine();
        var summary = await engine.ExecuteAsync(dryRun: false, configurationOverride: CreateEnabledLibraryConfig());

        Assert.Empty(summary.Errors);
        Assert.Equal(2, summary.RenamedCount);

        string expectedFolder = Path.Combine(_libraryRoot, "Zombie Nation (2020)");
        string expectedVideo = Path.Combine(expectedFolder, "Zombie Nation (2020).mp4");
        string expectedNfo = Path.Combine(expectedFolder, "Zombie Nation (2020).nfo");

        Assert.False(File.Exists(rawVideo));
        Assert.False(File.Exists(rawNfo));
        Assert.True(File.Exists(expectedVideo));
        Assert.True(File.Exists(expectedNfo));
        Assert.Equal(originalNfoXml, File.ReadAllText(expectedNfo));
    }

    [Fact]
    public async Task ExecuteAsync_ConcurrentEventDrivenRuns_SerializesWithoutFileExistsErrors()
    {
        string rawVideo1 = Path.Combine(_libraryRoot, "Fuck My Girlfriend...Please Vol.2_Digital Sin_480p.mp4");
        string rawNfo1 = Path.Combine(_libraryRoot, "Fuck My Girlfriend...Please Vol.2_Digital Sin_480p.nfo");
        string rawVideo2 = Path.Combine(_libraryRoot, "Zombie Nation_Television X_480p.mp4");
        string rawNfo2 = Path.Combine(_libraryRoot, "Zombie Nation_Television X_480p.nfo");
        File.WriteAllText(rawVideo1, "v1");
        File.WriteAllText(rawNfo1, "<movie><title>Vol. 2</title></movie>");
        File.WriteAllText(rawVideo2, "v2");
        File.WriteAllText(rawNfo2, "<movie><title>Zombie Nation</title></movie>");

        var movie1 = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Fuck My Girlfriend...Please Vol. 2",
            ProductionYear = 2026,
            Path = rawVideo1,
            ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "900001" }
        };
        var movie2 = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Zombie Nation",
            ProductionYear = 2020,
            Path = rawVideo2,
            ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "900002" }
        };

        _libraryManager.GetItemById(movie1.Id).Returns(movie1);
        _libraryManager.GetItemById(movie2.Id).Returns(movie2);
        _libraryManager.UpdateItemAsync(
                Arg.Any<BaseItem>(),
                Arg.Any<BaseItem>(),
                Arg.Any<ItemUpdateType>(),
                Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                await Task.Delay(25);
                var updated = callInfo.ArgAt<BaseItem>(0);
                string savedNfoPath = Path.ChangeExtension(updated.Path, ".nfo")!;
                if (!File.Exists(savedNfoPath))
                {
                    File.WriteAllText(savedNfoPath, "<movie />");
                }
            });

        var engine = CreateEngine();
        var cfg = CreateEnabledLibraryConfig();

        var results = await Task.WhenAll(
            engine.ExecuteAsync(dryRun: false, triggerType: "EventDriven", targetItemIds: [movie1.Id], configurationOverride: cfg),
            engine.ExecuteAsync(dryRun: false, triggerType: "EventDriven", targetItemIds: [movie1.Id], configurationOverride: cfg),
            engine.ExecuteAsync(dryRun: false, triggerType: "EventDriven", targetItemIds: [movie2.Id], configurationOverride: cfg));

        Assert.All(results, r => Assert.Empty(r.Errors));
        Assert.Equal(4, results[0].RenamedCount + results[1].RenamedCount + results[2].RenamedCount);
        Assert.False(File.Exists(rawNfo1));
        Assert.False(File.Exists(rawNfo2));
    }
}
