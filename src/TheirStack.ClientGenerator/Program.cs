using System.Diagnostics;
using System.Text;
using CommandDotNet;
using NJsonSchema;
using NJsonSchema.CodeGeneration;
using NJsonSchema.CodeGeneration.CSharp;
using NSwag;
using NSwag.CodeGeneration.CSharp;
using NSwag.CodeGeneration.OperationNameGenerators;
using ScheduleLib.Parsing;

public sealed class Logic
{
    public static int Main(string[] args)
    {
        return new AppRunner<Logic>().Run(args);
    }

    [DefaultCommand]
    public async Task Generate(
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        OpenApiDocument document;
        {
            using var httpClient = new HttpClient();
            var json = await httpClient.GetStringAsync("https://api.theirstack.com/openapi.json", cancellationToken);
            document = await OpenApiDocument.FromJsonAsync(json, cancellationToken: cancellationToken);
        }
        document.BasePath = "https://api.theirstack.com";

        OpenApiSchemaPatcher.FixMisclassifiedPrimitiveSchemas(document);

        // string[] ints = [
        //     "Date posted max age in days",
        //     "in the current day. If 1, from today and yesterday",
        //     "until yesterday. If 2, until 2 days ago",
        // ];
        // string[] dates = [
        //     "on this date or datetime or after will be returned",
        //     "ISO 8601 date string (yyyy-mm-dd)",
        // ];
        // OpenApiSchemaPatcher.ReplaceTypeByDescription(
        //     document,
        //     JsonObjectType.Integer,
        //     JsonFormatStrings.Integer);
        // OpenApiSchemaPatcher.ReplaceTypeByDescription(
        //     document,
        //     JsonObjectType.String,
        //     JsonFormatStrings.Date);

        const string className = "TheirStackClient";
        var settings = new CSharpClientGeneratorSettings
        {
            ClassName = className,
            CSharpGeneratorSettings =
            {
                Namespace = "TheirStack",
                JsonLibrary = CSharpJsonLibrary.SystemTextJson,
                GenerateNullableReferenceTypes = true,
                PropertyNameGenerator = new PropertyNameGenerator(),
                EnumNameGenerator = new EnumNameGenerator(),
                TypeNameGenerator = new TypeNameGenerator(),
            },
            OperationNameGenerator = new OperationNameGenerator(),
            WrapDtoExceptions = false,
        };

        var generator = new CSharpClientGenerator(document, settings);
        var code = generator.GenerateFile();
        var fileName = Path.Combine(outputDirectory, className + ".cs");
        await File.WriteAllTextAsync(path: fileName, contents: code, cancellationToken);
    }
}

sealed class OperationNameGenerator : IOperationNameGenerator
{
    public bool SupportsMultipleClients => true;

    public string GetClientName(
        OpenApiDocument document,
        string path,
        string httpMethod,
        OpenApiOperation operation)
    {
        return "";
    }

