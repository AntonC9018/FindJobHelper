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

        var patched = ApplicationMetadata.PatchStateJson(json, "sent", "emailed CV");

        var document = JsonDocument.Parse(
            patched,
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        Assert.Equal("sent", document.RootElement.GetProperty("state").GetString());
        Assert.Equal("sent", document.RootElement.GetProperty("status").GetString());
        Assert.Equal("emailed CV", document.RootElement.GetProperty("state_note").GetString());
        Assert.Contains("// Applied through the careers portal.", patched, StringComparison.Ordinal);
        Assert.Contains("// Keep an eye on this one.", patched, StringComparison.Ordinal);
        Assert.Contains("\"nr\": \"100\"", patched, StringComparison.Ordinal);
    }

    [Fact]
    public void NoteIsRemovedWhenEmpty()
    {
        var json = """{ "title": "Developer", "state": "sent", "state_note": "emailed CV" }""";

        var patched = ApplicationMetadata.PatchStateJson(json, "n/a", null);

        Assert.DoesNotContain("state_note", patched, StringComparison.Ordinal);
        Assert.Contains("\"state\": \"n/a\"", patched, StringComparison.Ordinal);
    }

    [Fact]
    public void NoteAliasIsCanonicalized()
    {
        var json = """{ "title": "Developer", "state": "added", "note": "old" }""";

        var patched = ApplicationMetadata.PatchStateJson(json, "sent", "new note");

        Assert.DoesNotContain("\"note\"", patched, StringComparison.Ordinal);
        Assert.Contains("\"state_note\": \"new note\"", patched, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentWithoutStateGetsBlockBeforeClosingBrace()
    {
        var json = """{ "title": "Developer", "company": "Company" }""";

        var patched = ApplicationMetadata.PatchStateJson(json, "added", null);

        Assert.Equal(
            "{ \"title\": \"Developer\", \"company\": \"Company\","
            + " \"state\": \"added\", \"status\": \"added\" }",
            patched);
    }

    [Fact]
    public void EmptyObjectGetsStateEntries()
    {
        var patched = ApplicationMetadata.PatchStateJson("{}", "added", null);

        var document = JsonDocument.Parse(patched);
        Assert.Equal("added", document.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public void IndentedDocumentKeepsMultiLineLayout()
    {
        var json = "{\n  \"title\": \"Developer\",\n  \"company\": \"Company\"\n}";

        var patched = ApplicationMetadata.PatchStateJson(json, "generated", null);

        var expected = "{\n"
            + "  \"title\": \"Developer\",\n"
            + "  \"company\": \"Company\",\n"
            + "  \"state\": \"generated\",\n"
            + "  \"status\": \"generated\"\n"
            + "}";
        Assert.Equal(expected, patched);
    }

    [Fact]
    public void NonAsciiContentSurvivesSplicing()
    {
        var json = """{ "title": "Developer Chișinău", "state": "added" }""";

        var patched = ApplicationMetadata.PatchStateJson(json, "sent", null);

        Assert.Contains("Developer Chișinău", patched, StringComparison.Ordinal);
        Assert.Contains("\"state\": \"sent\"", patched, StringComparison.Ordinal);
    }

    [Fact]
    public void StringValuesWithCommasAndBracesSurviveSplicing()
    {
        var json = """{ "title": "C++, C#, {json}, arrays", "state": "added" }""";

        var patched = ApplicationMetadata.PatchStateJson(json, "sent", null);

        Assert.Contains("C++, C#, {json}, arrays", patched, StringComparison.Ordinal);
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

        var patched = ApplicationMetadata.PatchStateJson(json, "sent", null);

        var document = JsonDocument.Parse(
            patched,
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        Assert.Equal("Developer", document.RootElement.GetProperty("title").GetString());
        Assert.Equal("sent", document.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public void NonObjectRootThrows()
    {
        Assert.Throws<InvalidOperationException>(
            () => ApplicationMetadata.PatchStateJson("[]", "added", null));
    }

    [Fact]
    public void TrailingCommaSurvivesWhenStateIsLast()
    {
        var json = """{ "title": "Developer", "state": "added", }""";

        var patched = ApplicationMetadata.PatchStateJson(json, "sent", null);

        var document = JsonDocument.Parse(
            patched,
            new JsonDocumentOptions { AllowTrailingCommas = true });
        Assert.Equal("Developer", document.RootElement.GetProperty("title").GetString());
        Assert.Equal("sent", document.RootElement.GetProperty("state").GetString());
    }

    private static string Normalize(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
    }
}
