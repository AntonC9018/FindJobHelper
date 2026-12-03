using FindJobHelper.ExperienceProject;

namespace FindJobHelper.WebUi;

internal static class WebUiEndpoints
{
    public static void MapWebUiApi(this WebApplication app)
    {
        MapStatusEndpoints(app);
        MapApplicationEndpoints(app);
        MapConfigEndpoints(app);
        MapGenerationEndpoints(app);
        MapDatabaseEndpoints(app);
    }

    private static void MapStatusEndpoints(WebApplication app)
    {
        app.MapGet("/api/status", async (
            WebUiOptions options,
            DatabaseManager database,
            JobStore jobs,
            CancellationToken cancellationToken) =>
        {
            var jobsDb = await jobs.GetStatusAsync(cancellationToken);
            var response = new StatusResponse(
                WorkspaceRoot: options.WorkspaceRoot,
                Database: database.GetStatus(),
                JobsDb: jobsDb);
            return Results.Ok(response);
        });
    }

    private static void MapApplicationEndpoints(WebApplication app)
    {
        app.MapGet("/api/applications", async (
            ApplicationCatalog catalog,
            GenerationJobManager jobs,
            CancellationToken cancellationToken) =>
        {
            var applications = await catalog.GetApplicationsAsync(cancellationToken);
            var active = jobs.ActiveJobs();
            return Results.Ok(new ApplicationsResponse(
                Applications: applications,
                ActiveGenerations: active));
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
                var knownStates = string.Join(separator: ", ", values: ApplicationStateExtensions.AllWireNames);
                var message = $"Unknown state. Use one of: {knownStates}.";
                return Results.BadRequest(new ErrorResponse(message));
            }

            var updated = await ingestion.TryUpdateStateAsync(
                key: request.Key,
                state: state,
                note: request.Note,
                cancellationToken: cancellationToken);
            if (!updated)
            {
                var message = $"No application matches key '{request.Key}'.";
                return Results.NotFound(new ErrorResponse(message));
            }

            var application = await catalog.FindByKeyAsync(request.Key, cancellationToken);
            return Results.Ok(new ApplicationResponse(application));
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
                var message = $"No application folder found for key '{request.Key}'.";
                return Results.NotFound(new ErrorResponse(message));
            }

            try
            {
                folders.OpenFolder(folder);
                return Results.Ok(new OpenedPathResponse(folder));
            }
            catch (Exception ex)
            {
                var message = $"Could not open the folder: {ex.Message}";
                return Results.Conflict(new ErrorResponse(message));
            }
        });

        app.MapPost("/api/applications/file/open-in-vscode", async (
            OpenInVscodeRequest request,
            ApplicationCatalog catalog,
            FolderOpener folders,
            CancellationToken cancellationToken) =>
        {
            var resolution = await ResolveExistingFileAsync(
                catalog: catalog,
                key: request.Key,
                fileName: request.Name,
                cancellationToken: cancellationToken);
            if (resolution.ErrorResult is not null)
            {
                return resolution.ErrorResult;
            }

            var filePath = resolution.FilePath!;
            try
            {
                folders.OpenFileInVsCode(filePath);
                return Results.Ok(new OpenedPathResponse(filePath));
            }
            catch (Exception ex)
            {
                return Results.Conflict(new ErrorResponse(ex.Message));
            }
        });

        app.MapGet("/api/applications/file", async (
            string key,
            string name,
            ApplicationCatalog catalog,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var resolution = await ResolveExistingFileAsync(
                catalog: catalog,
                key: key,
                fileName: name,
                cancellationToken: cancellationToken);
            if (resolution.ErrorResult is not null)
            {
                return resolution.ErrorResult;
            }

            var filePath = resolution.FilePath!;
            var contentType = ApplicationPathGuard.ResolveContentType(filePath);
            context.Response.Headers.CacheControl = "no-store";
            return Results.File(
                path: filePath,
                contentType: contentType,
                fileDownloadName: null);
        });
    }

    private static void MapConfigEndpoints(WebApplication app)
    {
        app.MapGet("/api/config-schema", (ConfigEditor editor) =>
        {
            var schemaJson = editor.GetSchemaJson();
            return Results.Content(content: schemaJson, contentType: "application/json; charset=utf-8");
        });

        app.MapGet("/api/tags", (ConfigEditor editor) =>
        {
            var tags = editor.GetTagNames();
            return Results.Ok(new TagsResponse(tags));
        });

        app.MapPost("/api/applications/config/validate", async (
            ValidateConfigRequest request,
            ApplicationCatalog catalog,
            ConfigEditor editor,
            CancellationToken cancellationToken) =>
        {
            var folder = await catalog.ResolveFolderAsync(request.Key, cancellationToken);
            if (folder is null)
            {
                var message = $"No application folder found for key '{request.Key}'.";
                return Results.NotFound(new ErrorResponse(message));
            }

            var errors = await editor.ValidateAsync(request.Content, cancellationToken);
            var isValid = errors.Count == 0;
            return Results.Ok(new ValidateConfigResponse(Valid: isValid, Errors: errors));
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
                var message = $"No application folder found for key '{request.Key}'.";
                return Results.NotFound(new ErrorResponse(message));
            }

            SaveConfigOutcome outcome;
            try
            {
                outcome = await editor.SaveAsync(
                    folder: folder,
                    content: request.Content,
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var message = $"Could not write config.json: {ex.Message}";
                return Results.Conflict(new ErrorResponse(message));
            }

            if (!outcome.Saved)
            {
                return Results.BadRequest(new SaveConfigResponse(Saved: false, Errors: outcome.Errors));
            }

            return Results.Ok(new SaveConfigResponse(Saved: true, Errors: []));
        });
    }

    private static void MapGenerationEndpoints(WebApplication app)
    {
        app.MapPost("/api/generations", async (
            StartGenerationRequest request,
            GenerationJobManager jobs,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var job = await jobs.StartAsync(
                    applicationKey: request.Key,
                    debug: request.Debug,
                    outputDirectory: request.OutputDirectory,
                    cancellationToken: cancellationToken);
                return Results.Ok(job);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new ErrorResponse(ex.Message));
            }
        });

        app.MapGet("/api/generations/{id}", (string id, GenerationJobManager jobs) =>
        {
            var job = jobs.Find(id);
            if (job is null)
            {
                return Results.NotFound(new ErrorResponse("Unknown generation id."));
            }

            return Results.Ok(job);
        });
    }

    private static void MapDatabaseEndpoints(WebApplication app)
    {
        app.MapPost("/api/database/rebuild", async (
            DatabaseManager database,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var output = await database.RebuildAsync(cancellationToken);
                var status = database.GetStatus();
                return Results.Ok(new RebuildDatabaseResponse(
                    Rebuilt: true,
                    Output: output,
                    Status: status));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ExperienceProjectBuildException)
            {
                return Results.Conflict(new ErrorResponse(ex.Message));
            }
        });
    }

    private readonly record struct FileResolution(string? FilePath, IResult? ErrorResult);

    private static async Task<FileResolution> ResolveExistingFileAsync(
        ApplicationCatalog catalog,
        string key,
        string fileName,
        CancellationToken cancellationToken)
    {
        if (ApplicationPathGuard.IsUnsafeFileName(fileName))
        {
            var badRequest = Results.BadRequest(new ErrorResponse("Invalid file name."));
            return new FileResolution(FilePath: null, ErrorResult: badRequest);
        }

        var folder = await catalog.ResolveFolderAsync(key, cancellationToken);
        if (folder is null)
        {
            var message = $"No application folder found for key '{key}'.";
            var notFound = Results.NotFound(new ErrorResponse(message));
            return new FileResolution(FilePath: null, ErrorResult: notFound);
        }

        if (!ApplicationPathGuard.TryResolveFile(folder: folder, fileName: fileName, fullPath: out var filePath))
        {
            var badRequest = Results.BadRequest(new ErrorResponse("Invalid file name."));
            return new FileResolution(FilePath: null, ErrorResult: badRequest);
        }

        if (!File.Exists(filePath))
        {
            var message = $"File '{fileName}' was not found in '{key}'.";
            var notFound = Results.NotFound(new ErrorResponse(message));
            return new FileResolution(FilePath: null, ErrorResult: notFound);
        }

        return new FileResolution(FilePath: filePath, ErrorResult: null);
    }
}
