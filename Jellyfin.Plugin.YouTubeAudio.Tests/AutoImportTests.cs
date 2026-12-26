using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for importing downloads by themselves.
/// </summary>
[Collection("Plugin")]
public sealed class AutoImportTests
{
    /// <summary>
    /// Each kind has a setting for administrators' and watched downloads, and another for approved users'.
    /// True: every setting moves only its own downloads.
    /// False: an approved user fills the library without the administrator choosing that.
    /// </summary>
    [Fact]
    public void ShouldImport_ReadsTheSettingOfTheKindAndWhoQueuedIt()
    {
        Assert.False(AutoImportService.ShouldImport(new PluginConfiguration(), MediaKind.Audio, false));
        Check(new PluginConfiguration { AutoImportAudio = true }, MediaKind.Audio, false);
        Check(new PluginConfiguration { AutoImportUserAudio = true }, MediaKind.Audio, true);
        Check(new PluginConfiguration { AutoImportVideo = true }, MediaKind.Video, false);
        Check(new PluginConfiguration { AutoImportUserVideo = true }, MediaKind.Video, true);

        static void Check(PluginConfiguration config, MediaKind onlyKind, bool onlyUser)
        {
            foreach (var kind in new[] { MediaKind.Audio, MediaKind.Video })
            {
                foreach (var fromUser in new[] { false, true })
                {
                    Assert.Equal(kind == onlyKind && fromUser == onlyUser, AutoImportService.ShouldImport(config, kind, fromUser));
                }
            }
        }
    }

    /// <summary>
    /// A finished video goes to the library when its setting is on, and waits otherwise.
    /// True: the administrator's video is imported and the approved user's stays in Import.
    /// False: who queued it is lost between the queue and the import.
    /// </summary>
    [Fact]
    public async Task Import_FollowsWhoQueuedTheVideo()
    {
        using var fx = new ServiceFixture(c => c.AutoImportVideo = true);
        var library = new LibraryService(fx.LibraryManager, Substitute.For<ILibraryMonitor>(), NullLogger<LibraryService>.Instance);
        var service = new AutoImportService(fx.Provider, fx.Service, fx.Videos, library, null!, NullLogger<AutoImportService>.Instance);
        await service.StartAsync(CancellationToken.None);
        Assert.NotNull(fx.Service.Downloaded);
        var own = fx.AddVideo("Mine", "aaa");
        var theirs = fx.AddVideo("Theirs", "bbb");
        fx.Db.MarkFromUser([theirs.Id]);

        await fx.Service.Downloaded!(own);
        await fx.Service.Downloaded!(theirs);

        Assert.Contains("Mine/Mine.mp4", fx.VideoFiles());
        Assert.DoesNotContain("Theirs/Theirs.mp4", fx.VideoFiles());
        Assert.NotNull(fx.Db.GetItemById(theirs.Id));
        await service.StopAsync(CancellationToken.None);
        Assert.Null(fx.Service.Downloaded);
    }
}
