namespace JWinTool.Core.Proxy;

/// <summary>
/// One managed proxy target (an app whose configuration this tool edits).
/// Definitions load from the built-in set and merge with user overrides from
/// <c>~/.jpmanager/targets/*.yaml</c>.
/// </summary>
public sealed record ProxyTargetDefinition
{
    public required string Name { get; init; }

    public required string Handler { get; init; }

    public string WayLabel { get; init; } = "";

    public string Path { get; init; } = "";

    public IReadOnlyList<string> Aliases { get; init; } = [];

    public IReadOnlyList<string> UsedBy { get; init; } = [];

    public bool DashboardHidden { get; init; }

    /// <summary>
    /// Marks targets that hold shared shell state, where clearing settings that
    /// do not match any saved profile is worth confirming first.
    /// </summary>
    public bool GuardedUnset { get; init; }

    /// <summary>
    /// Marks file targets whose file the app does not actually read proxy
    /// settings from, so the user environment carries the effective values and
    /// the file is a mirror kept in step by set and unset. Go is the case that
    /// forced this into existence: cmd/go reads HTTP_PROXY and friends from the
    /// process environment only, so keys in <c>%APPDATA%\go\env</c> display in
    /// <c>go env</c> but never affect a download.
    /// </summary>
    public bool SyncUserEnv { get; init; }

    public string Expected { get; init; } = "";

    public MiniYaml.Value? Read { get; init; }

    public MiniYaml.Value? Write { get; init; }

    public MiniYaml.Value? Clear { get; init; }

    public string ReadMode { get; init; } = "";

    public string WriteMode { get; init; } = "";
}

public static class ProxyTargetRegistry
{
    public sealed record Registry(List<ProxyTargetDefinition> Targets, Dictionary<string, string> Aliases);

    public static readonly HashSet<string> HandlerNames =
    [
        "ini-root",
        "ini-section",
        "managed-ps-profile",
        "line-kv",
        "yarnrc",
        "maven-settings",
        "condarc-proxy-servers",
        "docker-json",
        "nuget-config",
        "user-env-vars",
        "system-proxy",
    ];

    /// <summary>
    /// Built-in definitions embedded verbatim, sorted by file name so the load
    /// order (and therefore the dashboard order) is deterministic. Behaviour is
    /// data: adding a target with an existing handler needs no code change.
    /// </summary>
    public static readonly (string FileName, string Content)[] BuiltinTargetYamls =
    [
        ("conda.yaml", """
        version: 1
        target:
          name: conda
          wayLabel: ~/.condarc
          path: ~/.condarc
          handler: condarc-proxy-servers
          expected: conda
        """),

        ("curl.yaml", """
        version: 1
        target:
          name: curl
          wayLabel: ~/.curlrc
          path: ~/.curlrc
          handler: ini-root
          read:
            proxy: proxy
          write:
            proxy: pick_proxy
          clear:
            proxy: ""
          expected: single-url
        """),

        ("docker.yaml", """
        version: 1
        target:
          name: docker
          wayLabel: ~/.docker/config.json
          path: ~/.docker/config.json
          handler: docker-json
          usedBy:
            - docker
            - docker-compose
          expected: docker
        """),

        ("environment.yaml", """
        version: 1
        target:
          name: environment
          wayLabel: Windows user environment
          handler: user-env-vars
          guardedUnset: true
          usedBy:
            - PowerShell
            - cmd
            - every GUI app
          expected: env-vars
        """),

        ("git.yaml", """
        version: 1
        target:
          name: git
          wayLabel: ~/.gitconfig
          path: ~/.gitconfig
          handler: ini-section
          read:
            http_proxy:
              section: http
              key: proxy
            https_proxy:
              section: https
              key: proxy
          write:
            - section: http
              key: proxy
              value: http_proxy
            - section: https
              key: proxy
              value: https_or_http
          clear:
            - section: http
              key: proxy
              value: ""
            - section: https
              key: proxy
              value: ""
          expected: http-https
        """),

        ("go.yaml", """
        version: 1
        target:
          name: go
          wayLabel: ~/AppData/Roaming/go/env
          path: ~/AppData/Roaming/go/env
          handler: line-kv
          syncUserEnv: true
          guardedUnset: true
          read:
            http_proxy: HTTP_PROXY
            https_proxy: HTTPS_PROXY
            socks5_proxy: ALL_PROXY
            no_proxy: NO_PROXY
          write:
            HTTP_PROXY: http_proxy
            HTTPS_PROXY: https_or_http
            ALL_PROXY: socks5_proxy
            NO_PROXY: no_proxy
          clear:
            HTTP_PROXY: ""
            HTTPS_PROXY: ""
            ALL_PROXY: ""
            NO_PROXY: ""
          expected: go
        """),

        ("gradle.yaml", """
        version: 1
        target:
          name: gradle
          wayLabel: ~/.gradle/gradle.properties
          path: ~/.gradle/gradle.properties
          handler: ini-root
          readMode: gradle
          writeMode: gradle
          expected: gradle
        """),

        ("maven.yaml", """
        version: 1
        target:
          name: maven
          wayLabel: ~/.m2/settings.xml
          path: ~/.m2/settings.xml
          handler: maven-settings
          expected: maven
        """),

        ("npm.yaml", """
        version: 1
        target:
          name: npm
          wayLabel: ~/.npmrc
          path: ~/.npmrc
          handler: ini-root
          read:
            http_proxy: proxy
            https_proxy: https-proxy
          write:
            proxy: http_proxy
            https-proxy: https_or_http
          clear:
            proxy: ""
            https-proxy: ""
          expected: http-https
        """),

        ("nuget.yaml", """
        version: 1
        target:
          name: nuget
          wayLabel: ~/AppData/Roaming/NuGet/NuGet.Config
          path: ~/AppData/Roaming/NuGet/NuGet.Config
          handler: nuget-config
          usedBy:
            - dotnet restore
            - Visual Studio
          expected: single-url
        """),

        ("pip.yaml", """
        version: 1
        target:
          name: pip
          wayLabel: ~/AppData/Roaming/pip/pip.ini
          path: ~/AppData/Roaming/pip/pip.ini
          handler: ini-section
          read:
            proxy:
              section: global
              key: proxy
          write:
            - section: global
              key: proxy
              value: pick_proxy
          clear:
            - section: global
              key: proxy
              value: ""
          expected: single-url
        """),

        ("powershell.yaml", """
        version: 1
        target:
          name: powershell
          wayLabel: ~/Documents/PowerShell/profile.ps1
          path: ~/Documents/PowerShell/profile.ps1
          handler: managed-ps-profile
          dashboardHidden: true
          guardedUnset: true
          expected: ps-profile
        """),

        ("system-proxy.yaml", """
        version: 1
        target:
          name: system
          wayLabel: Windows system proxy (WinINET)
          handler: system-proxy
          expected: system-proxy
        """),

        ("wget.yaml", """
        version: 1
        target:
          name: wget
          wayLabel: ~/.wgetrc
          path: ~/.wgetrc
          handler: ini-root
          readMode: wget
          write:
            use_proxy: on
            http_proxy: http_or_pick
            https_proxy: https_or_http_or_pick
          clear:
            use_proxy: off
            http_proxy: ""
            https_proxy: ""
          expected: wget
        """),

        ("yarn.yaml", """
        version: 1
        target:
          name: yarn
          wayLabel: ~/.yarnrc
          path: ~/.yarnrc
          handler: yarnrc
          read:
            http_proxy: proxy
            https_proxy: https-proxy
          write:
            proxy: http_proxy
            https-proxy: https_or_http
          clear:
            proxy: ""
            https-proxy: ""
          expected: http-https
        """),
    ];

