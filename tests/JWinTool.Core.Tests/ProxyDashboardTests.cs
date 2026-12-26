using JWinTool.Core.Proxy;

namespace JWinTool.Core.Tests;

public class ProxyDashboardTests
{
    [Fact]
    public void ReportsTheMatchedProfileNameAsTheAlias()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "office");

        var npm = Collect(scratch).Single(app => app.Name == "npm");

        Assert.Equal("office", npm.Alias);
        Assert.Equal("office", npm.MatchedProfileName);
    }

    [Fact]
    public void ReportsCustomWhenNothingMatches()
    {
        using var scratch = new ScratchStore();
        scratch.Write(".npmrc", "proxy = http://handwritten:1\n");

        var npm = Collect(scratch).Single(app => app.Name == "npm");

        Assert.Equal("Custom", npm.Alias);
        Assert.Null(npm.MatchedProfileName);
    }

    [Fact]
    public void ReportsNoneWhenTheTargetCarriesNothing()
    {
        using var scratch = new ScratchStore();

        var npm = Collect(scratch).Single(app => app.Name == "npm");

        Assert.Equal("None", npm.Alias);
        Assert.Equal("Not set", npm.ProxyDisplay);
    }

    [Fact]
    public void PutsTheEnvironmentTargetFirst()
    {
        using var scratch = new ScratchStore();

        var apps = Collect(scratch);

        Assert.Equal(ProxyConstants.EnvironmentAppName, apps[0].Name);
    }

    [Fact]
    public void HidesThePowershellTarget()
    {
        using var scratch = new ScratchStore();

        var apps = Collect(scratch);

        Assert.DoesNotContain(apps, app => app.Name == "powershell");
    }

    [Fact]
    public void ListsEveryDefaultTargetOnce()
    {
        using var scratch = new ScratchStore();

        var names = Collect(scratch).Select(app => app.Name).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("npm", names);
        Assert.Contains("git", names);
        Assert.Contains("system", names);
        Assert.Contains("nuget", names);
        Assert.Contains("docker", names);
    }

    [Fact]
    public void CarriesTheMethodLabelAndUsedByFromTheDefinition()
    {
        using var scratch = new ScratchStore();

        var npm = Collect(scratch).Single(app => app.Name == "npm");

        Assert.Equal("file", npm.Method.Type);
        Assert.Equal("~/.npmrc", npm.Method.Label);
        Assert.Equal("~/.npmrc", npm.Way);
    }

    [Fact]
    public void RedactsCredentialsFromTheMachineReadableStateByDefault()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(
            new ProxyProfile
            {
                Name = "secure",
                State = new ProxyState { HttpProxy = "http://ada:secret@127.0.0.1:7890" },
            },
            scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "secure");

        var data = ProxyDashboard.Collect(scratch.Context);
        var npm = data.Apps.Single(app => app.Name == "npm");
        var json = ProxyDashboard.JsonData(data);

        // The human-readable column was always masked; the JSON used to leak the
        // raw value.
        Assert.Equal("http://****:****@127.0.0.1:7890", npm.Current.HttpProxy);
        Assert.DoesNotContain("secret", json, StringComparison.Ordinal);
    }

    [Fact]
    public void IncludeSecretsOptsOutOfRedaction()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(
            new ProxyProfile
            {
                Name = "secure",
                State = new ProxyState { HttpProxy = "http://ada:secret@127.0.0.1:7890" },
            },
            scratch.Context);
        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "npm", "secure");

        var npm = ProxyDashboard.Collect(scratch.Context, includeSecrets: true)
            .Apps.Single(app => app.Name == "npm");

        Assert.Equal("http://ada:secret@127.0.0.1:7890", npm.Current.HttpProxy);
    }

    [Fact]
    public void SerializesToJsonWithSnakeCaseProxyKeys()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        var json = ProxyDashboard.JsonData(ProxyDashboard.Collect(scratch.Context));

        Assert.Contains("\"http_proxy\"", json, StringComparison.Ordinal);
        Assert.Contains("\"proxyDisplay\"", json, StringComparison.Ordinal);
        Assert.Contains("\"profiles\"", json, StringComparison.Ordinal);
        Assert.Contains("\"apps\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void OmitsNullFieldsFromJson()
    {
        using var scratch = new ScratchStore();

        var json = ProxyDashboard.JsonData(ProxyDashboard.Collect(scratch.Context));

        // matchedProfileName is null for every row here, and the encoder is
        // configured to drop nulls.
        Assert.DoesNotContain("matchedProfileName", json, StringComparison.Ordinal);
    }

    [Fact]
    public void UsesLineFeedEndingsInJson()
    {
        using var scratch = new ScratchStore();

        var json = ProxyDashboard.JsonData(ProxyDashboard.Collect(scratch.Context));

        Assert.DoesNotContain("\r", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RendersATableWithTheOriginalColumns()
    {
        using var scratch = new ScratchStore();

        var table = ProxyDashboard.RenderListTable(Collect(scratch));
        var header = table.Split('\n')[0];

        Assert.StartsWith("Component", header, StringComparison.Ordinal);
        Assert.Contains("Proxy", header, StringComparison.Ordinal);
        Assert.Contains("Alias", header, StringComparison.Ordinal);
        Assert.Contains("Method", header, StringComparison.Ordinal);
        Assert.Contains("npm", table, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactsCredentialsInTheProfileRowsToo()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(
            new ProxyProfile
            {
                Name = "secure",
                State = new ProxyState { HttpProxy = "http://ada:secret@127.0.0.1:7890" },
            },
            scratch.Context);

        var json = ProxyDashboard.JsonData(ProxyDashboard.Collect(scratch.Context));
        var profile = ProxyDashboard.Collect(scratch.Context).Profiles.Single();

        Assert.DoesNotContain("secret", json, StringComparison.Ordinal);
        Assert.Equal("http://****:****@127.0.0.1:7890", profile.HttpProxy);
        // The name stays, since it is the identifier the user needs.
        Assert.Equal("secure", profile.Name);
    }

    [Fact]
    public void ConfiguringThroughTheEnvironmentTargetUpdatesThatRow()
    {
        using var scratch = new ScratchStore();
        ProfileStore.SaveProxyProfile(ScratchStore.Profile("office"), scratch.Context);

        ProxyOperations.ConfigureAppWithProfile(scratch.Context, "environment", "office");

        var environment = Collect(scratch)[0];
        Assert.Equal("office", environment.Alias);
    }

    private static IReadOnlyList<ProxyDashboard.DashboardApp> Collect(ScratchStore scratch) =>
        ProxyDashboard.Collect(scratch.Context).Apps;
}
