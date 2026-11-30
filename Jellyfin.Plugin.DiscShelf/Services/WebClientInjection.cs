using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Adds the Disc Shelf web-client plugin to Jellyfin's web app, without touching any files on disk:
/// <list type="bullet">
/// <item><c>/web/index.html</c> gets a <c>&lt;script&gt;</c> tag for <c>/DiscShelf/ClientScript</c>, which defines <c>window.DiscShelfPlugin</c>.</item>
/// <item><c>/web/config.json</c> gets <c>"DiscShelfPlugin"</c> added to its <c>plugins</c> list, so the web app loads it
/// through its supported plugin mechanism (as a "pre-play interceptor", the same kind as the built-in "Are you still watching?" prompt).</item>
/// </list>
/// The web app is also used by the Jellyfin desktop app and the Android/iOS apps, so they get the pop-up too.
/// </summary>
public class WebClientInjectionStartupFilter : IStartupFilter
{
    /// <summary>The name the web-client plugin is registered under (window.DiscShelfPlugin).</summary>
    public const string ClientPluginName = "DiscShelfPlugin";

    private readonly ILogger<WebClientInjectionStartupFilter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebClientInjectionStartupFilter"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public WebClientInjectionStartupFilter(ILogger<WebClientInjectionStartupFilter> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(InjectAsync);
            next(app);
        };
    }

    private static bool TryMatch(string path, out string prefix, out bool isConfig)
    {
        prefix = string.Empty;
        isConfig = false;
        foreach (var (suffix, config) in new[] { ("/web/index.html", false), ("/web/", false), ("/web/config.json", true) })
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                prefix = path[..^suffix.Length];
                isConfig = config;
                return true;
            }
        }

        return false;
    }

    private async Task InjectAsync(HttpContext context, Func<Task> next)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) || !TryMatch(request.PathBase + request.Path, out var prefix, out var isConfig))
        {
            await next().ConfigureAwait(false);
            return;
        }

        // Ask for the plain, full file (no compression, no 304) so it can be edited.
        request.Headers.Remove("Accept-Encoding");
        request.Headers.Remove("If-None-Match");
        request.Headers.Remove("If-Modified-Since");

        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next().ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        var bytes = buffer.ToArray();
        if (context.Response.StatusCode == StatusCodes.Status200OK && bytes.Length > 0)
        {
            try
            {
                var text = Encoding.UTF8.GetString(bytes);
                var changed = isConfig ? AddToConfig(text) : AddScriptTag(text, prefix);
                if (changed is not null)
                {
                    bytes = Encoding.UTF8.GetBytes(changed);
                    context.Response.Headers.Remove("ETag");
                    context.Response.Headers.Remove("Last-Modified");
                    context.Response.Headers.CacheControl = "no-cache";
                }
            }
#pragma warning disable CA1031 // Never break the web app: on any problem, serve the original file.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _logger.LogWarning(ex, "Disc Shelf could not add its pop-up to the web app; serving it unchanged");
            }
        }

        context.Response.ContentLength = bytes.Length;
        await originalBody.WriteAsync(bytes).ConfigureAwait(false);
    }

    private static string? AddScriptTag(string html, string prefix)
    {
        const string Marker = "data-disc-shelf";
        var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (head < 0 || html.Contains(Marker, StringComparison.Ordinal))
        {
            return null;
        }

        // Relative to the web app's folder (".../web/"), so it also resolves when Jellyfin is published by a
        // reverse proxy under a path the server never sees (e.g. https://example.com/jellyfin/).
        _ = prefix;
        var tag = $"<script {Marker} src=\"../DiscShelf/ClientScript\"></script>";
        return html.Insert(head, tag);
    }

    private static string? AddToConfig(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject;
        if (root is null)
        {
            return null;
        }

        if (root["plugins"] is not JsonArray plugins)
        {
            plugins = [];
            root["plugins"] = plugins;
        }

        foreach (var p in plugins)
        {
            if (p?.GetValue<string>() == ClientPluginName)
            {
                return null;
            }
        }

        plugins.Add(ClientPluginName);
        return root.ToJsonString();
    }
}
