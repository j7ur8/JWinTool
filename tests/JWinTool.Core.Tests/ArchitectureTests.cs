using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

/// <summary>
/// The engine must not depend on a UI framework: that is what lets the CLI run
/// without a message loop and keeps the whole proxy engine testable. The macOS
/// original maintained this by convention; here it is enforced.
/// </summary>
public class ArchitectureTests
{
    [Fact]
    public void TheCoreAssemblyReferencesNoUiFramework()
    {
        var referenced = typeof(ProfileStore).Assembly
            .GetReferencedAssemblies()
            .Select(assembly => assembly.Name)
            .ToList();

        Assert.DoesNotContain("System.Windows.Forms", referenced);
        Assert.DoesNotContain("PresentationFramework", referenced);
        Assert.DoesNotContain("PresentationCore", referenced);
        Assert.DoesNotContain("WindowsBase", referenced);
    }

    [Fact]
    public void TheEngineNeverReachesIntoTheRegistryDirectly()
    {
        // Registry access belongs to WinInetSystemProxyStore, StartupRegistration,
        // SystemEnvironment, and the installer's UninstallRegistryStore /
        // StartupAutostartStore, which sit behind injectable seams. The rest of
        // the engine works through ProxyRegistryContext.
        var assembly = typeof(ProfileStore).Assembly;
        var offenders = new List<string>();

        foreach (var type in assembly.GetTypes())
        {
            if (type.Name is "WinInetSystemProxyStore" or "StartupRegistration" or "SystemEnvironment"
                or "UninstallRegistryStore" or "StartupAutostartStore")
            {
                continue;
            }

            var usesRegistry = type.GetMethods(
                    System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic
                    | System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Static
                    | System.Reflection.BindingFlags.DeclaredOnly)
                .Any(method => method.GetMethodBody()?.LocalVariables
                    .Any(variable => variable.LocalType?.FullName?.StartsWith("Microsoft.Win32.Registry", StringComparison.Ordinal) == true) == true);

            if (usesRegistry)
            {
                offenders.Add(type.FullName ?? type.Name);
            }
        }

        Assert.Empty(offenders);
    }
}
