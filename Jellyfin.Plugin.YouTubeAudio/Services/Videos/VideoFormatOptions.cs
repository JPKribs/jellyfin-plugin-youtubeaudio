using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Jellyfin.Plugin.YouTubeAudio.Models;
using YoutubeDLSharp.Options;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Videos;

/// <summary>
/// Turns a video's quality, file type and extras into yt-dlp options. yt-dlp's command line is one string, so
/// every value here is built from an enum, a number or a checked language code, never from free text.
/// </summary>
internal static partial class VideoFormatOptions
{
    /// <summary>The resolutions a download can be limited to, as heights in pixels. 0 is the best there is.</summary>
    internal static readonly int[] Heights = [0, 2160, 1440, 1080, 720, 480, 360];

    /// <summary>
    /// Gets the quality and file type in Settings.
    /// </summary>
    internal static VideoOptions FromConfig(PluginConfiguration config) => new()
    {
        Container = config.VideoContainer,
        MaxHeight = config.VideoMaxHeight,
        Codec = config.VideoCodec,
        AudioCodec = config.VideoAudioCodec
    };

    /// <summary>
    /// Replaces any value the plugin does not offer with the default, so a hand-written request cannot reach yt-dlp.
    /// </summary>
    internal static VideoOptions Normalize(VideoOptions options)
    {
        var defaults = new VideoOptions();
        return new VideoOptions
        {
            Container = Enum.IsDefined(options.Container) ? options.Container : defaults.Container,
            MaxHeight = Heights.Contains(options.MaxHeight) ? options.MaxHeight : defaults.MaxHeight,
            Codec = Enum.IsDefined(options.Codec) ? options.Codec : defaults.Codec,
            AudioCodec = Enum.IsDefined(options.AudioCodec) ? options.AudioCodec : defaults.AudioCodec
        };
    }

    /// <summary>
    /// Gets the file extension of a file type, with its dot.
    /// </summary>
    internal static string ToFileExtension(this VideoContainer container) => container switch
    {
        VideoContainer.Mkv => ".mkv",
        VideoContainer.Webm => ".webm",
        _ => ".mp4"
    };

    /// <summary>
    /// Adds the quality and file type of a video to yt-dlp's options.
    /// </summary>
    /// <remarks>
    /// The resolution sorts first and the codecs after it, so a codec is a preference: a 1080p video YouTube has only as
    /// VP9 still downloads. WebM can only hold what YouTube serves as WebM, so its streams are limited to those.
    /// </remarks>
    internal static void Apply(OptionSet options, VideoOptions video)
    {
        var webm = video.Container == VideoContainer.Webm;
        options.Format = webm ? "bv*[ext=webm]+ba[ext=webm]/b[ext=webm]" : "bv*+ba/b";

        var sort = new List<string> { video.MaxHeight > 0 ? string.Create(CultureInfo.InvariantCulture, $"res:{video.MaxHeight}") : "res" };
        var codec = video.Codec switch
        {
            VideoCodec.H264 => "vcodec:h264",
            VideoCodec.Vp9 => "vcodec:vp9",
            VideoCodec.Av1 => "vcodec:av01",
            _ => null
        };
        if (codec != null)
        {
            sort.Add(codec);
        }

        sort.Add(video.AudioCodec == VideoAudioCodec.Opus ? "acodec:opus" : "acodec:aac");
        options.FormatSort = string.Join(',', sort);

        options.MergeOutputFormat = video.Container switch
        {
            VideoContainer.Mkv => DownloadMergeFormat.Mkv,
            VideoContainer.Webm => DownloadMergeFormat.Webm,
            _ => DownloadMergeFormat.Mp4
        };
        options.RemuxVideo = video.Container.ToFileExtension()[1..];
    }

    /// <summary>
    /// Adds the extras in Settings to yt-dlp's options: chapters, subtitles and SponsorBlock.
    /// </summary>
    internal static void ApplyExtras(OptionSet options, PluginConfiguration config)
    {
        if (config.EmbedVideoChapters)
        {
            options.EmbedChapters = true;
        }

        var languages = ParseLanguages(config.VideoSubtitleLanguages);
        if (config.VideoSubtitles != SubtitleMode.Off && languages.Count > 0)
        {
            options.WriteSubs = true;
            options.WriteAutoSubs = config.VideoSubtitles == SubtitleMode.UploadedOrAutomatic;
            options.SubLangs = string.Join(',', languages);
            options.ConvertSubs = "srt";
        }

        if (config.VideoSponsorBlock == SponsorBlockMode.Mark)
        {
            options.SponsorblockMark = "all";
        }
        else if (config.VideoSponsorBlock == SponsorBlockMode.Remove)
        {
            options.SponsorblockRemove = "default";
        }
    }

    /// <summary>
    /// Reads the language list in Settings, keeping only entries that are language codes such as en, pt-BR or zh-Hans.
    /// To yt-dlp "all" means every language, translated captions included, so it is left out.
    /// </summary>
    internal static IReadOnlyList<string> ParseLanguages(string? languages)
        => (languages ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(language => LanguageRegex().IsMatch(language) && !language.Equals("all", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    [GeneratedRegex(@"\A[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8}){0,2}\z")]
    private static partial Regex LanguageRegex();
}
