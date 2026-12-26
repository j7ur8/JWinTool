using JWinTool.Core.Interop;
using Microsoft.Win32;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Storage for proxy settings that live outside the filesystem. macOS reads and
/// writes them with <c>scutil</c>/<c>networksetup</c>; Windows uses the per-user
/// WinINET registry values that browsers and most desktop apps honour.
/// </summary>
public interface ISystemProxyStore
{
    ProxyState CurrentState { get; }

    void Apply(ProxyState state);

    void Clear();
}

/// <summary>
/// System proxy target: state lives in the WinINET registry instead of a file.
/// </summary>
public static class SystemProxy
{
    public sealed record Endpoint(string Host, string Port);

    public sealed record Endpoints(Endpoint? Web, Endpoint? Secure, Endpoint? Socks, IReadOnlyList<string> BypassDomains);

    // MARK: - Normalization

    /// <summary>
    /// The state the system proxy carries once <paramref name="state"/> has been
    /// applied; used for profile matching (alias detection) and `test`.
    /// Credentials are dropped because WinINET stores no credentials, and the
    /// secure endpoint is reported as http because that is how the URL is rebuilt
    /// from a host/port pair.
    /// </summary>
    public static ProxyState ExpectedState(ProxyState state)
    {
        var endpoints = EndpointsFrom(state);

        return new ProxyState
        {
            HttpProxy = endpoints.Web is null ? "" : Url("http", endpoints.Web),
            HttpsProxy = endpoints.Secure is null ? "" : Url("http", endpoints.Secure),
            Socks5Proxy = endpoints.Socks is null ? "" : Url("socks5", endpoints.Socks),
            NoProxy = string.Join(",", endpoints.BypassDomains),
        };
    }

    public static Endpoints EndpointsFrom(ProxyState state)
    {
        static Endpoint? Endpoint(string proxyUrl)
        {
            var parts = ProxyUrl.Parse(proxyUrl);
            return parts is null ? null : new Endpoint(parts.Host, parts.Port);
        }

        return new Endpoints(
            Endpoint(state.HttpProxy),
            Endpoint(state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy),
            Endpoint(state.Socks5Proxy),
            BypassDomainList(state.NoProxy));
    }

    private static string Url(string scheme, Endpoint endpoint) =>
        ProxyUrl.Build(scheme, endpoint.Host, endpoint.Port.Length == 0 ? ProxyUrl.DefaultPort(scheme) : endpoint.Port);

    /// <summary>Splits a <c>no_proxy</c> value into entries, accepting commas and semicolons.</summary>
    public static IReadOnlyList<string> BypassDomainList(string noProxy) =>
        noProxy
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(domain => domain.Trim())
            .Where(domain => domain.Length > 0)
            .ToList();

    // MARK: - WinINET ProxyServer encoding

    /// <summary>
    /// The state that should actually be stored when applying
    /// <paramref name="desired"/>: its endpoints, plus its bypass list if it
    /// declares one.
    /// </summary>
    /// <remarks>
    /// A profile that says nothing about bypassing must not wipe a list that
    /// belongs to the OS or the proxy client — on Windows that list routinely
    /// carries entries no profile knows about, such as <c>&lt;local&gt;</c>, and
    /// clearing them would silently route local traffic through the proxy.
    /// Profile matching already tolerates extra entries, so keeping them leaves
    /// the two in agreement.
    /// </remarks>
    public static ProxyState EffectivelyApplied(ProxyState desired, ProxyState existing) => new()
    {
        HttpProxy = desired.HttpProxy,
        HttpsProxy = desired.HttpsProxy,
        Socks5Proxy = desired.Socks5Proxy,
        NoProxy = desired.NoProxy.Length > 0 ? desired.NoProxy : existing.NoProxy,
    };

    /// <summary>
    /// Encodes endpoints the way the Internet Options dialog does. An identical
    /// web/secure pair with no SOCKS entry uses the single <c>host:port</c> form,
    /// which is what proxy clients like Clash write and rewrite; anything else
    /// uses the per-protocol form.
    /// </summary>
    public static string EncodeProxyServer(Endpoints endpoints)
    {
        if (endpoints.Web is not null
            && endpoints.Secure is not null
            && endpoints.Web == endpoints.Secure
            && endpoints.Socks is null)
        {
            return $"{endpoints.Web.Host}:{endpoints.Web.Port}";
        }

        var parts = new List<string>();
        if (endpoints.Web is not null)
        {
            parts.Add($"http={endpoints.Web.Host}:{endpoints.Web.Port}");
        }
        if (endpoints.Secure is not null)
        {
            parts.Add($"https={endpoints.Secure.Host}:{endpoints.Secure.Port}");
        }
        if (endpoints.Socks is not null)
        {
            parts.Add($"socks={endpoints.Socks.Host}:{endpoints.Socks.Port}");
        }

        return string.Join(";", parts);
    }

