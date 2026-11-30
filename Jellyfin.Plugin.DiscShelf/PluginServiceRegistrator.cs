using Jellyfin.Plugin.DiscShelf.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.DiscShelf;

/// <summary>
/// Registers the plugin's services with the Jellyfin DI container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ShelfStore>();
        serviceCollection.AddSingleton<TmdbClient>();
        serviceCollection.AddSingleton<PlaceholderVideoGenerator>();
        serviceCollection.AddSingleton<RentalStore>();
        serviceCollection.AddSingleton<DiscShelfManager>();
        serviceCollection.AddSingleton<RentalManager>();
        serviceCollection.AddSingleton<TrailerService>();
        serviceCollection.AddSingleton<WebCheckService>();
        serviceCollection.AddTransient<IStartupFilter, WebClientInjectionStartupFilter>();
    }
}
