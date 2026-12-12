namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Interface for detecting file hardlinks across platforms.
/// </summary>
public interface IHardlinkDetector
{
    /// <summary>
    /// Gets the number of hardlinks pointing to the specified file.
    /// </summary>
    /// <param name="filePath">The physical path to the file.</param>
    /// <returns>The number of hardlinks (1 for a normal unlinked file, >1 if linked).</returns>
    int GetHardlinkCount(string filePath);

    /// <summary>
    /// Determines whether the source path and target path reside on the same filesystem mount or volume,
    /// allowing an in-place rename without breaking hardlinks.
    /// </summary>
    /// <param name="sourcePath">The existing source file path.</param>
    /// <param name="targetPath">The proposed destination file path.</param>
    /// <returns>True if both paths reside on the same filesystem mount/volume; otherwise, false.</returns>
    bool AreOnSameVolume(string sourcePath, string targetPath);
}
