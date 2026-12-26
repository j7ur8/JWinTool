using System.Diagnostics;

namespace JWinTool.Core.Installer;

/// <summary>A failure the installer shows to the user without a stack trace.</summary>
public sealed class InstallerException : Exception
{
    public InstallerException(string message) : base(message) { }
}

/// <summary>
/// Everything the install and uninstall flows touch, injected so both run
/// hermetically in tests: registry, autostart and shortcuts behind their
/// interfaces, the payload as an extraction delegate, and the shell-facing
/// paths as plain values.
/// </summary>
public sealed class InstallerServices
{
    public required IUninstallRegistry Registry { get; init; }

    public required IStartupAutostart Autostart { get; init; }

    public required IShortcutFactory Shortcuts { get; init; }

    /// <summary>Releases the program payload into the given directory.</summary>
    public required Action<string> ExtractPayload { get; init; }

    /// <summary>The setup executable itself, copied into the install as the uninstaller.</summary>
    public required string SelfExecutablePath { get; init; }

    /// <summary>The all-users Start Menu Programs folder.</summary>
    public required Func<string> CommonStartMenuPrograms { get; init; }

    /// <summary>
    /// Schedules the final directory removal for after this process exits.
    /// Injectable so tests never spawn a real cmd.
    /// </summary>
    public Action<string> SpawnSelfDelete { get; init; } = target =>
    {
        var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = cmd,
            Arguments = InstallOperations.BuildSelfDeleteArguments(target),
            CreateNoWindow = true,
            UseShellExecute = false,
        });
    };
}

/// <summary>
/// The actual install and uninstall steps, in the order an installer normally
/// does them. Interactive prompts (overwrite consent, closing the running
/// instance) belong to the UI shell; everything here is deterministic.
/// </summary>
public sealed class InstallOperations
{
    public const string ProductName = "JWinTool";

    public const string TrayExecutableName = "JWinTool.exe";

    public const string UninstallExecutableName = "Uninstall.exe";

    private readonly InstallerServices _services;

    public InstallOperations(InstallerServices services) => _services = services;

    /// <summary>Where a normal machine-wide install lives.</summary>
    public static string DefaultTargetDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), ProductName);

    public string ShortcutPath =>
        Path.Combine(_services.CommonStartMenuPrograms(), ProductName + ".lnk");

    public void Install(string targetDirectory, string version)
    {
        if (IsInside(_services.SelfExecutablePath, targetDirectory))
        {
            throw new InstallerException(
                $"The setup is running from {targetDirectory}; run it from somewhere else, e.g. Downloads.");
        }

        var trayExecutable = Path.Combine(targetDirectory, TrayExecutableName);
        var uninstaller = Path.Combine(targetDirectory, UninstallExecutableName);

        // Overwrite means replace, not layer: a version that stopped shipping a
        // file must not leave it behind. User data is safe — it lives in
        // %APPDATA%, outside this directory.
        if (Directory.Exists(targetDirectory))
        {
            Directory.Delete(targetDirectory, recursive: true);
        }

        Directory.CreateDirectory(targetDirectory);
        _services.ExtractPayload(targetDirectory);
        if (!File.Exists(trayExecutable))
        {
            throw new InstallerException($"The payload did not contain {TrayExecutableName}.");
        }

        File.Copy(_services.SelfExecutablePath, uninstaller, overwrite: true);

        var estimatedKilobytes = Directory.EnumerateFiles(targetDirectory, "*", SearchOption.AllDirectories)
            .Sum(file => new FileInfo(file).Length) / 1024;
        _services.Registry.Write(new InstalledProduct
        {
            InstallLocation = targetDirectory,
            Version = version,
            UninstallCommand = $"\"{uninstaller}\"",
        }, estimatedKilobytes);

        _services.Shortcuts.Create(ShortcutPath, trayExecutable, ProductName);

        // An autostart entry left by an install at another path would launch a
        // ghost. Whether autostart is on at all stays the user's choice — the
        // StartupApproved marker is left alone — but an existing entry must
        // point here.
        if (_services.Autostart.CurrentCommand() is { } current
            && !current.Contains(targetDirectory, StringComparison.OrdinalIgnoreCase))
        {
            _services.Autostart.SetCommand($"\"{trayExecutable}\"");
        }
    }

    public void Uninstall(string targetDirectory)
    {
        _services.Registry.Delete();

        if (File.Exists(ShortcutPath))
        {
            File.Delete(ShortcutPath);
        }

        _services.Autostart.Remove();

        // The uninstaller runs from inside the target directory, so the
        // directory itself cannot go until this process exits: clear everything
        // else now and schedule the final removal for after we are gone.
        if (!Directory.Exists(targetDirectory))
        {
            return;
        }

        var self = Path.GetFullPath(_services.SelfExecutablePath);
        foreach (var entry in Directory.EnumerateFileSystemEntries(targetDirectory))
        {
            if (string.Equals(Path.GetFullPath(entry), self, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, recursive: true);
            }
            else
            {
                File.Delete(entry);
            }
        }

        RunDetachedSelfDelete(targetDirectory);
    }

    /// <summary>
    /// The classic self-delete: a detached <c>cmd</c> that waits out our
    /// lifetime and then removes the tree. Exposed as a pure string so tests
    /// can assert it without running it.
    /// </summary>
    public static string BuildSelfDeleteArguments(string targetDirectory) =>
        $"/d /c ping -n 3 127.0.0.1 > nul & rd /s /q \"{targetDirectory}\"";

    private void RunDetachedSelfDelete(string targetDirectory) =>
        _services.SpawnSelfDelete(targetDirectory);

    private static bool IsInside(string path, string directory)
    {
        var full = Path.GetFullPath(path);
        var target = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar);
        return full.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
