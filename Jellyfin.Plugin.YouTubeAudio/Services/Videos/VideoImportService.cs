using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Utilities;
using Siphonophore.Stolon;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Videos;

/// <summary>
/// Lists downloaded videos, edits their details, and imports them into the home video library.
/// </summary>
public sealed class VideoImportService : IDisposable
{
    /// <summary>What follows a video's name in its poster's file name.</summary>
    internal const string PosterSuffix = "-poster.jpeg";

    private static readonly string[] _videoExtensions = [".mp4", ".mkv", ".webm", ".m4v", ".mov", ".avi"];

    private readonly DownloadService _downloadService;
    private readonly QueueDatabaseProvider _dbProvider;
    private readonly ILogger<VideoImportService> _logger;
    private readonly SemaphoreSlim _importLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoImportService"/> class.
    /// </summary>
    /// <param name="downloadService">The download service, which owns the cached files.</param>
    /// <param name="dbProvider">The queue database.</param>
    /// <param name="logger">The logger.</param>
    public VideoImportService(DownloadService downloadService, QueueDatabaseProvider dbProvider, ILogger<VideoImportService> logger)
    {
        _downloadService = downloadService;
        _dbProvider = dbProvider;
        _logger = logger;
    }

    private static PluginConfiguration Config =>
        Plugin.Instance?.Configuration ?? throw new InvalidOperationException("Plugin is not initialized.");

    /// <summary>
    /// Lists the downloaded videos with the place each one is imported to.
    /// </summary>
    /// <returns>The videos, in the order they were queued.</returns>
    public List<VideoDownloadDto> GetVideos()
        => _dbProvider.Database.GetDownloadedItems()
            .Where(item => item.Kind == MediaKind.Video)
            .Select(ToDto)
            .ToList();

    /// <summary>
    /// Saves edited details of downloaded videos.
    /// </summary>
    /// <param name="requests">The edits.</param>
    /// <returns>The edited videos, with the places they are imported to.</returns>
    /// <exception cref="ArgumentException">A title is blank, or a date is not usable. Nothing is saved.</exception>
    /// <exception cref="FileNotFoundException">A video is not a downloaded one. Nothing is saved.</exception>
    public List<VideoDownloadDto> Update(IReadOnlyList<VideoUpdateRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);

        var items = requests.Select(request => Apply(GetDownloaded(request.Id), request)).ToList();
        foreach (var item in items)
        {
            _dbProvider.Database.UpdateVideo(item);
        }

