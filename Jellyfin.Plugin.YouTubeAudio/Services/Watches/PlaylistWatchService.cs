using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Utilities;
using Microsoft.Extensions.Logging;
using Siphonophore.Stolon;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Watches;

/// <summary>
/// Watches YouTube playlists: it remembers the videos each one had, and queues and downloads the ones added since.
/// </summary>
public sealed partial class PlaylistWatchService : IDisposable
{
    private const int MaxNameLength = 200;

    private readonly DownloadService _downloadService;
    private readonly QueueDatabaseProvider _dbProvider;
    private readonly ILogger<PlaylistWatchService> _logger;

    // One change or check at a time, so a video is never queued by two of them.
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaylistWatchService"/> class.
    /// </summary>
    /// <param name="downloadService">Reads the playlists and downloads the videos.</param>
    /// <param name="dbProvider">The queue database, which holds the watches.</param>
    /// <param name="logger">The logger.</param>
    public PlaylistWatchService(DownloadService downloadService, QueueDatabaseProvider dbProvider, ILogger<PlaylistWatchService> logger)
    {
        _downloadService = downloadService;
        _dbProvider = dbProvider;
        _logger = logger;
    }

    /// <summary>
    /// Gets or sets how a playlist is read, so tests need no YouTube.
    /// </summary>
    internal Func<string, CancellationToken, Task<PlaylistListing?>>? ReadPlaylist { get; set; }

    /// <summary>
    /// Lists the watched playlists.
    /// </summary>
    /// <param name="language">The language of the error messages, or null for US English.</param>
    /// <returns>The watches, by name.</returns>
    public List<PlaylistWatchDto> GetWatches(string? language)
        => _dbProvider.Database.GetWatches().Select(watch => ToDto(watch, language)).ToList();

    /// <summary>
    /// Adds a watch, and reads its playlist to learn what is already there.
    /// </summary>
    /// <param name="request">The playlist and how to download it.</param>
    /// <param name="language">The language of the error messages, or null for US English.</param>
    /// <param name="cancellationToken">Cancels reading the playlist. Nothing is saved then.</param>
    /// <returns>The watch, and what was queued.</returns>
    /// <exception cref="ArgumentException">The link is not a playlist's, the playlist is already watched, or it could not be read.</exception>
    public Task<PlaylistWatchCheck> AddAsync(PlaylistWatchRequest request, string? language, CancellationToken cancellationToken = default)
        => SaveAsync(null, request, language, cancellationToken);

    /// <summary>
    /// Changes a watch. A new link or kind makes it start over, as if it were added again.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    /// <param name="request">The playlist and how to download it.</param>
    /// <param name="language">The language of the error messages, or null for US English.</param>
    /// <param name="cancellationToken">Cancels reading the playlist. Nothing is saved then.</param>
    /// <returns>The watch, and what was queued.</returns>
    /// <exception cref="ArgumentException">The link is not a playlist's, the playlist is already watched, or it could not be read.</exception>
    /// <exception cref="FileNotFoundException">There is no such watch.</exception>
    public Task<PlaylistWatchCheck> UpdateAsync(string id, PlaylistWatchRequest request, string? language, CancellationToken cancellationToken = default)
        => SaveAsync(id, request, language, cancellationToken);

