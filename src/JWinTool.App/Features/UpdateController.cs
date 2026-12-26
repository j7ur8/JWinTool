using System.Diagnostics;
using System.Reflection;

using JWinTool.Core.Proxy;
using JWinTool.Core.Updates;

namespace JWinTool.App.Features;

/// <summary>
/// The update behaviour behind the tray's "Check for Updates…" entry: a check
/// shortly after launch, a check the user asks for, and installing a newer
/// release once the user confirms.
/// </summary>
/// <remarks>
/// Mirrors AI SSH's updater: the automatic check stays quiet about being up to
/// date and about failing (both go to a trace), while a check the user asked
/// for reports its outcome either way. An available update always asks; nothing
/// is downloaded or run without the user choosing Install. One check or
/// download runs at a time, and nothing is shown after the context is disposed.
/// </remarks>
internal sealed class UpdateController : IDisposable
{
    /// <summary>Delay before the automatic check, so a cold start is not competing with it.</summary>
    internal static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(8);

    /// <summary>How long to wait for the Clear Screen curtain to go away before re-trying.</summary>
    private static readonly TimeSpan CleaningModeRecheck = TimeSpan.FromSeconds(2);

    private readonly UiDispatcher _dispatcher;
    private readonly ProxyFileContext _context;
    private readonly Func<bool> _cleaningModeRunning;
    private readonly Action<string, string, MessageBoxIcon> _showMessage;
    private readonly Func<UpdateManifest, UpdateVersion, bool> _confirmInstall;
    private readonly Action<string> _launchInstaller;
    private readonly Func<UpdateProxy?, HttpClient> _createClient;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _trackLock = new();
    private readonly List<Task> _inFlight = [];
    private CancellationTokenSource? _startupDelay;
    private volatile bool _disposed;
    private volatile bool _manualCheckRequested;

    public UpdateController(
        UiDispatcher dispatcher,
        ProxyFileContext context,
        Func<bool> cleaningModeRunning,
        Action<string, string, MessageBoxIcon> showMessage,
        Func<UpdateManifest, UpdateVersion, bool> confirmInstall,
        Action<string> launchInstaller,
        Func<UpdateProxy?, HttpClient>? createClient = null)
    {
        _dispatcher = dispatcher;
        _context = context;
        _cleaningModeRunning = cleaningModeRunning;
        _showMessage = showMessage;
        _confirmInstall = confirmInstall;
        _launchInstaller = launchInstaller;
        _createClient = createClient ?? (proxy => UpdateHttpClientFactory.Create(proxy));
    }

    /// <summary>The version this build reports, without the <c>+hash</c> suffix.</summary>
    internal static string CurrentVersion =>
        UpdateVersion.ReadCurrent(
            typeof(UpdateController).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>Set once a check found an update and the user chose Install.</summary>
    public bool InstallRequested { get; private set; }

    /// <summary>Starts the delayed automatic check and returns immediately.</summary>
    public void ScheduleStartupCheck()
    {
        lock (_trackLock)
        {
            if (_disposed)
            {
                return;
            }

            var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _startupDelay = cts;
            _inFlight.Add(Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(StartupDelay, cts.Token).ConfigureAwait(false);
                    if (cts.IsCancellationRequested || _manualCheckRequested)
                    {
                        // A check the user ran during the delay already answered the question.
                        return;
                    }

                    await RunAsync(manual: false, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }));
        }
    }

    /// <summary>Runs a check the user asked for; its outcome is always reported.</summary>
    public void CheckNow()
    {
        lock (_trackLock)
        {
            if (_disposed)
            {
                return;
            }

            _manualCheckRequested = true;
            _inFlight.Add(RunAsync(manual: true, _lifetime.Token));
        }
    }

