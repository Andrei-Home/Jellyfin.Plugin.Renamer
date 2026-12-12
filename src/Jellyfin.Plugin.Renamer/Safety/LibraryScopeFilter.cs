using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.Renamer.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.Renamer.Safety;

/// <summary>
/// Resolved library ownership context for an item.
/// </summary>
public readonly record struct ResolvedLibraryContext(Guid LibraryId, string LibraryRootPath);

/// <summary>
/// Enforces library scoping and subfolder path exclusion rules.
/// </summary>
public static class LibraryScopeFilter
{
    /// <summary>
    /// Resolves the owning library GUID and closest library root path for an item using virtual folders,
    /// collection folders, or parent hierarchy fallback.
    /// </summary>
    public static ResolvedLibraryContext ResolveLibraryContext(BaseItem item, ILibraryManager? libraryManager = null)
    {
        ArgumentNullException.ThrowIfNull(item);

        string itemPath = item.Path ?? string.Empty;

        // 1. Match against configured virtual folder locations (longest path prefix wins)
        if (libraryManager != null && !string.IsNullOrWhiteSpace(itemPath))
        {
            try
            {
                var virtualFolders = libraryManager.GetVirtualFolders();
                if (virtualFolders != null)
                {
                    string normItemPath = NormalizePathForPrefix(itemPath);
                    string? bestLocation = null;
                    Guid bestLibraryId = Guid.Empty;

                    foreach (var vf in virtualFolders)
                    {
                        if (vf.Locations == null)
                        {
                            continue;
                        }

                        _ = Guid.TryParse(vf.ItemId, out Guid vfGuid);

                        foreach (var loc in vf.Locations)
                        {
                            if (string.IsNullOrWhiteSpace(loc))
                            {
                                continue;
                            }

                            string normLoc = NormalizePathForPrefix(loc);
                            if (IsSubPathOf(normItemPath, normLoc) &&
                                (bestLocation == null || normLoc.Length > NormalizePathForPrefix(bestLocation).Length))
                            {
                                bestLocation = loc;
                                bestLibraryId = vfGuid;
                            }
                        }
                    }

                    if (bestLocation != null)
                    {
                        return new ResolvedLibraryContext(bestLibraryId, bestLocation);
                    }
                }
            }
            catch
            {
                // Fall through to collection/parent lookup
            }

            try
            {
                var collectionFolders = libraryManager.GetCollectionFolders(item);
                var firstFolder = collectionFolders?.FirstOrDefault();
                if (firstFolder != null)
                {
                    string root = !string.IsNullOrWhiteSpace(firstFolder.Path)
                        ? firstFolder.Path
                        : Path.GetDirectoryName(itemPath) ?? string.Empty;
                    return new ResolvedLibraryContext(firstFolder.Id, root);
                }
            }
            catch
            {
                // Fall through to GetTopParent fallback
            }
        }

        // 2. Fallback to BaseItem.GetTopParent() if static LibraryManager is available or parent set
        try
        {
            if (BaseItem.LibraryManager != null || item.ParentId != Guid.Empty)
            {
                var topParent = BaseItem.LibraryManager != null ? item.GetTopParent() : null;
                if (topParent != null)
                {
                    string root = !string.IsNullOrWhiteSpace(topParent.Path)
                        ? topParent.Path
                        : Path.GetDirectoryName(itemPath) ?? string.Empty;
                    return new ResolvedLibraryContext(topParent.Id, root);
                }
            }
        }
        catch
        {
            // Ignore when static BaseItem.LibraryManager is uninitialized in isolated unit tests
        }

        return new ResolvedLibraryContext(
            item.ParentId,
            Path.GetDirectoryName(itemPath) ?? string.Empty);
    }

    /// <summary>
    /// Checks whether any library is permitted by the requested target list or saved plugin configuration.
    /// </summary>
    public static bool HasAnyLibraryInScope(
        PluginConfiguration config,
        IReadOnlyList<Guid>? targetLibraryIds)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (targetLibraryIds != null)
        {
            return targetLibraryIds.Any(id => id != Guid.Empty);
        }

