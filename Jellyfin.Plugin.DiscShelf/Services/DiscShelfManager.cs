using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DiscShelf.Configuration;
using Jellyfin.Plugin.DiscShelf.Models;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Adds, updates and removes discs, and keeps the Jellyfin library in step.
/// </summary>
/// <remarks>
/// Each disc becomes an ordinary movie folder in the shelf folder:
/// <code>
/// The Matrix (1999) [tmdbid-603]/
///   The Matrix (1999) [tmdbid-603].mp4   - title-card video lasting the real runtime
///   movie.nfo                            - pins the TMDb/IMDb match, trailer and tags
/// </code>
/// The shelf folder is attached to a Movies library, so Jellyfin identifies the folder,
/// pulls metadata and artwork, and shows each disc like any other movie.
/// </remarks>
public partial class DiscShelfManager
{
    /// <summary>The disc formats offered in the UI.</summary>
    public static readonly IReadOnlyList<string> Formats = ["DVD", "Blu-ray", "4K UHD", "HD DVD", "VHS", "LaserDisc", "Digital"];

    private readonly ShelfStore _store;
    private readonly RentalStore _rentals;
    private readonly TmdbClient _tmdb;
    private readonly PlaceholderVideoGenerator _videoGenerator;
    private readonly ILibraryManager _libraryManager;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;
    private readonly IApplicationPaths _appPaths;
    private readonly ILogger<DiscShelfManager> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscShelfManager"/> class.
    /// </summary>
    /// <param name="store">Shelf store.</param>
    /// <param name="rentals">Rental store.</param>
    /// <param name="tmdb">TMDb client.</param>
    /// <param name="videoGenerator">Placeholder video generator.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="providerManager">Provider manager.</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="appPaths">Application paths.</param>
    /// <param name="logger">Logger.</param>
    public DiscShelfManager(
        ShelfStore store,
        RentalStore rentals,
        TmdbClient tmdb,
        PlaceholderVideoGenerator videoGenerator,
        ILibraryManager libraryManager,
        IProviderManager providerManager,
        IFileSystem fileSystem,
        IApplicationPaths appPaths,
        ILogger<DiscShelfManager> logger)
    {
        _store = store;
        _rentals = rentals;
        _tmdb = tmdb;
        _videoGenerator = videoGenerator;
        _libraryManager = libraryManager;
        _providerManager = providerManager;
        _fileSystem = fileSystem;
        _appPaths = appPaths;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>
    /// Gets the folder the shelf is written to.
    /// </summary>
    public string ShelfRoot
    {
        get
        {
            var configured = Config.ShelfFolder?.Trim();
            return Path.GetFullPath(string.IsNullOrEmpty(configured) ? Path.Combine(_appPaths.DataPath, "disc-shelf") : configured);
        }
    }

    /// <summary>
    /// Searches for movies by title (TMDb directly if a key is configured, otherwise Jellyfin's own providers).
    /// </summary>
    /// <param name="query">Title.</param>
    /// <param name="year">Optional year.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Search hits.</returns>
    public async Task<IReadOnlyList<MovieSearchResult>> SearchAsync(string query, int? year, CancellationToken cancellationToken)
    {
        if (TmdbClient.IsConfigured)
        {
            var hits = await _tmdb.SearchAsync(query, year, cancellationToken).ConfigureAwait(false);
            if (hits.Count > 0)
            {
                return hits;
            }
        }

        var results = await _providerManager.GetRemoteSearchResults<Movie, MovieInfo>(
            new RemoteSearchQuery<MovieInfo>
            {
                SearchInfo = new MovieInfo { Name = query, Year = year },
                IncludeDisabledProviders = true,
            },
            cancellationToken).ConfigureAwait(false);

        return results
            .Select(r => new MovieSearchResult
            {
                Title = r.Name ?? string.Empty,
                Year = r.ProductionYear,
                TmdbId = r.GetProviderId(MetadataProvider.Tmdb),
                ImdbId = r.GetProviderId(MetadataProvider.Imdb),
                Overview = r.Overview,
                PosterUrl = r.ImageUrl,
            })
            .Where(r => !string.IsNullOrEmpty(r.Title))
            .GroupBy(r => r.TmdbId ?? r.ImdbId ?? r.Title + r.Year)
            .Select(g => g.First())
            .ToList();
    }

    /// <summary>
    /// Lists the shelf, with the matching Jellyfin items.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The shelf.</returns>
    public async Task<IReadOnlyList<ShelfItem>> GetShelfAsync(CancellationToken cancellationToken)
    {
        var entries = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var active = (await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false)).Where(r => r.IsActive).ToList();
        return entries.Select(e =>
        {
            var item = _libraryManager.FindByPath(VideoPath(e), false);
            return new ShelfItem
            {
                Disc = e,
                ItemId = item?.Id,
                TrailerCount = item?.RemoteTrailers?.Count ?? 0,
                ActiveRental = active.FirstOrDefault(r => r.DiscId == e.Id),
                Digital = StreamingServices.For(e),
            };
        }).ToList();
    }

