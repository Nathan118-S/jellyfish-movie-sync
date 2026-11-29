namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// A Movies library the shelf can be attached to.
/// </summary>
public class LibraryChoice
{
    /// <summary>Gets or sets the library name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the shelf folder is already part of it.</summary>
    public bool ContainsShelf { get; set; }
}
