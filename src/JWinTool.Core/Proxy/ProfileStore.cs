using System.Text;

namespace JWinTool.Core.Proxy;

/// <summary>One profile as stored on disk: sanitized values plus its backing file path.</summary>
public sealed record StoredProfile
{
    public required ProxyProfile Profile { get; init; }

    public required string FilePath { get; init; }

    public string Name => Profile.Name;

    public ProxyState State => Profile.State;
}

/// <summary>
/// Profile store over <c>~/.jpmanager/profiles/*.yaml</c>, ported from the
/// jpmanager profile-files/profile-store modules including conflict checks and
/// invalid-file recovery.
/// </summary>
public static class ProfileStore
{
    // MARK: - Slugs and paths

    public static string SlugifyProfileName(string profileName)
    {
        var lowered = profileName.Trim().ToLowerInvariant();
        var slug = new StringBuilder(lowered.Length);
        var previousWasSeparator = false;

        foreach (var character in lowered)
        {
            if (character is >= 'a' and <= 'z')
            {
                slug.Append(character);
                previousWasSeparator = false;
            }
            else if (character is >= '0' and <= '9' or '.' or '_' or '-')
            {
                slug.Append(character);
                previousWasSeparator = false;
            }
            else if (!previousWasSeparator)
            {
                // Every run of unsupported characters (including non-ASCII, which
                // has no useful transliteration here) collapses to one dash.
                slug.Append('-');
                previousWasSeparator = true;
            }
        }

        var result = slug.ToString().Trim('-');
        return result.Length == 0 ? "profile" : result;
    }

    public static string ProfileFilePath(string profileName, ProxyFileContext context) =>
        Path.Combine(context.ProfilesDirectory, SlugifyProfileName(profileName) + ".yaml");

    // MARK: - Sanitization

    public static ProxyProfile Sanitize(ProxyProfile profile)
    {
        var state = profile.State.Copy();
        state.HttpProxy = state.HttpProxy.Trim();
        state.HttpsProxy = state.HttpsProxy.Trim();
        state.Socks5Proxy = state.Socks5Proxy.Trim();
        state.NoProxy = state.NoProxy.Trim();

        return new ProxyProfile { Name = profile.Name.Trim(), State = state };
    }

    // MARK: - File IO

    public static StoredProfile ParseProxyProfileDocument(MiniYaml.Value document, string sourceLabel)
    {
        var profileNode = document["profile"] ?? document;

        var profile = new ProxyProfile
        {
            Name = profileNode.String("name") ?? "",
            State = new ProxyState
            {
                HttpProxy = profileNode.String("http_proxy") ?? "",
                HttpsProxy = profileNode.String("https_proxy") ?? "",
                Socks5Proxy = profileNode.String("socks5_proxy") ?? "",
                NoProxy = profileNode.String("no_proxy") ?? "",
            },
        };
        profile = Sanitize(profile);

        if (profile.Name.Length == 0)
        {
            throw new ProxyEngineException($"Proxy profile in {sourceLabel} is missing name.");
        }

        return new StoredProfile { Profile = profile, FilePath = sourceLabel };
    }

    public static StoredProfile ReadProxyProfileFile(string filePath, ProxyFileContext context)
    {
        var content = context.ReadTextFile(filePath);
        var document = MiniYaml.Parse(content);
        return ParseProxyProfileDocument(document, filePath);
    }

    public static StoredProfile WriteProxyProfileFile(ProxyProfile profile, string filePath, ProxyFileContext context)
    {
        var sanitized = Sanitize(profile);
        context.WriteTextFile(filePath, EmitProfileYaml(sanitized));
        return new StoredProfile { Profile = sanitized, FilePath = filePath };
    }

