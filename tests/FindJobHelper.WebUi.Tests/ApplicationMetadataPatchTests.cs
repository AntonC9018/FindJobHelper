using System.Text.Json;
using FindJobHelper.WebUi;

namespace FindJobHelper.WebUi.Tests;

public sealed class ApplicationMetadataPatchTests
{
    [Fact]
    public void ReplacesStateAndKeepsCommentsAndUnknownProperties()
    {
        var json = """
            {
                // Applied through the careers portal.
                "nr": "100",
                "title": "Developer",
                "state": "added",
                "status": "added",
                "recruiter": {
                    // Keep an eye on this one.
                    "name": "Dana",
                },
            }
            """;

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "sent", note: "emailed CV");

        using var document = JsonDocument.Parse(
            patched,
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        var state = document.RootElement.GetProperty("state").GetString();
        var status = document.RootElement.GetProperty("status").GetString();
        var stateNote = document.RootElement.GetProperty("state_note").GetString();
        Assert.Equal(expected: "sent", actual: state);
        Assert.Equal(expected: "sent", actual: status);
        Assert.Equal(expected: "emailed CV", actual: stateNote);
        Assert.Contains(expectedSubstring: "// Applied through the careers portal.", actualString: patched, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "// Keep an eye on this one.", actualString: patched, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"nr\": \"100\"", actualString: patched, StringComparison.Ordinal);
    }

    [Fact]
    public void NoteIsRemovedWhenEmpty()
    {
        var json = """{ "title": "Developer", "state": "sent", "state_note": "emailed CV" }""";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "n/a", note: null);

        Assert.DoesNotContain(expectedSubstring: "state_note", actualString: patched, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"state\": \"n/a\"", actualString: patched, StringComparison.Ordinal);
    }

    [Fact]
    public void NoteAliasIsCanonicalized()
    {
        var json = """{ "title": "Developer", "state": "added", "note": "old" }""";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "sent", note: "new note");

        Assert.DoesNotContain(expectedSubstring: "\"note\"", actualString: patched, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"state_note\": \"new note\"", actualString: patched, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentWithoutStateGetsBlockBeforeClosingBrace()
    {
        var json = """{ "title": "Developer", "company": "Company" }""";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "added", note: null);

        Assert.Equal(
            expected: "{ \"title\": \"Developer\", \"company\": \"Company\","
            + " \"state\": \"added\", \"status\": \"added\" }",
            actual: patched);
    }

    [Fact]
    public void EmptyObjectGetsStateEntries()
    {
        var patched = ApplicationMetadata.PatchStateJson(json: "{}", stateWireName: "added", note: null);

        using var document = JsonDocument.Parse(patched);
        var state = document.RootElement.GetProperty("state").GetString();
        Assert.Equal(expected: "added", actual: state);
    }

    [Fact]
    public void IndentedDocumentKeepsMultiLineLayout()
    {
        var json = "{\n  \"title\": \"Developer\",\n  \"company\": \"Company\"\n}";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "generated", note: null);

        var expected = "{\n"
            + "  \"title\": \"Developer\",\n"
            + "  \"company\": \"Company\",\n"
            + "  \"state\": \"generated\",\n"
            + "  \"status\": \"generated\"\n"
            + "}";
        Assert.Equal(expected: expected, actual: patched);
    }

    [Fact]
    public void NonAsciiContentSurvivesSplicing()
    {
        var json = """{ "title": "Developer Chișinău", "state": "added" }""";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "sent", note: null);

        Assert.Contains(expectedSubstring: "Developer Chișinău", actualString: patched, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"state\": \"sent\"", actualString: patched, StringComparison.Ordinal);
    }

    [Fact]
    public void StringValuesWithCommasAndBracesSurviveSplicing()
    {
        var json = """{ "title": "C++, C#, {json}, arrays", "state": "added" }""";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "sent", note: null);

        Assert.Contains(expectedSubstring: "C++, C#, {json}, arrays", actualString: patched, StringComparison.Ordinal);
    }

    [Fact]
    public void CommentBetweenRemovedPropertiesKeepsResultValid()
    {
        var json = """
            {
                "state": "added",
                // Comment between the two aliases.
                "status": "added",
                "title": "Developer"
            }
            """;

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "sent", note: null);

        using var document = JsonDocument.Parse(
            patched,
            new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip
            });
        var title = document.RootElement.GetProperty("title").GetString();
        var state = document.RootElement.GetProperty("state").GetString();
        Assert.Equal(expected: "Developer", actual: title);
        Assert.Equal(expected: "sent", actual: state);
    }

    [Fact]
    public void NonObjectRootThrows()
    {
        Assert.Throws<InvalidOperationException>(
            () => ApplicationMetadata.PatchStateJson(json: "[]", stateWireName: "added", note: null));
    }

    [Fact]
    public void TrailingCommaSurvivesWhenStateIsLast()
    {
        var json = """{ "title": "Developer", "state": "added", }""";

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "sent", note: null);

        using var document = JsonDocument.Parse(
            patched,
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true
            });
        var title = document.RootElement.GetProperty("title").GetString();
        var state = document.RootElement.GetProperty("state").GetString();
        Assert.Equal(expected: "Developer", actual: title);
        Assert.Equal(expected: "sent", actual: state);
    }
}
