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
            json: json,
            out var metadata,
            error: out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Equal(expected: "added", actual: metadata!.State);
        Assert.Equal(expected: "applied today", actual: metadata.StateNote);
    }

    [Fact]
    public void MalformedJsonIsRejected()
    {
        var parsed = ApplicationMetadata.TryParse(
            json: """{ "title": }""",
            out _,
            error: out var error);

        Assert.False(parsed);
        Assert.Contains(expectedSubstring: "Invalid JSON", actualString: error, StringComparison.Ordinal);
    }

    [Fact]
    public void ParsesSnakeCaseSourceUrlAndRequisitionId()
    {
        const string json = """
            {
                "title": "Developer",
                "company": "Company",
                "job_url": "https://example.com/jobs/123",
                "source_url": "https://linkedin.com/jobs/view/123",
                "requisition_id": "REQ-123",
                "state": "added"
            }
            """;

        var parsed = ApplicationMetadata.TryParse(
            json: json,
            out var metadata,
            error: out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Equal(expected: "https://linkedin.com/jobs/view/123", actual: metadata.SourceUrl);
        Assert.Equal(expected: "REQ-123", actual: metadata.RequisitionId);
    }

    [Fact]
    public void ParsesCamelCaseSourceUrlAndRequisitionIdAliases()
    {
        const string json = """
            {
                "title": "Developer",
                "company": "Company",
                "sourceUrl": "https://news.ycombinator.com/item?id=1",
                "requisitionId": "JR-456",
                "state": "added"
            }
            """;

        var parsed = ApplicationMetadata.TryParse(
            json: json,
            out var metadata,
            error: out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Equal(expected: "https://news.ycombinator.com/item?id=1", actual: metadata.SourceUrl);
        Assert.Equal(expected: "JR-456", actual: metadata.RequisitionId);
    }

    [Fact]
    public void BlankOrOmittedSourceUrlAndRequisitionIdNormalizeToNull()
    {
        const string json = """
            {
                "title": "Developer",
                "company": "Company",
                "source_url": "   ",
                "state": "added"
            }
            """;

        var parsed = ApplicationMetadata.TryParse(
            json: json,
            out var metadata,
            error: out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Null(metadata.SourceUrl);
        Assert.Null(metadata.RequisitionId);
    }
}
