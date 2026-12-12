namespace Jellyfin.Plugin.Renamer.Model;

/// <summary>
/// Type of rename or reorganization operation.
/// </summary>
public enum RenameOperationType
{
    /// <summary>
    /// Primary video or audio media file.
    /// </summary>
    MediaFile = 0,

    /// <summary>
    /// Associated sidecar file (subtitle, NFO, artwork).
    /// </summary>
    SidecarFile = 1,

    /// <summary>
    /// Parent movie or TV series/season directory.
    /// </summary>
    ParentFolder = 2
}
