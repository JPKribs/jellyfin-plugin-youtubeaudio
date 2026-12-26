using System;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Jellyfin.Plugin.YouTubeAudio.Models;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Videos;

/// <summary>
/// Writes the .nfo file beside a video, which gives Jellyfin its title, date, channel and description.
/// </summary>
internal static class VideoNfo
{
    /// <summary>
    /// Writes a video's details.
    /// </summary>
    /// <param name="path">The .nfo file to write.</param>
    /// <param name="item">The video's queue item.</param>
    internal static void Write(string path, QueueItem item)
    {
        var video = item.Video ?? new VideoInfo();
        var root = new XElement("movie", new XElement("title", Text(item.Title)));
        if (!string.IsNullOrWhiteSpace(video.Description))
        {
            root.Add(new XElement("plot", Text(video.Description)));
        }

        if (!string.IsNullOrEmpty(video.Date))
        {
            root.Add(new XElement("premiered", Text(video.Date)));
            root.Add(new XElement("year", Text(video.Date.Split('-')[0])));
        }

        if (!string.IsNullOrWhiteSpace(video.Channel))
        {
            root.Add(new XElement("studio", Text(video.Channel)));
        }

        if (video.Duration is > 0)
        {
            root.Add(new XElement("runtime", Math.Ceiling(video.Duration.Value / 60).ToString(CultureInfo.InvariantCulture)));
        }

        if (!string.IsNullOrEmpty(video.VideoId))
        {
            root.Add(new XElement("uniqueid", new XAttribute("type", "youtube"), new XAttribute("default", "true"), Text(video.VideoId)));
        }

        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using var writer = XmlWriter.Create(path, settings);
        new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root).Save(writer);
    }

    // Drops the control characters and broken surrogates XML cannot hold, which descriptions sometimes carry.
    private static string Text(string? value)
    {
        var text = value ?? string.Empty;
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1]))
            {
                result.Append(text[i]).Append(text[++i]);
            }
            else if (XmlConvert.IsXmlChar(text[i]))
            {
                result.Append(text[i]);
            }
        }

        return result.ToString();
    }
}
