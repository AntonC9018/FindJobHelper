using Microsoft.Data.Sqlite;

namespace FindJobHelper.WebUi;

/// <summary>
/// Owns <c>data/jobs.db</c>: schema setup, application-root resolution, and
/// typed SQLite queries/transactions. Writers serialize on an async gate;
/// every connection configures foreign keys and a busy timeout.
/// </summary>
public sealed class JobStore : IDisposable
{
    private const string ApplicationColumns =
        "id, folder, nr, title, company, company_url, job_url, source_url, requisition_id, state, state_note, created_at, recruiter_id";

    private const string RecruiterColumns =
        "id, name, title, profile_url, location, notes";

    private const string EventColumns =
        "id, application_id, type, occurred_at, note, payload";

    private readonly SemaphoreSlim _writeGate = new(initialCount: 1, maxCount: 1);
    private readonly WebUiOptions _options;
    private readonly ILogger<JobStore> _logger;

    public JobStore(WebUiOptions options, ILogger<JobStore> logger)
    {
        _options = options;
        _logger = logger;
    }

    public void Dispose()
    {
        _writeGate.Dispose();
        GC.SuppressFinalize(this);
    }

    public string DbPath => _options.JobsDbPathOrDefault;

    public string ResolveApplicationsRoot()
    {
        var configured = _options.ApplicationsRoot.Trim();
        if (configured.Length > 0)
        {
            var combined = Path.Combine(_options.WorkspaceRoot, configured);
            return Path.GetFullPath(combined);
        }

        var dataRoot = Path.Combine(_options.WorkspaceRoot, "data");
        return Path.GetFullPath(dataRoot);
    }

