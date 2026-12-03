using FindJobHelper.WebUi;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace FindJobHelper.WebUi.Tests;

public sealed class ApplicationCatalogTests : IDisposable
{
    private readonly string _workspaceRoot;
    private readonly string _databasePath;

    public ApplicationCatalogTests()
    {
        var tempRoot = Path.GetTempPath();
        var runId = Guid.NewGuid().ToString("N");
        _workspaceRoot = Path.Combine(tempRoot, $"webui-catalog-{runId}");
        _databasePath = Path.Combine(_workspaceRoot, "data", "jobs.db");
        Directory.CreateDirectory(Path.Combine(_workspaceRoot, "data"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_workspaceRoot))
        {
            Directory.Delete(path: _workspaceRoot, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void ApplicationFileSet_PrefersNonDebugPdfWithoutHardcodedNames()
    {
        var files = new ApplicationFileSet(
            ["CandidateCv-debug.pdf", "CandidateCv.pdf", "config.json"]);

        Assert.Equal(expected: "CandidateCv.pdf", actual: files.Pdf);
        Assert.Equal(expected: "config.json", actual: files.Config);
    }

    [Fact]
    public async Task FindByKeyAsync_ReturnsRecruiterAndFollowedUpSiblings()
    {
        WriteMetadata(
            folder: "10_first_role",
            json: """
                {
                  "nr": "10",
                  "title": "First Role",
                  "company": "Alpha",
                  "state": "followed-up",
                  "recruiter": {
                    "name": "Morgan Lee",
                    "profile_url": "https://linkedin.com/in/morgan"
                  }
                }
                """);
        WriteMetadata(
            folder: "11_second_role",
            json: """
                {
                  "nr": "11",
                  "title": "Second Role",
                  "company": "Beta",
                  "state": "added",
                  "recruiter": {
                    "name": "Morgan Lee",
                    "profile_url": "https://linkedin.com/in/morgan"
                  }
                }
                """);

        using var store = CreateStore();
        var ingestion = new ApplicationIngestion(store, NullLogger<ApplicationIngestion>.Instance);
        var catalog = new ApplicationCatalog(store);
        await ingestion.RefreshAsync(CancellationToken.None);

        var second = await catalog.FindByKeyAsync("11", CancellationToken.None);

        Assert.NotNull(second);
        Assert.NotNull(second.Recruiter);
        Assert.Equal(expected: "Morgan Lee", actual: second.Recruiter.Name);
        var sibling = Assert.Single(second.AlreadyTexted);
        Assert.Equal(expected: "10_first_role", actual: sibling.ApplicationKey);
        Assert.Equal(expected: "First Role", actual: sibling.Title);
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
        File.WriteAllText(path: metadataPath, contents: json);
    }
}
