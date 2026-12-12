using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Xml.Serialization;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Renamer.Configuration;

/// <summary>
/// Configuration for the Jellyfin Library Renamer plugin.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        SidecarExtensions = new List<string>
        {
            ".srt", ".sub", ".idx", ".ass", ".ssa", ".vtt",
            ".nfo", ".xml",
            "-thumb.jpg", "-poster.jpg", "-fanart.jpg", ".tbn"
        };
    }

    /// <summary>
    /// Gets or sets the list of library IDs enabled for processing.
    /// </summary>
    public List<Guid> EnabledLibraryIds { get; set; } = new();

    /// <summary>
    /// Gets or sets per-library configuration overrides keyed by library Guid string.
    /// </summary>
    [XmlIgnore]
    public Dictionary<string, LibraryConfiguration> PerLibrarySettings { get; set; } = new();

    /// <summary>
    /// Gets or sets the XML-serializable representation of <see cref="PerLibrarySettings"/> for Jellyfin XML persistence.
    /// </summary>
    [JsonIgnore]
    public LibrarySettingXmlCollection SerializableLibrarySettings
    {
        get => new(PerLibrarySettings);
        set
        {
            PerLibrarySettings = new Dictionary<string, LibraryConfiguration>();
            if (value == null)
            {
                return;
            }

            foreach (var entry in value)
            {
                if (!string.IsNullOrWhiteSpace(entry.LibraryId))
                {
                    PerLibrarySettings[entry.LibraryId] = entry.Settings ?? new LibraryConfiguration();
                }
            }
        }
    }

    /// <summary>
    /// Gets or sets the default template for movie files.
    /// </summary>
    public string MovieFileTemplate { get; set; } = "{Title} ({Year}) [{Resolution}]";

    /// <summary>
    /// Gets or sets the default template for movie parent folders.
    /// </summary>
    public string MovieFolderTemplate { get; set; } = "{Title} ({Year})";

    /// <summary>
    /// Gets or sets the default template for TV episode files.
    /// </summary>
    public string EpisodeFileTemplate { get; set; } = "{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle} [{Resolution}]";

    /// <summary>
    /// Gets or sets the default template for TV series parent folders.
    /// </summary>
    public string SeriesFolderTemplate { get; set; } = "{SeriesName} ({Year})";

    /// <summary>
    /// Gets or sets the default template for TV season folders.
    /// </summary>
    public string SeasonFolderTemplate { get; set; } = "Season {SeasonNumber:00}";

    /// <summary>
    /// Gets or sets a value indicating whether movie container folders are renamed.
    /// </summary>
    public bool EnableMovieFolderRenaming { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether series container folders are renamed.
    /// </summary>
    public bool EnableSeriesFolderRenaming { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether season subfolders are renamed.
    /// </summary>
    public bool EnableSeasonFolderRenaming { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether items without external metadata match (IMDb/TMDb/TVDb) are skipped.
    /// </summary>
    public bool RequireMetadataMatch { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether files currently in active playback/transcode sessions are skipped.
    /// </summary>
    public bool EnableActivePlaybackGuard { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether media items are automatically renamed upon ingestion/update.
    /// </summary>
    public bool EnableRealtimeRenaming { get; set; } = false;

    /// <summary>
    /// Gets or sets the debounce delay in seconds before an event-driven rename is processed.
    /// </summary>
    public int RealtimeDebounceSeconds { get; set; } = 20;

    /// <summary>
    /// Gets or sets the action to take when a file has multiple hardlinks.
    /// </summary>
    public HardlinkAction HardlinkAction { get; set; } = HardlinkAction.WarnAndSkip;

    /// <summary>
    /// Gets or sets how many days transaction journal entries are retained.
    /// </summary>
    public int JournalRetentionDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets the replacement string for OS-illegal filename characters.
    /// </summary>
    public string IllegalCharacterReplacement { get; set; } = "-";

    /// <summary>
    /// Gets or sets the replacement string for whitespace characters, or null/empty to preserve spaces.
    /// </summary>
    public string SpaceReplacement { get; set; } = " ";

    /// <summary>
    /// Gets or sets file extensions treated as sidecars to primary media files.
    /// </summary>
    public List<string> SidecarExtensions { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether dry-run is the default execution mode.
    /// </summary>
    public bool DefaultDryRun { get; set; } = true;
}
