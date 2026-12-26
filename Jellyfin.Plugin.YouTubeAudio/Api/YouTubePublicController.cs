using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using Jellyfin.Plugin.YouTubeAudio.Services.Playlists;
using Jellyfin.Plugin.YouTubeAudio.Utilities;
using Siphonophore.Stolon;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.YouTubeAudio.Api;

/// <summary>
/// Public-facing surface that lets approved non-admin users submit download links.
/// The page is served anonymously and gates itself client-side against the signed-in user;
/// the JSON endpoints enforce approval server-side. Import into the library remains admin-only.
/// </summary>
[ApiController]
[Route("YouTube")]
public class YouTubePublicController : ControllerBase
{
    private const string UserIdClaim = "Jellyfin-UserId";

    /// <summary>The download page, in the web client's signed in shell. An administrator or an approved user of a kind that is on may open it.</summary>
    internal static readonly HostedPage DownloadPage = new("youtubeaudio", HostedPageAccess.SelectedUsers, HostedPageContent.Resource(typeof(Plugin).Assembly, "Web.youtubeaudio_download_public.html"))
    {
        Frame = HostedPageFrame.WebClient,
        Translations = "YouTubeAudio/Translations",
        Title = "YouTube",
        Mark = "YouTube",
        MarkIcon = "smart_display",
        Manifest = "youtube/manifest.webmanifest",
        TouchIcon = "youtube/icons/youtube-180.png",
        AllowedUsers = GetApprovedUsers,
        AccessCheck = "YouTube/Download/Access"
    };

    // The installed app's icons, by file name.
    private static readonly string[] _icons = ["youtube-180.png", "youtube-192.png", "youtube-512.png", "youtube-maskable-512.png"];

    private static string? _queuePageHtml;

    private readonly QueueDatabaseProvider _dbProvider;
    private readonly DownloadService _downloadService;
    private readonly LibraryService _libraryService;
    private readonly PlaylistImportService _playlistImportService;
    private readonly IUserManager _userManager;
    private readonly IServerApplicationPaths _paths;
    private readonly IAuthorizationContext _authorization;
    private readonly ILogger<YouTubePublicController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="YouTubePublicController"/> class.
    /// </summary>
    /// <param name="dbProvider">Keeps which items an approved user queued.</param>
    /// <param name="downloadService">The download service.</param>
    /// <param name="libraryService">The library service, used for artist and album lookups.</param>
    /// <param name="playlistImportService">The playlist import service, used for source names on the queue page.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="paths">The server application paths, used to locate the web client favicon.</param>
    /// <param name="authorization">Reads who a request is from.</param>
    /// <param name="logger">The logger.</param>
    public YouTubePublicController(
        QueueDatabaseProvider dbProvider,
        DownloadService downloadService,
        LibraryService libraryService,
        PlaylistImportService playlistImportService,
        IUserManager userManager,
        IServerApplicationPaths paths,
        IAuthorizationContext authorization,
        ILogger<YouTubePublicController> logger)
    {
        _dbProvider = dbProvider;
        _downloadService = downloadService;
        _libraryService = libraryService;
        _playlistImportService = playlistImportService;
        _userManager = userManager;
        _paths = paths;
        _authorization = authorization;
        _logger = logger;
    }

