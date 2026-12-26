namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// Which subtitles are saved with a video.
/// </summary>
public enum SubtitleMode
{
    /// <summary>None.</summary>
    Off = 0,

    /// <summary>Subtitles the uploader added.</summary>
    Uploaded = 1,

    /// <summary>Subtitles the uploader added, or YouTube's automatic captions where there are none.</summary>
    UploadedOrAutomatic = 2
}
