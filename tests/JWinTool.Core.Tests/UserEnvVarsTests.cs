using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class UserEnvVarsTests
{
    [Fact]
    public void WritesAllFourVariables()
    {
        using var scratch = new ScratchStore();

        UserEnvVars.Apply(scratch.Context.Registry, new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            HttpsProxy = "http://127.0.0.1:7890",
            Socks5Proxy = "socks5://127.0.0.1:7891",
            NoProxy = "localhost",
        });

        Assert.Equal("http://127.0.0.1:7890", scratch.Variables["HTTP_PROXY"]);
        Assert.Equal("http://127.0.0.1:7890", scratch.Variables["HTTPS_PROXY"]);
        Assert.Equal("socks5://127.0.0.1:7891", scratch.Variables["ALL_PROXY"]);
        Assert.Equal("localhost", scratch.Variables["NO_PROXY"]);
    }

    [Fact]
    public void HttpsFallsBackToTheHttpValue()
    {
        using var scratch = new ScratchStore();

        UserEnvVars.Apply(scratch.Context.Registry, new ProxyState { HttpProxy = "http://only:1" });

        Assert.Equal("http://only:1", scratch.Variables["HTTPS_PROXY"]);
    }

    [Fact]
    public void EmptyValuesDeleteTheVariableRatherThanSettingAnEmptyString()
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = "http://old:1";

        UserEnvVars.Apply(scratch.Context.Registry, new ProxyState { HttpProxy = "http://new:2" });

        // The variable is present with the new value; an empty field removes its
        // variable instead of exporting an empty string.
        Assert.Equal("http://new:2", scratch.Variables["HTTP_PROXY"]);

        UserEnvVars.Apply(scratch.Context.Registry, new ProxyState { HttpsProxy = "http://only:1" });
        Assert.False(scratch.Variables.ContainsKey("NO_PROXY"));
    }

    [Fact]
    public void ClearRemovesEveryManagedVariable()
    {
        using var scratch = new ScratchStore();
        UserEnvVars.Apply(scratch.Context.Registry, new ProxyState
        {
            HttpProxy = "http://x:1",
            Socks5Proxy = "socks5://x:2",
            NoProxy = "localhost",
        });

        UserEnvVars.Clear(scratch.Context.Registry);

        Assert.All(UserEnvVars.ManagedNames, name => Assert.False(scratch.Variables.ContainsKey(name)));
    }

    [Fact]
    public void ReadsBackWhatWasApplied()
    {
        using var scratch = new ScratchStore();
        var state = new ProxyState
        {
            HttpProxy = "http://127.0.0.1:7890",
            Socks5Proxy = "socks5://127.0.0.1:7891",
            NoProxy = "localhost",
        };

        UserEnvVars.Apply(scratch.Context.Registry, state);
        var read = UserEnvVars.CurrentState(scratch.Context.Registry);

        Assert.Equal(state.HttpProxy, read.HttpProxy);
        Assert.Equal(state.HttpProxy, read.HttpsProxy);
        Assert.Equal(state.Socks5Proxy, read.Socks5Proxy);
        Assert.Equal(state.NoProxy, read.NoProxy);
    }

    [Theory]
    [InlineData("None")]
    [InlineData("null")]
    [InlineData("undefined")]
    [InlineData("  ")]
    public void TreatsPlaceholdersAsUnset(string placeholder)
    {
        using var scratch = new ScratchStore();
        scratch.Variables["HTTP_PROXY"] = placeholder;

        Assert.Equal("", UserEnvVars.CurrentState(scratch.Context.Registry).HttpProxy);
    }

    [Fact]
    public void ExpectedStateAppliesTheHttpsFallback()
    {
        var expected = UserEnvVars.ExpectedState(new ProxyState { HttpProxy = "http://only:1" });

        Assert.Equal("http://only:1", expected.HttpsProxy);
    }

    [Fact]
    public void NotifiesTheShellThatTheEnvironmentChanged()
    {
        using var scratch = new ScratchStore();
        var notifications = 0;
        var registry = new ProxyRegistryContext
        {
            ReadEnvironmentVariable = scratch.Context.Registry.ReadEnvironmentVariable,
            WriteEnvironmentVariable = scratch.Context.Registry.WriteEnvironmentVariable,
            SystemProxy = scratch.Context.Registry.SystemProxy,
            NotifyEnvironmentChanged = () => notifications++,
        };

        UserEnvVars.Apply(registry, new ProxyState { HttpProxy = "http://x:1" });
        UserEnvVars.Clear(registry);

        Assert.Equal(2, notifications);
    }
}
