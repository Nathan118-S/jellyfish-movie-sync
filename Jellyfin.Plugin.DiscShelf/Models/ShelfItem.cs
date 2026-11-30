using System;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// A disc plus its matching Jellyfin library item (once the library has scanned it).
/// </summary>
public class ShelfItem
{
    /// <summary>Gets or sets the disc.</summary>
    public DiscEntry Disc { get; set; } = new();

    /// <summary>Gets or sets the Jellyfin item id, if the library has picked it up.</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets where to watch it, if it's a digital copy.</summary>
    public DigitalCopy? Digital { get; set; }

    /// <summary>Gets or sets the current rental, if the disc is out.</summary>
    public Rental? ActiveRental { get; set; }

    /// <summary>Gets or sets the trailers Jellyfin found for the item.</summary>
    public int TrailerCount { get; set; }
}