    /// <summary>
    /// Matches the jpmanager profile file layout, including the untyped
    /// <c>version: 1</c> scalar, so profile files stay interchangeable with the
    /// macOS build.
    /// </summary>
    public static string EmitProfileYaml(ProxyProfile profile)
    {
        var lines = new List<string> { "version: 1", "profile:" };

        void Field(string key, string value) =>
            lines.Add($"  {key}: {MiniYaml.QuoteScalarIfNeeded(value)}");

        Field("name", profile.Name);
        Field("http_proxy", profile.State.HttpProxy);
        Field("https_proxy", profile.State.HttpsProxy);
        Field("socks5_proxy", profile.State.Socks5Proxy);
        Field("no_proxy", profile.State.NoProxy);

        return string.Join("\n", lines) + "\n";
    }

    public static List<StoredProfile> EnsureStore(ProxyFileContext context)
    {
        var profilesDirectory = context.ProfilesDirectory;

        try
        {
            Directory.CreateDirectory(profilesDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Failed to create {profilesDirectory}: {error.Message}");
            return [];
        }

        var fileNames = Directory.Exists(profilesDirectory)
            ? Directory.EnumerateFiles(profilesDirectory)
                .Select(Path.GetFileName)
                .Where(name => name is not null
                    && (name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)))
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList()
            : [];

        var profiles = new List<StoredProfile>();
        foreach (var fileName in fileNames)
        {
            var filePath = Path.Combine(profilesDirectory, fileName);
            try
            {
                profiles.Add(ReadProxyProfileFile(filePath, context));
            }
            catch (ProxyEngineException error)
            {
                var backupPath = context.MoveInvalidFile(filePath);
                Console.Error.WriteLine(
                    $"Recovered invalid proxy profile file at {filePath} ({error.Message}); "
                    + $"original moved to {backupPath}.");
            }
            catch (MiniYaml.ParseException error)
            {
                var backupPath = context.MoveInvalidFile(filePath);
                Console.Error.WriteLine(
                    $"Recovered invalid proxy profile file at {filePath} ({error.Message}); "
                    + $"original moved to {backupPath}.");
            }
        }

        return profiles;
    }

    public static StoredProfile? FindProfileByName(IEnumerable<StoredProfile> profiles, string profileName)
    {
        var normalizedName = profileName.Trim();
        return profiles.FirstOrDefault(stored => stored.Profile.Name == normalizedName);
    }

