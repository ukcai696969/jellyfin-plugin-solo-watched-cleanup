using Jellyfin.Plugin.SoloWatchedCleanup.Services;
using Jellyfin.Plugin.SoloWatchedCleanup.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.SoloWatchedCleanup;

/// <summary>
/// Registers the plugin's services (clients, cleanup service, scheduled task) with Jellyfin.
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<SonarrClient>();
        serviceCollection.AddSingleton<RadarrClient>();
        serviceCollection.AddSingleton<QBittorrentClient>();
        serviceCollection.AddSingleton<CleanupService>();
        serviceCollection.AddSingleton<IScheduledTask, WatchedCleanupTask>();
    }
}
