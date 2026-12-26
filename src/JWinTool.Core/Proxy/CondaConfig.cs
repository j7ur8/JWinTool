using System.Text.RegularExpressions;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Conda <c>.condarc</c> <c>proxy_servers</c> section management
/// (<c>condarc-proxy-servers</c> handler). The section is manipulated line by
/// line so the rest of the YAML file is preserved verbatim.
/// </summary>
public static partial class CondaConfig
{
    /// <summary>Trailing comment, not anchored to the start: the value itself comes first.</summary>
    [GeneratedRegex(@"\s+#.*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingCommentRegex();

    [GeneratedRegex(@"^(\s*)proxy_servers\s*:\s*(?:#.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex SectionHeaderRegex();

    [GeneratedRegex(@"^\s*([^:]+?)\s*:\s*(.*?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex EntryRegex();

    // MARK: - Reading

    public static string ParseCondaScalar(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return "";
        }

        return LineFormats.StripMatchingQuotes(TrailingCommentRegex().Replace(trimmed, ""));
    }

    public static Dictionary<string, string> ReadProxyEntries(string content)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        var inProxySection = false;
        var sectionIndent = 0;

        foreach (var line in SplitLines(content))
        {
            var trimmed = line.Trim();

            if (!inProxySection)
            {
                var header = SectionHeaderRegex().Match(line);
                if (header.Success)
                {
                    inProxySection = true;
                    sectionIndent = header.Groups[1].Value.Length;
                }
                continue;
            }

            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var currentIndent = LeadingWhitespaceCount(line);
            if (currentIndent <= sectionIndent)
            {
                break;
            }

            var match = EntryRegex().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var key = LineFormats.StripMatchingQuotes(match.Groups[1].Value.Trim());
            entries[key] = ParseCondaScalar(match.Groups[2].Value);
        }

        return entries;
    }

    public static ProxyState CurrentState(string content)
    {
        var entries = ReadProxyEntries(content);

        return new ProxyState
        {
            HttpProxy = ProxyDisplay.NormalizeValue(entries.GetValueOrDefault("http", "")),
            HttpsProxy = ProxyDisplay.NormalizeValue(entries.GetValueOrDefault("https", "")),
            Socks5Proxy = ProxyDisplay.NormalizeValue(entries.GetValueOrDefault("socks5", "")),
            NoProxy = "",
        };
    }

    // MARK: - Writing

    public static List<(string Key, string Value)> BuildProxyEntries(ProxyState state)
    {
        var fallback = ProxyUrl.Pick(state);
        var https = state.HttpsProxy.Length > 0
            ? state.HttpsProxy
            : state.HttpProxy.Length > 0
                ? state.HttpProxy
                : fallback;

        return
        [
            ("http", state.HttpProxy.Length == 0 ? fallback : state.HttpProxy),
            ("https", https),
            ("socks5", state.Socks5Proxy),
        ];
    }

    public static string Upsert(string content, ProxyState state)
    {
        var entries = BuildProxyEntries(state);
        var nextLines = new List<string>();
        var inProxySection = false;
        var sectionIndent = 0;

        foreach (var line in SplitLines(content))
        {
            var trimmed = line.Trim();

            if (!inProxySection)
            {
                var header = SectionHeaderRegex().Match(line);
                if (header.Success)
                {
                    inProxySection = true;
                    sectionIndent = header.Groups[1].Value.Length;
                    continue;
                }

                nextLines.Add(line);
                continue;
            }

            if (trimmed.Length == 0)
            {
                continue;
            }

            var currentIndent = LeadingWhitespaceCount(line);
            if (trimmed.StartsWith('#') && currentIndent > sectionIndent)
            {
                continue;
            }

            if (currentIndent <= sectionIndent)
            {
                inProxySection = false;
                nextLines.Add(line);
            }
        }

        while (nextLines.Count > 0 && nextLines[^1].Length == 0)
        {
            nextLines.RemoveAt(nextLines.Count - 1);
        }

        var nonEmptyEntries = entries.Where(entry => entry.Value.Length > 0).ToList();
        if (nonEmptyEntries.Count > 0)
        {
            if (nextLines.Count > 0)
            {
                nextLines.Add("");
            }

            nextLines.Add("proxy_servers:");
            foreach (var (key, value) in nonEmptyEntries)
            {
                nextLines.Add($"  {key}: {LineFormats.QuoteJson(value)}");
            }
        }

        return nextLines.Count == 0 ? "" : string.Join("\n", nextLines) + "\n";
    }

    public static ProxyState ExpectedState(ProxyState state) => CurrentState(Upsert("", state));

    // MARK: - Helpers

    private static string[] SplitLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>
    /// Counts leading whitespace characters. Tabs count as one unit, matching the
    /// <c>(\s*)</c> capture used for the section indent; counting only spaces (as
    /// the macOS original did) mis-measured tab-indented files and made the whole
    /// section read as empty.
    /// </summary>
    private static int LeadingWhitespaceCount(string line)
    {
        var count = 0;
        while (count < line.Length && char.IsWhiteSpace(line[count]))
        {
            count++;
        }
        return count;
    }
}
