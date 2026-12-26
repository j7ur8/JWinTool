using System.Text;

namespace JWinTool.Core.Proxy;

public static class ProxyConstants
{
    public const string StoreDirectoryName = ".jpmanager";
    public const string ProfilesDirectoryName = "profiles";
    public const string TargetsDirectoryName = "targets";
    public const string EnvironmentAppName = "environment";

    /// <summary>
    /// Markers for the block this tool owns inside a PowerShell profile. The
    /// spelling stays identical to the shell block jpmanager writes, so a file
    /// carried over from macOS keeps working and the two tools never fight over
    /// the same region.
    /// </summary>
    public const string ShellManagedBlockStart = "# >>> jpmanager proxy >>>";

    public const string ShellManagedBlockEnd = "# <<< jpmanager proxy <<<";

    public const string MavenManagedProxyId = "jpmanager";

    /// <summary>
    /// The CLI keeps the historical <c>jpmanager</c> command name for
    /// compatibility with existing shell wrappers and docs.
    /// </summary>
    public const string LegacyCommandName = "jpmanager";
}

/// <summary>Captured result of an external command run on behalf of a target.</summary>
public sealed record ProxyCommandOutput(int ExitStatus, string Stdout, string Stderr);

/// <summary>
/// Handles for configuration that lives in the registry rather than a file
/// (the per-user environment block and the WinINET proxy settings). Kept as a
/// pair of delegates so the engine stays free of direct <c>Microsoft.Win32</c>
/// calls and tests can substitute an in-memory store.
/// </summary>
public sealed class ProxyRegistryContext
{
    public required Func<string, string?> ReadEnvironmentVariable { get; init; }

    public required Action<string, string?> WriteEnvironmentVariable { get; init; }

    /// <summary>
    /// A single instance, not a factory: the in-memory stand-in holds state
    /// between an apply and the read-back that follows it.
    /// </summary>
    public required ISystemProxyStore SystemProxy { get; init; }

    /// <summary>
    /// Tells the shell that the user environment changed. Injectable so tests do
    /// not broadcast a real WM_SETTINGCHANGE to every window on the desktop.
    /// </summary>
    public Action NotifyEnvironmentChanged { get; init; } = EnvironmentBroadcast.Notify;

    public static ProxyRegistryContext Live => new()
    {
        ReadEnvironmentVariable = SystemEnvironment.Read,
        WriteEnvironmentVariable = SystemEnvironment.Write,
        SystemProxy = new WinInetSystemProxyStore(),
    };

    public static ProxyRegistryContext InMemory(IReadOnlyDictionary<string, string>? variables = null) =>
        InMemoryWithHandles(variables).Context;

    /// <summary>
    /// The registry substitutes plus the backing collections, so a test can assert
    /// on what was written rather than only on what reads back.
    /// </summary>
    public static (ProxyRegistryContext Context, Dictionary<string, string> Variables, InMemorySystemProxyStore SystemProxy) InMemoryWithHandles(
        IReadOnlyDictionary<string, string>? variables = null)
    {
        var store = new Dictionary<string, string>(
            variables ?? new Dictionary<string, string>(),
            StringComparer.OrdinalIgnoreCase);
        var systemProxy = new InMemorySystemProxyStore();
        var context = new ProxyRegistryContext
        {
            ReadEnvironmentVariable = name => store.TryGetValue(name, out var value) ? value : null,
            WriteEnvironmentVariable = (name, value) =>
            {
                if (value is null)
                {
                    store.Remove(name);
                }
                else
                {
                    store[name] = value;
                }
            },
            SystemProxy = systemProxy,
        };
        return (context, store, systemProxy);
    }
}

/// <summary>
/// Filesystem access for the proxy engine with an injectable home directory so
/// tests (and ad-hoc verification) can run against a scratch store.
/// </summary>
public sealed class ProxyFileContext
{
    public required string HomeDirectory { get; init; }

    /// <summary>
    /// Resolves <c>%VAR%</c> references in target paths. Injectable so tests can
    /// point <c>%APPDATA%</c> at a scratch directory instead of the real one.
    /// </summary>
    public Func<string, string?> EnvironmentLookup { get; init; } = SystemEnvironment.Read;

    public ProxyRegistryContext Registry { get; init; } = ProxyRegistryContext.Live;

    public static ProxyFileContext Live => new()
    {
        HomeDirectory = SystemEnvironment.HomeDirectory,
    };

    public string StoreDirectory => Path.Combine(HomeDirectory, ProxyConstants.StoreDirectoryName);

    public string ProfilesDirectory => Path.Combine(StoreDirectory, ProxyConstants.ProfilesDirectoryName);

    public string UserTargetsDirectory => Path.Combine(StoreDirectory, ProxyConstants.TargetsDirectoryName);

    /// <summary>
    /// Resolves <c>~</c> and <c>%VAR%</c> and normalizes separators. Written by
    /// hand rather than via <see cref="Path.Combine(string,string)"/> because
    /// Combine treats a leading slash on the second argument as a rooted path
    /// and would discard the home directory.
    /// </summary>
    public string ExpandPath(string path)
    {
        var expanded = path;

        if (expanded.StartsWith('~'))
        {
            var remainder = expanded[1..];
            expanded = remainder.Length == 0
                ? HomeDirectory
                : remainder[0] is '/' or '\\'
                    ? HomeDirectory + remainder
                    : HomeDirectory + "/" + remainder;
        }

        expanded = ExpandVariables(expanded);
        return expanded.Replace('/', Path.DirectorySeparatorChar);
    }

