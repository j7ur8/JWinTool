using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

/// <summary>
/// A scripted <see cref="HttpMessageHandler"/> for the update checker and
/// downloader tests: each URL maps to a status and a body, and every request
/// that was made is recorded so a test can assert the proxy or URL contract.
/// </summary>
internal sealed class FakeUpdateHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _responses = new(StringComparer.Ordinal);

    public List<Uri> Requests { get; } = [];

    public FakeUpdateHandler Map(string url, byte[] body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _responses[url] = () => new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(body),
        };
        return this;
    }

    public FakeUpdateHandler Map(string url, string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Map(url, Encoding.UTF8.GetBytes(body), status);

    public FakeUpdateHandler MapFault(string url, Func<Exception> fault)
    {
        _responses[url] = () => throw fault();
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        var key = request.RequestUri!.AbsoluteUri;
        if (!_responses.TryGetValue(key, out var factory))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                RequestMessage = request,
            });
        }

        try
        {
            return Task.FromResult(factory());
        }
        catch (Exception error)
        {
            return Task.FromException<HttpResponseMessage>(error);
        }
    }
}

/// <summary>Helpers shared by the checker and downloader tests.</summary>
internal static class UpdateTestData
{
    public const string ManifestUrl = "https://updates.test/latest.json";

    public const string SignatureUrl = "https://updates.test/latest.json.sig";

    public const string InstallerUrl = "https://github.com/j7ur8/JWinTool/releases/download/v1.0.1/JWinTool-setup-1.0.1.exe";

    public static readonly byte[] InstallerBytes = Encoding.UTF8.GetBytes("a pretend installer payload");

    public static string InstallerSha256 => Convert.ToHexString(SHA256.HashData(InstallerBytes)).ToLowerInvariant();

    public static string InstallerUrlFor(string version) =>
        $"https://github.com/j7ur8/JWinTool/releases/download/v{version}/JWinTool-setup-{version}.exe";

    public static string ManifestText(
        string version = "1.0.1",
        string? sha = null,
        string? url = null,
        long? size = null,
        string notes = "Bug fixes.")
    {
        var sizeField = size is null ? "" : $",\"size\":{size}";
        return $"{{\"version\":\"{version}\",\"pub_date\":\"2026-12-26T12:00:00Z\",\"notes\":\"{notes}\","
            + $"\"platforms\":{{\"windows-x86_64\":{{\"url\":\"{url ?? InstallerUrlFor(version)}\",\"sha256\":\"{sha ?? InstallerSha256}\"{sizeField}}}}}}}";
    }

    public static (string PublicKeyBase64, string SignatureBase64) Sign(string manifestText, ECDsa? key = null)
    {
        var owned = key is null;
        key ??= ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            var bytes = Encoding.UTF8.GetBytes(manifestText);
            var signature = key.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Convert.ToBase64String(signature));
        }
        finally
        {
            if (owned)
            {
                key.Dispose();
            }
        }
    }
}
