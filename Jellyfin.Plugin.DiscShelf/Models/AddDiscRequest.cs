namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Request body for adding or updating a disc.
/// </summary>
public class AddDiscRequest
{
    /// <summary>Gets or sets the movie title.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the release year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the TMDb id (from a search result).</summary>
    public string? TmdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the disc format.</summary>
    public string? Format { get; set; }

    /// <summary>Gets or sets the physical location of the disc.</summary>
    public string? Location { get; set; }

    /// <summary>Gets or sets the streaming service key for a digital copy.</summary>
    public string? StreamingService { get; set; }

    /// <summary>Gets or sets a direct link to the movie on that service. Empty string clears it.</summary>
    public string? StreamingUrl { get; set; }

    /// <summary>Gets or sets the service name when StreamingService is "other".</summary>
    public string? StreamingName { get; set; }

    /// <summary>Gets or sets the UPC / barcode.</summary>
    public string? Upc { get; set; }

    /// <summary>Gets or sets a runtime override in minutes.</summary>
    public int? RuntimeMinutes { get; set; }

    /// <summary>Gets or sets a trailer link (any YouTube URL) to use instead of the one TMDb suggests. Empty string clears it.</summary>
    public string? TrailerUrl { get; set; }

    /// <summary>Gets or sets the poster URL (from a search result).</summary>
    public string? PosterUrl { get; set; }
}
