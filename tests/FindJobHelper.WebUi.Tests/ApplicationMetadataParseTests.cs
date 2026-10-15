using FindJobHelper.WebUi;

namespace FindJobHelper.WebUi.Tests;

public sealed class ApplicationMetadataParseTests
{
    [Fact]
    public void ParsesDocumentWithCommentsAndTrailingCommas()
    {
        var json = """
            {
                // Agent-written note about the application.
                "nr": "100",
                "title": "Developer",
                "company": "Company",
                "state": "added",
                "state_note": "applied today",
            }
            """;

        var parsed = ApplicationMetadata.TryParse(
            json,
            out var metadata,
            out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Equal("added", metadata!.State);
        Assert.Equal("applied today", metadata.StateNote);
    }

    [Fact]
    public void MalformedJsonIsRejected()
    {
        var parsed = ApplicationMetadata.TryParse(
            """{ "title": }""",
            out _,
            out var error);

        Assert.False(parsed);
        Assert.Contains("Invalid JSON", error, StringComparison.Ordinal);
    }
}