    /// <summary>
    /// Adds a disc.
    /// </summary>
    /// <param name="request">The disc.</param>
    /// <param name="scan">Whether to queue a library scan afterwards.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The new entry.</returns>
    public async Task<DiscEntry> AddAsync(AddDiscRequest request, bool scan, CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(request.TmdbId))
        {
            throw new ArgumentException("A title or TMDb id is required.");
        }

        var disc = new DiscEntry
        {
            Title = title ?? string.Empty,
            Year = request.Year,
            TmdbId = Blank(request.TmdbId),
            ImdbId = Blank(request.ImdbId),
            Format = NormalizeFormat(request.Format),
            Location = Blank(request.Location),
            Upc = Blank(request.Upc),
            StreamingService = Blank(request.StreamingService),
            StreamingUrl = StreamingServices.NormalizeUrl(request.StreamingUrl),
            StreamingName = Blank(request.StreamingName),
            PosterUrl = Blank(request.PosterUrl),
        };

        // No id picked from search results: take the best match for the title.
        if (disc.TmdbId is null && disc.ImdbId is null)
        {
            var best = (await SearchAsync(disc.Title, disc.Year, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
            if (best is not null)
            {
                disc.Title = best.Title;
                disc.Year = best.Year ?? disc.Year;
                disc.TmdbId = best.TmdbId;
                disc.ImdbId = best.ImdbId;
                disc.PosterUrl ??= best.PosterUrl;
            }
            else
            {
                _logger.LogInformation("No online match for {Title}; adding it by name only", disc.Title);
            }
        }

        if (disc.TmdbId is not null && TmdbClient.IsConfigured)
        {
            var details = await _tmdb.GetDetailsAsync(disc.TmdbId, cancellationToken).ConfigureAwait(false);
            if (details is not null)
            {
                disc.Title = string.IsNullOrEmpty(details.Title) ? disc.Title : details.Title;
                disc.Year = details.Year ?? disc.Year;
                disc.ImdbId = Blank(details.ImdbId) ?? disc.ImdbId;
                disc.PosterUrl = details.PosterUrl ?? disc.PosterUrl;
                disc.RuntimeMinutes = details.RuntimeMinutes ?? 0;
                if (details.TrailerYouTubeKey is not null)
                {
                    disc.TrailerUrl = "https://www.youtube.com/watch?v=" + details.TrailerYouTubeKey;
                }
            }
        }

        if (string.IsNullOrEmpty(disc.Title))
        {
            throw new ArgumentException("Could not find that movie. Try searching by title instead.");
        }

        if (request.RuntimeMinutes is > 0)
        {
            disc.RuntimeMinutes = request.RuntimeMinutes.Value;
        }

        if (!string.IsNullOrWhiteSpace(request.TrailerUrl))
        {
            disc.TrailerUrl = NormalizeTrailer(request.TrailerUrl);
        }

        if (disc.RuntimeMinutes <= 0)
        {
            disc.RuntimeMinutes = Math.Max(1, Config.DefaultRuntimeMinutes);
        }

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var existing = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);
            var duplicate = existing.FirstOrDefault(e =>
                string.Equals(e.Format, disc.Format, StringComparison.OrdinalIgnoreCase)
                && ((disc.TmdbId is not null && e.TmdbId == disc.TmdbId)
                    || (disc.TmdbId is null && disc.ImdbId is not null && e.ImdbId == disc.ImdbId)
                    || (disc.TmdbId is null && disc.ImdbId is null && string.Equals(e.Title, disc.Title, StringComparison.OrdinalIgnoreCase) && e.Year == disc.Year)));
            if (duplicate is not null)
            {
                throw new InvalidOperationException($"{duplicate.Title} ({duplicate.Format}) is already on your shelf.");
            }

            disc.FolderName = UniqueFolderName(disc, existing);
            await WriteFilesAsync(disc, cancellationToken).ConfigureAwait(false);
            await _store.UpsertAsync(disc, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }

        _logger.LogInformation("Added {Title} ({Year}) on {Format} to the disc shelf", disc.Title, disc.Year, disc.Format);

        await EnsureLibraryAsync(cancellationToken).ConfigureAwait(false);
        if (scan)
        {
            _libraryManager.QueueLibraryScan();
        }

        return disc;
    }

