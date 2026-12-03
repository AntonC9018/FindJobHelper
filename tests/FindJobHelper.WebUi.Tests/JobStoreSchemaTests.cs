using FindJobHelper.WebUi;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace FindJobHelper.WebUi.Tests;

/// <summary>
/// A <c>jobs.db</c> written before a state was added keeps its old CHECK
/// constraint, so <see cref="JobStore.EnsureSchemaAsync"/> has to rebuild the
/// table instead of letting the insert fail. These tests drive that path
/// against a real sqlite file rather than a mock.
/// </summary>
public sealed class JobStoreSchemaTests : IDisposable
{
    /// <summary>The schema as it was before interview, rejection and closed.</summary>
    private const string OldSchema = """
        CREATE TABLE applications (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            folder TEXT NOT NULL UNIQUE,
            nr TEXT NULL,
            title TEXT NOT NULL DEFAULT '',
            company TEXT NOT NULL DEFAULT '',
            company_url TEXT NULL,
            job_url TEXT NULL,
            state TEXT NOT NULL DEFAULT 'added'
                CHECK (state IN ('added', 'generated', 'sent', 'followed-up', 'n/a', 'other')),
            state_note TEXT NULL,
            created_at TEXT NOT NULL,
            recruiter_id INTEGER NULL REFERENCES recruiters (id) ON DELETE SET NULL
        );
        CREATE TABLE recruiters (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL DEFAULT '',
            title TEXT NULL,
            profile_url TEXT NULL,
            location TEXT NULL,
            notes TEXT NULL
        );
        CREATE TABLE application_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES applications (id) ON DELETE CASCADE,
            type TEXT NOT NULL
                CHECK (type IN ('added', 'generated', 'sent', 'followed-up', 'state_changed', 'note', 'recruiter_updated')),
            occurred_at TEXT NOT NULL,
            note TEXT NULL,
            payload TEXT NULL
        );
        CREATE INDEX idx_application_events_application
            ON application_events (application_id, id);
        """;

    /// <summary>The schema at version 2, before source_url and requisition_id.</summary>
    private const string SchemaVersion2 = """
        PRAGMA user_version = 2;
        CREATE TABLE applications (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            folder TEXT NOT NULL UNIQUE,
            nr TEXT NULL,
            title TEXT NOT NULL DEFAULT '',
            company TEXT NOT NULL DEFAULT '',
            company_url TEXT NULL,
            job_url TEXT NULL,
            state TEXT NOT NULL DEFAULT 'added'
                CHECK (state IN ('added', 'generated', 'sent', 'followed-up', 'interview', 'rejection', 'closed', 'n/a', 'other')),
            state_note TEXT NULL,
            created_at TEXT NOT NULL,
            recruiter_id INTEGER NULL REFERENCES recruiters (id) ON DELETE SET NULL
        );
        CREATE TABLE recruiters (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL DEFAULT '',
            title TEXT NULL,
            profile_url TEXT NULL,
            location TEXT NULL,
            notes TEXT NULL
        );
        CREATE TABLE application_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES applications (id) ON DELETE CASCADE,
            type TEXT NOT NULL
                CHECK (type IN ('added', 'generated', 'sent', 'followed-up', 'interview', 'rejection', 'closed', 'state_changed', 'note', 'recruiter_updated')),
            occurred_at TEXT NOT NULL,
            note TEXT NULL,
            payload TEXT NULL
        );
        CREATE INDEX idx_application_events_application
            ON application_events (application_id, id);
        """;

    private readonly string _databasePath;

    public JobStoreSchemaTests()
    {
        var tempRoot = Path.GetTempPath();
        var runId = Guid.NewGuid().ToString("N");
        _databasePath = Path.Combine(tempRoot, $"webui-schema-{runId}.db");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_databasePath);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task EnsureSchemaAsync_ForAFreshStore_CreatesTheTables()
    {
        using var store = CreateStore();

        await store.EnsureSchemaAsync(CancellationToken.None);

        var stored = await FindApplicationByFolderAsync("42_engineer_example");
        Assert.Null(stored);
        Assert.Equal(expected: 0, actual: await CountAsync("applications"));
        Assert.Equal(expected: 0, actual: await CountAsync("application_events"));
    }