    /// <summary>Decodes a WinINET <c>ProxyServer</c> value into enabled endpoints.</summary>
    public static Endpoints DecodeProxyServer(string proxyServer, IReadOnlyList<string> bypassDomains)
    {
        Endpoint? web = null;
        Endpoint? secure = null;
        Endpoint? socks = null;

        if (proxyServer.Contains('=', StringComparison.Ordinal))
        {
            foreach (var entry in proxyServer.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = entry.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                var protocol = entry[..separator].Trim().ToLowerInvariant();
                var value = entry[(separator + 1)..].Trim();
                var endpoint = ParseHostPort(value);
                if (endpoint is null)
                {
                    continue;
                }

                switch (protocol)
                {
                    // A portless entry means the protocol default; filling it in
                    // here keeps the read-back identical to the projected
                    // expectation, which is what profile matching compares.
                    case "http": web = WithDefaultPort(endpoint, "http"); break;
                    case "https": secure = WithDefaultPort(endpoint, "https"); break;
                    case "socks" or "socks5": socks = WithDefaultPort(endpoint, "socks5"); break;
                }
            }
        }
        else
        {
            // The single-field form applies to web and secure traffic; the
            // Internet Options dialog does not use it for SOCKS.
            var endpoint = ParseHostPort(proxyServer.Trim());
            web = endpoint is null ? null : WithDefaultPort(endpoint, "http");
            secure = web;
        }

        return new Endpoints(web, secure, socks, bypassDomains);
    }

    private static Endpoint WithDefaultPort(Endpoint endpoint, string scheme) =>
        endpoint.Port.Length == 0 ? endpoint with { Port = ProxyUrl.DefaultPort(scheme) } : endpoint;

    private static Endpoint? ParseHostPort(string value)
    {
        if (value.Length == 0)
        {
            return null;
        }

        // Accept a bracketed IPv6 literal, which contains colons of its own.
        if (value.StartsWith('['))
        {
            var closing = value.IndexOf(']');
            if (closing < 0)
            {
                return null;
            }
            var v6Host = value[1..closing];
            var v6Port = closing + 1 < value.Length && value[closing + 1] == ':'
                ? value[(closing + 2)..]
                : "";
            return new Endpoint(v6Host, v6Port.Length == 0 ? "80" : v6Port);
        }

        var separator = value.LastIndexOf(':');
        if (separator < 0)
        {
            // No port means the protocol default, which differs per protocol; the
            // caller knows the protocol, so leave it blank rather than guessing,
            // and let ProxyUrl.DefaultPort fill it in on the way out.
            return value.Length == 0 ? null : new Endpoint(value, "");
        }

        var host = value[..separator];
        var port = value[(separator + 1)..];
        if (host.Length == 0)
        {
            return null;
        }

        return new Endpoint(host, port);
    }
}

/// <summary>
/// The real WinINET-backed store: per-user registry values under
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings</c>.
/// </summary>
public sealed class WinInetSystemProxyStore : ISystemProxyStore
{
    private const string InternetSettingsPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    private const string ProxyEnableValue = "ProxyEnable";

    private const string ProxyServerValue = "ProxyServer";

    private const string ProxyOverrideValue = "ProxyOverride";

