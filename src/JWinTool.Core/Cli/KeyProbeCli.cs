using System.Text;

using JWinTool.Core.Features;
using JWinTool.Core.Proxy;

namespace JWinTool.Core.Cli;

/// <summary>
/// <c>keys</c> — prints every key the shared low-level hook sees.
/// </summary>
/// <remarks>
/// <para>
/// This exists because some keys never reach Windows at all. An Fn key, above all, is
/// normally handled inside the keyboard: the keyboard applies the combination itself and
/// Windows is never told a key was pressed, so no program running on the machine can bind
/// it — including this one. The only way to tell "the keyboard does not send it" from
/// "the code is looking for the wrong key" is to watch what actually arrives, which is
/// what this command prints.
/// </para>
/// <para>
/// It installs the same hook the tray application uses and observes without consuming, so
/// nothing the user types while it runs is altered.
/// </para>
/// </remarks>
public static class KeyProbeCli
{
    private const int DefaultSeconds = 20;

    public static int Run(ProxyCliInvocation invocation)
    {
        var seconds = DefaultSeconds;
        string? outputPath = null;

        var arguments = invocation.OptionArguments;
        for (var index = 0; index < arguments.Count; index++)
        {
            switch (arguments[index])
            {
                case "--seconds" when index + 1 < arguments.Count:
                    if (!int.TryParse(arguments[++index], out seconds) || seconds is < 1 or > 600)
                    {
                        throw new ProxyEngineException("--seconds takes a whole number of seconds between 1 and 600.");
                    }

                    break;
                case "--out" when index + 1 < arguments.Count:
                    outputPath = arguments[++index];
                    break;
                default:
                    throw new ProxyEngineException(
                        $"Unknown option(s): {arguments[index]}",
                        $"{invocation.ProgramName} keys [--seconds <n>] [--out <file>]");
            }
        }

        var transcript = new StringBuilder();
        var events = new List<KeyboardHookEvent>();

        using var router = new KeyboardRouter();
        using var subscription = router.Subscribe("keys", KeyboardRouter.ObserverPriority, hookEvent =>
        {
            lock (events)
            {
                events.Add(hookEvent);
            }

            // A line is written from the hook thread, where nothing slow may happen: the
            // callback is on the critical path of every keystroke on the machine.
            var line = KeyProbeReport.Describe(hookEvent);
            transcript.AppendLine(line);
            invocation.Io.WriteStdout(line + "\n");

            // Never consume: this is a probe, and the user's typing has to keep working.
            return false;
        });

        if (!router.Start())
        {
            throw new ProxyEngineException(
                $"The keyboard hook could not be installed: {router.Failure ?? "unknown reason"}.");
        }

        var header = Header(seconds);
        invocation.Io.WriteStdout(header);
        transcript.Append(header);

        Wait(seconds, invocation.Io.StdinIsTty(), invocation.Io, transcript);

        KeyboardHookEvent[] seen;
        lock (events)
        {
            seen = [.. events];
        }

        var summary = KeyProbeReport.Summarise(seen);
        invocation.Io.WriteStdout(summary);
        transcript.Append(summary);

        if (outputPath is not null)
        {
            invocation.Context.WriteTextFile(outputPath, transcript.ToString());
            invocation.Io.WriteStdout($"Written to {outputPath}\n");
        }

        return 0;
    }

    private static string Header(int seconds) =>
        "JWinTool key probe — every key Windows sees is listed below.\n"
        + "  Press the keys you want to identify: each key on its own, then any combination\n"
        + "  the keyboard is supposed to build from it, then the other key alone as a control.\n"
        + "  Release each key before pressing the next one, and let this run to the end:\n"
        + $"  a key still held when it stops has no release to report. It stops by itself after\n"
        + $"  {seconds}s; Esc in this window stops it sooner, and nothing else does.\n\n";

    /// <summary>
    /// Listens for the requested time, reporting that it is still listening, until Escape
    /// is pressed in the console window.
    /// </summary>
    /// <remarks>
    /// Only Escape ends the run early. Every other key has to be pressed through, letters
    /// above all — an earlier version stopped on any console key, and that turned pressing
    /// I, which is one of the chords being measured, into a run that ended between the
    /// press and the release, which then read as a key whose release the keyboard never
    /// reports. Console input is a different channel from the hook, so the key that stops
    /// the run is not itself a probed event either way.
    /// </remarks>
    private static void Wait(int seconds, bool stdinIsTty, CliIo io, StringBuilder transcript)
    {
        var deadline = Environment.TickCount64 + (seconds * 1000L);
        var nextHeartbeat = Environment.TickCount64 + HeartbeatMilliseconds;

        while (Environment.TickCount64 < deadline)
        {
            if (stdinIsTty && Console.KeyAvailable)
            {
                while (Console.KeyAvailable)
                {
                    if (Console.ReadKey(intercept: true).Key != ConsoleKey.Escape)
                    {
                        continue;
                    }

                    var stopped = $"  (stopped early after {seconds - Remaining(deadline)}s)";
                    io.WriteStdout(stopped + "\n");
                    transcript.AppendLine(stopped);
                    return;
                }
            }

            if (Environment.TickCount64 >= nextHeartbeat)
            {
                var heartbeat = $"  ... still listening, {Remaining(deadline)}s left";
                io.WriteStdout(heartbeat + "\n");
                nextHeartbeat = Environment.TickCount64 + HeartbeatMilliseconds;
            }

            Thread.Sleep(50);
        }
    }

    private const int HeartbeatMilliseconds = 10_000;

    private static long Remaining(long deadline) =>
        Math.Max(0, (long)Math.Ceiling((deadline - Environment.TickCount64) / 1000.0));
}
