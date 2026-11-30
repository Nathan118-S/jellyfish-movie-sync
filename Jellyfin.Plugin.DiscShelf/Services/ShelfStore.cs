using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.DiscShelf.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// The discs on the shelf (shelf.json).
/// </summary>
public sealed class ShelfStore : JsonStore<DiscEntry>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShelfStore"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public ShelfStore(ILogger<ShelfStore> logger)
        : base(logger)
    {
    }

    /// <inheritdoc />
    protected override string FileName => "shelf.json";

    /// <inheritdoc />
    protected override Guid GetId(DiscEntry entry) => entry.Id;

    /// <inheritdoc />
    protected override IEnumerable<DiscEntry> Order(IEnumerable<DiscEntry> entries) => entries.OrderByDescending(e => e.DateAdded);
}
