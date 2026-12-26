using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// Request body for adding or changing a watched playlist.
/// </summary>
public class PlaylistWatchRequest
{
    /// <summary>Gets or sets the playlist's link.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the name, or blank for the playlist's own.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets what its videos are downloaded as.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<MediaKind>))]
    public MediaKind Kind { get; set; } = MediaKind.Audio;

    /// <summary>Gets or sets a value indicating whether the scheduled task checks it.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the videos already in the playlist are downloaded too. It counts when the
    /// playlist is added, and when its link or kind changes.
    /// </summary>
    public bool DownloadExisting { get; set; }
}
