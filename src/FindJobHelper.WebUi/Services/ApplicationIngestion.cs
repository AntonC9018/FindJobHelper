using System.Text.Json;

namespace FindJobHelper.WebUi;

/// <summary>Outcome of one manual Refresh run.</summary>
public sealed record RefreshReport(
    string DatabasePath,
    string ApplicationsRoot,
    int ScannedFolders,
    int FoldersWithMetadata,
    int Added,
    int Updated,
    int EventsAppended,
    int Skipped,
    IReadOnlyList<string> Errors);

/// <summary>
/// Ingests per-folder <c>metadata.json</c> files into the SQLite store.
/// Refresh is idempotent: a second run without folder changes writes nothing.
/// </summary>
public sealed class ApplicationIngestion
{
    private const string MetadataFileName = "metadata.json";

    private sealed record FolderOutcome(
        bool HasMetadata,
        int Added,
        int Updated,
        int EventsAppended,
        string? Error);

    private sealed record RecruiterResolution(
        RecruiterWrite? Write,
        long? RecruiterId,
        string? DisplayName);

    private readonly JobStore _store;
    private readonly ILogger<ApplicationIngestion> _logger;

    public ApplicationIngestion(JobStore store, ILogger<ApplicationIngestion> logger)
    {
        _store = store;
        _logger = logger;
    }

    public async Task<RefreshReport> RefreshAsync(CancellationToken cancellationToken)
    {
        await _store.EnsureSchemaAsync(cancellationToken);
        using var gate = await _store.AcquireWriteGateAsync(cancellationToken);
        var refreshedAt = DateTimeOffset.UtcNow.ToString("O");
        var root = _store.ResolveApplicationsRoot();
        if (!Directory.Exists(root))
        {
            _logger.LogWarning(
                "Applications root '{Root}' does not exist; Refresh ingested nothing.",
                root);
            return EmptyReport(root);
        }

        var directories = Directory.EnumerateDirectories(root)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var foldersWithMetadata = 0;
        var added = 0;
        var updated = 0;
        var eventsAppended = 0;
        var skipped = 0;
        var errors = new List<string>();
        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = await RefreshFolderAsync(
                directory: directory,
                root: root,
                refreshedAt: refreshedAt,
                cancellationToken: cancellationToken);
            if (outcome.HasMetadata)
            {
                foldersWithMetadata += 1;
            }

            added += outcome.Added;
            updated += outcome.Updated;
            eventsAppended += outcome.EventsAppended;
            if (outcome.Error is not null)
            {
                skipped += 1;
                errors.Add(outcome.Error);
            }
        }

