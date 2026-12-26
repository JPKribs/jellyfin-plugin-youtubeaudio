namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// A YouTube playlist the plugin watches for new videos.
/// </summary>
public class PlaylistWatch
{
    /// <summary>Gets or sets the watch ID.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the YouTube playlist ID.</summary>
    public string PlaylistId { get; set; } = string.Empty;

    /// <summary>Gets or sets the name it shows as, which starts as the playlist's own.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what its videos are downloaded as.</summary>
    public MediaKind Kind { get; set; }

    /// <summary>Gets or sets a value indicating whether the scheduled task checks it.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets when it was added, in UTC.</summary>
    public string CreatedAt { get; set; } = string.Empty;

    /// <summary>Gets or sets when it was last read, in UTC, or null before the first time.</summary>
    public string? CheckedAt { get; set; }

    /// <summary>Gets or sets how many videos the last check queued.</summary>
    public int LastQueued { get; set; }

    /// <summary>Gets or sets the translation key of what went wrong in the last check, or null when it worked.</summary>
    public string? Error { get; set; }
}
