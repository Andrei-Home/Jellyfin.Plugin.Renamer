using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Renamer.Engine;

/// <summary>
/// Provides cross-platform file and folder path sanitization.
/// </summary>
public static class PathSanitizer
{
    private static readonly Regex DuplicateEnclosedYearRegex = new(
        @"[\(\[](?<year>(?:19|20)\d{2})[\)\]](?:[\s._\-]*[\(\[]\k<year>[\)\]])+",
        RegexOptions.Compiled);

    private static readonly HashSet<char> InvalidChars = new(
        Path.GetInvalidFileNameChars()
            .Concat(new[] { ':', '*', '?', '"', '<', '>', '|', '/', '\\' }));

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private const int MaxComponentLength = 255;

    /// <summary>
    /// Default cross-platform safe full path length limit (Windows MAX_PATH compatibility).
    /// </summary>
    public const int DefaultMaxPathLength = 260;

    /// <summary>
    /// Sanitizes a file or directory name component, replacing invalid characters and handling OS reserved names.
    /// </summary>
    /// <param name="name">The file or folder name.</param>
    /// <param name="replacement">The replacement character/string for invalid characters.</param>
    /// <returns>A sanitized component name safe for all supported operating systems.</returns>
    public static string SanitizeComponentName(string name, string replacement = "-")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (InvalidChars.Contains(c))
            {
                if (!string.IsNullOrEmpty(replacement))
                {
                    sb.Append(replacement);
                }
            }
            else
            {
                sb.Append(c);
            }
        }

        string sanitized = CollapseDuplicateYears(sb.ToString()).Trim(' ', '.', '-', '_');

        // Check Windows reserved names
        if (ReservedNames.Contains(sanitized))
        {
            sanitized = $"_{sanitized}";
        }

        if (string.IsNullOrEmpty(sanitized))
        {
            sanitized = "unnamed";
        }

        // Enforce maximum file component length (chars and UTF-8 bytes for Linux 255-byte NAME_MAX)
        sanitized = TruncateToUtf8ByteLimit(sanitized, MaxComponentLength).Trim(' ', '.');

        return sanitized;
    }

    /// <summary>
    /// Sanitizes a full filename including extension.
    /// </summary>
    /// <param name="fileName">The complete filename (e.g. "Movie: Title (2024).mkv").</param>
    /// <param name="replacement">The replacement character/string for invalid characters.</param>
    /// <returns>A sanitized filename safe for all file systems.</returns>
    public static string SanitizeFileName(string fileName, string replacement = "-")
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        string extension = Path.GetExtension(fileName);
        string nameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);

        string sanitizedName = SanitizeComponentName(nameWithoutExtension, replacement);
        string sanitizedExt = SanitizeComponentName(extension.TrimStart('.'), string.Empty);

        if (string.IsNullOrEmpty(sanitizedExt))
        {
            return sanitizedName;
        }

        // Ensure total length doesn't exceed MaxComponentLength in chars or UTF-8 bytes
        int extBytes = Encoding.UTF8.GetByteCount(sanitizedExt) + 1;
        int maxNameBytes = MaxComponentLength - extBytes;
        if (maxNameBytes > 0)
        {
            sanitizedName = TruncateToUtf8ByteLimit(sanitizedName, maxNameBytes).Trim(' ', '.');
        }

        return $"{sanitizedName}.{sanitizedExt}";
    }

    /// <summary>
    /// Fits a combined directory and filename within a maximum path length by truncating the filename stem
    /// while preserving the extension (or multi-part sidecar suffix) if enough space remains.
    /// </summary>
    /// <param name="directory">The target directory path.</param>
    /// <param name="fileName">The sanitized target filename.</param>
    /// <param name="preserveSuffix">Optional suffix (such as ".en.srt") to preserve intact; defaults to file extension.</param>
    /// <param name="maxPathLength">The maximum total path character length (default 260).</param>
    /// <returns>The full combined path, truncated if feasible.</returns>
    public static string CombineWithinMaxPath(
        string directory,
        string fileName,
        string? preserveSuffix = null,
        int maxPathLength = DefaultMaxPathLength)
    {
        string combined = Path.Combine(directory, fileName);
        if (maxPathLength <= 0 || combined.Length <= maxPathLength)
        {
            return combined;
        }

        string suffix = !string.IsNullOrEmpty(preserveSuffix)
            ? preserveSuffix
            : Path.GetExtension(fileName);

        string stem = fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && suffix.Length < fileName.Length
            ? fileName.Substring(0, fileName.Length - suffix.Length)
            : Path.GetFileNameWithoutExtension(fileName);

        int separatorLen = directory.EndsWith(Path.DirectorySeparatorChar) || directory.EndsWith(Path.AltDirectorySeparatorChar) ? 0 : 1;
        int availableForStem = maxPathLength - directory.Length - separatorLen - suffix.Length;

        if (availableForStem < 4)
        {
            // Directory itself consumes practically the entire path budget; return combined so CollisionDetector rejects it cleanly.
            return combined;
        }

        string truncatedStem = stem.Substring(0, Math.Min(stem.Length, availableForStem)).Trim(' ', '.', '-', '_');
        if (string.IsNullOrEmpty(truncatedStem))
        {
            truncatedStem = stem.Substring(0, Math.Min(stem.Length, availableForStem));
        }

        return Path.Combine(directory, truncatedStem + suffix);
    }

    private static string TruncateToUtf8ByteLimit(string input, int maxBytes)
    {
        if (string.IsNullOrEmpty(input) || maxBytes <= 0)
        {
            return string.Empty;
        }

        if (input.Length <= maxBytes && Encoding.UTF8.GetByteCount(input) <= maxBytes)
        {
            return input;
        }

        int currentBytes = 0;
        int charIndex = 0;
        foreach (var rune in input.EnumerateRunes())
        {
            int runeBytes = rune.Utf8SequenceLength;
            if (currentBytes + runeBytes > maxBytes || charIndex + rune.Utf16SequenceLength > maxBytes)
            {
                break;
            }

            currentBytes += runeBytes;
            charIndex += rune.Utf16SequenceLength;
        }

        return input.Substring(0, charIndex);
    }

    /// <summary>
    /// Collapses consecutive duplicate 4-digit year tags such as "(2008) (2008)" or "[2008] (2008)" into a single tag.
    /// </summary>
    /// <param name="input">The string to normalize.</param>
    /// <returns>The string with consecutive duplicate enclosed years collapsed.</returns>
    public static string CollapseDuplicateYears(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        return DuplicateEnclosedYearRegex.Replace(input, static match =>
        {
            string year = match.Groups["year"].Value;
            return match.Value.Contains('(') ? $"({year})" : $"[{year}]";
        });
    }

    /// <summary>
    /// Sanitizes relative multi-segment folder paths (e.g. "Show Name / Season 01").
    /// </summary>
    /// <param name="relativePath">The relative path consisting of one or more directory segments.</param>
    /// <param name="replacement">The replacement character/string for invalid characters.</param>
    /// <returns>A clean relative path with sanitized segments.</returns>
    public static string SanitizeRelativePath(string relativePath, string replacement = "-")
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return string.Empty;
        }

        string[] segments = relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        var sanitizedSegments = new List<string>(segments.Length);

        foreach (var seg in segments)
        {
            string cleanSeg = SanitizeComponentName(seg, replacement);
            if (!string.IsNullOrEmpty(cleanSeg))
            {
                sanitizedSegments.Add(cleanSeg);
            }
        }

        return string.Join(Path.DirectorySeparatorChar.ToString(), sanitizedSegments);
    }
}
