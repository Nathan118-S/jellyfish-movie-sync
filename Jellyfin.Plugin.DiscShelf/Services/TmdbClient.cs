using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DiscShelf.Models;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Minimal TMDb client used when the user supplies their own API key.
/// It is only used to learn the exact runtime and trailer up-front; Jellyfin's
/// own TMDb provider still does the full metadata/artwork fetch during the scan.
/// </summary>
public class TmdbClient
{
    private const string BaseUrl = "https://api.themoviedb.org/3/";
    private const string ImageBaseUrl = "https://image.tmdb.org/t/p/w342";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<TmdbClient> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="logger">Logger.</param>
    public TmdbClient(IHttpClientFactory httpClientFactory, ILogger<TmdbClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Gets a value indicating whether an API key is configured.
    /// </summary>
    public static bool IsConfigured => !string.IsNullOrWhiteSpace(Plugin.Instance?.Configuration.TmdbApiKey);

    private static string Language
    {
        get
        {
            var lang = Plugin.Instance?.Configuration.MetadataLanguage;
            return string.IsNullOrWhiteSpace(lang) ? "en-US" : lang.Trim();
        }
    }

    /// <summary>
    /// Searches TMDb for movies.
    /// </summary>
    /// <param name="query">Title.</param>
    /// <param name="year">Optional year.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Search hits.</returns>
    public async Task<IReadOnlyList<MovieSearchResult>> SearchAsync(string query, int? year, CancellationToken cancellationToken)
    {
        var url = "search/movie?include_adult=false&query=" + Uri.EscapeDataString(query)
            + "&language=" + Uri.EscapeDataString(Language);
        if (year.HasValue)
        {
            url += "&year=" + year.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var doc = await GetAsync(url, cancellationToken).ConfigureAwait(false);
        var results = new List<MovieSearchResult>();
        if (doc is null || !doc.RootElement.TryGetProperty("results", out var items))
        {
            return results;
        }

        foreach (var item in items.EnumerateArray())
        {
            results.Add(new MovieSearchResult
            {
                TmdbId = GetInt(item, "id")?.ToString(CultureInfo.InvariantCulture),
                Title = GetString(item, "title") ?? GetString(item, "original_title") ?? string.Empty,
                Year = ParseYear(GetString(item, "release_date")),
                Overview = GetString(item, "overview"),
                PosterUrl = PosterUrl(GetString(item, "poster_path")),
            });
        }

        return results;
    }

    /// <summary>
    /// Gets details (runtime, IMDb id, trailer) for a TMDb movie.
    /// </summary>
    /// <param name="tmdbId">TMDb id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The details, or null if not found.</returns>
    public async Task<MovieDetails?> GetDetailsAsync(string tmdbId, CancellationToken cancellationToken)
    {
        var lang = Language;
        var videoLangs = lang.Split('-')[0] + ",en,null";
        var url = "movie/" + Uri.EscapeDataString(tmdbId)
            + "?append_to_response=videos&language=" + Uri.EscapeDataString(lang)
            + "&include_video_language=" + Uri.EscapeDataString(videoLangs);

        using var doc = await GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return null;
        }

        var root = doc.RootElement;
        var details = new MovieDetails
        {
            TmdbId = tmdbId,
            Title = GetString(root, "title") ?? GetString(root, "original_title") ?? string.Empty,
            Year = ParseYear(GetString(root, "release_date")),
            ImdbId = GetString(root, "imdb_id"),
            RuntimeMinutes = GetInt(root, "runtime") is int r && r > 0 ? r : null,
            PosterUrl = PosterUrl(GetString(root, "poster_path")),
        };

        if (root.TryGetProperty("videos", out var videos) && videos.TryGetProperty("results", out var list))
        {
            details.TrailerYouTubeKey = list.EnumerateArray()
                .Where(v => string.Equals(GetString(v, "site"), "YouTube", StringComparison.OrdinalIgnoreCase))
                .Select(v => new
                {
                    Key = GetString(v, "key"),
                    Type = GetString(v, "type"),
                    Official = v.TryGetProperty("official", out var o) && o.ValueKind == JsonValueKind.True,
                    Lang = GetString(v, "iso_639_1"),
                })
                .Where(v => !string.IsNullOrEmpty(v.Key) && (v.Type == "Trailer" || v.Type == "Teaser"))
                .OrderByDescending(v => v.Type == "Trailer")
                .ThenByDescending(v => string.Equals(v.Lang, lang.Split('-')[0], StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(v => v.Official)
                .Select(v => v.Key)
                .FirstOrDefault();
        }

        return details;
    }

    private static string? PosterUrl(string? path) => string.IsNullOrEmpty(path) ? null : ImageBaseUrl + path;

    private static int? ParseYear(string? date)
        => date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : null;

    private static string? GetString(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? GetInt(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private async Task<JsonDocument?> GetAsync(string relativeUrl, CancellationToken cancellationToken)
    {
        var key = Plugin.Instance?.Configuration.TmdbApiKey?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        // v4 "API Read Access Tokens" are JWTs and go in the Authorization header; v3 keys go in the query string.
        var isBearer = key.Length > 40 && key.Contains('.', StringComparison.Ordinal);
        var url = BaseUrl + relativeUrl;
        if (!isBearer)
        {
            url += "&api_key=" + Uri.EscapeDataString(key);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (isBearer)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("TMDb request {Path} failed with {Status}", relativeUrl.Split('?')[0], (int)response.StatusCode);
            return null;
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}
