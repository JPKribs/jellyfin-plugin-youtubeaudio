using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using Jellyfin.Plugin.YouTubeAudio.Services.Watches;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for the watched playlists, with a stand-in for reading them from YouTube.
/// </summary>
[Collection("Plugin")]
public sealed class PlaylistWatchTests : IDisposable
{
    private const string Link = "https://www.youtube.com/playlist?list=PL123";

    private readonly ServiceFixture _fx = new(c => c.YtDlpPath = "/nonexistent/yt-dlp");
    private readonly PlaylistWatchService _watches;
    private readonly List<ListedVideo> _playlist = [Video("aaa", "One"), Video("bbb", "Two")];
    private bool _unavailable;

    public PlaylistWatchTests()
    {
        _watches = new PlaylistWatchService(_fx.Service, _fx.Provider, NullLogger<PlaylistWatchService>.Instance)
        {
            ReadPlaylist = (_, _) => Task.FromResult(_unavailable ? null : new PlaylistListing("Evening Concerts", _playlist.ToList()))
        };
    }

    public void Dispose()
    {
        _watches.Dispose();
        _fx.Dispose();
    }

    /// <summary>
    /// A new watch leaves what is already in the playlist alone unless told otherwise, then queues only what is added.
    /// True: the first check finds nothing, a new video is queued once, and a later check does not queue it again.
    /// False: adding a watch downloads a whole playlist by surprise, or every check does.
    /// </summary>
    [Theory]
    [InlineData(MediaKind.Audio)]
    [InlineData(MediaKind.Video)]
    public async Task Check_QueuesOnlyWhatIsNew(MediaKind kind)
    {
        var added = await _watches.AddAsync(new() { Url = Link, Kind = kind }, null);
        Assert.Equal((0, "Evening Concerts"), (added.Queued, added.Watch.Name));
        Assert.Equal(0, (await _watches.CheckAsync(added.Watch.Id, null)).Queued);

        _playlist.Insert(0, Video("ccc", "Three"));
        Assert.Equal(1, await _watches.CheckAllAsync(new Progress<double>(), CancellationToken.None));
        Assert.Equal(0, await _watches.CheckAllAsync(new Progress<double>(), CancellationToken.None));

        var item = Assert.Single(_fx.Db.GetAllItems());
        Assert.Equal((kind, "Three"), (item.Kind, item.Title));
    }

    [Fact]
    public async Task Add_DownloadingWhatIsThere_QueuesItAll()
    {
        var added = await _watches.AddAsync(new() { Url = Link, Kind = MediaKind.Video, DownloadExisting = true }, null);

        Assert.Equal(2, added.Queued);
        Assert.Equal(0, (await _watches.CheckAsync(added.Watch.Id, null)).Queued);
    }

    /// <summary>
    /// The scheduled task passes over a watch that is off, and one whose kind is off.
    /// True: neither is read, and what was added meanwhile is queued once it is on again.
    /// False: turning it off does not stop it, or loses videos.
    /// </summary>
    [Fact]
    public async Task CheckAll_SkipsWatchesThatAreOff()
    {
        var id = (await _watches.AddAsync(new() { Url = Link, Kind = MediaKind.Video }, null)).Watch.Id;
        await _watches.UpdateAsync(id, new() { Url = Link, Kind = MediaKind.Video, Enabled = false }, null);
        _playlist.Add(Video("ccc", "Three"));
        Assert.Equal(0, await _watches.CheckAllAsync(new Progress<double>(), CancellationToken.None));

        await _watches.UpdateAsync(id, new() { Url = Link, Kind = MediaKind.Video, Enabled = true }, null);
        _fx.Plugin.Configuration.VideoEnabled = false;
        Assert.Equal(0, await _watches.CheckAllAsync(new Progress<double>(), CancellationToken.None));

        _fx.Plugin.Configuration.VideoEnabled = true;
        Assert.Equal(1, await _watches.CheckAllAsync(new Progress<double>(), CancellationToken.None));
    }

    /// <summary>
    /// A playlist YouTube does not give keeps its watch and says so.
    /// True: the error shows, nothing is forgotten, and the next good check clears it.
    /// False: an outage is taken for an empty playlist, and everything downloads afterwards.
    /// </summary>
    [Fact]
    public async Task Check_PlaylistUnavailable_KeepsWhatItKnows()
    {
        var id = (await _watches.AddAsync(new() { Url = Link, Kind = MediaKind.Video }, null)).Watch.Id;
        _unavailable = true;
        Assert.NotNull((await _watches.CheckAsync(id, null)).Watch.Error);
        _unavailable = false;

        var check = await _watches.CheckAsync(id, null);

        Assert.Equal((0, null), (check.Queued, check.Watch.Error));
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc")]
    [InlineData("https://www.youtube.com/@channel")]
    [InlineData("https://www.youtube.com/watch?v=abc&list=RDabc")]
    [InlineData("https://example.com/playlist?list=PL123")]
    [InlineData("")]
    public async Task Add_NotAPlaylist_IsRefused(string url)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _watches.AddAsync(new() { Url = url }, null));
        Assert.Empty(_fx.Db.GetWatches());
    }

    [Fact]
    public async Task Add_SamePlaylistTwice_IsRefusedPerKind()
    {
        await _watches.AddAsync(new() { Url = Link, Kind = MediaKind.Video }, null);

        await Assert.ThrowsAsync<ArgumentException>(() => _watches.AddAsync(new() { Url = "https://youtube.com/watch?v=x&list=PL123", Kind = MediaKind.Video }, null));
        await _watches.AddAsync(new() { Url = Link, Kind = MediaKind.Audio }, null);
        Assert.Equal(2, _watches.GetWatches(null).Count);
        await Assert.ThrowsAsync<FileNotFoundException>(() => _watches.CheckAsync("missing", null));
    }

    private static ListedVideo Video(string id, string title) => new(id, "https://www.youtube.com/watch?v=" + id, title, "Piano Channel");
}
