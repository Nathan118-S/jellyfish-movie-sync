namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// What the web app's Play hook needs to know about an item.
/// </summary>
public class PlayCheck
{
    /// <summary>Gets or sets a value indicating whether to show the rent pop-up instead of playing.</summary>
    public bool Intercept { get; set; }

    /// <summary>Gets or sets the rental terms.</summary>
    public RentalTerms? Terms { get; set; }

    /// <summary>Gets or sets the disc, with its availability for this user.</summary>
    public RentableDisc? Disc { get; set; }
}
