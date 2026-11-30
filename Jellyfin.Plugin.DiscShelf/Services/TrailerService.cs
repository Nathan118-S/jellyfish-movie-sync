using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DiscShelf.Models;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Works out which of a movie's YouTube trailers can actually play inside Jellyfin.
/// Many studio trailers are set to "don't allow embedding"; Jellyfin's own player only tries the first
/// trailer and shows "Playback Error" when it is one of those. YouTube's oEmbed endpoint answers 401/403
/// for videos that can't be embedded and 404 for removed/private ones, so those are skipped.
/// </summary>
public class TrailerService
{
    private static readonly TimeSpan _cacheFor = TimeSpan.FromDays(3);
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(6);

    private readonly ConcurrentDictionary<string, (bool? Ok, DateTime At)> _cache = new();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<TrailerService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="logger">Logger.</param>
    public TrailerService(IHttpClientFactory httpClientFactory, ILibraryManager libraryManager, ILogger<TrailerService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets an item's YouTube trailers, playable ones first, unplayable ones removed.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The trailers.</returns>
    public async Task<TrailerList> GetTrailersAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var enabled = Plugin.Instance?.Configuration.FixTrailers ?? true;
        var item = _libraryManager.GetItemById(itemId);
        if (!enabled || item is null)
        {
            return new TrailerList { Enabled = enabled };
        }

        var candidates = (item.RemoteTrailers ?? [])
            .Select(t => new TrailerInfo { Name = t.Name ?? string.Empty, Key = NfoWriter.YouTubeKey(t.Url) ?? string.Empty })
            .Where(t => t.Key.Length > 0)
            .GroupBy(t => t.Key)
            .Select(g => g.First())
            .Take(12)
            .ToList();

        await Task.WhenAll(candidates.Select(async t => t.Embeddable = await IsEmbeddableAsync(t.Key, cancellationToken).ConfigureAwait(false))).ConfigureAwait(false);

        var playable = candidates
            .Where(t => t.Embeddable != false)
            .OrderBy(t => t.Embeddable == true ? 0 : 1) // confirmed first; "couldn't check" after
            .ToList();
        foreach (var t in playable)
        {
            t.Url = "https://www.youtube.com/watch?v=" + t.Key;
            if (string.IsNullOrWhiteSpace(t.Name))
            {
                t.Name = "Trailer";
            }
        }

        return new TrailerList
        {
            Enabled = true,
            Title = item.Name ?? string.Empty,
            Trailers = playable,
            Blocked = candidates.Count - playable.Count,
        };
    }

    private async Task<bool?> IsEmbeddableAsync(string key, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < _cacheFor)
        {
            return hit.Ok;
        }

        bool? ok;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_timeout);
            var url = "https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + key);
            using var response = await _httpClientFactory.CreateClient(NamedClient.Default).GetAsync(url, cts.Token).ConfigureAwait(false);
            ok = response.StatusCode switch
            {
                HttpStatusCode.OK => true,
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.BadRequest => false,
                _ => null,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogDebug(ex, "Could not check trailer {Key} with YouTube", key);
            ok = null;
        }

        if (ok.HasValue)
        {
            _cache[key] = (ok, DateTime.UtcNow);
        }

        return ok;
    }
}
