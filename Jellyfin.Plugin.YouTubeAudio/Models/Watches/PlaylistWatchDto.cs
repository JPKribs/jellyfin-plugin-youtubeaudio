using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// A watched playlist as the Watch tool shows it.
/// </summary>
public class PlaylistWatchDto
{
    /// <summary>Gets or sets the watch ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the playlist's link.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what its videos are downloaded as.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<MediaKind>))]
    public MediaKind Kind { get; set; }

    /// <summary>Gets or sets a value indicating whether the scheduled task checks it.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets when it was last read, in UTC, or null before the first time.</summary>
    public string? CheckedAt { get; set; }

    /// <summary>Gets or sets how many videos the last check queued.</summary>
    public int LastQueued { get; set; }

    /// <summary>Gets or sets what went wrong in the last check, or null when it worked.</summary>
    public string? Error { get; set; }
}
