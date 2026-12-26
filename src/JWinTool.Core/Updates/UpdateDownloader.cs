using System.Net.Http;
using System.Security.Cryptography;

namespace JWinTool.Core.Updates;

/// <summary>Where a downloaded installer was written, and what it was checked against.</summary>
public sealed record DownloadedUpdate(string FilePath, long Size, string Sha256);

/// <summary>
/// Downloads the installer a verified manifest names and verifies its SHA-256
/// before it may be run.
/// </summary>
/// <remarks>
/// The installer is written into its own directory under the system temporary
/// folder. SHA-256 is checked while the file is still in that directory: a
/// mismatch deletes the partial file and nothing is ever started.
/// </remarks>
public sealed class UpdateDownloader
{
    /// <summary>Largest installer the check is willing to download.</summary>
    public const long MaxInstallerBytes = 512L * 1024 * 1024;

    private readonly HttpClient _client;

    public UpdateDownloader(HttpClient client) => _client = client;

    public async Task<DownloadedUpdate> DownloadAsync(
        UpdateManifest manifest,
        string? targetDirectory = null,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var platform = manifest.WindowsPlatform;
        var created = string.IsNullOrEmpty(targetDirectory);
        var directory = created
            ? Path.Combine(Path.GetTempPath(), "JWinTool-update-" + Guid.NewGuid().ToString("N"))
            : targetDirectory!;

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, UpdateManifest.InstallerNameFor(manifest.Version));

        try
        {
            using var response = await _client
                .GetAsync(platform.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                throw new UpdateException($"The installer download failed with HTTP {status} {response.ReasonPhrase}.");
            }

            var declaredLength = response.Content.Headers.ContentLength;
            if (declaredLength is > 0 && declaredLength > MaxInstallerBytes)
            {
                throw new UpdateException("The installer is larger than expected.");
            }

            if (platform.Size is { } expected && declaredLength is > 0 && declaredLength != expected)
            {
                throw new UpdateException("The installer size does not match the manifest.");
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var destination = File.Create(path))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxInstallerBytes)
                    {
                        throw new UpdateException("The installer is larger than expected.");
                    }

                    hash.AppendData(buffer, 0, read);
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    progress?.Report(total);
                }
            }

            if (platform.Size is { } expectedSize && total != expectedSize)
            {
                throw new UpdateException("The installer size does not match the manifest.");
            }

            var digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!string.Equals(digest, platform.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdateException("The installer did not match the SHA-256 in the update manifest.");
            }

            return new DownloadedUpdate(path, total, digest);
        }
        catch (Exception error)
        {
            TryDelete(path);
            if (created)
            {
                TryDeleteDirectory(directory);
            }

            if (error is UpdateException)
            {
                throw;
            }

            if (error is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                // The caller asked for it: let the cancellation through as such.
                throw;
            }

            if (error is TaskCanceledException)
            {
                // The HttpClient timeout fired; nobody asked to cancel, so this
                // is a failed download, not a quiet cancellation.
                throw new UpdateException("The installer download timed out.", error);
            }

            if (error is HttpRequestException requestError)
            {
                throw new UpdateException($"The installer download failed: {UpdateChecker.Describe(requestError)}", requestError);
            }

            throw new UpdateException($"The installer could not be saved: {error.Message}", error);
        }
    }

    /// <summary>
    /// Removes update directories left behind by earlier runs that never
    /// completed. The one holding the installer the current run just started is
    /// left alone, because Windows will not delete a running executable.
    /// </summary>
    public static void CleanStaleDirectories(string? keepDirectory = null)
    {
        var root = Path.GetTempPath();
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root, "JWinTool-update-*"))
            {
                if (string.Equals(Path.GetFullPath(directory), keepDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                TryDeleteDirectory(directory);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Housekeeping only; a locked leftover is tried again next launch.
        }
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
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}
