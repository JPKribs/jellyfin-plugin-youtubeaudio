using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// End-to-end video downloads through <see cref="Services.DownloadService"/>, then into a home video library. Opt-in like
/// <see cref="DownloadIntegrationTests"/>, with YTA_RUN_INTEGRATION=1, yt-dlp and ffmpeg.
/// </summary>
[Collection("Plugin")]
[Trait("Category", "Integration")]
public class VideoDownloadIntegrationTests
{
    // "Me at the zoo", 19 seconds, with subtitles its channel uploaded.
    private const string TestUrl = "https://www.youtube.com/watch?v=jNQXAC9IVRw";

    // A public playlist of a long running channel.
    private const string TestPlaylist = "https://www.youtube.com/playlist?list=PLzH6n4zXuckpfMu_4Ff8E7Z1behQks5ba";

    /// <summary>
    /// Proves a real video downloads in each file type and imports with its files beside it.
    /// True: a playable video of the asked type, its details, 16:9 poster and subtitles are in its own folder.
    /// False: a file type or an extra yt-dlp handles differently would go unnoticed.
    /// </summary>
    [SkippableTheory]
    [InlineData(VideoContainer.Mp4, VideoCodec.H264, VideoAudioCodec.Aac, ".mp4", "h264,aac")]
    [InlineData(VideoContainer.Mkv, VideoCodec.Any, VideoAudioCodec.Opus, ".mkv", null)]
    [InlineData(VideoContainer.Webm, VideoCodec.Vp9, VideoAudioCodec.Opus, ".webm", "vp9,opus")]
    public async Task RealVideo_DownloadsAndImports_ForEveryFileType(VideoContainer container, VideoCodec codec, VideoAudioCodec audio, string extension, string? codecs)
    {
        using var fixture = Create();
        var options = new VideoOptions { Container = container, Codec = codec, AudioCodec = audio, MaxHeight = 360 };
        var queued = Assert.Single((await fixture.Service.QueueVideosAsync(TestUrl, options, null)).Items);

        await fixture.Service.ProcessQueueAsync(default, [queued.Id]);

        var item = fixture.Db.GetItemById(queued.Id)!;
        Assert.True(item.Status == QueueStatus.Downloaded, item.ErrorMessage);
        Assert.Null(item.MatchNote);
        var result = await fixture.Videos.ImportAsync([item.Id], null);
        Assert.Empty(result.Errors);
        Assert.Equal(
            new[] { extension, "-poster.jpeg", ".en.srt", ".nfo" }.Select(suffix => "Me at the zoo/Me at the zoo" + suffix).Order(StringComparer.Ordinal),
            fixture.VideoFiles());
        var actual = Codecs(Path.Combine(fixture.VideoLibrary, "Me at the zoo/Me at the zoo" + extension));
        var poster = AspectRatio(Path.Combine(fixture.VideoLibrary, "Me at the zoo/Me at the zoo-poster.jpeg"));
        Assert.InRange(poster, 1.7, 1.85);
        if (codecs != null)
        {
            Assert.Equal(codecs, actual);
        }

        Assert.Empty(Directory.EnumerateFiles(fixture.CacheDir));
    }

    /// <summary>
    /// Proves a real playlist link becomes one queued video per entry.
    /// True: each video has the playlist's name.
    /// False: a playlist would arrive as one item.
    /// </summary>
    [SkippableFact]
    public async Task RealPlaylist_QueuesEachVideo()
    {
        using var fixture = Create();

        var queued = await fixture.Service.QueueVideosAsync(TestPlaylist, null, null);

        Assert.NotEmpty(queued.Items);
        var first = fixture.Db.GetItemById(queued.Items[0].Id)!;
        Assert.False(string.IsNullOrEmpty(first.Video!.Playlist));
        Assert.StartsWith("https://www.youtube.com/watch?v=", first.Url, StringComparison.Ordinal);
    }

    private static ServiceFixture Create()
    {
        Skip.IfNot(
            string.Equals(Environment.GetEnvironmentVariable("YTA_RUN_INTEGRATION"), "1", StringComparison.Ordinal),
            "Set YTA_RUN_INTEGRATION=1 to run network download tests.");
        var ytDlp = DownloadIntegrationTests.Which("yt-dlp");
        var ffmpeg = DownloadIntegrationTests.Which("ffmpeg");
        Skip.If(ytDlp is null || ffmpeg is null || DownloadIntegrationTests.Which("ffprobe") is null, "yt-dlp, ffmpeg or ffprobe not found on PATH.");

        var fixture = new ServiceFixture(config =>
        {
            config.YtDlpPath = ytDlp!;
            config.VideoSubtitles = SubtitleMode.Uploaded;
            config.VideoSubtitleLanguages = "en";
        });
        fixture.Encoder.EncoderPath.Returns(ffmpeg!);
        return fixture;
    }

    private static double AspectRatio(string path)
    {
        var size = Probe("stream=width,height", path)[0].Split(',').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return size[0] / size[1];
    }

    private static string Codecs(string path)
        => string.Join(',', Probe("stream=codec_name,codec_type", path).Select(l => l.Split(',')).Where(p => p[1] is "video" or "audio").OrderByDescending(p => p[1], StringComparer.Ordinal).Select(p => p[0]));

    private static string[] Probe(string entries, string path)
    {
        var start = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in new[] { "-v", "error", "-show_entries", entries, "-of", "csv=p=0", path })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var lines = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        process.WaitForExit();
        return lines;
    }
}
