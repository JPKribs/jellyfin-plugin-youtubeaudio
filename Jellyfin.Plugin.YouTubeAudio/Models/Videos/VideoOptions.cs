using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// The quality and file type of one video download.
/// </summary>
public class VideoOptions
{
    /// <summary>Gets or sets the file type.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<VideoContainer>))]
    public VideoContainer Container { get; set; } = VideoContainer.Mp4;

    /// <summary>Gets or sets the highest resolution to download, as a height in pixels, or 0 for the best there is.</summary>
    public int MaxHeight { get; set; } = 1080;

    /// <summary>Gets or sets the video format to prefer.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<VideoCodec>))]
    public VideoCodec Codec { get; set; } = VideoCodec.H264;

    /// <summary>Gets or sets the audio format to prefer.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<VideoAudioCodec>))]
    public VideoAudioCodec AudioCodec { get; set; } = VideoAudioCodec.Aac;
}
