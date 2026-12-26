using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Videos;

/// <summary>
/// Where a video goes in the library: a folder with its name, holding the video and the files that belong to it.
/// </summary>
/// <param name="Folder">The full path of the video's folder.</param>
/// <param name="Name">The name the folder and its files share.</param>
/// <param name="Extension">The video's extension, with its dot.</param>
/// <param name="IsDuplicate">Whether the library already has something in that folder.</param>
internal sealed record VideoDestination(string Folder, string Name, string Extension, bool IsDuplicate)
{
    /// <summary>Gets the full path of the video.</summary>
    internal string VideoPath => Path.Combine(Folder, Name + Extension);

    /// <summary>
    /// Works out where a video goes. A folder already there with the same name, whatever its case, is the video's own.
    /// </summary>
    /// <param name="library">The library folder.</param>
    /// <param name="name">The name from <see cref="VideoName"/>.</param>
    /// <param name="extension">The video's extension, with its dot.</param>
    /// <returns>The destination.</returns>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Names are cleaned to a single safe path component.")]
    internal static VideoDestination Find(string library, string name, string extension)
    {
        var root = Path.GetFullPath(library);
        var existing = Directory.Exists(Path.Combine(root, name))
            ? Path.Combine(root, name)
            : Directory.EnumerateDirectories(root).FirstOrDefault(folder => string.Equals(Path.GetFileName(folder), name, StringComparison.OrdinalIgnoreCase));
        return existing == null
            ? new VideoDestination(Path.Combine(root, name), name, extension, false)
            : new VideoDestination(existing, GetSpelling(root, existing), extension, Directory.EnumerateFileSystemEntries(existing).Any());
    }

    /// <summary>Gets the full path of a file that belongs to the video, such as its .nfo.</summary>
    /// <param name="suffix">What follows the name, such as <c>.nfo</c>.</param>
    /// <returns>The path.</returns>
    internal string Beside(string suffix) => Path.Combine(Folder, Name + suffix);

    // A disk that ignores case finds the folder under any spelling, so its own one is read back.
    private static string GetSpelling(string root, string folder)
    {
        var name = Path.GetFileName(folder);
        return Directory.EnumerateDirectories(root)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(found => string.Equals(found, name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(found => string.Equals(found, name, StringComparison.Ordinal))
            .FirstOrDefault() ?? name;
    }
}
