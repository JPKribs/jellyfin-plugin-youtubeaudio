namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// The file type a video is saved as.
/// </summary>
public enum VideoContainer
{
    /// <summary>MP4 (.mp4), which plays on almost every device.</summary>
    Mp4 = 0,

    /// <summary>Matroska (.mkv), which holds any video and audio.</summary>
    Mkv = 1,

    /// <summary>WebM (.webm), which holds only VP9 or AV1 video and Opus audio.</summary>
    Webm = 2
}
