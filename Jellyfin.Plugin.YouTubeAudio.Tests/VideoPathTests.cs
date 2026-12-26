using System;
using System.IO;
using System.Text;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using Jellyfin.Plugin.YouTubeAudio.Services.Videos;
using Xunit;
using YoutubeDLSharp.Options;

namespace Jellyfin.Plugin.YouTubeAudio.Tests;

/// <summary>
/// Tests for the name and folder a video gets, and for what reaches yt-dlp's command line.
/// </summary>
public sealed class VideoPathTests
{
    /// <summary>
    /// Nothing YouTube or an editor names a video can leave the library or add a level.
    /// True: the video lands in one folder directly in the library, under a name of its own.
    /// False: a folder resolves above, beside or deeper in the library.
    /// </summary>
    [Theory]
    [InlineData("Clair de lune")]
    [InlineData("../../etc")]
    [InlineData("..\\..\\etc")]
    [InlineData("/etc/passwd")]
    [InlineData("a/b/c")]
    [InlineData("..")]
    [InlineData("???")]
    [InlineData("")]
    public void Destination_IsOneFolderInTheLibrary(string title)
    {
        var library = Directory.CreateTempSubdirectory("yta-library-").FullName;
        try
        {
            var name = VideoName.Get(title, "abc");
            var destination = VideoDestination.Find(library, name, ".mp4");

            Assert.Equal(library, Path.GetDirectoryName(destination.Folder));
            Assert.Equal(name, Path.GetFileName(destination.Folder));
            Assert.Equal(Path.Combine(library, name, name + ".mp4"), destination.VideoPath);
            Assert.False(destination.IsDuplicate);
        }
        finally
        {
            Directory.Delete(library, true);
        }
    }

    /// <summary>
    /// A name with nothing usable in it falls back to the video's ID.
    /// True: every video gets a name.
    /// False: two such videos share the folder "Unknown".
    /// </summary>
    [Fact]
    public void Name_NothingUsable_IsTheVideoId()
    {
        Assert.Equal("Clair de lune", VideoName.Get(" Clair de lune ", "abc"));
        Assert.Equal("abc", VideoName.Get("???", "abc"));
        Assert.Equal("Video", VideoName.Get(null, null));
    }

    /// <summary>
    /// A long title in a script with wide characters still fits a file system's name limit.
    /// True: the name is at most 200 bytes and ends on a whole character.
    /// False: saving it fails with "file name too long".
    /// </summary>
    [Fact]
    public void Name_LongWideTitle_FitsTheFileSystem()
    {
        var name = VideoName.Get(string.Concat(System.Linq.Enumerable.Repeat("\U0001F3B9月", 60)), null);

        Assert.InRange(Encoding.UTF8.GetByteCount(name), 100, 200);
        Assert.Equal(name, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(name)));
    }

    /// <summary>
    /// Subtitle languages reach yt-dlp's one-line command, so only language codes pass.
    /// True: codes such as pt-BR are kept.
    /// False: quotes, options or patterns get through.
    /// </summary>
    [Fact]
    public void ParseLanguages_KeepsOnlyLanguageCodes()
    {
        Assert.Equal(["en", "pt-BR", "zh-Hans"], VideoFormatOptions.ParseLanguages("en, pt-BR;zh-Hans EN"));
        Assert.Empty(VideoFormatOptions.ParseLanguages("\" --exec \"rm, .*, all, --exec, e, en\"\n"));
        Assert.Empty(VideoFormatOptions.ParseLanguages(null));
    }

    /// <summary>
    /// Quality is a limit and the codec a preference, and WebM only takes streams it can hold.
    /// True: the resolution sorts before the codec, and an unknown value falls back to the default.
    /// False: a made-up height reaches yt-dlp, or WebM is asked to hold H.264.
    /// </summary>
    [Fact]
    public void Apply_BuildsFormatSortAndContainer()
    {
        var options = new OptionSet();
        VideoFormatOptions.Apply(options, VideoFormatOptions.Normalize(new VideoOptions { MaxHeight = 7, Container = (VideoContainer)9 }));
        Assert.Equal("bv*+ba/b", options.Format);
        Assert.Equal("res:1080,vcodec:h264,acodec:aac", options.FormatSort);
        Assert.Equal("mp4", options.RemuxVideo);

        options = new OptionSet();
        VideoFormatOptions.Apply(options, new VideoOptions { MaxHeight = 0, Container = VideoContainer.Webm, Codec = VideoCodec.Any, AudioCodec = VideoAudioCodec.Opus });
        Assert.Equal("bv*[ext=webm]+ba[ext=webm]/b[ext=webm]", options.Format);
        Assert.Equal("res,acodec:opus", options.FormatSort);
    }

    /// <summary>
    /// A link to one video is told from a playlist or channel, which would otherwise download whole.
    /// True: watch, share, Shorts and live links are single.
    /// False: a playlist or channel link counts as one video.
    /// </summary>
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc", true)]
    [InlineData("https://www.youtube.com/watch?list=PL1&v=abc", true)]
    [InlineData("https://youtu.be/abc?t=5", true)]
    [InlineData("https://www.youtube.com/shorts/abc", true)]
    [InlineData("https://www.youtube.com/live/abc", true)]
    [InlineData("https://www.youtube.com/playlist?list=PL1", false)]
    [InlineData("https://www.youtube.com/@channel", false)]
    [InlineData("https://www.youtube.com/@channel/videos", false)]
    [InlineData("https://www.youtube.com/watch", false)]
    public void IsSingleVideoUrl_TellsVideosFromLists(string url, bool expected) => Assert.Equal(expected, DownloadService.IsSingleVideoUrl(url));

    /// <summary>
    /// The queue shows how far a download is.
    /// True: a progress line gives its whole percentage, up to 99 while the file is still to be merged.
    /// False: other output is read as progress.
    /// </summary>
    [Fact]
    public void ParseProgress_ReadsOnlyProgressLines()
    {
        Assert.Equal(45, DownloadService.ParseProgress("[download]  45.3% of  227.00KiB at  123.44KiB/s ETA 00:01"));
        Assert.Equal(99, DownloadService.ParseProgress("[download] 100% of    2.35MiB in 00:00:00"));
        Assert.Null(DownloadService.ParseProgress("[download] Destination: 100% of it.mp4"));
        Assert.Null(DownloadService.ParseProgress("outfile: /cache/a.mp4"));
    }
}
