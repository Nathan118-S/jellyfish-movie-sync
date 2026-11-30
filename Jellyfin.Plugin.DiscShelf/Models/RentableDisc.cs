using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// A disc as seen by someone who might rent it.
/// </summary>
public class RentableDisc
{
    /// <summary>Gets or sets the disc id.</summary>
    public Guid DiscId { get; set; }

    /// <summary>Gets or sets the Jellyfin item id.</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the format.</summary>
    public string Format { get; set; } = string.Empty;

    /// <summary>Gets or sets the runtime in minutes.</summary>
    public int RuntimeMinutes { get; set; }

    /// <summary>Gets or sets "Available" or "Out".</summary>
    public string Availability { get; set; } = "Available";

    /// <summary>Gets or sets when it's due back, if out.</summary>
    public DateTime? DueAt { get; set; }

    /// <summary>Gets or sets where to watch it, if it's a digital copy (these aren't rented).</summary>
    public DigitalCopy? Digital { get; set; }

    /// <summary>Gets or sets the viewer's own active rental of this disc, if any.</summary>
    public Rental? MyRental { get; set; }
}

/// <summary>
/// Everything the rental page needs.
/// </summary>
public class RentalPageData
{
    /// <summary>Gets or sets the terms.</summary>
    public RentalTerms Terms { get; set; } = new();

    /// <summary>Gets or sets the disc the page was opened for, if any.</summary>
    public RentableDisc? Disc { get; set; }

    /// <summary>Gets or sets the whole shelf.</summary>
    public IReadOnlyList<RentableDisc> Catalog { get; set; } = [];

    /// <summary>Gets or sets the viewer's rentals (active first).</summary>
    public IReadOnlyList<Rental> MyRentals { get; set; } = [];

    /// <summary>Gets or sets the viewer's name.</summary>
    public string UserName { get; set; } = string.Empty;
}
