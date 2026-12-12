using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Cross-platform detector for hardlinks to identify actively seeded torrent files.
/// </summary>
public class HardlinkDetector : IHardlinkDetector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint dwFileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
        public uint dwVolumeSerialNumber;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint nNumberOfLinks;
        public uint nFileIndexHigh;
        public uint nFileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle hFile, out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    /// <inheritdoc />
    public int GetHardlinkCount(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return 1;
        }

        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                return GetWindowsHardlinkCount(filePath);
            }
            else
            {
                return GetUnixHardlinkCount(filePath);
            }
        }
        catch
        {
            return 1;
        }
    }

    private static int GetWindowsHardlinkCount(string filePath)
    {
        using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (GetFileInformationByHandle(fileStream.SafeFileHandle, out var info))
        {
            return (int)info.nNumberOfLinks;
        }

        return 1;
    }

    private static int GetUnixHardlinkCount(string filePath)
    {
        try
        {
            bool isMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            string args = isMac ? $"-f %l \"{filePath}\"" : $"-c %h \"{filePath}\"";

            var psi = new ProcessStartInfo("stat", args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                return 1;
            }

            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(1000);

            if (process.ExitCode == 0 && int.TryParse(output, out int count) && count > 0)
            {
                return count;
            }
        }
        catch
        {
            // Fallback gracefully
        }

        return 1;
    }

    /// <inheritdoc />
    public bool AreOnSameVolume(string sourcePath, string targetPath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(targetPath))
        {
            return false;
        }

        try
        {
            string fullSource = Path.GetFullPath(sourcePath);
            string fullTarget = Path.GetFullPath(targetPath);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string? srcRoot = Path.GetPathRoot(fullSource);
                string? dstRoot = Path.GetPathRoot(fullTarget);
                return string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase);
            }

            string? existingSource = FindExistingAncestor(fullSource);
            string? existingTarget = FindExistingAncestor(fullTarget);
            if (existingSource == null || existingTarget == null)
            {
                return false;
            }

            string? srcDev = GetUnixDeviceId(existingSource);
            string? dstDev = GetUnixDeviceId(existingTarget);
            if (srcDev != null && dstDev != null)
            {
                return string.Equals(srcDev, dstDev, StringComparison.Ordinal);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindExistingAncestor(string path)
    {
        string? current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(current) || Directory.Exists(current))
            {
                return current;
            }

            current = Path.GetDirectoryName(current);
        }

        return null;
    }

    private static string? GetUnixDeviceId(string existingPath)
    {
        try
        {
            bool isMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            var psi = new ProcessStartInfo("stat")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(isMac ? "-f" : "-c");
            psi.ArgumentList.Add(isMac ? "%d" : "%d");
            psi.ArgumentList.Add(existingPath);

            using var process = Process.Start(psi);
            if (process == null)
            {
                return null;
            }

            string output = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit(1000);

            return process.ExitCode == 0 && !string.IsNullOrEmpty(output) ? output : null;
        }
        catch
        {
            return null;
        }
    }
}
