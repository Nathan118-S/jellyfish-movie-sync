using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.DiscShelf.Configuration;
using Jellyfin.Plugin.DiscShelf.Models;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Activity;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Lets Jellyfin users rent (borrow) discs. Renting is instant - no owner approval - and the disc is
/// unavailable to others until the renter or the owner marks it returned. Each rental and return is
/// written to Jellyfin's activity log so the owner can see who has what.
/// </summary>
public class RentalManager
{
    private const string ActivityType = "DiscShelfRental";

    private readonly RentalStore _rentals;
    private readonly ShelfStore _shelf;
    private readonly DiscShelfManager _shelfManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IActivityManager _activityManager;
    private readonly ILogger<RentalManager> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RentalManager"/> class.
    /// </summary>
    /// <param name="rentals">Rental store.</param>
    /// <param name="shelf">Shelf store.</param>
    /// <param name="shelfManager">Shelf manager.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="activityManager">Activity log.</param>
    /// <param name="logger">Logger.</param>
    public RentalManager(
        RentalStore rentals,
        ShelfStore shelf,
        DiscShelfManager shelfManager,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IActivityManager activityManager,
        ILogger<RentalManager> logger)
    {
        _rentals = rentals;
        _shelf = shelf;
        _shelfManager = shelfManager;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _activityManager = activityManager;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>
    /// Gets the current terms.
    /// </summary>
    /// <returns>The terms.</returns>
    public static RentalTerms Terms()
    {
        var c = Config;
        return new RentalTerms
        {
            Enabled = c.EnableRentals,
            Days = Math.Max(1, c.RentalDays),
            Price = Math.Max(0, c.RentalPrice),
            CurrencySymbol = string.IsNullOrWhiteSpace(c.CurrencySymbol) ? "$" : c.CurrencySymbol.Trim(),
            MaxPerUser = Math.Max(1, c.MaxRentalsPerUser),
            Instructions = string.IsNullOrWhiteSpace(c.RentalInstructions) ? null : c.RentalInstructions.Trim(),
        };
    }

    /// <summary>
    /// Gets the active rental for a disc (synchronous; for building movie-page links).
    /// </summary>
    /// <param name="discId">Disc id.</param>
    /// <returns>The rental, or null if available.</returns>
    public Rental? ActiveRentalFor(Guid discId) => _rentals.Snapshot().FirstOrDefault(r => r.DiscId == discId && r.IsActive);

    /// <summary>
    /// Builds the rental page for a user.
    /// </summary>
    /// <param name="userId">The viewer.</param>
    /// <param name="itemId">The movie the page was opened from, if any.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Page data.</returns>
    public async Task<RentalPageData> GetPageAsync(Guid userId, Guid? itemId, CancellationToken cancellationToken)
    {
        var rentals = await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var discs = await _shelf.GetAllAsync(cancellationToken).ConfigureAwait(false);

        var catalog = discs
            .OrderBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(d => ToRentable(d, rentals, userId))
            .ToList();

        RentableDisc? disc = null;
        if (itemId.HasValue)
        {
            var match = _shelfManager.FindDisc(_libraryManager.GetItemById(itemId.Value));
            disc = match is null ? null : catalog.FirstOrDefault(c => c.DiscId == match.Id);
        }

        return new RentalPageData
        {
            Terms = Terms(),
            Disc = disc,
            Catalog = catalog,
            MyRentals = rentals.Where(r => r.UserId == userId).OrderByDescending(r => r.IsActive).ThenByDescending(r => r.RentedAt).Take(20).ToList(),
            UserName = _userManager.GetUserById(userId)?.Username ?? string.Empty,
        };
    }

    /// <summary>
    /// Decides whether pressing Play on an item should show the rent pop-up.
    /// </summary>
    /// <param name="userId">The viewer.</param>
    /// <param name="itemId">The item being played.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The check.</returns>
    public async Task<PlayCheck> GetPlayCheckAsync(Guid userId, Guid itemId, CancellationToken cancellationToken)
    {
        var terms = Terms();
        if (!Config.RentOnPlay)
        {
            return new PlayCheck();
        }

        var disc = _shelfManager.FindDisc(_libraryManager.GetItemById(itemId));
        if (disc is null || (!terms.Enabled && !StreamingServices.IsDigital(disc.Format)))
        {
            return new PlayCheck();
        }

        var rentals = await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return new PlayCheck { Intercept = true, Terms = terms, Disc = ToRentable(disc, rentals, userId) };
    }

    /// <summary>
    /// Rents a disc to a user, immediately.
    /// </summary>
    /// <param name="userId">The renter.</param>
    /// <param name="request">Which disc, plus an optional note.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rental.</returns>
    public async Task<Rental> RentAsync(Guid userId, RentalActionRequest request, CancellationToken cancellationToken)
    {
        var terms = Terms();
        if (!terms.Enabled)
        {
            throw new InvalidOperationException("Renting is turned off on this server.");
        }

        var disc = request.DiscId.HasValue
            ? await _shelf.GetAsync(request.DiscId.Value, cancellationToken).ConfigureAwait(false)
            : request.ItemId.HasValue ? _shelfManager.FindDisc(_libraryManager.GetItemById(request.ItemId.Value)) : null;
        if (disc is null)
        {
            throw new ArgumentException("That movie isn't on the disc shelf.");
        }

        var digital = StreamingServices.For(disc);
        if (digital is not null)
        {
            throw new InvalidOperationException($"This is a digital copy, so there's nothing to rent. Watch it on {digital.ServiceName}.");
        }

        var user = _userManager.GetUserById(userId) ?? throw new ArgumentException("Unknown user.");
        var now = DateTime.UtcNow;
        var rental = new Rental
        {
            DiscId = disc.Id,
            DiscTitle = disc.Year.HasValue ? string.Create(CultureInfo.InvariantCulture, $"{disc.Title} ({disc.Year.Value})") : disc.Title,
            DiscFormat = disc.Format,
            UserId = userId,
            UserName = user.Username,
            Status = RentalStatus.Out,
            Days = terms.Days,
            Price = terms.Price,
            Paid = terms.Price == 0,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()[..Math.Min(500, request.Note.Trim().Length)],
            RentedAt = now,
            DueAt = now.AddDays(terms.Days),
        };

        // Check availability and the per-person limit atomically so two people can't rent the same disc.
        await _rentals.MutateAsync(
            list =>
            {
                var current = list.FirstOrDefault(r => r.DiscId == disc.Id && r.IsActive);
                if (current is not null)
                {
                    throw new InvalidOperationException(current.UserId == userId
                        ? "You already have this disc."
                        : $"Someone else has this disc right now. It's due back {current.DueAt.ToString("MMM d", CultureInfo.InvariantCulture)}.");
                }

                if (list.Count(r => r.UserId == userId && r.IsActive) >= terms.MaxPerUser)
                {
                    throw new InvalidOperationException($"You can have {terms.MaxPerUser} disc(s) at a time. Return one first.");
                }

                list.Add(rental);
                return true;
            },
            cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("{User} rented {Title} until {Due}", rental.UserName, rental.DiscTitle, rental.DueAt);
        await LogAsync(
            rental,
            $"{rental.UserName} rented {rental.DiscTitle} ({rental.DiscFormat})",
            $"Due back {rental.DueAt:MMM d}" + (rental.Price > 0 ? $" · {terms.CurrencySymbol}{rental.Price:0.00} to collect" : string.Empty) + (rental.Note is null ? string.Empty : $" · \"{rental.Note}\""),
            disc).ConfigureAwait(false);
        return rental;
    }

    /// <summary>
    /// Marks a rental returned.
    /// </summary>
    /// <param name="rentalId">Rental id.</param>
    /// <param name="userId">Who is doing it.</param>
    /// <param name="isOwner">Whether the caller is an administrator.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rental.</returns>
    public async Task<Rental> ReturnAsync(Guid rentalId, Guid userId, bool isOwner, CancellationToken cancellationToken)
    {
        var rental = await _rentals.MutateAsync(
            list =>
            {
                var r = list.FirstOrDefault(x => x.Id == rentalId) ?? throw new ArgumentException("Rental not found.");
                if (!isOwner && r.UserId != userId)
                {
                    throw new UnauthorizedAccessException("That isn't your rental.");
                }

                if (r.Status != RentalStatus.Out)
                {
                    throw new InvalidOperationException("That disc has already been returned.");
                }

                r.Status = RentalStatus.Returned;
                r.ReturnedAt = DateTime.UtcNow;
                r.ReturnedBy = isOwner && r.UserId != userId ? "owner" : "renter";
                return r;
            },
            cancellationToken).ConfigureAwait(false);

        var who = rental.ReturnedBy == "owner" ? "Marked returned" : $"{rental.UserName} returned";
        await LogAsync(rental, $"{who} {rental.DiscTitle}", rental.IsOverdue ? "Returned late" : null, null).ConfigureAwait(false);
        return rental;
    }

    /// <summary>
    /// Sets the paid flag (owner only).
    /// </summary>
    /// <param name="rentalId">Rental id.</param>
    /// <param name="paid">Paid.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rental.</returns>
    public Task<Rental> SetPaidAsync(Guid rentalId, bool paid, CancellationToken cancellationToken)
        => _rentals.MutateAsync(
            list =>
            {
                var r = list.FirstOrDefault(x => x.Id == rentalId) ?? throw new ArgumentException("Rental not found.");
                r.Paid = paid;
                return r;
            },
            cancellationToken);

    /// <summary>
    /// Lists rentals for the owner.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All rentals, out ones first.</returns>
    public async Task<IReadOnlyList<Rental>> GetAllAsync(CancellationToken cancellationToken)
        => (await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false))
            .OrderByDescending(r => r.IsActive)
            .ThenBy(r => r.IsActive ? r.DueAt : DateTime.MaxValue)
            .ThenByDescending(r => r.ReturnedAt ?? r.RentedAt)
            .ToList();

    private RentableDisc ToRentable(DiscEntry d, IReadOnlyList<Rental> rentals, Guid userId)
    {
        var active = rentals.FirstOrDefault(r => r.DiscId == d.Id && r.IsActive);
        return new RentableDisc
        {
            DiscId = d.Id,
            ItemId = _shelfManager.FindItem(d)?.Id,
            Title = d.Title,
            Year = d.Year,
            Format = d.Format,
            RuntimeMinutes = d.RuntimeMinutes,
            Availability = active is null ? "Available" : "Out",
            DueAt = active?.DueAt,
            MyRental = active?.UserId == userId ? active : null,
            Digital = StreamingServices.For(d),
        };
    }

    private async Task LogAsync(Rental rental, string name, string? overview, DiscEntry? disc)
    {
        try
        {
            var item = disc is null ? null : _shelfManager.FindItem(disc);
            await _activityManager.CreateAsync(new ActivityLog(name, ActivityType, rental.UserId)
            {
                ShortOverview = overview,
                Overview = overview,
                ItemId = item?.Id.ToString("N", CultureInfo.InvariantCulture),
            }).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The activity log is best-effort; never fail a rental because of it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _logger.LogWarning(ex, "Could not write the rental to the activity log");
        }
    }
}
