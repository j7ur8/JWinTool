using System.Globalization;
using System.Net;

namespace JWinTool.Core.Updates;

/// <summary>
/// The proxy the update check goes through, and the strict parsing of the one
/// field the user types.
/// </summary>
/// <remarks>
/// Deliberately not <see cref="Proxy.ProxyUrl"/>: that parser fills in a
/// default port and accepts a bare host, which suits the jpmanager-compatible
/// proxy engine but not a setting where a typo should be named rather than
/// guessed at. An empty setting means a direct connection, and the check then
/// bypasses system proxy settings and environment variables too, the way the
/// AI SSH updater's explicit <c>no_proxy</c> mode does.
/// </remarks>
public sealed record UpdateProxy(string Scheme, string Host, int Port, string Username, string Password)
{
    public static readonly string[] Schemes = ["http", "https", "socks5"];

    public bool HasCredentials => Username.Length > 0;

    /// <summary>
    /// Parses <c>host:port</c> or <c>user:pass@host:port</c>. The scheme is
    /// chosen separately, so a value that repeats it is named as a mistake
    /// instead of being stripped silently. Brackets are allowed around an IPv6
    /// address and kept as typed.
    /// </summary>
    public static bool TryParse(string? text, string scheme, out UpdateProxy? proxy, out string? error)
    {
        proxy = null;
        error = null;

        var value = (text ?? "").Trim();
        if (value.Length == 0)
        {
            error = "Enter a proxy address, or leave it empty to connect directly.";
            return false;
        }

        if (!Schemes.Contains(scheme, StringComparer.Ordinal))
        {
            error = $"Unknown proxy scheme \"{scheme}\".";
            return false;
        }

        if (value.Contains("://", StringComparison.Ordinal))
        {
            error = "Leave out the scheme; pick it on the left instead.";
            return false;
        }

        var at = value.LastIndexOf('@');
        var authority = at >= 0 ? value[(at + 1)..] : value;
        var userinfo = at >= 0 ? value[..at] : "";

        if (authority.Length == 0 || authority.IndexOfAny(['/', '?', '#']) >= 0)
        {
            error = "Use host:port, for example 127.0.0.1:7890.";
            return false;
        }

        string host;
        string portText;
        if (authority.StartsWith('['))
        {
            var closing = authority.IndexOf(']');
            if (closing < 0 || closing + 1 >= authority.Length || authority[closing + 1] != ':')
            {
                error = "Use [address]:port for an IPv6 proxy, for example [::1]:7890.";
                return false;
            }

            host = authority[..(closing + 1)];
            portText = authority[(closing + 2)..];
        }
        else
        {
            var colon = authority.LastIndexOf(':');
            if (colon <= 0 || colon == authority.Length - 1)
            {
                error = "Use host:port, for example 127.0.0.1:7890.";
                return false;
            }

            host = authority[..colon];
            portText = authority[(colon + 1)..];
            if (host.IndexOf(':') >= 0)
            {
                error = "Use [address]:port for an IPv6 proxy, for example [::1]:7890.";
                return false;
            }
        }

        if (host.IndexOfAny([' ', '\t']) >= 0)
        {
            error = "The host must not contain spaces.";
            return false;
        }

        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port < 1
            || port > 65535)
        {
            error = $"Port must be a number between 1 and 65535, got \"{portText}\".";
            return false;
        }

        var username = "";
        var password = "";
        if (userinfo.Length > 0)
        {
            var split = userinfo.IndexOf(':');
            username = split < 0 ? userinfo : userinfo[..split];
            password = split < 0 ? "" : userinfo[(split + 1)..];
            if (username.Length == 0)
            {
                error = "A username is required before the password.";
                return false;
            }
        }

        proxy = new UpdateProxy(scheme, host, port, username, password);
        return true;
    }

    /// <summary>The inverse of <see cref="TryParse"/>, for showing a saved setting.</summary>
    public string Format()
    {
        var authority = $"{Host}:{Port}";
        return HasCredentials ? $"{Username}:{Password}@{authority}" : authority;
    }

    /// <summary>
    /// The proxy the HTTP client is pointed at. Credentials travel in
    /// <see cref="WebProxy.Credentials"/> so they are never spliced into the
    /// request URL, where they could end up in an error message.
    /// </summary>
    public WebProxy ToWebProxy()
    {
        var uri = new Uri($"{Scheme}://{Host}:{Port}", UriKind.Absolute);
        var webProxy = new WebProxy(uri);
        if (HasCredentials)
        {
            webProxy.Credentials = new NetworkCredential(Username, Password);
        }

        return webProxy;
    }
}
