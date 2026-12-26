namespace JWinTool.Core.Proxy;

/// <summary>
/// Dispatches read/write/clear on a managed target's storage according to its
/// handler, ported from the jpmanager adapter map.
/// </summary>
public static class TargetAdapter
{
    public static ProxyState CurrentState(ProxyFileContext context, ProxyTargetDefinition target)
    {
        // SyncUserEnv targets keep the effective values in the user environment
        // because that is the store the app actually reads, so that is what list,
        // test, and the dashboard report; the file the handler manages is only a
        // mirror kept in step by Write and Clear.
        if (target.SyncUserEnv)
        {
            return UserEnvVars.CurrentState(context.Registry);
        }

        switch (target.Handler)
        {
            case "ini-root":
            {
                var document = IniDocument.Parse(context.ReadTextFile(target.Path));
                if (target.ReadMode == "wget")
                {
                    return WgetProxy.CurrentState(document);
                }
                if (target.ReadMode == "gradle")
                {
                    return GradleProxy.CurrentState(document);
                }
                return ProxyExpressions.StateFromRootReadMap(document, target.Read);
            }

            case "ini-section":
                return ProxyExpressions.StateFromSectionReadMap(
                    IniDocument.Parse(context.ReadTextFile(target.Path)),
                    target.Read);

            case "managed-ps-profile":
                return PsProfileFile.ReadEnvironmentProxyState(context.ReadTextFile(target.Path));

            case "line-kv":
            {
                var content = context.ReadTextFile(target.Path);
                string Read(string? fileKey) =>
                    fileKey is null ? "" : LineFormats.ReadGoEnvKey(content, fileKey);

                return new ProxyState
                {
                    HttpProxy = Read(target.Read?.String("http_proxy")),
                    HttpsProxy = Read(target.Read?.String("https_proxy")),
                    Socks5Proxy = Read(target.Read?.String("socks5_proxy")),
                    NoProxy = Read(target.Read?.String("no_proxy")),
                };
            }

            case "yarnrc":
            {
                var content = context.ReadTextFile(target.Path);
                string Read(string? fileKey) =>
                    fileKey is null ? "" : LineFormats.ReadYarnRcKey(content, fileKey);

                return new ProxyState
                {
                    HttpProxy = Read(target.Read?.String("http_proxy")),
                    HttpsProxy = Read(target.Read?.String("https_proxy")),
                    Socks5Proxy = Read(target.Read?.String("socks5_proxy")),
                    NoProxy = Read(target.Read?.String("no_proxy")),
                };
            }

            case "maven-settings":
                return MavenSettings.CurrentState(context.ReadTextFile(target.Path));

            case "condarc-proxy-servers":
                return CondaConfig.CurrentState(context.ReadTextFile(target.Path));

            case "docker-json":
                return DockerJsonConfig.CurrentState(context.ReadTextFile(target.Path));

            case "nuget-config":
                return NuGetConfig.CurrentState(context.ReadTextFile(target.Path));

            case "user-env-vars":
                return UserEnvVars.CurrentState(context.Registry);

            case "system-proxy":
                return context.Registry.SystemProxy.CurrentState;

            default:
                return ProxyState.Empty;
        }
    }

    public static void Write(ProxyFileContext context, ProxyTargetDefinition target, ProxyState state)
    {
        switch (target.Handler)
        {
            case "ini-root":
            {
                var entries = target.WriteMode == "gradle"
                    ? GradleProxy.ProxyEntries(state)
                    : ProxyExpressions.BuildEntriesFromMap(target.Write, state);

                // The gradle writer clears keys whose value is empty, because an
                // empty systemProp value is worse than an absent one.
                var next = IniDocument.UpsertKeys(
                    context.ReadTextFile(target.Path),
                    entries,
                    removeEmpty: target.WriteMode == "gradle");
                context.WriteTextFile(target.Path, next);
                break;
            }

            case "ini-section":
                context.WriteTextFile(
                    target.Path,
                    ProxyExpressions.ApplyIniSectionEntries(
                        context.ReadTextFile(target.Path),
                        ProxyExpressions.SectionEntries(target.Write),
                        state,
                        removeEmpty: false));
                break;

            case "managed-ps-profile":
                PsProfileFile.ApplyEnvironmentProxyState(context, target.Path, state);
                break;

            case "line-kv":
                context.WriteTextFile(
                    target.Path,
                    LineFormats.UpsertGoEnvKeys(
                        context.ReadTextFile(target.Path),
                        ProxyExpressions.BuildEntriesFromMap(target.Write, state)));
                break;

            case "yarnrc":
                context.WriteTextFile(
                    target.Path,
                    LineFormats.UpsertYarnRcKeys(
                        context.ReadTextFile(target.Path),
                        ProxyExpressions.BuildEntriesFromMap(target.Write, state)));
                break;

            case "maven-settings":
                context.WriteTextFile(
                    target.Path,
                    MavenSettings.Upsert(context.ReadTextFile(target.Path), state));
                break;

            case "condarc-proxy-servers":
                context.WriteTextFile(
                    target.Path,
                    CondaConfig.Upsert(context.ReadTextFile(target.Path), state));
                break;

            case "docker-json":
                context.WriteTextFile(
                    target.Path,
                    DockerJsonConfig.Upsert(context.ReadTextFile(target.Path), state));
                break;

            case "nuget-config":
                context.WriteTextFile(
                    target.Path,
                    NuGetConfig.Upsert(context.ReadTextFile(target.Path), state));
                break;

            case "user-env-vars":
                UserEnvVars.Apply(context.Registry, state);
                break;

            case "system-proxy":
                context.Registry.SystemProxy.Apply(state);
                break;

            default:
                throw new ProxyEngineException(
                    $"Target \"{target.Name}\" uses handler \"{target.Handler}\", which cannot be written.");
        }

        if (target.SyncUserEnv)
        {
            UserEnvVars.Apply(context.Registry, state);
        }
    }

