using System.Diagnostics;
using FindJobHelper.ExperienceProject;
using FindJobHelper.WebUi;

var builder = WebApplication.CreateBuilder(CreateWebApplicationOptions(args));
var options = ParseOptions(args);

builder.Services.ConfigureHttpJsonOptions(static options =>
    options.SerializerOptions.Converters.Add(
        new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<JobStore>();
builder.Services.AddSingleton<ApplicationIngestion>();
builder.Services.AddSingleton<ApplicationCatalog>();
builder.Services.AddSingleton<GenerationJobManager>();
builder.Services.AddSingleton<DatabaseManager>();
builder.Services.AddSingleton<ConfigEditor>();
builder.Services.AddSingleton<FolderOpener>(FolderOpener.Detect());

var app = builder.Build();

try
{
    await app.Services.GetRequiredService<JobStore>().EnsureSchemaAsync(CancellationToken.None);
}
catch (Exception ex)
{
    var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("JobStore");
    startupLogger.LogWarning(ex, "SQLite job store was not initialized; Refresh will retry on demand.");
}

var databaseLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ExperienceProject");
try
{
    await ResolveStartupDatabaseAsync(options, databaseLogger);
}
catch (ExperienceProjectBuildException ex)
{
    // A failed startup build is retriable through the Rebuild button; keep
    // the server up so the UI can surface the failure and trigger it.
    databaseLogger.LogError(ex, "Experience project build failed on startup.");
}
catch (InvalidOperationException ex)
{
    databaseLogger.LogError(ex, "Experience database startup resolution failed.");
}

app.UseDefaultFiles();
// Single-user localhost tool under active development: never cache static
// assets, so the browser always runs the current JS/CSS (stale app.js caused
// real "the fix doesn't work" confusion during the config-editor work).
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = static context =>
    {
        context.Context.Response.Headers.CacheControl = "no-store";
    },
});

app.MapGet("/api/status", async (
    DatabaseManager database,
    JobStore jobs,
    CancellationToken cancellationToken) =>
{
    var jobsDb = await jobs.GetStatusAsync(cancellationToken);
    return Results.Ok(new
    {
        workspaceRoot = options.WorkspaceRoot,
        database = database.GetStatus(),
        jobsDb,
    });
});

app.MapGet("/api/applications", async (
    ApplicationCatalog catalog,
    GenerationJobManager jobs,
    CancellationToken cancellationToken) =>
{
    var applications = await catalog.GetApplicationsAsync(cancellationToken);
    var active = jobs.ActiveJobs();
    return Results.Ok(new { applications, activeGenerations = active });
});

app.MapPost("/api/applications/refresh", async (
    ApplicationIngestion ingestion,
    CancellationToken cancellationToken) =>
{
    var report = await ingestion.RefreshAsync(cancellationToken);
    return Results.Ok(report);
});

app.MapPut("/api/applications/state", async (
    UpdateStateRequest request,
    ApplicationIngestion ingestion,
    ApplicationCatalog catalog,
    CancellationToken cancellationToken) =>
{
    if (!ApplicationStateExtensions.TryParseWireName(request.State, out var state))
    {
        var knownStates = string.Join(", ", ApplicationStateExtensions.AllWireNames);
        return Results.BadRequest(new
        {
            error = $"Unknown state. Use one of: {knownStates}.",
        });
    }

    var updated = await ingestion.TryUpdateStateAsync(
        key: request.Key,
        state: state,
        note: request.Note,
        cancellationToken: cancellationToken);
    if (!updated)
    {
        return Results.NotFound(new { error = $"No application matches key '{request.Key}'." });
    }

    var application = await catalog.FindByKeyAsync(request.Key, cancellationToken);
    return Results.Ok(new { application });
});

