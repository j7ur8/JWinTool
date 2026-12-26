using System.Text.Json;

namespace JWinTool.Core.Updates;

/// <summary>
/// A failure that surfaces to the user as "could not check for updates" or
/// "could not download the update", with a message written for a person.
/// </summary>
public class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }

    public UpdateException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// A failure in the saved update-proxy setting. It is deliberately its own type
/// so a broken setting is never mistaken for "no proxy configured".
/// </summary>
public sealed class UpdateProxyException : UpdateException
{
    public UpdateProxyException(string message) : base(message) { }

    public UpdateProxyException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The Windows installer an update manifest names.</summary>
public sealed record UpdatePlatform(string Url, string Sha256, long? Size);

/// <summary>
/// The update manifest a release publishes as <c>latest.json</c>.
/// </summary>
/// <remarks>
/// The manifest is only trusted after its signature has been verified; this
/// type deals with its shape, and checks that it points inside the repository
/// that is supposed to have published it, over https, at a file named for the
/// version it declares.
/// </remarks>
public sealed record UpdateManifest(UpdateVersion Version, DateTimeOffset? PublishedAt, string Notes, UpdatePlatform WindowsPlatform)
{
    public const string PlatformKey = "windows-x86_64";

    /// <summary>The installer file name the manifest must name for a version.</summary>
    public static string InstallerNameFor(UpdateVersion version) => $"JWinTool-setup-{version}.exe";

    public static bool TryParse(string json, string repository, out UpdateManifest? manifest, out string? error)
    {
        manifest = null;
        error = null;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            error = $"The update manifest is not valid JSON: {exception.Message}";
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "The update manifest is not a JSON object.";
                return false;
            }

            if (!root.TryGetProperty("version", out var versionElement)
                || versionElement.ValueKind != JsonValueKind.String
                || !UpdateVersion.TryParse(versionElement.GetString(), out var version))
            {
                error = "The update manifest has no valid version.";
                return false;
            }

            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("pub_date", out var dateElement) && dateElement.ValueKind == JsonValueKind.String)
            {
                if (DateTimeOffset.TryParse(dateElement.GetString(), out var parsedDate))
                {
                    publishedAt = parsedDate;
                }
            }

            var notes = "";
            if (root.TryGetProperty("notes", out var notesElement) && notesElement.ValueKind == JsonValueKind.String)
            {
                notes = notesElement.GetString() ?? "";
            }

            if (!root.TryGetProperty("platforms", out var platformsElement)
                || platformsElement.ValueKind != JsonValueKind.Object
                || !platformsElement.TryGetProperty(PlatformKey, out var platformElement)
                || platformElement.ValueKind != JsonValueKind.Object)
            {
                error = $"The update manifest has no {PlatformKey} entry.";
                return false;
            }

            string? urlError = null;
            if (!platformElement.TryGetProperty("url", out var urlElement)
                || urlElement.ValueKind != JsonValueKind.String
                || !TryValidateUrl(urlElement.GetString(), repository, version, out urlError))
            {
                error = urlError ?? "The update manifest has no valid installer URL.";
                return false;
            }

            if (!platformElement.TryGetProperty("sha256", out var shaElement)
                || shaElement.ValueKind != JsonValueKind.String
                || !IsSha256(shaElement.GetString()))
            {
                error = "The update manifest has no valid sha256.";
                return false;
            }

            long? size = null;
            if (platformElement.TryGetProperty("size", out var sizeElement))
            {
                if (sizeElement.ValueKind != JsonValueKind.Number
                    || !sizeElement.TryGetInt64(out var parsedSize)
                    || parsedSize <= 0)
                {
                    error = "The update manifest has an invalid installer size.";
                    return false;
                }

                size = parsedSize;
            }

            manifest = new UpdateManifest(
                version,
                publishedAt,
                notes,
                new UpdatePlatform(
                    urlElement.GetString()!,
                    shaElement.GetString()!.ToLowerInvariant(),
                    size));
            return true;
        }
    }

    private static bool TryValidateUrl(string? text, string repository, UpdateVersion version, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(text)
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "The update manifest's installer URL is not an https URL.";
            return false;
        }

        if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            error = "The update manifest's installer URL does not point at github.com.";
            return false;
        }

        var expectedPrefix = $"/{repository}/releases/download/";
        if (!uri.AbsolutePath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            error = $"The update manifest's installer URL is not inside {repository}.";
            return false;
        }

        var fileName = Path.GetFileName(uri.AbsolutePath);
        if (!string.Equals(fileName, InstallerNameFor(version), StringComparison.Ordinal))
        {
            error = $"The update manifest's installer URL does not name {InstallerNameFor(version)}.";
            return false;
        }

        return true;
    }

    private static bool IsSha256(string? text)
    {
        if (text is null || text.Length != 64)
        {
            return false;
        }

        foreach (var character in text)
        {
            var isHex = character is >= '0' and <= '9'
                or >= 'a' and <= 'f'
                or >= 'A' and <= 'F';
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