    public ProxyState CurrentState
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsPath);
            if (key is null)
            {
                return ProxyState.Empty;
            }

            var enabled = key.GetValue(ProxyEnableValue) is int flag && flag != 0;
            if (!enabled)
            {
                return ProxyState.Empty;
            }

            var proxyServer = key.GetValue(ProxyServerValue) as string ?? "";
            var overrides = key.GetValue(ProxyOverrideValue) as string ?? "";
            var endpoints = SystemProxy.DecodeProxyServer(proxyServer, SystemProxy.BypassDomainList(overrides));

            return new ProxyState
            {
                HttpProxy = endpoints.Web is null ? "" : BuildUrl("http", endpoints.Web),
                HttpsProxy = endpoints.Secure is null ? "" : BuildUrl("http", endpoints.Secure),
                Socks5Proxy = endpoints.Socks is null ? "" : BuildUrl("socks5", endpoints.Socks),
                NoProxy = string.Join(",", endpoints.BypassDomains),
            };
        }
    }

    public void Apply(ProxyState state)
    {
        // Resolve against what is already there so a profile with no bypass list
        // leaves the existing one in place.
        var effective = SystemProxy.EffectivelyApplied(state, CurrentState);
        var endpoints = SystemProxy.EndpointsFrom(effective);

        if (endpoints.Web is null && endpoints.Secure is null && endpoints.Socks is null)
        {
            Clear();
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(InternetSettingsPath)
            ?? throw new ProxyEngineException("Failed to open the WinINET proxy registry key for writing.");

        key.SetValue(ProxyServerValue, SystemProxy.EncodeProxyServer(endpoints), RegistryValueKind.String);
        key.SetValue(ProxyEnableValue, 1, RegistryValueKind.DWord);
        key.SetValue(
            ProxyOverrideValue,
            string.Join(";", endpoints.BypassDomains),
            RegistryValueKind.String);

        NotifySettingsChanged();
    }

    /// <summary>
    /// Disables the proxy but keeps <c>ProxyServer</c>/<c>ProxyOverride</c>
    /// stored, which is what unchecking the checkbox in Internet Options does.
    /// </summary>
    public void Clear()
    {
        using var key = Registry.CurrentUser.CreateSubKey(InternetSettingsPath)
            ?? throw new ProxyEngineException("Failed to open the WinINET proxy registry key for writing.");

        key.SetValue(ProxyEnableValue, 0, RegistryValueKind.DWord);
        NotifySettingsChanged();
    }

    private static string BuildUrl(string scheme, SystemProxy.Endpoint endpoint) =>
        ProxyUrl.Build(scheme, endpoint.Host, endpoint.Port.Length == 0 ? ProxyUrl.DefaultPort(scheme) : endpoint.Port);

    /// <summary>
    /// Writing the registry is not enough: WinINET caches the settings per
    /// process, so live consumers need the three option notifications, and
    /// non-WinINET apps that watch for shell changes need the broadcast.
    /// </summary>
    private static void NotifySettingsChanged()
    {
        NativeMethods.InternetSetOption(IntPtr.Zero, NativeMethods.InternetOptionSettingsChanged, IntPtr.Zero, 0);
        NativeMethods.InternetSetOption(IntPtr.Zero, NativeMethods.InternetOptionRefresh, IntPtr.Zero, 0);
        NativeMethods.InternetSetOption(IntPtr.Zero, NativeMethods.InternetOptionProxySettingsChanged, IntPtr.Zero, 0);
        EnvironmentBroadcast.Notify();
    }
}

/// <summary>In-memory stand-in for <see cref="WinInetSystemProxyStore"/>.</summary>
public sealed class InMemorySystemProxyStore : ISystemProxyStore
{
    public ProxyState CurrentState { get; private set; } = ProxyState.Empty;

    public void Apply(ProxyState state)
    {
        // The same resolution the real store performs, so the double models the
        // "keep the existing bypass list" behaviour rather than diverging from it.
        var effective = SystemProxy.EffectivelyApplied(state, CurrentState);
        CurrentState = SystemProxy.ExpectedState(effective);
    }

    public void Clear() => CurrentState = ProxyState.Empty;
}

/// <summary>
/// Tells the shell and running applications that the environment changed.
/// </summary>
public static class EnvironmentBroadcast
{
    /// <summary>
    /// Newly launched processes pick up new user environment variables only if
    /// their parent (usually explorer.exe) re-reads the environment, and that
    /// happens in response to this broadcast. Processes that are already running
    /// keep their inherited block and will not see the change.
    /// </summary>
    public static void Notify()
    {
        NativeMethods.SendMessageTimeout(
            NativeMethods.HwndBroadcast,
            NativeMethods.WmSettingChange,
            IntPtr.Zero,
            "Environment",
            NativeMethods.SmtoAbortIfHung | NativeMethods.SmtoNormal,
            1000,
            out _);
    }
}
