using Microsoft.Win32;

using JWinTool.Core.Installer;

namespace JWinTool.Core.Tests;

/// <summary>
/// The install and uninstall flows against fakes and scratch directories:
/// what lands on disk, what lands in the registry, and what survives.
/// Nothing here touches the real Program Files or machine hive.
/// </summary>
public class InstallerOperationsTests : IDisposable
{
    private readonly string _root;
    private readonly string _payloadSource;
    private readonly string _selfPath;
    private readonly string _startMenu;
    private readonly string _settings;

    private FakeUninstallRegistry Registry { get; } = new();
    private FakeAutostart Autostart { get; } = new();
    private FakeShortcuts Shortcuts { get; } = new();
    private List<string> SelfDeleteTargets { get; } = [];

    public InstallerOperationsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "jwintool-installer-tests", Guid.NewGuid().ToString("N"));
        _payloadSource = Path.Combine(_root, "payload");
        _startMenu = Path.Combine(_root, "Start Menu", "Programs");
        var appData = Path.Combine(_root, "AppData", "Roaming");
        _settings = Path.Combine(appData, "JWinTool", "settings.json");
        Directory.CreateDirectory(_payloadSource);
        Directory.CreateDirectory(_startMenu);
        Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
        File.WriteAllText(Path.Combine(_payloadSource, "JWinTool.exe"), new string('x', 2048));
        File.WriteAllText(Path.Combine(_payloadSource, "runtime.dll"), new string('x', 2048));
        _selfPath = Path.Combine(_root, "Downloads", "JWinTool.Setup.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(_selfPath)!);
        File.WriteAllText(_selfPath, "setup");

        File.WriteAllText(_settings, "{}");
    }

    private InstallOperations Operations(string? selfPath = null) => new(new InstallerServices
    {
        Registry = Registry,
        Autostart = Autostart,
        Shortcuts = Shortcuts,
        ExtractPayload = target => CopyDirectory(_payloadSource, target),
        SelfExecutablePath = selfPath ?? _selfPath,
        CommonStartMenuPrograms = () => _startMenu,
        SpawnSelfDelete = target => SelfDeleteTargets.Add(target),
    });

    private string TargetDirectory => Path.Combine(_root, "Program Files", "JWinTool");

    [Fact]
    public void AFreshInstallWritesTheProgramTheRegistryEntryAndTheShortcut()
    {
        Operations().Install(TargetDirectory, "1.2.3");

        Assert.True(File.Exists(Path.Combine(TargetDirectory, "JWinTool.exe")));
        Assert.True(File.Exists(Path.Combine(TargetDirectory, "Uninstall.exe")));

        var product = Registry.Product;
        Assert.NotNull(product);
        Assert.Equal(TargetDirectory, product.InstallLocation);
        Assert.Equal("1.2.3", product.Version);
        Assert.Equal($"\"{Path.Combine(TargetDirectory, "Uninstall.exe")}\"", product.UninstallCommand);
        Assert.True(Registry.EstimatedKilobytes > 0);

        var shortcut = Assert.Single(Shortcuts.Created);
        Assert.Equal(Path.Combine(_startMenu, "JWinTool.lnk"), shortcut.Path);
        Assert.Equal(Path.Combine(TargetDirectory, "JWinTool.exe"), shortcut.Target);
    }

    [Fact]
    public void AnOverwriteWipesStaleFilesButKeepsUserSettings()
    {
        Directory.CreateDirectory(TargetDirectory);
        File.WriteAllText(Path.Combine(TargetDirectory, "stale.dll"), "only the old version had this");

        Operations().Install(TargetDirectory, "1.2.3");

        Assert.False(File.Exists(Path.Combine(TargetDirectory, "stale.dll")));
        Assert.True(File.Exists(_settings));
    }

    [Fact]
    public void AnInstallRefusesToRunFromInsideTheTargetDirectory()
    {
        var inside = Path.Combine(TargetDirectory, "Uninstall.exe");

        var error = Assert.Throws<InstallerException>(() => Operations(selfPath: inside).Install(TargetDirectory, "1.2.3"));
        Assert.Contains(TargetDirectory, error.Message);
    }

    [Fact]
    public void AnInstallRefreshesAnAutostartEntryThatPointsSomewhereElse()
    {
        Autostart.Command = "\"D:\\old\\JWinTool.exe\"";

        Operations().Install(TargetDirectory, "1.2.3");

        Assert.Equal($"\"{Path.Combine(TargetDirectory, "JWinTool.exe")}\"", Autostart.Command);
    }

    [Fact]
    public void AnInstallLeavesAnAutostartEntryThatAlreadyPointsHere()
    {
        var command = $"\"{Path.Combine(TargetDirectory, "JWinTool.exe")}\"";
        Autostart.Command = command;

        Operations().Install(TargetDirectory, "1.2.3");

        Assert.Equal(command, Autostart.Command);
        Assert.Equal(0, Autostart.SetCount);
    }

    [Fact]
    public void AnUninstallRemovesEverythingItInstalled()
    {
        Operations().Install(TargetDirectory, "1.2.3");
        Autostart.SetCount = 0;

        Operations().Uninstall(TargetDirectory);

        Assert.True(Registry.Deleted);
        Assert.False(File.Exists(Path.Combine(_startMenu, "JWinTool.lnk")));
        Assert.True(Autostart.Removed);
        // The uninstaller itself lives elsewhere in this fixture, so the whole
        // tree goes; the scheduled removal only has an empty shell to drop.
        Assert.Empty(Directory.GetFileSystemEntries(TargetDirectory));
        Assert.Equal(TargetDirectory, Assert.Single(SelfDeleteTargets));
        Assert.True(File.Exists(_settings));
    }

    [Fact]
    public void AnUninstallKeepsItselfForTheScheduledRemoval()
    {
        Operations().Install(TargetDirectory, "1.2.3");
        var inside = Path.Combine(TargetDirectory, "Uninstall.exe");

        Operations(selfPath: inside).Uninstall(TargetDirectory);

        Assert.Equal([inside], Directory.GetFileSystemEntries(TargetDirectory));
    }

    [Fact]
    public void TheSelfDeleteArgumentsQuoteTheDirectory()
    {
        var arguments = InstallOperations.BuildSelfDeleteArguments(@"C:\Program Files\JWinTool");

        Assert.Contains("ping -n 3", arguments);
        Assert.Contains("rd /s /q \"C:\\Program Files\\JWinTool\"", arguments);
    }

    [Fact]
    public void TheDetectorTrustsTheRegistryEntry()
    {
        Registry.Product = new InstalledProduct
        {
            InstallLocation = "C:\\custom",
            Version = "9.9.9",
            UninstallCommand = "\"C:\\custom\\Uninstall.exe\"",
        };

        var detected = new InstallationDetector(Registry, () => _root).Detect();

        Assert.NotNull(detected);
        Assert.Equal("C:\\custom", detected.InstallLocation);
        Assert.Equal("9.9.9", detected.Version);
    }

    [Fact]
    public void TheDetectorFallsBackToTheProgramFilesFolder()
    {
        var location = Path.Combine(_root, "JWinTool");
        Directory.CreateDirectory(location);
        File.WriteAllText(Path.Combine(location, "JWinTool.exe"), "tray");

        var detected = new InstallationDetector(Registry, () => _root).Detect();

        Assert.NotNull(detected);
        Assert.Equal(location, detected.InstallLocation);
        Assert.Equal("unknown", detected.Version);
    }

    [Fact]
    public void TheDetectorReportsNothingWhenNothingIsInstalled()
    {
        Assert.Null(new InstallationDetector(Registry, () => _root).Detect());
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
    }

    private sealed class FakeUninstallRegistry : IUninstallRegistry
    {
        public InstalledProduct? Product { get; set; }

        public long EstimatedKilobytes { get; private set; }

        public bool Deleted { get; private set; }

        public InstalledProduct? Read() => Product;

        public void Write(InstalledProduct product, long estimatedSizeKilobytes)
        {
            Product = product;
            EstimatedKilobytes = estimatedSizeKilobytes;
        }

        public void Delete()
        {
            Deleted = true;
            Product = null;
        }
    }

    private sealed class FakeAutostart : IStartupAutostart
    {
        public string? Command { get; set; }

        public bool Removed { get; private set; }

        public int SetCount { get; set; }

        public string? CurrentCommand() => Command;

        public void SetCommand(string command)
        {
            Command = command;
            SetCount++;
        }

        public void Remove()
        {
            Removed = true;
            Command = null;
        }
    }

    private sealed class FakeShortcuts : IShortcutFactory
    {
        public List<(string Path, string Target)> Created { get; } = [];

        public void Create(string shortcutPath, string targetPath, string description) =>
            Created.Add((shortcutPath, targetPath));
    }
}

