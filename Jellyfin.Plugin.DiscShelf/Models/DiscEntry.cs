using System;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// A physical disc on the shelf.
/// </summary>
public class DiscEntry
{
    /// <summary>Gets or sets the entry id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the movie title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the release year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the TMDb id.</summary>
    public string? TmdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the disc format (DVD, Blu-ray, 4K UHD, VHS, ...).</summary>
    public string Format { get; set; } = "DVD";

    /// <summary>Gets or sets where the disc physically lives (shelf, binder page, ...).</summary>
    public string? Location { get; set; }

    /// <summary>Gets or sets the streaming service key for a digital copy (see StreamingServices).</summary>
    public string? StreamingService { get; set; }

    /// <summary>Gets or sets a direct link to the movie on that service (optional).</summary>
    public string? StreamingUrl { get; set; }

    /// <summary>Gets or sets the service name when StreamingService is "other".</summary>
    public string? StreamingName { get; set; }

    /// <summary>Gets or sets the barcode / UPC printed on the case.</summary>
    public string? Upc { get; set; }

    /// <summary>Gets or sets the runtime in minutes.</summary>
    public int RuntimeMinutes { get; set; }

    /// <summary>Gets or sets the trailer URL (YouTube watch URL).</summary>
    public string? TrailerUrl { get; set; }

    /// <summary>Gets or sets the poster URL shown in the shelf manager.</summary>
    public string? PosterUrl { get; set; }

    /// <summary>Gets or sets the folder (relative to the shelf root) holding this entry.</summary>
    public string FolderName { get; set; } = string.Empty;

    /// <summary>Gets or sets when the disc was added.</summary>
    public DateTime DateAdded { get; set; } = DateTime.UtcNow;
}