app.MapPost("/api/applications/open", async (
    ApplicationKeyRequest request,
    ApplicationCatalog catalog,
    FolderOpener folders,
    CancellationToken cancellationToken) =>
{
    var folder = await catalog.ResolveFolderAsync(request.Key, cancellationToken);
    if (folder is null)
    {
        return Results.NotFound(new { error = $"No application folder found for key '{request.Key}'." });
    }

    try
    {
        folders.OpenFolder(folder);
        return Results.Ok(new { opened = folder });
    }
    catch (Exception ex)
    {
        return Results.Conflict(new { error = $"Could not open the folder: {ex.Message}" });
    }
});

app.MapPost("/api/applications/file/open-in-vscode", async (
    OpenInVscodeRequest request,
    ApplicationCatalog catalog,
    CancellationToken cancellationToken) =>
{
    if (IsUnsafeFileName(request.Name))
    {
        return Results.BadRequest(new { error = "Invalid file name." });
    }

    var folder = await catalog.ResolveFolderAsync(request.Key, cancellationToken);
    if (folder is null)
    {
        return Results.NotFound(new { error = $"No application folder found for key '{request.Key}'." });
    }

    var filePath = ResolveFileInFolder(folder, request.Name);
    if (filePath is null)
    {
        return Results.BadRequest(new { error = "Invalid file name." });
    }

    if (!File.Exists(filePath))
    {
        return Results.NotFound(new { error = $"File '{request.Name}' was not found in '{request.Key}'." });
    }

    try
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "code",
            ArgumentList = { filePath },
            UseShellExecute = false,
        });
        return Results.Ok(new { opened = filePath });
    }
    catch (Exception ex)
    {
        return Results.Conflict(new { error = $"Could not launch VS Code ('code {filePath}'): {ex.Message}" });
    }
});

app.MapGet("/api/applications/file", async (
    string key,
    string name,
    ApplicationCatalog catalog,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    if (IsUnsafeFileName(name))
    {
        return Results.BadRequest(new { error = "Invalid file name." });
    }

    var folder = await catalog.ResolveFolderAsync(key, cancellationToken);
    if (folder is null)
    {
        return Results.NotFound(new { error = $"No application folder found for key '{key}'." });
    }

    var filePath = ResolveFileInFolder(folder, name);
    if (filePath is null)
    {
        return Results.BadRequest(new { error = "Invalid file name." });
    }

    if (!File.Exists(filePath))
    {
        return Results.NotFound(new { error = $"File '{name}' was not found in '{key}'." });
    }

    var contentType = Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".md" => "text/markdown; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".tex" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    };
    // Single-user localhost tool and files change on disk (editor saves, PDF
    // regenerations): no-store keeps browsers from heuristically serving stale
    // copies, matching the static-asset middleware above.
    context.Response.Headers.CacheControl = "no-store";
    return Results.File(filePath, contentType);
});

// Config editor (fjw-w4u.6): the schema is generated in-process from the
// pinned Configuration.Json model; validate/save use the real loader as the
// ground truth (see ConfigEditor), and tags feed tag-name completion.
app.MapGet("/api/config-schema", (ConfigEditor editor) => Results.Content(
    editor.GetSchemaJson(), "application/json; charset=utf-8"));

app.MapGet("/api/tags", (ConfigEditor editor) =>
{
    var tags = editor.GetTagNames();
    return Results.Ok(new { tags });
});

app.MapPost("/api/applications/config/validate", async (
    ValidateConfigRequest request,
    ApplicationCatalog catalog,
    ConfigEditor editor,
    CancellationToken cancellationToken) =>
{
    // The key is resolved (not just carried): validating against a missing
    // folder is a 404, so editor typos surface instead of validating nowhere.
    var folder = await catalog.ResolveFolderAsync(request.Key, cancellationToken);
    if (folder is null)
    {
        return Results.NotFound(new { error = $"No application folder found for key '{request.Key}'." });
    }

    var errors = await editor.ValidateAsync(request.Content, cancellationToken);
    return Results.Ok(new { valid = errors.Count == 0, errors });
});

