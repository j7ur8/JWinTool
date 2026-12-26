using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

/// <summary>
/// A hermetic scratch store: temporary home directory, fake <c>%APPDATA%</c>, and
/// an in-memory registry substitute. Nothing here touches the real user profile,
/// so the suite can run without side effects.
/// </summary>
internal sealed class ScratchStore : IDisposable
{
    private readonly string _root;

    public ScratchStore()
    {
        _root = Path.Combine(Path.GetTempPath(), "jwintool-tests", Guid.NewGuid().ToString("N"));
        AppData = Path.Combine(_root, "AppData", "Roaming");
        Directory.CreateDirectory(AppData);

        var (registry, variables, systemProxy) = ProxyRegistryContext.InMemoryWithHandles();
        Variables = variables;
        SystemProxy = systemProxy;

        Context = new ProxyFileContext
        {
            HomeDirectory = _root,
            EnvironmentLookup = name => name.ToUpperInvariant() switch
            {
                "USERPROFILE" => _root,
                "APPDATA" => AppData,
                _ => null,
            },
            Registry = registry,
        };
    }

    public ProxyFileContext Context { get; }

    public string AppData { get; }

    /// <summary>Backing store for the fake user environment block.</summary>
    public Dictionary<string, string> Variables { get; }

    public InMemorySystemProxyStore SystemProxy { get; }

    public string Home => _root;

    public string Resolve(string relative) =>
        Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));

    public bool Exists(string relative) => File.Exists(Resolve(relative));

    public string Read(string relative) => File.ReadAllText(Resolve(relative));

    public void Write(string relative, string content)
    {
        var path = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public List<string> Files(string relativeDirectory) =>
        Directory.Exists(Resolve(relativeDirectory))
            ? Directory.EnumerateFiles(Resolve(relativeDirectory))
                .Select(Path.GetFileName)
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList()
            : [];

    /// <summary>A profile with a single http proxy, the shape most tests need.</summary>
    public static ProxyProfile Profile(string name, string httpProxy = "http://127.0.0.1:7890") => new()
    {
        Name = name,
        State = new ProxyState { HttpProxy = httpProxy },
    };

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
}
