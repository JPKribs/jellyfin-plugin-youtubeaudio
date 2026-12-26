using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Mime;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services;
using Jellyfin.Plugin.YouTubeAudio.Services.Videos;
using Jellyfin.Plugin.YouTubeAudio.Utilities;
using Siphonophore.Stolon;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.YouTubeAudio.Api;

/// <summary>
/// API controller for downloaded videos: their details, files, libraries and import.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("YouTubeAudio/Videos")]
[Produces(MediaTypeNames.Application.Json)]
public class VideosController : ControllerBase
{
    private readonly VideoImportService _videoImportService;
    private readonly LibraryService _libraryService;
    private readonly ILogger<VideosController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideosController"/> class.
    /// </summary>
    /// <param name="videoImportService">The video import service.</param>
    /// <param name="libraryService">The library service.</param>
    /// <param name="logger">The logger.</param>
    public VideosController(VideoImportService videoImportService, LibraryService libraryService, ILogger<VideosController> logger)
    {
        _videoImportService = videoImportService;
        _libraryService = libraryService;
        _logger = logger;
    }

    /// <summary>
    /// Lists the downloaded videos ready for import, with the place each one goes.
    /// </summary>
    /// <returns>The videos.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<VideoListResponse> GetVideos() => Ok(new VideoListResponse { Items = _videoImportService.GetVideos() });

    /// <summary>
    /// Saves edited details of downloaded videos.
    /// </summary>
    /// <param name="requests">The edits. A null field is left as it is.</param>
    /// <returns>The edited videos, with the place each one goes.</returns>
    [HttpPost("Details")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<VideoListResponse> SaveDetails([FromBody] List<VideoUpdateRequest> requests)
    {
        try
        {
            return Ok(new VideoListResponse { Items = _videoImportService.Update(requests) });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(UserMessages.ErrorBody(ex, Request));
        }
        catch (FileNotFoundException ex)
        {
            return NotFound(UserMessages.ErrorBody(ex, Request));
        }
    }

    /// <summary>
    /// Imports downloaded videos into the home video library.
    /// </summary>
    /// <param name="request">The IDs of the videos.</param>
    /// <returns>What was imported, replaced, skipped and refused.</returns>
    [HttpPost("Import")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<ImportResult>> Import([FromBody] ImportRequest request)
    {
        try
        {
            var result = await _videoImportService.ImportAsync(request.Ids, StolonTranslations.RequestLanguage(Request), HttpContext.RequestAborted).ConfigureAwait(false);
            if (result.ChangedPaths.Count > 0)
            {
                _libraryService.RefreshPaths(result.ChangedPaths);
            }

            return Ok(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error in the video Import endpoint");
            return StatusCode(500, UserMessages.MessageBody(TranslationKeys.ErrorInternal, Request));
        }
    }

    /// <summary>
    /// Streams a downloaded video so it can be watched before it is imported. Supports range requests, so a player can seek.
    /// </summary>
    /// <param name="id">The queue item ID.</param>
    /// <returns>The video file, or 404 when it is not downloaded.</returns>
    [HttpGet("{id}/Media")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult GetMedia(string id)
    {
        var file = _videoImportService.GetMedia(id);
        if (file == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(file.Value.Path, file.Value.ContentType, enableRangeProcessing: true);
    }

    /// <summary>
    /// Gets a downloaded video's poster.
    /// </summary>
    /// <param name="id">The queue item ID.</param>
    /// <returns>The image, or 404 when there is none.</returns>
    [HttpGet("{id}/Poster")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult GetPoster(string id)
    {
        var path = _videoImportService.GetPoster(id);
        if (path == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(path, "image/jpeg");
    }

    /// <summary>
    /// Lists the home video libraries in Jellyfin.
    /// </summary>
    /// <returns>The libraries.</returns>
    [HttpGet("Libraries")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<List<LibraryInfo>> GetLibraries() => Ok(_libraryService.GetVideoLibraries());
}
