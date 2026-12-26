using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace JWinTool.Core.Updates;

/// <summary>The outcome of one update check.</summary>
public sealed record UpdateCheckResult(UpdateVersion Current, UpdateManifest? Available)
{
    public bool IsUpdateAvailable => Available is not null;
}

/// <summary>
/// Checks whether a newer release has been published: fetches the signed
/// manifest, verifies it and compares its version with the one running.
/// </summary>
/// <remarks>
/// The manifest is not trusted until its signature has been checked against
/// the public key compiled into the application. A release can briefly serve a
/// manifest and a signature that belong to different versions, so a mismatch
/// re-fetches both once before it is reported as a failure.
/// </remarks>
public sealed class UpdateChecker
{
    /// <summary>The repository whose releases the update source serves.</summary>
    public const string Repository = "j7ur8/JWinTool";

    /// <summary>Where the manifest lives: GitHub's "latest release" asset URL.</summary>
    public const string DefaultManifestUrl =
        "https://github.com/j7ur8/JWinTool/releases/latest/download/latest.json";

    public const string DefaultSignatureUrl = DefaultManifestUrl + ".sig";

    public const int MaxManifestBytes = 64 * 1024;

    public const int MaxSignatureBytes = 4096;

    private readonly HttpClient _client;
    private readonly string _manifestUrl;
    private readonly string _signatureUrl;
    private readonly string _publicKeyBase64;

    public UpdateChecker(HttpClient client, string? manifestUrl = null, string? signatureUrl = null, string? publicKeyBase64 = null)
    {
        _client = client;
        _manifestUrl = manifestUrl ?? DefaultManifestUrl;
        _signatureUrl = signatureUrl ?? DefaultSignatureUrl;
        _publicKeyBase64 = publicKeyBase64 ?? UpdateSignature.PublicKeyBase64;
    }

    /// <summary>
    /// Fetches and verifies the manifest. Returns the manifest regardless of
    /// whether it is newer than <paramref name="current"/>; the caller decides.
    /// </summary>
    public async Task<UpdateCheckResult> CheckAsync(UpdateVersion current, CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var manifest = await FetchVerifiedAsync(cancellationToken).ConfigureAwait(false);
            if (manifest is not null)
            {
                return new UpdateCheckResult(current, manifest.Version > current ? manifest : null);
            }
        }

        throw new UpdateException("The update manifest's signature could not be verified.");
    }

    private async Task<UpdateManifest?> FetchVerifiedAsync(CancellationToken cancellationToken)
    {
        var manifestBytes = await FetchBytesAsync(_manifestUrl, MaxManifestBytes, cancellationToken).ConfigureAwait(false);
        var signatureText = await FetchTextAsync(_signatureUrl, MaxSignatureBytes, cancellationToken).ConfigureAwait(false);

        if (!UpdateSignature.Verify(manifestBytes, signatureText, _publicKeyBase64))
        {
            return null;
        }

        var manifestText = Encoding.UTF8.GetString(manifestBytes);
        if (!UpdateManifest.TryParse(manifestText, Repository, out var manifest, out var error))
        {
            throw new UpdateException(error ?? "The update manifest could not be parsed.");
        }

        return manifest;
    }

    /// <summary>
    /// Fetches one URL and maps every failure to <see cref="UpdateException"/>,
    /// except a cancellation the caller asked for, which stays an
    /// <see cref="OperationCanceledException"/>. The mapping covers the whole
    /// exchange — connect, headers and body — so a timeout while the body is
    /// being read is reported as a failed check rather than mistaken for a
    /// cancellation the user never asked for.
    /// </summary>
    private async Task<byte[]> FetchBytesAsync(string url, int maxBytes, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            EnsureSuccess(response, url);

            var declaredLength = response.Content.Headers.ContentLength;
            if (declaredLength is > -1 && declaredLength > maxBytes)
            {
                throw new UpdateException($"The response from {url} is larger than expected.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > maxBytes)
                {
                    throw new UpdateException($"The response from {url} is larger than expected.");
                }
            }

            return buffer.ToArray();
        }
        catch (UpdateException)
        {
            throw;
        }
        catch (OperationCanceledException error) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("The update check was cancelled.", error, cancellationToken);
        }
        catch (TaskCanceledException error)
        {
            throw new UpdateException($"The request to {url} timed out.", error);
        }
        catch (HttpRequestException error)
        {
            throw new UpdateException($"Could not reach {url}: {Describe(error)}", error);
        }
        catch (IOException error)
        {
            throw new UpdateException($"Could not read the response from {url}: {error.Message}", error);
        }
    }

    private async Task<string> FetchTextAsync(string url, int maxBytes, CancellationToken cancellationToken) =>
        Encoding.UTF8.GetString(await FetchBytesAsync(url, maxBytes, cancellationToken).ConfigureAwait(false)).Trim();

    private static void EnsureSuccess(HttpResponseMessage response, string url)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var status = (int)response.StatusCode;
        var hint = response.StatusCode == HttpStatusCode.NotFound
            ? " (the update manifest is not published yet)"
            : "";
        throw new UpdateException($"The server answered HTTP {status} {response.ReasonPhrase} for {url}{hint}.");
    }

    /// <summary>Names the innermost socket error without echoing the request or proxy address.</summary>
    internal static string Describe(HttpRequestException error)
    {
        var inner = error.InnerException;
        while (inner is not null)
        {
            if (inner is System.Net.Sockets.SocketException socket)
            {
                return socket.SocketErrorCode.ToString();
            }

            inner = inner.InnerException;
        }

        return error.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => "name resolution failed",
            HttpRequestError.ConnectionError => "connection failed",
            HttpRequestError.SecureConnectionError => "TLS handshake failed",
            HttpRequestError.ProxyTunnelError => "proxy tunnel failed",
            _ => error.HttpRequestError.ToString(),
        };
    }
}
