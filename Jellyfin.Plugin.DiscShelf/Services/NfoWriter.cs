using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Xml;
using Jellyfin.Plugin.DiscShelf.Models;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Writes a Kodi-style movie.nfo that pins the exact TMDb/IMDb match and the trailer.
/// Everything else (plot, cast, artwork, ratings...) is left for Jellyfin's metadata providers.
/// </summary>
public static partial class NfoWriter
{
    /// <summary>
    /// Writes the nfo.
    /// </summary>
    /// <param name="path">Destination path.</param>
    /// <param name="disc">The disc.</param>
    /// <param name="addTags">Whether to add the "Physical Media" / format tags.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public static async Task WriteAsync(string path, DiscEntry disc, bool addTags, CancellationToken cancellationToken)
    {
        var settings = new XmlWriterSettings
        {
            Async = true,
            Indent = true,
            Encoding = new UTF8Encoding(false),
        };

        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true);
        await using (stream.ConfigureAwait(false))
        {
            var writer = XmlWriter.Create(stream, settings);
            await using (writer.ConfigureAwait(false))
            {
                await writer.WriteStartDocumentAsync(true).ConfigureAwait(false);
                await writer.WriteStartElementAsync(null, "movie", null).ConfigureAwait(false);

                await Element(writer, "title", disc.Title).ConfigureAwait(false);
                if (disc.Year.HasValue)
                {
                    await Element(writer, "year", disc.Year.Value.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
                }

                if (!string.IsNullOrEmpty(disc.TmdbId))
                {
                    await UniqueId(writer, "tmdb", disc.TmdbId, true).ConfigureAwait(false);
                    await Element(writer, "tmdbid", disc.TmdbId).ConfigureAwait(false);
                }

                if (!string.IsNullOrEmpty(disc.ImdbId))
                {
                    await UniqueId(writer, "imdb", disc.ImdbId, string.IsNullOrEmpty(disc.TmdbId)).ConfigureAwait(false);
                    await Element(writer, "imdbid", disc.ImdbId).ConfigureAwait(false);
                }

                var youTubeKey = YouTubeKey(disc.TrailerUrl);
                if (youTubeKey is not null)
                {
                    // Jellyfin's NFO reader turns this Kodi-style URL back into a YouTube trailer link.
                    await Element(writer, "trailer", "plugin://plugin.video.youtube/play/?video_id=" + youTubeKey).ConfigureAwait(false);
                }

                if (addTags)
                {
                    foreach (var tag in Tags(disc))
                    {
                        await Element(writer, "tag", tag).ConfigureAwait(false);
                    }
                }

                await writer.WriteEndElementAsync().ConfigureAwait(false);
                await writer.WriteEndDocumentAsync().ConfigureAwait(false);
                await writer.FlushAsync().ConfigureAwait(false);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Gets the tags the plugin manages for a disc.
    /// </summary>
    /// <param name="disc">The disc.</param>
    /// <returns>The tags.</returns>
    public static IReadOnlyList<string> Tags(DiscEntry disc)
    {
        var tags = new List<string> { "Physical Media", disc.Format };
        if (!string.IsNullOrWhiteSpace(disc.Location))
        {
            tags.Add("Shelf: " + disc.Location.Trim());
        }

        return tags;
    }

    /// <summary>
    /// Extracts the video key from a YouTube URL (watch?v=, youtu.be/, /embed/, /shorts/) or a bare key.
    /// </summary>
    /// <param name="url">The URL.</param>
    /// <returns>The key, or null.</returns>
    public static string? YouTubeKey(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        url = url.Trim();
        var match = YouTubeRegex().Match(url);
        if (match.Success)
        {
            return match.Groups["key"].Value;
        }

        return BareKeyRegex().IsMatch(url) ? url : null;
    }

    [GeneratedRegex(@"(?:youtube\.com/(?:watch\?(?:.*&)?v=|embed/|shorts/|v/)|youtu\.be/)(?<key>[A-Za-z0-9_-]{6,})", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{11}$")]
    private static partial Regex BareKeyRegex();

    private static Task Element(XmlWriter writer, string name, string value)
        => writer.WriteElementStringAsync(null, name, null, value);

    private static async Task UniqueId(XmlWriter writer, string type, string value, bool isDefault)
    {
        await writer.WriteStartElementAsync(null, "uniqueid", null).ConfigureAwait(false);
        await writer.WriteAttributeStringAsync(null, "type", null, type).ConfigureAwait(false);
        if (isDefault)
        {
            await writer.WriteAttributeStringAsync(null, "default", null, "true").ConfigureAwait(false);
        }

        await writer.WriteStringAsync(value).ConfigureAwait(false);
        await writer.WriteEndElementAsync().ConfigureAwait(false);
    }
}
