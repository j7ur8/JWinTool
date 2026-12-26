namespace JWinTool.Core.Proxy;

/// <summary>
/// INI document model compatible with the subset of the npm `ini` package that
/// jpmanager relies on: <c>[section]</c> headers, <c>key = value</c> pairs (first
/// <c>=</c> or <c>:</c> delimits), full-line comments, and quoted values.
/// </summary>
public sealed class IniDocument
{
    public sealed record Entry(string Key, string Value);

    public sealed class Section
    {
        public required string Name { get; init; }

        public List<Entry> Entries { get; } = [];

        public void Upsert(string key, string value)
        {
            var index = Entries.FindIndex(entry => entry.Key == key);
            if (index >= 0)
            {
                Entries[index] = new Entry(key, value);
            }
            else
            {
                Entries.Add(new Entry(key, value));
            }
        }
    }

    public List<Entry> Root { get; } = [];

    public List<Section> Sections { get; } = [];

    public static IniDocument Parse(string content)
    {
        var document = new IniDocument();
        int? sectionIndex = null;

        foreach (var rawLine in SplitLines(content))
        {
            var line = rawLine.Trim();

            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }

            if (line.Length >= 2 && line.StartsWith('[') && line.EndsWith(']'))
            {
                var name = line[1..^1];
                var existing = document.Sections.FindIndex(section => section.Name == name);
                if (existing >= 0)
                {
                    sectionIndex = existing;
                }
                else
                {
                    document.Sections.Add(new Section { Name = name });
                    sectionIndex = document.Sections.Count - 1;
                }
                continue;
            }

            var pair = SplitKeyValue(line);
            if (pair is null)
            {
                continue;
            }

            var (key, value) = pair.Value;
            if (sectionIndex is not null)
            {
                document.Sections[sectionIndex.Value].Upsert(key, value);
            }
            else
            {
                document.UpsertRoot(key, value);
            }
        }

        return document;
    }

    private static (string Key, string Value)? SplitKeyValue(string line)
    {
        var equalsIndex = line.IndexOf('=');
        var colonIndex = line.IndexOf(':');

        if (equalsIndex >= 0 && colonIndex >= 0)
        {
            // Whichever delimiter comes first wins; the other is not a delimiter.
            if (colonIndex < equalsIndex)
            {
                equalsIndex = -1;
            }
            else
            {
                colonIndex = -1;
            }
        }

        var delimiterIndex = equalsIndex >= 0 ? equalsIndex : colonIndex;
        if (delimiterIndex < 0)
        {
            return null;
        }

        var key = line[..delimiterIndex].Trim();
        if (key.Length == 0)
        {
            return null;
        }

        var rawValue = line[(delimiterIndex + 1)..].Trim();
        return (key, StripMatchingQuotes(StripInlineComment(rawValue)));
    }

    /// <summary>
    /// Removes a trailing <c> # comment</c> or <c> ; comment</c>, but only when it
    /// is outside quotes. Stripping first and unquoting second (as the macOS
    /// original did) truncates a quoted value that legitimately contains " #",
    /// e.g. a proxy URL with a fragment.
    /// </summary>
    private static string StripInlineComment(string value)
    {
        char? quote = null;

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];

            if (quote is not null)
            {
                if (character == quote)
                {
                    quote = null;
                }
                continue;
            }

            if (character is '"' or '\'')
            {
                quote = character;
                continue;
            }

            if (character is '#' or ';' && index > 0 && value[index - 1] is ' ' or '\t')
            {
                return value[..index].Trim();
            }
        }

        return value;
    }

    public static string StripMatchingQuotes(string value)
    {
        var trimmed = value.Trim();

        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            return trimmed[1..^1].Replace("\\\"", "\"");
        }

        if (trimmed.Length >= 2 && trimmed.StartsWith('\'') && trimmed.EndsWith('\''))
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }

    // MARK: - Reading

    public string? ValueForKey(string key) =>
        Root.Find(entry => entry.Key == key)?.Value;

    public string? ValueForSection(string sectionName, string key) =>
        Sections.Find(section => section.Name == sectionName)
            ?.Entries.Find(entry => entry.Key == key)?.Value;

    // MARK: - Writing

    public void Set(string value, string key, bool removeIfEmpty)
    {
        if (removeIfEmpty && value.Length == 0)
        {
            Root.RemoveAll(entry => entry.Key == key);
            return;
        }
        UpsertRoot(key, value);
    }

    public void Set(string value, string sectionName, string key, bool removeIfEmpty)
    {
        if (removeIfEmpty && value.Length == 0)
        {
            var index = Sections.FindIndex(section => section.Name == sectionName);
            if (index < 0)
            {
                return;
            }
            Sections[index].Entries.RemoveAll(entry => entry.Key == key);
            if (Sections[index].Entries.Count == 0)
            {
                Sections.RemoveAt(index);
            }
            return;
        }

        var existing = Sections.FindIndex(section => section.Name == sectionName);
        if (existing >= 0)
        {
            Sections[existing].Upsert(key, value);
        }
        else
        {
            var section = new Section { Name = sectionName };
            section.Entries.Add(new Entry(key, value));
            Sections.Add(section);
        }
    }

    public string Serialize()
    {
        var lines = Root.Select(entry => $"{entry.Key} = {entry.Value}").ToList();

        foreach (var section in Sections)
        {
            if (lines.Count > 0)
            {
                lines.Add("");
            }
            lines.Add($"[{section.Name}]");
            lines.AddRange(section.Entries.Select(entry => $"{entry.Key} = {entry.Value}"));
        }

        return lines.Count == 0 ? "" : string.Join("\n", lines) + "\n";
    }

    // MARK: - Content-level helpers (jpmanager upsert semantics)

    public static string UpsertKeys(string content, IEnumerable<(string Key, string Value)> entries, bool removeEmpty)
    {
        var document = Parse(content);
        foreach (var (key, value) in entries)
        {
            document.Set(value, key, removeEmpty);
        }
        return document.Serialize();
    }

    public static string UpsertSectionKeys(
        string content,
        string sectionName,
        IEnumerable<(string Key, string Value)> entries,
        bool removeEmpty)
    {
        var document = Parse(content);
        foreach (var (key, value) in entries)
        {
            document.Set(value, sectionName, key, removeEmpty);
        }
        return document.Serialize();
    }

    private void UpsertRoot(string key, string value)
    {
        var index = Root.FindIndex(entry => entry.Key == key);
        if (index >= 0)
        {
            Root[index] = new Entry(key, value);
        }
        else
        {
            Root.Add(new Entry(key, value));
        }
    }

    private static string[] SplitLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
