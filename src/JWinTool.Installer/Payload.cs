using System.IO.Compression;

using JWinTool.Core.Installer;

namespace JWinTool.Installer;

/// <summary>
/// The embedded program payload: one zip with the contents of
/// <c>dist\JWinTool</c>, embedded by build.ps1. A setup without it (a plain
/// dotnet build) refuses to install rather than half-installing.
/// </summary>
internal static class Payload
{
    internal const string ResourceName = "payload.zip";

    internal static bool IsEmbedded =>
        typeof(Payload).Assembly.GetManifestResourceStream(ResourceName) is { Length: > 0 };

    /// <summary>Releases the program payload into the target directory.</summary>
    internal static void Extract(string targetDirectory)
    {
        using var stream = typeof(Payload).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InstallerException("This setup does not carry the program payload; build it with build.ps1.");

        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        archive.ExtractToDirectory(targetDirectory, overwriteFiles: true);
    }
}
