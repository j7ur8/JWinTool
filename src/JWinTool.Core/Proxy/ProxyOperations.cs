namespace JWinTool.Core.Proxy;

/// <summary>
/// App/profile operations (<c>set</c>/<c>unset</c>/<c>test</c>) ported from the
/// jpmanager app-operations module, including the safe-unset rule for targets
/// that hold shared shell state.
/// </summary>
public static class ProxyOperations
{
    public sealed record AppSelection(ProxyTarget Target, string RequestedName, string CanonicalName);

    public sealed record ConfigureResult(AppSelection Selection, ProxyProfile Profile, string Way);

    public sealed record ClearResult(AppSelection Selection, string Way, bool Aborted);

    public sealed record TestResult(
        AppSelection Selection,
        ProxyProfile Profile,
        string Way,
        IReadOnlyList<(ProxyStateKey Key, string Actual, string Expected)> Mismatches);

    public static List<string> AvailableAppNames(ProxyFileContext context)
    {
        var registry = ProxyTargetRegistry.LoadOrDefault(context);
        var names = registry.Targets.Select(target => target.Name).ToList();
        names.AddRange(registry.Aliases.Keys.OrderBy(alias => alias, StringComparer.Ordinal));
        return names;
    }

    public static ProxyEngineException BuildUnknownAppError(string appName, ProxyFileContext context) =>
        new($"Unknown app \"{appName}\". Available apps: {string.Join(", ", AvailableAppNames(context))}");

    public static AppSelection ResolveAppSelection(string appName, ProxyFileContext context)
    {
        var normalizedName = appName.Trim();
        var (targets, aliases) = ProxyTargetLoader.Load(context);

        var canonicalName = aliases.GetValueOrDefault(normalizedName, normalizedName);
        var target = targets.FirstOrDefault(candidate => candidate.Name == canonicalName)
            ?? throw BuildUnknownAppError(appName, context);

        return new AppSelection(
            target,
            normalizedName.Length == 0 ? canonicalName : normalizedName,
            canonicalName);
    }

    public static StoredProfile FindProxyProfileByName(ProxyFileContext context, string profileName)
    {
        var profiles = ProfileStore.EnsureStore(context);
        return ProfileStore.FindProfileByName(profiles, profileName)
            ?? throw new ProxyEngineException($"Unknown proxy profile \"{profileName}\".");
    }

    public static ConfigureResult ConfigureAppWithProfile(ProxyFileContext context, string appName, string profileName)
    {
        var selection = ResolveAppSelection(appName, context);
        var stored = FindProxyProfileByName(context, profileName);

        selection.Target.Apply(stored.State);

        return new ConfigureResult(selection, stored.Profile, selection.Target.WayLabel);
    }

    public static string EnvironmentProxySubjectLabel(string appName) =>
        appName == "powershell" ? "powershell" : "environment";

    public static ClearResult ClearAppProxy(
        ProxyFileContext context,
        string appName,
        bool force,
        Func<ProxyState, string, bool>? confirmUnsafeUnset = null)
    {
        var selection = ResolveAppSelection(appName, context);

        if (selection.Target.Definition.GuardedUnset)
        {
            var profiles = ProfileStore.EnsureStore(context);
            var current = selection.Target.CurrentState();
            var matchesSavedProfile =
                ProxyDashboard.FindMatchingProxyProfile(selection.Target, profiles, current) is not null;
            var subjectLabel = EnvironmentProxySubjectLabel(selection.RequestedName);

            if (ExpectedState.HasAnyProxyState(current) && !matchesSavedProfile && !force)
            {
                var warning =
                    $"Current {subjectLabel} proxy settings ({ProxyDisplay.Describe(current)}) "
                    + "do not match any saved jpmanager profile.";

                if (confirmUnsafeUnset is null)
                {
                    throw new ProxyEngineException(
                        $"{warning} Re-run with `{ProxyConstants.LegacyCommandName} unset "
                        + $"{selection.RequestedName} --force` to unset anyway.");
                }

                if (!confirmUnsafeUnset(current, subjectLabel))
                {
                    return new ClearResult(selection, selection.Target.WayLabel, Aborted: true);
                }
            }
        }

        selection.Target.Clear();
        return new ClearResult(selection, selection.Target.WayLabel, Aborted: false);
    }

    public static TestResult TestAppProfile(ProxyFileContext context, string appName, string profileName)
    {
        var selection = ResolveAppSelection(appName, context);
        var stored = FindProxyProfileByName(context, profileName);

        var current = selection.Target.CurrentState();
        var mismatches = ExpectedState.Diff(
            selection.Target.Definition,
            current,
            selection.Target.ExpectedStateFor(stored.State));

        return new TestResult(selection, stored.Profile, selection.Target.WayLabel, mismatches);
    }
}