    public static void Clear(ProxyFileContext context, ProxyTargetDefinition target)
    {
        var empty = ProxyState.Empty;

        switch (target.Handler)
        {
            case "ini-root":
            {
                var entries = target.WriteMode == "gradle"
                    ? GradleProxy.ProxyEntries(empty)
                    : ProxyExpressions.BuildEntriesFromMap(target.Clear, empty);

                var next = IniDocument.UpsertKeys(
                    context.ReadTextFile(target.Path),
                    entries,
                    removeEmpty: true);
                context.SyncTextFile(target.Path, next);
                break;
            }

            case "ini-section":
                context.SyncTextFile(
                    target.Path,
                    ProxyExpressions.ApplyIniSectionEntries(
                        context.ReadTextFile(target.Path),
                        ProxyExpressions.SectionEntries(target.Clear),
                        empty,
                        removeEmpty: true));
                break;

            case "managed-ps-profile":
                PsProfileFile.ClearEnvironmentProxyState(context, target.Path);
                break;

            case "line-kv":
                context.SyncTextFile(
                    target.Path,
                    LineFormats.UpsertGoEnvKeys(
                        context.ReadTextFile(target.Path),
                        ProxyExpressions.BuildEntriesFromMap(target.Clear, empty)));
                break;

            case "yarnrc":
                context.SyncTextFile(
                    target.Path,
                    LineFormats.UpsertYarnRcKeys(
                        context.ReadTextFile(target.Path),
                        ProxyExpressions.BuildEntriesFromMap(target.Clear, empty)));
                break;

            case "maven-settings":
                // Guarded so clearing a target whose config was never created does
                // not bring an empty one into existence.
                if (context.FileExists(target.Path))
                {
                    context.WriteTextFile(target.Path, MavenSettings.Clear(context.ReadTextFile(target.Path)));
                }
                break;

            case "condarc-proxy-servers":
                context.SyncTextFile(
                    target.Path,
                    CondaConfig.Upsert(context.ReadTextFile(target.Path), empty));
                break;

            case "docker-json":
                if (context.FileExists(target.Path))
                {
                    context.WriteTextFile(
                        target.Path,
                        DockerJsonConfig.Upsert(context.ReadTextFile(target.Path), empty));
                }
                break;

            case "nuget-config":
                if (context.FileExists(target.Path))
                {
                    context.WriteTextFile(
                        target.Path,
                        NuGetConfig.Clear(context.ReadTextFile(target.Path)));
                }
                break;

            case "user-env-vars":
                UserEnvVars.Clear(context.Registry);
                break;

            case "system-proxy":
                context.Registry.SystemProxy.Clear();
                break;

            default:
                throw new ProxyEngineException(
                    $"Target \"{target.Name}\" uses handler \"{target.Handler}\", which cannot be cleared.");
        }

        if (target.SyncUserEnv)
        {
            UserEnvVars.Clear(context.Registry);
        }
    }
}

/// <summary>
/// A target plus the runtime helpers the CLI/dashboard need, mirroring
/// jpmanager's runtime target registry.
/// </summary>
public sealed class ProxyTarget
{
    public required ProxyTargetDefinition Definition { get; init; }

    public required ProxyFileContext Context { get; init; }

    public string Name => Definition.Name;

    public string WayLabel => Definition.WayLabel.Length == 0 ? Definition.Path : Definition.WayLabel;

    public ProxyState ExpectedStateFor(ProxyState state) => ExpectedState.Build(Definition, state);

    public ProxyState CurrentState() => TargetAdapter.CurrentState(Context, Definition);

    public void Apply(ProxyState state) => TargetAdapter.Write(Context, Definition, state);

    public void Clear() => TargetAdapter.Clear(Context, Definition);
}

public static class ProxyTargetLoader
{
    public static (List<ProxyTarget> Targets, Dictionary<string, string> Aliases) Load(ProxyFileContext context)
    {
        var registry = ProxyTargetRegistry.LoadOrDefault(context);
        var targets = registry.Targets
            .Select(definition => new ProxyTarget { Definition = definition, Context = context })
            .ToList();
        return (targets, registry.Aliases);
    }
}
