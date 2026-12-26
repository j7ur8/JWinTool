using System.Text.RegularExpressions;

namespace JWinTool.Core.Proxy;

/// <summary>
/// The per-user environment block (<c>HKCU\Environment</c>), which is the Windows
/// equivalent of the shared shell exports the macOS build writes into
/// <c>~/.zshrc</c>.
/// </summary>
/// <remarks>
/// Windows environment variable names are case-insensitive, so <c>HTTP_PROXY</c>
/// and <c>http_proxy</c> are the same variable and only one spelling can exist.
/// Uppercase is written because it is the spelling the Windows CRT matches
/// regardless of case, and it satisfies both the tools that ask for
/// <c>HTTP_PROXY</c> and those that ask for <c>http_proxy</c>.
/// </remarks>
public static class UserEnvVars
{
    public const string HttpProxyName = "HTTP_PROXY";

    public const string HttpsProxyName = "HTTPS_PROXY";

    public const string AllProxyName = "ALL_PROXY";

    public const string NoProxyName = "NO_PROXY";

    public static readonly string[] ManagedNames =
    [
        HttpProxyName,
        HttpsProxyName,
        AllProxyName,
        NoProxyName,
    ];

    public static ProxyState CurrentState(ProxyRegistryContext registry) => new()
    {
        HttpProxy = ProxyDisplay.NormalizeValue(registry.ReadEnvironmentVariable(HttpProxyName) ?? ""),
        HttpsProxy = ProxyDisplay.NormalizeValue(registry.ReadEnvironmentVariable(HttpsProxyName) ?? ""),
        Socks5Proxy = ProxyDisplay.NormalizeValue(registry.ReadEnvironmentVariable(AllProxyName) ?? ""),
        NoProxy = ProxyDisplay.NormalizeValue(registry.ReadEnvironmentVariable(NoProxyName) ?? ""),
    };

    public static void Apply(ProxyRegistryContext registry, ProxyState state)
    {
        var https = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy;

        WriteValue(registry, HttpProxyName, state.HttpProxy);
        WriteValue(registry, HttpsProxyName, https);
        WriteValue(registry, AllProxyName, state.Socks5Proxy);
        WriteValue(registry, NoProxyName, state.NoProxy);

        registry.NotifyEnvironmentChanged();
    }

    public static void Clear(ProxyRegistryContext registry)
    {
        foreach (var name in ManagedNames)
        {
            registry.WriteEnvironmentVariable(name, null);
        }

        registry.NotifyEnvironmentChanged();
    }

    /// <summary>
    /// The state the environment carries once <paramref name="state"/> is applied,
    /// including the https-falls-back-to-http rule.
    /// </summary>
    public static ProxyState ExpectedState(ProxyState state) => new()
    {
        HttpProxy = state.HttpProxy,
        HttpsProxy = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy,
        Socks5Proxy = state.Socks5Proxy,
        NoProxy = state.NoProxy,
    };

    private static void WriteValue(ProxyRegistryContext registry, string name, string value) =>
        registry.WriteEnvironmentVariable(name, value.Length == 0 ? null : value);
}

/// <summary>
/// PowerShell <c>$PROFILE</c> block management (<c>managed-ps-profile</c>
/// handler), the Windows counterpart of the zsh block: a marker-delimited region
/// this tool owns, whose surroundings are preserved byte for byte.
/// </summary>
public static partial class PsProfileFile
{
    public const string BlockStart = ProxyConstants.ShellManagedBlockStart;

    public const string BlockEnd = ProxyConstants.ShellManagedBlockEnd;