    public static StoredProfile RemoveProxyProfile(string profileName, ProxyFileContext context)
    {
        var profiles = EnsureStore(context);
        var stored = FindProfileByName(profiles, profileName)
            ?? throw new ProxyEngineException($"Proxy profile \"{profileName.Trim()}\" does not exist.");

        try
        {
            File.Delete(stored.FilePath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ProxyEngineException($"Failed to remove {stored.FilePath}: {error.Message}");
        }

        return stored;
    }

    // MARK: - Validation and conflict checks

    private static void ValidateWritableProxyProfile(ProxyProfile profile)
    {
        if (profile.Name.Length == 0)
        {
            throw new ProxyEngineException("Proxy profile name is required.");
        }

        if (profile.State.HttpProxy.Length == 0
            && profile.State.HttpsProxy.Length == 0
            && profile.State.Socks5Proxy.Length == 0)
        {
            throw new ProxyEngineException("At least one proxy value is required.");
        }
    }

    public static StoredProfile SaveProxyProfile(ProxyProfile profile, ProxyFileContext context, bool allowOverwrite = false)
    {
        var nextProxy = Sanitize(profile);
        ValidateWritableProxyProfile(nextProxy);

        var profiles = EnsureStore(context);
        var targetFilePath = ProfileFilePath(nextProxy.Name, context);

        var existingIndex = profiles.FindIndex(stored => stored.Profile.Name == nextProxy.Name);
        if (existingIndex >= 0)
        {
            if (!allowOverwrite)
            {
                throw new ProxyEngineException(
                    $"Proxy profile \"{nextProxy.Name}\" already exists. Re-run with --force to override.");
            }

            // Overwriting under a changed slug would otherwise leave a second file
            // carrying the same name.
            var existingFilePath = profiles[existingIndex].FilePath;
            if (existingFilePath.Length > 0 && existingFilePath != targetFilePath && File.Exists(existingFilePath))
            {
                try
                {
                    File.Delete(existingFilePath);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Best effort; the write below is what matters.
                }
            }
        }
        else if (File.Exists(targetFilePath) && !allowOverwrite)
        {
            throw new ProxyEngineException(
                $"Proxy profile file \"{targetFilePath}\" already exists. Re-run with --force to override.");
        }
        else if (profiles.Any(stored => stored.FilePath == targetFilePath) && !allowOverwrite)
        {
            throw new ProxyEngineException(
                $"Proxy profile file \"{targetFilePath}\" already exists. Re-run with --force to override.");
        }

        return WriteProxyProfileFile(nextProxy, targetFilePath, context);
    }

    public sealed record ProxyProfileUpdates
    {
        public string? Name { get; init; }

        public string? HttpProxy { get; init; }

        public string? HttpsProxy { get; init; }

        public string? Socks5Proxy { get; init; }

        public string? NoProxy { get; init; }
    }

    public static StoredProfile EditProxyProfile(
        string profileName,
        ProxyProfileUpdates updates,
        ProxyFileContext context,
        bool allowOverwrite = false)
    {
        var profiles = EnsureStore(context);
        var normalizedName = profileName.Trim();

        var existingIndex = profiles.FindIndex(stored => stored.Profile.Name == normalizedName);
        if (existingIndex < 0)
        {
            throw new ProxyEngineException($"Proxy profile \"{normalizedName}\" does not exist.");
        }

        var existing = profiles[existingIndex].Profile;
        var state = existing.State.Copy();

        if (updates.Name?.Trim() is { Length: > 0 } updatedName)
        {
            existing = existing with { Name = updatedName };
        }
        if (updates.HttpProxy is not null)
        {
            state.HttpProxy = updates.HttpProxy.Trim();
        }
        if (updates.HttpsProxy is not null)
        {
            state.HttpsProxy = updates.HttpsProxy.Trim();
        }
        if (updates.Socks5Proxy is not null)
        {
            state.Socks5Proxy = updates.Socks5Proxy.Trim();
        }
        if (updates.NoProxy is not null)
        {
            state.NoProxy = updates.NoProxy.Trim();
        }

        var nextProfile = Sanitize(existing with { State = state });
        ValidateWritableProxyProfile(nextProfile);

        var conflictingIndex = profiles.FindIndex(
            stored => stored.Profile.Name == nextProfile.Name
                && stored.FilePath != profiles[existingIndex].FilePath);

        if (conflictingIndex >= 0 && !allowOverwrite)
        {
            throw new ProxyEngineException(
                $"Proxy profile \"{nextProfile.Name}\" already exists. Re-run with --force to override.");
        }

        var existingFilePath = profiles[existingIndex].FilePath;
        var nextFilePath = ProfileFilePath(nextProfile.Name, context);
        var renamingFile = !string.Equals(existingFilePath, nextFilePath, StringComparison.OrdinalIgnoreCase);

        var conflictingFileIndex = profiles.FindIndex(
            stored => string.Equals(stored.FilePath, nextFilePath, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(stored.FilePath, existingFilePath, StringComparison.OrdinalIgnoreCase));

        if (renamingFile && (File.Exists(nextFilePath) || conflictingFileIndex >= 0) && !allowOverwrite)
        {
            throw new ProxyEngineException(
                $"Proxy profile \"{nextProfile.Name}\" already exists. Re-run with --force to override.");
        }

        if (conflictingIndex >= 0)
        {
            var conflictingFilePath = profiles[conflictingIndex].FilePath;
            if (!string.Equals(conflictingFilePath, existingFilePath, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(conflictingFilePath);
            }
        }
        else if (conflictingFileIndex >= 0)
        {
            TryDelete(profiles[conflictingFileIndex].FilePath);
        }

        var saved = WriteProxyProfileFile(nextProfile, nextFilePath, context);
        if (renamingFile)
        {
            TryDelete(existingFilePath);
        }

        return saved;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best effort; a leftover file is corrected on the next save.
        }
    }
}
