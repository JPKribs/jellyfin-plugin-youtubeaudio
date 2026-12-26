using Jellyfin.Plugin.YouTubeAudio.Services;
using Jellyfin.Plugin.YouTubeAudio.Services.Catalog;
using Jellyfin.Plugin.YouTubeAudio.Services.Playlists;
using Jellyfin.Plugin.YouTubeAudio.Services.Videos;
using Jellyfin.Plugin.YouTubeAudio.Services.Watches;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.YouTubeAudio;

/// <summary>
/// Registers plugin services with the Jellyfin DI container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        // Singleton: database provider (lazy-creates SQLite DB)
        serviceCollection.AddSingleton<QueueDatabaseProvider>();

        // Singleton: Apple catalog lookups (rate-limited, cached for the server's lifetime)
        serviceCollection.AddSingleton<AppleCatalogClient>();

        // Singleton: download service (owns SemaphoreSlim for download serialization)
        serviceCollection.AddSingleton<DownloadService>();

        // Singleton: edits and imports downloaded videos (one import at a time)
        serviceCollection.AddSingleton<VideoImportService>();

        // Singleton: checks the watched playlists (one check at a time)
        serviceCollection.AddSingleton<PlaylistWatchService>();

        // Imports finished downloads for the kinds Settings does that for
        serviceCollection.AddHostedService<AutoImportService>();

        // Removes leftover cache files once at startup
        serviceCollection.AddHostedService<CacheCleanupService>();

        // Playlist export formats. Add a source here to support another service's exports.
        serviceCollection.AddSingleton<IPlaylistSource, AppleMusicPlaylistSource>();
        serviceCollection.AddSingleton<IPlaylistSource, AppleMusicLibrarySource>();
        serviceCollection.AddSingleton<IPlaylistSource, SpotifyPlaylistSource>();
        serviceCollection.AddSingleton<PlaylistImportService>();

        // Singleton: stateless library queries, shared with the playlist sync service
        serviceCollection.AddSingleton<LibraryService>();

        // Fills imported playlists as their songs reach the library (listens to library scans)
        serviceCollection.AddSingleton<PlaylistSyncService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<PlaylistSyncService>());
    }
}
