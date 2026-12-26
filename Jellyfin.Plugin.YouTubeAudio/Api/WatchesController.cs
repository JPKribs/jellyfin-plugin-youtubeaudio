using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.YouTubeAudio.Models;
using Jellyfin.Plugin.YouTubeAudio.Services.Watches;
using Jellyfin.Plugin.YouTubeAudio.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Siphonophore.Stolon;

namespace Jellyfin.Plugin.YouTubeAudio.Api;

/// <summary>
/// API controller for the watched playlists.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("YouTubeAudio/Watches")]
[Produces(MediaTypeNames.Application.Json)]
public class WatchesController : ControllerBase
{
    private readonly PlaylistWatchService _watches;
    private readonly ILogger<WatchesController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchesController"/> class.
    /// </summary>
    /// <param name="watches">The watched playlists.</param>
    /// <param name="logger">The logger.</param>
    public WatchesController(PlaylistWatchService watches, ILogger<WatchesController> logger)
    {
        _watches = watches;
        _logger = logger;
    }

    private string? Language => StolonTranslations.RequestLanguage(Request);

    /// <summary>
    /// Lists the watched playlists.
    /// </summary>
    /// <returns>The watches, by name.</returns>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<List<PlaylistWatchDto>> GetWatches() => Ok(_watches.GetWatches(Language));

    /// <summary>
    /// Adds a watched playlist.
    /// </summary>
    /// <param name="request">The playlist and how to download it.</param>
    /// <param name="cancellationToken">Cancellation token tied to the HTTP request.</param>
    /// <returns>The watch, and what was queued.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<PlaylistWatchCheck>> Add([FromBody] PlaylistWatchRequest request, CancellationToken cancellationToken)
        => RunAsync(() => _watches.AddAsync(request, Language, cancellationToken));

    /// <summary>
    /// Changes a watched playlist.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    /// <param name="request">The playlist and how to download it.</param>
    /// <param name="cancellationToken">Cancellation token tied to the HTTP request.</param>
    /// <returns>The watch, and what was queued.</returns>
    [HttpPost("{id}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<PlaylistWatchCheck>> Update(string id, [FromBody] PlaylistWatchRequest request, CancellationToken cancellationToken)
        => RunAsync(() => _watches.UpdateAsync(id, request, Language, cancellationToken));

    /// <summary>
    /// Looks for new videos in a watched playlist now.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    /// <param name="cancellationToken">Cancellation token tied to the HTTP request.</param>
    /// <returns>The watch, and what was queued.</returns>
    [HttpPost("{id}/Check")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<PlaylistWatchCheck>> Check(string id, CancellationToken cancellationToken)
        => RunAsync(() => _watches.CheckAsync(id, Language, cancellationToken));

    /// <summary>
    /// Stops watching a playlist. What it queued and downloaded stays.
    /// </summary>
    /// <param name="id">The watch ID.</param>
    /// <param name="cancellationToken">Cancellation token tied to the HTTP request.</param>
    /// <returns>Success status.</returns>
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        await _watches.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        return Ok(new { Success = true });
    }

    // Runs a change and turns what the caller did wrong into an answer they can read.
    private async Task<ActionResult<PlaylistWatchCheck>> RunAsync(Func<Task<PlaylistWatchCheck>> action)
    {
        try
        {
            return Ok(await action().ConfigureAwait(false));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(UserMessages.ErrorBody(ex, Request));
        }
        catch (FileNotFoundException ex)
        {
            return NotFound(UserMessages.ErrorBody(ex, Request));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error in a watched playlist endpoint");
            return StatusCode(500, UserMessages.MessageBody(TranslationKeys.ErrorInternal, Request));
        }
    }
}
