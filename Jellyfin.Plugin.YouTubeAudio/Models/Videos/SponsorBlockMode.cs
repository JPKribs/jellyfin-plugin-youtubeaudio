namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// What is done with the sponsored parts SponsorBlock lists for a video.
/// </summary>
public enum SponsorBlockMode
{
    /// <summary>Nothing, and SponsorBlock is not asked.</summary>
    Off = 0,

    /// <summary>They become chapters.</summary>
    Mark = 1,

    /// <summary>They are cut out of the file.</summary>
    Remove = 2
}
