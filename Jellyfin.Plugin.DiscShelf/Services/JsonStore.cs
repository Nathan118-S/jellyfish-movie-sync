using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// A small thread-safe list of records persisted as JSON in the plugin's data folder.
/// </summary>
/// <typeparam name="T">Record type.</typeparam>
public abstract class JsonStore<T> : IDisposable
    where T : class
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ILogger _logger;
    private List<T>? _entries;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonStore{T}"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    protected JsonStore(ILogger logger)
    {
        _logger = logger;
    }

    /// <summary>Gets the file name inside the plugin data folder.</summary>
    protected abstract string FileName { get; }

    private string FilePath
    {
        get
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Disc Shelf plugin is not loaded.");
            return Path.Combine(plugin.DataFolderPath, FileName);
        }
    }

    /// <summary>
    /// Gets a snapshot of all records.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The records.</returns>
    public async Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Order(await LoadAsync(cancellationToken).ConfigureAwait(false)).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets a snapshot synchronously (for hot paths such as building movie-page links).
    /// </summary>
    /// <returns>The records.</returns>
    public IReadOnlyList<T> Snapshot()
    {
        var cached = _entries;
        if (cached is not null)
        {
            return cached;
        }

        _lock.Wait();
        try
        {
            return LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Gets one record.
    /// </summary>
    /// <param name="id">Record id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The record, or null.</returns>
    public async Task<T?> GetAsync(Guid id, CancellationToken cancellationToken)
        => (await GetAllAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(e => GetId(e) == id);

    /// <summary>
    /// Adds or replaces a record.
    /// </summary>
    /// <param name="entry">The record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public Task UpsertAsync(T entry, CancellationToken cancellationToken)
        => MutateAsync(
            list =>
            {
                list.RemoveAll(e => GetId(e) == GetId(entry));
                list.Add(entry);
                return true;
            },
            cancellationToken);

    /// <summary>
    /// Removes a record.
    /// </summary>
    /// <param name="id">Record id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if removed.</returns>
    public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken)
        => MutateAsync(list => list.RemoveAll(e => GetId(e) == id) > 0, cancellationToken);

    /// <summary>
    /// Runs a check-and-change against the list atomically and saves it.
    /// Throwing from <paramref name="mutate"/> leaves the stored list unchanged.
    /// </summary>
    /// <typeparam name="TResult">Result type.</typeparam>
    /// <param name="mutate">The change; it gets a working copy of the list.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The change's result.</returns>
    public async Task<TResult> MutateAsync<TResult>(Func<List<T>, TResult> mutate, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var working = new List<T>(await LoadAsync(cancellationToken).ConfigureAwait(false));
            var result = mutate(working);
            await SaveAsync(working, cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Disposes resources.
    /// </summary>
    /// <param name="disposing">Whether called from Dispose.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _lock.Dispose();
        }

        _disposed = true;
    }

    /// <summary>Gets a record's id.</summary>
    /// <param name="entry">The record.</param>
    /// <returns>The id.</returns>
    protected abstract Guid GetId(T entry);

    /// <summary>Orders records for listing.</summary>
    /// <param name="entries">The records.</param>
    /// <returns>The ordered records.</returns>
    protected virtual IEnumerable<T> Order(IEnumerable<T> entries) => entries;

    private async Task<List<T>> LoadAsync(CancellationToken cancellationToken)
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
                _entries = await JsonSerializer.DeserializeAsync<List<T>>(stream, _jsonOptions, cancellationToken).ConfigureAwait(false) ?? [];
            }
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Disc Shelf data file {Path} is corrupt; starting empty (a copy was kept)", path);
            File.Copy(path, path + ".corrupt-" + DateTime.UtcNow.Ticks, true);
            _entries = [];
        }

        return _entries;
    }

    private async Task SaveAsync(List<T> entries, CancellationToken cancellationToken)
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
