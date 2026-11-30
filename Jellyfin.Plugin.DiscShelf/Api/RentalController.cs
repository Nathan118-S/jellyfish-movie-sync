using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Reflection;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DiscShelf.Models;
using Jellyfin.Plugin.DiscShelf.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DiscShelf.Api;

/// <summary>
/// Rental API. Any signed-in Jellyfin user can rent; managing all rentals is admin only.
/// </summary>
[ApiController]
[Route("DiscShelf")]
[Produces("application/json")]
public class RentalController : ControllerBase
{
    private const string UserIdClaim = "Jellyfin-UserId";

    private readonly RentalManager _rentals;
    private readonly TrailerService _trailers;

    /// <summary>
    /// Initializes a new instance of the <see cref="RentalController"/> class.
    /// </summary>
    /// <param name="rentals">Rental manager.</param>
    /// <param name="trailers">Trailer service.</param>
    public RentalController(RentalManager rentals, TrailerService trailers)
    {
        _rentals = rentals;
        _trailers = trailers;
    }

    /// <summary>
    /// Gets an item's YouTube trailers in the order the web app should try them, skipping ones YouTube won't embed.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The trailers.</returns>
    [HttpGet("Trailers/{itemId}")]
    [Authorize]
    public async Task<ActionResult<TrailerList>> GetTrailers([FromRoute, Required] Guid itemId, CancellationToken cancellationToken)
        => Ok(await _trailers.GetTrailersAsync(itemId, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// The rental page. The page itself is static; it signs in with the browser's existing Jellyfin session.
    /// </summary>
    /// <returns>HTML.</returns>
    [HttpGet("RentPage")]
    [AllowAnonymous]
    [Produces("text/html")]
    public ActionResult GetRentPage()
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(typeof(Plugin).Namespace + ".Web.rent.html");
        if (stream is null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream);
        return Content(reader.ReadToEnd(), "text/html; charset=utf-8");
    }

    /// <summary>
    /// The web-app plugin that shows the rent pop-up when Play is pressed on a disc.
    /// </summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult GetClientScript()
    {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(typeof(Plugin).Namespace + ".Web.play-intercept.js");
        if (stream is null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream);
        Response.Headers.CacheControl = "no-cache";
        return Content(reader.ReadToEnd(), "application/javascript; charset=utf-8");
    }

    /// <summary>
    /// Tells the web app whether pressing Play on this item should show the rent pop-up.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The check.</returns>
    [HttpGet("Rentals/PlayCheck/{itemId}")]
    [Authorize]
    public async Task<ActionResult<PlayCheck>> GetPlayCheck([FromRoute, Required] Guid itemId, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Forbid();
        }

        return Ok(await _rentals.GetPlayCheckAsync(userId.Value, itemId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Gets the rental page data for the signed-in user.
    /// </summary>
    /// <param name="itemId">The movie the page was opened from.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Page data.</returns>
    [HttpGet("Rentals/Page")]
    [Authorize]
    public async Task<ActionResult<RentalPageData>> GetPage([FromQuery] Guid? itemId, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Forbid();
        }

        return Ok(await _rentals.GetPageAsync(userId.Value, itemId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Rents a disc to the signed-in user. Instant - no approval.
    /// </summary>
    /// <param name="request">Which disc (ItemId or DiscId) and an optional note.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rental.</returns>
    [HttpPost("Rentals")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Rental>> Rent([FromBody, Required] RentalActionRequest request, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Forbid();
        }

        try
        {
            return Ok(await _rentals.RentAsync(userId.Value, request, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Marks a rental returned. Renters can return their own; admins can return any.
    /// </summary>
    /// <param name="id">Rental id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rental.</returns>
    [HttpPost("Rentals/{id}/Return")]
    [Authorize]
    public async Task<ActionResult<Rental>> Return([FromRoute, Required] Guid id, CancellationToken cancellationToken)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Forbid();
        }

        try
        {
            return Ok(await _rentals.ReturnAsync(id, userId.Value, User.IsInRole("Administrator"), cancellationToken).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Lists all rentals (admin).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Rentals.</returns>
    [HttpGet("Rentals")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult<IReadOnlyList<Rental>>> GetAll(CancellationToken cancellationToken)
        => Ok(await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Sets whether a rental has been paid (admin).
    /// </summary>
    /// <param name="id">Rental id.</param>
    /// <param name="request">Body with Paid.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rental.</returns>
    [HttpPost("Rentals/{id}/Paid")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult<Rental>> SetPaid([FromRoute, Required] Guid id, [FromBody, Required] RentalActionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _rentals.SetPaidAsync(id, request.Paid ?? true, cancellationToken).ConfigureAwait(false));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    private Guid? CurrentUserId()
        => Guid.TryParse(User.FindFirstValue(UserIdClaim), out var id) && id != Guid.Empty ? id : null;
}
