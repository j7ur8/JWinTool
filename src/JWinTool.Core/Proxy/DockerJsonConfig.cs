using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Docker client JSON config management (<c>docker-json</c> handler): edits the
/// <c>proxies.http-proxy</c> / <c>https-proxy</c> / <c>no-proxy</c> keys of
/// Docker Desktop's <c>~/.docker/config.json</c> while keeping every other key
/// intact. Docker rewrites this file in its own style, so exact formatting is
/// not preserved; output is normalized with sorted keys so the file stays
/// diff-stable. A missing, empty, or malformed file is treated as an empty
/// document and rebuilt around the <c>proxies</c> section.
/// </summary>
public static class DockerJsonConfig
{
    // MARK: - Reading

    public static ProxyState CurrentState(string content)
    {
        var document = Parse(content);
        if (document is null)
        {
            return ProxyState.Empty;
        }

        var proxies = document["proxies"] as JsonObject;
        string Value(string key) => proxies?[key]?.GetValue<string>() ?? "";

        return new ProxyState
        {
            HttpProxy = Value("http-proxy"),
            HttpsProxy = Value("https-proxy"),
            NoProxy = Value("no-proxy"),
        };
    }

    // MARK: - Writing

    public static string Upsert(string content, ProxyState state)
    {
        var document = Parse(content) ?? new JsonObject();
        var proxies = document["proxies"] as JsonObject ?? new JsonObject();

        var httpProxy = state.HttpProxy;
        var httpsProxy = state.HttpsProxy.Length == 0 ? state.HttpProxy : state.HttpsProxy;

        Set(proxies, "http-proxy", httpProxy);
        Set(proxies, "https-proxy", httpsProxy);
        Set(proxies, "no-proxy", state.NoProxy);

        if (proxies.Count == 0)
        {
            document.Remove("proxies");
        }
        else
        {
            document["proxies"] = proxies;
        }

        return Serialize(document);
    }

    public static ProxyState ExpectedState(ProxyState state) => CurrentState(Upsert("", state));

    private static void Set(JsonObject target, string key, string value)
    {
        if (value.Length == 0)
        {
            target.Remove(key);
        }
        else
        {
            target[key] = JsonValue.Create(value);
        }
    }

    // MARK: - Helpers

    private static JsonObject? Parse(string content)
    {
        var trimmed = content.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(trimmed) as JsonObject;
        }
        catch (JsonException)
        {
            // Malformed or non-object JSON is discarded and rebuilt, matching the
            // original handler's permissive parse.
            return null;
        }
    }

    private static string Serialize(JsonObject document)
    {
        if (document.Count == 0)
        {
            return "{}\n";
        }

        // Written by hand rather than via JsonObject.ToJsonString so keys come out
        // sorted at every level (JsonObject preserves insertion order and cannot
        // reorder). Rebuilding JsonObjects to sort them is not an option: assigning
        // a node that still has a parent throws.
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            // Explicit "\n": the default is Environment.NewLine, which would make
            // the file differ by platform bytes for no reason.
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            WriteNode(writer, document);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteNode(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case null:
                writer.WriteNullValue();
                break;

            case JsonObject obj:
                writer.WriteStartObject();
                foreach (var entry in obj.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(entry.Key);
                    WriteNode(writer, entry.Value);
                }
                writer.WriteEndObject();
                break;

            case JsonArray array:
                writer.WriteStartArray();
                foreach (var item in array)
                {
                    WriteNode(writer, item);
                }
                writer.WriteEndArray();
                break;

            default:
                // JsonValue writes itself, preserving numbers and booleans as their
                // own JSON types rather than stringifying them.
                node.WriteTo(writer);
                break;
        }
    }
}
