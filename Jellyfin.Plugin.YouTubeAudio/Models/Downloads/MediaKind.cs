namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// What a queue item downloads from its link.
/// </summary>
public enum MediaKind
{
    /// <summary>A song for the music library.</summary>
    Audio = 0,

    /// <summary>A video for the home video library.</summary>
    Video = 1
}
