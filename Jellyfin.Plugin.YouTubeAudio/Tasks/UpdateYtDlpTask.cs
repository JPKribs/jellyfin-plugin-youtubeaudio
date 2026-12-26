using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Services;
using MediaBrowser.Controller.Configuration;
using Siphonophore.Stolon;

namespace Jellyfin.Plugin.YouTubeAudio.Tasks;

/// <summary>
/// Updates yt-dlp and Deno, after any running downloads. It has no schedule until someone gives it one.
/// </summary>
public sealed class UpdateYtDlpTask : PluginScheduledTask
{
    private readonly DownloadService _downloadService;
    private readonly IServerConfigurationManager _serverConfig;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateYtDlpTask"/> class.
    /// </summary>
    /// <param name="downloadService">Updates yt-dlp.</param>
    /// <param name="serverConfig">Gives the server's language for the task's name.</param>
    public UpdateYtDlpTask(DownloadService downloadService, IServerConfigurationManager serverConfig)
    {
        _downloadService = downloadService;
        _serverConfig = serverConfig;
    }

    /// <inheritdoc />
    public override string Name => StolonTranslations.Get(TranslationKeys.ButtonUpdateYtDlp, StolonTranslations.ServerLanguage(_serverConfig));

    /// <inheritdoc />
    public override string Key => "YouTubeUpdateYtDlp";

    /// <inheritdoc />
    public override string Description => StolonTranslations.Get(TranslationKeys.TaskUpdateYtDlpDescription, StolonTranslations.ServerLanguage(_serverConfig));

    /// <inheritdoc />
    public override string Category => StolonTranslations.Get(TranslationKeys.TasksMaintenanceCategory, StolonTranslations.ServerLanguage(_serverConfig));

    /// <inheritdoc />
    public override Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => _downloadService.UpdateYtDlpAsync(null, true, cancellationToken);
}
