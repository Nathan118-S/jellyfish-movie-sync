using System;
using System.Collections.Generic;
using System.Globalization;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Shared logic for the links Disc Shelf adds to a disc's movie page (next to the IMDb / TMDB links).
/// </summary>
public abstract class RentLinkProviderBase : IExternalUrlProvider
{
    private readonly DiscShelfManager _shelfManager;
    private readonly RentalManager _rentalManager;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IServerApplicationHost _appHost;

    /// <summary>
    /// Initializes a new instance of the <see cref="RentLinkProviderBase"/> class.
    /// </summary>
    /// <param name="shelfManager">Shelf manager.</param>
    /// <param name="rentalManager">Rental manager.</param>
    /// <param name="httpContextAccessor">HTTP context accessor (to build a link that matches the address in the browser).</param>
    /// <param name="appHost">Server host.</param>
    protected RentLinkProviderBase(DiscShelfManager shelfManager, RentalManager rentalManager, IHttpContextAccessor httpContextAccessor, IServerApplicationHost appHost)
    {
        _shelfManager = shelfManager;
        _rentalManager = rentalManager;
        _httpContextAccessor = httpContextAccessor;
        _appHost = appHost;
    }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <summary>Gets a value indicating whether this link is shown while the disc is out (vs. available).</summary>
    protected abstract bool ShowWhenOut { get; }

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is not Movie || !RentalManager.Terms().Enabled)
        {
            yield break;
        }

        var disc = _shelfManager.FindDisc(item);
        if (disc is null || StreamingServices.IsDigital(disc.Format) || (_rentalManager.ActiveRentalFor(disc.Id) is not null) != ShowWhenOut)
        {
            yield break;
        }

        yield return BaseUrl() + "/DiscShelf/RentPage?itemId=" + item.Id.ToString("N", CultureInfo.InvariantCulture);
    }

    private string BaseUrl()
    {
        // The web client only shows absolute links, so build one from the address the browser used
        // (this includes any base URL / reverse-proxy path).
        var request = _httpContextAccessor.HttpContext?.Request;
        if (request is not null && request.Host.HasValue)
        {
            // Honour a reverse proxy's path prefix when it tells us (the web add-on also fixes links up in the browser).
            var forwardedPrefix = request.Headers["X-Forwarded-Prefix"].ToString().Trim().TrimEnd('/');
            if (forwardedPrefix.Length > 0 && !forwardedPrefix.StartsWith('/'))
            {
                forwardedPrefix = "/" + forwardedPrefix;
            }

            return request.Scheme + "://" + request.Host.Value + forwardedPrefix + request.PathBase.Value?.TrimEnd('/');
        }

        return _appHost.GetApiUrlForLocalAccess().TrimEnd('/');
    }
}

/// <summary>
/// "Rent this disc" link, shown while the disc is available.
/// </summary>
public class RentLinkProvider : RentLinkProviderBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RentLinkProvider"/> class.
    /// </summary>
    /// <param name="shelfManager">Shelf manager.</param>
    /// <param name="rentalManager">Rental manager.</param>
    /// <param name="httpContextAccessor">HTTP context accessor.</param>
    /// <param name="appHost">Server host.</param>
    public RentLinkProvider(DiscShelfManager shelfManager, RentalManager rentalManager, IHttpContextAccessor httpContextAccessor, IServerApplicationHost appHost)
        : base(shelfManager, rentalManager, httpContextAccessor, appHost)
    {
    }

    /// <inheritdoc />
    public override string Name => "Rent this disc";

    /// <inheritdoc />
    protected override bool ShowWhenOut => false;
}

/// <summary>
/// "Disc is rented out" link, shown while someone has the disc.
/// </summary>
public class RentedOutLinkProvider : RentLinkProviderBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RentedOutLinkProvider"/> class.
    /// </summary>
    /// <param name="shelfManager">Shelf manager.</param>
    /// <param name="rentalManager">Rental manager.</param>
    /// <param name="httpContextAccessor">HTTP context accessor.</param>
    /// <param name="appHost">Server host.</param>
    public RentedOutLinkProvider(DiscShelfManager shelfManager, RentalManager rentalManager, IHttpContextAccessor httpContextAccessor, IServerApplicationHost appHost)
        : base(shelfManager, rentalManager, httpContextAccessor, appHost)
    {
    }

    /// <inheritdoc />
    public override string Name => "Disc is rented out";

    /// <inheritdoc />
    protected override bool ShowWhenOut => true;
}

/// <summary>
/// "Watch digital copy" link for digital copies: goes straight to the streaming service.
/// </summary>
public class DigitalCopyLinkProvider : IExternalUrlProvider
{
    private readonly DiscShelfManager _shelfManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="DigitalCopyLinkProvider"/> class.
    /// </summary>
    /// <param name="shelfManager">Shelf manager.</param>
    public DigitalCopyLinkProvider(DiscShelfManager shelfManager)
    {
        _shelfManager = shelfManager;
    }

    /// <inheritdoc />
    public string Name => "Watch digital copy";

    /// <inheritdoc />
    public IEnumerable<string> GetExternalUrls(BaseItem item)
    {
        if (item is not Movie)
        {
            yield break;
        }

        var disc = _shelfManager.FindDisc(item);
        var digital = disc is null ? null : StreamingServices.For(disc);
        if (digital?.WatchUrl is not null)
        {
            yield return digital.WatchUrl;
        }
    }
}
