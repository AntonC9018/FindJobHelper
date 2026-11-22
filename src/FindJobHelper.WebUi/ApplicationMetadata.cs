using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;

namespace FindJobHelper.WebUi;

/// <summary>Recruiter block of <c>metadata.json</c>. Present when name or profile url is set.</summary>
public sealed record RecruiterMetadata(
    string? Name,
    string? Title,
    string? ProfileUrl,
    string? Location,
    string? Notes)
{
    public bool IsPresent =>
        !string.IsNullOrWhiteSpace(Name) || !string.IsNullOrWhiteSpace(ProfileUrl);
}

/// <summary>
/// Agent-written per-folder contract ingested by Refresh (fjw-w4u.3).
/// Agents write this file inside the application folder; the server upserts
/// the sqlite store from it. Unknown properties are ignored so agents can add
/// context freely. Key aliases accept the obvious snake_case/camelCase
/// variants; <see cref="State"/> is always a canonical wire name
/// (<c>added</c>, <c>generated</c>, <c>sent</c>, <c>followed-up</c>,
/// <c>interview</c>, <c>rejection</c>, <c>closed</c>, <c>n/a</c>,
/// <c>other</c>), derived with the same rules as the frozen
/// <c>data/index.csv</c> statuses.
/// </summary>
public sealed record ApplicationMetadata(
    string? Nr,
    string Title,
    string Company,
    string? CompanyUrl,
    string? JobUrl,
    string? SourceUrl,
    string? RequisitionId,
    string State,
    string? StateNote,
    RecruiterMetadata? Recruiter)
{
    public static bool TryParse(
        string json,
        [NotNullWhen(true)] out ApplicationMetadata? metadata,
        [NotNullWhen(false)] out string? error)
    {
        metadata = null;
        error = null;
        JsonDocument document;
        try
        {
            // metadata.json is one of the program-consumed JSON files that
            // allow comments (ADR 0002), so parsing skips them and tolerates
            // trailing commas like the other workspace loaders.
            document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });
        }
        catch (JsonException ex)
        {
            error = $"Invalid JSON: {ex.Message}";
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "metadata.json must contain a JSON object.";
                return false;
            }

            var properties = IndexProperties(document.RootElement);
            var title = ReadText(properties, "title") ?? string.Empty;
            var company = ReadText(properties, "company") ?? string.Empty;
            var companyUrl = ReadText(properties, "company_url", "companyUrl");
            var jobUrl = ReadText(properties, "job_url", "jobUrl");
            var sourceUrl = ReadText(properties, "source_url", "sourceUrl");
            var requisitionId = ReadText(properties, "requisition_id", "requisitionId");
            var rawState = ReadText(properties, "state", "status");
            var (state, derivedNote) = ApplicationStateExtensions.DeriveFromStatus(rawState);
            var explicitNote = ReadText(properties, "state_note", "stateNote", "note");
            var rawNote = explicitNote ?? derivedNote;
            var (canonicalState, canonicalNote) = Canonicalize(state, rawState, rawNote);
            var stateNote = canonicalNote;
            var recruiter = ReadRecruiter(properties);
            var nr = ReadNr(properties);
            var wireState = canonicalState.ToWireName();
            metadata = new ApplicationMetadata(
                Nr: nr,
                Title: title,
                Company: company,
                CompanyUrl: companyUrl,
                JobUrl: jobUrl,
                SourceUrl: sourceUrl,
                RequisitionId: requisitionId,
                State: wireState,
                StateNote: stateNote,
                Recruiter: recruiter);
            return true;
        }
    }

    /// <summary>
    /// Promotes the legacy <c>n/a</c>-plus-reason form when the reason names
    /// an outcome that is now a state of its own: <c>n/a</c> with a
    /// <c>closed</c> or <c>rejected</c> note becomes <c>closed</c> or
    /// <c>rejection</c>, and the redundant note is dropped. Every other
    /// <c>n/a</c> keeps its reason.
    /// </summary>
    private static (ApplicationState State, string? Note) Canonicalize(
        ApplicationState state,
        string? rawState,
        string? note)
    {
        var isNotApplicable = state == ApplicationState.NotApplicable;
        if (!isNotApplicable)
        {
            return (state, note);
        }

        var legacyText = rawState;
        if (string.IsNullOrWhiteSpace(legacyText))
        {
            legacyText = note;
        }

        var (promoted, promotedNote) = ApplicationStateExtensions.PromoteLegacyNotApplicable(
            legacyText,
            note);
        return (promoted, promotedNote);
    }

    private static RecruiterMetadata? ReadRecruiter(Dictionary<string, JsonElement> properties)
    {
        if (!properties.TryGetValue("recruiter", out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var recruiterProperties = IndexProperties(element);
        var name = ReadText(recruiterProperties, "name");
        var title = ReadText(recruiterProperties, "title", "headline");
        var profileUrl = ReadText(recruiterProperties, "profile_url", "profileUrl", "url");
        var location = ReadText(recruiterProperties, "location");
        var notes = ReadText(recruiterProperties, "notes", "note");
        return new RecruiterMetadata(
            Name: name,
            Title: title,
            ProfileUrl: profileUrl,
            Location: location,
            Notes: notes);
    }

    private static string? ReadNr(Dictionary<string, JsonElement> properties)
    {
        if (!properties.TryGetValue("nr", out var nrElement))
        {
            properties.TryGetValue("number", out nrElement);
        }

        if (nrElement.ValueKind == JsonValueKind.String)
        {
            return Normalize(nrElement.GetString());
        }

        if (nrElement.ValueKind == JsonValueKind.Number)
        {
            return nrElement.GetRawText();
        }

        return null;
    }

    private static string? ReadText(Dictionary<string, JsonElement> properties, params string[] names)
    {
        foreach (var name in names)
        {
            if (!properties.TryGetValue(name, out var element))
            {
                continue;
            }

            if (element.ValueKind == JsonValueKind.String)
            {
                return Normalize(element.GetString());
            }

            if (element.ValueKind == JsonValueKind.Number)
            {
                return element.GetRawText();
            }
        }

        return null;
    }

    private static Dictionary<string, JsonElement> IndexProperties(JsonElement element)
    {
        var index = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            index[property.Name] = property.Value;
        }

        return index;
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    /// <summary>
    /// Patches the state fields of a <c>metadata.json</c> document, preserving
    /// everything else byte-for-byte, including comments (ADR 0002).
    /// Canonicalizes to <c>state</c> plus <c>status</c> (kept in sync for
    /// readers that only know the legacy key) and to <c>state_note</c>
    /// (aliases removed). Returns the rewritten JSON. Throws
    /// <see cref="JsonException"/> for malformed documents and
    /// <see cref="InvalidOperationException"/> when the root is not an
    /// object.
    /// </summary>
    public static string PatchStateJson(string json, string stateWireName, string? note)
    {
        var utf8 = Encoding.UTF8.GetBytes(json);
        var stateSpans = CollectStateFieldSpans(utf8);
        var entries = BuildStateEntries(stateWireName, note);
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
        var hasNote = !string.IsNullOrEmpty(trimmedNote);
        if (hasNote)
        {
            entries.Add($"\"state_note\": {JsonSerializer.Serialize(trimmedNote)}");
        }

        return entries;
    }

    /// <summary>
    /// Replaces every removed state property with one canonical block at the
    /// position of the first removed property. Comments that sat between the
    /// removed properties are kept between the block and the rest of the
    /// document. Comma separators come from the surrounding text: in a
    /// well-formed document a top-level property is preceded by <c>{</c> or
    /// <c>,</c> and followed by <c>,</c> or <c>}</c>, where comments may sit
    /// between the byte and the separator, so commas are prepended or
    /// appended only when the comment-aware scans say the neighbor carries
    /// none.
    /// </summary>
    private static string ReplaceStateEntries(
        byte[] utf8,
        List<(int Start, int End)> stateSpans,
        List<string> entries)
    {
        var firstStart = stateSpans[0].Start;
        var lastEnd = stateSpans[stateSpans.Count - 1].End;
        var prefix = utf8.AsSpan(0, firstStart);
        var suffix = utf8.AsSpan(lastEnd);
        var interior = CollectInteriorWithoutCommas(utf8, stateSpans);

        var inserted = string.Join(", ", entries);
        var previousByte = LastMeaningfulByte(prefix);
        var needsLeadingComma = previousByte is not ((byte)'{' or (byte)',');
        var nextToken = FirstMeaningfulByte(suffix);
        var needsTrailingComma = nextToken is (byte)'"';
        if (needsLeadingComma)
        {
            inserted = "," + inserted;
        }

        if (needsTrailingComma)
        {
            inserted += ",";
        }

        var patched = Encoding.UTF8.GetString(prefix)
            + inserted
            + interior
            + Encoding.UTF8.GetString(suffix);
        return patched;
    }

    /// <summary>
    /// Text between the first and last removed property span, with commas
    /// dropped. Only whitespace, commas, and comments can appear there in a
    /// well-formed document; dropping commas leaves the comments in their
    /// original layout while the replacement block takes over separation.
    /// </summary>
    private static string CollectInteriorWithoutCommas(
        byte[] utf8,
        List<(int Start, int End)> stateSpans)
    {
        var interior = new StringBuilder();
        for (var i = 0; i < stateSpans.Count - 1; i++)
        {
            var gapStart = stateSpans[i].End;
            var gapEnd = stateSpans[i + 1].Start;
            var position = gapStart;
            while (position < gapEnd)
            {
                var current = utf8[position];
                var isCommentStart = current == (byte)'/';
                if (isCommentStart)
                {
                    var commentEnd = FindLineOrBlockCommentEnd(utf8, position, gapEnd);
                    interior.Append(Encoding.UTF8.GetString(
                        utf8.AsSpan(position, commentEnd - position)));
                    position = commentEnd;
                    continue;
                }
                var isComma = current == (byte)',';
                if (!isComma)
                {
                    interior.Append((char)current);
                }

                position++;
            }
        }

        return interior.ToString();
    }

    /// <summary>End offset (exclusive) of the line or block comment that
    /// starts at <paramref name="start"/>, including its terminator.</summary>
    private static int FindLineOrBlockCommentEnd(ReadOnlySpan<byte> span, int start, int limit)
    {
        var isBlockComment = start + 1 < limit && span[start + 1] == (byte)'*';
        if (!isBlockComment)
        {
            var lineEnd = start;
            while (lineEnd < limit && span[lineEnd] != (byte)'\n')
            {
                lineEnd++;
            }

            var includeNewline = lineEnd < limit;
            return includeNewline ? lineEnd + 1 : lineEnd;
        }

        var position = start + 2;
        while (position + 1 < limit)
        {
            var blockClosed = span[position] == (byte)'*'
                && span[position + 1] == (byte)'/';
            if (blockClosed)
            {
                return position + 2;
            }

            position++;
        }

        return limit;
    }

    /// <summary>
    /// Last byte of the span that is neither whitespace nor part of a
    /// comment, scanning backwards; comments must be skipped because a
    /// comma can sit before a comment that sits before the property.
    /// </summary>
    private static byte? LastMeaningfulByte(ReadOnlySpan<byte> span)
    {
        var position = span.Length - 1;
        while (position >= 0)
        {
            var current = span[position];
            var isWhitespace = current is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
            if (isWhitespace)
            {
                position--;
                continue;
            }

            var isCommentTail = current == (byte)'/'
                && position > 0
                && (span[position - 1] == (byte)'/' || span[position - 1] == (byte)'*');
            if (!isCommentTail)
            {
                return current;
            }

            // Walk to the comment start: a line comment reaches back to a
            // newline, a block comment to the opening "/*". Strings cannot
            // appear in these positions of a well-formed document.
            var isLineComment = span[position - 1] == (byte)'/';
            if (isLineComment)
            {
                position -= 2;
                while (position >= 0 && span[position] != (byte)'\n')
                {
                    position--;
                }
            }
            else
            {
                position -= 2;
                while (position >= 1
                    && !(span[position] == (byte)'/'
                        && span[position - 1] == (byte)'*'))
                {
                    position--;
                }

                position -= 2;
            }
        }

        return null;
    }

    /// <summary>
    /// First byte of the span that is neither whitespace nor comment content,
    /// scanning forwards past complete comments.
    /// </summary>
    private static byte? FirstMeaningfulByte(ReadOnlySpan<byte> span)
    {
        var position = 0;
        while (position < span.Length)
        {
            var current = span[position];
            var isWhitespace = current is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
            if (isWhitespace)
            {
                position++;
                continue;
            }

            var isCommentStart = current == (byte)'/';
            if (!isCommentStart)
            {
                return current;
            }

            position = FindLineOrBlockCommentEnd(span, position, span.Length);
        }

        return null;
    }

    /// <summary>
    /// Adds the state entries to a document that had none. The block goes
    /// before the closing brace with a leading comma unless the brace is
    /// preceded by <c>{</c>, another comma, or a comment (which in a
    /// well-formed document already sits behind the separator). Multi-line
    /// documents get one entry per line at the closing brace's indentation
    /// plus two spaces; single-line documents get inline entries.
    /// </summary>
    private static string InsertStateEntries(byte[] utf8, List<string> entries)
    {
        var rootEnd = FindRootObjectEnd(utf8);
        var prefix = utf8.AsSpan(0, rootEnd);
        var suffix = utf8.AsSpan(rootEnd);

        var previousByte = LastMeaningfulByte(prefix);
        var needsLeadingComma = previousByte is not null
            && previousByte is not ((byte)'{' or (byte)',');

        var lastNewline = prefix.LastIndexOf((byte)'\n');
        var isSingleLine = lastNewline < 0;
        if (isSingleLine)
        {
            var inlineContentEnd = LastNonWhitespaceEnd(prefix);
            var inlineHead = prefix[..inlineContentEnd];
            var inlineSeparator = needsLeadingComma ? ", " : "";
            var inlineSuffix = Encoding.UTF8.GetString(suffix);
            var spacedSuffix = inlineSuffix.StartsWith("}", StringComparison.Ordinal)
                ? " " + inlineSuffix
                : inlineSuffix;
            var patched = Encoding.UTF8.GetString(inlineHead)
                + inlineSeparator
                + string.Join(", ", entries)
                + spacedSuffix;
            return patched;
        }

        var contentEnd = LastNonWhitespaceEnd(prefix);
        var head = prefix[..contentEnd];
        var newLine = DetectNewLine(prefix, lastNewline);
        var closingIndent = ClosingBraceIndent(prefix, lastNewline);
        var entryIndent = closingIndent + "  ";
        var joined = needsLeadingComma ? "," : "";
        for (var i = 0; i < entries.Count; i++)
        {
            joined += $"{newLine}{entryIndent}{entries[i]}";
            var hasMoreEntries = i < entries.Count - 1;
            if (hasMoreEntries)
            {
                joined += ",";
            }
        }

        var patchedMultiLine = Encoding.UTF8.GetString(head)
            + joined
            + newLine
            + closingIndent
            + Encoding.UTF8.GetString(suffix);
        return patchedMultiLine;
    }

    /// <summary>Index just past the last byte that is not whitespace.</summary>
    private static int LastNonWhitespaceEnd(ReadOnlySpan<byte> span)
    {
        for (var i = span.Length - 1; i >= 0; i--)
        {
            var isWhitespace = span[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
            if (!isWhitespace)
            {
                return i + 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// Whitespace between the last newline and the closing brace. Returns an
    /// empty string when that region holds non-whitespace (a closing brace
    /// on the same line as content, with the newline belonging to a comment).
    /// </summary>
    private static string ClosingBraceIndent(ReadOnlySpan<byte> prefix, int lastNewline)
    {
        var indentEnd = lastNewline + 1;
        while (indentEnd < prefix.Length)
        {
            var isIndentByte = prefix[indentEnd] is (byte)' ' or (byte)'\t';
            if (!isIndentByte)
            {
                break;
            }

            indentEnd++;
        }

        var indentBytes = prefix[(lastNewline + 1)..indentEnd];
        return Encoding.UTF8.GetString(indentBytes);
    }

    /// <summary>
    /// Newline of the document: the byte before the last newline says whether
    /// the closing brace's line follows a CRLF pair, so inserted entries
    /// match the document instead of the platform.
    /// </summary>
    private static string DetectNewLine(ReadOnlySpan<byte> prefix, int lastNewline)
    {
        var isCarriageReturn = lastNewline > 0 && prefix[lastNewline - 1] == (byte)'\r';
        if (isCarriageReturn)
        {
            return "\r\n";
        }

        return "\n";
    }

    private static int FindRootObjectEnd(byte[] utf8)
    {
        var reader = new Utf8JsonReader(
            utf8,
            new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidOperationException(
                "metadata.json must contain a JSON object.");
        }

        while (reader.Read())
        {
            var rootClosed = reader.TokenType == JsonTokenType.EndObject
                && reader.CurrentDepth == 0;
            if (rootClosed)
            {
                return (int)reader.TokenStartIndex;
            }
        }

        throw new JsonException("The metadata.json root object was not closed.");
    }

    /// <summary>
    /// Source spans (byte offsets) of every top-level state property: from the
    /// property name through the end of its value. Any value kind is
    /// replaceable, so a stray object or array under <c>state</c> is removed
    /// like a scalar would be.
    /// </summary>
    private static List<(int Start, int End)> CollectStateFieldSpans(byte[] utf8)
    {
        var reader = new Utf8JsonReader(
            utf8,
            new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        var spans = new List<(int Start, int End)>();
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InvalidOperationException(
                "metadata.json must contain a JSON object.");
        }

        while (reader.Read())
        {
            var rootClosed = reader.TokenType == JsonTokenType.EndObject
                && reader.CurrentDepth == 0;
            if (rootClosed)
            {
                return spans;
            }

            var isTopLevelProperty = reader.TokenType == JsonTokenType.PropertyName
                && reader.CurrentDepth == 1;
            if (!isTopLevelProperty)
            {
                continue;
            }

            var nameStart = (int)reader.TokenStartIndex;
            var name = reader.GetString();
            var isStateField = name is not null && IsStateFieldName(name);
            if (!isStateField)
            {
                continue;
            }

            var valueEnd = ReadValueEnd(ref reader);
            spans.Add((nameStart, valueEnd));
        }

        throw new JsonException("The metadata.json root object was not closed.");
    }

    private static bool IsStateFieldName(string name)
    {
        var aliases = (string[])
        [
            "state",
            "status",
            "state_note",
            "stateNote",
            "note",
        ];
        foreach (var alias in aliases)
        {
            var isAlias = string.Equals(name, alias, StringComparison.OrdinalIgnoreCase);
            if (isAlias)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Advances the reader from a property name past its value and returns
    /// the offset just past the value's last byte.
    /// </summary>
    private static int ReadValueEnd(ref Utf8JsonReader reader)
    {
        reader.Read();
        var isContainer = reader.TokenType is JsonTokenType.StartObject
            or JsonTokenType.StartArray;
        if (!isContainer)
        {
            return (int)reader.TokenStartIndex + TokenRawLength(reader);
        }

        var containerDepth = reader.CurrentDepth;
        while (reader.Read())
        {
            var containerClosed = reader.CurrentDepth == containerDepth - 1
                && reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray;
            if (containerClosed)
            {
                return (int)reader.TokenStartIndex + 1;
            }
        }

        throw new JsonException("The metadata.json value was not terminated.");
    }

    private static int TokenRawLength(Utf8JsonReader reader)
    {
        int valueLength;
        if (reader.HasValueSequence)
        {
            valueLength = (int)reader.ValueSequence.Length;
        }
        else
        {
            valueLength = reader.ValueSpan.Length;
        }

        var isString = reader.TokenType == JsonTokenType.String;
        if (isString)
        {
            return valueLength + 2;
        }

        return valueLength;
    }
}
