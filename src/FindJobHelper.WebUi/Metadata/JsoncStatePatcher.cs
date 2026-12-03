using System.Text;
using System.Text.Json;

namespace FindJobHelper.WebUi;

/// <summary>
/// Patches the top-level state properties of a JSONC <c>metadata.json</c>
/// document in place, preserving all other properties, formatting, and comments
/// byte-for-byte (ADR 0002).
/// </summary>
public static class JsoncStatePatcher
{
    private const byte SlashByte = (byte) '/';
    private const byte CommaByte = (byte) ',';

    private readonly record struct ByteSpan(int Start, int End);

    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly string[] StateFieldAliases =
    [
        "state",
        "status",
        "state_note",
        "stateNote",
        "note",
    ];

    public static string PatchState(string json, string stateWireName, string? note)
    {
        var utf8 = Encoding.UTF8.GetBytes(json);
        var stateSpans = CollectStateFieldSpans(utf8);
        var entries = BuildStateEntries(stateWireName: stateWireName, note: note);
        if (stateSpans.Count == 0)
        {
            return InsertStateEntries(utf8, entries);
        }

        return ReplaceStateEntries(utf8, stateSpans, entries);
    }

    private static List<string> BuildStateEntries(string stateWireName, string? note)
    {
        var stateValue = JsonSerializer.Serialize(stateWireName);
        var entries = new List<string>
        {
            $"\"state\": {stateValue}",
            $"\"status\": {stateValue}",
        };
        var trimmedNote = note?.Trim();
        if (!string.IsNullOrEmpty(trimmedNote))
        {
            var noteValue = JsonSerializer.Serialize(trimmedNote);
            entries.Add($"\"state_note\": {noteValue}");
        }

        return entries;
    }

    private static string ReplaceStateEntries(
        byte[] utf8,
        List<ByteSpan> stateSpans,
        List<string> entries)
    {
        var firstStart = stateSpans[0].Start;
        var lastEnd = stateSpans[^1].End;
        var prefix = utf8.AsSpan(start: 0, length: firstStart);
        var suffix = utf8.AsSpan(lastEnd);
        var interior = CollectInteriorWithoutCommas(utf8, stateSpans);

        var inserted = string.Join(separator: ", ", values: entries);
        var previousByte = LastMeaningfulByte(prefix);
        var needsLeadingComma = previousByte is not ((byte) '{' or (byte) ',');
        var nextToken = FirstMeaningfulByte(suffix);
        var needsTrailingComma = nextToken is (byte) '"';
        if (needsLeadingComma)
        {
            inserted = $",{inserted}";
        }

        if (needsTrailingComma)
        {
            inserted = $"{inserted},";
        }

        var prefixText = Encoding.UTF8.GetString(prefix);
        var suffixText = Encoding.UTF8.GetString(suffix);
        return $"{prefixText}{inserted}{interior}{suffixText}";
    }

    private static string CollectInteriorWithoutCommas(
        byte[] utf8,
        List<ByteSpan> stateSpans)
    {
        var interior = new StringBuilder();
        for (var index = 0; index < stateSpans.Count - 1; index++)
        {
            var gapStart = stateSpans[index].End;
            var gapEnd = stateSpans[index + 1].Start;
            AppendGapWithoutCommas(interior, utf8, gapStart: gapStart, gapEnd: gapEnd);
        }

        return interior.ToString();
    }

    private static void AppendGapWithoutCommas(
        StringBuilder target,
        byte[] utf8,
        int gapStart,
        int gapEnd)
    {
        var position = gapStart;
        while (position < gapEnd)
        {
            var current = utf8[position];
            if (current == SlashByte)
            {
                var commentEnd = FindLineOrBlockCommentEnd(utf8, start: position, limit: gapEnd);
                var commentBytes = utf8.AsSpan(start: position, length: commentEnd - position);
                var commentText = Encoding.UTF8.GetString(commentBytes);
                target.Append(commentText);
                position = commentEnd;
                continue;
            }

            if (current != CommaByte)
            {
                target.Append((char) current);
            }

            position++;
        }
    }

    private static int FindLineOrBlockCommentEnd(ReadOnlySpan<byte> span, int start, int limit)
    {
        var isBlockComment = IsBlockCommentStart(span, start: start, limit: limit);
        if (isBlockComment)
        {
            return FindBlockCommentEnd(span, start: start, limit: limit);
        }

        var lineEnd = start;
        while (lineEnd < limit)
        {
            if (span[lineEnd] == (byte) '\n')
            {
                return lineEnd + 1;
            }

            lineEnd++;
        }

        return limit;
    }

    private static bool IsBlockCommentStart(ReadOnlySpan<byte> span, int start, int limit)
    {
        var nextIndex = start + 1;
        if (nextIndex >= limit)
        {
            return false;
        }

        if (span[nextIndex] == (byte) '*')
        {
            return true;
        }

        return false;
    }

