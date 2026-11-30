namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// The rental terms shown to users.
/// </summary>
public class RentalTerms
{
    /// <summary>Gets or sets a value indicating whether rentals are on.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the rental length in days.</summary>
    public int Days { get; set; }

    /// <summary>Gets or sets the price (0 = free).</summary>
    public decimal Price { get; set; }

    /// <summary>Gets or sets the currency symbol.</summary>
    public string CurrencySymbol { get; set; } = "$";

    /// <summary>Gets or sets how many discs one person can have at once.</summary>
    public int MaxPerUser { get; set; }

    /// <summary>Gets or sets pickup/payment instructions from the owner.</summary>
    public string? Instructions { get; set; }
}
