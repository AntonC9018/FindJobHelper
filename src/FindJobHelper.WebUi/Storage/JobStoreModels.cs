namespace FindJobHelper.WebUi;

/// <summary>Workspace-relative status of the SQLite job store.</summary>
public sealed record JobsDbStatus(
    string Path,
    bool Exists,
    int ApplicationCount,
    int RecruiterCount,
    int EventCount);

/// <summary>Row read back from <c>applications</c>.</summary>
public sealed record StoredApplication(
    long Id,
    string Folder,
    string? Nr,
    string Title,
    string Company,
    string? CompanyUrl,
    string? JobUrl,
    string? SourceUrl,
    string? RequisitionId,
    string State,
    string? StateNote,
    string CreatedAt,
    long? RecruiterId);

/// <summary>Row read back from <c>recruiters</c>.</summary>
public sealed record StoredRecruiter(
    long Id,
    string Name,
    string? Title,
    string? ProfileUrl,
    string? Location,
    string? Notes);

/// <summary>Row read back from <c>application_events</c>, verbatim.</summary>
public sealed record StoredEvent(
    long Id,
    long ApplicationId,
    string Type,
    string OccurredAt,
    string? Note,
    string? Payload);

/// <summary>Column values written to <c>applications</c>.</summary>
public sealed record ApplicationValues(
    string Folder,
    string? Nr,
    string Title,
    string Company,
    string? CompanyUrl,
    string? JobUrl,
    string? SourceUrl,
    string? RequisitionId,
    string State,
    string? StateNote,
    string CreatedAt,
    long? RecruiterId);

/// <summary>Column values written to <c>recruiters</c>.</summary>
public sealed record RecruiterValues(
    string Name,
    string? Title,
    string? ProfileUrl,
    string? Location,
    string? Notes);

/// <summary>Single row appended to <c>application_events</c>.</summary>
public sealed record PendingEvent(
    string Type,
    string OccurredAt,
    string? Note,
    string? PayloadJson);

/// <summary>Recruiter insert-or-update applied before the application row.</summary>
public sealed record RecruiterWrite(
    bool IsNew,
    long RecruiterId,
    RecruiterValues Values);

/// <summary>
/// All SQLite writes for one ingested folder, applied in a single transaction:
/// the recruiter first (the application row needs its id), then the
/// application row, then the events.
/// </summary>
public sealed record FolderWriteBatch(
    bool ApplicationIsNew,
    long ApplicationId,
    ApplicationValues Values,
    RecruiterWrite? Recruiter,
    IReadOnlyList<PendingEvent> Events);