        return items.Select(ToDto).ToList();
    }

    /// <summary>
    /// Gets a downloaded video's file, for playing it before import.
    /// </summary>
    /// <param name="id">The queue item ID.</param>
    /// <returns>The file and its media type, or null when the video is not downloaded.</returns>
    public (string Path, string ContentType)? GetMedia(string id)
    {
        var item = Find(id);
        var path = item == null ? null : _downloadService.GetCachedFilePath(item.FileName);
        return path == null ? null : (path, Path.GetExtension(path) switch
        {
            ".webm" => "video/webm",
            ".mkv" => "video/x-matroska",
            _ => "video/mp4"
        });
    }

    /// <summary>
    /// Gets a downloaded video's poster.
    /// </summary>
    /// <param name="id">The queue item ID.</param>
    /// <returns>The JPEG file, or null when there is none.</returns>
    public string? GetPoster(string id)
        => Find(id) is { } item ? _downloadService.GetCachedFilePath(Path.ChangeExtension(item.FileName, DownloadService.PosterExtension)) : null;

    /// <summary>
    /// Imports downloaded videos into the home video library.
    /// </summary>
    /// <param name="ids">The queue item IDs.</param>
    /// <param name="language">The language of the error messages, or null for US English.</param>
    /// <param name="cancellationToken">Stops between videos. A video being moved is finished.</param>
    /// <returns>What was imported, replaced, skipped and refused.</returns>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Sources use GUID names in the cache, and destinations are cleaned and kept inside the library.")]
    public async Task<ImportResult> ImportAsync(IReadOnlyList<string> ids, string? language, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);

        var result = new ImportResult();
        var library = Config.VideoLibraryPath;
        if (string.IsNullOrWhiteSpace(library))
        {
            result.Errors.Add(StolonTranslations.Get(TranslationKeys.ErrorVideoLibraryNotSet, language));
            return result;
        }

        // An unplugged drive must not be filled in as an ordinary folder on the system disk.
        if (!Directory.Exists(library))
        {
            result.Errors.Add(StolonTranslations.Format(TranslationKeys.ErrorVideoLibraryMissing, language, library));
            return result;
        }

        await _importLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Two videos renamed to one name would otherwise replace each other.
            var imported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in ids.Distinct(StringComparer.Ordinal))
            {
                // Stopping returns what was imported so far, so those videos are still scanned.
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var item = Find(id);
                var source = item == null ? null : _downloadService.GetCachedFilePath(item.FileName);
                if (item == null || source == null)
                {
                    result.Errors.Add(StolonTranslations.Get(TranslationKeys.ErrorDownloadedFileNotFound, language));
                    continue;
                }

                try
                {
                    // Moving to another drive copies the whole video, so it runs off the request's thread.
                    await Task.Run(() => ImportOne(item, source, library, imported, result), CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    result.Errors.Add(StolonTranslations.Format(TranslationKeys.ErrorImportVideo, language, item.Title ?? item.Url, ex.Message));
                    _logger.LogWarning(ex, "Error importing video {Id}", item.Id);
                }
            }
        }
        finally
        {
            _importLock.Release();
        }

        return result;
    }

    /// <inheritdoc />
    public void Dispose() => _importLock.Dispose();

    private static VideoDestination GetDestination(string library, QueueItem item)
        => VideoDestination.Find(library, VideoName.Get(item.Title, item.Video?.VideoId), Path.GetExtension(item.FileName));

    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Sources use GUID names in the cache, and destinations are cleaned and kept inside the library.")]
    private void ImportOne(QueueItem item, string source, string library, HashSet<string> imported, ImportResult result)
    {
        var destination = GetDestination(library, item);
        if (destination.IsDuplicate && (!Config.ReplaceDuplicateVideos || imported.Contains(destination.Folder)))
        {
            result.SkippedIds.Add(item.Id);
            _logger.LogDebug("Skipped duplicate video at {Path}", destination.VideoPath);
            return;
        }

        Directory.CreateDirectory(destination.Folder);
        MoveIntoPlace(source, destination);
        if (destination.IsDuplicate)
        {
            // The old copy may have been another file type or had other subtitles.
            foreach (var extension in _videoExtensions.Where(e => e != destination.Extension))
            {
                File.Delete(destination.Beside(extension));
            }

            foreach (var subtitle in FindSubtitles(destination.VideoPath))
            {
                File.Delete(subtitle.Path);
            }
        }

        try
        {
            SaveExtras(item, source, destination);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The video itself is in the library, so the import stands.
            _logger.LogWarning(ex, "Imported {Path}, but could not save all the files beside it", destination.VideoPath);
        }

        _downloadService.DeleteCachedFiles(item);
        _dbProvider.Database.DeleteItem(item.Id);
        imported.Add(destination.Folder);
        result.ImportedIds.Add(item.Id);
        result.ChangedPaths.Add(destination.VideoPath);
        if (destination.IsDuplicate)
        {
            result.ReplacedIds.Add(item.Id);
        }

        _logger.LogDebug("Imported video to {Path}", destination.VideoPath);
    }

    // Moves the video under a hidden name first, so a scan never sees half a file and a failed copy never damages the
    // video it was to replace.
    private static void MoveIntoPlace(string source, VideoDestination destination)
    {
        var temporary = Path.Combine(destination.Folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Move(source, temporary);
            File.Move(temporary, destination.VideoPath, destination.IsDuplicate);
        }
        catch
        {
            if (!File.Exists(source) && File.Exists(temporary))
            {
                File.Move(temporary, source);
            }
            else
            {
                File.Delete(temporary);
            }

            throw;
        }
    }

    private static void SaveExtras(QueueItem item, string source, VideoDestination destination)
    {
        if (Config.SaveVideoNfo)
        {
            VideoNfo.Write(destination.Beside(".nfo"), item);
        }

        var poster = Path.ChangeExtension(source, DownloadService.PosterExtension);
        if (File.Exists(poster))
        {
            File.Move(poster, destination.Beside(PosterSuffix), destination.IsDuplicate);
        }

        foreach (var (language, path) in FindSubtitles(source))
        {
            var target = destination.Beside("." + language + ".srt");
            if (destination.IsDuplicate || !File.Exists(target))
            {
                File.Move(path, target, destination.IsDuplicate);
            }
        }
    }

    // Finds the "name.language.srt" files beside a video.
    private static List<(string Language, string Path)> FindSubtitles(string videoPath)
    {
        var prefix = Path.GetFileNameWithoutExtension(videoPath) + ".";
        return Directory.EnumerateFiles(Path.GetDirectoryName(videoPath)!, "*.srt")
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Path: path))
            .Where(file => file.Name.StartsWith(prefix, StringComparison.Ordinal) && !file.Name[prefix.Length..].Contains('.', StringComparison.Ordinal))
            .Select(file => (file.Name[prefix.Length..], file.Path))
            .OrderBy(file => file.Item1, StringComparer.Ordinal)
            .ToList();
    }

    private static QueueItem Apply(QueueItem item, VideoUpdateRequest request)
    {
        var video = item.Video ??= new VideoInfo();
        if (request.Title != null)
        {
            var title = request.Title.Trim();
            if (title.Length == 0)
            {
                throw UserMessages.Argument(TranslationKeys.ErrorTitleRequired);
            }

            item.UserTitled |= title != item.Title;
            item.Title = title;
        }

        if (request.Date != null)
        {
            video.Date = string.IsNullOrWhiteSpace(request.Date)
                ? null
                : DateOnly.TryParseExact(request.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? request.Date
                    : throw UserMessages.Argument(TranslationKeys.ErrorDateInvalid);
        }

        if (request.Description != null)
        {
            video.Description = request.Description.Trim();
        }

        return item;
    }

    private QueueItem? Find(string id)
        => _dbProvider.Database.GetItemById(id) is { Kind: MediaKind.Video, Status: QueueStatus.Downloaded } item ? item : null;

    private QueueItem GetDownloaded(string id) => Find(id) ?? throw UserMessages.NotFound(TranslationKeys.ErrorDownloadedFileNotFound);

    private VideoDownloadDto ToDto(QueueItem item)
    {
        var video = item.Video ?? new VideoInfo();
        var dto = new VideoDownloadDto
        {
            Id = item.Id,
            Url = item.Url,
            Title = item.Title ?? string.Empty,
            Channel = video.Channel ?? string.Empty,
            Playlist = video.Playlist ?? string.Empty,
            Date = video.Date ?? string.Empty,
            Description = video.Description ?? string.Empty,
            Container = Path.GetExtension(item.FileName).TrimStart('.').ToUpperInvariant(),
            Height = video.Height,
            Duration = video.Duration,
            Note = item.MatchNote
        };
        if (_downloadService.GetCachedFilePath(item.FileName) is { } path)
        {
            dto.FileSize = new FileInfo(path).Length;
            dto.HasPoster = File.Exists(Path.ChangeExtension(path, DownloadService.PosterExtension));
            dto.Subtitles = FindSubtitles(path).Select(subtitle => subtitle.Language).ToList();
        }

        var name = VideoName.Get(item.Title, video.VideoId);
        dto.Destination = name + "/" + name + Path.GetExtension(item.FileName);
        var library = Config.VideoLibraryPath;
        if (!string.IsNullOrWhiteSpace(library) && Directory.Exists(library))
        {
            try
            {
                var destination = GetDestination(library, item);
                dto.Destination = destination.Name + "/" + Path.GetFileName(destination.VideoPath);
                dto.InLibrary = destination.IsDuplicate;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Could not work out where video {Id} goes", item.Id);
            }
        }

        return dto;
    }
}