    // MARK: - Loading

    public static Registry Load(ProxyFileContext context)
    {
        var rawByName = new List<(string Name, MiniYaml.Value Raw)>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (fileName, content) in BuiltinTargetYamls)
        {
            var document = ParseDocument(content, $"built-in proxy target {fileName}");
            foreach (var raw in TargetRawMappings(document))
            {
                var name = TargetName(raw);
                if (string.IsNullOrEmpty(name))
                {
                    throw new ProxyEngineException($"A target entry in built-in proxy target {fileName} is missing name.");
                }

                if (seenNames.Add(name))
                {
                    rawByName.Add((name, raw));
                }
            }
        }

        foreach (var (sourceLabel, content) in ReadUserTargetFiles(context))
        {
            var document = ParseDocument(content, sourceLabel);
            foreach (var raw in TargetRawMappings(document))
            {
                var name = TargetName(raw);
                if (string.IsNullOrEmpty(name))
                {
                    throw new ProxyEngineException($"A target entry in {sourceLabel} is missing name.");
                }

                var index = rawByName.FindIndex(entry => entry.Name == name);
                if (index >= 0)
                {
                    rawByName[index] = (name, MergeRaw(rawByName[index].Raw, raw));
                }
                else
                {
                    seenNames.Add(name);
                    rawByName.Add((name, raw));
                }
            }
        }

