namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// The details of a downloaded video as edited before import. A null field is left as it is.
/// </summary>
public class VideoUpdateRequest
{
    /// <summary>Gets or sets the queue item ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the title.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the date as yyyy-MM-dd, or an empty string for none.</summary>
    public string? Date { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public string? Description { get; set; }
}
