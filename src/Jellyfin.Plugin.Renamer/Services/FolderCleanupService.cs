using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Jellyfin.Plugin.Renamer.Model;

namespace Jellyfin.Plugin.Renamer.Services;

/// <summary>
/// Finds and optionally removes library subfolders whose recursive size is below a threshold.
/// </summary>
public class FolderCleanupService
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    /// <summary>
    /// Scans library roots and optionally deletes matching subfolders without ever deleting a root.
    /// </summary>
    public FolderCleanupSummary Cleanup(
        IEnumerable<string> libraryRoots,
        long thresholdBytes,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(libraryRoots);
        ArgumentOutOfRangeException.ThrowIfNegative(thresholdBytes);

        var roots = libraryRoots
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(PathComparer)
            .ToArray();
        if (roots.Length == 0)
        {
            throw new ArgumentException("At least one library root is required.", nameof(libraryRoots));
        }

        var summary = new FolderCleanupSummary { DryRun = dryRun, ThresholdBytes = thresholdBytes };
        foreach (string root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(root))
            {
                summary.Items.Add(new FolderCleanupItem
                {
                    Path = root,
                    Status = "Failed",
                    Message = "The library root does not exist or is inaccessible."
                });
                continue;
            }

            try
            {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                {
                    summary.Items.Add(new FolderCleanupItem
                    {
                        Path = root,
                        Status = "Failed",
                        Message = "The library root is a symbolic link or reparse point; cleanup was skipped."
                    });
                    continue;
                }

                ProcessRoot(root, roots, thresholdBytes, dryRun, summary, cancellationToken);
            }
            catch (IOException ex)
            {
                summary.Items.Add(new FolderCleanupItem { Path = root, Status = "Failed", Message = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                summary.Items.Add(new FolderCleanupItem { Path = root, Status = "Failed", Message = ex.Message });
            }
        }

        return summary;
    }

    private static void ProcessRoot(
        string root,
        IReadOnlyList<string> allRoots,
        long thresholdBytes,
        bool dryRun,
        FolderCleanupSummary summary,
        CancellationToken cancellationToken)
    {
        var folders = new Stack<string>();
        EnqueueChildFolders(root, folders);

        while (folders.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string folder = folders.Pop();

            if (!IsStrictDescendant(root, folder) || IsLibraryRootOrAncestor(folder, allRoots))
            {
                continue;
            }

            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                long size = GetDirectorySize(folder, cancellationToken);
                if (size < thresholdBytes)
                {
                    if (dryRun)
                    {
                        summary.Items.Add(new FolderCleanupItem
                        {
                            Path = folder,
                            SizeBytes = size,
                            Status = "WouldDelete"
                        });
                    }
                    else
                    {
                        Directory.Delete(folder, recursive: true);
                        summary.Items.Add(new FolderCleanupItem
                        {
                            Path = folder,
                            SizeBytes = size,
                            Status = "Deleted"
                        });
                    }

                    continue;
                }

                EnqueueChildFolders(folder, folders);
            }
            catch (IOException ex)
            {
                summary.Items.Add(new FolderCleanupItem { Path = folder, Status = "Failed", Message = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                summary.Items.Add(new FolderCleanupItem { Path = folder, Status = "Failed", Message = ex.Message });
            }
        }
    }

    private static long GetDirectorySize(string path, CancellationToken cancellationToken)
    {
        long size = 0;
        var folders = new Stack<string>();
        folders.Push(path);

        while (folders.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string folder = folders.Pop();

            foreach (string file in Directory.EnumerateFiles(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
                {
                    size = checked(size + new FileInfo(file).Length);
                }
            }

            EnqueueChildFolders(folder, folders);
        }

        return size;
    }

    private static void EnqueueChildFolders(string path, Stack<string> folders)
    {
        foreach (string child in Directory.EnumerateDirectories(path))
        {
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
            {
                folders.Push(Path.GetFullPath(child));
            }
        }
    }

    private static bool IsLibraryRootOrAncestor(string path, IReadOnlyList<string> roots)
    {
        return roots.Any(root => PathComparer.Equals(path, root) || IsStrictDescendant(path, root));
    }

    private static bool IsStrictDescendant(string parent, string candidate)
    {
        string relative = Path.GetRelativePath(parent, candidate);
        return relative != "." &&
               !Path.IsPathRooted(relative) &&
               relative != ".." &&
               !relative.StartsWith($"..{Path.DirectorySeparatorChar}", PathComparison);
    }
}
