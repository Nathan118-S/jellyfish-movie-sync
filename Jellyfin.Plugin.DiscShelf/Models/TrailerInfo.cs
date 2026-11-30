using System.Collections.Generic;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// A YouTube trailer the web app can play.
/// </summary>
public class TrailerInfo
{
    /// <summary>Gets or sets the trailer name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the YouTube video key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the YouTube watch URL.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Gets or sets whether YouTube allows embedding (null = couldn't check).</summary>
    public bool? Embeddable { get; set; }
}

/// <summary>
/// The trailers for an item, in the order they should be tried.
/// </summary>
public class TrailerList
{
    /// <summary>Gets or sets a value indicating whether Disc Shelf's trailer player is turned on.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the movie title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the playable trailers, best first.</summary>
    public IReadOnlyList<TrailerInfo> Trailers { get; set; } = [];

    /// <summary>Gets or sets how many trailers were left out because YouTube won't let them play outside youtube.com.</summary>
    public int Blocked { get; set; }
}
