namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// The audio format to prefer in a video.
/// </summary>
public enum VideoAudioCodec
{
    /// <summary>AAC, which plays on almost every device.</summary>
    Aac = 0,

    /// <summary>Opus, the better quality.</summary>
    Opus = 1
}