    public string GetOperationName(
        OpenApiDocument document,
        string path,
        string httpMethod,
        OpenApiOperation operation)
    {
        var parser = new Parser(operation.OperationId);

        // ReadOnlySpan<char> action;
        // {
        //     var bparser = parser.BufferedView();
        //     if (!bparser.SkipUntilAny("_").SkippedAny)
        //     {
        //         throw new InvalidOperationException($"Name {parser} didn't parse");
        //     }
        //     action = parser.PeekSpanUntilPosition(bparser.Position);
        //     parser.MovePast(bparser.Position);
        // }

        ReadOnlySpan<char> op;
        {
            var bparser = parser.BufferedView();
            if (!bparser.SkipUntilSequence(["_v"]).SkippedAny)
            {
                throw OperationNameParseException.Unparsed(parser);
            }
            op = parser.PeekSpanUntilPosition(bparser.Position);
            parser.MoveTo(bparser.Position);
            parser.Move("_v".Length);
        }

        int version;
        {
            var result = parser.ConsumePositiveInt(length: 1);
            if (result.Status != ConsumeIntStatus.Ok)
            {
                throw OperationNameParseException.Unparsed(parser);
            }

            version = (int) result.Value;
        }

        if (!parser.ConsumeExactString("_"))
        {
            throw OperationNameParseException.Unparsed(parser);
        }


        ReadOnlySpan<char> category = "";
        // ReSharper disable once RedundantAssignment
        ReadOnlySpan<char> action = "";
        {
            const string separator = "__";
            var bparser = parser.BufferedView();
            var result = bparser.SkipUntilSequence([separator]);

            bool isMoreThanOneSegment = !result.EndOfInput;

            // more than one segment
            if (isMoreThanOneSegment)
            {
                category = parser.PeekSpanUntilPosition(bparser.Position);
                parser.MoveTo(bparser.Position);

                if (parser.SkipToStartOfLastSegment(separator).IsEmptySegment)
                {
                    throw OperationNameParseException.EmptyLastSegment(parser);
                }
            }

            bparser = parser.BufferedView();

            var lastResult = bparser.SkipToStartOfLastSegment("_");
            if (lastResult.IsEmptySegment || lastResult.IsEmpty)
            {
                throw OperationNameParseException.MissingAction(parser);
            }

            if (!isMoreThanOneSegment)
            {
                category = parser.PeekSpanUntilPosition(lastResult.PreviousSegmentEnd);
            }

            parser.MoveTo(bparser.Position);
            action = parser.PeekSpanUntilEnd();
        }
        _ = action;

        // there's more stuff, but we ignore it.
        var sb = new StringBuilder();
        // FromSnakeToPascal(action, sb);
        if (category.Length > 0)
        {
            CasingHelper.FromSnakeToPascal(category, sb);
            sb.Append('_');
        }
        CasingHelper.FromSnakeToPascal(op, sb);
        sb.Append($"_V{version}");
        _ = op;

        var ret = sb.ToString();
        Console.WriteLine($"{operation.OperationId} -> {ret}");
        return ret;
    }
}

sealed class PropertyNameGenerator : IPropertyNameGenerator
{
    private readonly CSharpPropertyNameGenerator _g = new();

    public string Generate(JsonSchemaProperty property)
    {
        var ret = _g.Generate(property);
        var sb = new StringBuilder();
        CasingHelper.FromSnakeToPascal(ret, sb);
        return sb.ToString();
    }
}

sealed class EnumNameGenerator : IEnumNameGenerator
{
    private readonly DefaultEnumNameGenerator _g = new();

    public string Generate(int index, string? name, object? value, JsonSchema schema)
    {
        var ret = _g.Generate(index, name, value, schema);
        var sb = new StringBuilder();
        CasingHelper.FromSnakeToPascal(ret, sb);
        return sb.ToString();
    }
}

sealed class TypeNameGenerator : ITypeNameGenerator
{
    private readonly DefaultTypeNameGenerator _g = new();

    public string Generate(JsonSchema schema, string? typeNameHint, IEnumerable<string> reservedTypeNames)
    {
        var ret = _g.Generate(schema, typeNameHint, reservedTypeNames);
        var sb = new StringBuilder();
        CasingHelper.FromSnakeToPascal(ret, sb);
        return sb.ToString();
    }
}

public static class OpenApiSchemaPatcher
{
    /// <summary>
    /// Replaces the type and format of properties that match a given description.
    /// </summary>
    /// <param name="document">The OpenAPI document.</param>
    /// <param name="descriptionToMatch">The exact description to search for.</param>
    /// <param name="newType">The new JSON object type to assign.</param>
    /// <param name="newFormat">Optional format (e.g., "int32", "date").</param>
    public static void ReplaceTypeByDescription(
        OpenApiDocument document,
        string descriptionToMatch,
        JsonObjectType newType,
        string? newFormat = null)
    {
        foreach (var schemaPair in document.Components.Schemas)
        {
            ReplaceInSchema(schemaName: schemaPair.Key, schemaPair.Value, descriptionToMatch: descriptionToMatch, newType, newFormat: newFormat);
        }

        // Optional: if schema definitions are in Definitions (NSwag pre-OAS3)
        foreach (var schemaPair in document.Definitions)
        {
            ReplaceInSchema(schemaName: schemaPair.Key, schemaPair.Value, descriptionToMatch: descriptionToMatch, newType, newFormat: newFormat);
        }
    }

