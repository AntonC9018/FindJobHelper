using System.Globalization;
using Microsoft.Data.Sqlite;

namespace FindJobHelper.WebUi;

/// <summary>
/// Owns SQLite schema creation and table-rebuild migrations for <c>jobs.db</c>.
/// </summary>
internal static class JobStoreSchema
{
    public const int CurrentVersion = 3;

    private const string ApplicationsTable = "applications";
    private const string EventsTable = "application_events";

    private const string CreateSchemaSql = """
        CREATE TABLE IF NOT EXISTS applications (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            folder TEXT NOT NULL UNIQUE,
            nr TEXT NULL,
            title TEXT NOT NULL DEFAULT '',
            company TEXT NOT NULL DEFAULT '',
            company_url TEXT NULL,
            job_url TEXT NULL,
            source_url TEXT NULL,
            requisition_id TEXT NULL,
            state TEXT NOT NULL DEFAULT 'added'
                CHECK (state IN ('added', 'generated', 'sent', 'followed-up', 'interview', 'rejection', 'closed', 'n/a', 'other')),
            state_note TEXT NULL,
            created_at TEXT NOT NULL,
            recruiter_id INTEGER NULL REFERENCES recruiters (id) ON DELETE SET NULL
        );
        CREATE TABLE IF NOT EXISTS recruiters (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL DEFAULT '',
            title TEXT NULL,
            profile_url TEXT NULL,
            location TEXT NULL,
            notes TEXT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS idx_recruiters_profile_url
            ON recruiters (profile_url)
            WHERE profile_url IS NOT NULL AND profile_url <> '';
        CREATE TABLE IF NOT EXISTS application_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES applications (id) ON DELETE CASCADE,
            type TEXT NOT NULL
                CHECK (type IN ('added', 'generated', 'sent', 'followed-up', 'interview', 'rejection', 'closed', 'state_changed', 'note', 'recruiter_updated')),
            occurred_at TEXT NOT NULL,
            note TEXT NULL,
            payload TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS idx_application_events_application
            ON application_events (application_id, id);
        """;

    private const string RebuildApplicationsSql = """
        CREATE TABLE applications_rebuilt (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            folder TEXT NOT NULL UNIQUE,
            nr TEXT NULL,
            title TEXT NOT NULL DEFAULT '',
            company TEXT NOT NULL DEFAULT '',
            company_url TEXT NULL,
            job_url TEXT NULL,
            source_url TEXT NULL,
            requisition_id TEXT NULL,
            state TEXT NOT NULL DEFAULT 'added'
                CHECK (state IN ('added', 'generated', 'sent', 'followed-up', 'interview', 'rejection', 'closed', 'n/a', 'other')),
            state_note TEXT NULL,
            created_at TEXT NOT NULL,
            recruiter_id INTEGER NULL REFERENCES recruiters (id) ON DELETE SET NULL
        );
        INSERT INTO applications_rebuilt (id, folder, nr, title, company, company_url, job_url, state, state_note, created_at, recruiter_id)
            SELECT id, folder, nr, title, company, company_url, job_url, state, state_note, created_at, recruiter_id FROM applications;
        DROP TABLE applications;
        ALTER TABLE applications_rebuilt RENAME TO applications;
        """;

    private const string RebuildEventsSql = """
        CREATE TABLE application_events_rebuilt (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            application_id INTEGER NOT NULL REFERENCES applications (id) ON DELETE CASCADE,
            type TEXT NOT NULL
                CHECK (type IN ('added', 'generated', 'sent', 'followed-up', 'interview', 'rejection', 'closed', 'state_changed', 'note', 'recruiter_updated')),
            occurred_at TEXT NOT NULL,
            note TEXT NULL,
            payload TEXT NULL
        );
        INSERT INTO application_events_rebuilt (id, application_id, type, occurred_at, note, payload)
            SELECT id, application_id, type, occurred_at, note, payload FROM application_events;
        DROP TABLE application_events;
        ALTER TABLE application_events_rebuilt RENAME TO application_events;
        """;

    public static async Task EnsureAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var userVersion = await ReadUserVersionAsync(connection, cancellationToken);
        if (userVersion != CurrentVersion)
        {
            await MigrateOlderTablesAsync(connection, cancellationToken);
        }

        await ExecuteNonQueryAsync(connection, CreateSchemaSql, cancellationToken);
        await SetUserVersionAsync(connection, CurrentVersion, cancellationToken);
    }

    private static async Task MigrateOlderTablesAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var hasEvents = await TableExistsAsync(connection, EventsTable, cancellationToken);
        var hasApplications = await TableExistsAsync(connection, ApplicationsTable, cancellationToken);
        if (!hasEvents && !hasApplications)
        {
            return;
        }

        // PRAGMA foreign_keys must be toggled outside a transaction in SQLite.
        await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys = OFF;", cancellationToken);
        try
        {
            using var transaction = connection.BeginTransaction();
            if (hasEvents)
            {
                await ExecuteNonQueryAsync(connection, RebuildEventsSql, cancellationToken);
            }

            if (hasApplications)
            {
                await ExecuteNonQueryAsync(connection, RebuildApplicationsSql, cancellationToken);
            }

            transaction.Commit();
        }
        finally
        {
            await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys = ON;", cancellationToken);
        }
    }

    private static async Task<bool> TableExistsAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue(parameterName: "$name", value: tableName);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is not null;
    }

    private static async Task<int> ReadUserVersionAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static Task SetUserVersionAsync(
        SqliteConnection connection,
        int version,
        CancellationToken cancellationToken)
    {
        var sql = $"PRAGMA user_version = {version};";
        return ExecuteNonQueryAsync(connection, sql, cancellationToken);
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
