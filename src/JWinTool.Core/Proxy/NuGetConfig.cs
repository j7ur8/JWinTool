using System.Xml.Linq;

namespace JWinTool.Core.Proxy;

/// <summary>
/// NuGet <c>%APPDATA%\NuGet\NuGet.Config</c> proxy management
/// (<c>nuget-config</c> handler). NuGet reads a single <c>http_proxy</c> setting
/// that applies to every request including HTTPS, plus <c>no_proxy</c>. Those two
/// keys are what this handler owns; every other section of the file
/// (<c>packageSources</c>, <c>packageSourceCredentials</c>, …) is preserved.
/// </summary>
public static class NuGetConfig
{
    private const string HttpProxyKey = "http_proxy";

    private const string NoProxyKey = "no_proxy";

    /// <summary>Keys this handler owns inside <c>&lt;config&gt;</c>.</summary>
    private static readonly string[] ManagedKeys = [HttpProxyKey, NoProxyKey, "https_proxy"];

    public static ProxyState CurrentState(string content)
    {
        var value = ConfigValue(XmlDocuments.Parse(content), HttpProxyKey);
        return ProxyExpressions.BuildStateFromSingleProxyUrl(value);
    }

    public static string Upsert(string content, ProxyState state)
    {
        var document = XmlDocuments.Parse(content);
        if (document is null && content.Trim().Length > 0)
        {
            throw new ProxyEngineException(
                "NuGet.Config exists but is not valid XML; refusing to overwrite it. "
                + "Fix or remove the file and try again.");
        }

        document ??= new XDocument(new XElement("configuration"));

        var root = document.Root;
        if (root is null)
        {
            return content;
        }

        var config = root.Elements("config").FirstOrDefault();
        if (config is null)
        {
            config = new XElement("config");
            root.AddFirst(config);
        }

        foreach (var element in config.Elements("add").Where(element => IsManaged(element)).ToList())
        {
            element.Remove();
        }

        SetValue(config, HttpProxyKey, ProxyUrl.Pick(state));
        SetValue(config, NoProxyKey, state.NoProxy);

        if (!config.Elements().Any())
        {
            config.Remove();
        }

        return XmlDocuments.Serialize(document);
    }

    public static string Clear(string content)
    {
        if (content.Trim().Length == 0)
        {
            return "";
        }

        var document = XmlDocuments.Parse(content);
        if (document?.Root is null)
        {
            return content;
        }

        var config = document.Root.Elements("config").FirstOrDefault();
        if (config is not null)
        {
            foreach (var element in config.Elements("add").Where(element => IsManaged(element)).ToList())
            {
                element.Remove();
            }

            if (!config.Elements().Any())
            {
                config.Remove();
            }
        }

        return XmlDocuments.Serialize(document);
    }

    public static ProxyState ExpectedState(ProxyState state) => CurrentState(Upsert("", state));

    private static bool IsManaged(XElement element) =>
        ManagedKeys.Contains(
            (element.Attribute("key")?.Value ?? "").Trim(),
            StringComparer.OrdinalIgnoreCase);

    private static void SetValue(XElement config, string key, string value)
    {
        if (value.Length == 0)
        {
            return;
        }

        config.Add(new XElement(
            "add",
            new XAttribute("key", key),
            new XAttribute("value", value)));
    }

    private static string ConfigValue(XDocument? document, string key)
    {
        var config = document?.Root?.Elements("config").FirstOrDefault();
        if (config is null)
        {
            return "";
        }

        foreach (var element in config.Elements("add"))
        {
            if (string.Equals(element.Attribute("key")?.Value?.Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                return element.Attribute("value")?.Value ?? "";
            }
        }

        return "";
    }
}
