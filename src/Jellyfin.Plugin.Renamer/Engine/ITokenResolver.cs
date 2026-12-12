using System.Collections.Generic;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.Renamer.Engine;

/// <summary>
/// Resolves metadata tokens from Jellyfin library items.
/// </summary>
public interface ITokenResolver
{
    /// <summary>
    /// Resolves metadata tokens for the specified item into a key-value dictionary.
    /// </summary>
    /// <param name="item">The Jellyfin library item.</param>
    /// <returns>A dictionary of token names and resolved string values.</returns>
    IReadOnlyDictionary<string, string> ResolveTokens(BaseItem item);
}
