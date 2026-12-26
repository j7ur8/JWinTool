using System.Text.Json.Serialization;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Shared user-facing error for the proxy engine. The CLI boundary prints
/// <see cref="Exception.Message"/> to stderr and exits with <see cref="ExitCode"/>.
/// </summary>
public sealed class ProxyEngineException : Exception
{
    public ProxyEngineException(string message, string usage = "", int exitCode = 1)
        : base(message)
    {
        Usage = usage;
        ExitCode = exitCode;
    }

    public string Usage { get; }

    public int ExitCode { get; }
}

/// <summary>
/// The four proxy settings a managed profile or target state carries. The JSON
/// names mirror the <c>*_proxy</c> keys used by the original jpmanager data
/// files so <c>~/.jpmanager</c> stays compatible.
/// </summary>
public sealed record ProxyState
{
    [JsonPropertyName("http_proxy")]
    public string HttpProxy { get; set; } = "";

    [JsonPropertyName("https_proxy")]
    public string HttpsProxy { get; set; } = "";

    [JsonPropertyName("socks5_proxy")]
    public string Socks5Proxy { get; set; } = "";

    [JsonPropertyName("no_proxy")]
    public string NoProxy { get; set; } = "";

    public static ProxyState Empty => new();

    public string this[ProxyStateKey key]
    {
        get => key switch
        {
            ProxyStateKey.HttpProxy => HttpProxy,
            ProxyStateKey.HttpsProxy => HttpsProxy,
            ProxyStateKey.Socks5Proxy => Socks5Proxy,
            ProxyStateKey.NoProxy => NoProxy,
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
        };
        set
        {
            switch (key)
            {
                case ProxyStateKey.HttpProxy: HttpProxy = value; break;
                case ProxyStateKey.HttpsProxy: HttpsProxy = value; break;
                case ProxyStateKey.Socks5Proxy: Socks5Proxy = value; break;
                case ProxyStateKey.NoProxy: NoProxy = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(key), key, null);
            }
        }
    }

    public ProxyState Copy() => new()
    {
        HttpProxy = HttpProxy,
        HttpsProxy = HttpsProxy,
        Socks5Proxy = Socks5Proxy,
        NoProxy = NoProxy,
    };
}

public enum ProxyStateKey
{
    HttpProxy,
    HttpsProxy,
    Socks5Proxy,
    NoProxy,
}

public static class ProxyStateKeyExtensions
{
    /// <summary>The <c>*_proxy</c> spelling used in data files and CLI output.</summary>
    public static string WireName(this ProxyStateKey key) => key switch
    {
        ProxyStateKey.HttpProxy => "http_proxy",
        ProxyStateKey.HttpsProxy => "https_proxy",
        ProxyStateKey.Socks5Proxy => "socks5_proxy",
        ProxyStateKey.NoProxy => "no_proxy",
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };
}

/// <summary>A saved proxy profile: a name plus the shared proxy state.</summary>
public sealed record ProxyProfile
{
    public string Name { get; set; } = "";

    public ProxyState State { get; set; } = ProxyState.Empty;

    public IReadOnlyDictionary<ProxyStateKey, string> StateValues() =>
        new Dictionary<ProxyStateKey, string>
        {
            [ProxyStateKey.HttpProxy] = State.HttpProxy,
            [ProxyStateKey.HttpsProxy] = State.HttpsProxy,
            [ProxyStateKey.Socks5Proxy] = State.Socks5Proxy,
            [ProxyStateKey.NoProxy] = State.NoProxy,
        };
}

public static class ProxyDisplay
{
    public static string NormalizeValue(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed is "null" or "undefined" or "None")
        {
            return "";
        }
        return trimmed;
    }

    public static ProxyState NormalizeComparableState(ProxyState state)
    {
        var normalized = ProxyState.Empty;
        foreach (var key in Enum.GetValues<ProxyStateKey>())
        {
            normalized[key] = NormalizeValue(state[key]);
        }
        return normalized;
    }

    /// <summary>
    /// Masks the credentials in a proxy URL while leaving the rest of the string
    /// byte-identical. Deliberately textual rather than <see cref="Uri"/>-based:
    /// real proxy URLs often carry unescaped passwords that <see cref="Uri"/>
    /// would reject or normalize away, and a normalized URL is no longer a
    /// faithful redaction of what is actually stored.
    /// </summary>
    public static string RedactProxyUrl(string proxyUrl)
    {
        var schemeEnd = proxyUrl.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0)
        {
            return proxyUrl;
        }

        var authorityStart = schemeEnd + 3;
        var authorityEnd = proxyUrl.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0)
        {
            authorityEnd = proxyUrl.Length;
        }

        // The last '@' before the authority ends is the credentials separator;
        // passwords legitimately contain '@'.
        var at = proxyUrl.LastIndexOf('@', authorityEnd - 1, authorityEnd - authorityStart);
        if (at < 0)
        {
            return proxyUrl;
        }

        var masked = proxyUrl.AsSpan(authorityStart, at - authorityStart).Contains(':')
            ? "****:****"
            : "****";

        return string.Concat(proxyUrl.AsSpan(0, authorityStart), masked, proxyUrl.AsSpan(at));
    }

    public static ProxyState RedactState(ProxyState state)
    {
        // Redact the *normalized* values, so a placeholder like "None" ends up
        // empty rather than being echoed back as a value.
        var normalized = NormalizeComparableState(state);

        return new ProxyState
        {
            HttpProxy = RedactProxyUrl(normalized.HttpProxy),
            HttpsProxy = RedactProxyUrl(normalized.HttpsProxy),
            Socks5Proxy = RedactProxyUrl(normalized.Socks5Proxy),
            NoProxy = normalized.NoProxy,
        };
    }

    public static string Describe(ProxyState state)
    {
        var display = RedactState(state);
        var parts = new List<string>();
        if (display.HttpProxy.Length > 0)
        {
            parts.Add($"http={display.HttpProxy}");
        }
        if (display.HttpsProxy.Length > 0)
        {
            parts.Add($"https={display.HttpsProxy}");
        }
        if (display.Socks5Proxy.Length > 0)
        {
            // The profile key is socks5_proxy, but everywhere it lands (user
            // environment, PowerShell profile, go env) the variable is named
            // ALL_PROXY. Surfacing that name lets a stray all_proxy seen in a
            // terminal be traced back to this field.
            parts.Add($"socks5(ALL_PROXY)={display.Socks5Proxy}");
        }
        if (display.NoProxy.Length > 0)
        {
            parts.Add($"no_proxy={display.NoProxy}");
        }
        return parts.Count == 0 ? "Not set" : string.Join(" | ", parts);
    }
}
