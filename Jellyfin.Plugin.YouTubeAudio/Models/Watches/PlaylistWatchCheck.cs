namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// What adding, changing or checking a watched playlist did.
/// </summary>
public class PlaylistWatchCheck
{
    /// <summary>Gets or sets the watch as it is after the check.</summary>
    public PlaylistWatchDto Watch { get; set; } = new();

    /// <summary>Gets or sets how many videos were queued.</summary>
    public int Queued { get; set; }

    /// <summary>Gets or sets how many videos were left out because their name is already in the library or the queue.</summary>
    public int Duplicates { get; set; }
}
