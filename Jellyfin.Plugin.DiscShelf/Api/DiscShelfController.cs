using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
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
/// Disc Shelf API. Admin only.
/// </summary>
[ApiController]
[Route("DiscShelf")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces("application/json")]
public class DiscShelfController : ControllerBase
{
    private readonly DiscShelfManager _manager;
    private readonly WebCheckService _webCheck;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscShelfController"/> class.
    /// </summary>
    /// <param name="manager">Shelf manager.</param>
    /// <param name="webCheck">Web add-on self-check.</param>
    public DiscShelfController(DiscShelfManager manager, WebCheckService webCheck)
    {
        _manager = manager;
        _webCheck = webCheck;
    }

    /// <summary>
    /// Checks from the server side that the web app is served with the Disc Shelf add-on.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    [HttpGet("WebCheck")]
    public async Task<ActionResult<object>> WebCheck(CancellationToken cancellationToken)
        => Ok(await _webCheck.CheckAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Gets status info for the settings page.
    /// </summary>
    /// <returns>Status.</returns>
    [HttpGet("Status")]
    public ActionResult<object> GetStatus()
    {
        return Ok(new
        {
            ShelfFolder = _manager.ShelfRoot,
            TmdbConfigured = TmdbClient.IsConfigured,
            Formats = DiscShelfManager.Formats,
            StreamingServices = StreamingServices.All.Select(s => new { s.Key, s.Name }),
            Libraries = _manager.GetMovieLibraries(),
        });
    }

    /// <summary>
    /// Searches for a movie.
    /// </summary>
    /// <param name="query">Title.</param>
    /// <param name="year">Optional year.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Hits.</returns>
    [HttpGet("Search")]
    public async Task<ActionResult<IReadOnlyList<MovieSearchResult>>> Search([FromQuery, Required] string query, [FromQuery] int? year, CancellationToken cancellationToken)
    {
        var (title, parsedYear) = DiscShelfManager.ParseLine(query);
        return Ok(await _manager.SearchAsync(title, year ?? parsedYear, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Lists the shelf.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The discs.</returns>
    [HttpGet("Discs")]
    public async Task<ActionResult<IReadOnlyList<ShelfItem>>> GetDiscs(CancellationToken cancellationToken)
        => Ok(await _manager.GetShelfAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Adds a disc.
    /// </summary>
    /// <param name="request">The disc.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The new entry.</returns>
    [HttpPost("Discs")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<DiscEntry>> AddDisc([FromBody, Required] AddDiscRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _manager.AddAsync(request, true, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Adds many discs from a list of titles.
    /// </summary>
    /// <param name="request">The lines.</param>
    /// <param name="scan">Whether to start a library scan when done.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    [HttpPost("Discs/Bulk")]
    public async Task<ActionResult<BulkAddResult>> BulkAdd([FromBody, Required] BulkAddRequest request, [FromQuery] bool scan = true, CancellationToken cancellationToken = default)
        => Ok(await _manager.BulkAddAsync(request, scan, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Updates a disc's format, location, barcode, runtime or trailer.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="request">New values.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entry.</returns>
    [HttpPost("Discs/{id}")]
    public async Task<ActionResult<DiscEntry>> UpdateDisc([FromRoute, Required] Guid id, [FromBody, Required] AddDiscRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var disc = await _manager.UpdateAsync(id, request, cancellationToken).ConfigureAwait(false);
            return disc is null ? NotFound() : Ok(disc);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Removes a disc.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content.</returns>
    [HttpDelete("Discs/{id}")]
    public async Task<ActionResult> RemoveDisc([FromRoute, Required] Guid id, CancellationToken cancellationToken)
    {
        try
        {
            return await _manager.RemoveAsync(id, cancellationToken).ConfigureAwait(false) ? NoContent() : NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Re-creates missing files, re-attaches the library and rescans.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of repaired entries.</returns>
    [HttpPost("Repair")]
    public async Task<ActionResult<object>> Repair(CancellationToken cancellationToken)
        => Ok(new { Repaired = await _manager.RepairAsync(cancellationToken).ConfigureAwait(false) });
}
