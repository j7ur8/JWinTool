using System.Text;

using JWinTool.Core.Cli;

namespace JWinTool.Core.Tests;

/// <summary>
/// A scripted console for CLI tests: captures output, replays input, and reports
/// TTY-ness on demand.
/// </summary>
internal sealed class CliHarness
{
    private readonly StringBuilder _stdout = new();
    private readonly StringBuilder _stderr = new();
    private readonly Queue<string> _inputs = new();

    /// <summary>Whether the harness pretends to be an interactive terminal.</summary>
    public bool IsTty { get; set; }

    public CliIo Io => new()
    {
        WriteStdout = text => _stdout.Append(text),
        WriteStderr = text => _stderr.Append(text),
        ReadLine = () => _inputs.Count > 0 ? _inputs.Dequeue() : null,
        StdinIsTty = () => IsTty,
        StdoutIsTty = () => IsTty,
    };

    public string Out => _stdout.ToString();

    public string Err => _stderr.ToString();

    public CliHarness Type(params string[] lines)
    {
        foreach (var line in lines)
        {
            _inputs.Enqueue(line);
        }
        return this;
    }

    public void Clear()
    {
        _stdout.Clear();
        _stderr.Clear();
    }
}
