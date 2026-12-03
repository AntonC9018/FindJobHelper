using System.Text.Json;
using System.Text.Json.Nodes;

namespace FindJobHelper.Configuration.Tests;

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
            ?? throw TestJsonTreePathException.MissingValue(path);
    }

    private ResolvedPropertyTarget ResolveParent(string path)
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

            if (child is not JsonObject childObject)
            {
                var segmentPath = string.Join('.', segments.Take(index + 1));
                throw TestJsonTreePathException.NotAnObject(segmentPath);
            }

            current = childObject;
        }

        return new(Parent: current, PropertyName: segments[^1]);
    }

    private readonly record struct ResolvedPropertyTarget(
        JsonObject Parent,
        string PropertyName);

    private sealed class TestJsonTreePathException : InvalidOperationException
    {
        private TestJsonTreePathException(string message, string jsonPath)
            : base(message)
        {
            JsonPath = jsonPath;
        }

        public string JsonPath { get; }

        public static TestJsonTreePathException MissingValue(string path)
        {
            var message = $"Test JSON path '{path}' does not contain a value.";
            return new TestJsonTreePathException(message: message, jsonPath: path);
        }

        public static TestJsonTreePathException NotAnObject(string path)
        {
            var message = $"Test JSON path '{path}' does not contain an object.";
            return new TestJsonTreePathException(message: message, jsonPath: path);
        }
    }
}
