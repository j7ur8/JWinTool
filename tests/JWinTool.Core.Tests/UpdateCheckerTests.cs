using System.Net;
using System.Net.Http;
using System.Text;

using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

public class UpdateCheckerTests
{
    private static UpdateChecker Checker(HttpMessageHandler handler, string publicKey) =>
        new(new HttpClient(handler), UpdateTestData.ManifestUrl, UpdateTestData.SignatureUrl, publicKey);

    private static UpdateVersion V(string text)
    {
        UpdateVersion.TryParse(text, out var version);
        return version;
    }

    [Fact]
    public async Task ANewerSignedManifestIsReportedAsAnUpdate()
    {
        var text = UpdateTestData.ManifestText("1.0.1");
        var (publicKey, signature) = UpdateTestData.Sign(text);
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, text)
            .Map(UpdateTestData.SignatureUrl, signature);

        var result = await Checker(handler, publicKey).CheckAsync(V("1.0.0"));

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.1", result.Available!.Version.ToString());
        Assert.Equal(UpdateTestData.InstallerUrl, result.Available.WindowsPlatform.Url);
    }

    [Fact]
    public async Task TheSameVersionIsNotAnUpdate()
    {
        var text = UpdateTestData.ManifestText("1.0.0");
        var (publicKey, signature) = UpdateTestData.Sign(text);
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, text)
            .Map(UpdateTestData.SignatureUrl, signature);

        var result = await Checker(handler, publicKey).CheckAsync(V("1.0.0"));

        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task AnOlderManifestIsNotAnUpdate()
    {
        var text = UpdateTestData.ManifestText("0.9.0");
        var (publicKey, signature) = UpdateTestData.Sign(text);
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, text)
            .Map(UpdateTestData.SignatureUrl, signature);

        var result = await Checker(handler, publicKey).CheckAsync(V("1.0.0"));

        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task AnUnsignedManifestIsRejected()
    {
        var text = UpdateTestData.ManifestText("9.9.9");
        var (publicKey, _) = UpdateTestData.Sign(text);
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, text)
            .Map(UpdateTestData.SignatureUrl, "bm90LWEtc2lnbmF0dXJl");

        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, publicKey).CheckAsync(V("1.0.0")));
        Assert.Contains("signature", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ATamperedManifestIsRejected()
    {
        var text = UpdateTestData.ManifestText("1.0.1");
        var (publicKey, signature) = UpdateTestData.Sign(text);
        var tampered = text.Replace("1.0.1", "9.9.9", StringComparison.Ordinal);
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, tampered)
            .Map(UpdateTestData.SignatureUrl, signature);

        await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, publicKey).CheckAsync(V("1.0.0")));
    }

    [Fact]
    public async Task AManifestSignedByAnotherKeyIsRejected()
    {
        var text = UpdateTestData.ManifestText("1.0.1");
        var (_, signature) = UpdateTestData.Sign(text);
        var (otherPublicKey, _) = UpdateTestData.Sign("something else");
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, text)
            .Map(UpdateTestData.SignatureUrl, signature);

        await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, otherPublicKey).CheckAsync(V("1.0.0")));
    }

    [Fact]
    public async Task ASignatureMismatchIsRetriedOnceForAVersionChangeMidRelease()
    {
        // First round serves the new manifest with the old signature (a release
        // replacing its assets while the check was running); the second round
        // is consistent. One retry is allowed, so the check succeeds.
        var oldText = UpdateTestData.ManifestText("1.0.0");
        var newText = UpdateTestData.ManifestText("1.0.1");
        var (publicKey, oldSignature) = UpdateTestData.Sign(oldText);
        var (_, newSignature) = UpdateTestData.Sign(newText);

        // Sign both with the same throwaway key so the public key matches both.
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var publicKeyBase64 = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        string SignWithKey(string payload) => Convert.ToBase64String(key.SignData(
            Encoding.UTF8.GetBytes(payload),
            System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        var scripted = new ScriptedHandler(
            new Dictionary<string, Queue<string>>
            {
                [UpdateTestData.ManifestUrl] = new([newText, newText]),
                [UpdateTestData.SignatureUrl] = new([SignWithKey(oldText), SignWithKey(newText)]),
            });

        var result = await new UpdateChecker(new HttpClient(scripted), UpdateTestData.ManifestUrl, UpdateTestData.SignatureUrl, publicKeyBase64)
            .CheckAsync(V("1.0.0"));

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(4, scripted.Requests.Count);
        _ = oldSignature;
        _ = newSignature;
        _ = publicKey;
    }

    [Fact]
    public async Task TwoMismatchedRoundsFailTheCheck()
    {
        var text = UpdateTestData.ManifestText("1.0.1");
        var (publicKey, _) = UpdateTestData.Sign(text);
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.ManifestUrl, text)
            .Map(UpdateTestData.SignatureUrl, "bm90LWEtc2lnbmF0dXJl");

        await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, publicKey).CheckAsync(V("1.0.0")));
    }

    [Fact]
    public async Task A404OnTheManifestIsReportedAsNotPublishedYet()
    {
        var handler = new FakeUpdateHandler();

        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, "AAAA").CheckAsync(V("1.0.0")));
        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task ANetworkFailureNamesTheSocketError()
    {
        var handler = new FakeUpdateHandler()
            .MapFault(UpdateTestData.ManifestUrl, () => new HttpRequestException(
                "boom", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)));

        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, "AAAA").CheckAsync(V("1.0.0")));
        Assert.Contains("HostNotFound", error.Message);
    }

    [Fact]
    public async Task ACancelledCheckThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeUpdateHandler()
            .MapFault(UpdateTestData.ManifestUrl, () => new OperationCanceledException(cts.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Checker(handler, "AAAA").CheckAsync(V("1.0.0"), cts.Token));
    }

    [Fact]
    public async Task ATimeoutIsAFailedCheckNotASilentCancellation()
    {
        // HttpClient's Timeout surfaces as TaskCanceledException without the
        // caller's token being cancelled. That is a failure to report, not a
        // cancellation the user asked for.
        var handler = new FakeUpdateHandler()
            .MapFault(UpdateTestData.ManifestUrl, () => new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout"));

        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, "AAAA").CheckAsync(V("1.0.0")));
        Assert.Contains("timed out", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ATimedOutBodyReadIsAFailedCheck()
    {
        var text = UpdateTestData.ManifestText("1.0.1");
        var (publicKey, signature) = UpdateTestData.Sign(text);
        var handler = new BodyFaultHandler(UpdateTestData.ManifestUrl, () => new TaskCanceledException("timeout while reading"));
        _ = signature;

        var error = await Assert.ThrowsAsync<UpdateException>(() => Checker(handler, publicKey).CheckAsync(V("1.0.0")));
        Assert.Contains("timed out", error.Message, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Answers headers fine but fails when the body is read, like a stalled connection.</summary>
internal sealed class BodyFaultHandler(string url, Func<Exception> fault) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.AbsoluteUri != url)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new FaultingContent(fault),
        });
    }

    private sealed class FaultingContent(Func<Exception> fault) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            throw fault();

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromException<Stream>(fault());

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}

/// <summary>Serves queued bodies in order, one per URL, so a retry gets different bytes.</summary>
internal sealed class ScriptedHandler(Dictionary<string, Queue<string>> responses) : HttpMessageHandler
{
    public List<Uri> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        var queue = responses[request.RequestUri!.AbsoluteUri];
        var body = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body),
        });
    }
}
