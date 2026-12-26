using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Services.Watches;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Tasks;
using Siphonophore.Stolon;

namespace Jellyfin.Plugin.YouTubeAudio.Tasks;

/// <summary>
/// Looks for new videos in the watched playlists and downloads them. It runs once a day.
/// </summary>
public sealed class WatchPlaylistsTask : PluginScheduledTask
{
    private readonly PlaylistWatchService _watches;
    private readonly IServerConfigurationManager _serverConfig;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchPlaylistsTask"/> class.
    /// </summary>
    /// <param name="watches">Checks the playlists.</param>
    /// <param name="serverConfig">Gives the server's language for the task's name.</param>
    public WatchPlaylistsTask(PlaylistWatchService watches, IServerConfigurationManager serverConfig)
    {
        _watches = watches;
        _serverConfig = serverConfig;
    }

    /// <inheritdoc />
    public override string Name => StolonTranslations.Get(TranslationKeys.TaskWatchPlaylists, StolonTranslations.ServerLanguage(_serverConfig));

    /// <inheritdoc />
    public override string Key => "YouTubeWatchPlaylists";

    /// <inheritdoc />
    public override string Description => StolonTranslations.Get(TranslationKeys.TaskWatchPlaylistsDescription, StolonTranslations.ServerLanguage(_serverConfig));

    /// <inheritdoc />
    public override string Category => StolonTranslations.Get(TranslationKeys.TasksMaintenanceCategory, StolonTranslations.ServerLanguage(_serverConfig));

    /// <inheritdoc />
    public override Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) => _watches.CheckAllAsync(progress, cancellationToken);

    /// <inheritdoc />
    public override IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return EveryInterval(TimeSpan.FromHours(24));
    }
}
