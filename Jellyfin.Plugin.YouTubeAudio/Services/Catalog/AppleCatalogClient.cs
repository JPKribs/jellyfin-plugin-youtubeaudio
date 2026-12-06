using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Siphonophore.Stolon;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.YouTubeAudio.Services.Catalog;

/// <summary>
/// Looks songs and artists up in Apple's public music catalog (the iTunes Search API, which
/// needs no account or key). Requests are spaced out to stay inside Apple's rate limit, and
/// answers are cached, up to <see cref="MaxCachedSearches"/> of them. Failures are logged and
/// treated as "no match", so a lookup never stops a download.
/// </summary>
public sealed class AppleCatalogClient : IDisposable
{
    /// <summary>Most search answers kept in memory. Each is tens of kilobytes of JSON.</summary>
    internal const int MaxCachedSearches = 1000;

    /// <summary>Largest answer read from Apple, YouTube's thumbnails, or a playlist source's covers, in bytes.</summary>
    internal const int MaxResponseBytes = 10 * 1024 * 1024;

    private const string SearchUrl = "https://itunes.apple.com/search";

    // Apple allows roughly 20 searches a minute.
    private static readonly TimeSpan _minInterval = TimeSpan.FromSeconds(3);

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly ILogger<AppleCatalogClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, string?> _cache = new(StringComparer.Ordinal);
    private DateTime _lastRequestUtc = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="AppleCatalogClient"/> class.
    /// </summary>
    public AppleCatalogClient(ILogger<AppleCatalogClient> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Finds the catalog song matching a download, or null when there is no confident match.
    /// </summary>
    public async Task<CatalogSong?> FindSongAsync(string? artist, string? title, double? durationSeconds, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var term = (artist + " " + title).Replace("\"", string.Empty, StringComparison.Ordinal);
        var json = await SearchAsync(term, "song", 15, cancellationToken).ConfigureAwait(false);
        return CatalogMatcher.PickBest(artist, title, durationSeconds, CatalogMatcher.ParseSongs(json));
    }

    /// <summary>
    /// Returns whether Apple lists this exact name as an artist, so a credit like
    /// "Katia &amp; Marielle Labèque" is kept as one act instead of being split.
    /// </summary>
    public async Task<bool> IsArtistAsync(string name, CancellationToken cancellationToken)
    {
        var json = await SearchAsync(name, "musicArtist", 5, cancellationToken).ConfigureAwait(false);
        return CatalogMatcher.ListsArtist(name, CatalogMatcher.ParseArtistNames(json));
    }

    /// <summary>
    /// Downloads an album cover at the given size, or returns null when it cannot be fetched.
    /// </summary>
    public async Task<byte[]?> GetArtworkAsync(string? artworkUrl100, int size, CancellationToken cancellationToken)
    {
        var url = CatalogMatcher.GetArtworkUrl(artworkUrl100, size);
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        try
        {
            return await GetBytesAsync(_httpClient, uri, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not download cover art");
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    /// <summary>
    /// Downloads a response body of at most <see cref="MaxResponseBytes"/>, within the client's timeout.
    /// </summary>
    /// <param name="client">The client to send the request with.</param>
    /// <param name="uri">The address to read.</param>
    /// <param name="cancellationToken">Stops the download.</param>
    /// <returns>The body.</returns>
    /// <exception cref="HttpRequestException">The request failed or timed out, or the body is larger than the limit.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    internal static async Task<byte[]> GetBytesAsync(HttpClient client, Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(client.Timeout);
        try
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using (body.ConfigureAwait(false))
            {
                return await StreamLimits.ReadCappedAsync(body, MaxResponseBytes, timeout.Token).ConfigureAwait(false)
                    ?? throw new HttpRequestException($"The answer from {uri.Host} is larger than {MaxResponseBytes} bytes.");
            }
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException($"The request to {uri.Host} timed out.", ex);
        }
    }

    /// <summary>Gets the number of search answers held in the cache.</summary>
    internal int CachedSearchCount => _cache.Count;

    /// <summary>
    /// Caches a search answer. Repeat lookups happen within one batch of downloads, so a full
    /// cache is simply emptied.
    /// </summary>
    internal void Remember(string url, string json)
    {
        if (_cache.Count >= MaxCachedSearches)
        {
            _cache.Clear();
        }

        _cache[url] = json;
    }

    /// <summary>
    /// Builds the search address for a term, which is also its key in the cache.
    /// </summary>
    /// <param name="term">The words to search for.</param>
    /// <param name="entity">What to search, such as song or musicArtist.</param>
    /// <param name="limit">The most results to ask for.</param>
    /// <param name="cancellationToken">Stops the encoding.</param>
    /// <returns>The search address.</returns>
    internal static async Task<string> BuildSearchUrlAsync(string term, string entity, int limit, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string>
        {
            ["term"] = term,
            ["media"] = "music",
            ["entity"] = entity,
            ["limit"] = limit.ToString(CultureInfo.InvariantCulture),
            ["country"] = "US"
        };
        using var content = new FormUrlEncodedContent(query);
        return SearchUrl + "?" + await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> SearchAsync(string term, string entity, int limit, CancellationToken cancellationToken)
    {
        var url = await BuildSearchUrlAsync(term, entity, limit, cancellationToken).ConfigureAwait(false);
        if (_cache.TryGetValue(url, out var cached))
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(url, out cached))
            {
                return cached;
            }

            var wait = _lastRequestUtc + _minInterval - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }

            string? json = null;
            try
            {
                json = Encoding.UTF8.GetString(await GetBytesAsync(_httpClient, new Uri(url), cancellationToken).ConfigureAwait(false));
                Remember(url, json);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Not cached: a later lookup may succeed.
                _logger.LogWarning(ex, "Apple catalog lookup failed for {Term}", FormatUtilities.SanitizeForLog(term));
            }
            finally
            {
                _lastRequestUtc = DateTime.UtcNow;
            }

            return json;
        }
        finally
        {
            _gate.Release();
        }
    }
}
