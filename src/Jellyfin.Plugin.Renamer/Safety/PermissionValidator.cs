using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Pre-checks read/write/delete permissions on source files and source/destination directories
/// without mutating disk state during dry-run previews.
/// </summary>
public static class PermissionValidator
{
    private const int WOk = 2;
    private const int XOk = 1;

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    private static extern int UnixAccess(string pathname, int mode);

    /// <summary>
    /// Validates that the source file is not read-only and that both source and destination
    /// parent directories permit write/modify operations.
    /// </summary>
    /// <param name="sourcePath">The existing source file path.</param>
    /// <param name="targetPath">The proposed destination file path.</param>
    /// <param name="reason">Outputs the failure reason when access is denied.</param>
    /// <returns>True if permissions appear sufficient; otherwise, false.</returns>
    public static bool ValidatePermissions(string sourcePath, string targetPath, out string? reason)
    {
        reason = null;

        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            reason = "Source file does not exist.";
            return false;
        }

        try
        {
            var attrs = File.GetAttributes(sourcePath);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                reason = $"Permission denied: Source file is marked read-only ('{sourcePath}').";
                return false;
            }

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var fileMode = File.GetUnixFileMode(sourcePath);
                if (fileMode == UnixFileMode.None)
                {
                    reason = $"Permission denied: Source file has no permissions ('{sourcePath}').";
                    return false;
                }
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            reason = $"Permission denied inspecting source file: {ex.Message}";
            return false;
        }
        catch (IOException ex)
        {
            reason = $"I/O error inspecting source file: {ex.Message}";
            return false;
        }

        string? sourceDir = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
        if (!string.IsNullOrEmpty(sourceDir) && !IsDirectoryWritable(sourceDir, out var srcDirReason))
        {
            reason = $"Permission denied on source directory '{sourceDir}': {srcDirReason}";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(targetPath))
        {
            string? targetAncestor = FindExistingDirectoryAncestor(Path.GetFullPath(targetPath));
            if (!string.IsNullOrEmpty(targetAncestor) && !IsDirectoryWritable(targetAncestor, out var dstDirReason))
            {
                reason = $"Permission denied on destination directory '{targetAncestor}': {dstDirReason}";
                return false;
            }
        }

        return true;
    }

    private static string? FindExistingDirectoryAncestor(string fullTargetFilePath)
    {
        string? current = Path.GetDirectoryName(fullTargetFilePath);
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(current))
            {
                return current;
            }

            current = Path.GetDirectoryName(current);
        }

        return null;
    }

    private static bool IsDirectoryWritable(string directoryPath, out string? reason)
    {
        reason = null;

        try
        {
            var dirAttrs = File.GetAttributes(directoryPath);

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var mode = File.GetUnixFileMode(directoryPath);
                const UnixFileMode anyWrite = UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;
                if ((mode & anyWrite) == 0)
                {
                    reason = "Directory has no write permission bits.";
                    return false;
                }

                if (UnixAccess(directoryPath, WOk | XOk) != 0)
                {
                    reason = "Current process lacks write/traverse permission.";
                    return false;
                }
            }
            else if ((dirAttrs & FileAttributes.ReadOnly) != 0)
            {
                // Note: On Windows, FileAttributes.ReadOnly on folders can be set for shell customization,
                // so only treat it as restricted if directory enumeration fails.
                using var enumerator = Directory.EnumerateFileSystemEntries(directoryPath).GetEnumerator();
                _ = enumerator.MoveNext();
            }

            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            reason = ex.Message;
            return false;
        }
        catch (IOException ex)
        {
            reason = ex.Message;
            return false;
        }
    }
}