    private static int FindBlockCommentEnd(ReadOnlySpan<byte> span, int start, int limit)
    {
        var position = start + 2;
        while (position + 1 < limit)
        {
            var isStar = span[position] == (byte) '*';
            var isSlash = span[position + 1] == (byte) '/';
            if (isStar && isSlash)
            {
                return position + 2;
            }

            position++;
        }

        return limit;
    }

    private static byte? LastMeaningfulByte(ReadOnlySpan<byte> span)
    {
        var position = span.Length - 1;
        while (position >= 0)
        {
            var current = span[position];
            if (IsAsciiWhitespace(current))
            {
                position--;
                continue;
            }

            if (!IsCommentTail(span, position))
            {
                return current;
            }

            position = SkipCommentBackwards(span, position);
        }

        return null;
    }

    private static bool IsCommentTail(ReadOnlySpan<byte> span, int position)
    {
        if (position <= 0)
        {
            return false;
        }

        if (span[position] != (byte) '/')
        {
            return false;
        }

        var previous = span[position - 1];
        if (previous is (byte) '/' or (byte) '*')
        {
            return true;
        }

        return false;
    }

    private static int SkipCommentBackwards(ReadOnlySpan<byte> span, int position)
    {
        var isLineComment = span[position - 1] == (byte) '/';
        position -= 2;
        if (isLineComment)
        {
            while (position >= 0)
            {
                if (span[position] == (byte) '\n')
                {
                    break;
                }

                position--;
            }

            return position;
        }

        while (position >= 1)
        {
            var isSlash = span[position] == (byte) '/';
            var isStar = span[position - 1] == (byte) '*';
            if (isSlash && isStar)
            {
                break;
            }

            position--;
        }

        return position - 2;
    }

    private static byte? FirstMeaningfulByte(ReadOnlySpan<byte> span)
    {
        var position = 0;
        while (position < span.Length)
        {
            var current = span[position];
            if (IsAsciiWhitespace(current))
            {
                position++;
                continue;
            }

            if (current != SlashByte)
            {
                return current;
            }

            position = FindLineOrBlockCommentEnd(span, start: position, limit: span.Length);
        }

        return null;
    }

    private static string InsertStateEntries(byte[] utf8, List<string> entries)
    {
        var rootEnd = FindRootObjectEnd(utf8);
        var prefix = utf8.AsSpan(start: 0, length: rootEnd);
        var suffix = utf8.AsSpan(rootEnd);

        var previousByte = LastMeaningfulByte(prefix);
        var needsLeadingComma = IsSeparatorNeeded(previousByte);
        var lastNewline = prefix.LastIndexOf((byte) '\n');
        if (lastNewline < 0)
        {
            return InsertSingleLineEntries(
                prefix: prefix,
                suffix: suffix,
                entries: entries,
                needsLeadingComma: needsLeadingComma);
        }

        return InsertMultiLineEntries(
            prefix: prefix,
            suffix: suffix,
            entries: entries,
            lastNewline: lastNewline,
            needsLeadingComma: needsLeadingComma);
    }

    private static bool IsSeparatorNeeded(byte? previousByte)
    {
        if (previousByte is null)
        {
            return false;
        }

        if (previousByte is (byte) '{' or (byte) ',')
        {
            return false;
        }

        return true;
    }

    private static string InsertSingleLineEntries(
        ReadOnlySpan<byte> prefix,
        ReadOnlySpan<byte> suffix,
        List<string> entries,
        bool needsLeadingComma)
    {
        var contentEnd = LastNonWhitespaceEnd(prefix);
        var headText = Encoding.UTF8.GetString(prefix[..contentEnd]);
        var separator = needsLeadingComma ? ", " : string.Empty;
        var joinedEntries = string.Join(separator: ", ", values: entries);
        var suffixText = Encoding.UTF8.GetString(suffix);
        var spacedSuffix = suffixText.StartsWith("}", StringComparison.Ordinal)
            ? $" {suffixText}"
            : suffixText;
        return $"{headText}{separator}{joinedEntries}{spacedSuffix}";
    }