        var targets = rawByName
            .Select(entry => NormalizeTarget(entry.Raw, entry.Name))
            .ToList();

        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            foreach (var alias in target.Aliases)
            {
                aliases[alias] = target.Name;
            }
        }

        return new Registry(targets, aliases);
    }

    /// <summary>
    /// Loads the registry, degrading to the built-in set if a user override file
    /// is broken.
    /// </summary>
    /// <remarks>
    /// The macOS original returned an empty registry here, so one malformed file
    /// in <c>~/.jpmanager/targets</c> silently disabled every target, for every
    /// command, with only a generic "unknown app" message to show for it.
    /// Falling back to the built-ins keeps the tool usable and the report names
    /// the offending file.
    /// </remarks>
    public static Registry LoadOrDefault(ProxyFileContext context)
    {
        try
        {
            return Load(context);
        }
        catch (ProxyEngineException error)
        {
            Console.Error.WriteLine(error.Message);
            Console.Error.WriteLine("Falling back to the built-in targets; fix or remove the file above to restore overrides.");
        }

        try
        {
            return LoadBuiltinsOnly();
        }
        catch (ProxyEngineException error)
        {
            // Built-in YAML is compiled in; if it fails to parse the build is
            // broken, not the user's configuration.
            Console.Error.WriteLine($"Built-in target definitions failed to load: {error.Message}");
            return new Registry([], []);
        }
    }

    private static Registry LoadBuiltinsOnly()
    {
        var targets = new List<ProxyTargetDefinition>();
        foreach (var (fileName, content) in BuiltinTargetYamls)
        {
            var document = ParseDocument(content, $"built-in proxy target {fileName}");
            foreach (var raw in TargetRawMappings(document))
            {
                var name = TargetName(raw);
                if (!string.IsNullOrEmpty(name))
                {
                    targets.Add(NormalizeTarget(raw, name));
                }
            }
        }

        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var target in targets)
        {
            foreach (var alias in target.Aliases)
            {
                aliases[alias] = target.Name;
            }
        }

        return new Registry(targets, aliases);
    }

    private static List<(string SourceLabel, string Content)> ReadUserTargetFiles(ProxyFileContext context)
    {
        var directory = context.UserTargetsDirectory;
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory)
            .Where(path =>
            {
                var extension = System.IO.Path.GetExtension(path);
                return extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".yml", StringComparison.OrdinalIgnoreCase);
            })
            .OrderBy(path => System.IO.Path.GetFileName(path), StringComparer.Ordinal)
            .Select(path => (SourceLabel: path, Content: context.ReadTextFile(path)))
            .ToList();
    }

    private static MiniYaml.Value ParseDocument(string content, string sourceLabel)
    {
        try
        {
            return MiniYaml.Parse(content);
        }
        catch (MiniYaml.ParseException)
        {
            throw new ProxyEngineException($"Invalid YAML in {sourceLabel}.");
        }
    }

    private static List<MiniYaml.Value> TargetRawMappings(MiniYaml.Value document)
    {
        if (document.SequenceValue is { } sequence)
        {
            return sequence.ToList();
        }
        if (document["targets"]?.SequenceValue is { } targets)
        {
            return targets.ToList();
        }
        if (document["target"] is { } single)
        {
            return [single];
        }
        return [];
    }

    private static string? TargetName(MiniYaml.Value raw) => raw.String("name")?.Trim();

    /// <summary>
    /// Shallow merge of two raw target mappings; override keys win. Nested
    /// <c>read</c>/<c>write</c>/<c>clear</c> maps are replaced wholesale, not
    /// deep-merged, so an override is predictable.
    /// </summary>
    private static MiniYaml.Value MergeRaw(MiniYaml.Value baseValue, MiniYaml.Value overrideValue)
    {
        var baseEntries = baseValue.MappingValue;
        var overrideEntries = overrideValue.MappingValue;
        if (baseEntries is null || overrideEntries is null)
        {
            return overrideValue;
        }

        var merged = baseEntries.ToList();
        foreach (var entry in overrideEntries)
        {
            var index = merged.FindIndex(candidate => candidate.Key == entry.Key);
            if (index >= 0)
            {
                merged[index] = entry;
            }
            else
            {
                merged.Add(entry);
            }
        }

        return MiniYaml.Value.Mapping(merged);
    }

    private static ProxyTargetDefinition NormalizeTarget(MiniYaml.Value raw, string rawName)
    {
        var name = rawName.Trim();
        var handler = raw.String("handler")?.Trim();
        if (string.IsNullOrEmpty(handler))
        {
            throw new ProxyEngineException($"Target \"{name}\" is missing handler.");
        }

        if (!HandlerNames.Contains(handler))
        {
            throw new ProxyEngineException($"Target \"{name}\" uses unsupported handler \"{handler}\".");
        }

        var wayLabel = raw.String("wayLabel") ?? raw.String("path") ?? "";
        var path = raw.String("path") ?? raw.String("wayLabel") ?? "";

        return new ProxyTargetDefinition
        {
            Name = name,
            Handler = handler,
            WayLabel = wayLabel,
            Path = path,
            Aliases = raw.StringArray("aliases"),
            UsedBy = raw.StringArray("usedBy"),
            DashboardHidden = raw.String("dashboardHidden") == "true",
            GuardedUnset = raw.String("guardedUnset") == "true",
            SyncUserEnv = raw.String("syncUserEnv") == "true",
            Expected = raw.String("expected") ?? "",
            Read = raw["read"],
            Write = raw["write"],
            Clear = raw["clear"],
            ReadMode = raw.String("readMode") ?? "",
            WriteMode = raw.String("writeMode") ?? "",
        };
    }
}
