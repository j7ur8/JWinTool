using JWinTool.Core.Cli;

// The CLI is its own console-subsystem executable rather than a mode of the tray
// app: the PE subsystem is fixed at compile time, so a WinExe cannot report
// stdout to a calling shell. Both share JWinTool.Core.
return ProxyCli.Run();
