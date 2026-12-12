using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.Renamer.Storage;

/// <summary>
/// Manages persistent SQLite transaction journaling for audit and rollback operations.
/// </summary>
public class SqliteJournalManager
{
    private readonly string _connectionString;
    private readonly object _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteJournalManager"/> class.
    /// </summary>
    /// <param name="databasePath">The physical path to the sqlite database file.</param>
    public SqliteJournalManager(string databasePath)
    {
        ArgumentNullException.ThrowIfNull(databasePath);

        string? dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        };

        _connectionString = builder.ToString();
        InitializeDatabase();
    }

    private void InitializeDatabase()
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS batches (
                    id TEXT PRIMARY KEY,
                    timestamp TEXT NOT NULL,
                    trigger_type TEXT NOT NULL,
                    item_count INTEGER NOT NULL,
                    status TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS journal_entries (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    batch_id TEXT NOT NULL,
                    item_id TEXT NOT NULL,
                    source_path TEXT NOT NULL,
                    target_path TEXT NOT NULL,
                    is_directory INTEGER NOT NULL,
                    timestamp TEXT NOT NULL,
                    rolled_back INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY(batch_id) REFERENCES batches(id)
                );

                CREATE INDEX IF NOT EXISTS idx_journal_entries_batch_id ON journal_entries(batch_id);
            ";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Records the start of a new execution batch.
    /// </summary>
    public void CreateBatch(string batchId, string triggerType)
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO batches (id, timestamp, trigger_type, item_count, status)
                VALUES ($id, $timestamp, $triggerType, 0, 'InProgress');
            ";
            cmd.Parameters.AddWithValue("$id", batchId);
            cmd.Parameters.AddWithValue("$timestamp", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$triggerType", triggerType);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Records a successful file or folder move operation.
    /// </summary>
    public void RecordOperation(string batchId, Guid itemId, string sourcePath, string targetPath, bool isDirectory)
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO journal_entries (batch_id, item_id, source_path, target_path, is_directory, timestamp, rolled_back)
                VALUES ($batchId, $itemId, $sourcePath, $targetPath, $isDir, $timestamp, 0);
            ";
            cmd.Parameters.AddWithValue("$batchId", batchId);
            cmd.Parameters.AddWithValue("$itemId", itemId.ToString());
            cmd.Parameters.AddWithValue("$sourcePath", sourcePath);
            cmd.Parameters.AddWithValue("$targetPath", targetPath);
            cmd.Parameters.AddWithValue("$isDir", isDirectory ? 1 : 0);
            cmd.Parameters.AddWithValue("$timestamp", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Completes a batch record with total item count and terminal status.
    /// </summary>
    public void CompleteBatch(string batchId, int itemCount, string status)
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                UPDATE batches
                SET item_count = $count, status = $status
                WHERE id = $id;
            ";
            cmd.Parameters.AddWithValue("$count", itemCount);
            cmd.Parameters.AddWithValue("$status", status);
            cmd.Parameters.AddWithValue("$id", batchId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Retrieves recent batches.
    /// </summary>
    public IReadOnlyList<JournalBatch> GetBatches(int limit = 50)
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT id, timestamp, trigger_type, item_count, status
                FROM batches
                ORDER BY timestamp DESC
                LIMIT $limit;
            ";
            cmd.Parameters.AddWithValue("$limit", limit);

            using var reader = cmd.ExecuteReader();
            var list = new List<JournalBatch>();
            while (reader.Read())
            {
                list.Add(new JournalBatch
                {
                    Id = reader.GetString(0),
                    Timestamp = reader.GetString(1),
                    TriggerType = reader.GetString(2),
                    ItemCount = reader.GetInt32(3),
                    Status = reader.GetString(4)
                });
            }

            return list;
        }
    }

    /// <summary>
    /// Retrieves all individual entries for a specific batch.
    /// </summary>
    public IReadOnlyList<JournalEntry> GetBatchEntries(string batchId)
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT id, batch_id, item_id, source_path, target_path, is_directory, timestamp, rolled_back
                FROM journal_entries
                WHERE batch_id = $batchId
                ORDER BY id ASC;
            ";
            cmd.Parameters.AddWithValue("$batchId", batchId);

            using var reader = cmd.ExecuteReader();
            var list = new List<JournalEntry>();
            while (reader.Read())
            {
                list.Add(new JournalEntry
                {
                    Id = reader.GetInt64(0),
                    BatchId = reader.GetString(1),
                    ItemId = reader.GetString(2),
                    SourcePath = reader.GetString(3),
                    TargetPath = reader.GetString(4),
                    IsDirectory = reader.GetInt32(5) == 1,
                    Timestamp = reader.GetString(6),
                    RolledBack = reader.GetInt32(7) == 1
                });
            }

            return list;
        }
    }

    /// <summary>
    /// Reverts all operations in a batch in reverse chronological order.
    /// </summary>
    public RollbackResult RollbackBatch(string batchId)
    {
        var result = new RollbackResult
        {
            BatchId = batchId,
            Success = true
        };

        var entries = new List<JournalEntry>();

        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT id, batch_id, item_id, source_path, target_path, is_directory, timestamp, rolled_back
                FROM journal_entries
                WHERE batch_id = $batchId AND rolled_back = 0
                ORDER BY id DESC;
            ";
            cmd.Parameters.AddWithValue("$batchId", batchId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                entries.Add(new JournalEntry
                {
                    Id = reader.GetInt64(0),
                    BatchId = reader.GetString(1),
                    ItemId = reader.GetString(2),
                    SourcePath = reader.GetString(3),
                    TargetPath = reader.GetString(4),
                    IsDirectory = reader.GetInt32(5) == 1,
                    Timestamp = reader.GetString(6),
                    RolledBack = reader.GetInt32(7) == 1
                });
            }
        }

        foreach (var entry in entries)
        {
            try
            {
                if (entry.IsDirectory)
                {
                    if (Directory.Exists(entry.TargetPath))
                    {
                        string? parent = Path.GetDirectoryName(entry.SourcePath);
                        if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        Directory.Move(entry.TargetPath, entry.SourcePath);
                        result.RestoredCount++;
                    }
                }
                else
                {
                    if (File.Exists(entry.TargetPath))
                    {
                        string? parent = Path.GetDirectoryName(entry.SourcePath);
                        if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        File.Move(entry.TargetPath, entry.SourcePath, overwrite: true);
                        result.RestoredCount++;
                    }
                }

                MarkEntryRolledBack(entry.Id);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Errors.Add($"Failed reverting '{entry.TargetPath}' to '{entry.SourcePath}': {ex.Message}");
            }
        }

        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE batches SET status = 'RolledBack' WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", batchId);
            cmd.ExecuteNonQuery();
        }

        return result;
    }

    private void MarkEntryRolledBack(long entryId)
    {
        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE journal_entries SET rolled_back = 1 WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", entryId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Prunes journal batches and entries older than the specified age.
    /// </summary>
    public int PruneOlderThan(TimeSpan age)
    {
        DateTime cutoff = DateTime.UtcNow.Subtract(age);
        string cutoffStr = cutoff.ToString("o", CultureInfo.InvariantCulture);

        lock (_lock)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                DELETE FROM journal_entries
                WHERE batch_id IN (SELECT id FROM batches WHERE timestamp < $cutoff);

                DELETE FROM batches
                WHERE timestamp < $cutoff;
            ";
            cmd.Parameters.AddWithValue("$cutoff", cutoffStr);
            return cmd.ExecuteNonQuery();
        }
    }
}
