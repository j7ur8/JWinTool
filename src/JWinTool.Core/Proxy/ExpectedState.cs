namespace JWinTool.Core.Proxy;

/// <summary>
/// Builds the state a target should carry for a given profile ("expected" mode)
/// and diffs it against the current state. Each handler's expectation is a model
/// of what its own writer produces, which is what makes comparison stable even
/// though the first write restructures the file.
/// </summary>
public static class ExpectedState
{
    public static bool HasAnyProxyState(ProxyState state)
    {
        var normalized = ProxyDisplay.NormalizeComparableState(state);
        return Enum.GetValues<ProxyStateKey>().Any(key => normalized[key].Length > 0);
    }

    public static List<(ProxyStateKey Key, string Actual, string Expected)> Diff(ProxyState actual, ProxyState expected)
    {
        var normalizedActual = ProxyDisplay.NormalizeComparableState(actual);
        var normalizedExpected = ProxyDisplay.NormalizeComparableState(expected);

        var mismatches = new List<(ProxyStateKey, string, string)>();
        foreach (var key in Enum.GetValues<ProxyStateKey>())
        {
            if (normalizedActual[key] != normalizedExpected[key])
            {
                mismatches.Add((key, normalizedActual[key], normalizedExpected[key]));
            }
        }
        return mismatches;
    }

    /// <summary>
    /// Target-aware comparison, used by the dashboard alias and by `test`.
    /// <para>
    /// Only the system proxy is relaxed, for the same reason as on macOS: the OS
    /// and whichever client flips the system proxy inject their own bypass
    /// domains, so a profile only has to have its own entries honoured instead of
    /// matching the list exactly. Endpoints stay exact.
    /// </para>
    /// </summary>
    public static List<(ProxyStateKey Key, string Actual, string Expected)> Diff(
        ProxyTargetDefinition target,
        ProxyState actual,
        ProxyState expected)
    {
        var mismatches = Diff(actual, expected);
        if (target.Expected != "system-proxy")
        {
            return mismatches;
        }

        return mismatches
            .Where(mismatch => mismatch.Key != ProxyStateKey.NoProxy
                || !BypassDomainsHonored(actual.NoProxy, expected.NoProxy))
            .ToList();
    }

    /// <summary>
    /// True when every bypass domain the profile asks for is present in the
    /// system list. Profiles without <c>no_proxy</c> match any list because they
    /// say nothing about bypassing, and extra entries are ignored because the OS
    /// and the proxy client own them.
    /// </summary>
    public static bool BypassDomainsHonored(string actual, string expected)
    {
        var expectedDomains = SystemProxy.BypassDomainList(expected)
            .Select(domain => domain.ToLowerInvariant())
            .ToList();
        if (expectedDomains.Count == 0)
        {
            return true;
        }

        var actualDomains = SystemProxy.BypassDomainList(actual)
            .Select(domain => domain.ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

        return expectedDomains.All(actualDomains.Contains);
    }

    public static ProxyState Build(ProxyTargetDefinition target, ProxyState state) => target.Expected switch
    {
        "single-url" => SingleUrl(state),
        "wget" => Wget(state),
        "maven" => MavenSettings.ExpectedState(state),
        "gradle" => Gradle(state),
        "conda" => CondaConfig.ExpectedState(state),
        "docker" => DockerJsonConfig.ExpectedState(state),
        "system-proxy" => SystemProxy.ExpectedState(state),

        // The environment-shaped targets all project the profile the same way;
        // they differ only in where the values are written.
        "env-vars" or "ps-profile" or "go" or "zsh" => FullEnvironment(state),

        _ => HttpHttps(state),
    };

    public static ProxyState HttpHttps(ProxyState state) => new()
    {
        HttpProxy = state.HttpProxy,
        HttpsProxy = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy,
    };

    /// <summary>Targets that resolve to a single URL (curl, pip, nuget).</summary>
    public static ProxyState SingleUrl(ProxyState state)
    {
        var proxyUrl = ProxyUrl.Pick(state);
        return new ProxyState
        {
            HttpProxy = proxyUrl,
            HttpsProxy = proxyUrl,
            Socks5Proxy = proxyUrl.StartsWith("socks5", StringComparison.Ordinal) ? proxyUrl : "",
        };
    }

    public static ProxyState Wget(ProxyState state)
    {
        var proxyUrl = ProxyUrl.Pick(state);
        return new ProxyState
        {
            HttpProxy = state.HttpProxy.Length == 0 ? proxyUrl : state.HttpProxy,
            HttpsProxy = state.HttpsProxy.Length == 0
                ? (state.HttpProxy.Length == 0 ? proxyUrl : state.HttpProxy)
                : state.HttpsProxy,
        };
    }

    /// <summary>Full environment projection: every one of the four values is carried.</summary>
    public static ProxyState FullEnvironment(ProxyState state) => new()
    {
        HttpProxy = state.HttpProxy,
        HttpsProxy = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy,
        Socks5Proxy = state.Socks5Proxy,
        NoProxy = state.NoProxy,
    };

    public static ProxyState Gradle(ProxyState state)
    {
        var entries = GradleProxy.ProxyEntries(state);
        var content = IniDocument.UpsertKeys("", entries, removeEmpty: true);
        return GradleProxy.CurrentState(IniDocument.Parse(content));
    }
}

/// <summary>Gradle <c>gradle.properties</c> <c>systemProp</c> mapping (<c>ini-root</c> + gradle modes).</summary>
public static class GradleProxy
{
    public static ProxyState CurrentState(IniDocument document)
    {
        string Read(string key) => document.ValueForKey(key) ?? "";

        var httpHost = Read("systemProp.http.proxyHost");
        var httpPort = Read("systemProp.http.proxyPort");
        var httpUser = Read("systemProp.http.proxyUser");
        var httpPassword = Read("systemProp.http.proxyPassword");
        var httpsHost = Read("systemProp.https.proxyHost");
        var httpsPort = Read("systemProp.https.proxyPort");
        var httpsUser = Read("systemProp.https.proxyUser");
        var httpsPassword = Read("systemProp.https.proxyPassword");
        var socksHost = Read("systemProp.socksProxyHost");
        var socksPort = Read("systemProp.socksProxyPort");

        var socksUser = Read("systemProp.java.net.socks.username");
        if (socksUser.Length == 0)
        {
            socksUser = Read("systemProp.socksProxyUser");
        }

        var socksPassword = Read("systemProp.java.net.socks.password");
        if (socksPassword.Length == 0)
        {
            socksPassword = Read("systemProp.socksProxyPassword");
        }

        var nonProxyHosts = Read("systemProp.http.nonProxyHosts");
        if (nonProxyHosts.Length == 0)
        {
            nonProxyHosts = Read("systemProp.https.nonProxyHosts");
        }

        return new ProxyState
        {
            HttpProxy = httpHost.Length == 0
                ? ""
                : ProxyUrl.Build("http", httpHost, httpPort.Length == 0 ? "80" : httpPort, httpUser, httpPassword),
            HttpsProxy = httpsHost.Length == 0
                ? ""
                : ProxyUrl.Build("https", httpsHost, httpsPort.Length == 0 ? "443" : httpsPort, httpsUser, httpsPassword),
            Socks5Proxy = socksHost.Length == 0
                ? ""
                : ProxyUrl.Build("socks5", socksHost, socksPort.Length == 0 ? "1080" : socksPort, socksUser, socksPassword),
            NoProxy = ParseNoProxyHosts(nonProxyHosts),
        };
    }