    /// <summary>
    /// The automatic path: if the Clear Screen curtain is up, wait until it has
    /// gone and run the check then, rather than losing the launch check for the
    /// rest of the session.
    /// </summary>
    private async Task<bool> WaitUntilNotCleaningAsync(CancellationToken cancellationToken)
    {
        while (_cleaningModeRunning())
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            await Task.Delay(CleaningModeRecheck, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private async Task RunAsync(bool manual, CancellationToken cancellationToken)
    {
        var entered = false;
        try
        {
            // Waiting for the gate can be cancelled too, so it is inside the
            // try: a cancellation while queued must not escape as an unobserved
            // task exception.
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            entered = true;

            if (_disposed)
            {
                return;
            }

            if (!manual && !await WaitUntilNotCleaningAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            if (!UpdateVersion.TryParse(CurrentVersion, out var current))
            {
                Report(manual, $"This build reports an unknown version \"{CurrentVersion}\".", failed: true, afterConfirmation: false);
                return;
            }

            UpdateProxy? proxy;
            try
            {
                // One snapshot per check: changing the proxy setting while a
                // check runs takes effect on the next check.
                proxy = new UpdateProxyStore(_context).Load();
            }
            catch (UpdateProxyException error)
            {
                // A broken update-proxy setting is reported even when the check
                // was automatic: it is a configuration mistake the user should
                // see, and the check deliberately does not fall back to a direct
                // connection.
                Report(manual: true, error.Message, failed: true, afterConfirmation: false);
                return;
            }

            using var client = _createClient(proxy);
            UpdateManifest? available;
            try
            {
                available = (await new UpdateChecker(client).CheckAsync(current, cancellationToken).ConfigureAwait(false)).Available;
            }
            catch (UpdateException error)
            {
                Report(manual, $"Could not check for updates.\n\n{error.Message}", failed: true, afterConfirmation: false);
                return;
            }

            if (available is null)
            {
                Report(manual, $"You're up to date. JWinTool {current} is installed.", failed: false, afterConfirmation: false);
                return;
            }

            if (!await ConfirmInstallAsync(available, current).ConfigureAwait(false))
            {
                return;
            }

            InstallRequested = true;
            DownloadedUpdate downloaded;
            try
            {
                // The check client's 30-second timeout suits two small files; an
                // installer is tens of megabytes and gets its own, longer limit.
                client.Timeout = UpdateHttpClientFactory.DownloadTimeout;
                downloaded = await new UpdateDownloader(client)
                    .DownloadAsync(available, targetDirectory: null, progress: null, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (UpdateException error)
            {
                var message = error.Message.Contains("SHA-256", StringComparison.Ordinal)
                    ? $"The update could not be verified. Installation was cancelled.\n\n{error.Message}"
                    : $"Could not download the update.\n\n{error.Message}";
                Report(manual: true, message, failed: true, afterConfirmation: true);
                return;
            }

            if (!await LaunchInstallerAsync(downloaded.FilePath).ConfigureAwait(false))
            {
                Report(manual: true, "The update could not be started. JWinTool keeps running.", failed: true, afterConfirmation: true);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            // Nothing above should throw something unhandled; if it does, say so
            // rather than leaving an unobserved task exception behind.
            Trace.WriteLine($"update check failed unexpectedly: {error}");
            Report(manual, $"Could not check for updates.\n\n{error.Message}", failed: true, afterConfirmation: false);
        }
        finally
        {
            if (entered)
            {
                _gate.Release();
            }
        }
    }

    /// <summary>Asks on the UI thread whether to install the update that was found.</summary>
    private Task<bool> ConfirmInstallAsync(UpdateManifest manifest, UpdateVersion current)
    {
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try
            {
                completed.TrySetResult(!_disposed && _confirmInstall(manifest, current));
            }
            catch (Exception error)
            {
                completed.TrySetException(error);
            }
        });
        return completed.Task;
    }

    /// <summary>Starts the installer on the UI thread and reports whether it was started.</summary>
    private Task<bool> LaunchInstallerAsync(string installerPath)
    {
        var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                completed.TrySetResult(false);
                return;
            }

            try
            {
                _launchInstaller(installerPath);
                completed.TrySetResult(true);
            }
            catch (Exception)
            {
                completed.TrySetResult(false);
            }
        });
        return completed.Task;
    }

    /// <summary>
    /// Shows an outcome dialog only when it is the user's or a consequence of
    /// their Install choice; an automatic check's up-to-date or failed result
    /// is written to the trace instead.
    /// </summary>
    private void Report(bool manual, string text, bool failed, bool afterConfirmation)
    {
        if (!manual && !afterConfirmation)
        {
            Trace.WriteLine(failed ? $"update check failed: {text}" : $"update check: {text}");
            return;
        }

        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _showMessage("Check for Updates", text, failed ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
        });
    }

    /// <summary>
    /// Cancels whatever is in flight and releases the cancellation sources only
    /// once those tasks have finished with them: disposing a source while a
    /// token derived from it is still in use is not allowed.
    /// </summary>
    /// <remarks>
    /// Registration and the closing check share <see cref="_trackLock"/>, so a
    /// task that started just as Dispose ran is either in the snapshot or was
    /// refused: no task can be added after the snapshot is taken.
    /// </remarks>
    public void Dispose()
    {
        Task[] pending;
        lock (_trackLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lifetime.Cancel();
            pending = [.. _inFlight];
        }

        _ = Task.WhenAll(pending).ContinueWith(
            _ =>
            {
                _startupDelay?.Dispose();
                _lifetime.Dispose();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
