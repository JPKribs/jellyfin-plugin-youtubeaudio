using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Configuration;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services.Catalog;
using Jellyfin.Plugin.YouTubeAudio.Services.Playlists;
using Jellyfin.Plugin.YouTubeAudio.Utilities;
using Siphonophore.Stolon;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;
using YoutubeDLSharp;
using YoutubeDLSharp.Options;

namespace Jellyfin.Plugin.YouTubeAudio.Services;

/// <summary>
/// Handles downloading audio and video from YouTube, managing tags, and importing songs to the library.
/// Registered as singleton because it owns the download lock semaphore.
/// </summary>
public sealed partial class DownloadService : IDisposable
{
    private static readonly HttpClient _httpClient = new();

    // Reads GitHub's "latest release" redirect to learn the newest yt-dlp version without downloading it.
    private static readonly HttpClient _noRedirectClient = new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true });

    private static readonly string[] _commonDenoPaths = ["/opt/homebrew/bin/deno", "/usr/local/bin/deno", "/usr/bin/deno"];

    // How often the plugin-managed yt-dlp is checked for a newer release. YouTube changes often and
    // an outdated yt-dlp gets HTTP 403 for every download.
    private static readonly TimeSpan _ytDlpUpdateInterval = TimeSpan.FromHours(12);

    // Waits before retrying a download or search that failed for a transient reason.
    private static readonly TimeSpan[] _retryDelays = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10)];

    // yt-dlp error text that marks a failure worth retrying (throttling, server or network hiccups).
    private static readonly string[] _transientErrorMarkers =
    [
        "HTTP Error 403", "HTTP Error 429", "HTTP Error 500", "HTTP Error 502", "HTTP Error 503", "HTTP Error 504",
        "timed out", "Connection reset", "Temporary failure", "Unable to download webpage", "unable to download video data"
    ];
    private static readonly string[] _selfUpdateArgs = ["-U"];
    private static readonly string[] _versionArgs = ["--version"];
    private static readonly char[] _newlineChars = ['\r', '\n'];

    /// <summary>Longest file or folder name written to the library, in characters.</summary>
    internal const int MaxPathComponentLength = 100;

    /// <summary>The queue source of a download that replaces a library song.</summary>
    internal const string ReplacementSource = "replace";

    /// <summary>File extensions of songs, for reading an album folder's existing tags.</summary>
    private static readonly HashSet<string> _audioExtensions = new(StringComparer.OrdinalIgnoreCase) { ".opus", ".ogg", ".mp3", ".m4a", ".flac", ".wav", ".aac", ".wma" };

    /// <summary>Embedded cover art size, in pixels (always square).</summary>
    private const int CoverArtSize = 1200;

    /// <summary>How long an ffmpeg remux may run before it is killed.</summary>
    private static readonly TimeSpan _remuxTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Largest cover image accepted from an upload, in bytes.</summary>
    internal const int MaxCoverArtBytes = 10 * 1024 * 1024;

    private readonly ILogger<DownloadService> _logger;
    private readonly QueueDatabaseProvider _dbProvider;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly AppleCatalogClient _catalog;
    private readonly LibraryService _libraryService;
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed in Dispose() method")]
    private readonly SemaphoreSlim _downloadLock = new(1, 1);
    private readonly object _cancelLock = new();
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Disposed in Dispose() method")]
    private CancellationTokenSource _queueCts = new();
    private int _activeRuns;

    /// <summary>
    /// Initializes a new instance of the <see cref="DownloadService"/> class.
    /// </summary>
    public DownloadService(
        ILogger<DownloadService> logger,
        QueueDatabaseProvider dbProvider,
        IMediaEncoder mediaEncoder,
        AppleCatalogClient catalog,
        LibraryService libraryService)
    {
        _logger = logger;
        _dbProvider = dbProvider;
        _mediaEncoder = mediaEncoder;
        _catalog = catalog;
        _libraryService = libraryService;
    }

    /// <summary>
    /// Gets or sets when the plugin-managed yt-dlp and Deno were last checked for updates.
    /// </summary>
    internal DateTime LastToolUpdateCheckUtc { get; set; } = DateTime.MinValue;

    private static PluginConfiguration Config =>
        Plugin.Instance?.Configuration ?? throw new InvalidOperationException("Plugin is not initialized.");

    // ===== Queue Operations =====

    /// <summary>
    /// Queues a YouTube URL for download. If playlist, queues each video individually.
    /// </summary>
    public Task<List<QueueItemDto>> QueueUrlAsync(string url, CancellationToken cancellationToken = default)
        => QueueUrlAsync(url, null, null, null, null, 0, cancellationToken);

    /// <summary>
    /// Queues a YouTube URL for download, applying submitted metadata.
    /// Artist, album, and year are applied to every resulting track. The title is applied only when the URL resolves to a single track.
    /// </summary>
    /// <param name="url">The YouTube URL.</param>
    /// <param name="artist">The artist to tag, or null.</param>
    /// <param name="album">The album to tag, or null.</param>
    /// <param name="year">The release year to tag, or null.</param>
    /// <param name="title">The song title for a single track, or null.</param>
    /// <param name="maxPlaylistItems">The most videos a playlist may have, or 0 for no limit.</param>
    /// <param name="cancellationToken">Cancels the playlist metadata fetch (tied to the HTTP request).</param>
    /// <returns>The created queue items.</returns>
    /// <exception cref="ArgumentException">The URL is not a YouTube link, or the playlist is over the limit.</exception>
    public async Task<List<QueueItemDto>> QueueUrlAsync(string url, string? artist, string? album, int? year, string? title, int maxPlaylistItems = 0, CancellationToken cancellationToken = default)
    {
        RequireKind(MediaKind.Audio);
        if (string.IsNullOrWhiteSpace(url))
        {
            throw UserMessages.Argument(TranslationKeys.MessageEnterYouTubeUrl);
        }

        // Only the normalized link is used from here on: it is what reaches yt-dlp's command line.
        if (!TryNormalizeYouTubeUrl(url, out var normalizedUrl))
        {
            throw UserMessages.Argument(TranslationKeys.ErrorNotYouTubeUrl);
        }

        url = normalizedUrl;

        var ext = Config.AudioFormat.ToFileExtension();
        var db = _dbProvider.Database;
        var createdItems = new List<QueueItem>();
        var now = UtcTime.Format(DateTime.UtcNow);

        // Check if this is a playlist URL
        if (url.Contains("list=", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                await EnsureYtDlpAsync(cancellationToken).ConfigureAwait(false);
                var ytdl = CreateYoutubeDL();
                var fetchOptions = await CreateToolOptionsAsync(cancellationToken).ConfigureAwait(false);
                if (maxPlaylistItems > 0)
                {
                    // Read one entry past the limit: enough to tell an oversized playlist without
                    // fetching all of it.
                    fetchOptions = new OptionSet { PlaylistItems = string.Create(CultureInfo.InvariantCulture, $"1:{maxPlaylistItems + 1}") }.OverrideOptions(fetchOptions);
                }

                var fetchResult = await ytdl.RunVideoDataFetch(url, cancellationToken, overrideOptions: fetchOptions).ConfigureAwait(false);

                if (fetchResult.Success && fetchResult.Data?.Entries != null)
                {
                    if (maxPlaylistItems > 0 && fetchResult.Data.Entries.Length > maxPlaylistItems)
                    {
                        throw UserMessages.Mark(
                            new PlaylistTooLargeException(StolonTranslations.Format(TranslationKeys.ErrorPlaylistTooLarge, null, maxPlaylistItems)),
                            TranslationKeys.ErrorPlaylistTooLarge,
                            maxPlaylistItems);
                    }

                    foreach (var entry in fetchResult.Data.Entries)
                    {
                        // Entry links come from yt-dlp's output; fall back to the plain watch link
                        // whenever one is not a clean YouTube link.
                        var videoUrl = new[] { entry.Url, entry.WebpageUrl, IsValidVideoId(entry.ID) ? "https://www.youtube.com/watch?v=" + entry.ID : null }
                            .Select(candidate => TryNormalizeYouTubeUrl(candidate, out var normalized) ? normalized : null)
                            .FirstOrDefault(candidate => candidate != null);
                        if (videoUrl == null)
                        {
                            continue;
                        }

                        // Derived titles are cleaned at write time; user-supplied titles never are.
                        var entryTitle = string.IsNullOrWhiteSpace(entry.Title)
                            ? null
                            : CleanYouTubeTitle(entry.Title, artist);
                        var item = new QueueItem
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Url = videoUrl,
                            Title = entryTitle,
                            FileName = Guid.NewGuid().ToString("N") + ext,
                            Status = QueueStatus.Queued,
                            CreatedAt = now,
                            UpdatedAt = now,
                            Artist = artist,
                            Album = album,
                            Year = year
                        };
                        db.AddItem(item);
                        createdItems.Add(item);
                    }

                    _logger.LogDebug("Queued {Count} items from playlist {Url}", createdItems.Count, FormatUtilities.SanitizeForLog(url));
                }
                else
                {
                    // Fallback: treat as single video
                    var item = CreateSingleQueueItem(url, ext, now, artist, album, year, title);
                    db.AddItem(item);
                    createdItems.Add(item);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or PlaylistTooLargeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to fetch playlist metadata, queuing as single URL");
                var item = CreateSingleQueueItem(url, ext, now, artist, album, year, title);
                db.AddItem(item);
                createdItems.Add(item);
            }
        }
        else
        {
            var item = CreateSingleQueueItem(url, ext, now, artist, album, year, title);
            db.AddItem(item);
            createdItems.Add(item);
        }

        return createdItems.Select(item => item.ToDto()).ToList();
    }

    /// <summary>
    /// Queues tracks read from a playlist export. Each item starts without a URL; its YouTube
    /// match is searched for when it is downloaded, so a large playlist queues instantly. The
    /// source's title, artist, album and year are authoritative and never cleaned.
    /// </summary>
    /// <param name="source">The playlist source ID.</param>
    /// <param name="tracks">The parsed tracks.</param>
    /// <returns>The created queue items.</returns>
    public List<QueueItemDto> QueuePlaylistTracks(string source, IReadOnlyList<PlaylistTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        RequireKind(MediaKind.Audio);

        var ext = Config.AudioFormat.ToFileExtension();
        var db = _dbProvider.Database;
        var now = UtcTime.Format(DateTime.UtcNow);
        var created = new List<QueueItemDto>(tracks.Count);

        foreach (var track in tracks)
        {
            var item = new QueueItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Url = string.Empty,
                Title = track.Title,
                UserTitled = true,
                FileName = Guid.NewGuid().ToString("N") + ext,
                Status = QueueStatus.Queued,
                CreatedAt = now,
                UpdatedAt = now,
                Artist = track.Artist,
                Album = track.Album,
                Year = track.Year,
                Source = source,
                SourceTrack = track
            };
            db.AddItem(item);
            created.Add(item.ToDto());
        }

        return created;
    }

    /// <summary>
    /// Processes queued items by downloading them.
    /// When ids is provided, only those items are processed, and selected items that previously
    /// failed are retried. Otherwise all queued items are processed.
    /// </summary>
    public async Task ProcessQueueAsync(CancellationToken cancellationToken, IReadOnlyList<string>? ids = null)
    {
        var db = _dbProvider.Database;
        List<QueueItem> queuedItems;

        if (ids != null && ids.Count > 0)
        {
            queuedItems = new List<QueueItem>();
            foreach (var id in ids)
            {
                var item = db.GetItemById(id);
                if (item?.Status == QueueStatus.Error)
                {
                    // Selecting a failed item and starting it again is how it is retried.
                    db.UpdateStatus(item.Id, QueueStatus.Queued);
                    item.Status = QueueStatus.Queued;
                    item.ErrorMessage = null;
                }

                if (item != null && item.Status == QueueStatus.Queued)
                {
                    queuedItems.Add(item);
                }
            }
        }
        else
        {
            queuedItems = db.GetItemsByStatus(QueueStatus.Queued);
        }

        if (queuedItems.Count == 0)
        {
            _logger.LogDebug("No items in queue to process");
            return;
        }

        await _downloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Provision yt-dlp (and keep the plugin-managed copies of it and Deno current) plus the
            // Deno runtime it needs for YouTube, before any download starts.
            await EnsureYtDlpAsync(cancellationToken).ConfigureAwait(false);
            await UpdateManagedToolsIfDueAsync(cancellationToken).ConfigureAwait(false);
            var toolOptions = await CreateToolOptionsAsync(cancellationToken).ConfigureAwait(false);

            var cacheDir = _dbProvider.GetAudioCacheDirectory();
            var ytdl = CreateYoutubeDL();
            ytdl.OutputFolder = cacheDir;
            var spellings = new Lazy<Dictionary<string, string>>(_libraryService.GetArtistSpellings);

            foreach (var candidate in queuedItems)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                // Re-check under the lock: another caller may have processed this item while this
                // run waited for the semaphore, and re-downloading would clobber edited tags.
                var item = db.GetItemById(candidate.Id);
                if (item == null || item.Status != QueueStatus.Queued)
                {
                    continue;
                }

                db.UpdateStatus(item.Id, QueueStatus.Downloading);

                try
                {
                    // Playlist-imported tracks have no URL yet: find the YouTube upload first.
                    if (string.IsNullOrEmpty(item.Url) && !await ResolvePlaylistTrackAsync(ytdl, toolOptions, item, cancellationToken).ConfigureAwait(false))
                    {
                        continue;
                    }

                    // Links are checked when queued, but rows written by older versions were not:
                    // only a normalized YouTube link ever reaches yt-dlp's command line.
                    if (!TryNormalizeYouTubeUrl(item.Url, out var videoUrl))
                    {
                        db.UpdateStatus(item.Id, QueueStatus.Error, "This item's link is not a valid YouTube link.");
                        _logger.LogWarning("Skipped queue item {Id}: its link is not a valid YouTube link", item.Id);
                        continue;
                    }

                    if (item.Kind == MediaKind.Video)
                    {
                        await DownloadVideoAsync(ytdl, item, videoUrl, toolOptions, cacheDir, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    var outputPath = Path.Combine(cacheDir, item.FileName);
                    var nameWithoutExt = Path.GetFileNameWithoutExtension(item.FileName);

                    var options = new OptionSet
                    {
                        WriteInfoJson = true,
                        EmbedThumbnail = false,
                        // A queue item always means one video: playlist URLs are expanded into
                        // individual items at queue time, so never let yt-dlp expand one here.
                        NoPlaylist = true,
                        Output = Path.Combine(cacheDir, nameWithoutExt + ".%(ext)s")
                    };
                    options = options.OverrideOptions(toolOptions);

                    var format = MapToAudioConversionFormat(Config.AudioFormat);
                    var runResult = await RunWithRetriesAsync(
                        () => RunAudioDownloadAsync(ytdl, videoUrl, format, options, cancellationToken),
                        result => result.Success,
                        result => result.ErrorOutput,
                        "download " + videoUrl,
                        cancellationToken).ConfigureAwait(false);

                    if (runResult.Success)
                    {
                        // yt-dlp's AAC postprocessor emits an MP4 whose box header TagLib cannot
                        // parse, so every later tag read/write would otherwise hit the reactive
                        // remux fallback (and submitted metadata would silently fail to apply). A
                        // one-time stream-copy remux now rewrites the container cleanly — no
                        // re-encode, no quality loss — so the cached file is TagLib-healthy.
                        if (Config.AudioFormat == AudioFormat.M4a)
                        {
                            await TryRemuxContainerAsync(outputPath, cancellationToken).ConfigureAwait(false);
                        }

                        // Refine the title from info.json unless the user supplied one at submit
                        // time. Prefers the YouTube Music track name over the (cleaned) video title,
                        // including for playlist entries, which were queued with the flat video title.
                        if (!item.UserTitled)
                        {
                            var infoJsonPath = Path.Combine(cacheDir, nameWithoutExt + ".info.json");
                            if (File.Exists(infoJsonPath))
                            {
                                var title = ExtractTitleFromInfoJson(infoJsonPath);
                                if (!string.IsNullOrEmpty(title))
                                {
                                    db.UpdateTitle(item.Id, title);
                                    item.Title = title;
                                }
                            }
                        }

                        ApplyQueuedMetadata(item, cacheDir);
                        await ApplyCatalogMetadataAsync(item, outputPath, spellings, cancellationToken).ConfigureAwait(false);

                        db.UpdateStatus(item.Id, QueueStatus.Downloaded);
                        _logger.LogDebug("Downloaded {Url} as {FileName}", FormatUtilities.SanitizeForLog(item.Url), item.FileName);
                        await NotifyDownloadedAsync(item).ConfigureAwait(false);
                    }
                    else
                    {
                        // yt-dlp leaves .part, .webm and .info.json files behind when it fails.
                        DeleteCachedFiles(item);
                        var errors = string.Join("; ", runResult.ErrorOutput ?? Array.Empty<string>());
                        db.UpdateStatus(item.Id, QueueStatus.Error, "Download failed: " + errors);
                        _logger.LogWarning("Download failed for {Url}: {Errors}", FormatUtilities.SanitizeForLog(item.Url), FormatUtilities.SanitizeForLog(errors));
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // yt-dlp was killed mid-download: drop its partial files and put the item back
                    // in the queue so it can be downloaded again.
                    DeleteCachedFiles(item);
                    db.UpdateStatus(item.Id, QueueStatus.Queued);
                    _logger.LogDebug("Download cancelled for {Url}", FormatUtilities.SanitizeForLog(item.Url));
                    break;
                }
                catch (Exception ex)
                {
                    DeleteCachedFiles(item);
                    db.UpdateStatus(item.Id, QueueStatus.Error, ex.Message);
                    _logger.LogError(ex, "Error downloading {Url}", FormatUtilities.SanitizeForLog(item.Url));
                }
            }
        }
        finally
        {
            ReleaseDownloadLock();
        }
    }

    /// <summary>
    /// Queues the audio from a YouTube link to replace a song already in the library. The new
    /// download takes the song's tags and cover from its file, and on import is written to the
    /// same path, so the song keeps its place in the library and in playlists.
    /// </summary>
    /// <param name="itemId">The Jellyfin item ID of the song.</param>
    /// <param name="url">The YouTube link with the correct audio.</param>
    /// <returns>The queued item.</returns>
    /// <exception cref="ArgumentException">The link is not a YouTube link, or the song's file cannot be read.</exception>
    /// <exception cref="FileNotFoundException">The song or its file is not in the library.</exception>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "The path is Jellyfin's own library item path.")]
    public QueueItemDto QueueReplacement(Guid itemId, string url)
    {
        RequireKind(MediaKind.Audio);
        if (!TryNormalizeYouTubeUrl(url, out var normalizedUrl))
        {
            throw UserMessages.Argument(TranslationKeys.MessageEnterYouTubeUrl);
        }

        url = normalizedUrl;

        var path = _libraryService.GetSongPath(itemId);
        if (path == null || !File.Exists(path))
        {
            throw UserMessages.NotFound(TranslationKeys.ErrorSongFileNotFound);
        }

        TagLib.File tagFile;
        try
        {
            tagFile = TagLib.File.Create(path);
        }
        catch (Exception ex)
        {
            // TagLib throws all sorts for a damaged or unsupported file.
            throw UserMessages.Argument(TranslationKeys.ErrorSongFileUnreadable, ex);
        }

        PlaylistTrack track;
        using (tagFile)
        {
            var tag = tagFile.Tag;
            var performers = tag.Performers ?? Array.Empty<string>();
            track = new PlaylistTrack
            {
                Title = string.IsNullOrWhiteSpace(tag.Title) ? Path.GetFileNameWithoutExtension(path) : tag.Title,
                Artist = performers.FirstOrDefault(),
                FeaturedArtists = performers.Length > 1 ? performers.Skip(1).ToList() : null,
                AlbumArtist = tag.FirstAlbumArtist,
                Album = tag.Album,
                Year = tag.Year > 0 ? (int)tag.Year : null,
                TrackNumber = tag.Track > 0 ? (int)tag.Track : null,
                TrackCount = tag.TrackCount > 0 ? (int)tag.TrackCount : null,
                DiscNumber = tag.Disc > 0 ? (int)tag.Disc : null,
                DiscCount = tag.DiscCount > 0 ? (int)tag.DiscCount : null,
                Genre = tag.Genres.Length > 0 ? string.Join("; ", tag.Genres) : null,
                Composer = tag.Composers.Length > 0 ? string.Join("; ", tag.Composers) : null,
                DurationSeconds = tagFile.Properties.Duration.TotalSeconds > 0 ? tagFile.Properties.Duration.TotalSeconds : null,
                ReplacesFiles = new List<string> { path },
                ReplaceInPlace = true
            };
        }

        var now = UtcTime.Format(DateTime.UtcNow);
        var item = new QueueItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Url = url,
            Title = track.Title,
            UserTitled = true,
            FileName = Guid.NewGuid().ToString("N") + Config.AudioFormat.ToFileExtension(),
            Status = QueueStatus.Queued,
            CreatedAt = now,
            UpdatedAt = now,
            Artist = track.Artist,
            Album = track.Album,
            Year = track.Year,
            Source = ReplacementSource,
            SourceTrack = track
        };
        _dbProvider.Database.AddItem(item);
        _logger.LogDebug("Queued {Url} to replace {Path}", FormatUtilities.SanitizeForLog(url), path);
        return item.ToDto();
    }

    /// <summary>
    /// Points a queue item at a different YouTube upload (to fix a wrong or failed match) and
    /// queues it again. Its playlist details, metadata and playlist entries are kept; a file
    /// already downloaded from the old link is discarded.
    /// </summary>
    /// <param name="id">The queue item ID.</param>
    /// <param name="url">The YouTube link to use.</param>
    /// <returns>The updated item.</returns>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "File paths use GUID-based names from database lookup.")]
    public QueueItemDto ChangeUrl(string id, string url)
    {
        if (!TryNormalizeYouTubeUrl(url, out var normalizedUrl))
        {
            throw UserMessages.Argument(TranslationKeys.MessageEnterYouTubeUrl);
        }

        url = normalizedUrl;

        var db = _dbProvider.Database;
        var item = db.GetItemById(id) ?? throw UserMessages.NotFound(TranslationKeys.ErrorQueueItemNotFound);
        if (item.Status is QueueStatus.Downloading or QueueStatus.Imported)
        {
            throw UserMessages.Conflict(item.Status == QueueStatus.Downloading
                ? TranslationKeys.ErrorSongDownloading
                : TranslationKeys.ErrorSongInLibrary);
        }

        if (item.Status == QueueStatus.Downloaded)
        {
            DeleteCachedFiles(item);
        }

        if (item is { Kind: MediaKind.Video, Video: not null })
        {
            ForgetVideoDetails(item);
        }

        db.UpdateResolvedUrl(item.Id, url, null);
        db.UpdateStatus(item.Id, QueueStatus.Queued);
        _logger.LogDebug("Changed the YouTube link of {Id} to {Url}", id, FormatUtilities.SanitizeForLog(url));

        return db.GetItemById(id)!.ToDto();
    }

    /// <summary>
    /// Searches YouTube for a playlist-imported track and records the best match on the item.
    /// Marks the item as Error and returns false when nothing acceptable is found.
    /// </summary>
    private async Task<bool> ResolvePlaylistTrackAsync(YoutubeDL ytdl, OptionSet toolOptions, QueueItem item, CancellationToken cancellationToken)
    {
        var db = _dbProvider.Database;
        var track = item.SourceTrack;
        if (track == null)
        {
            db.UpdateStatus(item.Id, QueueStatus.Error, "This item has no YouTube URL or track details to search for.");
            return false;
        }

        var query = YouTubeMatcher.BuildSearchQuery(track);

        // An ISRC finds the official upload directly; it is still checked like any result.
        var isrcMatch = await SearchByIsrcAsync(ytdl, toolOptions, track, cancellationToken).ConfigureAwait(false);
        if (isrcMatch != null)
        {
            AcceptMatch(item, isrcMatch, query);
            return true;
        }

        var search = await RunWithRetriesAsync(
            () => ytdl.RunVideoDataFetch($"ytsearch{YouTubeMatcher.SearchResultCount}:{query}", cancellationToken, flat: true, overrideOptions: toolOptions),
            result => result.Success,
            result => result.ErrorOutput,
            "search " + query,
            cancellationToken).ConfigureAwait(false);

        var candidates = !search.Success
            ? Enumerable.Empty<MatchCandidate>()
            : (search.Data?.Entries ?? Array.Empty<YoutubeDLSharp.Metadata.VideoData>())
                .Where(entry => !string.IsNullOrEmpty(entry.ID))
                .Select(entry => new MatchCandidate(entry.ID, entry.Title ?? string.Empty, entry.Channel ?? entry.Uploader, entry.Duration));

        // Music videos often run longer than the album track, and a signed-out search returns
        // nothing for some words, so try YouTube Music's song results before giving up.
        var match = YouTubeMatcher.PickBest(track, candidates)
            ?? await SearchYouTubeMusicAsync(ytdl, toolOptions, track, cancellationToken).ConfigureAwait(false);
        if (match == null && !search.Success)
        {
            var errors = string.Join("; ", search.ErrorOutput ?? Array.Empty<string>());
            db.UpdateStatus(item.Id, QueueStatus.Error, "YouTube search failed: " + errors);
            _logger.LogWarning("YouTube search failed for {Query}: {Errors}", FormatUtilities.SanitizeForLog(query), FormatUtilities.SanitizeForLog(errors));
            return false;
        }

        if (match == null)
        {
            db.UpdateStatus(item.Id, QueueStatus.Error, $"No matching YouTube upload found for \"{query}\".");
            _logger.LogDebug("No YouTube match for {Query}", FormatUtilities.SanitizeForLog(query));
            return false;
        }

        AcceptMatch(item, match, query);
        return true;
    }

    /// <summary>
    /// Records the chosen YouTube upload on a queue item.
    /// </summary>
    private void AcceptMatch(QueueItem item, MatchResult match, string query)
    {
        var url = "https://www.youtube.com/watch?v=" + match.Candidate.Id;
        var note = YouTubeMatcher.DescribeConcerns(match);
        _dbProvider.Database.UpdateResolvedUrl(item.Id, url, note);
        item.Url = url;
        item.MatchNote = note;
        _logger.LogDebug("Matched {Query} to {Url} ({Title})", FormatUtilities.SanitizeForLog(query), url, FormatUtilities.SanitizeForLog(match.Candidate.Title));
    }

    /// <summary>
    /// Searches YouTube by the track's ISRC (a recording ID that official uploads carry) and
    /// returns an acceptable match, or null. Results are held to the usual title, artist and
    /// length rules, so a wrong ISRC cannot pick a wrong song.
    /// </summary>
    private async Task<MatchResult?> SearchByIsrcAsync(YoutubeDL ytdl, OptionSet toolOptions, PlaylistTrack track, CancellationToken cancellationToken)
    {
        var isrc = track.Isrc?.Trim();
        if (string.IsNullOrEmpty(isrc) || isrc.Length != 12 || !isrc.All(char.IsLetterOrDigit))
        {
            return null;
        }

        var search = await RunWithRetriesAsync(
            () => ytdl.RunVideoDataFetch($"ytsearch3:{isrc}", cancellationToken, flat: true, overrideOptions: toolOptions),
            result => result.Success,
            result => result.ErrorOutput,
            "ISRC search " + isrc,
            cancellationToken).ConfigureAwait(false);
        if (!search.Success)
        {
            return null;
        }

        var candidates = (search.Data?.Entries ?? Array.Empty<YoutubeDLSharp.Metadata.VideoData>())
            .Where(entry => !string.IsNullOrEmpty(entry.ID))
            .Select(entry => new MatchCandidate(entry.ID, entry.Title ?? string.Empty, entry.Channel ?? entry.Uploader, entry.Duration));
        return YouTubeMatcher.PickBest(track, candidates);
    }

    /// <summary>
    /// Looks a track up in YouTube Music's song results and returns an acceptable match, or
    /// null. The search lists songs without their length or artist, so the top few are read in
    /// full and held to the same rules as regular search results.
    /// </summary>
    private async Task<MatchResult?> SearchYouTubeMusicAsync(YoutubeDL ytdl, OptionSet toolOptions, PlaylistTrack track, CancellationToken cancellationToken)
    {
        var url = YouTubeMatcher.BuildMusicSearchUrl(track);
        var listOptions = new OptionSet { PlaylistItems = string.Create(CultureInfo.InvariantCulture, $"1:{YouTubeMatcher.MusicSearchResultCount}") }.OverrideOptions(toolOptions);
        var search = await RunWithRetriesAsync(
            () => ytdl.RunVideoDataFetch(url, cancellationToken, flat: true, overrideOptions: listOptions),
            result => result.Success,
            result => result.ErrorOutput,
            "YouTube Music search " + track.Title,
            cancellationToken).ConfigureAwait(false);
        if (!search.Success)
        {
            return null;
        }

        var candidates = new List<MatchCandidate>();
        foreach (var id in (search.Data?.Entries ?? Array.Empty<YoutubeDLSharp.Metadata.VideoData>())
                     .Select(entry => entry.ID)
                     .Where(IsValidVideoId)
                     .Take(YouTubeMatcher.MusicSearchResultCount))
        {
            var video = await ytdl.RunVideoDataFetch("https://www.youtube.com/watch?v=" + id, cancellationToken, overrideOptions: toolOptions).ConfigureAwait(false);
            if (video.Success && video.Data != null)
            {
                // YouTube Music names the song and artist; fall back to the video title and channel.
                candidates.Add(new MatchCandidate(id, video.Data.Track ?? video.Data.Title ?? string.Empty, video.Data.Artist ?? video.Data.Channel, video.Data.Duration, video.Data.Album));
            }
        }

        var match = YouTubeMatcher.PickBest(track, candidates);
        if (match != null)
        {
            _logger.LogDebug("Found {Title} through YouTube Music", FormatUtilities.SanitizeForLog(track.Title));
        }

        return match;
    }

    /// <summary>
    /// Runs a yt-dlp call, retrying with a short backoff when it fails for a transient reason
    /// (YouTube throttling with 403/429, server errors, network hiccups). Permanent failures, such
    /// as a removed video, are returned straight away.
    /// </summary>
    private async Task<T> RunWithRetriesAsync<T>(
        Func<Task<T>> run,
        Func<T, bool> succeeded,
        Func<T, IEnumerable<string>?> errors,
        string what,
        CancellationToken cancellationToken)
    {
        // A cancelled yt-dlp run can come back as an ordinary failure; never retry or report it.
        var result = await run().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var delay in _retryDelays)
        {
            if (succeeded(result) || !IsTransientFailure(errors(result)))
            {
                break;
            }

            _logger.LogDebug("Retrying {What} in {Seconds}s after a transient failure", FormatUtilities.SanitizeForLog(what), delay.TotalSeconds);
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            result = await run().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return result;
    }

    /// <summary>
    /// Returns whether yt-dlp's error output describes a failure worth retrying.
    /// </summary>
    internal static bool IsTransientFailure(IEnumerable<string>? errorOutput)
    {
        if (errorOutput == null)
        {
            return false;
        }

        var text = string.Join(' ', errorOutput);
        return _transientErrorMarkers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Starts processing the given queue items in the background. Nothing awaits the result, so
    /// failures that abort the whole run (e.g. yt-dlp could not be provisioned) are surfaced by
    /// marking the affected items as Error instead of disappearing with the discarded task.
    /// </summary>
    /// <param name="ids">The queue item ids to process, or null/empty for all queued items.</param>
    public void StartProcessing(IReadOnlyList<string>? ids = null)
    {
        var db = _dbProvider.Database;
        var targetIds = ids is { Count: > 0 }
            ? ids.ToList()
            : db.GetItemsByStatus(QueueStatus.Queued).Select(i => i.Id).ToList();

        if (targetIds.Count == 0)
        {
            return;
        }

        var cancellationToken = GetQueueToken();
        Interlocked.Increment(ref _activeRuns);
        _ = Task.Run(async () =>
        {
            try
            {
                await ProcessQueueAsync(cancellationToken, targetIds).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancelled from the Download tool: items that had not started stay queued.
                foreach (var id in targetIds)
                {
                    if (db.GetItemById(id) is { Status: QueueStatus.Downloading })
                    {
                        db.UpdateStatus(id, QueueStatus.Queued);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Background queue processing failed");
                foreach (var id in targetIds)
                {
                    var item = db.GetItemById(id);
                    if (item != null && item.Status is QueueStatus.Queued or QueueStatus.Downloading)
                    {
                        db.UpdateStatus(id, QueueStatus.Error, "Processing failed: " + ex.Message);
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref _activeRuns);
            }
        });
    }

    /// <summary>
    /// Cancels every running and waiting download run. yt-dlp is stopped, the song it was
    /// downloading goes back to Queued with its partial files deleted, and songs that had not
    /// started stay queued. Later runs are not affected.
    /// </summary>
    /// <returns>True when downloads were running or waiting to run; an Update yt-dlp or reset holding
    /// the download lock is not a download and is not cancelled.</returns>
    public bool CancelDownloads()
    {
        CancellationTokenSource cancelled;
        lock (_cancelLock)
        {
            cancelled = _queueCts;
            _queueCts = new CancellationTokenSource();
        }

        var busy = Volatile.Read(ref _activeRuns) > 0;

        // The old source is left to the collector: a run that is just ending may still read its token.
        cancelled.Cancel();
        if (busy)
        {
            _logger.LogDebug("Downloads cancelled");
        }

        return busy;
    }

    private CancellationToken GetQueueToken()
    {
        lock (_cancelLock)
        {
            return _queueCts.Token;
        }
    }

    /// <summary>
    /// Stops tracking a playlist target.
    /// </summary>
    public void DeletePlaylistTarget(string id) => _dbProvider.Database.DeletePlaylistTarget(id);

    /// <summary>
    /// Lists queued tracks for duplicate detection.
    /// </summary>
    public List<QueuedTrack> GetQueuedTracks()
        => _dbProvider.Database.GetAllItems()
            .Where(item => item.Kind == MediaKind.Audio && !string.IsNullOrWhiteSpace(item.Title))
            .Select(item => new QueuedTrack
            {
                Id = item.Id,
                Title = item.Title!,
                Artist = item.Artist,
                Status = item.Status,
                ReleaseType = item.SourceTrack?.ReleaseType
            })
            .ToList();

    /// <summary>
    /// Gets the queue as the public, read-only page shows it: oldest first, without URLs or
    /// error details.
    /// </summary>
    /// <param name="sourceNames">Display names for playlist source IDs.</param>
    /// <param name="language">The language of the status and source text, or <c>null</c> for US English.</param>
    /// <returns>The queue items the page shows.</returns>
    public List<PublicQueueItem> GetPublicQueue(IReadOnlyDictionary<string, string> sourceNames, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(sourceNames);

        return _dbProvider.Database.GetAllItems()
            .Where(item => item.Status != QueueStatus.Imported)
            .OrderBy(item => item.CreatedAt, StringComparer.Ordinal)
            .Select(item => new PublicQueueItem
            {
                Kind = item.Kind.ToString(),
                Title = item.Title,
                Artist = item.Artist ?? item.Video?.Channel,
                Album = item.Album ?? item.Video?.Playlist,
                StatusCode = (int)item.Status,
                Status = item.Status switch
                {
                    QueueStatus.Queued => StolonTranslations.Get(TranslationKeys.StatusWaitingToDownload, language),
                    QueueStatus.Downloading => StolonTranslations.Get(TranslationKeys.StatusDownloading, language),
                    QueueStatus.Downloaded => StolonTranslations.Get(TranslationKeys.StatusDownloadedNotAdded, language),
                    QueueStatus.Error => StolonTranslations.Get(TranslationKeys.StatusNotDownloaded, language),
                    _ => item.Status.ToString()
                },
                Source = item.Source switch
                {
                    null => "YouTube",
                    ReplacementSource => StolonTranslations.Get(TranslationKeys.LabelReplacement, language),
                    _ => sourceNames.GetValueOrDefault(item.Source) ?? item.Source
                },
                CreatedAt = item.CreatedAt
            })
            .ToList();
    }

    /// <summary>
    /// Gets all queue items as DTOs.
    /// </summary>
    public List<QueueItemDto> GetQueueItems()
    {
        return _dbProvider.Database.GetAllItems()
            .Select(item =>
            {
                var dto = item.ToDto();
                dto.Progress = item.Status == QueueStatus.Downloading ? GetProgress(item.Id) : null;
                return dto;
            })
            .ToList();
    }

    /// <summary>
    /// Gets downloaded songs with metadata populated from tags and info.json.
    /// </summary>
    public async Task<List<QueueItemDto>> GetDownloadedItemsAsync(CancellationToken cancellationToken = default)
    {
        var db = _dbProvider.Database;
        var items = db.GetDownloadedItems().Where(item => item.Kind == MediaKind.Audio).ToList();
        var cacheDir = _dbProvider.GetAudioCacheDirectory();
        var librarySongs = items.Count == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : _libraryService.GetLibraryTracks().Select(t => TrackMetadataCleaner.SongKey(t.Artist, t.Title)).ToHashSet(StringComparer.Ordinal);

        var result = new List<QueueItemDto>(items.Count);
        foreach (var item in items)
        {
            var dto = item.ToDto();
            var filePath = Path.Combine(cacheDir, item.FileName);

            if (File.Exists(filePath))
            {
                dto.FileSize = new FileInfo(filePath).Length;
                await ReadTagsFromFileAsync(filePath, dto, cancellationToken).ConfigureAwait(false);

                // Always check info.json — prefer track name over video title
                var infoJsonPath = GetInfoJsonPath(filePath);
                if (File.Exists(infoJsonPath))
                {
                    PopulateFromInfoJson(infoJsonPath, dto);
                }
            }

            dto.InLibrary = librarySongs.Contains(TrackMetadataCleaner.SongKey(dto.Artist, dto.MetadataTitle));
            result.Add(dto);
        }

        return result;
    }

    /// <summary>
    /// Gets the cached audio file of a downloaded song, for previewing it before import.
    /// Returns null unless the song is downloaded and its file is in the cache folder.
    /// </summary>
    /// <param name="id">The queue item ID.</param>
    /// <returns>The file path and its media type, or null.</returns>
    public (string Path, string ContentType)? GetPreviewFile(string id)
    {
        var item = _dbProvider.Database.GetItemById(id);
        var path = item is { Kind: MediaKind.Audio, Status: QueueStatus.Downloaded } ? GetCachedFilePath(item.FileName) : null;
        return path == null ? null : (path, GetAudioContentType(path));
    }

    /// <summary>
    /// Gets the full path of a file in the cache folder, or null when it is not there.
    /// </summary>
    internal string? GetCachedFilePath(string fileName)
    {
        // File names are GUIDs from the database, but confine the path to the cache anyway.
        var cacheDir = Path.GetFullPath(_dbProvider.GetAudioCacheDirectory());
        var path = Path.GetFullPath(Path.Combine(cacheDir, fileName));
        return path.StartsWith(cacheDir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path)
            ? path
            : null;
    }

    /// <summary>
    /// Gets the cover embedded in a downloaded file, or null when it has none.
    /// </summary>
    public (byte[] Data, string MimeType)? GetCoverArt(string id)
    {
        var file = GetPreviewFile(id);
        if (file == null)
        {
            return null;
        }

        using var tagFile = TagLib.File.Create(file.Value.Path);
        var picture = tagFile.Tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover) ?? tagFile.Tag.Pictures.FirstOrDefault();
        return picture == null || picture.Data.Count == 0
            ? null
            : (picture.Data.Data, string.IsNullOrEmpty(picture.MimeType) ? "image/jpeg" : picture.MimeType);
    }

    /// <summary>
    /// Embeds a cover in a downloaded file, replacing any it had. The image must be a square
    /// JPEG or PNG no larger than <see cref="MaxCoverArtBytes"/>.
    /// </summary>
    /// <exception cref="FileNotFoundException">The item is not a downloaded file.</exception>
    /// <exception cref="ArgumentException">The image is not usable.</exception>
    public void SetCoverArt(string id, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var file = GetPreviewFile(id) ?? throw UserMessages.NotFound(TranslationKeys.ErrorDownloadedFileNotFound);
        if (data.Length > MaxCoverArtBytes)
        {
            throw UserMessages.Argument(TranslationKeys.ErrorImageTooLarge);
        }

        var info = ImageInfo.Read(data) ?? throw UserMessages.Argument(TranslationKeys.ErrorImageType);
        if (info.Width != info.Height)
        {
            throw UserMessages.Argument(TranslationKeys.ErrorCoverNotSquare);
        }

        using var tagFile = TagLib.File.Create(file.Path);
        tagFile.Tag.Pictures = new TagLib.IPicture[] { CreateCover(data, info.MimeType) };
        tagFile.Save();
        _logger.LogDebug("Cover art set for queue item {Id}", id);
    }

    /// <summary>
    /// Embeds the album cover from an official YouTube Music audio track when the file still has
    /// no cover. Those uploads show the cover centred in a 16:9 thumbnail, so its centre square is
    /// cut out with ffmpeg. Fan uploads and music videos are never used. Returns whether a cover
    /// was added.
    /// </summary>
    private async Task<bool> EmbedYouTubeMusicCoverAsync(TagLib.Tag tag, InfoJsonDetails info, CancellationToken cancellationToken)
    {
        if (!Config.EmbedCoverArt || tag.Pictures.Length > 0 || !info.IsArtTrack || string.IsNullOrEmpty(info.VideoId))
        {
            return false;
        }

        var cover = await GetYouTubeMusicCoverAsync(info.VideoId, cancellationToken).ConfigureAwait(false);
        if (cover == null)
        {
            return false;
        }

        tag.Pictures = new TagLib.IPicture[] { CreateCover(cover, "image/jpeg") };
        _logger.LogDebug("Added the YouTube Music cover for video {Id}", info.VideoId);
        return true;
    }

    /// <summary>
    /// Downloads a video's full-size thumbnail and crops its centre square, or returns null.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Temporary files use GUID names in the cache folder.")]
    private async Task<byte[]?> GetYouTubeMusicCoverAsync(string videoId, CancellationToken cancellationToken)
    {
        var ffmpeg = _mediaEncoder.EncoderPath;
        if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg) || !videoId.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
        {
            return null;
        }

        try
        {
            byte[] thumbnail;
            try
            {
                thumbnail = await AppleCatalogClient.GetBytesAsync(_httpClient, new Uri($"https://i.ytimg.com/vi/{videoId}/maxresdefault.jpg"), cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                return null; // no full-size thumbnail; smaller ones are letterboxed
            }

            // Only a 16:9 frame has the cover as its centre square.
            if (ImageInfo.Read(thumbnail) is not { } frame || frame.Width * 9 != frame.Height * 16)
            {
                return null;
            }

            return await CropToSquareJpegAsync(thumbnail, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException || ex.IsUnreachable(cancellationToken))
        {
            _logger.LogWarning(ex, "Could not make a cover from the YouTube thumbnail of {Id}", videoId);
            return null;
        }
    }

    /// <summary>
    /// Converts an image (JPEG, PNG, WebP…) to a JPEG cropped to its centre square, using the
    /// server's ffmpeg. Returns null when ffmpeg is missing or the image cannot be read.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Temporary files use GUID names in the cache folder.")]
    private async Task<byte[]?> CropToSquareJpegAsync(byte[] image, CancellationToken cancellationToken)
    {
        var ffmpeg = _mediaEncoder.EncoderPath;
        if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg))
        {
            return null;
        }

        var cacheDir = _dbProvider.GetAudioCacheDirectory();
        var input = Path.Combine(cacheDir, Guid.NewGuid().ToString("N") + ".cover-in");
        var output = Path.Combine(cacheDir, Guid.NewGuid().ToString("N") + ".cover.jpg");
        try
        {
            await File.WriteAllBytesAsync(input, image, cancellationToken).ConfigureAwait(false);
            await RunProcessAsync(ffmpeg, ["-v", "error", "-y", "-i", input, "-vf", "crop='min(iw,ih)':'min(iw,ih)'", "-q:v", "2", output], TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            if (!File.Exists(output))
            {
                return null;
            }

            var cover = await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false);
            return ImageInfo.Read(cover) is { } square && square.Width == square.Height ? cover : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not convert a cover image");
            return null;
        }
        finally
        {
            File.Delete(input);
            File.Delete(output);
        }
    }

    /// <summary>
    /// Returns the cover of a library album, as a square JPEG, or null when the album is not
    /// in the library or has no cover.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "The path is the image Jellyfin stores for its own library item.")]
    private async Task<byte[]?> GetLibraryAlbumCoverAsync(string? album, string? albumArtist, CancellationToken cancellationToken)
    {
        var path = _libraryService.FindAlbumCoverPath(album, albumArtist);
        return path == null
            ? null
            : await CropToSquareJpegAsync(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Embeds the cover of an existing library album in a downloaded file. Returns false when
    /// the album is not in the library or has no cover.
    /// </summary>
    /// <exception cref="FileNotFoundException">The item is not a downloaded file.</exception>
    public async Task<bool> SetCoverFromLibraryAlbumAsync(string id, string? album, string? albumArtist, CancellationToken cancellationToken)
    {
        var file = GetPreviewFile(id) ?? throw UserMessages.NotFound(TranslationKeys.ErrorDownloadedFileNotFound);
        var cover = await GetLibraryAlbumCoverAsync(album, albumArtist, cancellationToken).ConfigureAwait(false);
        if (cover == null)
        {
            return false;
        }

        using var tagFile = TagLib.File.Create(file.Path);
        tagFile.Tag.Pictures = new TagLib.IPicture[] { CreateCover(cover, "image/jpeg") };
        tagFile.Save();
        _logger.LogDebug("Cover of library album {Album} set for queue item {Id}", FormatUtilities.SanitizeForLog(album), id);
        return true;
    }

    /// <summary>
    /// Downloads the square cover a playlist source links to (Spotify's i.scdn.co images), or
    /// returns null for a missing, foreign or non-square image.
    /// </summary>
    private async Task<byte[]?> DownloadSourceCoverAsync(string? url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "i.scdn.co")
        {
            return null;
        }

        try
        {
            var data = await AppleCatalogClient.GetBytesAsync(_httpClient, uri, cancellationToken).ConfigureAwait(false);
            return ImageInfo.Read(data) is { } image && image.Width == image.Height ? data : null;
        }
        catch (Exception ex) when (ex.IsUnreachable(cancellationToken))
        {
            _logger.LogWarning(ex, "Could not download the cover {Url}", FormatUtilities.SanitizeForLog(url));
            return null;
        }
    }

    private static TagLib.Picture CreateCover(byte[] data, string mimeType)
        => new(new TagLib.ByteVector(data)) { Type = TagLib.PictureType.FrontCover, MimeType = mimeType, Description = "Cover" };

    /// <summary>
    /// Maps a cached audio file to the media type browsers expect for playback.
    /// </summary>
    internal static string GetAudioContentType(string path)
        => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".opus" => "audio/ogg",
            ".mp3" => "audio/mpeg",
            ".m4a" => "audio/mp4",
            _ => "application/octet-stream"
        };

    // ===== Tag Operations =====

    /// <summary>
    /// Saves metadata tags to a cached audio file.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "File paths use GUID-based names from database lookup, not user input.")]
    public async Task SaveTagsAsync(TagUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var db = _dbProvider.Database;
        var item = db.GetItemById(request.Id);
        if (item is not { Kind: MediaKind.Audio })
        {
            throw UserMessages.NotFound(TranslationKeys.ErrorQueueItemNotFound);
        }

        var filePath = Path.Combine(_dbProvider.GetAudioCacheDirectory(), item.FileName);
        if (!File.Exists(filePath))
        {
            throw UserMessages.NotFound(TranslationKeys.ErrorDownloadedFileNotFound);
        }

        TagLib.File? tagFile = null;
        try
        {
            tagFile = TagLib.File.Create(filePath);
        }
        catch (Exception ex) when (ex is ArgumentNullException or TagLib.CorruptFileException)
        {
            _logger.LogDebug(ex, "TagLib failed to read {File}, attempting ffmpeg remux", item.FileName);
            if (await TryRemuxContainerAsync(filePath, cancellationToken).ConfigureAwait(false))
            {
                tagFile = TagLib.File.Create(filePath);
            }
            else
            {
                throw new InvalidOperationException($"File is corrupt and remux failed: {item.FileName}", ex);
            }
        }

        using var _ = tagFile;

        tagFile.Tag.Title = request.Title;

        // Build performers array: primary artist + optional featured artist(s)
        var performers = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Artist))
        {
            performers.Add(request.Artist);
        }

        if (!string.IsNullOrWhiteSpace(request.FeaturedArtist))
        {
            performers.AddRange(request.FeaturedArtist.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        tagFile.Tag.Performers = performers.ToArray();

        // Album artist: use explicit value, or default to primary artist
        var albumArtist = !string.IsNullOrWhiteSpace(request.AlbumArtist)
            ? request.AlbumArtist
            : request.Artist;
        tagFile.Tag.AlbumArtists = !string.IsNullOrWhiteSpace(albumArtist)
            ? new[] { albumArtist }
            : Array.Empty<string>();

        tagFile.Tag.Album = request.Album;
        tagFile.Tag.Track = request.TrackNumber.HasValue ? (uint)request.TrackNumber.Value : 0;
        tagFile.Tag.Year = request.Year.HasValue ? (uint)request.Year.Value : 0;
        tagFile.Tag.Genres = ParseGenres(request.Genre);

        // Embedded cover art (from the catalog lookup) is kept.
        tagFile.Save();

        _logger.LogDebug("Tags saved for queue item {Id} ({FileName})", request.Id, item.FileName);
    }

    /// <summary>
    /// Writes metadata supplied at submit time onto the downloaded file so it carries through import.
    /// Only the submitted fields are written; auto-detected fields are left for the admin to refine.
    /// </summary>
    /// <param name="item">The queue item carrying the submitted metadata.</param>
    /// <param name="cacheDir">The audio cache directory.</param>
    private void ApplyQueuedMetadata(QueueItem item, string cacheDir)
    {
        var hasMetadata = !string.IsNullOrWhiteSpace(item.Artist)
            || !string.IsNullOrWhiteSpace(item.Album)
            || item.Year.HasValue
            || !string.IsNullOrWhiteSpace(item.Title)
            || item.SourceTrack != null;
        if (!hasMetadata)
        {
            return;
        }

        var filePath = Path.Combine(cacheDir, item.FileName);
        if (!File.Exists(filePath))
        {
            return;
        }

        try
        {
            using var tagFile = TagLib.File.Create(filePath);

            if (!string.IsNullOrWhiteSpace(item.Title))
            {
                tagFile.Tag.Title = item.Title;
            }

            if (!string.IsNullOrWhiteSpace(item.Artist))
            {
                tagFile.Tag.Performers = new[] { item.Artist! };
                tagFile.Tag.AlbumArtists = new[] { item.Artist! };
            }

            if (!string.IsNullOrWhiteSpace(item.Album))
            {
                tagFile.Tag.Album = item.Album;
            }

            if (item.Year.HasValue)
            {
                tagFile.Tag.Year = (uint)item.Year.Value;
            }

            if (item.SourceTrack != null)
            {
                ApplySourceTrackTags(tagFile.Tag, item.SourceTrack);
            }

            tagFile.Save();
            _logger.LogDebug("Applied submitted metadata to {FileName}", item.FileName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to apply submitted metadata to {FileName}", item.FileName);
        }
    }

    /// <summary>
    /// Looks a download up in Apple's catalog and fills in what YouTube does not provide: the
    /// title, album, album artist, release year, track and disc numbers, genre and cover art. Only a
    /// confident match is used. A title, artist, album or year given when the song was queued
    /// is kept. Playlist imports already carry the export's details, so they only get the
    /// cover. A failed or empty lookup leaves the file as it is.
    /// </summary>
    /// <param name="item">The downloaded queue item.</param>
    /// <param name="filePath">The downloaded file in the cache.</param>
    /// <param name="spellings">The library's artist spellings, read at most once per download run since they list every song in the library.</param>
    /// <param name="cancellationToken">Stops the lookup.</param>
    private async Task ApplyCatalogMetadataAsync(QueueItem item, string filePath, Lazy<Dictionary<string, string>> spellings, CancellationToken cancellationToken)
    {
        var lookUp = Config.LookUpCatalogMetadata;
        if ((!lookUp && !Config.EmbedCoverArt) || !File.Exists(filePath))
        {
            return;
        }

        try
        {
            var info = ReadInfoJson(GetInfoJsonPath(filePath));
            using var tagFile = TagLib.File.Create(filePath);
            var tag = tagFile.Tag;
            var artist = !string.IsNullOrWhiteSpace(item.Artist) ? item.Artist : tag.FirstPerformer ?? info.Artist;
            var title = tag.Title ?? item.Title;
            var duration = tagFile.Properties.Duration.TotalSeconds > 0 ? tagFile.Properties.Duration.TotalSeconds : info.Duration;

            // A replacement keeps the cover of the file it replaces.
            if (item.SourceTrack is { ReplaceInPlace: true, ReplacesFiles: [var replaced] } && tag.Pictures.Length == 0 && File.Exists(replaced))
            {
                using var old = TagLib.File.Create(replaced);
                if (old.Tag.Pictures.Length > 0)
                {
                    tag.Pictures = old.Tag.Pictures;
                }
            }

            // A source that supplies its own cover (Spotify) needs no lookup for one.
            if (Config.EmbedCoverArt && tag.Pictures.Length == 0 && await DownloadSourceCoverAsync(item.SourceTrack?.ArtworkUrl, cancellationToken).ConfigureAwait(false) is { } sourceCover)
            {
                tag.Pictures = new TagLib.IPicture[] { CreateCover(sourceCover, "image/jpeg") };
            }

            var song = await _catalog.FindSongAsync(artist, title, duration, cancellationToken).ConfigureAwait(false);
            if (song == null)
            {
                _logger.LogDebug("No Apple Music match for {Artist} - {Title}", FormatUtilities.SanitizeForLog(artist), FormatUtilities.SanitizeForLog(title));
                if (await EmbedYouTubeMusicCoverAsync(tag, info, cancellationToken).ConfigureAwait(false))
                {
                    tagFile.Save();
                }

                return;
            }

            if (lookUp && item.SourceTrack == null)
            {
                // Apple's title is cleaner than a video title; a title typed by the user stays.
                var (appleTitle, _) = TrackMetadataCleaner.ExtractFeatured(song.TrackName);
                appleTitle = TrackMetadataCleaner.StripTitleDesignations(appleTitle);
                if (!item.UserTitled && appleTitle.Length > 0)
                {
                    tag.Title = appleTitle;
                    _dbProvider.Database.UpdateTitle(item.Id, appleTitle);
                    item.Title = appleTitle;
                }

                if (string.IsNullOrWhiteSpace(item.Artist))
                {
                    var (_, titleFeatured) = TrackMetadataCleaner.ExtractFeatured(song.TrackName);
                    var performers = await ResolveCreditAsync(song.ArtistName, spellings.Value, cancellationToken).ConfigureAwait(false);
                    tag.Performers = performers.Concat(titleFeatured)
                        .DistinctBy(TrackMetadataCleaner.Normalize, StringComparer.Ordinal)
                        .ToArray();
                    tag.AlbumArtists = new[] { await ResolveAlbumArtistAsync(song.AlbumArtist, spellings.Value, cancellationToken).ConfigureAwait(false) };
                }

                if (string.IsNullOrWhiteSpace(item.Album))
                {
                    tag.Album = CatalogMatcher.CleanAlbumName(song.AlbumName);
                }

                if (!item.Year.HasValue && song.Year.HasValue)
                {
                    tag.Year = (uint)song.Year.Value;
                }

                tag.Track = (uint)(song.TrackNumber ?? 0);
                tag.TrackCount = (uint)(song.TrackCount ?? 0);
                tag.Disc = (uint)(song.DiscNumber ?? 0);
                tag.DiscCount = (uint)(song.DiscCount ?? 0);
                if (tag.Genres.Length == 0 && !string.IsNullOrWhiteSpace(song.Genre))
                {
                    tag.Genres = ParseGenres(song.Genre);
                }
            }

            // Spotify exports carry no genre; Apple's fills the gap.
            if (lookUp && item.SourceTrack != null && tag.Genres.Length == 0 && !string.IsNullOrWhiteSpace(song.Genre))
            {
                tag.Genres = ParseGenres(song.Genre);
            }

            if (Config.EmbedCoverArt && tag.Pictures.Length == 0)
            {
                var artwork = await _catalog.GetArtworkAsync(song.ArtworkUrl, CoverArtSize, cancellationToken).ConfigureAwait(false);
                if (artwork is { Length: > 0 } && ImageInfo.Read(artwork) is { } art && art.Width == art.Height)
                {
                    tag.Pictures = new TagLib.IPicture[] { CreateCover(artwork, art.MimeType) };
                }
            }

            await EmbedYouTubeMusicCoverAsync(tag, info, cancellationToken).ConfigureAwait(false);
            tagFile.Save();
            _logger.LogDebug("Matched {Artist} - {Title} to {Album} ({Year}) on Apple Music", FormatUtilities.SanitizeForLog(artist), FormatUtilities.SanitizeForLog(title), FormatUtilities.SanitizeForLog(song.AlbumName), song.Year);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Apple Music lookup failed for {FileName}", item.FileName);
        }
    }

    /// <summary>
    /// Splits a joint artist credit into its artists, keeping names the library or Apple knows
    /// as a single act whole, and spells each one the way the library already does.
    /// </summary>
    private async Task<List<string>> ResolveCreditAsync(string credit, Dictionary<string, string> spellings, CancellationToken cancellationToken)
    {
        if (!Config.LookUpCatalogMetadata)
        {
            // Without Apple's artist list, "Simon & Garfunkel" cannot be told from a joint
            // credit, so only the explicit multi-artist separator splits.
            return credit.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(name => spellings.GetValueOrDefault(TrackMetadataCleaner.Normalize(name), name))
                .ToList();
        }

        var oneActs = new HashSet<string>(StringComparer.Ordinal);

        // The whole credit and any "A & B" pair inside a list could be one act's name.
        var candidates = new[] { credit }
            .Concat(credit.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(c => c.Contains(" & ", StringComparison.Ordinal) || c.Contains(',', StringComparison.Ordinal) || c.Contains(';', StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var key = TrackMetadataCleaner.Normalize(candidate);
            if (spellings.ContainsKey(key)
                || (Config.LookUpCatalogMetadata && await _catalog.IsArtistAsync(candidate, cancellationToken).ConfigureAwait(false)))
            {
                oneActs.Add(key);
            }
        }

        return TrackMetadataCleaner.SplitCredit(credit, name => oneActs.Contains(TrackMetadataCleaner.Normalize(name)))
            .Select(name => spellings.GetValueOrDefault(TrackMetadataCleaner.Normalize(name), name))
            .ToList();
    }

    /// <summary>
    /// Gets the album artist for a credit: "Various Artists" stays, a joint credit is filed
    /// under its first artist, and the library's spelling is used.
    /// </summary>
    private async Task<string> ResolveAlbumArtistAsync(string credit, Dictionary<string, string> spellings, CancellationToken cancellationToken)
    {
        if (string.Equals(credit, "Various Artists", StringComparison.OrdinalIgnoreCase))
        {
            return credit;
        }

        var artists = await ResolveCreditAsync(credit, spellings, cancellationToken).ConfigureAwait(false);
        return artists.Count > 0 ? artists[0] : credit;
    }

    /// <summary>
    /// Writes the playlist export's extra fields (beyond title, artist, album and year). Only
    /// fields the source provided are written. The album artist replaces the track artist that
    /// was written as album artist, so compilations file under "Various Artists".
    /// </summary>
    internal static void ApplySourceTrackTags(TagLib.Tag tag, PlaylistTrack track)
    {
        // Primary artist first, then featured: how the Import tool reads performers back.
        if (track.FeaturedArtists is { Count: > 0 } && !string.IsNullOrWhiteSpace(track.Artist))
        {
            tag.Performers = new[] { track.Artist }.Concat(track.FeaturedArtists).ToArray();
        }

        if (!string.IsNullOrWhiteSpace(track.AlbumArtist))
        {
            tag.AlbumArtists = new[] { track.AlbumArtist };
        }

        // Exports credit composers as one string ("A, B & C"); each is a separate person.
        if (!string.IsNullOrWhiteSpace(track.Composer))
        {
            tag.Composers = TrackMetadataCleaner.SplitCredit(track.Composer).ToArray();
        }

        if (!string.IsNullOrWhiteSpace(track.Genre))
        {
            tag.Genres = ParseGenres(track.Genre);
        }

        if (track.TrackNumber.HasValue)
        {
            tag.Track = (uint)track.TrackNumber.Value;
        }

        if (track.TrackCount.HasValue)
        {
            tag.TrackCount = (uint)track.TrackCount.Value;
        }

        if (track.DiscNumber.HasValue)
        {
            tag.Disc = (uint)track.DiscNumber.Value;
        }

        if (track.DiscCount.HasValue)
        {
            tag.DiscCount = (uint)track.DiscCount.Value;
        }
    }

    // ===== Import Operations =====

    /// <summary>
    /// Imports downloaded files to the Jellyfin music library.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "File paths use GUID-based names from database lookup; destination paths are sanitized.")]
    public async Task<ImportResult> ImportToLibraryAsync(List<string> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);

        var result = new ImportResult();
        var db = _dbProvider.Database;
        var libraryPath = Config.MusicLibraryPath;

        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            result.Errors.Add("Music library is not configured. Please select a library in Settings.");
            return result;
        }

        var cacheDir = _dbProvider.GetAudioCacheDirectory();
        var spellings = _libraryService.GetArtistSpellings();

        foreach (var id in ids)
        {
            try
            {
                var item = db.GetItemById(id);
                if (item is not { Kind: MediaKind.Audio })
                {
                    result.Errors.Add($"Queue item not found: {id}");
                    continue;
                }

                if (item.Status != QueueStatus.Downloaded)
                {
                    result.Errors.Add($"Item {item.Title ?? item.Id} is not in Downloaded status.");
                    continue;
                }

                var sourcePath = Path.Combine(cacheDir, item.FileName);
                if (!File.Exists(sourcePath))
                {
                    result.Errors.Add($"Audio file not found for {item.Title ?? item.Id}");
                    continue;
                }

                // Read tags to determine destination path.
                // Some Opus files have corrupt Vorbis Comment headers; remux with ffmpeg if needed.
                TagLib.File? tagFile = null;
                try
                {
                    tagFile = TagLib.File.Create(sourcePath);
                }
                catch (Exception ex) when (ex is ArgumentNullException or TagLib.CorruptFileException)
                {
                    _logger.LogDebug(ex, "TagLib failed to read {File}, attempting ffmpeg remux", item.FileName);
                    if (await TryRemuxContainerAsync(sourcePath, cancellationToken).ConfigureAwait(false))
                    {
                        tagFile = TagLib.File.Create(sourcePath);
                    }
                    else
                    {
                        result.Errors.Add($"Cannot read tags for {item.Title ?? item.Id}: file is corrupt and remux failed.");
                        continue;
                    }
                }

                string title;
                string ext;
                string destDir;
                string destPath;
                bool isDuplicate;

                using (tagFile)
                {
                    await NormalizeArtistsAsync(tagFile, spellings, cancellationToken).ConfigureAwait(false);

                    // Join the library's own folders for this artist and album when the names
                    // differ only in case, punctuation or year ("LANG LANG" joins "Lang Lang", "PIANO
                    // book (2020)" joins "Piano Book (2019)"), and take that album's name and year so
                    // Jellyfin keeps the songs together.
                    var replacingInPlace = item.SourceTrack is { ReplaceInPlace: true, ReplacesFiles: [var target] } && File.Exists(target);
                    var artistDir = FindMatchingFolder(libraryPath, SanitizePathComponent(tagFile.Tag.FirstAlbumArtist ?? tagFile.Tag.FirstPerformer ?? "Unknown Artist"), false);
                    var albumDir = artistDir == null || replacingInPlace ? null : FindMatchingFolder(artistDir, SanitizePathComponent(tagFile.Tag.Album ?? "Unknown Album"), true);
                    if (albumDir != null && AdoptAlbumTags(tagFile.Tag, albumDir))
                    {
                        tagFile.Save();
                    }

                    // A file joining an album the library already has takes that album's cover.
                    if (Config.EmbedCoverArt && tagFile.Tag.Pictures.Length == 0
                        && await GetLibraryAlbumCoverAsync(tagFile.Tag.Album, tagFile.Tag.FirstAlbumArtist ?? tagFile.Tag.FirstPerformer, cancellationToken).ConfigureAwait(false) is { } albumCover)
                    {
                        tagFile.Tag.Pictures = new TagLib.IPicture[] { CreateCover(albumCover, "image/jpeg") };
                        tagFile.Save();
                    }

                    // Titles are cleaned when written (queue/download time) and user edits are
                    // saved verbatim, so trust the tag as-is here — re-cleaning would mangle a
                    // deliberately saved title like "Song (Lyrics)".
                    var rawTitle = tagFile.Tag.Title;
                    if (string.IsNullOrWhiteSpace(rawTitle))
                    {
                        rawTitle = Path.GetFileNameWithoutExtension(item.FileName);
                    }

                    var artist = SanitizePathComponent(tagFile.Tag.FirstAlbumArtist ?? tagFile.Tag.FirstPerformer ?? "Unknown Artist");
                    var album = SanitizePathComponent(tagFile.Tag.Album ?? "Unknown Album");
                    var year = tagFile.Tag.Year > 0 ? tagFile.Tag.Year.ToString(CultureInfo.InvariantCulture) : string.Empty;
                    title = SanitizePathComponent(rawTitle);
                    ext = Path.GetExtension(item.FileName);

                    // Build: library/artist/album (year)/title.ext
                    var albumFolder = !string.IsNullOrEmpty(year) ? $"{album} ({year})" : album;
                    destDir = albumDir ?? Path.Combine(artistDir ?? Path.Combine(libraryPath, artist), albumFolder);
                    destPath = Path.Combine(destDir, title + ext);

                    // A replacement takes the exact place of the file it replaces (a different
                    // format keeps the name and changes only the extension).
                    if (item.SourceTrack is { ReplaceInPlace: true, ReplacesFiles: [var replacing] } && File.Exists(replacing))
                    {
                        destPath = Path.ChangeExtension(replacing, ext);
                        destDir = Path.GetDirectoryName(destPath)!;
                        Directory.CreateDirectory(destDir);
                        isDuplicate = File.Exists(destPath);
                    }
                    else
                    {
                        // Another song with the same title on the album (an "Interlude", a reprise,
                        // told apart by its track number) gets its own file; anything else with the
                        // same name is a duplicate.
                        Directory.CreateDirectory(destDir);
                        (destPath, isDuplicate) = ChooseDestination(destDir, title, ext, tagFile.Tag);
                    }
                }

                // Handle duplicates based on setting
                if (isDuplicate && !Config.ReplaceDuplicates && item.SourceTrack?.ReplaceInPlace != true)
                {
                    result.SkippedIds.Add(id);
                    _logger.LogDebug("Skipped duplicate {Title} at {Dest}", title, destPath);
                    continue;
                }

                // Move file with cross-volume fallback
                try
                {
                    File.Move(sourcePath, destPath, overwrite: true);
                }
                catch (IOException)
                {
                    // Cross-volume: fallback to copy + delete
                    File.Copy(sourcePath, destPath, overwrite: true);
                    File.Delete(sourcePath);
                }

                // An album version replaces the single (or other lesser version) already in the library.
                if (item.SourceTrack?.ReplacesFiles is { Count: > 0 } replaced)
                {
                    var removed = RemoveReplacedFiles(replaced, destPath, libraryPath, result.ChangedPaths);
                    result.RemovedFiles += removed;

                    // Playlists holding the deleted single should get the album version instead.
                    if (removed > 0)
                    {
                        db.ResetPlaylistEntriesForSong(TrackMetadataCleaner.SongKey(item.Artist, item.Title));
                    }
                }

                // Clean up info.json from cache
                var infoJsonPath = GetInfoJsonPath(sourcePath);
                if (File.Exists(infoJsonPath))
                {
                    File.Delete(infoJsonPath);
                }

                // The file has left the cache, so the queue row has nothing left to track. Playlists
                // waiting on this song now wait for the library scan instead.
                db.MarkPlaylistEntriesImported(TrackMetadataCleaner.SongKey(item.Artist, item.Title));
                db.DeleteItem(id);
                result.ImportedIds.Add(id);
                result.ChangedPaths.Add(destPath);
                if (isDuplicate)
                {
                    result.ReplacedIds.Add(id);
                    _logger.LogDebug("Replaced {Title} at {Dest}", title, destPath);
                }
                else
                {
                    _logger.LogDebug("Imported {Title} to {Dest}", title, destPath);
                }
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Failed to import {id}: {ex.Message}");
                _logger.LogWarning(ex, "Error importing queue item {Id}", id);
            }
        }

        return result;
    }

    /// <summary>
    /// Final artist cleanup before a file is filed: joint credits are split into separate
    /// artists (the album files under the first) and composers, and each artist is spelled
    /// the way the library already spells it. Saves the file only when something changed.
    /// </summary>
    private async Task NormalizeArtistsAsync(TagLib.File tagFile, Dictionary<string, string> spellings, CancellationToken cancellationToken)
    {
        var tag = tagFile.Tag;
        var performers = new List<string>();
        foreach (var credit in tag.Performers ?? Array.Empty<string>())
        {
            performers.AddRange(await ResolveCreditAsync(credit, spellings, cancellationToken).ConfigureAwait(false));
        }

        performers = performers.DistinctBy(TrackMetadataCleaner.Normalize, StringComparer.Ordinal).ToList();
        var albumArtists = new List<string>();
        foreach (var credit in tag.AlbumArtists ?? Array.Empty<string>())
        {
            albumArtists.Add(await ResolveAlbumArtistAsync(credit, spellings, cancellationToken).ConfigureAwait(false));
        }

        albumArtists = albumArtists.DistinctBy(TrackMetadataCleaner.Normalize, StringComparer.Ordinal).ToList();

        // Composers too: "A, B & C" is three people.
        var composers = (tag.Composers ?? Array.Empty<string>())
            .SelectMany(credit => TrackMetadataCleaner.SplitCredit(credit))
            .DistinctBy(TrackMetadataCleaner.Normalize, StringComparer.Ordinal)
            .ToList();
        if (performers.SequenceEqual(tag.Performers ?? Array.Empty<string>(), StringComparer.Ordinal)
            && albumArtists.SequenceEqual(tag.AlbumArtists ?? Array.Empty<string>(), StringComparer.Ordinal)
            && composers.SequenceEqual(tag.Composers ?? Array.Empty<string>(), StringComparer.Ordinal))
        {
            return;
        }

        tag.Performers = performers.ToArray();
        tag.AlbumArtists = albumArtists.ToArray();
        tag.Composers = composers.ToArray();
        tagFile.Save();
    }

    /// <summary>
    /// Finds the folder in <paramref name="parent"/> whose name matches <paramref name="name"/>
    /// apart from case, spacing and punctuation (and, for an album, its "(year)" suffix), or
    /// null when there is none. An exact match wins, then one differing only in case.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Folders inside the configured music library.")]
    internal static string? FindMatchingFolder(string parent, string name, bool ignoreYear)
    {
        if (!Directory.Exists(parent))
        {
            return null;
        }

        string Key(string folder) => TrackMetadataCleaner.Normalize(ignoreYear ? FolderYearRegex().Replace(folder, string.Empty) : folder);
        var key = Key(name);
        var wanted = ignoreYear ? FolderYearRegex().Replace(name, string.Empty) : name;
        if (key.Length == 0)
        {
            return null;
        }

        return Directory.EnumerateDirectories(parent)
            .Select(dir => (Path: dir, Name: Path.GetFileName(dir)))
            .Where(dir => string.Equals(Key(dir.Name), key, StringComparison.Ordinal))
            .OrderByDescending(dir => string.Equals(dir.Name, name, StringComparison.Ordinal))
            .ThenByDescending(dir => string.Equals(ignoreYear ? FolderYearRegex().Replace(dir.Name, string.Empty) : dir.Name, wanted, StringComparison.OrdinalIgnoreCase))
            .ThenBy(dir => dir.Name, StringComparer.Ordinal)
            .Select(dir => dir.Path)
            .FirstOrDefault();
    }

    /// <summary>
    /// Gives a tag the album name, year and album artist of the songs already in
    /// <paramref name="albumDir"/>, where they name the same album and artist. Returns true
    /// when the tag changed.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Files inside the configured music library.")]
    internal static bool AdoptAlbumTags(TagLib.Tag tag, string albumDir)
    {
        foreach (var file in Directory.EnumerateFiles(albumDir).Where(f => _audioExtensions.Contains(Path.GetExtension(f))).Order(StringComparer.Ordinal))
        {
            try
            {
                using var existing = TagLib.File.Create(file);
                var album = existing.Tag.Album;
                if (string.IsNullOrWhiteSpace(album) || TrackMetadataCleaner.Normalize(album) != TrackMetadataCleaner.Normalize(tag.Album))
                {
                    continue;
                }

                var changed = !string.Equals(tag.Album, album, StringComparison.Ordinal);
                tag.Album = album;
                if (existing.Tag.Year > 0 && tag.Year != existing.Tag.Year)
                {
                    tag.Year = existing.Tag.Year;
                    changed = true;
                }

                var albumArtists = existing.Tag.AlbumArtists;
                if (albumArtists.Length > 0 && !albumArtists.SequenceEqual(tag.AlbumArtists, StringComparer.Ordinal)
                    && TrackMetadataCleaner.Normalize(albumArtists[0]) == TrackMetadataCleaner.Normalize(tag.FirstAlbumArtist ?? tag.FirstPerformer))
                {
                    tag.AlbumArtists = albumArtists;
                    changed = true;
                }

                return changed;
            }
            catch (Exception)
            {
                // TagLib throws all sorts for a damaged file; try the next song in the folder.
            }
        }

        return false;
    }

    [GeneratedRegex(@"\s*\(\d{4}\)\s*$")]
    private static partial Regex FolderYearRegex();

    /// <summary>
    /// Deletes library files superseded by a better version of the same song, then removes any
    /// album or artist folders left empty. Only files inside the import library are touched.
    /// </summary>
    /// <returns>The number of files deleted.</returns>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Paths come from Jellyfin's own library items and are confined to the configured library root.")]
    private int RemoveReplacedFiles(IEnumerable<string> paths, string keptPath, string libraryPath, List<string> changedPaths)
    {
        var root = Path.GetFullPath(libraryPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var kept = Path.GetFullPath(keptPath);
        var removed = 0;

        foreach (var path in paths)
        {
            try
            {
                var full = Path.GetFullPath(path);
                if (!full.StartsWith(root, StringComparison.Ordinal) || string.Equals(full, kept, StringComparison.Ordinal) || !File.Exists(full))
                {
                    continue;
                }

                File.Delete(full);
                changedPaths.Add(full);
                removed++;
                _logger.LogDebug("Removed {Path}, replaced by the album version at {Kept}", full, kept);

                // Drop the album folder, then the artist folder, if nothing is left in them.
                var dir = Path.GetDirectoryName(full);
                for (var depth = 0; depth < 2 && dir != null && dir.StartsWith(root, StringComparison.Ordinal); depth++)
                {
                    if (Directory.EnumerateFileSystemEntries(dir).Any())
                    {
                        break;
                    }

                    Directory.Delete(dir);
                    dir = Path.GetDirectoryName(dir);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not remove replaced file {Path}", path);
            }
        }

        return removed;
    }

    /// <summary>
    /// Picks the library file for a song: "Title.ext", or "Title (2).ext", "Title (3).ext" and
    /// so on when a different song with the same title is already there. When one of those files
    /// holds the same track it is returned instead, flagged as a duplicate.
    /// </summary>
    /// <param name="destDir">The album folder.</param>
    /// <param name="title">The song's file name, already sanitized, without extension.</param>
    /// <param name="ext">The file extension, with its dot.</param>
    /// <param name="tag">The song's tags.</param>
    /// <returns>The destination path, and whether it is an existing copy of the same track.</returns>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Files inside the configured music library; names are sanitized.")]
    internal static (string Path, bool IsDuplicate) ChooseDestination(string destDir, string title, string ext, TagLib.Tag tag)
    {
        for (var copy = 1; copy <= 1000; copy++)
        {
            var name = copy == 1 ? title : string.Create(CultureInfo.InvariantCulture, $"{title} ({copy})");
            var path = Path.Combine(destDir, name + ext);
            if (!File.Exists(path))
            {
                return (path, false);
            }

            if (!IsDifferentTrack(path, tag))
            {
                return (path, true);
            }
        }

        throw new IOException($"Too many songs named \"{title}\" in {destDir}.");
    }

    /// <summary>
    /// Returns whether a library file with the same name provably holds a different track: both
    /// files carry a track number (and, when both have one, a disc number) and they differ.
    /// Anything else, including a re-download from another upload, a file without numbers or
    /// one that cannot be read, is the same track and follows the duplicate setting.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Files inside the configured music library.")]
    internal static bool IsDifferentTrack(string existingPath, TagLib.Tag tag)
    {
        if (tag.Track == 0)
        {
            return false;
        }

        try
        {
            using var existing = TagLib.File.Create(existingPath);
            var old = existing.Tag;
            if (old.Track == 0)
            {
                return false;
            }

            return old.Track != tag.Track || (old.Disc > 0 && tag.Disc > 0 && old.Disc != tag.Disc);
        }
        catch (Exception)
        {
            // TagLib throws all sorts for a damaged file; treat it as the same track.
            return false;
        }
    }

    // ===== Delete / Reset Operations =====

    /// <summary>
    /// Deletes a cached file and its database entry.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "File paths use GUID-based names from database lookup.")]
    public void DeleteCachedFile(string id)
    {
        var db = _dbProvider.Database;
        var item = db.GetItemById(id);

        if (item != null)
        {
            DeleteCachedFiles(item);
            db.DeleteItem(id);
            _logger.LogDebug("Deleted cached file for queue item {Id}", id);
        }
    }

    /// <summary>
    /// Deletes every cache file of an item: the audio or video file, what was saved with it, and anything yt-dlp
    /// left from an unfinished download (.part, .webm, .ytdl and so on). All of them share the
    /// item's GUID file name.
    /// </summary>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "File paths use GUID-based names from database lookup.")]
    internal void DeleteCachedFiles(QueueItem item)
    {
        var stem = GetCacheStem(item.FileName);
        if (stem == null)
        {
            return;
        }

        var cacheDir = _dbProvider.GetAudioCacheDirectory();
        foreach (var file in Directory.EnumerateFiles(cacheDir, stem + ".*"))
        {
            // The pattern also matches longer names on some platforms; keep to this item's files.
            if (!string.Equals(GetCacheStem(Path.GetFileName(file)), stem, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Failed to delete cache file {File}", Path.GetFileName(file));
            }
        }
    }

    /// <summary>
    /// Gets the GUID that names a cache file (the part before its first dot), or null when the
    /// name is not one the plugin made.
    /// </summary>
    internal static string? GetCacheStem(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName))
        {
            return null;
        }

        var dot = fileName.IndexOf('.', StringComparison.Ordinal);
        var stem = dot < 0 ? fileName : fileName[..dot];
        return Guid.TryParseExact(stem, "N", out _) ? stem : null;
    }

    /// <summary>
    /// Resets the download queue: cancels running downloads, deletes the cached files of every
    /// queue item, and clears the queue database.
    /// </summary>
    /// <exception cref="InvalidOperationException">Downloads did not stop in time.</exception>
    public async Task ResetQueueAsync(CancellationToken cancellationToken = default)
    {
        await RunWithDownloadsStoppedAsync(
            () =>
            {
                var db = _dbProvider.Database;
                foreach (var item in db.GetAllItems())
                {
                    DeleteCachedFiles(item);
                }

                db.ResetQueue();
            },
            cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Queue reset");
    }

    /// <summary>
    /// Resets the cache: cancels running downloads, deletes all cached files and resets the
    /// queue database.
    /// </summary>
    /// <exception cref="InvalidOperationException">Downloads did not stop in time.</exception>
    public async Task ResetCacheAsync(CancellationToken cancellationToken = default)
    {
        await RunWithDownloadsStoppedAsync(
            () =>
            {
                var cacheDir = _dbProvider.GetAudioCacheDirectory();
                foreach (var file in Directory.GetFiles(cacheDir))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogWarning(ex, "Failed to delete cache file {File}", Path.GetFileName(file));
                    }
                }

                _dbProvider.Database.ResetQueue();
            },
            cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Cache and queue reset");
    }

    /// <summary>
    /// Cancels running downloads, waits for them to stop, and runs <paramref name="action"/>
    /// while holding the download lock, so nothing writes to the cache meanwhile.
    /// </summary>
    private async Task RunWithDownloadsStoppedAsync(Action action, CancellationToken cancellationToken)
    {
        CancelDownloads();
        if (!await _downloadLock.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false))
        {
            throw UserMessages.Conflict(TranslationKeys.ErrorDownloadsStopping);
        }

        try
        {
            action();
        }
        finally
        {
            ReleaseDownloadLock();
        }
    }

    /// <summary>
    /// Cleans the cache when the server starts: songs that were downloading when it stopped go
    /// back in the queue, and files no downloaded item owns (partial downloads, leftovers from
    /// a crash or from older versions) are deleted. Only files with plugin-made GUID names are
    /// touched, and only ones last written before this server process started, so temporary
    /// files of work already running (a cover being cropped) are left alone.
    /// </summary>
    /// <returns>The number of files deleted.</returns>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Files in the plugin's own cache folder.")]
    public int CleanUpCache()
    {
        if (!_downloadLock.Wait(0))
        {
            return 0; // a download has already started; it owns the cache
        }

        try
        {
            var db = _dbProvider.Database;
            var items = db.GetAllItems();
            foreach (var item in items.Where(i => i.Status == QueueStatus.Downloading))
            {
                db.UpdateStatus(item.Id, QueueStatus.Queued);
                item.Status = QueueStatus.Queued;
            }

            var kept = items.Where(i => i.Status == QueueStatus.Downloaded)
                .Select(i => GetCacheStem(i.FileName))
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            DateTime startedUtc;
            using (var self = Process.GetCurrentProcess())
            {
                startedUtc = self.StartTime.ToUniversalTime();
            }

            var removed = 0;
            foreach (var file in Directory.EnumerateFiles(_dbProvider.GetAudioCacheDirectory()))
            {
                var stem = GetCacheStem(Path.GetFileName(file));
                if (stem == null || kept.Contains(stem) || File.GetLastWriteTimeUtc(file) >= startedUtc)
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(ex, "Failed to delete cache file {File}", Path.GetFileName(file));
                }
            }

            if (removed > 0)
            {
                _logger.LogInformation("Removed {Count} leftover file(s) from the download cache", removed);
            }

            return removed;
        }
        finally
        {
            ReleaseDownloadLock();
        }
    }

    /// <summary>
    /// Releases the download lock. At shutdown <see cref="Dispose"/> may already have disposed
    /// it if a run outlived the wait; there is nothing left to release then.
    /// </summary>
    private void ReleaseDownloadLock()
    {
        try
        {
            _downloadLock.Release();
        }
        catch (ObjectDisposedException)
        {
            // Server shutdown.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Server shutdown: kill any running yt-dlp (the cancellation does so synchronously) and
        // give the run a moment to finish cleaning up its partial files.
        CancelDownloads();
        if (_downloadLock.Wait(YtDlpRunner.KillWait + TimeSpan.FromSeconds(5)))
        {
            _downloadLock.Release();
        }

        _downloadLock.Dispose();
        lock (_cancelLock)
        {
            _queueCts.Dispose();
        }
    }

    // ===== Private Helpers =====

    private static QueueItem CreateSingleQueueItem(string url, string ext, string now, string? artist, string? album, int? year, string? title)
    {
        var userTitle = string.IsNullOrWhiteSpace(title) ? null : title;
        return new QueueItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Url = url,
            Title = userTitle,
            UserTitled = userTitle != null,
            FileName = Guid.NewGuid().ToString("N") + ext,
            Status = QueueStatus.Queued,
            CreatedAt = now,
            UpdatedAt = now,
            Artist = artist,
            Album = album,
            Year = year
        };
    }

    /// <summary>
    /// Ensures yt-dlp is available. Unless a path is set in Settings, the plugin uses its own
    /// standalone copy in the plugin directory (downloaded on first use, kept current by
    /// <see cref="UpdateManagedToolsIfDueAsync"/>), never a possibly outdated system install; a
    /// system copy is only the fallback when the download is impossible.
    /// Must be called before CreateYoutubeDL(). Safe to call under _downloadLock.
    /// </summary>
    private async Task EnsureYtDlpAsync(CancellationToken cancellationToken)
    {
        if (GetConfiguredYtDlp() != null || GetManagedYtDlp() != null)
        {
            return;
        }

        var pluginDir = GetPluginDirectory()
            ?? throw new InvalidOperationException("Could not determine the plugin directory. Set the yt-dlp path manually in Settings.");

        _logger.LogInformation("Downloading the standalone yt-dlp to: {Dir}", pluginDir);
        try
        {
            await DownloadStandaloneYtDlpAsync(pluginDir, null, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Downloaded yt-dlp to: {Path}", Path.Combine(pluginDir, GetStandaloneBinaryName()));
        }
        catch (Exception ex) when (IsToolDownloadFailure(ex, cancellationToken))
        {
            if (FindSystemYtDlp() is { } system)
            {
                _logger.LogWarning(ex, "Could not download yt-dlp; falling back to the system copy at {Path}, which may be outdated", system);
                return;
            }

            throw new InvalidOperationException(
                $"Failed to download yt-dlp automatically: {ex.Message} " +
                "Check your internet connection, or install yt-dlp manually and set the path in Settings.",
                ex);
        }
    }

    /// <summary>
    /// Returns whether an exception is a failed or rejected tool download (network, disk, or a
    /// checksum mismatch) rather than a cancellation.
    /// </summary>
    private static bool IsToolDownloadFailure(Exception ex, CancellationToken cancellationToken)
        => ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>
    /// Replaces the plugin-managed yt-dlp and Deno when newer releases exist, checking at most
    /// every <see cref="_ytDlpUpdateInterval"/>. A yt-dlp path set in Settings, and a system Deno,
    /// are left alone. Failures only log: the current copies keep working until the next check.
    /// Call under _downloadLock.
    /// </summary>
    private async Task UpdateManagedToolsIfDueAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow - LastToolUpdateCheckUtc < _ytDlpUpdateInterval)
        {
            return;
        }

        LastToolUpdateCheckUtc = DateTime.UtcNow;
        await UpdateManagedYtDlpAsync(cancellationToken).ConfigureAwait(false);
        await UpdateManagedDenoAsync(null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads the newest yt-dlp over the plugin-managed copy when its version differs.
    /// </summary>
    private async Task UpdateManagedYtDlpAsync(CancellationToken cancellationToken)
    {
        var managed = GetManagedYtDlp();
        if (managed == null || GetConfiguredYtDlp() != null)
        {
            return;
        }

        try
        {
            var current = (await RunProcessAsync(managed, _versionArgs, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false)).Trim();
            var latest = await ToolDownloads.GetLatestTagAsync(_noRedirectClient, ToolDownloads.YtDlpReleases, cancellationToken).ConfigureAwait(false);
            if (latest == null || string.Equals(latest, current, StringComparison.Ordinal))
            {
                return;
            }

            _logger.LogInformation("Updating yt-dlp from {Current} to {Latest}", current, latest);
            await DownloadStandaloneYtDlpAsync(Path.GetDirectoryName(managed)!, latest, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Any failure, including a binary that cannot start (wrong libc, noexec mount),
            // must never fail the downloads that triggered the check.
            _logger.LogWarning(ex, "Could not update yt-dlp; keeping the current copy");
        }
    }

    /// <summary>
    /// Downloads the newest Deno over the plugin-managed copy when its version differs. A Deno
    /// installed on the system is never touched.
    /// </summary>
    /// <param name="language">The language of the description, or <c>null</c> for US English.</param>
    /// <param name="cancellationToken">Cancels the check and the download.</param>
    /// <returns>A short description of what happened, for the Update button.</returns>
    private async Task<string?> UpdateManagedDenoAsync(string? language, CancellationToken cancellationToken)
    {
        var managed = GetManagedDenoPath();
        if (managed == null || !File.Exists(managed) || GetDenoTarget() is not { } target)
        {
            return null;
        }

        try
        {
            var current = ParseDenoVersion(await RunProcessAsync(managed, _versionArgs, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false));
            var latest = await ToolDownloads.GetLatestTagAsync(_noRedirectClient, ToolDownloads.DenoReleases, cancellationToken).ConfigureAwait(false);
            if (latest == null || string.Equals(latest, current, StringComparison.Ordinal))
            {
                return null;
            }

            _logger.LogInformation("Updating Deno from {Current} to {Latest}", current ?? "an unknown version", latest);
            await ToolDownloads.DownloadDenoAsync(_httpClient, managed, target, latest, cancellationToken).ConfigureAwait(false);
            return StolonTranslations.Format(TranslationKeys.MessageDenoUpdated, language, latest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Any failure, including a binary that cannot start (wrong libc, noexec mount),
            // must never fail the downloads that triggered the check.
            _logger.LogWarning(ex, "Could not update Deno; keeping the current copy");
            return StolonTranslations.Format(TranslationKeys.MessageDenoNotUpdated, language, ex.Message);
        }
    }

    /// <summary>
    /// Reads the release tag ("v2.9.7") from the first line of "deno --version"
    /// ("deno 2.9.7 (stable, release, ...)"), or null when it cannot be read.
    /// </summary>
    internal static string? ParseDenoVersion(string? versionOutput)
    {
        var parts = (versionOutput ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && string.Equals(parts[0], "deno", StringComparison.OrdinalIgnoreCase) && char.IsDigit(parts[1][0])
            ? "v" + parts[1]
            : null;
    }

    /// <summary>
    /// Builds the options every yt-dlp call needs: the Deno JavaScript runtime, which YouTube
    /// requires; without it downloads intermittently fail with HTTP 403.
    /// </summary>
    private async Task<OptionSet> CreateToolOptionsAsync(CancellationToken cancellationToken)
    {
        var options = new OptionSet();
        var deno = await EnsureDenoAsync(cancellationToken).ConfigureAwait(false);
        if (deno != null)
        {
            options.AddCustomOption("--js-runtimes", "deno:" + deno);
        }

        return options;
    }

    private static string? GetManagedDenoPath()
    {
        var pluginDir = GetPluginDirectory();
        return pluginDir == null ? null : Path.Combine(pluginDir, OperatingSystem.IsWindows() ? "deno.exe" : "deno");
    }

    /// <summary>
    /// Finds Deno (plugin-managed copy first, then a system install), downloading the official
    /// release into the plugin directory when there is none. Returns null if it cannot be had, in
    /// which case downloads still run but YouTube may refuse some of them.
    /// </summary>
    private async Task<string?> EnsureDenoAsync(CancellationToken cancellationToken)
    {
        var managed = GetManagedDenoPath();
        if (managed != null && File.Exists(managed))
        {
            return managed;
        }

        var system = Utils.GetFullPath("deno")
            ?? _commonDenoPaths.FirstOrDefault(File.Exists);
        if (system != null)
        {
            return system;
        }

        if (managed == null || GetDenoTarget() is not { } target)
        {
            _logger.LogWarning("No Deno build for this platform; YouTube downloads may be refused (HTTP 403)");
            return null;
        }

        try
        {
            _logger.LogInformation("Downloading the Deno JavaScript runtime for yt-dlp to: {Dir}", Path.GetDirectoryName(managed));
            var tag = await TryGetLatestTagAsync(ToolDownloads.DenoReleases, cancellationToken).ConfigureAwait(false);
            await ToolDownloads.DownloadDenoAsync(_httpClient, managed, target, tag, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Downloaded Deno to: {Path}", managed);
            return managed;
        }
        catch (Exception ex) when (IsToolDownloadFailure(ex, cancellationToken))
        {
            _logger.LogWarning(ex, "Could not download Deno; YouTube downloads may be refused (HTTP 403)");
            return null;
        }
    }

    /// <summary>
    /// Reads a project's newest release tag, or null when GitHub does not say; the download then
    /// falls back to the "latest" links, which are still checked against their checksum.
    /// </summary>
    private async Task<string?> TryGetLatestTagAsync(string releasesUrl, CancellationToken cancellationToken)
    {
        try
        {
            return await ToolDownloads.GetLatestTagAsync(_noRedirectClient, releasesUrl, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogDebug(ex, "Could not read the latest release of {Url}", releasesUrl);
            return null;
        }
    }

    /// <summary>
    /// Gets the Deno release target for this platform, or null when Deno publishes none.
    /// </summary>
    internal static string? GetDenoTarget()
    {
        var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        if (OperatingSystem.IsWindows())
        {
            return arm ? "aarch64-pc-windows-msvc" : "x86_64-pc-windows-msvc";
        }

        if (OperatingSystem.IsMacOS())
        {
            return arm ? "aarch64-apple-darwin" : "x86_64-apple-darwin";
        }

        if (OperatingSystem.IsLinux())
        {
            return arm ? "aarch64-unknown-linux-gnu" : "x86_64-unknown-linux-gnu";
        }

        return null;
    }

    /// <summary>
    /// Downloads one video's audio. The options and command line are the ones YoutubeDLSharp's
    /// RunAudioDownload builds, but the process is run by <see cref="YtDlpRunner"/>, so cancelling
    /// kills yt-dlp and its ffmpeg for certain. The URL is always a normalized YouTube link.
    /// </summary>
    private Task<YtDlpRunResult> RunAudioDownloadAsync(ManagedYoutubeDL ytdl, string url, AudioConversionFormat format, OptionSet overrides, CancellationToken cancellationToken)
    {
        var options = ytdl.GetDefaultDownloadOptions();
        options.Format = "bestaudio/best";
        options.ExtractAudio = true;
        options.AudioFormat = format;
        options = options.OverrideOptions(overrides);
        return YtDlpRunner.RunAsync(ytdl.YoutubeDLPath, options + " -- \"" + url + "\"", _logger, cancellationToken);
    }

    private ManagedYoutubeDL CreateYoutubeDL()
    {
        var ytdlpPath = FindYtDlp()
            ?? throw new InvalidOperationException(
                "yt-dlp was not found. Set the path in Settings → yt-dlp.");

        _logger.LogDebug("Using yt-dlp at: {Path}", ytdlpPath);

        return new ManagedYoutubeDL
        {
            YoutubeDLPath = ytdlpPath,
            FFmpegPath = _mediaEncoder.EncoderPath
        };
    }

    /// <summary>
    /// YoutubeDLSharp's client, exposing its default download options so downloads can be run
    /// with exactly the same options by <see cref="YtDlpRunner"/>.
    /// </summary>
    private sealed class ManagedYoutubeDL : YoutubeDL
    {
        public OptionSet GetDefaultDownloadOptions() => GetDownloadOptions();
    }

    /// <summary>
    /// Finds the yt-dlp to run: the Settings path, then the plugin-managed copy, then (only as a
    /// fallback) a system install.
    /// </summary>
    private string? FindYtDlp()
        => GetConfiguredYtDlp() ?? GetManagedYtDlp() ?? FindSystemYtDlp();

    private static string? GetConfiguredYtDlp()
    {
        var configPath = Plugin.Instance?.Configuration.YtDlpPath;
        return !string.IsNullOrWhiteSpace(configPath) && File.Exists(configPath) ? configPath : null;
    }

    private static string? GetManagedYtDlp()
    {
        var pluginDir = GetPluginDirectory();
        if (string.IsNullOrEmpty(pluginDir))
        {
            return null;
        }

        var standalonePath = Path.Combine(pluginDir, GetStandaloneBinaryName());
        if (File.Exists(standalonePath))
        {
            return standalonePath;
        }

        // Legacy YoutubeDLSharp binary name from older plugin versions.
        var bundledPath = Path.Combine(pluginDir, Utils.YtDlpBinaryName);
        return File.Exists(bundledPath) ? bundledPath : null;
    }

    private string? FindSystemYtDlp()
    {
        var pathResult = Utils.GetFullPath("yt-dlp");
        if (pathResult != null)
        {
            return pathResult;
        }

        // Common install locations (macOS GUI apps have limited PATH)
        string[] commonPaths =
        [
            "/opt/homebrew/bin/yt-dlp",     // macOS ARM Homebrew
            "/usr/local/bin/yt-dlp",        // macOS Intel Homebrew / manual installs
            "/usr/bin/yt-dlp",              // Linux package managers
            "/snap/bin/yt-dlp"              // Snap installs
        ];

        var found = commonPaths.FirstOrDefault(File.Exists);
        if (found != null)
        {
            _logger.LogDebug("Found yt-dlp at common location: {Path}", found);
        }

        return found;
    }

    private static string? GetPluginDirectory()
    {
        var assemblyLocation = typeof(Plugin).Assembly.Location;
        return string.IsNullOrEmpty(assemblyLocation) ? null : Path.GetDirectoryName(assemblyLocation);
    }

    /// <summary>
    /// Gets the platform-specific standalone yt-dlp binary name.
    /// Unlike the Python script version, standalone binaries don't require python3.
    /// </summary>
    private static string GetStandaloneBinaryName()
    {
        if (OperatingSystem.IsWindows())
        {
            return "yt-dlp.exe";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "yt-dlp_macos";
        }

        return GetLinuxBinaryName(IsMusl(), RuntimeInformation.OSArchitecture == Architecture.Arm64);
    }

    /// <summary>
    /// Gets the yt-dlp release binary for Linux. The glibc builds do not start on musl systems
    /// (Alpine), which have their own builds.
    /// </summary>
    internal static string GetLinuxBinaryName(bool musl, bool arm64)
        => (musl, arm64) switch
        {
            (true, true) => "yt-dlp_musllinux_aarch64",
            (true, false) => "yt-dlp_musllinux",
            (false, true) => "yt-dlp_linux_aarch64",
            _ => "yt-dlp_linux"
        };

    /// <summary>
    /// Returns whether this Linux system uses the musl C library, detected by its dynamic loader
    /// (/lib/ld-musl-*.so.1), which glibc systems do not have.
    /// </summary>
    private static bool IsMusl()
    {
        try
        {
            return OperatingSystem.IsLinux() && Directory.Exists("/lib") && Directory.EnumerateFiles("/lib", "ld-musl-*").Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Downloads the standalone yt-dlp binary from the official GitHub releases, checked against
    /// the release's SHA-256 checksums. <paramref name="tag"/> is the release to take, or null to
    /// look up the newest one.
    /// </summary>
    private async Task DownloadStandaloneYtDlpAsync(string directory, string? tag, CancellationToken cancellationToken)
    {
        var binaryName = GetStandaloneBinaryName();
        tag ??= await TryGetLatestTagAsync(ToolDownloads.YtDlpReleases, cancellationToken).ConfigureAwait(false);
        await ToolDownloads.DownloadYtDlpAsync(_httpClient, Path.Combine(directory, binaryName), binaryName, tag, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates yt-dlp, and the plugin-managed Deno with it. When a custom yt-dlp path is
    /// configured, that binary's own self-updater is run (yt-dlp -U); otherwise the latest
    /// standalone binary is downloaded to the plugin directory, which takes precedence over any
    /// system-installed copy in <see cref="FindYtDlp"/>. Downloads are checked against their
    /// published checksums. Serialized against downloads so a binary is never replaced
    /// mid-download.
    /// </summary>
    /// <param name="language">The language of the result message, or <c>null</c> for US English.</param>
    /// <param name="waitForDownloads">Whether to wait for running downloads instead of refusing.</param>
    /// <param name="cancellationToken">Cancels the wait and the update.</param>
    /// <returns>A human-readable result message.</returns>
    /// <exception cref="InvalidOperationException">Downloads are running, or the update failed.</exception>
    public async Task<string> UpdateYtDlpAsync(string? language = null, bool waitForDownloads = false, CancellationToken cancellationToken = default)
    {
        if (!await _downloadLock.WaitAsync(waitForDownloads ? Timeout.InfiniteTimeSpan : TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
        {
            throw UserMessages.Conflict(TranslationKeys.ErrorDownloadsRunning);
        }

        try
        {
            var configPath = Plugin.Instance?.Configuration.YtDlpPath;
            string message;
            if (!string.IsNullOrWhiteSpace(configPath))
            {
                if (!File.Exists(configPath))
                {
                    throw UserMessages.Conflict(TranslationKeys.ErrorYtDlpPathMissing, configPath);
                }

                _logger.LogInformation("Running self-update for configured yt-dlp at {Path}", configPath);
                var output = await RunProcessAsync(configPath, _selfUpdateArgs, TimeSpan.FromMinutes(2), CancellationToken.None).ConfigureAwait(false);
                message = string.IsNullOrWhiteSpace(output) ? StolonTranslations.Get(TranslationKeys.MessageYtDlpSelfUpdated, language) : output;
            }
            else
            {
                var pluginDir = GetPluginDirectory()
                    ?? throw UserMessages.Conflict(TranslationKeys.ErrorPluginDirectory);

                _logger.LogInformation("Downloading latest standalone yt-dlp to {Dir}", pluginDir);
                try
                {
                    await DownloadStandaloneYtDlpAsync(pluginDir, null, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsToolDownloadFailure(ex, cancellationToken))
                {
                    throw UserMessages.Conflict(TranslationKeys.ErrorUpdateYtDlpReason, ex, ex.Message);
                }

                var binaryPath = Path.Combine(pluginDir, GetStandaloneBinaryName());
                var version = await RunProcessAsync(binaryPath, _versionArgs, TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
                message = StolonTranslations.Format(TranslationKeys.MessageYtDlpDownloaded, language, version);
            }

            var denoUpdate = await UpdateManagedDenoAsync(language, cancellationToken).ConfigureAwait(false);
            var deno = await EnsureDenoAsync(cancellationToken).ConfigureAwait(false);
            LastToolUpdateCheckUtc = DateTime.UtcNow;
            message += " " + (deno != null
                ? StolonTranslations.Format(TranslationKeys.MessageUsingDeno, language, deno) + (denoUpdate == null ? string.Empty : " " + denoUpdate)
                : StolonTranslations.Get(TranslationKeys.MessageDenoMissing, language));
            return message;
        }
        finally
        {
            ReleaseDownloadLock();
        }
    }

    /// <summary>
    /// Runs a process and returns its combined output flattened to one line, killing it after the
    /// timeout or when <paramref name="cancellationToken"/> is cancelled. Used only for short
    /// commands: yt-dlp -U, yt-dlp and Deno --version, and the ffmpeg cover crop.
    /// </summary>
    /// <param name="fileName">The program to run.</param>
    /// <param name="args">Its arguments, passed one by one.</param>
    /// <param name="timeout">How long it may run before it is killed.</param>
    /// <param name="cancellationToken">Kills it early. A self-update passes none, so it is never cut off midway.</param>
    /// <returns>The output, flattened to one line and shortened.</returns>
    /// <exception cref="InvalidOperationException">The program could not start or timed out.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    internal static async Task<string> RunProcessAsync(string fileName, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        foreach (var arg in args)
        {
            process.StartInfo.ArgumentList.Add(arg);
        }

        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // Not executable, wrong architecture or C library, or on a noexec mount.
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} could not be started: {ex.Message}", ex);
        }

        var stdOutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stdErrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // process already exited
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException($"{Path.GetFileName(fileName)} timed out after {timeout.TotalSeconds:0} seconds.");
        }

        var stdout = await stdOutTask.ConfigureAwait(false);
        var stderr = await stdErrTask.ConfigureAwait(false);
        var lines = (stdout + "\n" + stderr).Split(_newlineChars, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var combined = string.Join(" | ", lines);
        return combined.Length > 500 ? combined[..500] + "..." : combined;
    }

    /// <summary>
    /// Splits a genre string into one cleaned entry per genre (see
    /// <see cref="TrackMetadataCleaner.CleanGenres"/>). Each entry becomes its own tag value (e.g.
    /// a separate "GENRE=" Vorbis comment), which is how players — including Jellyfin — recognize
    /// multiple genres. Never join them back into a single value.
    /// </summary>
    internal static string[] ParseGenres(string? genre) => TrackMetadataCleaner.CleanGenres(genre);

    internal static AudioConversionFormat MapToAudioConversionFormat(AudioFormat format)
    {
        return format switch
        {
            AudioFormat.Opus => AudioConversionFormat.Opus,
            AudioFormat.Mp3 => AudioConversionFormat.Mp3,
            AudioFormat.M4a => AudioConversionFormat.Aac,
            _ => AudioConversionFormat.Opus
        };
    }

    internal static bool IsValidYouTubeUrl(string? url) => TryNormalizeYouTubeUrl(url, out _);

    /// <summary>
    /// Checks that a link is an http(s) link to YouTube and returns it in normalized form, which
    /// is the only form ever handed to yt-dlp. YoutubeDLSharp builds yt-dlp's command line as
    /// one string, so a link holding spaces, quotes, backslashes or control characters could
    /// split into extra arguments (e.g. <c>" --exec "</c>); such links are refused outright,
    /// as are links with a user name or a non-standard port.
    /// </summary>
    /// <param name="url">The link as entered.</param>
    /// <param name="normalized">The normalized absolute link, when valid.</param>
    /// <returns>True when the link is a YouTube link.</returns>
    internal static bool TryNormalizeYouTubeUrl(string? url, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        var trimmed = url?.Trim();
        if (string.IsNullOrEmpty(trimmed)
            || trimmed.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\'' or '`' or '\\'))
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        // Host alone is not enough: file://youtube.com/... parses with a matching host.
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort)
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host is not ("youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com" or "youtu.be"))
        {
            return false;
        }

        normalized = uri.AbsoluteUri;
        return true;
    }

    /// <summary>
    /// Returns whether a value looks like a YouTube video ID (letters, digits, "-" and "_").
    /// </summary>
    internal static bool IsValidVideoId(string? id)
        => !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private string? ExtractTitleFromInfoJson(string infoJsonPath)
    {
        try
        {
            var json = File.ReadAllText(infoJsonPath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // The YouTube Music track name is authoritative; a raw video title is cleaned here,
            // at write time, so it is never re-cleaned downstream.
            var track = GetJsonString(root, "track");
            if (!string.IsNullOrEmpty(track))
            {
                return track;
            }

            var videoTitle = GetJsonString(root, "title");
            if (string.IsNullOrEmpty(videoTitle))
            {
                return null;
            }

            var artist = GetJsonString(root, "artist") ?? GetJsonString(root, "uploader");
            var cleaned = CleanYouTubeTitle(videoTitle, artist);
            return string.IsNullOrEmpty(cleaned) ? null : cleaned;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not extract title from {Path}", Path.GetFileName(infoJsonPath));
            return null;
        }
    }

    private async Task ReadTagsFromFileAsync(string filePath, QueueItemDto dto, CancellationToken cancellationToken)
    {
        try
        {
            TagLib.File? tagFile = null;
            try
            {
                tagFile = TagLib.File.Create(filePath);
            }
            catch (Exception ex) when (ex is ArgumentNullException or TagLib.CorruptFileException)
            {
                _logger.LogDebug(ex, "TagLib failed to read {File}, attempting ffmpeg remux", Path.GetFileName(filePath));
                if (await TryRemuxContainerAsync(filePath, cancellationToken).ConfigureAwait(false))
                {
                    tagFile = TagLib.File.Create(filePath);
                }
                else
                {
                    throw;
                }
            }

            using var _ = tagFile;

            // First performer is primary artist; rest are featured
            var performers = tagFile.Tag.Performers ?? Array.Empty<string>();
            dto.Artist = performers.Length > 0 ? performers[0] : string.Empty;
            dto.FeaturedArtist = performers.Length > 1
                ? string.Join("; ", performers.Skip(1))
                : string.Empty;

            // The tag title is either user-saved or was cleaned when written — show it verbatim.
            dto.MetadataTitle = tagFile.Tag.Title ?? string.Empty;

            // Album artist: first AlbumArtists entry, or empty when there is none
            var albumArtists = tagFile.Tag.AlbumArtists ?? Array.Empty<string>();
            dto.AlbumArtist = albumArtists.Length > 0 ? albumArtists[0] : string.Empty;

            dto.Album = tagFile.Tag.Album ?? string.Empty;
            dto.TrackNumber = tagFile.Tag.Track > 0 ? (int)tagFile.Tag.Track : null;
            dto.Year = tagFile.Tag.Year > 0 ? (int)tagFile.Tag.Year : null;

            var genres = tagFile.Tag.Genres ?? Array.Empty<string>();
            dto.Genre = genres.Length > 0 ? string.Join("; ", genres) : string.Empty;

            dto.HasCover = tagFile.Tag.Pictures.Length > 0;

            dto.Duration = tagFile.Properties.Duration.TotalSeconds > 0
                ? tagFile.Properties.Duration.TotalSeconds
                : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read tags from {File}", Path.GetFileName(filePath));
        }
    }

    private void PopulateFromInfoJson(string infoJsonPath, QueueItemDto dto)
    {
        try
        {
            var json = File.ReadAllText(infoJsonPath);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Fill the title only when the file tags had none (a user-saved or submit-time title
            // lands in the tags and must win). Prefer the YouTube Music track name; fall back to
            // the cleaned video title.
            if (string.IsNullOrEmpty(dto.MetadataTitle))
            {
                var trackName = GetJsonString(root, "track");
                if (!string.IsNullOrEmpty(trackName))
                {
                    dto.MetadataTitle = trackName;
                }
                else
                {
                    var videoTitle = GetJsonString(root, "title");
                    var artist = GetJsonString(root, "artist") ?? dto.Artist;
                    dto.MetadataTitle = CleanYouTubeTitle(videoTitle ?? string.Empty, artist);
                }
            }

            if (string.IsNullOrEmpty(dto.Artist))
            {
                dto.Artist = GetJsonString(root, "artist") ?? GetJsonString(root, "uploader") ?? dto.Artist;
            }

            // Only fill fields from info.json when the file tags had no value.
            // This prevents overwriting user-edited metadata saved via SaveTagsAsync.
            if (string.IsNullOrEmpty(dto.Album))
            {
                dto.Album = TrackMetadataCleaner.CleanAlbum(GetJsonString(root, "album")) ?? dto.Album;
            }

            if (!dto.TrackNumber.HasValue
                && root.TryGetProperty("playlist_index", out var trackNum)
                && trackNum.ValueKind == JsonValueKind.Number)
            {
                dto.TrackNumber = trackNum.GetInt32();
            }

            // YouTube Music's release year beats the upload date, which for a re-upload or a
            // label's channel can be years after the song came out.
            if (!dto.Year.HasValue && root.TryGetProperty("release_year", out var releaseYear) && releaseYear.ValueKind == JsonValueKind.Number)
            {
                dto.Year = releaseYear.GetInt32();
            }

            if (!dto.Year.HasValue)
            {
                var uploadDate = GetJsonString(root, "release_date") ?? GetJsonString(root, "upload_date");
                if (uploadDate?.Length >= 4 && int.TryParse(uploadDate[..4], out var year))
                {
                    dto.Year = year;
                }
            }

            if (string.IsNullOrEmpty(dto.Genre))
            {
                var genres = TrackMetadataCleaner.CleanGenres(GetJsonString(root, "genre"));
                dto.Genre = genres.Length > 0 ? string.Join("; ", genres) : dto.Genre;
            }

            if (root.TryGetProperty("duration", out var duration) && duration.ValueKind == JsonValueKind.Number)
            {
                dto.Duration = duration.GetDouble();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not parse .info.json: {Path}", Path.GetFileName(infoJsonPath));
        }
    }

    /// <summary>
    /// Rewrites an audio file's container with a stream-copy remux (ffmpeg -c copy). No re-encode,
    /// so no quality loss. Used both proactively — yt-dlp's M4a output has a box header TagLib
    /// cannot parse — and reactively to recover files TagLib reports as corrupt.
    /// </summary>
    /// <returns>True if the container was remuxed successfully.</returns>
    private async Task<bool> TryRemuxContainerAsync(string filePath, CancellationToken cancellationToken)
    {
        var ffmpegPath = _mediaEncoder.EncoderPath;
        if (string.IsNullOrEmpty(ffmpegPath) || !File.Exists(ffmpegPath))
        {
            _logger.LogWarning("Cannot remux file: ffmpeg not found");
            return false;
        }

        return await RemuxAsync(ffmpegPath, filePath, _remuxTimeout, _logger, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the ffmpeg stream-copy remux of <paramref name="filePath"/> in place. Both output
    /// pipes are drained while it runs, so a chatty ffmpeg can never stall on a full buffer, and
    /// it is killed when <paramref name="timeout"/> passes. The temporary file never outlives
    /// the call.
    /// </summary>
    /// <returns>True if the container was remuxed successfully.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    [SuppressMessage("Security", "CA3003:Review code for file path injection vulnerabilities", Justification = "Cache files with GUID names; arguments are passed one by one, never through a shell.")]
    internal static async Task<bool> RemuxAsync(string ffmpegPath, string filePath, TimeSpan timeout, ILogger logger, CancellationToken cancellationToken)
    {
        var tempPath = filePath + ".remux" + Path.GetExtension(filePath);
        try
        {
            var start = new ProcessStartInfo(ffmpegPath, ["-nostdin", "-nostats", "-loglevel", "error", "-y", "-i", filePath, "-c", "copy", tempPath]);
            var run = await ProcessRunner.RunAsync(start, new ProcessRunOptions { Timeout = timeout, SeparateError = true }, cancellationToken).ConfigureAwait(false);
            if (run.StartError != null)
            {
                logger.LogWarning("ffmpeg could not be started to remux {File}: {Error}", Path.GetFileName(filePath), run.StartError);
                return false;
            }

            if (run.TimedOut)
            {
                logger.LogWarning("ffmpeg remux timed out for {File}, killed the process", Path.GetFileName(filePath));
                return false;
            }

            if (run.Ok && File.Exists(tempPath))
            {
                File.Move(tempPath, filePath, overwrite: true);
                logger.LogDebug("Remuxed audio container: {File}", Path.GetFileName(filePath));
                return true;
            }

            var errors = run.Error.Trim();
            logger.LogWarning("ffmpeg remux of {File} failed with exit code {Code}: {Errors}", Path.GetFileName(filePath), run.ExitCode, FormatUtilities.SanitizeForLog(errors.Length > 500 ? errors[..500] : errors));
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Exception during ffmpeg remux of {File}", Path.GetFileName(filePath));
            return false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogDebug(ex, "Could not delete {File}", Path.GetFileName(tempPath));
            }
        }
    }

    /// <summary>
    /// Cleans up a YouTube video title to extract the actual track name.
    /// Strips common YouTube patterns like "(Official Video)" and "Artist - " prefix.
    /// </summary>
    internal static string CleanYouTubeTitle(string title, string? artist)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var cleaned = title;

        // Strip "Artist - " prefix (case-insensitive)
        if (!string.IsNullOrWhiteSpace(artist))
        {
            var prefix = artist + " - ";
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[prefix.Length..];
            }

            // Also handle "Artist- " and "Artist -" variants
            prefix = artist + "- ";
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[prefix.Length..];
            }

            prefix = artist + " -";
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[prefix.Length..].TrimStart();
            }
        }

        // Strip common YouTube video suffixes (parenthesized and bracketed)
        string[] patterns =
        [
            "(Official Video)",
            "(Official Music Video)",
            "(Official HD Video)",
            "(Official Audio)",
            "(Official Lyric Video)",
            "(Official Visualizer)",
            "(Official Live Video)",
            "(Lyric Video)",
            "(Lyrics)",
            "(Visualizer)",
            "(Audio)",
            "(Audio Only)",
            "(Video)",
            "(HD)",
            "(HQ)",
            "[Official Video]",
            "[Official Music Video]",
            "[Official HD Video]",
            "[Official Audio]",
            "[Official Lyric Video]",
            "[Lyric Video]",
            "[Lyrics]",
            "[Audio]",
            "[HD]",
            "[HQ]"
        ];

        foreach (var pattern in patterns)
        {
            var idx = cleaned.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                cleaned = string.Concat(cleaned.AsSpan(0, idx), cleaned.AsSpan(idx + pattern.Length));
            }
        }

        cleaned = cleaned.Trim();

        // If cleaning removed everything, return original
        return string.IsNullOrWhiteSpace(cleaned) ? title.Trim() : cleaned;
    }

    /// <summary>
    /// Reads the artist and length of a download from its info.json. The artist is YouTube
    /// Music's credit when present, otherwise the uploading channel without its " - Topic" or
    /// "VEVO" suffix.
    /// </summary>
    private InfoJsonDetails ReadInfoJson(string infoJsonPath)
    {
        if (!File.Exists(infoJsonPath))
        {
            return new InfoJsonDetails(null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(infoJsonPath));
            var root = doc.RootElement;
            var artist = GetJsonString(root, "artist") ?? GetJsonString(root, "creator")
                ?? ChannelToArtist(GetJsonString(root, "channel") ?? GetJsonString(root, "uploader"));
            double? duration = root.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : null;
            var isArtTrack = GetJsonString(root, "description")?.StartsWith("Provided to YouTube by", StringComparison.Ordinal) == true;
            return new InfoJsonDetails(artist, duration, GetJsonString(root, "id"), isArtTrack);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _logger.LogDebug(ex, "Could not read {Path}", Path.GetFileName(infoJsonPath));
            return new InfoJsonDetails(null, null);
        }
    }

    /// <summary>
    /// Turns a channel name into an artist name: "Lang Lang - Topic" and "LangLangVEVO" give
    /// the artist; other channels are returned as they are.
    /// </summary>
    internal static string? ChannelToArtist(string? channel)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return null;
        }

        var name = channel.Trim();
        if (name.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^" - Topic".Length];
        }
        else if (name.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase) && name.Length > 4)
        {
            name = name[..^4];
        }

        name = name.Trim();
        return name.Length == 0 ? null : name;
    }

    private static string GetInfoJsonPath(string audioFilePath)
    {
        var dir = Path.GetDirectoryName(audioFilePath) ?? string.Empty;
        var nameWithoutExt = Path.GetFileNameWithoutExtension(audioFilePath);
        return Path.Combine(dir, nameWithoutExt + ".info.json");
    }

    private static string? GetJsonString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var value = prop.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return null;
    }

    /// <summary>
    /// Sanitizes a single path component (file or folder name) by removing invalid
    /// and problematic characters. Metadata tags are NOT affected — this is only for filenames.
    /// Names must also work over network shares (SMB) and on Windows, so characters those
    /// reject are removed even on Linux (":" becomes " - "), and long names are shortened to
    /// <see cref="MaxPathComponentLength"/> characters at a word break.
    /// </summary>
    internal static string SanitizePathComponent(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Unknown";
        }

        // Characters that are problematic across platforms (network shares, web servers, shells)
        var extraBadChars = new HashSet<char> { '#', '%', '{', '}', '`', '!', '$', '@', '~', '=', '<', '>', '|', '?', '*', '\\', '/' };

        var invalidChars = Path.GetInvalidFileNameChars();
        var sb = new System.Text.StringBuilder(name.Length);

        foreach (var c in name)
        {
            if (c == ':')
            {
                sb.Append(" - ");
            }
            else if (c == '"')
            {
                sb.Append('\'');
            }
            else if (invalidChars.Contains(c) || extraBadChars.Contains(c) || char.IsControl(c))
            {
                continue; // Strip the character
            }
            else
            {
                sb.Append(c);
            }
        }

        // Replace & with 'and' for readability
        var sanitized = sb.ToString().Replace("&", "and", StringComparison.Ordinal);
        sanitized = string.Join(' ', sanitized.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        if (sanitized.Length > MaxPathComponentLength)
        {
            var cut = sanitized.LastIndexOf(' ', MaxPathComponentLength);
            sanitized = sanitized[..(cut > MaxPathComponentLength / 2 ? cut : MaxPathComponentLength)];
        }

        // Remove leading/trailing dots, dashes and spaces which cause issues on some filesystems
        sanitized = sanitized.Trim('.', ' ', '-');

        return string.IsNullOrEmpty(sanitized) ? "Unknown" : sanitized;
    }
}

/// <summary>
/// What a download's info.json says about it.
/// </summary>
/// <param name="Artist">The artist, when known.</param>
/// <param name="Duration">The length in seconds, when known.</param>
/// <param name="VideoId">The YouTube video ID, when known.</param>
/// <param name="IsArtTrack">Whether this is an official YouTube Music audio track ("Provided to YouTube by …").</param>
internal sealed record InfoJsonDetails(string? Artist, double? Duration, string? VideoId = null, bool IsArtTrack = false);