    public static List<(string Key, string Value)> ProxyEntries(ProxyState state)
    {
        var httpProxy = ProxyUrl.Parse(state.HttpProxy);
        var httpsProxy = ProxyUrl.Parse(state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy);
        var socksProxy = ProxyUrl.Parse(state.Socks5Proxy);
        var nonProxyHosts = FormatNoProxyHosts(state.NoProxy);

        return
        [
            ("systemProp.http.proxyHost", httpProxy?.Host ?? ""),
            ("systemProp.http.proxyPort", httpProxy?.Port ?? ""),
            ("systemProp.http.proxyUser", httpProxy?.Username ?? ""),
            ("systemProp.http.proxyPassword", httpProxy?.Password ?? ""),
            ("systemProp.https.proxyHost", httpsProxy?.Host ?? ""),
            ("systemProp.https.proxyPort", httpsProxy?.Port ?? ""),
            ("systemProp.https.proxyUser", httpsProxy?.Username ?? ""),
            ("systemProp.https.proxyPassword", httpsProxy?.Password ?? ""),
            ("systemProp.socksProxyHost", socksProxy?.Host ?? ""),
            ("systemProp.socksProxyPort", socksProxy?.Port ?? ""),
            ("systemProp.java.net.socks.username", socksProxy?.Username ?? ""),
            ("systemProp.java.net.socks.password", socksProxy?.Password ?? ""),
            ("systemProp.http.nonProxyHosts", nonProxyHosts),
            ("systemProp.https.nonProxyHosts", nonProxyHosts),
        ];
    }

    /// <summary>Gradle's <c>nonProxyHosts</c> is a '|'-separated pattern list.</summary>
    public static string FormatNoProxyHosts(string noProxy) =>
        string.Join("|", noProxy
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(host => host.Trim())
            .Where(host => host.Length > 0));

    public static string ParseNoProxyHosts(string nonProxyHosts) =>
        string.Join(",", nonProxyHosts
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(host => host.Trim())
            .Where(host => host.Length > 0));
}

/// <summary>Wget <c>~/.wgetrc</c> current-state reading (<c>ini-root</c> + wget mode).</summary>
public static class WgetProxy
{
    public static ProxyState CurrentState(IniDocument document)
    {
        var useProxy = (document.ValueForKey("use_proxy") ?? "").ToLowerInvariant();
        if (useProxy == "off")
        {
            // `use_proxy = off` is a complete absence of proxy state, not an empty
            // pair of values: wget ignores the URLs entirely in that case.
            return ProxyState.Empty;
        }

        return new ProxyState
        {
            HttpProxy = document.ValueForKey("http_proxy") ?? "",
            HttpsProxy = document.ValueForKey("https_proxy") ?? "",
            Socks5Proxy = "",
        };
    }
}
