using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DiscShelf.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Persists the list of discs as JSON in the plugin's data folder.
/// </summary>
public sealed class ShelfStore : IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ILogger<ShelfStore> _logger;
    private List<DiscEntry>? _entries;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShelfStore"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public ShelfStore(ILogger<ShelfStore> logger)
    {
        _logger = logger;
    }

    private static string FilePath
    {
        get
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Disc Shelf plugin is not loaded.");
            return Path.Combine(plugin.DataFolderPath, "shelf.json");
        }
    }

    /// <summary>
    /// Gets a snapshot of all entries.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All entries, newest first.</returns>
    public async Task<IReadOnlyList<DiscEntry>> GetAllAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (await LoadAsync(cancellationToken).ConfigureAwait(false))
                .OrderByDescending(e => e.DateAdded)
                .ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets a single entry.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entry, or null.</returns>
    public async Task<DiscEntry?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return (await LoadAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(e => e.Id == id);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Adds or replaces an entry.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task UpsertAsync(DiscEntry entry, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await LoadAsync(cancellationToken).ConfigureAwait(false);
            entries.RemoveAll(e => e.Id == entry.Id);
            entries.Add(entry);
            await SaveAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Removes an entry.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if removed.</returns>
    public async Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await LoadAsync(cancellationToken).ConfigureAwait(false);
            var removed = entries.RemoveAll(e => e.Id == id) > 0;
            if (removed)
            {
                await SaveAsync(entries, cancellationToken).ConfigureAwait(false);
            }

            return removed;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _lock.Dispose();

    private async Task<List<DiscEntry>> LoadAsync(CancellationToken cancellationToken)
    {
        if (_entries is not null)
        {
            return _entries;
        }

        var path = FilePath;
        if (!File.Exists(path))
        {
            _entries = [];
            return _entries;
        }

        try
        {
            var stream = File.OpenRead(path);
            await using (stream.ConfigureAwait(false))
            {
                _entries = await JsonSerializer.DeserializeAsync<List<DiscEntry>>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false) ?? [];
            }
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Disc Shelf database {Path} is corrupt; starting with an empty shelf", path);
            File.Copy(path, path + ".corrupt-" + DateTime.UtcNow.Ticks, true);
            _entries = [];
        }

        return _entries;
    }

    private async Task SaveAsync(List<DiscEntry> entries, CancellationToken cancellationToken)
    {
        var path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        var stream = File.Create(tmp);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, entries, _jsonOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(tmp, path, true);
        _entries = entries;
    }
}
