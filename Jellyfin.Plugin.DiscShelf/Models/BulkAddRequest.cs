using System.Collections.Generic;

namespace Jellyfin.Plugin.DiscShelf.Models;

/// <summary>
/// Request body for adding many discs at once.
/// </summary>
public class BulkAddRequest
{
    /// <summary>Gets or sets the lines, one movie per line, e.g. "The Matrix (1999)" or "The Matrix, 1999".</summary>
    public IReadOnlyList<string> Lines { get; set; } = [];

    /// <summary>Gets or sets the format applied to all discs.</summary>
    public string? Format { get; set; }

    /// <summary>Gets or sets the location applied to all discs.</summary>
    public string? Location { get; set; }
}
