using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.DiscShelf.Models;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Where a digital copy can be watched. Without a direct link, the button opens the service's search for the title.
/// </summary>
/// <param name="Key">Stable key stored on the disc.</param>
/// <param name="Name">Display name.</param>
/// <param name="SearchUrl">Search URL with {q} for the escaped title, the service's home page, or null when only a custom link works.</param>
public sealed record StreamingService(string Key, string Name, string? SearchUrl);

/// <summary>
/// The supported streaming services and helpers for digital copies.
/// </summary>
public static class StreamingServices
{
    /// <summary>The key used when the owner pastes their own link.</summary>
    public const string Other = "other";

    /// <summary>Gets the services offered in the UI.</summary>
    public static IReadOnlyList<StreamingService> All { get; } =
    [
        // Search links only where the address is well established; the others open the service's home page
        // (the owner can paste a direct link to the movie for any of them).
        new("moviesanywhere", "Movies Anywhere", "https://moviesanywhere.com/"),
        new("apple", "Apple TV", "https://tv.apple.com/search?term={q}"),
        new("prime", "Prime Video", "https://www.amazon.com/s?k={q}&i=instant-video"),
        new("fandango", "Fandango at Home", "https://athome.fandango.com/"),
        new("youtube", "YouTube", "https://www.youtube.com/results?search_query={q}"),
        new("google", "Google Play", "https://play.google.com/store/search?q={q}&c=movies"),
        new("netflix", "Netflix", "https://www.netflix.com/search?q={q}"),
        new("disney", "Disney+", "https://www.disneyplus.com/"),
        new("max", "HBO Max", "https://www.max.com/"),
        new("hulu", "Hulu", "https://www.hulu.com/"),
        new(Other, "Other (paste a link)", null),
    ];

    /// <summary>
    /// Gets a value indicating whether a format means a digital copy rather than a physical disc.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>True for digital copies.</returns>
    public static bool IsDigital(string? format)
        => format is not null && format.Trim().StartsWith("Digital", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Finds a service by key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns>The service, or null.</returns>
    public static StreamingService? Find(string? key)
        => All.FirstOrDefault(s => string.Equals(s.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Works out where a digital copy is watched.
    /// </summary>
    /// <param name="disc">The disc.</param>
    /// <returns>The watch info, or null if the disc isn't digital.</returns>
    public static DigitalCopy? For(DiscEntry disc)
    {
        if (!IsDigital(disc.Format))
        {
            return null;
        }

        var service = Find(disc.StreamingService) ?? Find(Plugin.Instance?.Configuration.DefaultStreamingService) ?? All[0];
        var url = disc.StreamingUrl;
        if (string.IsNullOrWhiteSpace(url) && service.SearchUrl is not null)
        {
            var q = disc.Year.HasValue && service.Key is "prime" or "youtube" or "google"
                ? string.Create(CultureInfo.InvariantCulture, $"{disc.Title} {disc.Year.Value}")
                : disc.Title;

            url = service.SearchUrl.Replace("{q}", Uri.EscapeDataString(q), StringComparison.Ordinal);
        }

        return new DigitalCopy
        {
            ServiceKey = service.Key,
            ServiceName = service.Key == Other ? (string.IsNullOrWhiteSpace(disc.StreamingName) ? "the streaming service" : disc.StreamingName.Trim()) : service.Name,
            WatchUrl = string.IsNullOrWhiteSpace(url) ? null : url,
        };
    }

    /// <summary>
    /// Checks a link the owner pasted.
    /// </summary>
    /// <param name="url">The link.</param>
    /// <returns>The normalized link, or null if blank.</returns>
    public static string? NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("The streaming link must start with https://");
        }

        return uri.ToString();
    }
}
