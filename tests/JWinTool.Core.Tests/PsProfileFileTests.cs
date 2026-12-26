using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class PsProfileFileTests
{
    [Fact]
    public void WritesAManagedBlockWithSingleQuotedValues()
    {
        var next = PsProfileFile.UpsertManagedExports(
            "",
            [
                (UserEnvVars.HttpProxyName, "http://127.0.0.1:7890"),
                (UserEnvVars.HttpsProxyName, "http://127.0.0.1:7890"),
                (UserEnvVars.AllProxyName, ""),
                (UserEnvVars.NoProxyName, ""),
            ]);

        Assert.Equal(
            """
            # >>> jpmanager proxy >>>
            $env:HTTP_PROXY = 'http://127.0.0.1:7890'
            $env:HTTPS_PROXY = 'http://127.0.0.1:7890'
            # <<< jpmanager proxy <<<

            """.ReplaceLineEndings("\n"),
            next);
    }

    [Fact]
    public void PreservesTheSurroundingProfile()
    {
        var content = "Set-PSReadLineOption -BellStyle None\n";

        var next = PsProfileFile.UpsertManagedExports(content, [(UserEnvVars.HttpProxyName, "http://x:1")]);

        Assert.StartsWith("Set-PSReadLineOption -BellStyle None\n\n# >>> jpmanager proxy >>>", next, StringComparison.Ordinal);
    }

    [Fact]
    public void IsIdempotentAcrossRepeatedWrites()
    {
        (string, string)[] entries = [(UserEnvVars.HttpProxyName, "http://x:1")];

        var once = PsProfileFile.UpsertManagedExports("Set-Alias ll Get-ChildItem\n", entries);
        var twice = PsProfileFile.UpsertManagedExports(once, entries);

        Assert.Equal(once, twice);
        Assert.Equal(1, once.Split(PsProfileFile.BlockStart, StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void RemovesTheBlockWhenThereAreNoEntries()
    {
        var content = PsProfileFile.UpsertManagedExports("Set-Alias ll Get-ChildItem\n", [(UserEnvVars.HttpProxyName, "http://x:1")]);
        var next = PsProfileFile.UpsertManagedExports(content, []);

        Assert.Equal("Set-Alias ll Get-ChildItem\n", next);
    }

    [Fact]
    public void ReadsTheManagedBlockBack()
    {
        var content = PsProfileFile.UpsertManagedExports(
            "",
            [
                (UserEnvVars.HttpProxyName, "http://127.0.0.1:7890"),
                (UserEnvVars.NoProxyName, "localhost"),
            ]);

        var state = PsProfileFile.ReadEnvironmentProxyState(content);

        Assert.Equal("http://127.0.0.1:7890", state.HttpProxy);
        Assert.Equal("localhost", state.NoProxy);
    }

    [Fact]
    public void TheManagedBlockWinsOverAStrayAssignment()
    {
        var content = """
            $env:HTTP_PROXY = 'http://stray:1'
            # >>> jpmanager proxy >>>
            $env:HTTP_PROXY = 'http://managed:2'
            # <<< jpmanager proxy <<<
            """;

        Assert.Equal("http://managed:2", PsProfileFile.ReadEnvironmentProxyState(content).HttpProxy);
    }

    [Fact]
    public void FallsBackToAStrayAssignmentOutsideTheBlock()
    {
        var content = "$env:HTTP_PROXY = 'http://stray:1'\n";
        Assert.Equal("http://stray:1", PsProfileFile.ReadEnvironmentProxyState(content).HttpProxy);
    }

    [Fact]
    public void EscapesASingleQuoteByDoublingIt()
    {
        var next = PsProfileFile.UpsertManagedExports("", [(UserEnvVars.NoProxyName, "it's")]);

        Assert.Contains("$env:NO_PROXY = 'it''s'", next, StringComparison.Ordinal);
        Assert.Equal("it's", PsProfileFile.ReadEnvironmentProxyState(next).NoProxy);
    }

    [Fact]
    public void LeavesAnUnterminatedMarkerAlone()
    {
        // Guessing at a half-written block risks deleting the user's own lines;
        // the stray start marker is left where it is.
        var content = "# >>> jpmanager proxy >>>\nwhatever\n";
        var next = PsProfileFile.UpsertManagedExports(content, []);

        Assert.Equal(content, next);
    }

    [Fact]
    public void ClearRemovesTheBlockAndStrayAssignments()
    {
        using var scratch = new ScratchStore();
        scratch.Write("Documents/PowerShell/profile.ps1", """
            Set-Alias ll Get-ChildItem
            $env:HTTP_PROXY = 'http://stray:1'

            # >>> jpmanager proxy >>>
            $env:HTTP_PROXY = 'http://managed:2'
            # <<< jpmanager proxy <<<
            """);

        PsProfileFile.ClearEnvironmentProxyState(scratch.Context, "~/Documents/PowerShell/profile.ps1");
        var next = scratch.Read("Documents/PowerShell/profile.ps1");

        Assert.Contains("Set-Alias ll Get-ChildItem", next, StringComparison.Ordinal);
        Assert.DoesNotContain("jpmanager", next, StringComparison.Ordinal);
        Assert.DoesNotContain("HTTP_PROXY", next, StringComparison.Ordinal);
    }

    [Fact]
    public void ClearDoesNotCreateAFileThatWasNeverThere()
    {
        using var scratch = new ScratchStore();
        PsProfileFile.ClearEnvironmentProxyState(scratch.Context, "~/Documents/PowerShell/profile.ps1");

        Assert.False(scratch.Exists("Documents/PowerShell/profile.ps1"));
    }

    [Fact]
    public void ApplyThenReadRoundTripsThroughTheFile()
    {
        using var scratch = new ScratchStore();
        var state = new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            Socks5Proxy = "socks5://127.0.0.1:7891",
            NoProxy = "localhost",
        };

        PsProfileFile.ApplyEnvironmentProxyState(scratch.Context, "~/Documents/PowerShell/profile.ps1", state);
        var read = PsProfileFile.ReadEnvironmentProxyState(
            scratch.Read("Documents/PowerShell/profile.ps1"));

        Assert.Equal(state.HttpProxy, read.HttpProxy);
        // HTTPS falls back to the http value, so it is written and read back.
        Assert.Equal(state.HttpProxy, read.HttpsProxy);
        Assert.Equal(state.Socks5Proxy, read.Socks5Proxy);
        Assert.Equal(state.NoProxy, read.NoProxy);
    }
}