        var report = new RefreshReport(
            DatabasePath: _store.DbPath,
            ApplicationsRoot: root,
            ScannedFolders: directories.Count,
            FoldersWithMetadata: foldersWithMetadata,
            Added: added,
            Updated: updated,
            EventsAppended: eventsAppended,
            Skipped: skipped,
            Errors: errors);
        _logger.LogInformation(
            "Refresh ingested {Scanned} folders from '{Root}': {Added} added, {Updated} updated, {Events} events, {Skipped} skipped.",
            report.ScannedFolders,
            root,
            added,
            updated,
            eventsAppended,
            skipped);
        return report;
    }

    /// <summary>
    /// Patches the folder's <c>metadata.json</c> to the new state and
    /// re-ingests that folder under the write gate so the file remains the
    /// single source of truth.
    /// </summary>
    public async Task<bool> TryUpdateStateAsync(
        string key,
        ApplicationState state,
        string? note,
        CancellationToken cancellationToken)
    {
        await _store.EnsureSchemaAsync(cancellationToken);
        using var gate = await _store.AcquireWriteGateAsync(cancellationToken);
        var stored = await _store.FindApplicationByKeyAsync(key, cancellationToken);
        if (stored is null)
        {
            return false;
        }

        var root = _store.ResolveApplicationsRoot();
        var metadataPath = ResolveMetadataPath(root: root, folder: stored.Folder);
        if (metadataPath is null)
        {
            return false;
        }

        var json = await File.ReadAllTextAsync(metadataPath, cancellationToken);
        var wireName = state.ToWireName();
        var trimmedNote = NormalizeNote(note);
        var patched = ApplicationMetadata.PatchStateJson(
            json: json,
            stateWireName: wireName,
            note: trimmedNote);
        await WriteAtomicallyAsync(
            metadataPath: metadataPath,
            content: patched,
            cancellationToken: cancellationToken);
        _logger.LogInformation(
            "State for '{Folder}' set to '{State}' via metadata.json; re-ingesting folder.",
            stored.Folder,
            wireName);

        var refreshedAt = DateTimeOffset.UtcNow.ToString("O");
        await RefreshFileFolderAsync(
            relativeFolder: stored.Folder,
            metadataPath: metadataPath,
            refreshedAt: refreshedAt,
            cancellationToken: cancellationToken);
        return true;
    }

    private static string? ResolveMetadataPath(string root, string folder)
    {
        var relative = folder.Replace(oldChar: '/', newChar: Path.DirectorySeparatorChar);
        var combined = Path.Combine(root, relative);
        var fullFolder = Path.GetFullPath(combined);
        if (!Directory.Exists(fullFolder))
        {
            return null;
        }

        var metadataPath = Path.Combine(fullFolder, MetadataFileName);
        if (!File.Exists(metadataPath))
        {
            return null;
        }

        return metadataPath;
    }

    private static string? NormalizeNote(string? note)
    {
        var trimmed = note?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed;
    }

    private static async Task WriteAtomicallyAsync(
        string metadataPath,
        string content,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(metadataPath) ?? ".";
        var fileName = Path.GetFileName(metadataPath);
        var randomName = Path.GetRandomFileName();
        var temporaryPath = Path.Combine(directory, $"{fileName}.{randomName}.tmp");
        try
        {
            await File.WriteAllTextAsync(
                path: temporaryPath,
                contents: content,
                cancellationToken: cancellationToken);
            File.Move(
                sourceFileName: temporaryPath,
                destFileName: metadataPath,
                overwrite: true);
        }
        catch
        {
            TryDeleteTemporary(temporaryPath);
            throw;
        }
    }

    private static void TryDeleteTemporary(string temporaryPath)
    {
        try
        {
            File.Delete(temporaryPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private RefreshReport EmptyReport(string root)
    {
        return new RefreshReport(
            DatabasePath: _store.DbPath,
            ApplicationsRoot: root,
            ScannedFolders: 0,
            FoldersWithMetadata: 0,
            Added: 0,
            Updated: 0,
            EventsAppended: 0,
            Skipped: 0,
            Errors: []);
    }

    private async Task<FolderOutcome> RefreshFolderAsync(
        string directory,
        string root,
        string refreshedAt,
        CancellationToken cancellationToken)
    {
        var relativePath = Path.GetRelativePath(relativeTo: root, path: directory);
        var relativeFolder = relativePath.Replace(oldChar: '\\', newChar: '/');
        var metadataPath = Path.Combine(directory, MetadataFileName);
        if (!File.Exists(metadataPath))
        {
            return new FolderOutcome(
                HasMetadata: false,
                Added: 0,
                Updated: 0,
                EventsAppended: 0,
                Error: null);
        }

        try
        {
            return await RefreshFileFolderAsync(
                relativeFolder: relativeFolder,
                metadataPath: metadataPath,
                refreshedAt: refreshedAt,
                cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Refresh skipped folder '{Folder}'.", relativeFolder);
            return new FolderOutcome(
                HasMetadata: true,
                Added: 0,
                Updated: 0,
                EventsAppended: 0,
                Error: $"{relativeFolder}: {ex.Message}");
        }
    }

    private async Task<FolderOutcome> RefreshFileFolderAsync(
        string relativeFolder,
        string metadataPath,
        string refreshedAt,
        CancellationToken cancellationToken)
    {
        var json = await File.ReadAllTextAsync(metadataPath, cancellationToken);
        if (!ApplicationMetadata.TryParse(
            json: json,
            metadata: out var metadata,
            error: out var error))
        {
            return new FolderOutcome(
                HasMetadata: true,
                Added: 0,
                Updated: 0,
                EventsAppended: 0,
                Error: $"{relativeFolder}: {error}");
        }

        var existing = await _store.FindApplicationByFolderAsync(relativeFolder, cancellationToken);
        if (existing is null)
        {
            var insertedEvents = await InsertFolderAsync(
                relativeFolder: relativeFolder,
                metadata: metadata,
                refreshedAt: refreshedAt,
                cancellationToken: cancellationToken);
            return new FolderOutcome(
                HasMetadata: true,
                Added: 1,
                Updated: 0,
                EventsAppended: insertedEvents,
                Error: null);
        }

        var updatedEvents = await UpdateFolderAsync(
            existing: existing,
            metadata: metadata,
            refreshedAt: refreshedAt,
            cancellationToken: cancellationToken);
        if (updatedEvents is null)
        {
            return new FolderOutcome(
                HasMetadata: true,
                Added: 0,
                Updated: 0,
                EventsAppended: 0,
                Error: null);
        }

        return new FolderOutcome(
            HasMetadata: true,
            Added: 0,
            Updated: 1,
            EventsAppended: updatedEvents.Value,
            Error: null);
    }

    private async Task<int> InsertFolderAsync(
        string relativeFolder,
        ApplicationMetadata metadata,
        string refreshedAt,
        CancellationToken cancellationToken)
    {
        var candidate = BuildApplicationValues(
            relativeFolder: relativeFolder,
            metadata: metadata,
            createdAt: refreshedAt);
        var resolution = await ResolveRecruiterAsync(metadata.Recruiter, cancellationToken);
        candidate = candidate with
        {
            RecruiterId = resolution.RecruiterId,
        };
        var events = new List<PendingEvent>
        {
            new(
                Type: "added",
                OccurredAt: refreshedAt,
                Note: null,
                PayloadJson: null),
        };
        var addedWireName = ApplicationState.Added.ToWireName();
        if (!string.Equals(a: candidate.State, b: addedWireName, comparisonType: StringComparison.Ordinal))
        {
            var state = ParseState(candidate.State);
            var payload = StateChangePayload(from: addedWireName, to: candidate.State);
            events.Add(new PendingEvent(
                Type: state.ToEventType(),
                OccurredAt: refreshedAt,
                Note: candidate.StateNote,
                PayloadJson: payload));
        }

        var batch = new FolderWriteBatch(
            ApplicationIsNew: true,
            ApplicationId: 0,
            Values: candidate,
            Recruiter: resolution.Write,
            Events: events);
        await _store.ApplyFolderBatchAsync(batch, cancellationToken);
        return events.Count;
    }

    private async Task<int?> UpdateFolderAsync(
        StoredApplication existing,
        ApplicationMetadata metadata,
        string refreshedAt,
        CancellationToken cancellationToken)
    {
        var candidate = BuildApplicationValues(
            relativeFolder: existing.Folder,
            metadata: metadata,
            createdAt: existing.CreatedAt);
        var resolution = await ResolveRecruiterAsync(metadata.Recruiter, cancellationToken);
        candidate = candidate with
        {
            RecruiterId = resolution.RecruiterId,
        };
        var current = CurrentValues(existing);
        var rowChanged = candidate != current;
        if (!rowChanged)
        {
            if (resolution.Write is null)
            {
                return null;
            }
        }

        var events = BuildUpdateEvents(
            candidate: candidate,
            current: current,
            resolution: resolution,
            refreshedAt: refreshedAt);
        var batch = new FolderWriteBatch(
            ApplicationIsNew: false,
            ApplicationId: existing.Id,
            Values: candidate,
            Recruiter: resolution.Write,
            Events: events);
        await _store.ApplyFolderBatchAsync(batch, cancellationToken);
        return events.Count;
    }

    private static List<PendingEvent> BuildUpdateEvents(
        ApplicationValues candidate,
        ApplicationValues current,
        RecruiterResolution resolution,
        string refreshedAt)
    {
        var events = new List<PendingEvent>();
        var stateChanged = !string.Equals(
            a: candidate.State,
            b: current.State,
            comparisonType: StringComparison.Ordinal);
        if (stateChanged)
        {
            var state = ParseState(candidate.State);
            var payload = StateChangePayload(from: current.State, to: candidate.State);
            events.Add(new PendingEvent(
                Type: state.ToEventType(),
                OccurredAt: refreshedAt,
                Note: candidate.StateNote,
                PayloadJson: payload));
            return events;
        }

        if (candidate.RecruiterId != current.RecruiterId)
        {
            var linkEvent = RecruiterLinkEvent(
                candidate: candidate,
                resolution: resolution,
                refreshedAt: refreshedAt);
            events.Add(linkEvent);
            return events;
        }

        if (resolution.Write is not null)
        {
            var dataEvent = RecruiterDataEvent(
                recruiterDisplayName: resolution.DisplayName,
                refreshedAt: refreshedAt);
            events.Add(dataEvent);
            return events;
        }

        var noteChanged = !string.Equals(
            a: candidate.StateNote,
            b: current.StateNote,
            comparisonType: StringComparison.Ordinal);
        if (noteChanged)
        {
            events.Add(new PendingEvent(
                Type: "note",
                OccurredAt: refreshedAt,
                Note: candidate.StateNote,
                PayloadJson: null));
        }

        return events;
    }

    private static PendingEvent RecruiterLinkEvent(
        ApplicationValues candidate,
        RecruiterResolution resolution,
        string refreshedAt)
    {
        if (candidate.RecruiterId is null)
        {
            if (resolution.Write is null)
            {
                return new PendingEvent(
                    Type: "recruiter_updated",
                    OccurredAt: refreshedAt,
                    Note: "Recruiter removed.",
                    PayloadJson: null);
            }
        }

        var recruiterDisplayName = resolution.DisplayName;
        if (!string.IsNullOrWhiteSpace(recruiterDisplayName))
        {
            return new PendingEvent(
                Type: "recruiter_updated",
                OccurredAt: refreshedAt,
                Note: $"Recruiter linked: {recruiterDisplayName}.",
                PayloadJson: null);
        }

        return new PendingEvent(
            Type: "recruiter_updated",
            OccurredAt: refreshedAt,
            Note: "Recruiter linked.",
            PayloadJson: null);
    }

    private static PendingEvent RecruiterDataEvent(string? recruiterDisplayName, string refreshedAt)
    {
        if (!string.IsNullOrWhiteSpace(recruiterDisplayName))
        {
            return new PendingEvent(
                Type: "recruiter_updated",
                OccurredAt: refreshedAt,
                Note: $"Recruiter updated: {recruiterDisplayName}.",
                PayloadJson: null);
        }

        return new PendingEvent(
            Type: "recruiter_updated",
            OccurredAt: refreshedAt,
            Note: "Recruiter updated.",
            PayloadJson: null);
    }

    private async Task<RecruiterResolution> ResolveRecruiterAsync(
        RecruiterMetadata? recruiter,
        CancellationToken cancellationToken)
    {
        if (recruiter is not { IsPresent: true })
        {
            return new RecruiterResolution(Write: null, RecruiterId: null, DisplayName: null);
        }

        var values = new RecruiterValues(
            Name: recruiter.Name ?? string.Empty,
            Title: recruiter.Title,
            ProfileUrl: recruiter.ProfileUrl,
            Location: recruiter.Location,
            Notes: recruiter.Notes);
        var displayName = DisplayName(values);
        StoredRecruiter? stored = null;
        if (values.ProfileUrl is not null)
        {
            stored = await _store.FindRecruiterByProfileUrlAsync(values.ProfileUrl, cancellationToken);
        }

        if (stored is null)
        {
            stored = await FindRecruiterByNameMatchAsync(values, cancellationToken);
        }

        if (stored is null)
        {
            var write = new RecruiterWrite(IsNew: true, RecruiterId: 0, Values: values);
            return new RecruiterResolution(Write: write, RecruiterId: null, DisplayName: displayName);
        }

        var current = new RecruiterValues(
            Name: stored.Name,
            Title: stored.Title,
            ProfileUrl: stored.ProfileUrl,
            Location: stored.Location,
            Notes: stored.Notes);
        var merged = MergeRecruiter(current: current, incoming: values);
        if (merged == current)
        {
            return new RecruiterResolution(Write: null, RecruiterId: stored.Id, DisplayName: displayName);
        }

        var update = new RecruiterWrite(IsNew: false, RecruiterId: stored.Id, Values: merged);
        return new RecruiterResolution(Write: update, RecruiterId: stored.Id, DisplayName: displayName);
    }

    private async Task<StoredRecruiter?> FindRecruiterByNameMatchAsync(
        RecruiterValues values,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(values.Name))
        {
            return null;
        }

        var recruiter = await _store.FindRecruiterByNameAsync(values.Name, cancellationToken);
        if (recruiter is not null)
        {
            return recruiter;
        }

        return null;
    }

    private static string? DisplayName(RecruiterValues values)
    {
        if (!string.IsNullOrWhiteSpace(values.Name))
        {
            return values.Name;
        }

        return values.ProfileUrl;
    }

    private static RecruiterValues MergeRecruiter(RecruiterValues current, RecruiterValues incoming)
    {
        var name = SelectValue(incoming: incoming.Name, current: current.Name);
        var title = SelectValue(incoming: incoming.Title, current: current.Title);
        var profileUrl = SelectValue(incoming: incoming.ProfileUrl, current: current.ProfileUrl);
        var location = SelectValue(incoming: incoming.Location, current: current.Location);
        var notes = SelectValue(incoming: incoming.Notes, current: current.Notes);
        return new RecruiterValues(
            Name: name ?? string.Empty,
            Title: title,
            ProfileUrl: profileUrl,
            Location: location,
            Notes: notes);
    }

    private static string? SelectValue(string? incoming, string? current)
    {
        if (!string.IsNullOrWhiteSpace(current))
        {
            return current;
        }

        if (incoming is not null)
        {
            return incoming;
        }

        return null;
    }

    private static ApplicationValues BuildApplicationValues(
        string relativeFolder,
        ApplicationMetadata metadata,
        string createdAt)
    {
        var folderName = Path.GetFileName(relativeFolder);
        var nr = metadata.Nr ?? PrefixNumber(folderName);
        return new ApplicationValues(
            Folder: relativeFolder,
            Nr: nr,
            Title: metadata.Title,
            Company: metadata.Company,
            CompanyUrl: metadata.CompanyUrl,
            JobUrl: metadata.JobUrl,
            SourceUrl: metadata.SourceUrl,
            RequisitionId: metadata.RequisitionId,
            State: metadata.State,
            StateNote: metadata.StateNote,
            CreatedAt: createdAt,
            RecruiterId: null);
    }

    private static ApplicationValues CurrentValues(StoredApplication existing)
    {
        return new ApplicationValues(
            Folder: existing.Folder,
            Nr: existing.Nr,
            Title: existing.Title,
            Company: existing.Company,
            CompanyUrl: existing.CompanyUrl,
            JobUrl: existing.JobUrl,
            SourceUrl: existing.SourceUrl,
            RequisitionId: existing.RequisitionId,
            State: existing.State,
            StateNote: existing.StateNote,
            CreatedAt: existing.CreatedAt,
            RecruiterId: existing.RecruiterId);
    }

    private static ApplicationState ParseState(string wireName)
    {
        if (ApplicationStateExtensions.TryParseWireName(wireName, out var state))
        {
            return state;
        }

        return ApplicationState.Added;
    }

    private static string StateChangePayload(string from, string to)
    {
        return JsonSerializer.Serialize(new StateChangeEventPayload(From: from, To: to));
    }

    private static string? PrefixNumber(string folderName)
    {
        var underscore = folderName.IndexOf('_');
        if (underscore <= 0)
        {
            return null;
        }

        var prefix = folderName[..underscore];
        if (prefix.All(char.IsDigit))
        {
            return prefix;
        }

        return null;
    }

    private sealed record StateChangeEventPayload(
        [property: System.Text.Json.Serialization.JsonPropertyName("from")] string From,
        [property: System.Text.Json.Serialization.JsonPropertyName("to")] string To);
}
