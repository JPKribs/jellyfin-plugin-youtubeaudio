namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// What the queue keeps about a video: how to download it and what YouTube says about it.
/// </summary>
public class VideoInfo
{
    /// <summary>Gets or sets the quality and file type.</summary>
    public VideoOptions Options { get; set; } = new();

    /// <summary>Gets or sets the YouTube video ID, known once it is downloaded.</summary>
    public string? VideoId { get; set; }

    /// <summary>Gets or sets the channel that uploaded it.</summary>
    public string? Channel { get; set; }

    /// <summary>Gets or sets the playlist it was queued from.</summary>
    public string? Playlist { get; set; }

    /// <summary>Gets or sets the upload date as yyyy-MM-dd.</summary>
    public string? Date { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets the length in seconds.</summary>
    public double? Duration { get; set; }

    /// <summary>Gets or sets the height of the downloaded picture in pixels.</summary>
    public int? Height { get; set; }
}