    [Fact]
    public async Task EnsureSchemaAsync_ForAnOlderStore_RebuildsTheTablesAndKeepsEveryRow()
    {
        await SeedOlderStoreAsync();
        using var store = CreateStore();

        await store.EnsureSchemaAsync(CancellationToken.None);

        var sent = await FindApplicationByFolderAsync("42_engineer_example");
        Assert.NotNull(sent);
        Assert.Equal(expected: "sent", actual: sent.State);
        Assert.Equal(expected: 7, actual: sent.RecruiterId);

        var closed = await FindApplicationByFolderAsync("43_closed_example");
        Assert.NotNull(closed);
        Assert.Equal(expected: "n/a", actual: closed.State);
        Assert.Equal(expected: "closed", actual: closed.StateNote);
        Assert.Equal(expected: 2, actual: await CountAsync("applications"));
        Assert.Equal(expected: 4, actual: await CountAsync("application_events"));
    }

    [Theory]
    [InlineData("interview")]
    [InlineData("rejection")]
    [InlineData("closed")]
    public async Task EnsureSchemaAsync_ForAnOlderStore_AcceptsEveryStateAddedLater(string state)
    {
        await SeedOlderStoreAsync();
        using var store = CreateStore();
        await store.EnsureSchemaAsync(CancellationToken.None);

        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE applications SET state = $state WHERE folder = $folder;";
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$folder", "42_engineer_example");

        var updated = await command.ExecuteNonQueryAsync(CancellationToken.None);

        Assert.Equal(expected: 1, actual: updated);
    }

