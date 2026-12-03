namespace FindJobHelper.WebUi;

public sealed record UpdateStateRequest(string Key, string State, string? Note);

public sealed record ApplicationKeyRequest(string Key);

public sealed record OpenInVscodeRequest(string Key, string Name);

public sealed record ValidateConfigRequest(string Key, string Content);

public sealed record SaveConfigRequest(string Key, string Content);

public sealed record StartGenerationRequest(
    string Key,
    bool Debug = false,
    string? OutputDirectory = null);

public sealed record ErrorResponse(string Error);

public sealed record StatusResponse(
    string WorkspaceRoot,
    DatabaseStatus Database,
    JobsDbStatus JobsDb);

public sealed record ApplicationsResponse(
    IReadOnlyList<ApplicationSummary> Applications,
    IReadOnlyList<GenerationJobSnapshot> ActiveGenerations);

public sealed record ApplicationResponse(ApplicationSummary? Application);

public sealed record OpenedPathResponse(string Opened);

public sealed record TagsResponse(IReadOnlyList<string> Tags);

public sealed record ValidateConfigResponse(bool Valid, IReadOnlyList<string> Errors);

public sealed record SaveConfigResponse(bool Saved, IReadOnlyList<string> Errors);

public sealed record RebuildDatabaseResponse(
    bool Rebuilt,
    string Output,
    DatabaseStatus Status);
