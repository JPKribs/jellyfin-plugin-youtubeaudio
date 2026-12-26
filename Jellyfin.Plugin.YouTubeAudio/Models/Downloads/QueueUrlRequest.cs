using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// Request body for queuing a YouTube URL.
/// </summary>
public class QueueUrlRequest
{
    /// <summary>Gets or sets the YouTube URL to queue.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets what to download.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<MediaKind>))]
    public MediaKind Kind { get; set; } = MediaKind.Audio;

    /// <summary>Gets or sets a video's quality and file type, or null for the ones in Settings.</summary>
    public VideoOptions? Video { get; set; }
}
