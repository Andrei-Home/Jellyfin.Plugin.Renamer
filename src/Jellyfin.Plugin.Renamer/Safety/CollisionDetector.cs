using System;
using System.Collections.Generic;
using System.IO;

namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Detects filesystem and batch destination collisions before moving files.
/// </summary>
public class CollisionDetector
{
    private readonly HashSet<string> _reservedTargetPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxPathLength;

    /// <summary>
    /// Initializes a new instance of the <see cref="CollisionDetector"/> class.
    /// </summary>
    /// <param name="maxPathLength">Maximum safe full path character length (default 260).</param>
    public CollisionDetector(int maxPathLength = 260)
    {
        _maxPathLength = maxPathLength;
    }

    /// <summary>
    /// Validates whether a proposed move from source to target is collision-free and safe.
    /// </summary>
    /// <param name="sourcePath">The source file or directory path.</param>
    /// <param name="targetPath">The destination path.</param>
    /// <param name="reason">Outputs the failure reason if a collision is detected.</param>
    /// <returns>True if collision-free; false if blocked.</returns>
    public bool ValidateTarget(string sourcePath, string targetPath, out string? reason)
    {
        reason = null;

        if (string.IsNullOrWhiteSpace(targetPath))
        {
            reason = "Target path is empty.";
            return false;
        }

        if (_maxPathLength > 0 && targetPath.Length > _maxPathLength)
        {
            reason = $"Target path length ({targetPath.Length}) exceeds filesystem safe path limit ({_maxPathLength} characters).";
            return false;
        }

        // Exact match -> unchanged
        if (string.Equals(sourcePath, targetPath, StringComparison.Ordinal))
        {
            reason = "Source and target paths are identical (already renamed).";
            return false;
        }

        // Case-only rename check (e.g. on Windows/Mac, file.mkv -> File.mkv is allowed in-place)
        bool isCaseOnlyRename = string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase);

        // Check if already claimed by another operation in this batch
        if (_reservedTargetPaths.Contains(targetPath))
        {
            reason = $"Target path collision: another item in this batch is already targeting '{targetPath}'.";
            return false;
        }

        // Check if target file/folder already exists on disk
        if (!isCaseOnlyRename && (File.Exists(targetPath) || Directory.Exists(targetPath)))
        {
            reason = $"Destination already exists on disk: '{targetPath}'.";
            return false;
        }

        // Reserve target for the batch
        _reservedTargetPaths.Add(targetPath);
        return true;
    }

    /// <summary>
    /// Clears any reserved target paths from previous validations.
    /// </summary>
    public void Reset()
    {
        _reservedTargetPaths.Clear();
    }
}
