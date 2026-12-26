using System.Net;
using System.Net.Http;

using JWinTool.Core.Updates;

namespace JWinTool.Core.Tests;

public class UpdateDownloaderTests
{
    private static UpdateManifest Manifest(string? sha = null, long? size = null, string url = UpdateTestData.InstallerUrl)
    {
        Assert.True(UpdateManifest.TryParse(
            UpdateTestData.ManifestText("1.0.1", sha, url, size),
            UpdateChecker.Repository,
            out var manifest,
            out var error), error);
        return manifest!;
    }

    private static UpdateDownloader Downloader(FakeUpdateHandler handler) => new(new HttpClient(handler));

    [Fact]
    public async Task DownloadsTheInstallerAndChecksItsSha256()
    {
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.InstallerUrl, UpdateTestData.InstallerBytes);
        using var scratch = new ScratchStore();
        var directory = Path.Combine(scratch.Home, "download");

        var downloaded = await Downloader(handler).DownloadAsync(Manifest(size: UpdateTestData.InstallerBytes.Length), directory);

        Assert.Equal(Path.Combine(directory, "JWinTool-setup-1.0.1.exe"), downloaded.FilePath);
        Assert.Equal(UpdateTestData.InstallerBytes, File.ReadAllBytes(downloaded.FilePath));
        Assert.Equal(UpdateTestData.InstallerSha256, downloaded.Sha256);
        Assert.Equal(UpdateTestData.InstallerBytes.Length, downloaded.Size);
    }

    [Fact]
    public async Task ASha256MismatchIsAnErrorAndTheFileIsRemoved()
    {
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.InstallerUrl, UpdateTestData.InstallerBytes);
        using var scratch = new ScratchStore();
        var directory = Path.Combine(scratch.Home, "download");

        var error = await Assert.ThrowsAsync<UpdateException>(
            () => Downloader(handler).DownloadAsync(Manifest(sha: new string('a', 64)), directory));

        Assert.Contains("SHA-256", error.Message);
        Assert.False(File.Exists(Path.Combine(directory, "JWinTool-setup-1.0.1.exe")));
    }

    [Fact]
    public async Task ASizeMismatchIsAnErrorAndTheFileIsRemoved()
    {
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.InstallerUrl, UpdateTestData.InstallerBytes);
        using var scratch = new ScratchStore();
        var directory = Path.Combine(scratch.Home, "download");

        await Assert.ThrowsAsync<UpdateException>(
            () => Downloader(handler).DownloadAsync(Manifest(size: 999999), directory));

        Assert.False(File.Exists(Path.Combine(directory, "JWinTool-setup-1.0.1.exe")));
    }

    [Fact]
    public async Task A404OnTheInstallerIsAnError()
    {
        var handler = new FakeUpdateHandler();
        using var scratch = new ScratchStore();

        var error = await Assert.ThrowsAsync<UpdateException>(
            () => Downloader(handler).DownloadAsync(Manifest(), Path.Combine(scratch.Home, "download")));
        Assert.Contains("404", error.Message);
    }

    [Fact]
    public async Task ANetworkFailureNamesTheSocketError()
    {
        var handler = new FakeUpdateHandler()
            .MapFault(UpdateTestData.InstallerUrl, () => new HttpRequestException(
                "boom", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)));
        using var scratch = new ScratchStore();

        var error = await Assert.ThrowsAsync<UpdateException>(
            () => Downloader(handler).DownloadAsync(Manifest(), Path.Combine(scratch.Home, "download")));
        Assert.Contains("ConnectionRefused", error.Message);
    }

    [Fact]
    public async Task ACancelledDownloadThrowsOperationCanceledAndLeavesNoFile()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new FakeUpdateHandler()
            .MapFault(UpdateTestData.InstallerUrl, () => new OperationCanceledException(cts.Token));
        using var scratch = new ScratchStore();
        var directory = Path.Combine(scratch.Home, "download");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Downloader(handler).DownloadAsync(Manifest(), directory, cancellationToken: cts.Token));

        Assert.False(File.Exists(Path.Combine(directory, "JWinTool-setup-1.0.1.exe")));
    }

    [Fact]
    public async Task ATimeoutIsAFailedDownloadNotASilentCancellation()
    {
        // HttpClient.Timeout produces TaskCanceledException without the caller
        // cancelling: that must surface as an UpdateException, or the UI would
        // swallow it as "cancelled" and show nobody anything.
        var handler = new FakeUpdateHandler()
            .MapFault(UpdateTestData.InstallerUrl, () => new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout"));
        using var scratch = new ScratchStore();
        var directory = Path.Combine(scratch.Home, "download");

        var error = await Assert.ThrowsAsync<UpdateException>(
            () => Downloader(handler).DownloadAsync(Manifest(), directory));
        Assert.Contains("timed out", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(directory, "JWinTool-setup-1.0.1.exe")));
    }

    [Fact]
    public async Task ReportsProgressWhileDownloading()
    {
        var handler = new FakeUpdateHandler()
            .Map(UpdateTestData.InstallerUrl, UpdateTestData.InstallerBytes);
        using var scratch = new ScratchStore();
        var sync = new RecordingProgress();

        await Downloader(handler).DownloadAsync(Manifest(), Path.Combine(scratch.Home, "download"), sync);

        Assert.Single(sync.Values);
        Assert.Equal(UpdateTestData.InstallerBytes.Length, sync.Values[0]);
    }

    /// <summary>An IProgress that reports synchronously, so the assertion reads the list it writes to.</summary>
    private sealed class RecordingProgress : IProgress<long>
    {
        public List<long> Values { get; } = [];

        public void Report(long value) => Values.Add(value);
    }

    [Fact]
    public void CleanStaleDirectoriesRemovesLeftoversButKeepsTheDirectoryInUse()
    {
        var root = Path.GetTempPath();
        var stale = Path.Combine(root, "JWinTool-update-" + Guid.NewGuid().ToString("N"));
        var keep = Path.Combine(root, "JWinTool-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stale);
        Directory.CreateDirectory(keep);
        try
        {
            File.WriteAllText(Path.Combine(stale, "leftover.exe"), "x");
            File.WriteAllText(Path.Combine(keep, "in-use.exe"), "x");

            UpdateDownloader.CleanStaleDirectories(keep);

            Assert.False(Directory.Exists(stale));
            Assert.True(Directory.Exists(keep));
        }
        finally
        {
            if (Directory.Exists(stale)) Directory.Delete(stale, recursive: true);
            if (Directory.Exists(keep)) Directory.Delete(keep, recursive: true);
        }
    }

    /// <summary>An IProgress that reports synchronously, so the assertion reads the list it writes to.</summary>
    private sealed class SyncProgress(IProgress<long>? progress, Action<long> onReport) : IProgress<long>
    {
        public void Report(long value)
        {
            progress?.Report(value);
            onReport(value);
        }
    }
}
