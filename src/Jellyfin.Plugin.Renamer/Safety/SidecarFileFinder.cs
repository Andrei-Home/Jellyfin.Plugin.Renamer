using System;
using System.Collections.Generic;
using System.IO;

namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Represents a discovered sidecar file associated with a primary media file.
/// </summary>
public record SidecarFileInfo(string FullPath, string RelativeSuffix);

/// <summary>
/// Discovers subtitles, NFO files, and artwork associated with a media file.
/// </summary>
public static class SidecarFileFinder
{
    private static readonly string[] StandardArtworkNames =
    {
        "poster", "folder", "cover", "fanart", "backdrop", "banner", "logo", "clearart", "disc", "landscape"
    };

    /// <summary>
    /// Finds all sidecar files associated with the specified media file.
    /// </summary>
    /// <param name="mediaFilePath">The path to the primary media file.</param>
    /// <param name="allowedExtensions">The configured list of sidecar extensions or suffixes.</param>
    /// <returns>A list of discovered <see cref="SidecarFileInfo"/> records.</returns>
    public static IReadOnlyList<SidecarFileInfo> FindSidecars(string mediaFilePath, IReadOnlyCollection<string> allowedExtensions)
    {
        if (string.IsNullOrWhiteSpace(mediaFilePath) || !File.Exists(mediaFilePath))
        {
            return Array.Empty<SidecarFileInfo>();
        }

        string? directory = Path.GetDirectoryName(mediaFilePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return Array.Empty<SidecarFileInfo>();
        }

        string baseFileName = Path.GetFileNameWithoutExtension(mediaFilePath);
        var sidecars = new List<SidecarFileInfo>();

        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (string.Equals(file, mediaFilePath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fileName = Path.GetFileName(file);

            // 1. Files starting with media base name (e.g. "Movie.en.srt", "Movie-thumb.jpg", "Movie.nfo")
            if (fileName.StartsWith(baseFileName, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = fileName.Substring(baseFileName.Length);
                if (IsMatchingSidecarExtension(suffix, allowedExtensions))
                {
                    sidecars.Add(new SidecarFileInfo(file, suffix));
                    continue;
                }
            }

            // 2. Standalone artwork/metadata in single-item directories (e.g. "movie.nfo", "poster.jpg")
            string lowerNameWithoutExt = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            string ext = Path.GetExtension(file).ToLowerInvariant();

            if (lowerNameWithoutExt == "movie" && (ext == ".nfo" || ext == ".xml"))
            {
                sidecars.Add(new SidecarFileInfo(file, ext));
            }
        }

        return sidecars;
    }

    private static bool IsMatchingSidecarExtension(string suffix, IReadOnlyCollection<string> allowedExtensions)
    {
        if (string.IsNullOrEmpty(suffix))
        {
            return false;
        }

        string lowerSuffix = suffix.ToLowerInvariant();

        foreach (var allowed in allowedExtensions)
        {
            if (lowerSuffix.EndsWith(allowed.ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
