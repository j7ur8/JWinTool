using System.Text;
using System.Text.RegularExpressions;

namespace JWinTool.Core.Proxy;

/// <summary>
/// Minimal YAML subset used by jpmanager data files: nested mappings, sequences
/// of scalars, sequences of mappings, quoted or plain scalars, and comments.
/// Values are kept as strings; the managed files never rely on YAML type
/// coercion.
/// </summary>
public static partial class MiniYaml
{
    public sealed class ParseException : Exception
    {
        public ParseException(int line, string description)
            : base($"Invalid YAML syntax at line {line}: {description}.")
        {
            Line = line;
        }

        public int Line { get; }
    }

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumericScalarRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_. -]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainKeyRegex();

    /// <summary>The value model, mirroring the Swift indirect enum.</summary>
    public sealed class Value : IEquatable<Value>
    {
        private Value(Kind kind, string? scalar, IReadOnlyList<Value>? items, IReadOnlyList<Entry>? entries)
        {
            ValueKind = kind;
            ScalarText = scalar;
            ItemList = items;
            EntryList = entries;
        }

        public enum Kind
        {
            Scalar,
            Sequence,
            Mapping,
        }

        public Kind ValueKind { get; }

        private string? ScalarText { get; }

        private IReadOnlyList<Value>? ItemList { get; }

        private IReadOnlyList<Entry>? EntryList { get; }

        public static Value Scalar(string text) => new(Kind.Scalar, text, null, null);

        public static Value Sequence(IReadOnlyList<Value> items) => new(Kind.Sequence, null, items, null);

        public static Value Mapping(IReadOnlyList<Entry> entries) => new(Kind.Mapping, null, null, entries);

        public string? ScalarValue => ValueKind == Kind.Scalar ? ScalarText : null;

        public IReadOnlyList<Value>? SequenceValue => ValueKind == Kind.Sequence ? ItemList : null;

        public IReadOnlyList<Entry>? MappingValue => ValueKind == Kind.Mapping ? EntryList : null;

        public Value? this[string key]
        {
            get
            {
                var entries = MappingValue;
                if (entries is null)
                {
                    return null;
                }
                foreach (var entry in entries)
                {
                    if (entry.Key == key)
                    {
                        return entry.Value;
                    }
                }
                return null;
            }
        }

        public string? String(string key) => this[key]?.ScalarValue;

        public IReadOnlyList<Value>? Array(string key) => this[key]?.SequenceValue;

        public IReadOnlyList<string> StringArray(string key) =>
            Array(key)?.Where(item => item.ScalarValue is not null).Select(item => item.ScalarValue!).ToList() ?? [];

        public bool Equals(Value? other)
        {
            if (other is null || other.ValueKind != ValueKind)
            {
                return false;
            }

            switch (ValueKind)
            {
                case Kind.Scalar:
                    return ScalarText == other.ScalarText;
                case Kind.Sequence:
                    return ItemList!.SequenceEqual(other.ItemList!);
                default:
                    return EntryList!.SequenceEqual(other.EntryList!);
            }
        }

        public override bool Equals(object? obj) => Equals(obj as Value);

        public override int GetHashCode() => ValueKind switch
        {
            Kind.Scalar => ScalarText?.GetHashCode() ?? 0,
            Kind.Sequence => ItemList!.Count,
            _ => EntryList!.Count,
        };
    }

    public sealed record Entry(string Key, Value Value);

    private readonly record struct RawLine(int Number, int Indent, string Text);

    // MARK: - Reading

    public static Value Parse(string content)
    {
        var rawLines = new List<RawLine>();
        var lines = SplitLines(content);
        for (var index = 0; index < lines.Length; index++)
        {
            // Tabs expand to four spaces before the indent is measured, so a
            // tab-indented file still yields consistent relative indents.
            var normalized = lines[index].Replace("\t", "    ");
            var trimmedLeading = normalized.TrimStart(' ');
            var indent = normalized.Length - trimmedLeading.Length;
            var text = trimmedLeading.Trim();
            if (text.Length == 0 || text.StartsWith('#'))
            {
                continue;
            }
            rawLines.Add(new RawLine(index + 1, indent, text));
        }

        if (rawLines.Count == 0)
        {
            return Value.Mapping([]);
        }

        var (value, next) = ParseBlock(rawLines, 0, rawLines[0].Indent);
        if (next < rawLines.Count)
        {
            throw new ParseException(rawLines[next].Number, "unexpected indentation");
        }
        return value;
    }

    private static (Value Value, int Next) ParseBlock(List<RawLine> lines, int start, int indent)
    {
        if (start >= lines.Count)
        {
            return (Value.Scalar(""), start);
        }

        return IsSequenceItem(lines[start].Text)
            ? ParseSequence(lines, start, indent)
            : ParseMapping(lines, start, indent);
    }

    private static bool IsSequenceItem(string text) => text == "-" || text.StartsWith("- ", StringComparison.Ordinal);

    private static (Value Value, int Next) ParseMapping(List<RawLine> lines, int start, int indent)
    {
        var entries = new List<Entry>();
        var index = start;

        while (index < lines.Count && lines[index].Indent == indent && !IsSequenceItem(lines[index].Text))
        {
            var line = lines[index];
            var colonIndex = FindKeyColon(line.Text);
            if (colonIndex < 0)
            {
                // Not a key line; stop the block here (tolerated like the JS
                // parser's permissive mode).
                break;
            }

            var rawKey = line.Text[..colonIndex].Trim();
            var key = UnquoteScalar(rawKey);
            var rest = line.Text[(colonIndex + 1)..].Trim();

            // Drop a trailing comment on a bare `key: value # note` line, but
            // never inside a quoted scalar.
            if (!IsQuoted(rest))
            {
                rest = StripTrailingComment(rest);
            }

            if (rest.Length > 0)
            {
                entries.Add(new Entry(key, Value.Scalar(UnquoteScalar(rest))));
                index++;
                continue;
            }

            var childIndent = index + 1 < lines.Count ? lines[index + 1].Indent : (int?)null;
            if (childIndent is not null && childIndent > indent)
            {
                var (value, next) = ParseBlock(lines, index + 1, childIndent.Value);
                entries.Add(new Entry(key, value));
                index = next;
            }
            else
            {
                entries.Add(new Entry(key, Value.Scalar("")));
                index++;
            }
        }

        return (Value.Mapping(entries), index);
    }

    private static (Value Value, int Next) ParseSequence(List<RawLine> lines, int start, int indent)
    {
        var items = new List<Value>();
        var index = start;

        while (index < lines.Count && lines[index].Indent == indent && IsSequenceItem(lines[index].Text))
        {
            var line = lines[index];
            var dashText = line.Text[1..];
            var spacesAfterDash = dashText.Length - dashText.TrimStart(' ').Length;
            var content = dashText[spacesAfterDash..].Trim();

            if (content.Length == 0)
            {
                var childIndent = index + 1 < lines.Count ? lines[index + 1].Indent : (int?)null;
                if (childIndent is not null && childIndent > indent)
                {
                    var (value, next) = ParseBlock(lines, index + 1, childIndent.Value);
                    items.Add(value);
                    index = next;
                }
                else
                {
                    items.Add(Value.Scalar(""));
                    index++;
                }
                continue;
            }

            if (IsSequenceItem(content) || FindKeyColon(content) >= 0)
            {
                // `- key: value` starts a mapping whose continuation lines align
                // with the first key's column.
                var contentColumn = indent + 1 + spacesAfterDash;
                var synthetic = new List<RawLine>(lines)
                {
                    [index] = new RawLine(line.Number, contentColumn, content),
                };
                var (value, next) = ParseMapping(synthetic, index, contentColumn);
                items.Add(value);
                index = next;
            }
            else
            {
                items.Add(Value.Scalar(UnquoteScalar(StripTrailingComment(content))));
                index++;
            }
        }

        return (Value.Sequence(items), index);
    }

    private static int FindKeyColon(string text)
    {
        var inDoubleQuotes = false;
        var inSingleQuotes = false;
        char? previous = null;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];

            if (character == '"' && !inSingleQuotes)
            {
                if (!inDoubleQuotes || previous != '\\')
                {
                    inDoubleQuotes = !inDoubleQuotes;
                }
            }
            else if (character == '\'' && !inDoubleQuotes)
            {
                if (!inSingleQuotes || previous != '\'')
                {
                    inSingleQuotes = !inSingleQuotes;
                }
            }
            else if (character == ':' && !inDoubleQuotes && !inSingleQuotes)
            {
                if (index + 1 == text.Length || text[index + 1] == ' ')
                {
                    return index;
                }
            }

            previous = character;
        }

        return -1;
    }

    private static bool IsQuoted(string text) =>
        (text.Length >= 2 && text.StartsWith('"') && text.EndsWith('"'))
        || (text.Length >= 2 && text.StartsWith('\'') && text.EndsWith('\''));

    private static string StripTrailingComment(string text)
    {
        char? previous = null;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '#' && previous is ' ' or '\t')
            {
                return text[..index].Trim();
            }
            previous = text[index];
        }
        return text;
    }

    public static string UnquoteScalar(string text)
    {
        var trimmed = text.Trim();

        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            return UnescapeDoubleQuoted(trimmed[1..^1]);
        }

        if (trimmed.Length >= 2 && trimmed.StartsWith('\'') && trimmed.EndsWith('\''))
        {
            return trimmed[1..^1].Replace("''", "'");
        }

        return trimmed;
    }

    private static string UnescapeDoubleQuoted(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\\' && index + 1 < text.Length)
            {
                index++;
                result.Append(text[index] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    _ => text[index],
                });
            }
            else
            {
                result.Append(text[index]);
            }
        }
        return result.ToString();
    }

    // MARK: - Writing

    public static string Emit(Value value)
    {
        var lines = new List<string>();
        EmitValue(value, 0, lines);
        return lines.Count == 0 ? "" : string.Join("\n", lines) + "\n";
    }

    private static void EmitValue(Value value, int indent, List<string> lines)
    {
        var pad = new string(' ', indent);

        switch (value.ValueKind)
        {
            case Value.Kind.Scalar:
                lines.Add(pad + QuoteScalarIfNeeded(value.ScalarValue!));
                break;

            case Value.Kind.Sequence:
                foreach (var item in value.SequenceValue!)
                {
                    if (item.ValueKind == Value.Kind.Scalar)
                    {
                        lines.Add(pad + "- " + QuoteScalarIfNeeded(item.ScalarValue!));
                        continue;
                    }

                    var itemLines = new List<string>();
                    EmitValue(item, indent + 2, itemLines);
                    if (itemLines.Count > 0)
                    {
                        lines.Add(pad + "- " + itemLines[0][(indent + 2)..]);
                        lines.AddRange(itemLines.Skip(1));
                    }
                }
                break;

            default:
                foreach (var entry in value.MappingValue!)
                {
                    switch (entry.Value.ValueKind)
                    {
                        case Value.Kind.Scalar:
                            lines.Add(pad + QuoteKeyIfNeeded(entry.Key) + ": " + QuoteScalarIfNeeded(entry.Value.ScalarValue!));
                            break;

                        case Value.Kind.Sequence when entry.Value.SequenceValue!.Count == 0:
                            lines.Add(pad + QuoteKeyIfNeeded(entry.Key) + ": []");
                            break;

                        case Value.Kind.Mapping when entry.Value.MappingValue!.Count == 0:
                            lines.Add(pad + QuoteKeyIfNeeded(entry.Key) + ": {}");
                            break;

                        default:
                            lines.Add(pad + QuoteKeyIfNeeded(entry.Key) + ":");
                            EmitValue(entry.Value, indent + 2, lines);
                            break;
                    }
                }
                break;
        }
    }

    private static readonly HashSet<string> ReservedScalars =
    [
        "true", "false", "null", "~",
        "yes", "no", "on", "off",
        "True", "False", "Null", "TRUE", "FALSE", "NULL",
    ];

    public static string QuoteScalarIfNeeded(string scalar, bool quoteNumbers = true)
    {
        var needsQuoting = scalar.Length == 0
            || scalar != scalar.Trim()
            || ReservedScalars.Contains(scalar)
            || (quoteNumbers && NumericScalarRegex().IsMatch(scalar))
            || scalar.Contains(": ", StringComparison.Ordinal)
            || scalar.Contains(" #", StringComparison.Ordinal)
            || scalar.EndsWith(':')
            || scalar.EndsWith('#')
            || scalar.StartsWith('#')
            || scalar.StartsWith("- ", StringComparison.Ordinal)
            || (scalar.Length > 0 && "?:,[]{}&*!|>'\"%@`".Contains(scalar[0]));

        if (!needsQuoting)
        {
            return scalar;
        }

        var escaped = scalar.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }

    public static string QuoteKeyIfNeeded(string key)
    {
        var needsQuoting = key.Length == 0
            || !PlainKeyRegex().IsMatch(key)
            || key.StartsWith(' ')
            || key.EndsWith(' ');

        if (!needsQuoting)
        {
            return key;
        }

        var escaped = key.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }

    private static string[] SplitLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
}
