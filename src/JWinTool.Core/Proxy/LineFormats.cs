using System.Text.RegularExpressions;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Line-based <c>KEY=value</c> formats: Go env files and <c>.yarnrc</c>
/// (<c>key "value"</c>), ported from the jpmanager line handlers. Lines that are
/// not managed keys pass through byte-for-byte, so comments and hand-written
/// entries survive.
/// </summary>
public static partial class LineFormats
{
    [GeneratedRegex(@"^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex GoEnvLineRegex();

    [GeneratedRegex(@"^(\S+)\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex YarnRcLineRegex();

    public static string StripMatchingQuotes(string value)
    {
        var trimmed = value.Trim();

        if (trimmed.Length >= 2
            && ((trimmed.StartsWith('"') && trimmed.EndsWith('"'))
                || (trimmed.StartsWith('\'') && trimmed.EndsWith('\''))))
        {
            return trimmed[1..^1].Replace("\\\"", "\"");
        }

        return trimmed;
    }

    public static string QuoteJson(string value)
    {
        var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }

    public static string Normalize(string value) => ProxyDisplay.NormalizeValue(value);

    private static string ReadLineValue(
        string content,
        string key,
        Func<string, (string Key, string Value)?> parseLine)
    {
        var lines = SplitLines(content);
        // Last match wins: these files are read by tools that honour the final
        // assignment, so a stale earlier line must not shadow the live one.
        for (var index = lines.Length - 1; index >= 0; index--)
        {
            var parsed = parseLine(lines[index]);
            if (parsed is null || parsed.Value.Key != key)
            {
                continue;
            }
            return Normalize(parsed.Value.Value);
        }
        return "";
    }

    private static string UpsertLineEntries(
        string content,
        IEnumerable<(string Key, string Value)> entries,
        Func<string, (string Key, string Value)?> parseLine,
        Func<string, string, string> formatEntry)
    {
        var entryList = entries.ToList();
        var managedKeys = entryList.Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

        var preservedLines = SplitLines(content)
            .Where(line =>
            {
                var parsed = parseLine(line);
                return parsed is null || !managedKeys.Contains(parsed.Value.Key);
            })
            .ToList();

        while (preservedLines.Count > 0 && preservedLines[^1].Length == 0)
        {
            preservedLines.RemoveAt(preservedLines.Count - 1);
        }

        var nextLines = preservedLines
            .Concat(entryList
                .Where(entry => entry.Value.Length > 0)
                .Select(entry => formatEntry(entry.Key, entry.Value)))
            .ToList();

        return nextLines.Count == 0 ? "" : string.Join("\n", nextLines) + "\n";
    }

    private static string[] SplitLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    // MARK: - Go env

    public static (string Key, string Value)? ParseGoEnvLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#'))
        {
            return null;
        }

        var match = GoEnvLineRegex().Match(line);
        if (!match.Success)
        {
            return null;
        }

        return (match.Groups[1].Value, StripMatchingQuotes(match.Groups[2].Value));
    }

    public static string ReadGoEnvKey(string content, string key) =>
        ReadLineValue(content, key, ParseGoEnvLine);

    public static string QuoteGoEnvValue(string value) =>
        value.Any(character => character is ' ' or '\t') ? QuoteJson(value) : value;

    public static string UpsertGoEnvKeys(string content, IEnumerable<(string Key, string Value)> entries) =>
        UpsertLineEntries(
            content,
            entries,
            ParseGoEnvLine,
            (key, value) => $"{key}={QuoteGoEnvValue(value)}");

    // MARK: - YarnRC

    public static (string Key, string Value)? ParseYarnRcLine(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#'))
        {
            return null;
        }

        var match = YarnRcLineRegex().Match(trimmed);
        if (!match.Success)
        {
            return null;
        }

        return (match.Groups[1].Value, StripMatchingQuotes(match.Groups[2].Value));
    }

    public static string ReadYarnRcKey(string content, string key) =>
        ReadLineValue(content, key, ParseYarnRcLine);

    public static string UpsertYarnRcKeys(string content, IEnumerable<(string Key, string Value)> entries) =>
        UpsertLineEntries(
            content,
            entries,
            ParseYarnRcLine,
            (key, value) => $"{key} {QuoteJson(value)}");
}
