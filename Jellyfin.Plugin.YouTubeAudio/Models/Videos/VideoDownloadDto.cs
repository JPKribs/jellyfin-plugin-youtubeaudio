using System.Collections.Generic;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// A downloaded video waiting to be imported, as the Import tool shows it.
/// </summary>
public class VideoDownloadDto
{
    /// <summary>Gets or sets the queue item ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the YouTube link.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the channel.</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>Gets or sets the playlist.</summary>
    public string Playlist { get; set; } = string.Empty;

    /// <summary>Gets or sets the upload date as yyyy-MM-dd.</summary>
    public string Date { get; set; } = string.Empty;

    /// <summary>Gets or sets the description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the path it is imported to, relative to the video library.</summary>
    public string Destination { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the library already has a video with this name.</summary>
    public bool InLibrary { get; set; }

    /// <summary>Gets or sets the file type, such as MP4.</summary>
    public string Container { get; set; } = string.Empty;

    /// <summary>Gets or sets the height of the picture in pixels.</summary>
    public int? Height { get; set; }

    /// <summary>Gets or sets the length in seconds.</summary>
    public double? Duration { get; set; }

    /// <summary>Gets or sets the file size in bytes.</summary>
    public long FileSize { get; set; }

    /// <summary>Gets or sets a value indicating whether a poster was saved.</summary>
    public bool HasPoster { get; set; }

    /// <summary>Gets or sets the languages of the saved subtitles.</summary>
    public List<string> Subtitles { get; set; } = new();

    /// <summary>Gets or sets a note about something the download left out, or null.</summary>
    public string? Note { get; set; }
}
