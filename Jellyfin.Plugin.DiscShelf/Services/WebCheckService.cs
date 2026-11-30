using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;

namespace Jellyfin.Plugin.DiscShelf.Services;

/// <summary>
/// Checks, from the server itself, that the web app is being served with the Disc Shelf add-on.
/// Comparing this with what the browser received shows whether something in between (e.g. a caching
/// reverse proxy, or a separately hosted web client) is serving an unmodified copy.
/// </summary>
public class WebCheckService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IServerApplicationHost _appHost;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebCheckService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">HTTP client factory.</param>
    /// <param name="appHost">Server host.</param>
    public WebCheckService(IHttpClientFactory httpClientFactory, IServerApplicationHost appHost)
    {
        _httpClientFactory = httpClientFactory;
        _appHost = appHost;
    }

    /// <summary>
    /// Runs the check.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The result.</returns>
    public async Task<object> CheckAsync(CancellationToken cancellationToken)
    {
        var baseUrl = _appHost.GetApiUrlForLocalAccess(null, false).TrimEnd('/');
        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        bool? index = null, config = null;
        string? error = null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            var html = await client.GetStringAsync(new Uri(baseUrl + "/web/index.html"), cts.Token).ConfigureAwait(false);
            index = html.Contains("data-disc-shelf", StringComparison.Ordinal);
            var json = await client.GetStringAsync(new Uri(baseUrl + "/web/config.json"), cts.Token).ConfigureAwait(false);
            config = json.Contains(WebClientInjectionStartupFilter.ClientPluginName, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            error = ex.Message;
        }

        return new { Url = baseUrl + "/web/", IndexInjected = index, ConfigInjected = config, Error = error };
    }
}
