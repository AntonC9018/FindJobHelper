using System.Text.Json;
using FindJobHelper.WebUi;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace FindJobHelper.WebUi.Tests;

public sealed class ApplicationIngestionTests : IDisposable
{
    private readonly string _workspaceRoot;
    private readonly string _databasePath;

    public ApplicationIngestionTests()
    {
        _workspaceRoot = Path.Combine(
            Path.GetTempPath(),
            $"webui-ingestion-{Guid.NewGuid():N}");
        _databasePath = Path.Combine(_workspaceRoot, "data", "jobs.db");
        Directory.CreateDirectory(Path.Combine(_workspaceRoot, "data"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_workspaceRoot))
        {
            Directory.Delete(_workspaceRoot, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task RefreshAsync_StoresAndReturnsSourceUrlAndRequisitionId()
    {
        WriteMetadata(
            folder: "42_senior_dotnet_example",
            json: """
                {
                  "nr": "42",
                  "title": "Senior .NET Developer",
                  "company": "Example SRL",
                  "company_url": "https://example.com",
                  "job_url": "https://example.com/jobs/123",
                  "source_url": "https://www.linkedin.com/jobs/view/123",
                  "requisition_id": "REQ-42",
                  "state": "generated"
                }
                """);

        using var store = CreateStore();
        var ingestion = new ApplicationIngestion(store, NullLogger<ApplicationIngestion>.Instance);
        var catalog = new ApplicationCatalog(store);

        var report = await ingestion.RefreshAsync(CancellationToken.None);

        Assert.Equal(1, report.Added);
        Assert.Empty(report.Errors);

        var stored = await store.FindApplicationByFolderAsync(
            "42_senior_dotnet_example",
            CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal("https://www.linkedin.com/jobs/view/123", stored.SourceUrl);
        Assert.Equal("REQ-42", stored.RequisitionId);

        var summaries = await catalog.GetApplicationsAsync(CancellationToken.None);
        var summary = Assert.Single(summaries);
        Assert.Equal("https://www.linkedin.com/jobs/view/123", summary.SourceUrl);
        Assert.Equal("REQ-42", summary.RequisitionId);

        var json = JsonSerializer.Serialize(summary, JsonSerializerOptions.Web);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(
            "https://www.linkedin.com/jobs/view/123",
            document.RootElement.GetProperty("sourceUrl").GetString());
        Assert.Equal(
            "REQ-42",
            document.RootElement.GetProperty("requisitionId").GetString());
    }

    [Fact]
    public async Task RefreshAsync_UpdatesChangedSourceUrlAndRequisitionIdWithoutAddingEvents()
    {
        WriteMetadata(
            folder: "42_senior_dotnet_example",
            json: """
                {
                  "nr": "42",
                  "title": "Senior .NET Developer",
                  "company": "Example SRL",
                  "source_url": "https://www.linkedin.com/jobs/view/123",
                  "requisition_id": "REQ-1",
                  "state": "added"
                }
                """);

        using var store = CreateStore();
        var ingestion = new ApplicationIngestion(store, NullLogger<ApplicationIngestion>.Instance);
        var catalog = new ApplicationCatalog(store);

        var firstReport = await ingestion.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, firstReport.Added);
        Assert.Equal(1, firstReport.EventsAppended);

        WriteMetadata(
            folder: "42_senior_dotnet_example",
            json: """
                {
                  "nr": "42",
                  "title": "Senior .NET Developer",
                  "company": "Example SRL",
                  "source_url": "https://boards.greenhouse.io/example/jobs/999",
                  "requisition_id": "REQ-2",
                  "state": "added"
                }
                """);

        var secondReport = await ingestion.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, secondReport.Updated);
        Assert.Equal(0, secondReport.EventsAppended);

        var summary = await catalog.FindByKeyAsync("42", CancellationToken.None);
        Assert.NotNull(summary);
        Assert.Equal("https://boards.greenhouse.io/example/jobs/999", summary.SourceUrl);
        Assert.Equal("REQ-2", summary.RequisitionId);
        Assert.Single(summary.Events);
    }

    private JobStore CreateStore()
    {
        var options = new WebUiOptions
        {
            WorkspaceRoot = _workspaceRoot,
            JobsDbPath = _databasePath,
        };
        return new JobStore(options, NullLogger<JobStore>.Instance);
    }

    private void WriteMetadata(string folder, string json)
    {
        var folderPath = Path.Combine(_workspaceRoot, "data", folder);
        Directory.CreateDirectory(folderPath);
        var metadataPath = Path.Combine(folderPath, "metadata.json");
        File.WriteAllText(metadataPath, json);
    }
}
