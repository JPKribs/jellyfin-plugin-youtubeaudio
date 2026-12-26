using System.Collections.Generic;

namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// What queueing a link did.
/// </summary>
public class QueueResult
{
    /// <summary>Gets or sets the created queue items.</summary>
    public List<QueueItemDto> Items { get; set; } = new();

    /// <summary>Gets or sets how many videos were left out because their name is already in the library or the queue.</summary>
    public int Duplicates { get; set; }
}
