using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Shared XML handling for the config formats that are real XML documents
/// (<c>maven-settings</c>, <c>nuget-config</c>).
/// </summary>
internal static class XmlDocuments
{
    /// <summary>
    /// Parses XML with DTD processing disabled and no external resolver, so a
    /// hostile or accidental DOCTYPE in a config file cannot pull in external
    /// entities. Returns <c>null</c> for empty or malformed input.
    /// </summary>
    public static XDocument? Parse(string content)
    {
        if (content.Trim().Length == 0)
        {
            return null;
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };

        try
        {
            using var reader = XmlReader.Create(new StringReader(content), settings);
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    public static string ChildText(XElement element, string name) =>
        (element.Elements(name).FirstOrDefault()?.Value ?? "").Trim();

    /// <summary>
    /// Serializes with two-space indentation and an explicit XML declaration,
    /// writing the tree itself rather than using <see cref="XDocument.Save(TextWriter)"/>
    /// so the output shape stays stable across runtimes.
    /// </summary>
    public static string Serialize(XDocument document)
    {
        var builder = new StringBuilder();
        builder.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");

        if (document.Root is not null)
        {
            // AppendElement, not AppendNode: the latter walks a container's
            // children, which for the document root would drop the root element
            // itself.
            AppendElement(document.Root, "", builder);
        }

        return builder.ToString();
    }

    private static void AppendNode(XContainer container, string indent, StringBuilder builder)
    {
        foreach (var node in container.Nodes())
        {
            switch (node)
            {
                case XElement element:
                    AppendElement(element, indent, builder);
                    break;

                case XComment comment:
                    builder.Append(indent).Append("<!--").Append(comment.Value).Append("-->\n");
                    break;

                case XProcessingInstruction instruction:
                    builder.Append(indent).Append("<?").Append(instruction.Target)
                        .Append(' ').Append(instruction.Data).Append("?>\n");
                    break;

                case XText text when text.Value.Trim().Length > 0:
                    builder.Append(indent).Append(EscapeText(text.Value)).Append('\n');
                    break;

                default:
                    break;
            }
        }
    }

    private static void AppendElement(XElement element, string indent, StringBuilder builder)
    {
        builder.Append(indent).Append('<').Append(element.Name.LocalName);
        foreach (var attribute in element.Attributes())
        {
            builder.Append(' ').Append(attribute.Name.LocalName).Append("=\"")
                .Append(EscapeAttribute(attribute.Value)).Append('"');
        }

        var children = element.Nodes().ToList();
        if (children.Count == 0)
        {
            builder.Append("/>\n");
            return;
        }

        // A text-only element collapses onto one line; anything with element,
        // comment or processing-instruction children is expanded.
        var hasStructuralChild = children.Any(child => child is XElement or XComment or XProcessingInstruction);
        if (!hasStructuralChild)
        {
            var text = element.Value.Trim();
            if (text.Length == 0)
            {
                builder.Append("/>\n");
                return;
            }

            builder.Append('>').Append(EscapeText(text)).Append("</").Append(element.Name.LocalName).Append(">\n");
            return;
        }

        builder.Append(">\n");
        AppendNode(element, indent + "  ", builder);
        builder.Append(indent).Append("</").Append(element.Name.LocalName).Append(">\n");
    }

    private static string EscapeText(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string EscapeAttribute(string value) =>
        EscapeText(value).Replace("\"", "&quot;");
}
