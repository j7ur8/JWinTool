using System.Globalization;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Proxy URL parsing/building helpers mirroring the jpmanager URL semantics:
/// default ports per protocol, optional user/password, and a pick order of
/// https -&gt; http -&gt; socks5.
/// </summary>
public static class ProxyUrl
{
    public sealed record Parts(string Protocol, string Host, string Port, string Username, string Password);

    public static string DefaultPort(string protocolName) => protocolName switch
    {
        "https" => "443",
        "socks4" or "socks5" => "1080",
        _ => "80",
    };

    /// <summary>
    /// Parses a proxy URL. A value with no scheme is treated as http, which the
    /// macOS original rejected; the WinINET registry stores bare <c>host:port</c>
    /// and users type it that way, so accepting it removes a needless failure.
    /// </summary>
    public static Parts? Parse(string proxyUrl)
    {
        if (proxyUrl.Length == 0)
        {
            return null;
        }

        var candidate = proxyUrl.Contains("://", StringComparison.Ordinal)
            ? proxyUrl
            : "http://" + proxyUrl;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
        {
            return null;
        }

        var protocolName = uri.Scheme;
        var explicitPort = uri.IsDefaultPort
            ? ""
            : uri.Port.ToString(CultureInfo.InvariantCulture);

        var username = "";
        var password = "";
        if (uri.UserInfo.Length > 0)
        {
            var credentials = uri.UserInfo.Split(':', 2);
            username = Uri.UnescapeDataString(credentials[0]);
            password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : "";
        }

        return new Parts(
            protocolName,
            uri.Host,
            explicitPort.Length == 0 ? DefaultPort(protocolName) : explicitPort,
            username,
            password);
    }

    /// <summary>
    /// Rebuilds a URL from parts. Credentials are inserted verbatim, so a
    /// password containing '@', ':' or '#' produces a URL that will not survive a
    /// re-parse; that matches the original jpmanager behaviour and is why
    /// <see cref="ProxyDisplay.RedactProxyUrl"/> masks textually instead.
    /// </summary>
    public static string Build(string protocolName, string host, string port, string username = "", string password = "")
    {
        if (host.Length == 0)
        {
            return "";
        }

        var auth = username.Length > 0 || password.Length > 0
            ? $"{username}{(password.Length > 0 ? ":" + password : "")}@"
            : "";

        return $"{(protocolName.Length == 0 ? "http" : protocolName)}://{auth}{host}{(port.Length > 0 ? ":" + port : "")}";
    }

    /// <summary>Pick order used everywhere a single URL is needed: https, then http, then socks5.</summary>
    public static string Pick(ProxyState state)
    {
        if (state.HttpsProxy.Length > 0)
        {
            return state.HttpsProxy;
        }
        if (state.HttpProxy.Length > 0)
        {
            return state.HttpProxy;
        }
        return state.Socks5Proxy;
    }
}
