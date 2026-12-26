using System;
using System.Collections.Generic;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Siphonophore.Stolon;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.YouTubeAudio;

/// <summary>
/// Main plugin entry point for the YouTube plugin.
/// </summary>
public class Plugin : PluginBase<Plugin, PluginConfiguration>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">The application paths.</param>
    /// <param name="xmlSerializer">The XML serializer.</param>
    /// <param name="logger">The logger.</param>
    public Plugin(
        IApplicationPaths applicationPaths,
        IXmlSerializer xmlSerializer,
        ILogger<Plugin> logger)
        : base(applicationPaths, xmlSerializer)
    {
        ArgumentNullException.ThrowIfNull(logger);
        logger.LogInformation("YouTube plugin initialized");
    }

    /// <inheritdoc />
    public override string Name => "YouTube";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("7323ea64-a200-4265-ab8f-e7ae27d06c38");

    /// <inheritdoc />
    public override string Description => "Download YouTube audio and video, edit the details, and import them to your Jellyfin libraries.";

    /// <inheritdoc />
    public override IEnumerable<PluginPageInfo> GetPages()
    {
        var ns = typeof(Plugin).Namespace;

        // The menu opens youtubeaudio, which holds every tool below in a sidebar and swaps them in place.
        yield return new PluginPageInfo
        {
            Name = "youtubeaudio",
            EmbeddedResourcePath = $"{ns}.Web.youtubeaudio.html",
            MenuSection = "server",
            DisplayName = "YouTube",
            EnableInMainMenu = true,
            MenuIcon = "smart_display"
        };

        // Each tool's page and script, and the plugin's shared script layered on top of Stolon, which holds all shared CSS.
        foreach (var name in new[] { "youtubeaudio.js", "youtubeaudio_dashboard", "youtubeaudio_dashboard.js", "youtubeaudio_download", "youtubeaudio_download.js", "youtubeaudio_queue", "youtubeaudio_queue.js", "youtubeaudio_import", "youtubeaudio_import.js", "youtubeaudio_import_videos.js", "youtubeaudio_watch", "youtubeaudio_watch.js", "youtubeaudio_settings", "youtubeaudio_settings.js", "youtubeaudio_troubleshooting", "youtubeaudio_troubleshooting.js", "youtubeaudio_shared.js", "youtubeaudio_download_public.js" })
        {
            var file = name.Contains('.', StringComparison.Ordinal) ? name : name + ".html";
            yield return new PluginPageInfo
            {
                Name = name,
                EmbeddedResourcePath = $"{ns}.Web.{file}"
            };
        }

        foreach (var page in GetSharedPages("youtubeaudio"))
        {
            yield return page;
        }
    }
}
