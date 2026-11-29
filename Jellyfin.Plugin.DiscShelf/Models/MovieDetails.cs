namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Details looked up for a movie before it is added.
/// </summary>
public class MovieDetails
{
    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the TMDb id.</summary>
    public string? TmdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the runtime in minutes.</summary>
    public int? RuntimeMinutes { get; set; }

    /// <summary>Gets or sets the YouTube key of the best trailer.</summary>
    public string? TrailerYouTubeKey { get; set; }

    /// <summary>Gets or sets the poster URL.</summary>
    public string? PosterUrl { get; set; }
}
