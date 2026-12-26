using System.Xml.Linq;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Maven <c>~/.m2/settings.xml</c> proxy management (<c>maven-settings</c>
/// handler). The managed proxy node carries the id <c>jpmanager</c>; other nodes
/// are preserved, comments and processing instructions survive the round trip.
/// </summary>
public static class MavenSettings
{
    public static string FormatNoProxyHosts(string noProxy) =>
        string.Join("|", noProxy
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(host => host.Trim())
            .Where(host => host.Length > 0));

    public static string ParseNoProxyHosts(string nonProxyHosts) =>
        string.Join(",", nonProxyHosts
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .Select(host => host.Trim())
            .Where(host => host.Length > 0));

    // MARK: - Node helpers

    private static IReadOnlyList<XElement> ProxyNodes(XDocument? document) =>
        document?.Root?.Elements("proxies").FirstOrDefault()?.Elements("proxy").ToList() ?? [];

    private static bool IsManaged(XElement element) =>
        XmlDocuments.ChildText(element, "id") == ProxyConstants.MavenManagedProxyId;

    private static bool IsActive(XElement element)
    {
        var active = element.Elements("active").FirstOrDefault();
        if (active is null)
        {
            return true;
        }
        return active.Value.Trim().ToLowerInvariant() != "false";
    }

    /// <summary>
    /// Prefers the node this tool owns, then any active node, then the first one —
    /// so a hand-written legacy proxy is reported as the current state until this
    /// tool writes its own.
    /// </summary>
    private static XElement? ManagedNode(IReadOnlyList<XElement> nodes) =>
        nodes.FirstOrDefault(IsManaged)
        ?? nodes.FirstOrDefault(IsActive)
        ?? nodes.FirstOrDefault();

    private static XElement BuildManagedProxyNode(ProxyState state)
    {
        var parts = ProxyUrl.Parse(ProxyUrl.Pick(state));

        var node = new XElement("proxy",
            new XElement("id", ProxyConstants.MavenManagedProxyId),
            new XElement("active", "true"),
            new XElement("protocol", parts?.Protocol ?? ""),
            new XElement("host", parts?.Host ?? ""),
            new XElement("port", parts?.Port ?? ""),
            new XElement("nonProxyHosts", FormatNoProxyHosts(state.NoProxy)));

        if (parts is not null && parts.Username.Length > 0)
        {
            node.Add(new XElement("username", parts.Username));
        }
        if (parts is not null && parts.Password.Length > 0)
        {
            node.Add(new XElement("password", parts.Password));
        }

        return node;
    }

    // MARK: - Public API

    public static ProxyState CurrentState(string content)
    {
        var node = ManagedNode(ProxyNodes(XmlDocuments.Parse(content)));
        if (node is null)
        {
            return ProxyState.Empty;
        }

        var protocolName = XmlDocuments.ChildText(node, "protocol");
        var proxyUrl = ProxyUrl.Build(
            protocolName.Length == 0 ? "http" : protocolName,
            XmlDocuments.ChildText(node, "host"),
            XmlDocuments.ChildText(node, "port"),
            XmlDocuments.ChildText(node, "username"),
            XmlDocuments.ChildText(node, "password"));

        return new ProxyState
        {
            HttpProxy = protocolName == "http" ? proxyUrl : "",
            HttpsProxy = protocolName == "https" ? proxyUrl : "",
            Socks5Proxy = protocolName.StartsWith("socks", StringComparison.Ordinal) ? proxyUrl : "",
            NoProxy = ParseNoProxyHosts(XmlDocuments.ChildText(node, "nonProxyHosts")),
        };
    }

    /// <summary>
    /// Inserts the managed node at the head of <c>&lt;proxies&gt;</c> after
    /// detaching any previous one, so stale credentials or stale casing can never
    /// linger.
    /// </summary>
    public static string Upsert(string content, ProxyState state)
    {
        var document = XmlDocuments.Parse(content);
        if (document is null && content.Trim().Length > 0)
        {
            // Refuse rather than replace: the macOS original rebuilt the document
            // from scratch here, silently deleting every unrelated element of a
            // settings.xml that merely had a syntax error.
            throw new ProxyEngineException(
                "~/.m2/settings.xml exists but is not valid XML; refusing to overwrite it. "
                + "Fix or remove the file and try again.");
        }

        document ??= new XDocument(new XElement("settings"));

        var root = document.Root;
        if (root is null)
        {
            return content;
        }

        var managed = BuildManagedProxyNode(state);

        XElement proxiesContainer;
        var existing = root.Elements("proxies").FirstOrDefault();
        if (existing is not null)
        {
            proxiesContainer = existing;
            foreach (var node in proxiesContainer.Elements("proxy").Where(IsManaged).ToList())
            {
                node.Remove();
            }
        }
        else
        {
            proxiesContainer = new XElement("proxies");
            root.Add(proxiesContainer);
        }

        proxiesContainer.AddFirst(managed);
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
            return XmlDocuments.Serialize(new XDocument(new XElement("settings")));
        }

        var proxies = document.Root.Elements("proxies").FirstOrDefault();
        if (proxies is not null)
        {
            foreach (var node in proxies.Elements("proxy").Where(IsManaged).ToList())
            {
                node.Remove();
            }

            if (!proxies.Elements("proxy").Any())
            {
                proxies.Remove();
            }
        }

        return XmlDocuments.Serialize(document);
    }

    public static ProxyState ExpectedState(ProxyState state) => CurrentState(Upsert("", state));
}
