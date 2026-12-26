namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// The video format to prefer when YouTube offers several at the same resolution.
/// </summary>
public enum VideoCodec
{
    /// <summary>H.264, which plays on almost every device. YouTube offers it up to 1080p.</summary>
    H264 = 0,

    /// <summary>VP9.</summary>
    Vp9 = 1,

    /// <summary>AV1, the smallest files.</summary>
    Av1 = 2,

    /// <summary>Whatever yt-dlp ranks best.</summary>
    Any = 3
}
