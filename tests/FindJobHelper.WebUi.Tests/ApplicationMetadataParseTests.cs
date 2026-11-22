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
            json,
            out var metadata,
            out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Equal("https://linkedin.com/jobs/view/123", metadata.SourceUrl);
        Assert.Equal("REQ-123", metadata.RequisitionId);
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
            json,
            out var metadata,
            out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Equal("https://news.ycombinator.com/item?id=1", metadata.SourceUrl);
        Assert.Equal("JR-456", metadata.RequisitionId);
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
            json,
            out var metadata,
            out var error);

        Assert.True(parsed, error);
        Assert.NotNull(metadata);
        Assert.Null(metadata.SourceUrl);
        Assert.Null(metadata.RequisitionId);
    }
}