    public async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(DbPath);
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        using var connection = await OpenConnectionAsync(cancellationToken);
        await JobStoreSchema.EnsureAsync(connection, cancellationToken);
    }

    public async Task<JobsDbStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(DbPath))
        {
            return new JobsDbStatus(
                Path: DbPath,
                Exists: false,
                ApplicationCount: 0,
                RecruiterCount: 0,
                EventCount: 0);
        }

        try
        {
            using var connection = await OpenConnectionAsync(cancellationToken);
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT (SELECT COUNT(*) FROM applications), (SELECT COUNT(*) FROM recruiters), (SELECT COUNT(*) FROM application_events);";
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var applications = (int) reader.GetInt64(0);
            var recruiters = (int) reader.GetInt64(1);
            var events = (int) reader.GetInt64(2);
            return new JobsDbStatus(
                Path: DbPath,
                Exists: true,
                ApplicationCount: applications,
                RecruiterCount: recruiters,
                EventCount: events);
        }
        catch (SqliteException ex)
        {
            _logger.LogWarning(ex, "Could not read job store counts from '{DbPath}'.", DbPath);
            return new JobsDbStatus(
                Path: DbPath,
                Exists: true,
                ApplicationCount: 0,
                RecruiterCount: 0,
                EventCount: 0);
        }
    }

    public async Task<IDisposable> AcquireWriteGateAsync(CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken);
        return new GateReleaser(_writeGate);
    }

    public async Task<StoredApplication?> FindApplicationByFolderAsync(
        string folder,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ApplicationColumns} FROM applications WHERE folder = $folder COLLATE NOCASE;";
        AddParameter(command, name: "$folder", value: folder);
        return await ReadSingleOrNullAsync(command, ReadApplication, cancellationToken);
    }

    public async Task<StoredApplication?> FindApplicationByNrAsync(
        string nr,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ApplicationColumns} FROM applications WHERE nr = $nr LIMIT 1;";
        AddParameter(command, name: "$nr", value: nr);
        return await ReadSingleOrNullAsync(command, ReadApplication, cancellationToken);
    }

    /// <summary>
    /// Resolves a UI key to an application row: canonical folder relative path,
    /// <c>data/</c> or legacy <c>sent/</c> prefixed paths, <c>nr:123</c>, or
    /// bare <c>123</c> numbers.
    /// </summary>
    public async Task<StoredApplication?> FindApplicationByKeyAsync(
        string key,
        CancellationToken cancellationToken)
    {
        var normalized = key.Replace(oldChar: '\\', newChar: '/').Trim();
        if (normalized.Length == 0)
        {
            return null;
        }

        var byFolder = await FindApplicationByFolderAsync(normalized, cancellationToken);
        if (byFolder is not null)
        {
            return byFolder;
        }

        var stripped = StripRootPrefix(normalized);
        if (stripped is not null)
        {
            var byStripped = await FindApplicationByFolderAsync(stripped, cancellationToken);
            if (byStripped is not null)
            {
                return byStripped;
            }
        }

        var nr = ExtractNrKey(normalized);
        if (nr is null)
        {
            return null;
        }

        var byNr = await FindApplicationByNrAsync(nr, cancellationToken);
        if (byNr is not null)
        {
            return byNr;
        }

        return null;
    }

    public async Task<IReadOnlyList<StoredApplication>> ListApplicationsAsync(
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ApplicationColumns} FROM applications ORDER BY folder COLLATE NOCASE;";
        return await ReadListAsync(command, ReadApplication, cancellationToken);
    }

    public async Task<IReadOnlyList<StoredRecruiter>> ListRecruitersAsync(
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RecruiterColumns} FROM recruiters ORDER BY id;";
        return await ReadListAsync(command, ReadRecruiter, cancellationToken);
    }

    public async Task<StoredRecruiter?> FindRecruiterByIdAsync(
        long id,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RecruiterColumns} FROM recruiters WHERE id = $id;";
        AddParameter(command, name: "$id", value: id);
        return await ReadSingleOrNullAsync(command, ReadRecruiter, cancellationToken);
    }

    public async Task<IReadOnlyList<StoredEvent>> ListEventsAsync(
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {EventColumns} FROM application_events ORDER BY application_id, id;";
        return await ReadListAsync(command, ReadEvent, cancellationToken);
    }

    public async Task<IReadOnlyList<StoredEvent>> ListEventsForApplicationAsync(
        long applicationId,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {EventColumns} FROM application_events WHERE application_id = $applicationId ORDER BY id;";
        AddParameter(command, name: "$applicationId", value: applicationId);
        return await ReadListAsync(command, ReadEvent, cancellationToken);
    }

    public async Task<IReadOnlyList<AlreadyTextedInfo>> ListFollowedUpSiblingsAsync(
        long recruiterId,
        string excludeFolder,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.folder, a.title, a.company, MAX(e.occurred_at) AS latest_followed_up
            FROM applications a
            INNER JOIN application_events e ON e.application_id = a.id
            WHERE a.recruiter_id = $recruiterId
              AND a.folder <> $excludeFolder COLLATE NOCASE
              AND e.type = 'followed-up'
            GROUP BY a.id, a.folder, a.title, a.company
            ORDER BY latest_followed_up DESC, a.title COLLATE NOCASE ASC;
            """;
        AddParameter(command, name: "$recruiterId", value: recruiterId);
        AddParameter(command, name: "$excludeFolder", value: excludeFolder);
        return await ReadListAsync(command, ReadAlreadyTextedInfo, cancellationToken);
    }

    public async Task<StoredRecruiter?> FindRecruiterByProfileUrlAsync(
        string profileUrl,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {RecruiterColumns} FROM recruiters WHERE profile_url = $profileUrl;";
        AddParameter(command, name: "$profileUrl", value: profileUrl);
        return await ReadSingleOrNullAsync(command, ReadRecruiter, cancellationToken);
    }

    public async Task<StoredRecruiter?> FindRecruiterByNameAsync(
        string name,
        CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {RecruiterColumns} FROM recruiters WHERE name = $name COLLATE NOCASE AND (profile_url IS NULL OR profile_url = '');";
        AddParameter(command, name: "$name", value: name);
        return await ReadSingleOrNullAsync(command, ReadRecruiter, cancellationToken);
    }

    public async Task ApplyFolderBatchAsync(FolderWriteBatch batch, CancellationToken cancellationToken)
    {
        using var connection = await OpenConnectionAsync(cancellationToken);
        using var transaction = connection.BeginTransaction();
        var recruiterId = batch.Values.RecruiterId;
        if (batch.Recruiter is not null)
        {
            recruiterId = await ApplyRecruiterWriteAsync(connection, batch.Recruiter, cancellationToken);
        }

        var values = batch.Values with
        {
            RecruiterId = recruiterId,
        };
        long applicationId;
        if (batch.ApplicationIsNew)
        {
            applicationId = await InsertApplicationAsync(connection, values, cancellationToken);
        }
        else
        {
            applicationId = batch.ApplicationId;
            await UpdateApplicationAsync(connection, applicationId, values, cancellationToken);
        }

        foreach (var pending in batch.Events)
        {
            await AppendEventAsync(connection, applicationId, pending, cancellationToken);
        }

        transaction.Commit();
        _logger.LogDebug(
            "Ingested folder '{Folder}' (new: {IsNew}, events: {EventCount}).",
            values.Folder,
            batch.ApplicationIsNew,
            batch.Events.Count);
    }

    private static string? StripRootPrefix(string normalized)
    {
        var slash = normalized.IndexOf('/');
        if (slash <= 0)
        {
            return null;
        }

        var prefix = normalized[..slash];
        if (string.Equals(a: prefix, b: "sent", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return normalized[(slash + 1)..];
        }

        if (string.Equals(a: prefix, b: "data", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            return normalized[(slash + 1)..];
        }

        return null;
    }

    private static string? ExtractNrKey(string normalized)
    {
        const string prefix = "nr:";
        if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = normalized[prefix.Length..].Trim();
            if (remainder.Length == 0)
            {
                return null;
            }

            return remainder;
        }

        if (normalized.Contains('/'))
        {
            return null;
        }

        return normalized;
    }

    private static async Task<long> ApplyRecruiterWriteAsync(
        SqliteConnection connection,
        RecruiterWrite write,
        CancellationToken cancellationToken)
    {
        if (write.IsNew)
        {
            return await InsertRecruiterAsync(connection, write.Values, cancellationToken);
        }

        await UpdateRecruiterAsync(connection, write.RecruiterId, write.Values, cancellationToken);
        return write.RecruiterId;
    }

    private static async Task<long> InsertRecruiterAsync(
        SqliteConnection connection,
        RecruiterValues values,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO recruiters (name, title, profile_url, location, notes)
            VALUES ($name, $title, $profileUrl, $location, $notes);
            SELECT last_insert_rowid();
            """;
        AddRecruiterParameters(command, values);
        var id = await command.ExecuteScalarAsync(cancellationToken);
        return (long) id!;
    }

    private static async Task UpdateRecruiterAsync(
        SqliteConnection connection,
        long recruiterId,
        RecruiterValues values,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE recruiters
            SET name = $name, title = $title, profile_url = $profileUrl, location = $location, notes = $notes
            WHERE id = $id;
            """;
        AddRecruiterParameters(command, values);
        AddParameter(command, name: "$id", value: recruiterId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddRecruiterParameters(SqliteCommand command, RecruiterValues values)
    {
        AddParameter(command, name: "$name", value: values.Name);
        AddParameter(command, name: "$title", value: values.Title);
        AddParameter(command, name: "$profileUrl", value: values.ProfileUrl);
        AddParameter(command, name: "$location", value: values.Location);
        AddParameter(command, name: "$notes", value: values.Notes);
    }

    private static async Task<long> InsertApplicationAsync(
        SqliteConnection connection,
        ApplicationValues values,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO applications (folder, nr, title, company, company_url, job_url, source_url, requisition_id, state, state_note, created_at, recruiter_id)
            VALUES ($folder, $nr, $title, $company, $companyUrl, $jobUrl, $sourceUrl, $requisitionId, $state, $stateNote, $createdAt, $recruiterId);
            SELECT last_insert_rowid();
            """;
        AddApplicationParameters(command, values);
        var id = await command.ExecuteScalarAsync(cancellationToken);
        return (long) id!;
    }

    private static async Task UpdateApplicationAsync(
        SqliteConnection connection,
        long applicationId,
        ApplicationValues values,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE applications
            SET folder = $folder, nr = $nr, title = $title, company = $company, company_url = $companyUrl,
                job_url = $jobUrl, source_url = $sourceUrl, requisition_id = $requisitionId,
                state = $state, state_note = $stateNote, created_at = $createdAt, recruiter_id = $recruiterId
            WHERE id = $id;
            """;
        AddApplicationParameters(command, values);
        AddParameter(command, name: "$id", value: applicationId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddApplicationParameters(SqliteCommand command, ApplicationValues values)
    {
        AddParameter(command, name: "$folder", value: values.Folder);
        AddParameter(command, name: "$nr", value: values.Nr);
        AddParameter(command, name: "$title", value: values.Title);
        AddParameter(command, name: "$company", value: values.Company);
        AddParameter(command, name: "$companyUrl", value: values.CompanyUrl);
        AddParameter(command, name: "$jobUrl", value: values.JobUrl);
        AddParameter(command, name: "$sourceUrl", value: values.SourceUrl);
        AddParameter(command, name: "$requisitionId", value: values.RequisitionId);
        AddParameter(command, name: "$state", value: values.State);
        AddParameter(command, name: "$stateNote", value: values.StateNote);
        AddParameter(command, name: "$createdAt", value: values.CreatedAt);
        AddParameter(command, name: "$recruiterId", value: values.RecruiterId);
    }

    private static async Task AppendEventAsync(
        SqliteConnection connection,
        long applicationId,
        PendingEvent pending,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO application_events (application_id, type, occurred_at, note, payload)
            VALUES ($applicationId, $type, $occurredAt, $note, $payload);
            """;
        AddParameter(command, name: "$applicationId", value: applicationId);
        AddParameter(command, name: "$type", value: pending.Type);
        AddParameter(command, name: "$occurredAt", value: pending.OccurredAt);
        AddParameter(command, name: "$note", value: pending.Note);
        AddParameter(command, name: "$payload", value: pending.PayloadJson);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
        };
        var connection = new SqliteConnection(builder.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static async Task<T?> ReadSingleOrNullAsync<T>(
        SqliteCommand command,
        Func<SqliteDataReader, T> map,
        CancellationToken cancellationToken)
        where T : class
    {
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var hasRow = await reader.ReadAsync(cancellationToken);
        if (!hasRow)
        {
            return null;
        }

        return map(reader);
    }

    private static async Task<IReadOnlyList<T>> ReadListAsync<T>(
        SqliteCommand command,
        Func<SqliteDataReader, T> map,
        CancellationToken cancellationToken)
    {
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    private static void AddParameter(SqliteCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static StoredApplication ReadApplication(SqliteDataReader reader)
    {
        var id = reader.GetInt64(0);
        var folder = reader.GetString(1);
        var nr = GetNullableText(reader, 2);
        var title = reader.GetString(3);
        var company = reader.GetString(4);
        var companyUrl = GetNullableText(reader, 5);
        var jobUrl = GetNullableText(reader, 6);
        var sourceUrl = GetNullableText(reader, 7);
        var requisitionId = GetNullableText(reader, 8);
        var state = reader.GetString(9);
        var stateNote = GetNullableText(reader, 10);
        var createdAt = reader.GetString(11);
        var recruiterId = GetNullableInt64(reader, 12);
        return new StoredApplication(
            Id: id,
            Folder: folder,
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

    private static StoredRecruiter ReadRecruiter(SqliteDataReader reader)
    {
        var id = reader.GetInt64(0);
        var name = reader.GetString(1);
        var title = GetNullableText(reader, 2);
        var profileUrl = GetNullableText(reader, 3);
        var location = GetNullableText(reader, 4);
        var notes = GetNullableText(reader, 5);
        return new StoredRecruiter(
            Id: id,
            Name: name,
            Title: title,
            ProfileUrl: profileUrl,
            Location: location,
            Notes: notes);
    }

    private static StoredEvent ReadEvent(SqliteDataReader reader)
    {
        var id = reader.GetInt64(0);
        var applicationId = reader.GetInt64(1);
        var type = reader.GetString(2);
        var occurredAt = reader.GetString(3);
        var note = GetNullableText(reader, 4);
        var payload = GetNullableText(reader, 5);
        return new StoredEvent(
            Id: id,
            ApplicationId: applicationId,
            Type: type,
            OccurredAt: occurredAt,
            Note: note,
            Payload: payload);
    }

    private static AlreadyTextedInfo ReadAlreadyTextedInfo(SqliteDataReader reader)
    {
        var applicationKey = reader.GetString(0);
        var title = reader.GetString(1);
        var company = reader.GetString(2);
        var followedUpAt = reader.GetString(3);
        return new AlreadyTextedInfo(
            ApplicationKey: applicationKey,
            Title: title,
            Company: company,
            FollowedUpAt: followedUpAt);
    }

    private static string? GetNullableText(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return reader.GetString(ordinal);
    }

    private static long? GetNullableInt64(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return reader.GetInt64(ordinal);
    }

    private sealed class GateReleaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose()
        {
            gate.Release();
        }
    }
}
