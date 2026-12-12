using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Renamer.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.Renamer;

/// <summary>
/// Main plugin entry point for Jellyfin Library Renamer.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// The unique plugin GUID identifier.
    /// </summary>
    public static readonly Guid PluginId = Guid.Parse("b4d1b82f-87d2-4302-8e12-881b8bb13890");

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">The server application paths.</param>
    /// <param name="xmlSerializer">The XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Library Renamer";

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <inheritdoc />
    public override string Description => "Standardizes, reorganizes, and renames media files and sidecars based on library metadata.";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = "renamer",
                DisplayName = "Library Renamer",
                EnableInMainMenu = true,
                MenuSection = "server",
                MenuIcon = "drive_file_rename_outline",
                EmbeddedResourcePath = $"{GetType().Namespace}.Web.config.html"
            },
            new PluginPageInfo
            {
                Name = "renamer.js",
                EmbeddedResourcePath = $"{GetType().Namespace}.Web.config.js"
            }
        ];
    }
}
