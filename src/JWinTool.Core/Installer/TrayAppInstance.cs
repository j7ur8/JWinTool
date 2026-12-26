using System.Diagnostics;

namespace JWinTool.Core.Installer;

/// <summary>One running JWinTool process the installer may have to close.</summary>
public interface ITargetProcess : IDisposable
{
    int Id { get; }

    /// <summary>Asks the process to close its main window; false when there is no such window.</summary>
    bool RequestClose();

    bool WaitForExit(int milliseconds);

    void Kill();
}

/// <summary>The real process wrapper.</summary>
public sealed class TargetProcess : ITargetProcess
{
    private readonly Process _process;

    public TargetProcess(Process process) => _process = process;

    public int Id => _process.Id;

    public bool RequestClose() => _process.CloseMainWindow();

    public bool WaitForExit(int milliseconds) => _process.WaitForExit(milliseconds);

    public void Kill()
    {
        _process.Kill(entireProcessTree: true);
        _process.WaitForExit(5000);
    }

    public void Dispose() => _process.Dispose();
}

/// <summary>
/// Detects and closes the running tray application before its files are
/// replaced. The tray app holds <c>Local\JWinTool.SingleInstance</c> for its
/// whole lifetime, so the mutex is the reliable "is it running" signal —
/// scanning by process name would also match a developer's dist copy that is
/// not the installation being replaced.
/// </summary>
/// <remarks>
/// The process list is injected so tests can drive the close-then-kill order
/// against fakes; the mutex probe stays real because a live mutex is exactly
/// what production exercises.
/// </remarks>
public sealed class TrayAppInstance
{
    private readonly string _mutexName;
    private readonly Func<IReadOnlyList<ITargetProcess>> _runningProcesses;

    public TrayAppInstance(string? mutexName = null, Func<IReadOnlyList<ITargetProcess>>? runningProcesses = null)
    {
        _mutexName = mutexName ?? DefaultMutexName;
        _runningProcesses = runningProcesses ?? ReadProcessesByName;
    }

    /// <summary>The tray app's own single-instance mutex (per-session, see Program.cs).</summary>
    public const string DefaultMutexName = @"Local\JWinTool.SingleInstance";

    private const string ProcessName = "JWinTool";

    public bool IsRunning
    {
        get
        {
            try
            {
                using var mutex = Mutex.OpenExisting(_mutexName);
                return true;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Asks every running instance to close, waits out
    /// <paramref name="gracePeriod"/>, then kills whatever is left.
    /// Returns the process ids that had to be killed.
    /// </summary>
    public IReadOnlyList<int> CloseRunningInstances(TimeSpan gracePeriod)
    {
        var killed = new List<int>();
        var processes = _runningProcesses();
        try
        {
            foreach (var process in processes)
            {
                process.RequestClose();
            }

            var deadline = DateTime.UtcNow + gracePeriod;
            foreach (var process in processes)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (process.WaitForExit((int)Math.Max(0, remaining.TotalMilliseconds)))
                {
                    continue;
                }

                process.Kill();
                killed.Add(process.Id);
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return killed;
    }

    private static IReadOnlyList<ITargetProcess> ReadProcessesByName() =>
        Process.GetProcessesByName(ProcessName).Select(process => (ITargetProcess)new TargetProcess(process)).ToList();
}
