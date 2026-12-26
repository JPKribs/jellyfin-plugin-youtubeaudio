using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Jellyfin.Plugin.YouTubeAudio.Models;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Videos;

/// <summary>
/// Fills in a video's details from the info.json yt-dlp writes beside it.
/// </summary>
internal static class VideoInfoReader
{
    /// <summary>
    /// Reads an info.json into a queue item. A title the user gave is kept, and so are the playlist details from queueing.
    /// </summary>
    /// <param name="path">The info.json file.</param>
    /// <param name="item">The queue item to fill in.</param>
    /// <returns>Whether the file could be read.</returns>
    internal static bool Read(string path, QueueItem item)
    {
        var video = item.Video ??= new VideoInfo();
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            video.VideoId = GetString(root, "id") ?? video.VideoId;
            video.Channel = GetString(root, "channel") ?? GetString(root, "uploader") ?? video.Channel;
            video.Description = GetString(root, "description");
            video.Duration = GetNumber(root, "duration") ?? video.Duration;
            video.Height = (int?)GetNumber(root, "height");
            var date = GetString(root, "release_date") ?? GetString(root, "upload_date");
            if (DateOnly.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                video.Date = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            if (!item.UserTitled)
            {
                item.Title = GetString(root, "title") ?? item.Title;
            }

            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static double? GetNumber(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
