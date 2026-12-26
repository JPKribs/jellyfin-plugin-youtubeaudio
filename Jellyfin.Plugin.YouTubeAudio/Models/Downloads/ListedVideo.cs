namespace Jellyfin.Plugin.YouTubeAudio.Models;

/// <summary>
/// One video in a YouTube playlist.
/// </summary>
/// <param name="Id">The YouTube video ID.</param>
/// <param name="Url">The normalized link to the video.</param>
/// <param name="Title">The title, when YouTube gives one.</param>
/// <param name="Channel">The channel that uploaded it, when YouTube gives one.</param>
internal sealed record ListedVideo(string Id, string Url, string? Title, string? Channel);
