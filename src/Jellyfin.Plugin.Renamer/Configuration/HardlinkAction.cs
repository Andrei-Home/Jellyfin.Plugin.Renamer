namespace Jellyfin.Plugin.Renamer.Configuration;

/// <summary>
/// Specifies the action to take when a media file has multiple hardlinks (e.g. actively seeded torrents).
/// </summary>
public enum HardlinkAction
{
    /// <summary>
    /// Log a warning and skip renaming or moving the file.
    /// </summary>
    WarnAndSkip = 0,

    /// <summary>
    /// Silently skip the file.
    /// </summary>
    Skip = 1,

    /// <summary>
    /// Allow rename/move only if within the same filesystem mount so the hardlink is preserved.
    /// </summary>
    RenameInPlace = 2
}