app.MapPut("/api/applications/config", async (
    SaveConfigRequest request,
    ApplicationCatalog catalog,
    ConfigEditor editor,
    CancellationToken cancellationToken) =>
{
    var folder = await catalog.ResolveFolderAsync(request.Key, cancellationToken);
    if (folder is null)
    {
        return Results.NotFound(new { error = $"No application folder found for key '{request.Key}'." });
    }

    // Disk failures surface as JSON 409 (like the open endpoints) instead of
    // an empty 500: validation rejects still return 400 below, untouched.
    SaveConfigOutcome outcome;
    try
    {
        outcome = await editor.SaveAsync(folder, request.Content, cancellationToken);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        return Results.Conflict(new { error = $"Could not write config.json: {ex.Message}" });
    }

    if (!outcome.Saved)
    {
        return Results.BadRequest(new { saved = false, errors = outcome.Errors });
    }

    return Results.Ok(new
    {
        saved = true,
        errors = Array.Empty<string>(),
    });
});

app.MapPost("/api/generations", async (
    StartGenerationRequest request,
    GenerationJobManager jobs,
    CancellationToken cancellationToken) =>
{
    try
    {
        var job = await jobs.StartAsync(
            request.Key,
            request.Debug,
            request.OutputDirectory,
            cancellationToken);
        return Results.Ok(job);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

app.MapGet("/api/generations/{id}", (string id, GenerationJobManager jobs) =>
{
    var job = jobs.Find(id);
    return job is null ? Results.NotFound(new { error = "Unknown generation id." }) : Results.Ok(job);
});

app.MapPost("/api/database/rebuild", async (
    DatabaseManager database,
    CancellationToken cancellationToken) =>
{
    try
    {
        var output = await database.RebuildAsync(cancellationToken);
        return Results.Ok(new { rebuilt = true, output, status = database.GetStatus() });
    }
    catch (InvalidOperationException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
    catch (ExperienceProjectBuildException ex)
    {
        return Results.Conflict(new { error = ex.Message });
    }
});

app.MapFallbackToFile("index.html");

app.Run();

/// <summary>
/// Resolves a UI-supplied file name inside an application folder, rejecting
/// absolute paths and parent traversal via full-path containment.
/// </summary>
string? ResolveFileInFolder(string folder, string name)
{
    string combined;
    try
    {
        combined = Path.Combine(folder, name);
    }
    catch (ArgumentException)
    {
        return null;
    }
    catch (NotSupportedException)
    {
        return null;
    }

    string fullPath;
    try
    {
        fullPath = Path.GetFullPath(combined);
    }
    catch (ArgumentException)
    {
        return null;
    }
    catch (PathTooLongException)
    {
        return null;
    }
    catch (NotSupportedException)
    {
        return null;
    }

    string folderFullPath;
    try
    {
        folderFullPath = Path.GetFullPath(folder);
    }
    catch (ArgumentException)
    {
        return null;
    }
    catch (PathTooLongException)
    {
        return null;
    }
    catch (NotSupportedException)
    {
        return null;
    }

    var comparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
    if (string.Equals(fullPath, folderFullPath, comparison))
    {
        return null;
    }

    var trimmedFolder = folderFullPath.TrimEnd(
        Path.DirectorySeparatorChar,
        Path.AltDirectorySeparatorChar);
    var prefix = trimmedFolder + Path.DirectorySeparatorChar;
    if (!fullPath.StartsWith(prefix, comparison))
    {
        return null;
    }

    return fullPath;
}

/// <summary>Rejects path separators and parent traversal in UI-supplied file names.</summary>
bool IsUnsafeFileName(string name)
{
    if (name.Contains('/'))
    {
        return true;
    }

    if (name.Contains('\\'))
    {
        return true;
    }

    return name.Contains("..", StringComparison.Ordinal);
}

WebApplicationOptions CreateWebApplicationOptions(string[] arguments)
{
    // Running the compiled dll from an arbitrary working directory loses the
    // project-relative web root, so probe the usual wwwroot locations.
    string?[] webRootCandidates =
    [
        Path.Combine(Environment.CurrentDirectory, "wwwroot"),
        Path.Combine(AppContext.BaseDirectory, "wwwroot"),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "wwwroot")),
    ];
    var webRoot = webRootCandidates.FirstOrDefault(Directory.Exists);
    return new WebApplicationOptions
    {
        Args = arguments,
        WebRootPath = webRoot,
    };
}

WebUiOptions ParseOptions(string[] arguments)
{
    var parsed = new WebUiOptions();
    for (var i = 0; i < arguments.Length - 1; i++)
    {
        switch (arguments[i])
        {
            case "--workspace":
                parsed.WorkspaceRoot = Path.GetFullPath(arguments[i + 1]);
                break;
            case "--database":
                parsed.DatabasePath = Path.GetFullPath(arguments[i + 1]);
                break;
            case "--experience-database-project":
                parsed.ExperienceDatabaseProjectDir = Path.GetFullPath(arguments[i + 1]);
                break;
            case "--experience-project":
                parsed.ExperienceProjectPath = arguments[i + 1];
                break;
            case "--no-build":
                parsed.NoBuild = true;
                break;
            case "--jobs-db":
                parsed.JobsDbPath = Path.GetFullPath(arguments[i + 1]);
                break;
            case "--applications-root":
                parsed.ApplicationsRoot = arguments[i + 1];
                break;
        }
    }

    return parsed;
}

/// <summary>
/// Resolves the experience database for this server run (ADR 0001): an
/// explicit --database wins and skips the build; otherwise the project comes
/// from --experience-project or the workspace config's 'experienceProject'
/// and is built into the build output directory when the DLL is missing.
/// --no-build skips the build and requires an existing DLL. The workspace
/// config file path is recorded for PersonalInfo resolution (ADR 0003)
/// regardless of how the database is resolved.
/// </summary>
static async Task ResolveStartupDatabaseAsync(
    WebUiOptions options,
    ILogger logger)
{
    var workspaceConfigFilePath = Path.Combine(options.WorkspaceRoot, WorkspaceConfig.FileName);
    var workspaceConfig = File.Exists(workspaceConfigFilePath)
        ? WorkspaceConfig.Load(workspaceConfigFilePath)
        : null;
    options.WorkspaceConfigFilePath = workspaceConfig?.ConfigFilePath ?? string.Empty;

    if (!string.IsNullOrWhiteSpace(options.DatabasePath))
    {
        return;
    }

    var explicitProject = NullIfEmpty(options.ExperienceProjectPath);
    var effectiveProject = explicitProject is null
        ? workspaceConfig?.ExperienceProjectPath
        : Path.GetFullPath(explicitProject, options.WorkspaceRoot);
    if (effectiveProject is null)
    {
        return;
    }

    var buildOutputDirectory = options.DatabaseBuildOutputDirOrDefault;
    var dllPath = ExperienceProjectBuilder.GetOutputDllPath(effectiveProject, buildOutputDirectory);
    if (File.Exists(dllPath))
    {
        options.DatabasePath = dllPath;
        return;
    }

    if (options.NoBuild)
    {
        throw new InvalidOperationException(
            $"--no-build skips the experience project build, but the experience "
            + $"database DLL was not found at '{dllPath}'. Build the project first "
            + "or drop --no-build.");
    }

    logger.LogInformation(
        "Building the experience project '{Project}' into '{OutputDir}'.",
        effectiveProject,
        buildOutputDirectory);
    await ExperienceProjectBuilder.BuildAsync(
        effectiveProject,
        buildOutputDirectory,
        CancellationToken.None);
    options.DatabasePath = dllPath;
    logger.LogInformation("Experience database DLL resolved at '{DllPath}'.", dllPath);
}

static string? NullIfEmpty(string value) =>
    string.IsNullOrWhiteSpace(value) ? null : value;

public sealed record UpdateStateRequest(string Key, string State, string? Note);

public sealed record ApplicationKeyRequest(string Key);

public sealed record OpenInVscodeRequest(string Key, string Name);

public sealed record ValidateConfigRequest(string Key, string Content);

public sealed record SaveConfigRequest(string Key, string Content);

public sealed record StartGenerationRequest(
    string Key,
    bool Debug = false,
    string? OutputDirectory = null);