    /// <summary>
    /// Stops watching a playlist. What it queued and downloaded stays.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    /// <param name="cancellationToken">Cancels waiting for a running check.</param>
    /// <returns>A task.</returns>
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _dbProvider.Database.DeleteWatch(id);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Checks one watch now, on or off.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    /// <param name="language">The language of the error messages, or null for US English.</param>
    /// <param name="cancellationToken">Cancels reading the playlist.</param>
    /// <returns>The watch, and what was queued.</returns>
    /// <exception cref="ArgumentException">Its kind of download is off in Settings.</exception>
    /// <exception cref="FileNotFoundException">There is no such watch.</exception>
    public async Task<PlaylistWatchCheck> CheckAsync(string id, string? language, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var watch = Find(id);
            if (!DownloadService.IsEnabled(watch.Kind))
            {
                throw UserMessages.Argument(GetOffMessage(watch.Kind));
            }

            return ToCheck(watch, await CheckCoreAsync(watch, cancellationToken).ConfigureAwait(false), language);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Checks every watch that is on, for the scheduled task. A playlist that fails does not stop the others.
    /// </summary>
    /// <param name="progress">Hears how far along it is, in percent.</param>
    /// <param name="cancellationToken">Stops the check. Playlists already checked keep their result.</param>
    /// <returns>How many videos were queued.</returns>
    public async Task<int> CheckAllAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var ids = _dbProvider.Database.GetWatches().Where(IsActive).Select(watch => watch.Id).ToList();
        var queued = 0;
        for (var index = 0; index < ids.Count; index++)
        {
            await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // It may have been changed or deleted while the ones before it were read.
                if (_dbProvider.Database.GetWatches().FirstOrDefault(watch => watch.Id == ids[index]) is { } watch && IsActive(watch))
                {
                    queued += (await CheckCoreAsync(watch, cancellationToken).ConfigureAwait(false)).Items.Count;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Could not check watched playlist {Id}", ids[index]);
            }
            finally
            {
                _lock.Release();
            }

            progress.Report(100d * (index + 1) / ids.Count);
        }

        if (queued > 0)
        {
            _logger.LogInformation("Queued {Count} new video(s) from the watched playlists", queued);
        }

        return queued;
    }

    /// <inheritdoc />
    public void Dispose() => _lock.Dispose();

    /// <summary>
    /// Reads the playlist ID from a link to a YouTube playlist.
    /// </summary>
    /// <param name="url">The link as entered.</param>
    /// <returns>The ID, or null when the link names no playlist. A mix is not one, since YouTube makes it up anew for each viewer.</returns>
    internal static string? GetPlaylistId(string? url)
        => DownloadService.TryNormalizeYouTubeUrl(url, out var normalized)
            && PlaylistIdRegex().Match(normalized) is { Success: true } match
            && !match.Groups[1].Value.StartsWith("RD", StringComparison.Ordinal)
                ? match.Groups[1].Value
                : null;

    private static string GetUrl(string playlistId) => "https://www.youtube.com/playlist?list=" + playlistId;

    private static bool IsActive(PlaylistWatch watch) => watch.Enabled && DownloadService.IsEnabled(watch.Kind);

    private static string GetOffMessage(MediaKind kind) => kind == MediaKind.Video ? TranslationKeys.ErrorVideoOff : TranslationKeys.ErrorAudioOff;

    private static PlaylistWatchDto ToDto(PlaylistWatch watch, string? language) => new()
    {
        Id = watch.Id,
        Url = GetUrl(watch.PlaylistId),
        Name = watch.Name,
        Kind = watch.Kind,
        Enabled = watch.Enabled,
        CheckedAt = watch.CheckedAt,
        LastQueued = watch.LastQueued,
        Error = watch.Error == null ? null : StolonTranslations.Get(watch.Error, language)
    };

    private static PlaylistWatchCheck ToCheck(PlaylistWatch watch, QueueResult queued, string? language) => new()
    {
        Watch = ToDto(watch, language),
        Queued = queued.Items.Count,
        Duplicates = queued.Duplicates
    };

