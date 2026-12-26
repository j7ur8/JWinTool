namespace JWinTool.Core.Cli;

/// <summary>
/// The CLI's console surface, injectable so the command layer is testable without
/// capturing a real terminal (matches the jpmanager CLI's injected IO).
/// </summary>
public sealed class CliIo
{
    public required Action<string> WriteStdout { get; init; }

    public required Action<string> WriteStderr { get; init; }

    public required Func<string?> ReadLine { get; init; }

    public required Func<bool> StdinIsTty { get; init; }

    public required Func<bool> StdoutIsTty { get; init; }

    public static CliIo Live => new()
    {
        WriteStdout = text => Console.Out.Write(text),
        WriteStderr = text => Console.Error.Write(text),
        ReadLine = Console.ReadLine,
        StdinIsTty = () => !Console.IsInputRedirected,
        StdoutIsTty = () => !Console.IsOutputRedirected,
    };

    /// <summary>
    /// A console that behaves like a pipe: not a TTY, no input. Tests build on top
    /// of this and add whatever they need.
    /// </summary>
    public static CliIo Piped(Action<string>? stdout = null, Action<string>? stderr = null) => new()
    {
        WriteStdout = stdout ?? (_ => { }),
        WriteStderr = stderr ?? (_ => { }),
        ReadLine = () => null,
        StdinIsTty = () => false,
        StdoutIsTty = () => false,
    };
}
