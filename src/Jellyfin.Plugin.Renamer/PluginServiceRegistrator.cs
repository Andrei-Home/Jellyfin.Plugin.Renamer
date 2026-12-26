using System.IO;
using Jellyfin.Plugin.Renamer.Engine;
using Jellyfin.Plugin.Renamer.Safety;
using Jellyfin.Plugin.Renamer.Services;
using Jellyfin.Plugin.Renamer.Storage;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Renamer;

/// <summary>
/// Registers plugin services, SQLite journal storage, and background event watchers into Jellyfin's DI container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<SqliteJournalManager>(sp =>
        {
            var appPaths = sp.GetRequiredService<IServerApplicationPaths>();
            string dbPath = Path.Combine(appPaths.DataPath, "renamer-journal.db");
            return new SqliteJournalManager(dbPath);
        });

        serviceCollection.AddSingleton<ITokenResolver, TokenResolver>();
        serviceCollection.AddSingleton<IHardlinkDetector, HardlinkDetector>();
        serviceCollection.AddSingleton<RenamerStatusTracker>();
        serviceCollection.AddSingleton<FolderCleanupService>();
        serviceCollection.AddSingleton<RenameEngineService>();
        serviceCollection.AddHostedService<LibraryEventWatcher>();
    }
}
