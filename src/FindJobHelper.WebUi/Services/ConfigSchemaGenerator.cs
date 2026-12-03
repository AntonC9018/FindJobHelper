using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using FindJobHelper.Configuration;
using FindJobHelper.Configuration.Json;

namespace FindJobHelper.WebUi;

/// <summary>
/// Generates and caches the JSON Schema for <c>config.json</c> in-process from
/// <see cref="JsonCvSelectionConfiguration"/> using the loader's serializer options.
/// </summary>
internal static class ConfigSchemaGenerator
{
    private static readonly Lazy<string> CachedSchemaJson = new(GenerateSchemaJson);

    public static string GetSchemaJson()
    {
        return CachedSchemaJson.Value;
    }

    private static string GenerateSchemaJson()
    {
        var options = CvSelectionConfigurationLoader.CreateSerializerOptions();
        options.TypeInfoResolver = new DefaultJsonTypeInfoResolver();
        var typeInfo = options.GetTypeInfo(typeof(JsonCvSelectionConfiguration));
        var exporterOptions = new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = Transform,
        };
        var schema = JsonSchemaExporter.GetJsonSchemaAsNode(typeInfo, exporterOptions);
        return schema.ToJsonString();
    }

    private static JsonNode Transform(JsonSchemaExporterContext context, JsonNode schema)
    {
        if (context.PropertyInfo?.PropertyType == typeof(SectionOrderCollection))
        {
            return BuildSectionOrderSchema();
        }

        if (schema is not JsonObject obj)
        {
            return schema;
        }

        var declaringTypeName = context.PropertyInfo?.DeclaringType?.Name;
        var jsonName = context.PropertyInfo?.Name;
        if (IsRootSelectionType(context))
        {
            obj["title"] = "CV selection configuration (config.json)";
            obj["description"] =
                "Generated from FindJobHelper.Configuration.Json JsonCvSelectionConfiguration. The loader allows // comments and trailing commas; camelCase property names are required (case-sensitive); unknown properties are rejected (UnmappedMemberHandling.Disallow).";
        }

        if (obj.ContainsKey("properties"))
        {
            obj["additionalProperties"] = false;
        }

        ApplyConstraints(obj, declaringTypeName: declaringTypeName, jsonName: jsonName);
        return obj;
    }

    private static bool IsRootSelectionType(JsonSchemaExporterContext context)
    {
        if (context.PropertyInfo is not null)
        {
            return false;
        }

        var typeFullName = context.TypeInfo?.Type?.FullName;
        var expectedFullName = typeof(JsonCvSelectionConfiguration).FullName;
        if (string.Equals(a: typeFullName, b: expectedFullName, comparisonType: StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static void ApplyConstraints(
        JsonObject obj,
        string? declaringTypeName,
        string? jsonName)
    {
        switch (declaringTypeName, jsonName)
        {
            case (nameof(JsonCvSelectionConfiguration), "limitToOnePage"):
                obj["default"] = true;
                break;
            case (nameof(JsonCvSelectionConfiguration), "pageCount"):
                obj["minimum"] = 1;
                break;
            case (nameof(JsonCvSelectionConfiguration), "requiredTags"):
            case (nameof(JsonCvSelectionConfiguration), "skills"):
            case (nameof(JsonCvSelectionConfiguration), "technologies"):
                obj["minItems"] = 1;
                break;
            case (nameof(RequiredTagConfiguration), "name"):
                obj["minLength"] = 1;
                break;
            case (nameof(RequiredTagConfiguration), "weight"):
                obj["exclusiveMinimum"] = 0;
                break;
            case (nameof(MmrConfiguration), "relevanceWeight"):
                obj["minimum"] = 0;
                obj["maximum"] = 1;
                break;
            case (nameof(MmrConfiguration), "saturationQuota"):
                obj["minimum"] = 1;
                break;
            case (nameof(MmrConfiguration), "saturationPenalty"):
                obj["minimum"] = 0;
                break;
            case (nameof(SelectionOptionsConfiguration), "minItemBudget"):
            case (nameof(SelectionOptionsConfiguration), "itemBudget"):
            case (nameof(SelectionOptionsConfiguration), "scoreLowerBound"):
            case (nameof(SelectionOptionsConfiguration), "recencyBoost"):
            case (nameof(SelectionOptionsConfiguration), "directMatchBoost"):
                obj["minimum"] = 0;
                break;
            default:
                break;
        }
    }

    private static JsonNode BuildSectionOrderSchema()
    {
        var sectionNames = Enum.GetNames<Section>();
        var legacyItems = BuildSectionEnum(sectionNames);
        var legacy = new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["items"] = legacyItems,
            ["description"] = "Legacy form: case-sensitive section names.",
        };
        var explicitForm = new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["items"] = BuildLayoutBlock(sectionNames),
            ["description"] =
                "Explicit page-layout form; pages must cover page 1..N contiguously (not expressible in JSON Schema).",
        };
        return new JsonObject
        {
            ["anyOf"] = new JsonArray(legacy, explicitForm),
            ["description"] =
                "Either section-name strings or page-layout objects; mixing forms is rejected by the loader.",
        };
    }

    private static JsonObject BuildSectionEnum(string[] sectionNames)
    {
        var names = sectionNames
            .Select(static name => (JsonNode) name)
            .ToArray();
        return new JsonObject
        {
            ["enum"] = new JsonArray(names),
        };
    }

    private static JsonObject BuildLayoutBlock(string[] sectionNames)
    {
        var pageSchema = new JsonObject
        {
            ["type"] = "integer",
            ["minimum"] = 1,
        };
        var pagesSchema = new JsonObject
        {
            ["type"] = "string",
            ["pattern"] = "^[0-9]+-[0-9]+$",
        };
        var sectionsSchema = new JsonObject
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["items"] = BuildSectionEnum(sectionNames),
        };
        var requirePage = new JsonObject
        {
            ["required"] = new JsonArray("page"),
        };
        var requirePages = new JsonObject
        {
            ["required"] = new JsonArray("pages"),
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("sections"),
            ["properties"] = new JsonObject
            {
                ["page"] = pageSchema,
                ["pages"] = pagesSchema,
                ["sections"] = sectionsSchema,
            },
            ["oneOf"] = new JsonArray(requirePage, requirePages),
        };
    }
}
