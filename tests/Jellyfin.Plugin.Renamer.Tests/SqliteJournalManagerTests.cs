using System;
using System.IO;
using Jellyfin.Plugin.Renamer.Storage;
using Xunit;

namespace Jellyfin.Plugin.Renamer.Tests;

public class SqliteJournalManagerTests : IDisposable
{
    private readonly string _tempDbFile;
    private readonly string _tempWorkingDir;
    private readonly SqliteJournalManager _manager;

    public SqliteJournalManagerTests()
    {
        _tempDbFile = Path.Combine(Path.GetTempPath(), $"renamer_test_{Guid.NewGuid():N}.db");
        _tempWorkingDir = Path.Combine(Path.GetTempPath(), $"renamer_work_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempWorkingDir);
        _manager = new SqliteJournalManager(_tempDbFile);
    }

    public void Dispose()
    {
        if (File.Exists(_tempDbFile))
        {
            try { File.Delete(_tempDbFile); } catch {}
        }
        if (Directory.Exists(_tempWorkingDir))
        {
            try { Directory.Delete(_tempWorkingDir, true); } catch {}
        }
    }

    [Fact]
    public void BatchLifecycle_CreateRecordComplete_PersistsProperly()
    {
        string batchId = Guid.NewGuid().ToString("N");
        _manager.CreateBatch(batchId, "Manual");

        _manager.RecordOperation(batchId, Guid.NewGuid(), "/src/a.mkv", "/dst/a.mkv", false);
        _manager.CompleteBatch(batchId, 1, "Completed");

        var batches = _manager.GetBatches();
        Assert.Contains(batches, b => b.Id == batchId && b.Status == "Completed" && b.ItemCount == 1);

        var entries = _manager.GetBatchEntries(batchId);
        Assert.Single(entries);
        Assert.Equal("/src/a.mkv", entries[0].SourcePath);
        Assert.Equal("/dst/a.mkv", entries[0].TargetPath);
        Assert.False(entries[0].RolledBack);
    }

    [Fact]
    public void RollbackBatch_RevertsMovedFilesOnDisk()
    {
        string batchId = Guid.NewGuid().ToString("N");
        _manager.CreateBatch(batchId, "Manual");

        string srcFile = Path.Combine(_tempWorkingDir, "original.mkv");
        string dstFile = Path.Combine(_tempWorkingDir, "renamed.mkv");

        File.WriteAllText(srcFile, "movie content");
        File.Move(srcFile, dstFile);

        _manager.RecordOperation(batchId, Guid.NewGuid(), srcFile, dstFile, false);
        _manager.CompleteBatch(batchId, 1, "Completed");

        var result = _manager.RollbackBatch(batchId);

        Assert.True(result.Success);
        Assert.Equal(1, result.RestoredCount);
        Assert.True(File.Exists(srcFile));
        Assert.False(File.Exists(dstFile));
    }

    [Fact]
    public void RollbackBatch_SimulatedDiskConflictError_ReportsFailureWhileRestoringHealthyEntries()
    {
        string batchId = Guid.NewGuid().ToString("N");
        _manager.CreateBatch(batchId, "Manual");

        // Entry 1: healthy move that should roll back cleanly
        string srcOk = Path.Combine(_tempWorkingDir, "ok_orig.mkv");
        string dstOk = Path.Combine(_tempWorkingDir, "ok_renamed.mkv");
        File.WriteAllText(dstOk, "healthy video");
        _manager.RecordOperation(batchId, Guid.NewGuid(), srcOk, dstOk, false);

        // Entry 2: simulated disk obstruction - a directory now occupies srcFail so File.Move fails with IOException
        string srcFail = Path.Combine(_tempWorkingDir, "blocked_orig.mkv");
        string dstFail = Path.Combine(_tempWorkingDir, "blocked_renamed.mkv");
        File.WriteAllText(dstFail, "blocked video");
        Directory.CreateDirectory(srcFail);
        _manager.RecordOperation(batchId, Guid.NewGuid(), srcFail, dstFail, false);

        _manager.CompleteBatch(batchId, 2, "Completed");

        var rollback = _manager.RollbackBatch(batchId);

        Assert.False(rollback.Success);
        Assert.Single(rollback.Errors);
        Assert.Equal(1, rollback.RestoredCount);
        Assert.True(File.Exists(srcOk));
        Assert.True(File.Exists(dstFail));
    }
}
