using System.Collections.Generic;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// The downloaded videos waiting to be imported.
/// </summary>
public class VideoListResponse
{
    /// <summary>Gets or sets the videos.</summary>
    public List<VideoDownloadDto> Items { get; set; } = new();
}