    private async Task<PlaylistWatchCheck> SaveAsync(string? id, PlaylistWatchRequest request, string? language, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var playlistId = GetPlaylistId(request.Url) ?? throw UserMessages.Argument(TranslationKeys.ErrorNotPlaylistUrl);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var watch = id == null
                ? new PlaylistWatch { Id = Guid.NewGuid().ToString("N"), CreatedAt = UtcTime.Format(DateTime.UtcNow) }
                : Find(id);
            if (_dbProvider.Database.GetWatches().Any(other => other.Id != watch.Id && other.PlaylistId == playlistId && other.Kind == request.Kind))
            {
                throw UserMessages.Argument(TranslationKeys.ErrorAlreadyWatched);
            }

            var startsOver = id == null || watch.PlaylistId != playlistId || watch.Kind != request.Kind;
            var name = request.Name?.Trim() ?? string.Empty;
            watch.PlaylistId = playlistId;
            watch.Kind = request.Kind;
            watch.Enabled = request.Enabled;
            watch.Name = name.Length > MaxNameLength ? name[..MaxNameLength] : name.Length > 0 || startsOver ? name : watch.Name;
            if (!startsOver)
            {
                _dbProvider.Database.SaveWatch(watch);
                return ToCheck(watch, new QueueResult(), language);
            }

            if (!DownloadService.IsEnabled(watch.Kind))
            {
                throw UserMessages.Argument(GetOffMessage(watch.Kind));
            }

            var playlist = await ReadAsync(playlistId, cancellationToken).ConfigureAwait(false)
                ?? throw UserMessages.Argument(TranslationKeys.ErrorPlaylistUnavailable);
            if (watch.Name.Length == 0)
            {
                watch.Name = string.IsNullOrWhiteSpace(playlist.Title) ? playlistId : playlist.Title.Trim();
            }

            var queued = request.DownloadExisting ? Queue(watch, playlist, playlist.Videos) : new QueueResult();
            Finish(watch, playlist.Videos, queued, true);
            return ToCheck(watch, queued, language);
        }
        finally
        {
            _lock.Release();
        }
    }

    // Queues what is new in a watch's playlist. Call under the lock.
    private async Task<QueueResult> CheckCoreAsync(PlaylistWatch watch, CancellationToken cancellationToken)
    {
        var playlist = await ReadAsync(watch.PlaylistId, cancellationToken).ConfigureAwait(false);
        if (playlist == null)
        {
            watch.CheckedAt = UtcTime.Format(DateTime.UtcNow);
            watch.LastQueued = 0;
            watch.Error = TranslationKeys.ErrorPlaylistUnavailable;
            _dbProvider.Database.SaveWatch(watch);
            return new QueueResult();
        }

        var known = _dbProvider.Database.GetWatchVideos(watch.Id);
        var added = playlist.Videos.Where(video => known.Add(video.Id)).ToList();
        var queued = Queue(watch, playlist, added);
        Finish(watch, added, queued, false);
        return queued;
    }

    private QueueResult Queue(PlaylistWatch watch, PlaylistListing playlist, IReadOnlyList<ListedVideo> videos)
        => videos.Count == 0
            ? new QueueResult()
            : watch.Kind == MediaKind.Video ? _downloadService.QueueListedVideos(videos, playlist.Title) : _downloadService.QueueListedSongs(videos);

    // Saves the result and starts the downloads.
    private void Finish(PlaylistWatch watch, IReadOnlyList<ListedVideo> videos, QueueResult queued, bool startsOver)
    {
        watch.CheckedAt = UtcTime.Format(DateTime.UtcNow);
        watch.LastQueued = queued.Items.Count;
        watch.Error = null;
        _dbProvider.Database.AddWatchVideos(watch.Id, videos.Select(video => video.Id), startsOver);
        _dbProvider.Database.SaveWatch(watch);
        if (queued.Items.Count > 0)
        {
            // An empty list would start everything in the queue.
            _downloadService.StartProcessing(queued.Items.Select(item => item.Id).ToList());
        }
    }

    private Task<PlaylistListing?> ReadAsync(string playlistId, CancellationToken cancellationToken)
        => ReadPlaylist == null
            ? _downloadService.ReadPlaylistAsync(GetUrl(playlistId), 0, cancellationToken)
            : ReadPlaylist(GetUrl(playlistId), cancellationToken);

    private PlaylistWatch Find(string id)
        => _dbProvider.Database.GetWatches().FirstOrDefault(watch => watch.Id == id) ?? throw UserMessages.NotFound(TranslationKeys.ErrorWatchNotFound);

    [GeneratedRegex(@"[?&]list=([A-Za-z0-9_-]{2,64})(?=&|#|\z)")]
    private static partial Regex PlaylistIdRegex();
}