    [GeneratedRegex(@"^\$env:([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex AssignmentRegex();

    // MARK: - Block handling

    /// <summary>Reads the assignments inside the managed block.</summary>
    public static Dictionary<string, string> ReadManagedExports(string content)
    {
        var exports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var start = content.IndexOf(BlockStart, StringComparison.Ordinal);
        if (start < 0)
        {
            return exports;
        }

        var end = content.IndexOf(BlockEnd, start + BlockStart.Length, StringComparison.Ordinal);
        if (end < 0)
        {
            return exports;
        }

        // The body must be newline-bounded: `START\n(body)\nEND`.
        var bodyStart = start + BlockStart.Length;
        if (bodyStart >= content.Length || content[bodyStart] != '\n')
        {
            return exports;
        }

        if (end <= bodyStart || content[end - 1] != '\n')
        {
            return exports;
        }

        var body = content[bodyStart..(end - 1)];
        foreach (var rawLine in body.Split('\n'))
        {
            var match = AssignmentRegex().Match(rawLine.Trim());
            if (!match.Success)
            {
                continue;
            }

            exports[match.Groups[1].Value] = ParsePowerShellValue(match.Groups[2].Value);
        }

        return exports;
    }

    /// <summary>Finds an assignment anywhere in the file, ignoring the managed block.</summary>
    public static string ReadRawExport(string content, string key)
    {
        var lines = SplitLines(content);
        for (var index = lines.Length - 1; index >= 0; index--)
        {
            var match = AssignmentRegex().Match(lines[index].Trim());
            if (!match.Success || !string.Equals(match.Groups[1].Value, key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return ProxyDisplay.NormalizeValue(ParsePowerShellValue(match.Groups[2].Value));
        }

        return "";
    }

    public static string RemoveRawExports(string content, IEnumerable<string> keys)
    {
        var keySet = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var nextLines = SplitLines(content)
            .Where(line =>
            {
                var match = AssignmentRegex().Match(line.Trim());
                return !match.Success || !keySet.Contains(match.Groups[1].Value);
            })
            .ToList();

        while (nextLines.Count > 0 && nextLines[^1].Length == 0)
        {
            nextLines.RemoveAt(nextLines.Count - 1);
        }

        return nextLines.Count == 0 ? "" : string.Join("\n", nextLines) + "\n";
    }

    public static string UpsertManagedExports(string content, IEnumerable<(string Key, string Value)> entries)
    {
        var assignmentLines = entries
            .Where(entry => entry.Value.Length > 0)
            .Select(entry => $"$env:{entry.Key} = {FormatPowerShellValue(entry.Value)}")
            .ToList();

        var stripped = RemoveManagedBlocks(content).TrimEnd('\n');

        if (assignmentLines.Count == 0)
        {
            return stripped.Length == 0 ? "" : stripped + "\n";
        }

        var block = string.Join("\n", new[] { BlockStart }.Concat(assignmentLines).Append(BlockEnd));
        return stripped.Length == 0 ? block + "\n" : stripped + "\n\n" + block + "\n";
    }

    private static string RemoveManagedBlocks(string content)
    {
        var result = content;

        while (true)
        {
            var start = result.IndexOf(BlockStart, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            // Swallow one newline directly before the start marker so repeated
            // writes do not accumulate blank lines.
            var removalStart = start;
            if (removalStart > 0 && result[removalStart - 1] == '\n')
            {
                removalStart--;
            }

            var end = result.IndexOf(BlockEnd, start + BlockStart.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                // An unterminated marker is left alone rather than guessed at.
                break;
            }

            var removalEnd = end + BlockEnd.Length;
            if (removalEnd < result.Length && result[removalEnd] == '\n')
            {
                removalEnd++;
            }

            result = result.Remove(removalStart, removalEnd - removalStart);
        }

        return result;
    }

    // MARK: - Environment state

    public static ProxyState ReadEnvironmentProxyState(string content)
    {
        var managed = ReadManagedExports(content);

        string ManagedOrRaw(string key)
        {
            var managedValue = managed.GetValueOrDefault(key, "");
            if (managedValue.Length > 0)
            {
                return ProxyDisplay.NormalizeValue(managedValue);
            }

            return ReadRawExport(content, key);
        }

        return new ProxyState
        {
            HttpProxy = ManagedOrRaw(UserEnvVars.HttpProxyName),
            HttpsProxy = ManagedOrRaw(UserEnvVars.HttpsProxyName),
            Socks5Proxy = ManagedOrRaw(UserEnvVars.AllProxyName),
            NoProxy = ManagedOrRaw(UserEnvVars.NoProxyName),
        };
    }

    public static void ApplyEnvironmentProxyState(ProxyFileContext context, string targetPath, ProxyState state)
    {
        var content = context.ReadTextFile(targetPath);
        var https = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy;

        var next = UpsertManagedExports(content,
        [
            (UserEnvVars.HttpProxyName, state.HttpProxy),
            (UserEnvVars.HttpsProxyName, https),
            (UserEnvVars.AllProxyName, state.Socks5Proxy),
            (UserEnvVars.NoProxyName, state.NoProxy),
        ]);

        context.WriteTextFile(targetPath, next);
    }

    public static void ClearEnvironmentProxyState(ProxyFileContext context, string targetPath)
    {
        var content = context.ReadTextFile(targetPath);
        var next = RemoveRawExports(UpsertManagedExports(content, []), UserEnvVars.ManagedNames);
        context.SyncTextFile(targetPath, next);
    }

    // MARK: - Value syntax

    /// <summary>
    /// Single-quoted by default: PowerShell never expands or escapes anything
    /// inside a single-quoted string, so a proxy URL containing '$' or a backtick
    /// round-trips unchanged. A literal quote is doubled.
    /// </summary>
    private static string FormatPowerShellValue(string value) =>
        "'" + value.Replace("'", "''") + "'";

    private static string ParsePowerShellValue(string raw)
    {
        var trimmed = raw.Trim();

        if (trimmed.Length >= 2 && trimmed.StartsWith('\'') && trimmed.EndsWith('\''))
        {
            return trimmed[1..^1].Replace("''", "'");
        }

        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            var inner = trimmed[1..^1];
            // PowerShell backtick escapes; only the quote matters for a URL.
            return inner.Replace("`\"", "\"").Replace("``", "`");
        }

        return trimmed;
    }

    private static string[] SplitLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
