using System;
using System.Collections.Generic;
using System.Globalization;
using Jellyfin.Plugin.DiscShelf.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.DiscShelf;

/// <summary>
/// Disc Shelf: add the physical DVDs / Blu-rays you own to Jellyfin as regular movies,
/// with full metadata and trailers, without ripping or uploading the disc.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="xmlSerializer">Instance of the <see cref="IXmlSerializer"/> interface.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <inheritdoc />
    public override string Name => "Disc Shelf";

    /// <inheritdoc />
    public override string Description => "Add the DVDs and Blu-rays you own as real movies with metadata and trailers - no video upload needed.";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("5b1f3c2e-7d4a-4e8b-9c61-2f0d8a7e4b13");

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                DisplayName = "Disc Shelf",
                EnableInMainMenu = true,
                MenuIcon = "album",
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace)
            }
        ];
    }
}