    private string ExpandVariables(string path)
    {
        var result = new StringBuilder(path.Length);
        for (var index = 0; index < path.Length; index++)
        {
            if (path[index] != '%')
            {
                result.Append(path[index]);
                continue;
            }

            var closing = path.IndexOf('%', index + 1);
            if (closing < 0)
            {
                result.Append(path[index]);
                continue;
            }

            var name = path[(index + 1)..closing];
            var value = name.Length == 0 ? null : EnvironmentLookup(name);
            if (value is null)
            {
                // Unknown variables stay verbatim, matching cmd.exe behaviour,
                // so a typo shows up in the path instead of silently vanishing.
                result.Append(path[index..(closing + 1)]);
            }
            else
            {
                result.Append(value);
            }

            index = closing;
        }

        return result.ToString();
    }

    public bool FileExists(string path) => File.Exists(ExpandPath(path));

    public string ReadTextFile(string path)
    {
        var resolved = ExpandPath(path);
        if (!File.Exists(resolved))
        {
            return "";
        }

        try
        {
            // StreamReader strips a UTF-8 BOM and substitutes U+FFFD for invalid
            // sequences, so a BOM-carrying file from another tool still parses.
            return File.ReadAllText(resolved, Encoding.UTF8);
        }
        catch (IOException)
        {
            return "";
        }
        catch (UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// Writes <paramref name="content"/>, creating parent directories as needed.
    /// Unlike the macOS original this throws on failure: a caller reporting
    /// success while the write silently failed is worse than an error.
    /// </summary>
    public void WriteTextFile(string path, string content)
    {
        var resolved = ExpandPath(path);
        var directory = Path.GetDirectoryName(resolved);
        if (!string.IsNullOrEmpty(directory))
        {
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new ProxyEngineException($"Failed to create directory {directory}: {error.Message}");
            }
        }

        AtomicWrite(resolved, content);
    }

    /// <summary>
    /// Writes only when the target already exists or the content is non-empty,
    /// matching the jpmanager <c>syncTextFile</c> semantics: clearing a target
    /// whose config file was never created must not create an empty one.
    /// </summary>
    public void SyncTextFile(string path, string content)
    {
        if (content.Trim().Length == 0 && !FileExists(path))
        {
            return;
        }

        WriteTextFile(path, content);
    }

    private void AtomicWrite(string resolvedPath, string content)
    {
        var temporaryPath = $"{resolvedPath}.tmp-{Environment.ProcessId}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";

        try
        {
            File.WriteAllText(temporaryPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (File.Exists(resolvedPath))
            {
                // Replace keeps the destination's ACL/attributes and is a rename
                // on the same volume, so a reader never observes a partial file.
                File.Replace(temporaryPath, resolvedPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temporaryPath, resolvedPath);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporaryPath);
            throw new ProxyEngineException($"Failed to write {resolvedPath}: {error.Message}");
        }
    }

    /// <summary>Quarantines an unparseable file next to itself and returns the backup path.</summary>
    public string MoveInvalidFile(string path)
    {
        var resolved = ExpandPath(path);
        var basePath = $"{resolved}.invalid-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Environment.ProcessId}";
        var backupPath = basePath;
        var counter = 1;

        while (File.Exists(backupPath))
        {
            backupPath = $"{basePath}-{counter++}";
        }

        try
        {
            File.Move(resolved, backupPath);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Failed to back up invalid file {resolved}: {error.Message}");
        }

        return backupPath;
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
            // Best effort: the temp file is already unusable.
        }
    }
}

/// <summary>Real process environment access, isolated so tests never touch it.</summary>
public static class SystemEnvironment
{
    public static string HomeDirectory =>
        Environment.GetEnvironmentVariable("USERPROFILE")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Reads the same store Write targets (HKCU\Environment). A plain
    // GetEnvironmentVariable reads the current process block instead, which this
    // process inherited at launch and which user-scope writes never touch, so a
    // just-applied state would read back as nothing.
    public static string? Read(string name) =>
        Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);

    // Writes HKCU\Environment directly rather than through
    // SetEnvironmentVariable(User): the runtime broadcasts WM_SETTINGCHANGE on
    // every single call, and Apply/Clear already broadcast once at the end via
    // NotifyEnvironmentChanged — four values would otherwise mean five
    // synchronous system-wide broadcasts (each up to a second against busy
    // windows) on whichever thread applied them.
    public static void Write(string name, string? value)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Environment", writable: true)
            ?? Microsoft.Win32.Registry.CurrentUser.CreateSubKey("Environment", writable: true);

        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
            return;
        }

        // Preserve an existing value's kind, so a manually created
        // REG_EXPAND_SZ variable keeps its %...% expansion; new values are
        // plain REG_SZ, matching what SetEnvironmentVariable(User) wrote.
        Microsoft.Win32.RegistryValueKind kind;
        try
        {
            kind = key.GetValueKind(name);
        }
        catch (Exception error) when (error is IOException or System.Security.SecurityException)
        {
            kind = Microsoft.Win32.RegistryValueKind.String;
        }

        key.SetValue(name, value, kind);
    }
}
