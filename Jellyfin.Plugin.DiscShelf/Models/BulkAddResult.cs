using System.Collections.Generic;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Result of a bulk add.
/// </summary>
public class BulkAddResult
{
    /// <summary>Gets the discs that were added.</summary>
    public List<DiscEntry> Added { get; } = [];

    /// <summary>Gets the lines that could not be added, with the reason.</summary>
    public List<string> Failed { get; } = [];
}
