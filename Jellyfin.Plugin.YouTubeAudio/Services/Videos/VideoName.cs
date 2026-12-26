using System;
using System.Text;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Videos;

/// <summary>
/// Turns a video's title into the name its folder and files share.
/// </summary>
internal static class VideoName
{
    // Most file systems allow 255 bytes per name, which leaves room for a language and an extension.
    private const int MaxBytes = 200;

    /// <summary>
    /// Gets the name for a title. It is always one safe path component.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="videoId">The YouTube video ID, for a title with nothing usable in it.</param>
    /// <returns>The name.</returns>
    internal static string Get(string? title, string? videoId)
    {
        var name = Clean(title);
        if (name.Length > 0)
        {
            return name;
        }

        name = Clean(videoId);
        return name.Length > 0 ? name : "Video";
    }

    // Makes one safe name. Unlike the songs' cleaner, a name with nothing usable in it comes back empty.
    private static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var clean = DownloadService.SanitizePathComponent(text);
        if (clean == "Unknown" && !text.Contains("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        while (Encoding.UTF8.GetByteCount(clean) > MaxBytes)
        {
            var cut = clean.Length - 1;
            if (char.IsLowSurrogate(clean[cut]) && cut > 0)
            {
                cut--;
            }

            clean = clean[..cut].TrimEnd(' ', '.', '-');
        }

        return clean;
    }
}
