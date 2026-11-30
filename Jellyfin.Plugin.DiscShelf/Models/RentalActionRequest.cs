using System;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Body for rental actions.
/// </summary>
public class RentalActionRequest
{
    /// <summary>Gets or sets the Jellyfin item to rent (for new requests).</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets the shelf disc to rent (alternative to ItemId).</summary>
    public Guid? DiscId { get; set; }

    /// <summary>Gets or sets the renter's note.</summary>
    public string? Note { get; set; }

    /// <summary>Gets or sets the paid flag.</summary>
    public bool? Paid { get; set; }
}
