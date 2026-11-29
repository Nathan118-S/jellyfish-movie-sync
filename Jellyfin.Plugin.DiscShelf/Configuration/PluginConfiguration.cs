using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DiscShelf.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets an optional TMDb API key (v3 key) or read access token (v4).
    /// When set, the plugin can look up exact runtimes and trailers itself.
    /// Without it, Jellyfin's built-in TMDb provider still fills in metadata and trailers.
    /// </summary>
    public string TmdbApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the folder where the shelf entries are written.
    /// Empty means "&lt;jellyfin data dir&gt;/disc-shelf".
    /// </summary>
    public string ShelfFolder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the Movies library the shelf folder is attached to.
    /// </summary>
    public string LibraryName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the default disc format for new entries.
    /// </summary>
    public string DefaultFormat { get; set; } = "DVD";

    /// <summary>
    /// Gets or sets the runtime (minutes) used when the real runtime can't be looked up.
    /// </summary>
    public int DefaultRuntimeMinutes { get; set; } = 120;

    /// <summary>
    /// Gets or sets the TMDb language used for lookups (e.g. en-US).
    /// </summary>
    public string MetadataLanguage { get; set; } = "en-US";

    /// <summary>
    /// Gets or sets a value indicating whether a "Physical Media" tag (plus the format, e.g. "DVD") is added to every entry.
    /// </summary>
    public bool AddTags { get; set; } = true;
}
