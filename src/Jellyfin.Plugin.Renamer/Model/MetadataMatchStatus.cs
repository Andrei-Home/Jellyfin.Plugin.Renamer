namespace Jellyfin.Plugin.Renamer.Model;

/// <summary>
/// Status of an item's external metadata match.
/// </summary>
public enum MetadataMatchStatus
{
    /// <summary>
    /// Item has at least one valid external provider ID (IMDb, TMDb, TVDb).
    /// </summary>
    Matched = 0,

    /// <summary>
    /// Item has no recognized external provider IDs.
    /// </summary>
    Unmatched = 1,

    /// <summary>
    /// Metadata is still pending or incomplete.
    /// </summary>
    Pending = 2
}
