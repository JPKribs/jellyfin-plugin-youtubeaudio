using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services.Videos;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for downloading videos with a stand-in yt-dlp, and for editing and importing them.
/// </summary>
[Collection("Plugin")]
public sealed class VideoServiceTests : IDisposable
{
    private readonly string _scripts = Path.Combine(Path.GetTempPath(), $"yta-vtools-{Guid.NewGuid():N}");
    private readonly string? _fakeDeno;

    public VideoServiceTests()
    {
        Directory.CreateDirectory(_scripts);

        // A Deno beside the plugin stops the service from downloading the real one.
        var deno = Path.Combine(AppContext.BaseDirectory, "deno");
        if (!OperatingSystem.IsWindows() && !File.Exists(deno))
        {
            File.WriteAllText(deno, "#!/bin/sh\necho deno 0.0.0\n");
            _fakeDeno = deno;
        }
    }

    public void Dispose()
    {
        if (_fakeDeno != null)
        {
            File.Delete(_fakeDeno);
        }

        Directory.Delete(_scripts, recursive: true);
    }

    // MARK: Download

    /// <summary>
    /// A video downloads through its own options and comes out with YouTube's details and its raw title.
    /// True: it is ready to import, with its file, channel and date, and its info.json is gone.
    /// False: it is extracted as audio, or its title is cleaned like a song's.
    /// </summary>
    [SkippableFact]
    public async Task ProcessQueue_Video_DownloadsWithItsOptionsAndDetails()
    {
        Skip.If(OperatingSystem.IsWindows(), "Uses a shell script as yt-dlp.");
        var argsFile = Path.Combine(_scripts, "args");
        using var fx = Fixture("for a in \"$@\"; do printf '%s\\n' \"$a\"; done > '" + argsFile + "'\n" + WriteVideo + "\nexit 0");
        var item = (await fx.Service.QueueVideosAsync("https://youtu.be/abc", new VideoOptions { MaxHeight = 720, Container = VideoContainer.Mkv }, null)).Items[0];
        Assert.Equal("Video", item.Kind);
        Assert.EndsWith(".mkv", item.FileName, StringComparison.Ordinal);

        await fx.Service.ProcessQueueAsync(CancellationToken.None, [item.Id]);

        var args = await File.ReadAllLinesAsync(argsFile);
        string After(string arg) => args[Array.IndexOf(args, arg) + 1];
        Assert.DoesNotContain("-x", args);
        Assert.Equal("res:720,vcodec:h264,acodec:aac", After("-S"));
        Assert.Equal("mkv", After("--remux-video"));
        Assert.Contains("--no-playlist", args);
        Assert.DoesNotContain("--write-thumbnail", args);
        Assert.DoesNotContain("--write-subs", args);
        Assert.Equal(["--", "https://youtu.be/abc"], args[^2..]);

        var video = Assert.Single(fx.Videos.GetVideos());
        Assert.Equal("Piano Channel - Clair de lune (Official Video) [4K]", video.Title);
        Assert.Equal("2026-05-17", video.Date);
        Assert.Equal(video.Title + "/" + video.Title + ".mkv", video.Destination);
        Assert.Null(video.Note);
        Assert.DoesNotContain(Directory.GetFiles(fx.CacheDir), f => f.EndsWith(".info.json", StringComparison.Ordinal));
        Assert.Empty(await fx.Service.GetDownloadedItemsAsync());
    }

    /// <summary>
    /// An extra that fails after the video finished does not lose the video.
    /// True: the finished video is kept with a note saying what went wrong.
    /// False: it is marked failed and deleted.
    /// </summary>
    [SkippableFact]
    public async Task ProcessQueue_ExtraFails_KeepsTheVideoWithANote()
    {
        Skip.If(OperatingSystem.IsWindows(), "Uses a shell script as yt-dlp.");
        using var fx = Fixture(WriteVideo + "\necho 'ERROR: Unable to communicate with SponsorBlock API' >&2\nexit 1");
        var item = (await fx.Service.QueueVideosAsync("https://youtu.be/abc", null, "My title")).Items[0];

        await fx.Service.ProcessQueueAsync(CancellationToken.None, [item.Id]);

        var video = Assert.Single(fx.Videos.GetVideos());
        Assert.Equal("My title", video.Title);
        Assert.Contains("SponsorBlock", video.Note, StringComparison.Ordinal);
    }