/// <summary>
/// The registry store round-trips through a real (but scratch) registry key,
/// so the value kinds and the read-after-delete semantics are pinned down
/// without writing to the machine hive.
/// </summary>
public class UninstallRegistryStoreTests
{
    [Fact]
    public void TheEntryRoundTripsAndDeletesCleanly()
    {
        var scratchPath = @"Software\JWinTool\Tests\" + Guid.NewGuid().ToString("N");
        try
        {
            using var scratch = Registry.CurrentUser.CreateSubKey(scratchPath, writable: true);
            var store = new UninstallRegistryStore(scratch);

            Assert.Null(store.Read());

            store.Write(new InstalledProduct
            {
                InstallLocation = @"C:\Program Files\JWinTool",
                Version = "1.2.3",
                UninstallCommand = "\"C:\\Program Files\\JWinTool\\Uninstall.exe\"",
            }, estimatedSizeKilobytes: 12345);

            var read = store.Read();
            Assert.NotNull(read);
            Assert.Equal("1.2.3", read.Version);
            using var written = scratch.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\JWinTool");
            Assert.Equal(12345, written?.GetValue("EstimatedSize"));

            store.Delete();
            Assert.Null(store.Read());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(scratchPath, throwOnMissingSubKey: false);
        }
    }
}