        return config.EnabledLibraryIds.Any(id => id != Guid.Empty && IsLibraryInScope(id, config, null, out _));
    }

    /// <summary>
    /// Checks whether the specified library ID is selected/enabled for processing.
    /// </summary>
    public static bool IsLibraryInScope(
        Guid libraryId,
        PluginConfiguration config,
        IReadOnlyList<Guid>? targetLibraryIds,
        out string? reason)
    {
        ArgumentNullException.ThrowIfNull(config);

        reason = null;

        if (libraryId == Guid.Empty)
        {
            reason = "Item does not belong to a valid library.";
            return false;
        }

        // 1. If an explicit target library list was supplied (including an empty selection), enforce it strictly
        if (targetLibraryIds != null)
        {
            if (targetLibraryIds.Count == 0)
            {
                reason = "No target libraries were selected.";
                return false;
            }

            if (!targetLibraryIds.Contains(libraryId))
            {
                reason = $"Item belongs to library {libraryId} which is not in the requested target list.";
                return false;
            }

            return true;
        }

        // 2. Otherwise enforce saved opt-in EnabledLibraryIds and per-library IsEnabled flag
        if (config.EnabledLibraryIds.Count == 0)
        {
            reason = "No libraries are enabled in plugin settings.";
            return false;
        }

        if (!config.EnabledLibraryIds.Contains(libraryId))
        {
            reason = $"Library {libraryId} is disabled in plugin settings.";
            return false;
        }

        if ((config.PerLibrarySettings.TryGetValue(libraryId.ToString(), out var libConfig) ||
             config.PerLibrarySettings.TryGetValue(libraryId.ToString("N"), out libConfig)) &&
            !libConfig.IsEnabled)
        {
            reason = "Library is marked as disabled in per-library configuration.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Checks whether an item path within a library matches any configured subfolder exclusion pattern.
    /// </summary>
    public static bool IsSubfolderExcluded(
        string itemPath,
        Guid libraryId,
        PluginConfiguration config,
        out string? reason)
    {
        ArgumentNullException.ThrowIfNull(config);

        reason = null;

        if (string.IsNullOrWhiteSpace(itemPath) || libraryId == Guid.Empty)
        {
            return false;
        }

        if (config.PerLibrarySettings.TryGetValue(libraryId.ToString(), out var libConfig) ||
            config.PerLibrarySettings.TryGetValue(libraryId.ToString("N"), out libConfig))
        {
            if (libConfig.ExcludedSubfolders != null && libConfig.ExcludedSubfolders.Count > 0)
            {
                string normPath = itemPath.Replace('\\', '/');
                foreach (var exclusion in libConfig.ExcludedSubfolders)
                {
                    if (string.IsNullOrWhiteSpace(exclusion))
                    {
                        continue;
                    }

                    string normExclusion = exclusion.Trim().Trim('/', '\\').Replace('\\', '/');
                    if (string.IsNullOrEmpty(normExclusion))
                    {
                        continue;
                    }

                    if (normPath.Contains($"/{normExclusion}/", StringComparison.OrdinalIgnoreCase) ||
                        normPath.EndsWith($"/{normExclusion}", StringComparison.OrdinalIgnoreCase))
                    {
                        reason = $"Item path matches excluded folder pattern '{exclusion}'.";
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Checks whether the specified item is permitted by the configured library scope.
    /// </summary>
    public static bool IsInScope(
        BaseItem item,
        PluginConfiguration config,
        IReadOnlyList<Guid>? targetLibraryIds,
        out string? reason)
    {
        var ctx = ResolveLibraryContext(item, null);
        return IsInScope(item, ctx.LibraryId, config, targetLibraryIds, out reason);
    }

    /// <summary>
    /// Checks whether the specified item and resolved library ID are permitted by the configured library scope.
    /// </summary>
    public static bool IsInScope(
        BaseItem item,
        Guid libraryId,
        PluginConfiguration config,
        IReadOnlyList<Guid>? targetLibraryIds,
        out string? reason)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(config);

        reason = null;

        if (string.IsNullOrWhiteSpace(item.Path))
        {
            reason = "Item has no physical path.";
            return false;
        }

        if (!IsLibraryInScope(libraryId, config, targetLibraryIds, out reason))
        {
            return false;
        }

        if (IsSubfolderExcluded(item.Path, libraryId, config, out reason))
        {
            return false;
        }

        return true;
    }

    private static string NormalizePathForPrefix(string path)
    {
        return path.Replace('\\', '/').TrimEnd('/');
    }

    private static bool IsSubPathOf(string candidatePath, string rootPath)
    {
        if (string.IsNullOrEmpty(rootPath))
        {
            return false;
        }

        if (string.Equals(candidatePath, rootPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return candidatePath.StartsWith(rootPath + "/", StringComparison.OrdinalIgnoreCase);
    }
}
