namespace JWinTool.Core.Proxy;

/// <summary>
/// Evaluates the <c>read</c>/<c>write</c>/<c>clear</c> expressions declared in
/// target definitions, ported from the jpmanager expression helpers.
/// </summary>
public static class ProxyExpressions
{
    public static string Evaluate(string expression, ProxyState state)
    {
        if (expression.Length == 0)
        {
            return "";
        }

        return expression switch
        {
            "http_proxy" => state.HttpProxy,
            "https_proxy" => state.HttpsProxy,
            "socks5_proxy" => state.Socks5Proxy,
            "no_proxy" => state.NoProxy,
            "https_or_http" => state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy,
            "http_or_pick" => state.HttpProxy.Length == 0 ? ProxyUrl.Pick(state) : state.HttpProxy,
            "https_or_http_or_pick" => state.HttpsProxy.Length > 0
                ? state.HttpsProxy
                : state.HttpProxy.Length == 0 ? ProxyUrl.Pick(state) : state.HttpProxy,
            "pick_proxy" => ProxyUrl.Pick(state),

            // Anything else is a literal: that is how `use_proxy: on` and the
            // empty-string clears in the target definitions work.
            _ => expression,
        };
    }

    /// <summary>
    /// <c>write</c>/<c>clear</c> declared as a mapping <c>{ fileKey: expression }</c>,
    /// kept in declaration order so file output is deterministic.
    /// </summary>
    public static List<(string Key, string Value)> BuildEntriesFromMap(MiniYaml.Value? map, ProxyState state)
    {
        var entries = map?.MappingValue;
        if (entries is null)
        {
            return [];
        }

        return entries
            .Select(entry => (entry.Key, Evaluate(entry.Value.ScalarValue ?? "", state)))
            .ToList();
    }

    /// <summary><c>write</c>/<c>clear</c> declared as a sequence of <c>{ section, key, value }</c>.</summary>
    public static List<(string Section, string Key, string Expression)> SectionEntries(MiniYaml.Value? value)
    {
        var items = value?.SequenceValue;
        if (items is null)
        {
            return [];
        }

        var entries = new List<(string, string, string)>();
        foreach (var item in items)
        {
            var section = item.String("section");
            var key = item.String("key");
            if (section is null || key is null)
            {
                continue;
            }

            entries.Add((section, key, item.String("value") ?? ""));
        }

        return entries;
    }

    public static ProxyState BuildStateFromSingleProxyUrl(string proxyUrl)
    {
        var normalized = ProxyDisplay.NormalizeValue(proxyUrl);
        return new ProxyState
        {
            HttpProxy = normalized,
            HttpsProxy = normalized,
            Socks5Proxy = normalized.StartsWith("socks5", StringComparison.Ordinal) ? normalized : "",
            NoProxy = "",
        };
    }

    /// <summary><c>read</c> declared as <c>{ stateKey: fileKey }</c> or <c>{ proxy: fileKey }</c>.</summary>
    public static ProxyState StateFromRootReadMap(IniDocument document, MiniYaml.Value? readMap)
    {
        var proxyKey = readMap?.String("proxy");
        if (proxyKey is not null)
        {
            return BuildStateFromSingleProxyUrl(document.ValueForKey(proxyKey) ?? "");
        }

        var state = ProxyState.Empty;
        if (readMap?.String("http_proxy") is { } httpKey)
        {
            state.HttpProxy = document.ValueForKey(httpKey) ?? "";
        }
        if (readMap?.String("https_proxy") is { } httpsKey)
        {
            state.HttpsProxy = document.ValueForKey(httpsKey) ?? "";
        }
        if (readMap?.String("socks5_proxy") is { } socksKey)
        {
            state.Socks5Proxy = document.ValueForKey(socksKey) ?? "";
        }
        if (readMap?.String("no_proxy") is { } noProxyKey)
        {
            state.NoProxy = document.ValueForKey(noProxyKey) ?? "";
        }
        return state;
    }

    /// <summary><c>read</c> declared as <c>{ stateKey: { section, key } }</c> or <c>{ proxy: { section, key } }</c>.</summary>
    public static ProxyState StateFromSectionReadMap(IniDocument document, MiniYaml.Value? readMap)
    {
        var proxyRef = readMap?["proxy"];
        if (proxyRef is not null)
        {
            return BuildStateFromSingleProxyUrl(
                document.ValueForSection(proxyRef.String("section") ?? "", proxyRef.String("key") ?? "") ?? "");
        }

        string Read(string stateKey)
        {
            var reference = readMap?[stateKey];
            if (reference is null)
            {
                return "";
            }

            return document.ValueForSection(
                reference.String("section") ?? "",
                reference.String("key") ?? "") ?? "";
        }

        return new ProxyState
        {
            HttpProxy = Read("http_proxy"),
            HttpsProxy = Read("https_proxy"),
            Socks5Proxy = Read("socks5_proxy"),
            NoProxy = Read("no_proxy"),
        };
    }

    /// <summary>Applies a sequence of section entries to INI content.</summary>
    public static string ApplyIniSectionEntries(
        string content,
        IEnumerable<(string Section, string Key, string Expression)> entries,
        ProxyState state,
        bool removeEmpty)
    {
        var next = content;
        foreach (var (section, key, expression) in entries)
        {
            next = IniDocument.UpsertSectionKeys(
                next,
                section,
                [(key, Evaluate(expression, state))],
                removeEmpty);
        }
        return next;
    }
}
