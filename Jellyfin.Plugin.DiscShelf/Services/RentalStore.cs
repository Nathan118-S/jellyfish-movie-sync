using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.DiscShelf.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Rentals and their history (rentals.json).
/// </summary>
public sealed class RentalStore : JsonStore<Rental>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RentalStore"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public RentalStore(ILogger<RentalStore> logger)
        : base(logger)
    {
    }

    /// <inheritdoc />
    protected override string FileName => "rentals.json";

    /// <inheritdoc />
    protected override Guid GetId(Rental entry) => entry.Id;

    /// <inheritdoc />
    protected override IEnumerable<Rental> Order(IEnumerable<Rental> entries) => entries.OrderByDescending(e => e.RentedAt);
}
