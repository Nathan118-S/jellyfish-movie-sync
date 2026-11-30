namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Where a digital copy is watched instead of being rented.
/// </summary>
public class DigitalCopy
{
    /// <summary>Gets or sets the service key.</summary>
    public string ServiceKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the service name shown on the button.</summary>
    public string ServiceName { get; set; } = string.Empty;

    /// <summary>Gets or sets the link the button opens.</summary>
    public string? WatchUrl { get; set; }
}