    [Theory]
    [InlineData("interview")]
    [InlineData("rejection")]
    [InlineData("closed")]
    public async Task EnsureSchemaAsync_ForAnOlderStore_AcceptsEveryEventTypeAddedLater(string type)
    {
        await SeedOlderStoreAsync();
        using var store = CreateStore();
        await store.EnsureSchemaAsync(CancellationToken.None);

        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO application_events (application_id, type, occurred_at)
            VALUES (1, $type, '2026-09-30T00:00:00Z');
            """;
        command.Parameters.AddWithValue("$type", type);

        var inserted = await command.ExecuteNonQueryAsync(CancellationToken.None);

        Assert.Equal(expected: 1, actual: inserted);
    }

    [Fact]
    public async Task EnsureSchemaAsync_RunTwice_LeavesTheRowsAlone()
    {
        await SeedOlderStoreAsync();
        using var store = CreateStore();
        await store.EnsureSchemaAsync(CancellationToken.None);
        await store.EnsureSchemaAsync(CancellationToken.None);

        Assert.Equal(expected: 2, actual: await CountAsync("applications"));
        Assert.Equal(expected: 4, actual: await CountAsync("application_events"));
    }

    [Fact]
    public async Task EnsureSchemaAsync_ForASchemaVersion2Store_MigratesWithoutLosingRows()
    {
        await SeedSchemaVersion2StoreAsync();
        using var store = CreateStore();

        await store.EnsureSchemaAsync(CancellationToken.None);

        var first = await store.FindApplicationByFolderAsync("42_engineer_example", CancellationToken.None);
        Assert.NotNull(first);
        Assert.Equal(expected: 10, actual: first.Id);
        Assert.Equal(expected: "https://example.com", actual: first.CompanyUrl);
        Assert.Equal(expected: "https://example.com/jobs/42", actual: first.JobUrl);
        Assert.Null(first.SourceUrl);
        Assert.Null(first.RequisitionId);
        Assert.Equal(expected: "interview", actual: first.State);
        Assert.Equal(expected: 7, actual: first.RecruiterId);

        var second = await store.FindApplicationByFolderAsync("43_closed_example", CancellationToken.None);
        Assert.NotNull(second);
        Assert.Equal(expected: 20, actual: second.Id);
        Assert.Equal(expected: "closed", actual: second.State);
        Assert.Null(second.SourceUrl);
        Assert.Null(second.RequisitionId);

        Assert.Equal(expected: 2, actual: await CountAsync("applications"));
        Assert.Equal(expected: 3, actual: await CountAsync("application_events"));
        Assert.Equal(expected: 3, actual: await ReadUserVersionAsync());
    }

    private JobStore CreateStore()
    {
        var options = new WebUiOptions
        {
            JobsDbPath = _databasePath
        };
        return new JobStore(options, NullLogger<JobStore>.Instance);
    }

    private async Task SeedOlderStoreAsync()
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = OldSchema + """
            INSERT INTO recruiters (id, name, profile_url) VALUES (7, 'Jane Doe', 'https://linkedin.com/in/jane');
            INSERT INTO applications (id, folder, nr, title, company, state, state_note, created_at, recruiter_id)
                VALUES
                    (1, '42_engineer_example', '42', 'Engineer', 'Example', 'sent', NULL, '2026-09-01T10:00:00Z', 7),
                    (2, '43_closed_example', '43', 'Closed', 'Example', 'n/a', 'closed', '2026-09-02T10:00:00Z', 7);
            INSERT INTO application_events (application_id, type, occurred_at)
                VALUES
                    (1, 'added', '2026-09-01T10:00:00Z'),
                    (1, 'sent', '2026-09-01T11:00:00Z'),
                    (2, 'added', '2026-09-02T10:00:00Z'),
                    (2, 'state_changed', '2026-09-02T11:00:00Z');
            """;
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private async Task SeedSchemaVersion2StoreAsync()
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = SchemaVersion2 + """
            INSERT INTO recruiters (id, name, profile_url) VALUES (7, 'Jane Doe', 'https://linkedin.com/in/jane');
            INSERT INTO applications (id, folder, nr, title, company, company_url, job_url, state, state_note, created_at, recruiter_id)
                VALUES
                    (10, '42_engineer_example', '42', 'Engineer', 'Example', 'https://example.com', 'https://example.com/jobs/42', 'interview', NULL, '2026-09-01T10:00:00Z', 7),
                    (20, '43_closed_example', '43', 'Closed', 'Example', NULL, NULL, 'closed', 'filled', '2026-09-02T10:00:00Z', 7);
            INSERT INTO application_events (application_id, type, occurred_at)
                VALUES
                    (10, 'added', '2026-09-01T10:00:00Z'),
                    (10, 'interview', '2026-09-01T11:00:00Z'),
                    (20, 'added', '2026-09-02T10:00:00Z');
            """;
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        return connection;
    }

    private async Task<StoredApplication?> FindApplicationByFolderAsync(string folder)
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, folder, nr, title, company, company_url, job_url, source_url, requisition_id, state, state_note, created_at, recruiter_id
            FROM applications WHERE folder = $folder;
            """;
        command.Parameters.AddWithValue("$folder", folder);
        using var reader = await command.ExecuteReaderAsync(CancellationToken.None);
        var hasRow = await reader.ReadAsync(CancellationToken.None);
        if (!hasRow)
        {
            return null;
        }

        var id = reader.GetInt64(0);
        var storedFolder = reader.GetString(1);
        var nr = reader.IsDBNull(2) ? null : reader.GetString(2);
        var title = reader.GetString(3);
        var company = reader.GetString(4);
        var companyUrl = reader.IsDBNull(5) ? null : reader.GetString(5);
        var jobUrl = reader.IsDBNull(6) ? null : reader.GetString(6);
        var sourceUrl = reader.IsDBNull(7) ? null : reader.GetString(7);
        var requisitionId = reader.IsDBNull(8) ? null : reader.GetString(8);
        var state = reader.GetString(9);
        var stateNote = reader.IsDBNull(10) ? null : reader.GetString(10);
        var createdAt = reader.GetString(11);
        long? recruiterId = reader.IsDBNull(12) ? null : reader.GetInt64(12);
        return new StoredApplication(
            Id: id,
            Folder: storedFolder,
            Nr: nr,
            Title: title,
            Company: company,
            CompanyUrl: companyUrl,
            JobUrl: jobUrl,
            SourceUrl: sourceUrl,
            RequisitionId: requisitionId,
            State: state,
            StateNote: stateNote,
            CreatedAt: createdAt,
            RecruiterId: recruiterId);
    }

    private async Task<long> ReadUserVersionAsync()
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var result = await command.ExecuteScalarAsync(CancellationToken.None);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<long> CountAsync(string table)
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        var result = await command.ExecuteScalarAsync(CancellationToken.None);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }
}