    /// <summary>Serves the download page.</summary>
    /// <returns>The page, or a redirect to its address in lowercase with a trailing slash, which its app's folder is.</returns>
    [HttpGet]
    [AllowAnonymous]
    [Produces("text/html")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public IActionResult Page()
        => string.Equals(Request.Path.Value, "/youtube/", StringComparison.Ordinal)
            ? UserPageGuard.Secure(this, DownloadPage.Serve(this))
            : Redirect(Request.PathBase + "/youtube/" + Request.QueryString);

    /// <summary>Sends the page's other address, <c>/YouTube/Download</c>, to the page.</summary>
    /// <returns>The redirect.</returns>
    [HttpGet("Download")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public IActionResult DownloadAddress() => Redirect(Request.PathBase + "/youtube/" + Request.QueryString);

    /// <summary>Answers whether the signed-in user may open the page.</summary>
    /// <returns>204 when they may, and 403 otherwise.</returns>
    [HttpGet("Download/Access")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> Access() => DownloadPage.CheckAccessAsync(this, _authorization);

    /// <summary>Serves the web app manifest that lets a browser install the page.</summary>
    /// <returns>The manifest.</returns>
    [HttpGet("manifest.webmanifest")]
    [AllowAnonymous]
    [Produces("application/manifest+json")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult WebManifest()
        => WebClientApp.ServeManifest(Response, WebClientApp.Manifest(
            "Jellyfin YouTube",
            "YouTube",
            StolonTranslations.Get(TranslationKeys.AppDescription, StolonTranslations.RequestLanguage(Request)),
            [new("icons/youtube-192.png", "192x192"), new("icons/youtube-512.png", "512x512"), new("icons/youtube-maskable-512.png", "512x512", "maskable")]));

    /// <summary>Serves the installed app's service worker.</summary>
    /// <returns>The script.</returns>
    [HttpGet("sw.js")]
    [AllowAnonymous]
    [Produces("text/javascript")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult ServiceWorker() => WebClientApp.ServeWorker(Response, WebClientApp.ServiceWorker("youtubeaudio", null));

    /// <summary>Serves one of the installed app's icons.</summary>
    /// <param name="name">The icon's file name.</param>
    /// <returns>The icon, or not found.</returns>
    [HttpGet("icons/{name}")]
    [AllowAnonymous]
    [Produces("image/png")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult AppIcon([FromRoute] string name)
    {
        var icon = _icons.Contains(name, StringComparer.Ordinal)
            ? typeof(Plugin).Assembly.GetManifestResourceStream(typeof(Plugin).Namespace + ".Web.youtubeaudio_icon_" + name)
            : null;
        if (icon == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(icon, "image/png");
    }

    /// <summary>Serves the public, read-only queue page (static HTML; requires a signed-in user client-side).</summary>
    /// <returns>The HTML page.</returns>
    [HttpGet("Queue")]
    [AllowAnonymous]
    [Produces("text/html")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ContentResult QueuePage()
    {
        PublicPage.ApplyHardeningHeaders(Response);
        var language = StolonTranslations.RequestLanguage(Request);
        var html = StatusPage.Render(
            StolonTranslations.Get(TranslationKeys.MessageLoading, language),
            string.Empty,
            title: StolonTranslations.Get(TranslationKeys.Queue, language),
            buttonText: null,
            showSpinner: true,
            content: (_queuePageHtml ??= ReadResource("youtubeaudio_queue_public.html")) ?? Unavailable(language));
        return Content(html, "text/html");
    }

    /// <summary>
    /// Lists the download queue, read-only, for any signed-in user. Titles, artists, albums and
    /// status only; no URLs, file names or error details.
    /// </summary>
    /// <returns>The queue, oldest first.</returns>
    [HttpGet("Queue/Items")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<List<PublicQueueItem>> QueueItems()
    {
        PublicPage.ApplyHardeningHeaders(Response);
        var sourceNames = _playlistImportService.GetSources().ToDictionary(s => s.Id, s => s.Name, StringComparer.Ordinal);
        return Ok(_downloadService.GetPublicQueue(sourceNames, StolonTranslations.RequestLanguage(Request)));
    }

    /// <summary>Serves the web client's favicon so the page can reuse the server's real icon at a stable path.</summary>
    /// <returns>The favicon bytes, or 404 when none could be located.</returns>
    [HttpGet("favicon.ico")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult Favicon() => PublicPage.Favicon(_paths, Response);

    /// <summary>Reports whether the signed-in user may submit downloads.</summary>
    /// <returns>An object with an Approved flag, and an Audio and a Video flag for what the user may submit.</returns>
    [HttpGet("Download/Info")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult Info()
    {
        PublicPage.ApplyHardeningHeaders(Response);
        var access = CheckAccess();
        return Ok(new { Approved = access.Audio || access.Video, access.Audio, access.Video });
    }

    /// <summary>Queues a submitted URL with metadata and starts the download in the background.</summary>
    /// <param name="request">The submitted URL and metadata.</param>
    /// <param name="cancellationToken">Cancellation token tied to the HTTP request.</param>
    /// <returns>The number of queued items, or an error.</returns>
    [HttpPost("Download/Submit")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> Submit([FromBody] SubmitRequest request, CancellationToken cancellationToken)
    {
        PublicPage.ApplyHardeningHeaders(Response);

        var access = CheckAccess();
        ArgumentNullException.ThrowIfNull(request);

        if (!(request.Kind == MediaKind.Video ? access.Video : access.Audio))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (request.Kind == MediaKind.Audio && (string.IsNullOrWhiteSpace(request.Artist)
            || string.IsNullOrWhiteSpace(request.Album)
            || !request.Year.HasValue))
        {
            return BadRequest(UserMessages.MessageBody(TranslationKeys.ErrorDetailsRequired, Request));
        }

        try
        {
            // Approved users may queue only so much from one playlist link; admins are not limited.
            var maxPlaylistItems = access.IsAdministrator ? 0 : Math.Max(0, Plugin.Instance?.Configuration.MaxPublicPlaylistItems ?? 0);
            var result = request.Kind == MediaKind.Video
                ? await _downloadService.QueueVideosAsync(request.Url, null, request.Title, maxPlaylistItems, cancellationToken).ConfigureAwait(false)
                : new QueueResult
                {
                    Items = await _downloadService.QueueUrlAsync(
                        request.Url,
                        request.Artist,
                        request.Album,
                        request.Year,
                        request.Title,
                        maxPlaylistItems,
                        cancellationToken).ConfigureAwait(false)
                };

            var ids = result.Items.Select(i => i.Id).ToList();
            if (ids.Count > 0)
            {
                // An empty list would start everything in the queue.
                if (!access.IsAdministrator)
                {
                    _dbProvider.Database.MarkFromUser(ids);
                }

                _downloadService.StartProcessing(ids);
            }

            return Ok(new { Queued = ids.Count, result.Duplicates });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(UserMessages.ErrorBody(ex, Request));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in approved-user submit");
            return StatusCode(500, UserMessages.MessageBody(TranslationKeys.ErrorInternal, Request));
        }
    }

    /// <summary>Searches existing library artists, for the submit form's artist lookup.</summary>
    /// <param name="query">The search query.</param>
    /// <returns>Matching artist names.</returns>
    [HttpGet("Download/Artists")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<List<string>> Artists([FromQuery] string query)
    {
        PublicPage.ApplyHardeningHeaders(Response);
        if (!CheckAccess().Audio)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return Ok(_libraryService.SearchArtists(query ?? string.Empty));
    }

    /// <summary>Searches existing library albums, optionally filtered by artist, for the submit form's album lookup.</summary>
    /// <param name="query">The search query.</param>
    /// <param name="artist">An optional artist name to filter by.</param>
    /// <returns>Matching album names.</returns>
    [HttpGet("Download/Albums")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<List<string>> Albums([FromQuery] string query, [FromQuery] string? artist = null)
    {
        PublicPage.ApplyHardeningHeaders(Response);
        if (!CheckAccess().Audio)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        return Ok(_libraryService.SearchAlbums(query ?? string.Empty, artist));
    }

    /// <summary>
    /// Works out what the signed-in user may submit of what is on in Settings: administrators everything, other users
    /// only what they are approved for.
    /// </summary>
    internal (bool Audio, bool Video, bool IsAdministrator) CheckAccess()
    {
        var raw = User.FindFirst(UserIdClaim)?.Value;
        if (string.IsNullOrEmpty(raw) || !Guid.TryParse(raw, out var userId))
        {
            return (false, false, false);
        }

        var user = _userManager.GetUserById(userId);
        if (user == null)
        {
            return (false, false, false);
        }

        var config = Plugin.Instance?.Configuration;
        var isAdministrator = user.HasPermission(PermissionKind.IsAdministrator);
        return (
            config?.AudioEnabled != false && (isAdministrator || IsListed(config?.ApprovedUserIds, userId)),
            config?.VideoEnabled != false && (isAdministrator || IsListed(config?.ApprovedVideoUserIds, userId)),
            isAdministrator);
    }

    // The users approved for a kind that is on.
    private static IEnumerable<Guid> GetApprovedUsers()
    {
        var config = Plugin.Instance?.Configuration;
        if (config == null)
        {
            return [];
        }

        return (config.AudioEnabled ? config.ApprovedUserIds : [])
            .Concat(config.VideoEnabled ? config.ApprovedVideoUserIds : [])
            .Select(id => Guid.TryParse(id, out var userId) ? userId : Guid.Empty)
            .Where(id => id != Guid.Empty);
    }

    private static bool IsListed(List<string>? ids, Guid userId)
        => ids?.Any(id => string.Equals(NormalizeId(id), userId.ToString("N"), StringComparison.OrdinalIgnoreCase)) == true;

    private static string NormalizeId(string id)
        => Guid.TryParse(id, out var g) ? g.ToString("N") : id;

    // The page a missing embedded fragment shows in its place.
    private static string Unavailable(string? language)
        => "<!DOCTYPE html><html><body>" + StolonTranslations.Get(TranslationKeys.ErrorPageUnavailable, language) + "</body></html>";

    private static string? ReadResource(string fileName)
    {
        var assembly = typeof(Plugin).Assembly;
        var resourceName = typeof(Plugin).Namespace + ".Web." + fileName;
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
