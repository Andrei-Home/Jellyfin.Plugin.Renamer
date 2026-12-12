using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Renamer.Configuration;

/// <summary>
/// Per-library configuration settings and overrides.
/// </summary>
public class LibraryConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether this library is enabled for renaming.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether this library runs in dry-run mode only.
    /// </summary>
    public bool DryRunOnly { get; set; }

    /// <summary>
    /// Gets or sets subfolder or relative path blacklist patterns to exclude from renaming.
    /// </summary>
    public List<string> ExcludedSubfolders { get; set; } = new();

    /// <summary>
    /// Gets or sets an optional custom movie file template override for this library.
    /// </summary>
    public string? CustomMovieFileTemplate { get; set; }

    /// <summary>
    /// Gets or sets an optional custom series/episode file template override for this library.
    /// </summary>
    public string? CustomEpisodeFileTemplate { get; set; }

    /// <summary>
    /// Gets or sets an optional custom folder template override for this library.
    /// </summary>
    public string? CustomFolderTemplate { get; set; }
}
