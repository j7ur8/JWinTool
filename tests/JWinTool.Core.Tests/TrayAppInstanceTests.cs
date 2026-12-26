using JWinTool.Core.Installer;

namespace JWinTool.Core.Tests;

/// <summary>
/// The running-instance gate: the mutex decides "is it running", and closing
/// escalates from a polite close request to a kill only after the grace
/// period runs out.
/// </summary>
public class TrayAppInstanceTests
{
    [Fact]
    public void IsRunningTracksTheMutex()
    {
        var name = $@"Local\JWinTool.Tests.{Guid.NewGuid():N}";
        var instance = new TrayAppInstance(name);

        Assert.False(instance.IsRunning);

        using (var held = new Mutex(true, name, out _))
        {
            Assert.True(instance.IsRunning);
        }

        Assert.False(instance.IsRunning);
    }

    [Fact]
    public void AProcessThatClosesOnRequestIsNeverKilled()
    {
        var process = new FakeProcess(exitsOnWait: true);

        var killed = new TrayAppInstance(runningProcesses: () => [process])
            .CloseRunningInstances(TimeSpan.FromSeconds(3));

        Assert.True(process.CloseRequested);
        Assert.False(process.KillCalled);
        Assert.Empty(killed);
    }

    [Fact]
    public void AStubbornProcessIsKilledAfterTheGracePeriod()
    {
        var process = new FakeProcess(exitsOnWait: false);

        var killed = new TrayAppInstance(runningProcesses: () => [process])
            .CloseRunningInstances(TimeSpan.FromMilliseconds(50));

        Assert.True(process.CloseRequested);
        Assert.True(process.KillCalled);
        Assert.Equal([process.Id], killed);
    }

    [Fact]
    public void EveryProcessIsAskedToCloseBeforeAnyWaitingStarts()
    {
        var first = new FakeProcess(exitsOnWait: true);
        var second = new FakeProcess(exitsOnWait: true);
        var order = new List<string>();
        first.OnRequestClose = () => order.Add("close-first");
        second.OnRequestClose = () => order.Add("close-second");
        first.OnWait = () => order.Add("wait-first");
        second.OnWait = () => order.Add("wait-second");

        new TrayAppInstance(runningProcesses: () => [first, second])
            .CloseRunningInstances(TimeSpan.FromSeconds(3));

        Assert.Equal(
        [
            "close-first",
            "close-second",
            "wait-first",
            "wait-second",
        ], order);
    }

    private sealed class FakeProcess(bool exitsOnWait) : ITargetProcess
    {
        public int Id { get; } = Random.Shared.Next(1000, 9999);

        public bool CloseRequested { get; private set; }

        public bool KillCalled { get; private set; }

        public Action? OnRequestClose { get; set; }

        public Action? OnWait { get; set; }

        public bool RequestClose()
        {
            CloseRequested = true;
            OnRequestClose?.Invoke();
            return true;
        }

        public bool WaitForExit(int milliseconds)
        {
            OnWait?.Invoke();
            return exitsOnWait;
        }

        public void Kill() => KillCalled = true;

        public void Dispose() { }
    }
}