    private static string InsertMultiLineEntries(
        ReadOnlySpan<byte> prefix,
        ReadOnlySpan<byte> suffix,
        List<string> entries,
        int lastNewline,
        bool needsLeadingComma)
    {
        var contentEnd = LastNonWhitespaceEnd(prefix);
        var headText = Encoding.UTF8.GetString(prefix[..contentEnd]);
        var newLine = DetectNewLine(prefix, lastNewline);
        var closingIndent = ClosingBraceIndent(prefix, lastNewline);
        var entryIndent = $"{closingIndent}  ";
        var builder = new StringBuilder();
        builder.Append(headText);
        if (needsLeadingComma)
        {
            builder.Append(',');
        }

        for (var index = 0; index < entries.Count; index++)
        {
            builder.Append(newLine);
            builder.Append(entryIndent);
            builder.Append(entries[index]);
            var lastEntryIndex = entries.Count - 1;
            if (index < lastEntryIndex)
            {
                builder.Append(',');
            }
        }

        builder.Append(newLine);
        builder.Append(closingIndent);
        var suffixText = Encoding.UTF8.GetString(suffix);
        builder.Append(suffixText);
        return builder.ToString();
    }

    private static int LastNonWhitespaceEnd(ReadOnlySpan<byte> span)
    {
        for (var index = span.Length - 1; index >= 0; index--)
        {
            if (!IsAsciiWhitespace(span[index]))
            {
                return index + 1;
            }
        }

        return 0;
    }

    private static string ClosingBraceIndent(ReadOnlySpan<byte> prefix, int lastNewline)
    {
        var indentEnd = lastNewline + 1;
        while (indentEnd < prefix.Length)
        {
            var isIndentByte = prefix[indentEnd] is (byte) ' ' or (byte) '\t';
            if (!isIndentByte)
            {
                break;
            }

            indentEnd++;
        }

        var indentBytes = prefix[(lastNewline + 1)..indentEnd];
        return Encoding.UTF8.GetString(indentBytes);
    }

    private static string DetectNewLine(ReadOnlySpan<byte> prefix, int lastNewline)
    {
        if (lastNewline <= 0)
        {
            return "\n";
        }

        if (prefix[lastNewline - 1] == (byte) '\r')
        {
            return "\r\n";
        }

        return "\n";
    }

    private static int FindRootObjectEnd(byte[] utf8)
    {
        var reader = new Utf8JsonReader(utf8, ReaderOptions);
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidOperationException("metadata.json must contain a JSON object.");
        }

        while (reader.Read())
        {
            if (IsRootObjectEnd(reader))
            {
                return (int) reader.TokenStartIndex;
            }
        }

        throw new JsonException("The metadata.json root object was not closed.");
    }

    private static List<ByteSpan> CollectStateFieldSpans(byte[] utf8)
    {
        var reader = new Utf8JsonReader(utf8, ReaderOptions);
        var spans = new List<ByteSpan>();
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidOperationException("metadata.json must contain a JSON object.");
        }

        while (reader.Read())
        {
            if (IsRootObjectEnd(reader))
            {
                return spans;
            }

            if (!IsTopLevelProperty(reader))
            {
                continue;
            }

            var nameStart = (int) reader.TokenStartIndex;
            var name = reader.GetString();
            if (name is null)
            {
                continue;
            }

            if (!IsStateFieldName(name))
            {
                continue;
            }

            var valueEnd = ReadValueEnd(ref reader);
            spans.Add(new ByteSpan(Start: nameStart, End: valueEnd));
        }

        throw new JsonException("The metadata.json root object was not closed.");
    }

    private static bool IsRootObjectEnd(Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.EndObject)
        {
            return false;
        }

        if (reader.CurrentDepth == 0)
        {
            return true;
        }

        return false;
    }

    private static bool IsTopLevelProperty(Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.PropertyName)
        {
            return false;
        }

        if (reader.CurrentDepth == 1)
        {
            return true;
        }

        return false;
    }

    private static bool IsStateFieldName(string name)
    {
        foreach (var alias in StateFieldAliases)
        {
            if (string.Equals(a: name, b: alias, comparisonType: StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int ReadValueEnd(ref Utf8JsonReader reader)
    {
        reader.Read();
        var isContainer = reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray;
        if (!isContainer)
        {
            var tokenStart = (int) reader.TokenStartIndex;
            var rawLength = TokenRawLength(reader);
            return tokenStart + rawLength;
        }

        var containerDepth = reader.CurrentDepth;
        while (reader.Read())
        {
            var closedDepth = reader.CurrentDepth == containerDepth - 1;
            var isCloseToken = reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray;
            if (closedDepth && isCloseToken)
            {
                var endIndex = (int) reader.TokenStartIndex;
                return endIndex + 1;
            }
        }

        throw new JsonException("The metadata.json value was not terminated.");
    }

    private static int TokenRawLength(Utf8JsonReader reader)
    {
        var valueLength = reader.HasValueSequence
            ? (int) reader.ValueSequence.Length
            : reader.ValueSpan.Length;
        if (reader.TokenType == JsonTokenType.String)
        {
            return valueLength + 2;
        }

        return valueLength;
    }

    private static bool IsAsciiWhitespace(byte value)
    {
        return value is (byte) ' ' or (byte) '\t' or (byte) '\r' or (byte) '\n';
    }
}