    /// <summary>
    /// Adds many discs from free-text lines such as "The Matrix (1999)".
    /// </summary>
    /// <param name="request">The lines.</param>
    /// <param name="scan">Whether to queue a library scan afterwards.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What was added and what failed.</returns>
    public async Task<BulkAddResult> BulkAddAsync(BulkAddRequest request, bool scan, CancellationToken cancellationToken)
    {
        var result = new BulkAddResult();
        foreach (var raw in request.Lines)
        {
            var line = raw?.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            {
                continue;
            }

            var (title, year) = ParseLine(line);
            try
            {
                var added = await AddAsync(
                    new AddDiscRequest { Title = title, Year = year, Format = request.Format, Location = request.Location },
                    false,
                    cancellationToken).ConfigureAwait(false);
                result.Added.Add(added);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or System.Net.Http.HttpRequestException)
            {
                result.Failed.Add(line + " - " + ex.Message);
            }
        }

        if (scan && result.Added.Count > 0)
        {
            _libraryManager.QueueLibraryScan();
        }

        return result;
    }

    /// <summary>
    /// Updates the format, location, barcode, runtime or trailer of a disc.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="request">New values (null fields are left unchanged).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated entry, or null if not found.</returns>
    public async Task<DiscEntry?> UpdateAsync(Guid id, AddDiscRequest request, CancellationToken cancellationToken)
    {
        DiscEntry? disc;
        IReadOnlyList<string> oldTags;
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            disc = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (disc is null)
            {
                return null;
            }

            oldTags = NfoWriter.Tags(disc);

            if (request.Format is not null)
            {
                var format = NormalizeFormat(request.Format);
                if (StreamingServices.IsDigital(format) && !StreamingServices.IsDigital(disc.Format))
                {
                    var rental = (await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.DiscId == disc.Id && r.IsActive);
                    if (rental is not null)
                    {
                        throw new InvalidOperationException($"{disc.Title} is rented to {rental.UserName}. Mark it returned before making it a digital copy.");
                    }
                }

                disc.Format = format;
            }

            if (request.Location is not null)
            {
                disc.Location = Blank(request.Location);
            }

            if (request.Upc is not null)
            {
                disc.Upc = Blank(request.Upc);
            }

            if (request.StreamingService is not null)
            {
                disc.StreamingService = Blank(request.StreamingService);
            }

            if (request.StreamingUrl is not null)
            {
                disc.StreamingUrl = StreamingServices.NormalizeUrl(request.StreamingUrl);
            }

            if (request.StreamingName is not null)
            {
                disc.StreamingName = Blank(request.StreamingName);
            }

            if (request.RuntimeMinutes is > 0)
            {
                disc.RuntimeMinutes = request.RuntimeMinutes.Value;
            }

            if (request.TrailerUrl is not null)
            {
                disc.TrailerUrl = string.IsNullOrWhiteSpace(request.TrailerUrl) ? null : NormalizeTrailer(request.TrailerUrl);
            }

            await WriteFilesAsync(disc, cancellationToken).ConfigureAwait(false);
            await _store.UpsertAsync(disc, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }

        var item = _libraryManager.FindByPath(VideoPath(disc), false);
        if (item is not null)
        {
            // Swap the old format/shelf tags for the new ones (a refresh would only add to the existing tags).
            var newTags = Config.AddTags ? NfoWriter.Tags(disc) : [];
            var tags = item.Tags
                .Where(t => !oldTags.Contains(t, StringComparer.OrdinalIgnoreCase))
                .Concat(newTags)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (!tags.SequenceEqual(item.Tags))
            {
                item.Tags = tags;
                await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
            }

            _providerManager.QueueRefresh(
                item.Id,
                // Same refresh Jellyfin runs when it notices changed files: the rewritten movie.nfo
                // (tags, trailer) wins over stored values, and the re-made video is probed for its runtime.
                // (A "replace all" refresh would skip the nfo entirely when NFO saving is enabled.)
                new MetadataRefreshOptions(new DirectoryService(_fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.Default,
                    ImageRefreshMode = MetadataRefreshMode.Default,
                },
                RefreshPriority.High);
        }

        return disc;
    }

    /// <summary>
    /// Removes a disc and its files.
    /// </summary>
    /// <param name="id">Entry id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if removed.</returns>
    public async Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var disc = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (disc is null)
            {
                return false;
            }

            var rental = (await _rentals.GetAllAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.DiscId == id && r.IsActive);
            if (rental is not null)
            {
                throw new InvalidOperationException($"{disc.Title} is rented to {rental.UserName}. Mark it returned first.");
            }

            var folder = FolderPath(disc);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }

