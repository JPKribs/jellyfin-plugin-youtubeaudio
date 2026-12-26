using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services.Playlists;
using Jellyfin.Plugin.YouTubeAudio.Services.Videos;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.YouTubeAudio.Services;

/// <summary>
/// Imports each song and video as soon as it is downloaded, for the kinds Settings does that for. One that cannot be
/// imported, such as a duplicate that is not replaced, waits in Import.
/// </summary>
public sealed class AutoImportService : IHostedService
{
    private readonly QueueDatabaseProvider _dbProvider;
    private readonly DownloadService _downloadService;
    private readonly VideoImportService _videoImportService;
    private readonly LibraryService _libraryService;
    private readonly PlaylistSyncService _playlistSyncService;
    private readonly ILogger<AutoImportService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AutoImportService"/> class.
    /// </summary>
    /// <param name="dbProvider">Says who queued an item.</param>
    /// <param name="downloadService">Says when a download is complete, and imports songs.</param>
    /// <param name="videoImportService">Imports videos.</param>
    /// <param name="libraryService">Has Jellyfin scan what was imported.</param>
    /// <param name="playlistSyncService">Adds imported songs to the playlists waiting for them.</param>
    /// <param name="logger">The logger.</param>
    public AutoImportService(
        QueueDatabaseProvider dbProvider,
        DownloadService downloadService,
        VideoImportService videoImportService,
        LibraryService libraryService,
        PlaylistSyncService playlistSyncService,
        ILogger<AutoImportService> logger)
    {
        _dbProvider = dbProvider;
        _downloadService = downloadService;
        _videoImportService = videoImportService;
        _libraryService = libraryService;
        _playlistSyncService = playlistSyncService;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _downloadService.Downloaded = ImportAsync;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _downloadService.Downloaded = null;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns whether Settings imports a download by itself. An approved user's downloads follow a setting of their own.
    /// </summary>
    /// <param name="config">The settings.</param>
    /// <param name="kind">Audio or video.</param>
    /// <param name="fromUser">Whether an approved user queued it.</param>
    internal static bool ShouldImport(PluginConfiguration config, MediaKind kind, bool fromUser)
        => (kind, fromUser) switch
        {
            (MediaKind.Video, true) => config.AutoImportUserVideo,
            (MediaKind.Video, false) => config.AutoImportVideo,
            (_, true) => config.AutoImportUserAudio,
            _ => config.AutoImportAudio
        };

    /// <summary>
    /// Imports one finished download when Settings says so.
    /// </summary>
    /// <param name="item">The queue item.</param>
    /// <returns>A task.</returns>
    internal async Task ImportAsync(QueueItem item)
    {
        var config = Plugin.Instance?.Configuration;
        if (config == null || !ShouldImport(config, item.Kind, _dbProvider.Database.IsFromUser(item.Id)))
        {
            return;
        }

        // A file being moved is always finished, so nothing here is cancelled.
        var result = item.Kind == MediaKind.Video
            ? await _videoImportService.ImportAsync([item.Id], null, CancellationToken.None).ConfigureAwait(false)
            : await _downloadService.ImportToLibraryAsync([item.Id], CancellationToken.None).ConfigureAwait(false);
        foreach (var error in result.Errors)
        {
            _logger.LogWarning("Could not import {Id}, so it waits in Import: {Error}", item.Id, error);
        }

        if (result.ChangedPaths.Count == 0)
        {
            return;
        }

        _libraryService.RefreshPaths(result.ChangedPaths);
        if (item.Kind == MediaKind.Audio)
        {
            // The scan's ItemAdded events trigger the playlist sync; this is the fallback.
            _playlistSyncService.RequestSync(TimeSpan.FromMinutes(2));
        }
    }
}
