using System.Net;
using System.Net.Http.Headers;

namespace JWinTool.Core.Updates;

/// <summary>
/// Builds the HTTP client the update check and the installer download use.
/// </summary>
/// <remarks>
/// One proxy setting governs the whole update: the manifest, its signature and
/// the installer all travel through the same client. With a saved proxy the
/// client uses it and nothing else; with none it is put in explicit direct
/// mode so system proxy settings and environment variables cannot route a check
/// the user deliberately left empty.
/// </remarks>
public static class UpdateHttpClientFactory
{
    /// <summary>How long a whole check may take before it is reported as timed out.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long an installer download may take: the installer is tens of megabytes.</summary>
    public static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

    public static HttpClient Create(UpdateProxy? proxy, TimeSpan? timeout = null)
    {
        var handler = new SocketsHttpHandler
        {
            // GitHub release downloads redirect to a storage host; the manifest
            // check follows a redirect too.
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            UseProxy = proxy is not null,
            Proxy = proxy?.ToWebProxy(),
            // A busy network must not hold the tray's update check open forever.
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout ?? DefaultTimeout,
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("JWinTool", "1.0"));
        return client;
    }
}
