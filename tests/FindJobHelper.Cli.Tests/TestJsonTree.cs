using System.Text.Json;
using System.Text.Json.Nodes;

namespace MainCli.Tests;

internal sealed class TestJsonTree
{
    private readonly JsonObject _root;

    private TestJsonTree(JsonObject root)
    {
        _root = root;
    }

    public static TestJsonTree Parse(string json)
    {
        var root = ParseNode(json)?.AsObject()
            ?? throw new InvalidOperationException(
                "The test JSON must contain an object at its root.");
        return new(root);
    }

    public TestJsonTree Set(string path, JsonNode? value)
    {
        var target = ResolveParent(path);
        target.Parent[target.PropertyName] = value;
        return this;
    }

    public TestJsonTree SetJson(string path, string json)
    {
        return Set(path, ParseNode(json));
    }

    public TestJsonTree Remove(string path)
    {
        var target = ResolveParent(path);
        target.Parent.Remove(target.PropertyName);
        return this;
    }

    public JsonArray Array(string path) => Node(path).AsArray();

    public string ToJsonString() => _root.ToJsonString();

    private static JsonNode? ParseNode(string json)
    {
        return JsonNode.Parse(
            json,
            documentOptions: new()
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
    }

    private JsonNode Node(string path)
    {
        var target = ResolveParent(path);
        return target.Parent[target.PropertyName]
            ?? throw TestJsonPathException.MissingValue(path);
    }

    private JsonPropertyTarget ResolveParent(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var segments = path.Split('.');
        var current = _root;
        for (var index = 0; index < segments.Length - 1; index++)
        {
            var segment = segments[index];
            if (!current.TryGetPropertyValue(segment, out var child))
            {
                var created = new JsonObject();
                current[segment] = created;
                current = created;
                continue;
            }
            if (child is null)
            {
                var created = new JsonObject();
                current[segment] = created;
                current = created;
                continue;
            }

            if (child is not JsonObject objectChild)
            {
                var resolvedPath = string.Join('.', segments.Take(index + 1));
                throw TestJsonPathException.ExpectedObject(resolvedPath);
            }

            current = objectChild;
        }

        return new(current, segments[^1]);
    }

    private readonly record struct JsonPropertyTarget(
        JsonObject Parent,
        string PropertyName);

    private sealed class TestJsonPathException : InvalidOperationException
    {
        private TestJsonPathException(string jsonPath, string message)
            : base(message)
        {
            JsonPath = jsonPath;
        }

        public string JsonPath { get; }

        public static TestJsonPathException MissingValue(string jsonPath)
        {
            var message = $"Test JSON path '{jsonPath}' does not contain a value.";
            return new(jsonPath: jsonPath, message: message);
        }

        public static TestJsonPathException ExpectedObject(string jsonPath)
        {
            var message = $"Test JSON path '{jsonPath}' does not contain an object.";
            return new(jsonPath: jsonPath, message: message);
        }
    }
}