    private static void ReplaceInSchema(
        string schemaName,
        JsonSchema schema,
        string descriptionToMatch,
        JsonObjectType newType,
        string? newFormat)
    {
        foreach (var propPair in schema.Properties)
        {
            var propName = propPair.Key;
            var prop = propPair.Value;

            if (prop.Description is not { } desc)
            {
                continue;
            }
            desc = desc.Trim();
            if (!desc.Contains(descriptionToMatch, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var formatLabel = newFormat ?? "no format";
            Console.WriteLine($"Updated type of '{propName}' in schema '{schemaName}' to {newType} ({formatLabel})");
            prop.Type = newType;
            prop.Format = newFormat;
        }
    }

    public static void FixMisclassifiedPrimitiveSchemas(OpenApiDocument doc)
    {
        var defs = doc.Components.Schemas.Concat(doc.Definitions);
        foreach (var (key, schema) in defs)
        {
            _ = key;
            if (schema.Type != JsonObjectType.Object)
            {
                continue;
            }

            foreach (var propPair in schema.Properties)
            {
                var prop = propPair.Value;

                if (prop.Description is not { } desc)
                {
                    continue;
                }
                if (desc.Length == 0)
                {
                    continue;
                }
                if (prop.Type != JsonObjectType.None)
                {
                    continue;
                }
                if (prop.ActualTypeSchema.Properties.Count != 0)
                {
                    continue;
                }
                desc = desc.Trim();

                UpdateProp(desc, prop);
            }

            foreach (var propPair in schema.Properties)
            {
                if (!propPair.Value.IsNullable(SchemaType.Swagger2))
                {
                    continue;
                }
                if (!propPair.Value.IsDeprecated)
                {
                    continue;
                }
                propPair.Value.IsNullableRaw = true;
                propPair.Value.IsRequired = false;
                propPair.Value.Default = null;
            }
        }
    }

    private static void UpdateProp(string description, JsonSchemaProperty p)
    {
        Debug.Assert(!string.IsNullOrWhiteSpace(description));

        var descriptionWords = description.Split();

        bool ContainsWordsInOrder(string words)
        {
            var searchWords = words.Split();
            for (int indexInTarget = 0; indexInTarget < descriptionWords.Length - searchWords.Length + 1; indexInTarget++)
            {
                if (IsMatch())
                {
                    return true;
                }
                continue;

                bool IsMatch()
                {
                    for (int indexInSearch = 0; indexInSearch < searchWords.Length; indexInSearch++)
                    {
                        var searchWord = searchWords[indexInSearch].AsSpan();
                        var targetWord = descriptionWords[indexInTarget + indexInSearch].AsSpan();
                        ReadOnlySpan<char> RemovePunctuationAfter(ReadOnlySpan<char> t)
                        {
                            while (true)
                            {
                                if (t.Length == 0)
                                {
                                    return t;
                                }
                                if (t[^1] is ':' or '.' or ',')
                                {
                                    t = t[.. ^1];
                                    continue;
                                }
                                return t;
                            }
                        }

                        targetWord = RemovePunctuationAfter(targetWord);
                        Debug.Assert(searchWord.Length == RemovePunctuationAfter(searchWord).Length);
                        if (!searchWord.Equals(targetWord, StringComparison.OrdinalIgnoreCase))
                        {
                            return false;
                        }
                    }
                    return true;
                }
            }
            return false;
        }

        bool ContainsAnyWords(params string[] alternatives)
        {
            foreach (var alternative in alternatives)
            {
                if (ContainsWordsInOrder(alternative))
                {
                    return true;
                }
            }

            return false;
        }

        bool ContainsDateFormat()
        {
            if (ContainsAnyWords("ISO 8601", "UTC"))
            {
                return true;
            }
            if (description.Contains(
                    "'YYYY-MM-DD'",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        bool IsDateTimeDescription(bool containsDateFormat)
        {
            if (ContainsWordsInOrder("date and time"))
            {
                return true;
            }
            if (!containsDateFormat)
            {
                return false;
            }
            if (ContainsWordsInOrder("datetime"))
            {
                return true;
            }

            return false;
        }

        bool IsDateDescription(bool containsDateFormat)
        {
            if (ContainsAnyWords("date when", "billing cycle period"))
            {
                return true;
            }
            if (!containsDateFormat)
            {
                return false;
            }
            if (ContainsWordsInOrder("date"))
            {
                return true;
            }

            return false;
        }

        bool IsBooleanDescription()
        {
            if (ContainsWordsInOrder("only return"))
            {
                return true;
            }

            string[] prefixes =
            [
                "whether",
                "Is a",
                "Is the",
                "Is this",
                "If the",
                "Indicates whether",
            ];
            foreach (var prefix in prefixes)
            {
                if (description.StartsWith(
                        prefix,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        var containsDateFormat = ContainsDateFormat();

        if (IsDateTimeDescription(containsDateFormat))
        {
            p.Type = JsonObjectType.String;
            p.Format = JsonFormatStrings.DateTime;
            return;
        }
        if (IsDateDescription(containsDateFormat))
        {
            p.Type = JsonObjectType.String;
            p.Format = JsonFormatStrings.Date;
            return;
        }

        if (description.Any(char.IsDigit))
        {
            p.Type = JsonObjectType.Integer;
            p.Format = JsonFormatStrings.Integer;
            return;
        }
        if (IsBooleanDescription())
        {
            p.Type = JsonObjectType.Boolean;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords("True", "False"))
        {
            p.Type = JsonObjectType.Boolean;
            p.Format = null;
            bool allowsNone = ContainsWordsInOrder("None");
            p.IsNullableRaw = allowsNone;
            p.IsRequired = !allowsNone;
            return;
        }
        if (ContainsWordsInOrder("URL"))
        {
            p.Type = JsonObjectType.String;
            p.Format = JsonFormatStrings.Uri;
            return;
        }
        if (ContainsAnyWords("number", "value", "amount", "frequency"))
        {
            p.Type = JsonObjectType.Number;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords("order", "country name"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords("ID", "identifying string"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsWordsInOrder("Type of the list"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords("USD", "salary"))
        {
            p.Type = JsonObjectType.Number;
            p.Format = JsonFormatStrings.Double;
            return;
        }
        if (ContainsWordsInOrder("Postal Code"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsWordsInOrder("Filter by"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsWordsInOrder("Deprecated"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords(
                "Company",
                "Country",
                "City",
                "Industry",
                "companies",
                "countries",
                "cities",
                "industries",
                "continents"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsWordsInOrder("description"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsWordsInOrder("options"))
        {
            return;
        }
        if (ContainsAnyWords("Alexa", "dataset"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords("title", "the state code"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        if (ContainsAnyWords("latitude", "longitude"))
        {
            p.Type = JsonObjectType.Number;
            p.Format = JsonFormatStrings.Double;
            return;
        }
        if (ContainsWordsInOrder("seniority level"))
        {
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }
        {
            Console.WriteLine($"Classifying as default: {description}");
            p.Type = JsonObjectType.String;
            p.Format = null;
            return;
        }

    }
}

public sealed class OperationNameParseException : InvalidOperationException
{
    private OperationNameParseException(
        string operationId,
        string remainingInput,
        string? detail = null)
        : base(FormatMessage(remainingInput: remainingInput, detail: detail))
    {
        OperationId = operationId;
        RemainingInput = remainingInput;
    }

    public string OperationId { get; }

    public string RemainingInput { get; }

    public static OperationNameParseException Unparsed(Parser parser)
    {
        return new OperationNameParseException(
            operationId: parser.Source,
            remainingInput: parser.ToString());
    }

    public static OperationNameParseException EmptyLastSegment(Parser parser)
    {
        return new OperationNameParseException(
            operationId: parser.Source,
            remainingInput: parser.ToString(),
            detail: "last segment is empty");
    }

    public static OperationNameParseException MissingAction(Parser parser)
    {
        return new OperationNameParseException(
            operationId: parser.Source,
            remainingInput: parser.ToString(),
            detail: "no action");
    }

    private static string FormatMessage(
        string remainingInput,
        string? detail)
    {
        if (detail is null)
        {
            return $"Name {remainingInput} didn't parse";
        }

        return $"Name {remainingInput} didn't parse, {detail}";
    }
}
