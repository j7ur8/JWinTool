using System.Text.Json;
using System.Text.Json.Serialization;

using Display = JWinTool.Core.Proxy.ProxyDisplay;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Dashboard/list data collection and rendering, ported from jpmanager's
/// dashboard module (environment app first, hidden targets excluded).
/// </summary>
public static class ProxyDashboard
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // "\n" rather than the platform default, so redirected output is byte
        // identical on every machine.
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public sealed record DashboardMethod(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("label")] string Label);

    public sealed record DashboardApp(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("current")] ProxyState Current,
        [property: JsonPropertyName("proxyDisplay")] string ProxyDisplay,
        [property: JsonPropertyName("alias")] string Alias,
        [property: JsonPropertyName("matchedProfileName")] string? MatchedProfileName,
        [property: JsonPropertyName("method")] DashboardMethod Method,
        [property: JsonPropertyName("way")] string? Way,
        [property: JsonPropertyName("usedBy")] IReadOnlyList<string> UsedBy);

    public sealed record DashboardProfile(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("http_proxy")] string HttpProxy,
        [property: JsonPropertyName("https_proxy")] string HttpsProxy,
        [property: JsonPropertyName("socks5_proxy")] string Socks5Proxy,
        [property: JsonPropertyName("no_proxy")] string NoProxy,
        [property: JsonPropertyName("proxyDisplay")] string ProxyDisplay)
    {
        public DashboardProfile(ProxyProfile profile, bool includeSecrets = false)
            : this(
                profile.Name,
                // Redacted by default for the same reason as the per-app state: a
                // saved profile routinely holds credentials, and `list --json` is
                // routinely redirected into a file or a chat message.
                Value(profile, ProxyStateKey.HttpProxy, includeSecrets),
                Value(profile, ProxyStateKey.HttpsProxy, includeSecrets),
                Value(profile, ProxyStateKey.Socks5Proxy, includeSecrets),
                Value(profile, ProxyStateKey.NoProxy, includeSecrets),
                // Qualified via the alias above: `ProxyDisplay` also names this
                // record's own property, which shadows the static class here.
                Display.Describe(profile.State))
        {
        }

        private static string Value(ProxyProfile profile, ProxyStateKey key, bool includeSecrets)
        {
            var state = includeSecrets
                ? Display.NormalizeComparableState(profile.State)
                : Display.RedactState(profile.State);
            return state[key];
        }
    }

    public sealed record DashboardData(
        [property: JsonPropertyName("profiles")] IReadOnlyList<DashboardProfile> Profiles,
        [property: JsonPropertyName("apps")] IReadOnlyList<DashboardApp> Apps);

    /// <summary>Dashboard ordering: <c>environment</c> first, hidden targets excluded.</summary>
    public static List<ProxyTarget> DashboardTargets(IEnumerable<ProxyTarget> targets)
    {
        var visible = targets.Where(target => !target.Definition.DashboardHidden).ToList();
        var environmentIndex = visible.FindIndex(target => target.Name == ProxyConstants.EnvironmentAppName);

        if (environmentIndex <= 0)
        {
            return visible;
        }

        var reordered = new List<ProxyTarget> { visible[environmentIndex] };
        reordered.AddRange(visible.Take(environmentIndex));
        reordered.AddRange(visible.Skip(environmentIndex + 1));
        return reordered;
    }

    public static StoredProfile? FindMatchingProxyProfile(
        ProxyTarget target,
        IEnumerable<StoredProfile> profiles,
        ProxyState currentState) =>
        profiles.FirstOrDefault(stored => ExpectedState.Diff(
            target.Definition,
            currentState,
            target.ExpectedStateFor(stored.State)).Count == 0);

    public static (string Alias, string? MatchedProfileName) AliasLabel(
        ProxyTarget target,
        IEnumerable<StoredProfile> profiles,
        ProxyState currentState)
    {
        var matched = FindMatchingProxyProfile(target, profiles, currentState);
        if (matched is not null)
        {
            return (matched.Name, matched.Name);
        }

        return ExpectedState.HasAnyProxyState(currentState) ? ("Custom", null) : ("None", null);
    }

    public static DashboardApp BuildAppEntry(ProxyTarget target, IEnumerable<StoredProfile> profiles) =>
        BuildAppEntry(target, profiles, target.CurrentState());

    /// <summary>
    /// Builds one row from an already-sampled state, so a caller that needs the
    /// raw state too (to redact it) does not read the target twice — for the
    /// system proxy that read touches the registry.
    /// </summary>
    public static DashboardApp BuildAppEntry(ProxyTarget target, IEnumerable<StoredProfile> profiles, ProxyState current)
    {
        var (alias, matchedName) = AliasLabel(target, profiles, current);

        return new DashboardApp(
            target.Name,
            Display.NormalizeComparableState(current),
            Display.Describe(current),
            alias,
            matchedName,
            new DashboardMethod("file", target.WayLabel),
            target.WayLabel,
            target.Definition.UsedBy);
    }

    /// <summary>
    /// Collects the dashboard.
    /// </summary>
    /// <param name="includeSecrets">
    /// When false (the default) the machine-readable <c>current</c> state is
    /// redacted. The macOS original emitted it unredacted, so <c>list --json</c>
    /// printed proxy credentials that the human-readable table masked.
    /// </param>
    public static DashboardData Collect(ProxyFileContext context, bool includeSecrets = false)
    {
        var (targets, _) = ProxyTargetLoader.Load(context);
        var profiles = ProfileStore.EnsureStore(context);

        var apps = DashboardTargets(targets).Select(target =>
        {
            var current = target.CurrentState();
            var entry = BuildAppEntry(target, profiles, current);

            // The human-readable column is always redacted by ProxyDisplay; only
            // the machine-readable `current` needs an explicit decision.
            return includeSecrets ? entry : entry with { Current = Display.RedactState(current) };
        }).ToList();

        return new DashboardData(
            profiles.Select(stored => new DashboardProfile(stored.Profile, includeSecrets)).ToList(),
            apps);
    }

    public static string JsonData(DashboardData data) => JsonSerializer.Serialize(data, JsonOptions) + "\n";

    /// <summary>Plain-text table for `list`, matching the original column set.</summary>
    public static string RenderListTable(IReadOnlyList<DashboardApp> apps)
    {
        string[] headers = ["Component", "Proxy", "Alias", "Method"];
        var rows = apps.Select(app => new[] { app.Name, app.ProxyDisplay, app.Alias, app.Method.Label }).ToList();

        var widths = new int[headers.Length];
        for (var column = 0; column < headers.Length; column++)
        {
            widths[column] = Math.Max(headers[column].Length, rows.Count == 0 ? 0 : rows.Max(row => row[column].Length));
        }
        widths[3] = Math.Max(widths[3], 18);

        var lines = new List<string>
        {
            string.Join("  ", headers.Select((header, column) => header.PadRight(widths[column]))),
            string.Join("  ", widths.Select(width => new string('-', width))),
        };

        foreach (var row in rows)
        {
            lines.Add(string.Join("  ", row.Select((value, column) => value.PadRight(widths[column]))));
        }

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>Shared by the tray menu and the CLI summary: one line per profile.</summary>
    public static string RenderProfileLine(ProxyProfile profile) =>
        $"{profile.Name}  {Display.Describe(profile.State)}";
}