    /// <summary>
    /// yt-dlp can exit cleanly without a merged file, which must not count as a download.
    /// True: the item fails and its pieces are deleted.
    /// False: it waits in Import with no file behind it.
    /// </summary>
    [SkippableFact]
    public async Task ProcessQueue_NoFinishedFile_Fails()
    {
        Skip.If(OperatingSystem.IsWindows(), "Uses a shell script as yt-dlp.");
        using var fx = Fixture("printf part > \"$(printf '%s' \"$out\" | sed 's/%(ext)s/f137.mp4/')\"\necho 'ERROR: Postprocessing: Conversion failed!' >&2\nexit 0");
        var item = (await fx.Service.QueueVideosAsync("https://youtu.be/abc", null, null)).Items[0];

        await fx.Service.ProcessQueueAsync(CancellationToken.None, [item.Id]);

        var failed = fx.Db.GetItemById(item.Id)!;
        Assert.Equal(QueueStatus.Error, failed.Status);
        Assert.Contains("Conversion failed", failed.ErrorMessage, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(fx.CacheDir));
    }

    /// <summary>
    /// A playlist queues every video in order with the playlist's name, and one that cannot be read is refused.
    /// True: private videos are passed over, and the approved user limit applies.
    /// False: the playlist link is queued as if it were one video.
    /// </summary>
    [SkippableFact]
    public async Task QueueVideos_Playlist_QueuesEachVideo()
    {
        Skip.If(OperatingSystem.IsWindows(), "Uses a shell script as yt-dlp.");
        const string Playlist = """{"_type":"playlist","id":"PL1","title":"Evening Concerts","entries":[{"_type":"url","id":"aaa","title":"One","channel":"Piano Channel"},{"_type":"url","id":"bbb","title":"Two"},{"_type":"url","id":"ccc","title":"[Private video]"}]}""";
        using (var fx = Fixture("printf '%s\\n' '" + Playlist + "'\nexit 0"))
        {
            var items = (await fx.Service.QueueVideosAsync("https://www.youtube.com/playlist?list=PL1", null, "Ignored")).Items;

            Assert.Equal(["One", "Two"], items.Select(i => i.Title));
            Assert.Equal("Evening Concerts", fx.Db.GetItemById(items[1].Id)!.Video!.Playlist);
            await Assert.ThrowsAsync<Services.PlaylistTooLargeException>(() => fx.Service.QueueVideosAsync("https://www.youtube.com/playlist?list=PL1", null, null, 1));
        }

        using (var fx = Fixture("echo 'ERROR: private' >&2\nexit 1"))
        {
            await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.QueueVideosAsync("https://www.youtube.com/playlist?list=PL1", null, null));
            Assert.Empty(fx.Db.GetAllItems());
        }
    }

    // MARK: Duplicates

    /// <summary>
    /// A video whose name is taken is not queued, whatever its case.
    /// True: a single video is refused with its name, and a playlist queues only its new videos and counts the rest.
    /// False: the same video downloads again only to be skipped at import.
    /// </summary>
    [SkippableFact]
    public async Task QueueVideos_NameTaken_IsLeftOut()
    {
        Skip.If(OperatingSystem.IsWindows(), "Uses a shell script as yt-dlp.");
        const string Playlist = """{"_type":"playlist","id":"PL1","title":"Mix","entries":[{"_type":"url","id":"aaa","title":"One"},{"_type":"url","id":"bbb","title":"two"},{"_type":"url","id":"ccc","title":"Three"},{"_type":"url","id":"ddd","title":"three"}]}""";
        using var fx = Fixture("printf '%s\\n' '" + Playlist + "'\nexit 0");
        await fx.Service.QueueVideosAsync("https://youtu.be/xyz", null, "One");
        var folder = Directory.CreateDirectory(Path.Combine(fx.VideoLibrary, "Two"));
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "Two.mp4"), "family video");

        var error = await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.QueueVideosAsync("https://youtu.be/abc", null, "TWO"));
        var result = await fx.Service.QueueVideosAsync("https://www.youtube.com/playlist?list=PL1", null, null);

        Assert.Contains("TWO", error.Message, StringComparison.Ordinal);
        Assert.Equal(["Three"], result.Items.Select(i => i.Title));
        Assert.Equal(3, result.Duplicates);
    }

    /// <summary>
    /// With duplicates replaced, a name in the library may be queued again, but not one already in the queue.
    /// True: the first is queued and the second refused.
    /// False: two downloads replace each other at import.
    /// </summary>
    [Fact]
    public async Task QueueVideos_ReplacingDuplicates_AllowsANameInTheLibraryOnce()
    {
        using var fx = new ServiceFixture(c => c.ReplaceDuplicateVideos = true);
        Directory.CreateDirectory(Path.Combine(fx.VideoLibrary, "One"));
        await File.WriteAllTextAsync(Path.Combine(fx.VideoLibrary, "One", "One.mp4"), "old");

        Assert.Single((await fx.Service.QueueVideosAsync("https://youtu.be/abc", null, "One")).Items);
        await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.QueueVideosAsync("https://youtu.be/def", null, "one"));
    }

    /// <summary>
    /// A kind that is off downloads nothing.
    /// True: both queues refuse a link of theirs.
    /// False: a watch or an old page still fills a library that was turned off.
    /// </summary>
    [Fact]
    public async Task Queue_KindOff_IsRefused()
    {
        using var fx = new ServiceFixture(c => { c.VideoEnabled = false; c.AudioEnabled = false; });

        await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.QueueVideosAsync("https://youtu.be/abc", null, "One"));
        await Assert.ThrowsAsync<ArgumentException>(() => fx.Service.QueueUrlAsync("https://youtu.be/abc"));
        Assert.Empty(fx.Db.GetAllItems());
    }

    // MARK: Import

    /// <summary>
    /// Importing gives a video a folder with its name, holding it, its details, its poster and its subtitles.
    /// True: all four files share the folder's name, the cache and queue are empty, and the preview matched the result.
    /// False: something is left behind or lands elsewhere.
    /// </summary>
    [Fact]
    public async Task Import_PlacesTheVideoAndItsFilesTogether()
    {
        using var fx = new ServiceFixture();
        var item = fx.AddVideo("Clair de lune", "abc", playlist: "Evening Concerts");
        var preview = fx.Videos.GetVideos().Single();

        var result = await fx.Videos.ImportAsync([item.Id], null);

        Assert.Empty(result.Errors);
        Assert.Equal([item.Id], result.ImportedIds);
        const string Name = "Clair de lune/Clair de lune";
        Assert.Equal(new[] { Name + "-poster.jpeg", Name + ".en.srt", Name + ".mp4", Name + ".nfo" }.Order(StringComparer.Ordinal), fx.VideoFiles());
        Assert.Equal(Name + ".mp4", preview.Destination);
        Assert.True(preview.HasPoster);
        Assert.Contains("A concert &amp; more", await File.ReadAllTextAsync(Path.Combine(fx.VideoLibrary, Name + ".nfo")), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(fx.CacheDir));
        Assert.Empty(fx.Db.GetAllItems());
        Assert.Empty(fx.LibraryFiles());
    }

    /// <summary>
    /// A name the library already has follows the duplicate setting.
    /// True: the new video replaces the old one, also when the file type or case changed, or is skipped and stays in Import.
    /// False: two copies are left, or a skipped download is lost.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Import_NameTaken_FollowsTheSetting(bool replace)
    {
        using var fx = new ServiceFixture(c => c.ReplaceDuplicateVideos = replace);
        await fx.Videos.ImportAsync([fx.AddVideo("Clair de lune", "abc", content: "old", extension: ".webm").Id], null);
        var again = fx.AddVideo("Clair De Lune", "def", content: "new");
        Assert.True(fx.Videos.GetVideos().Single().InLibrary);

        var result = await fx.Videos.ImportAsync([again.Id], null);

        var videos = fx.VideoFiles().Where(f => f.EndsWith(".mp4", StringComparison.Ordinal) || f.EndsWith(".webm", StringComparison.Ordinal)).ToList();
        Assert.Equal([replace ? "Clair de lune/Clair de lune.mp4" : "Clair de lune/Clair de lune.webm"], videos);
        Assert.Equal(replace ? [again.Id] : [], result.ReplacedIds);
        Assert.Equal(replace ? [] : [again.Id], result.SkippedIds);
        Assert.Equal(replace ? 0 : 1, fx.Videos.GetVideos().Count);
    }

    /// <summary>
    /// Two videos renamed to one name do not replace each other in the same import.
    /// True: the second is skipped and stays in Import.
    /// False: the first is lost.
    /// </summary>
    [Fact]
    public async Task Import_TwoOfOneName_KeepsBoth()
    {
        using var fx = new ServiceFixture(c => c.ReplaceDuplicateVideos = true);
        var first = fx.AddVideo("Same", "abc", content: "first");
        var second = fx.AddVideo("Same", "def", content: "second");

        var result = await fx.Videos.ImportAsync([first.Id, second.Id], null);

        Assert.Equal([first.Id], result.ImportedIds);
        Assert.Equal([second.Id], result.SkippedIds);
        Assert.Equal("first", await File.ReadAllTextAsync(Path.Combine(fx.VideoLibrary, "Same", "Same.mp4")));
        Assert.NotNull(fx.Videos.GetMedia(second.Id));
    }

    /// <summary>
    /// A library folder that is gone, as with an unplugged drive, is reported and not created.
    /// True: the download stays in Import.
    /// False: the video fills the system disk where the drive was.
    /// </summary>
    [Fact]
    public async Task Import_LibraryFolderMissing_KeepsTheDownload()
    {
        using var fx = new ServiceFixture();
        var item = fx.AddVideo("Clair de lune", "abc");
        Directory.Delete(fx.VideoLibrary);

        var result = await fx.Videos.ImportAsync([item.Id], null);

        Assert.Single(result.Errors);
        Assert.False(Directory.Exists(fx.VideoLibrary));
        Assert.Single(fx.Videos.GetVideos());
    }

    /// <summary>
    /// Editing a title moves the video to a folder of that name, and a bad edit saves nothing.
    /// True: the destination follows the title, and one invalid date refuses the whole request.
    /// False: an invalid edit is half saved.
    /// </summary>
    [Fact]
    public void Update_Title_ChangesTheDestination()
    {
        using var fx = new ServiceFixture();
        var a = fx.AddVideo("One", "aaa");
        var b = fx.AddVideo("Two", "bbb");

        Assert.Equal("Second/Second.mp4", fx.Videos.Update([new() { Id = b.Id, Title = " Second " }])[0].Destination);
        Assert.Throws<ArgumentException>(() => fx.Videos.Update([new() { Id = a.Id, Title = "Changed" }, new() { Id = b.Id, Date = "yesterday" }]));
        Assert.Equal("One", fx.Db.GetItemById(a.Id)!.Title);
    }

    /// <summary>
    /// Songs and videos share the queue but not their import tools.
    /// True: each tool refuses the other's items and leaves them alone.
    /// False: a video lands in the music library or is offered as a song.
    /// </summary>
    [Fact]
    public async Task SongAndVideoTools_DoNotTouchEachOthersItems()
    {
        using var fx = new ServiceFixture();
        var video = fx.AddVideo("Clair de lune", "abc");
        var song = fx.AddDownloaded("Clair de lune", "Artist", "Album", 1);

        Assert.Null(fx.Service.GetPreviewFile(video.Id));
        Assert.Null(fx.Videos.GetMedia(song.Id));
        Assert.Empty((await fx.Service.ImportToLibraryAsync([video.Id])).ImportedIds);
        Assert.Empty((await fx.Videos.ImportAsync([song.Id], null)).ImportedIds);
        Assert.Equal([song.Id], fx.Service.GetQueuedTracks().Select(t => t.Id));
        Assert.Equal([song.Id], (await fx.Service.GetDownloadedItemsAsync()).Select(i => i.Id));
        Assert.Equal([video.Id], fx.Videos.GetVideos().Select(v => v.Id));
        Assert.Equal(2, fx.Db.GetAllItems().Count);
    }

    // Writes a finished video with its info.json, the way yt-dlp reports one.
    private const string WriteVideo = """
        ext=mp4; for a in "$@"; do if [ "$prev2" = '--remux-video' ]; then ext="$a"; fi; prev2="$a"; done
        file="$(printf '%s' "$out" | sed "s/%(ext)s/$ext/")"
        printf video > "$file"
        printf '%s' '{"id":"abc","title":"Piano Channel - Clair de lune (Official Video) [4K]","channel":"Piano Channel","upload_date":"20260517","height":720,"duration":61.5}' > "$(printf '%s' "$out" | sed 's/%(ext)s/info.json/')"
        echo "[download]  50.0% of 1MiB"
        echo "outfile: $file"
        """;

    private ServiceFixture Fixture(string body)
    {
        var path = Path.Combine(_scripts, "yt-dlp-" + Guid.NewGuid().ToString("N")[..8]);
        File.WriteAllText(path, string.Join('\n',
            "#!/bin/sh",
            "PATH=/bin:/usr/bin; export PATH",
            "out=''; prev=''; prev2=''",
            "for a in \"$@\"; do if [ \"$prev\" = '-o' ]; then out=\"$a\"; fi; prev=\"$a\"; done",
            body,
            string.Empty));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var fx = new ServiceFixture(c => c.YtDlpPath = path);
        fx.Service.LastToolUpdateCheckUtc = DateTime.UtcNow;
        return fx;
    }
}
