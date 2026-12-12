using System;
using System.Collections.Generic;
using System.IO;
using Jellyfin.Plugin.Renamer.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.Renamer.Engine;

/// <summary>
/// Result of folder restructuring calculation.
/// </summary>
public record FolderPlan(string TargetDirectory, bool RequiresFolderCreation);

/// <summary>
/// Computes target directory paths for movies, series, and seasons based on configured templates.
/// </summary>
public static class FolderRestructurePlanner
{
    /// <summary>
    /// Computes the target destination directory for the media item.
    /// </summary>
    /// <param name="item">The Jellyfin library item.</param>
    /// <param name="tokens">Resolved metadata tokens.</param>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="libraryRootPath">The root directory path of the library holding this item.</param>
    /// <returns>A <see cref="FolderPlan"/> with the target directory.</returns>
    public static FolderPlan PlanTargetDirectory(
        BaseItem item,
        IReadOnlyDictionary<string, string> tokens,
        PluginConfiguration config,
        string libraryRootPath,
        LibraryConfiguration? libraryOverride = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(libraryRootPath);

        string currentFilePath = item.Path ?? string.Empty;
        string currentDirectory = Path.GetDirectoryName(currentFilePath) ?? libraryRootPath;

        if (item is Movie)
        {
            if (!config.EnableMovieFolderRenaming)
            {
                return new FolderPlan(currentDirectory, false);
            }

            string folderTemplate = !string.IsNullOrWhiteSpace(libraryOverride?.CustomFolderTemplate)
                ? libraryOverride.CustomFolderTemplate
                : config.MovieFolderTemplate;

            string formattedRelative = FormatFolderTemplate(folderTemplate, tokens, config.SpaceReplacement);
            string sanitizedRelative = PathSanitizer.SanitizeRelativePath(formattedRelative, config.IllegalCharacterReplacement);

            string targetDir = string.IsNullOrEmpty(sanitizedRelative)
                ? libraryRootPath
                : Path.Combine(libraryRootPath, sanitizedRelative);
            bool requiresCreation = !Directory.Exists(targetDir);

            return new FolderPlan(targetDir, requiresCreation);
        }

        if (item is Episode)
        {
            if (!config.EnableSeriesFolderRenaming && !config.EnableSeasonFolderRenaming)
            {
                return new FolderPlan(currentDirectory, false);
            }

            var seriesTokens = WithSeriesYearAsYear(tokens);

            if (!string.IsNullOrWhiteSpace(libraryOverride?.CustomFolderTemplate))
            {
                string customRelative = FormatFolderTemplate(libraryOverride.CustomFolderTemplate, seriesTokens, config.SpaceReplacement);
                string sanitizedCustom = PathSanitizer.SanitizeRelativePath(customRelative, config.IllegalCharacterReplacement);
                string customTarget = Path.Combine(libraryRootPath, sanitizedCustom);
                return new FolderPlan(customTarget, !Directory.Exists(customTarget));
            }

            string seriesSegment;
            if (config.EnableSeriesFolderRenaming)
            {
                string seriesFolder = TemplateFormatter.Format(config.SeriesFolderTemplate, seriesTokens, config.SpaceReplacement);
                seriesSegment = PathSanitizer.SanitizeRelativePath(seriesFolder, config.IllegalCharacterReplacement);
            }
            else
            {
                seriesSegment = ExtractCurrentSeriesFolderName(currentDirectory, libraryRootPath);
            }

            if (!config.EnableSeasonFolderRenaming)
            {
                string currentLeaf = Path.GetFileName(currentDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                bool currentlyInSubfolder = !PathsEqual(currentDirectory, libraryRootPath) &&
                                            !PathsEqual(Path.GetDirectoryName(currentDirectory) ?? string.Empty, libraryRootPath);
                string targetNoSeasonRename = currentlyInSubfolder && !string.IsNullOrEmpty(currentLeaf)
                    ? Path.Combine(libraryRootPath, seriesSegment, currentLeaf)
                    : Path.Combine(libraryRootPath, seriesSegment);
                return new FolderPlan(targetNoSeasonRename, !Directory.Exists(targetNoSeasonRename));
            }

            string seasonFolder = TemplateFormatter.Format(config.SeasonFolderTemplate, tokens, config.SpaceReplacement);
            string sanitizedSeason = PathSanitizer.SanitizeRelativePath(seasonFolder, config.IllegalCharacterReplacement);

            string targetDir = Path.Combine(libraryRootPath, seriesSegment, sanitizedSeason);
            bool requiresCreation = !Directory.Exists(targetDir);

            return new FolderPlan(targetDir, requiresCreation);
        }

        return new FolderPlan(currentDirectory, false);
    }

    private static string FormatFolderTemplate(
        string folderTemplate,
        IReadOnlyDictionary<string, string> tokens,
        string? spaceReplacement)
    {
        string[] segments = folderTemplate.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var formatted = new List<string>(segments.Length);
        foreach (var seg in segments)
        {
            string part = TemplateFormatter.Format(seg, tokens, spaceReplacement);
            if (!string.IsNullOrEmpty(part))
            {
                formatted.Add(part);
            }
        }

        return string.Join(Path.DirectorySeparatorChar.ToString(), formatted);
    }

    private static IReadOnlyDictionary<string, string> WithSeriesYearAsYear(IReadOnlyDictionary<string, string> tokens)
    {
        if (!tokens.TryGetValue("SeriesYear", out var seriesYear) || string.IsNullOrWhiteSpace(seriesYear))
        {
            return tokens;
        }

        var copy = new Dictionary<string, string>(tokens, StringComparer.OrdinalIgnoreCase)
        {
            ["Year"] = seriesYear
        };
        return copy;
    }

    private static string ExtractCurrentSeriesFolderName(string currentDirectory, string libraryRootPath)
    {
        string fullCurrent = Path.GetFullPath(currentDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullRoot = Path.GetFullPath(libraryRootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (fullCurrent.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            string relative = fullCurrent.Substring(fullRoot.Length + 1);
            int sepIdx = relative.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            return sepIdx > 0 ? relative.Substring(0, sepIdx) : relative;
        }

        return Path.GetFileName(fullCurrent);
    }

    private static bool PathsEqual(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return false;
        }

        string normA = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string normB = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
    }
}