            await _store.RemoveAsync(id, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Removed {Title} from the disc shelf", disc.Title);
        }
        finally
        {
            _writeLock.Release();
        }

        _libraryManager.QueueLibraryScan();
        return true;
    }

    /// <summary>
    /// Re-creates any missing shelf files (e.g. after moving the shelf folder) and rescans.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of entries repaired.</returns>
    public async Task<int> RepairAsync(CancellationToken cancellationToken)
    {
        var repaired = 0;
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var disc in await _store.GetAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!File.Exists(VideoPath(disc)) || !File.Exists(Path.Combine(FolderPath(disc), "movie.nfo")))
                {
                    await WriteFilesAsync(disc, cancellationToken).ConfigureAwait(false);
                    repaired++;
                }
            }
        }
        finally
        {
            _writeLock.Release();
        }

        await EnsureLibraryAsync(cancellationToken).ConfigureAwait(false);
        _libraryManager.QueueLibraryScan();
        return repaired;
    }

    /// <summary>
    /// Finds the disc behind a Jellyfin library item (synchronous; uses the cached shelf).
    /// </summary>
    /// <param name="item">The library item.</param>
    /// <returns>The disc, or null if the item isn't a shelf disc.</returns>
    public DiscEntry? FindDisc(BaseItem? item)
    {
        if (item?.Path is null)
        {
            return null;
        }

        return _store.Snapshot().FirstOrDefault(d => !string.IsNullOrEmpty(d.FolderName) && SamePath(VideoPath(d), item.Path));
    }

    /// <summary>
    /// Gets the Jellyfin library item for a disc.
    /// </summary>
    /// <param name="disc">The disc.</param>
    /// <returns>The item, or null if not scanned yet.</returns>
    public BaseItem? FindItem(DiscEntry disc) => _libraryManager.FindByPath(VideoPath(disc), false);

    /// <summary>
    /// Lists Movies libraries.
    /// </summary>
    /// <returns>The libraries.</returns>
    public IReadOnlyList<LibraryChoice> GetMovieLibraries()
    {
        var root = ShelfRoot;
        return _libraryManager.GetVirtualFolders()
            .Where(f => f.CollectionType == CollectionTypeOptions.movies)
            .Select(f => new LibraryChoice
            {
                Name = f.Name,
                ContainsShelf = f.Locations.Any(l => SamePath(l, root)),
            })
            .ToList();
    }

    /// <summary>
    /// Makes sure the shelf folder is part of the configured Movies library, creating the library if needed.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task EnsureLibraryAsync(CancellationToken cancellationToken)
    {
        var root = ShelfRoot;
        Directory.CreateDirectory(root);

        var libraryName = Config.LibraryName?.Trim();
        if (string.IsNullOrEmpty(libraryName))
        {
            libraryName = "My Discs";
        }

        var folders = _libraryManager.GetVirtualFolders();
        if (folders.Any(f => f.Locations.Any(l => SamePath(l, root))))
        {
            return;
        }

        var target = folders.FirstOrDefault(f => string.Equals(f.Name, libraryName, StringComparison.OrdinalIgnoreCase));
        if (target is not null)
        {
            _logger.LogInformation("Adding the disc shelf folder {Path} to library {Library}", root, target.Name);
            _libraryManager.AddMediaPath(target.Name, new MediaPathInfo(root));
            return;
        }

        _logger.LogInformation("Creating Movies library {Library} for the disc shelf at {Path}", libraryName, root);
        var options = new LibraryOptions
        {
            PathInfos = [new MediaPathInfo(root)],
            EnableRealtimeMonitor = true,
            EnableChapterImageExtraction = false,
            EnableTrickplayImageExtraction = false,
            ExtractChapterImagesDuringLibraryScan = false,
        };
        await _libraryManager.AddVirtualFolder(libraryName, CollectionTypeOptions.movies, options, true).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Splits "Title (Year)", "Title, Year", "Title - Year" or "Title Year" into its parts.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>Title and optional year.</returns>
    public static (string Title, int? Year) ParseLine(string line)
    {
        var match = TitleYearRegex().Match(line.Trim());
        if (match.Success)
        {
            var year = int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture);
            var title = match.Groups["title"].Value.Trim().TrimEnd(',', '-', ':').Trim();
            if (title.Length > 0 && year is >= 1880 and <= 2100)
            {
                return (title, year);
            }
        }

        return (line.Trim(), null);
    }

    /// <summary>
    /// Turns a title into a safe folder name.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>A safe name.</returns>
    public static string SafeFileName(string name)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { ':', '*', '?', '"', '<', '>', '|', '/', '\\' };
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? ' ' : c);
        }

        var cleaned = MultiSpaceRegex().Replace(sb.ToString(), " ").Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "Untitled" : cleaned;
    }

    private static string NormalizeTrailer(string url)
    {
        var key = NfoWriter.YouTubeKey(url) ?? throw new ArgumentException("Trailer links must be YouTube links, e.g. https://www.youtube.com/watch?v=...");
        return "https://www.youtube.com/watch?v=" + key;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NormalizeFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            format = Config.DefaultFormat;
        }

        var known = Formats.FirstOrDefault(f => string.Equals(f, format?.Trim(), StringComparison.OrdinalIgnoreCase));
        return known ?? (string.IsNullOrWhiteSpace(format) ? "DVD" : format.Trim());
    }

    private static bool SamePath(string a, string b)
    {
        static string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Norm(a), Norm(b), comparison);
    }

    private static string UniqueFolderName(DiscEntry disc, IReadOnlyList<DiscEntry> existing)
    {
        var name = SafeFileName(disc.Title);
        if (disc.Year.HasValue)
        {
            name += string.Create(CultureInfo.InvariantCulture, $" ({disc.Year.Value})");
        }

        if (disc.TmdbId is not null)
        {
            name += " [tmdbid-" + SafeFileName(disc.TmdbId) + "]";
        }
        else if (disc.ImdbId is not null)
        {
            name += " [imdbid-" + SafeFileName(disc.ImdbId) + "]";
        }

        var candidate = name;
        var n = 2;
        while (existing.Any(e => string.Equals(e.FolderName, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = name + " - " + SafeFileName(disc.Format) + (n > 2 ? " " + n.ToString(CultureInfo.InvariantCulture) : string.Empty);
            n++;
        }

        return candidate;
    }

    private string FolderPath(DiscEntry disc)
    {
        var root = ShelfRoot;
        var folder = Path.GetFullPath(Path.Combine(root, disc.FolderName));
        if (string.IsNullOrEmpty(disc.FolderName) || !folder.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid shelf folder for " + disc.Title);
        }

        return folder;
    }

    private string VideoPath(DiscEntry disc) => Path.Combine(FolderPath(disc), disc.FolderName + ".mp4");

    private async Task WriteFilesAsync(DiscEntry disc, CancellationToken cancellationToken)
    {
        var folder = FolderPath(disc);
        Directory.CreateDirectory(folder);

        await NfoWriter.WriteAsync(Path.Combine(folder, "movie.nfo"), disc, Config.AddTags, cancellationToken).ConfigureAwait(false);

        var digital = StreamingServices.For(disc);
        var details = new List<string>
        {
            string.Empty,
            digital is null ? "In your collection on " + disc.Format : "Digital copy on " + digital.ServiceName,
        };
        if (!string.IsNullOrWhiteSpace(disc.Location))
        {
            details.Add("Shelf: " + disc.Location.Trim());
        }

        details.Add(string.Empty);
        details.Add(digital is null ? "Grab the disc to watch it." : "Watch it on " + digital.ServiceName + ".");

        await _videoGenerator.GenerateAsync(VideoPath(disc), disc.Title, disc.Year, details, disc.RuntimeMinutes, cancellationToken).ConfigureAwait(false);
    }

    [GeneratedRegex(@"^(?<title>.+?)[\s,\-:]*[\(\[]?(?<year>\d{4})[\)\]]?$")]
    private static partial Regex TitleYearRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();
}
