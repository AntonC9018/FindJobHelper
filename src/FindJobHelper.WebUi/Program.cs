using System.Text.Json.Serialization;
using FindJobHelper.ExperienceProject;
using FindJobHelper.WebUi;

var options = WebUiArgumentParser.Parse(args);
var appOptions = CreateWebApplicationOptions(args);
var builder = WebApplication.CreateBuilder(appOptions);

builder.Services.ConfigureHttpJsonOptions(static jsonOptions =>
    jsonOptions.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<JobStore>();
builder.Services.AddSingleton<ApplicationIngestion>();
builder.Services.AddSingleton<ApplicationCatalog>();
builder.Services.AddSingleton<GenerationJobManager>();
builder.Services.AddSingleton<DatabaseManager>();
builder.Services.AddSingleton<ConfigEditor>();
builder.Services.AddSingleton(FolderOpener.Detect());

var app = builder.Build();
await InitializeStartupAsync(app);

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = static context =>
    {
        context.Context.Response.Headers.CacheControl = "no-store";
    },
});

app.MapWebUiApi();
app.MapFallbackToFile("index.html");

app.Run();

static async Task InitializeStartupAsync(WebApplication app)
{
    var loggerFactory = app.Services.GetRequiredService<ILoggerFactory>();
    var jobStore = app.Services.GetRequiredService<JobStore>();
    try
    {
        await jobStore.EnsureSchemaAsync(CancellationToken.None);
    }
    catch (Exception ex)
    {
        var startupLogger = loggerFactory.CreateLogger("JobStore");
        startupLogger.LogWarning(
            ex,
            "SQLite job store was not initialized; Refresh will retry on demand.");
    }

    var databaseManager = app.Services.GetRequiredService<DatabaseManager>();
    var databaseLogger = loggerFactory.CreateLogger("ExperienceProject");
    try
    {
        await databaseManager.ResolveStartupAsync(CancellationToken.None);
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
}

static WebApplicationOptions CreateWebApplicationOptions(string[] arguments)
{
    var currentWwwroot = Path.Combine(Environment.CurrentDirectory, "wwwroot");
    var baseWwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    var devWwwrootCombined = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "wwwroot");
    var devWwwroot = Path.GetFullPath(devWwwrootCombined);
    string?[] webRootCandidates =
    [
        currentWwwroot,
        baseWwwroot,
        devWwwroot,
    ];
    var webRoot = webRootCandidates.FirstOrDefault(Directory.Exists);
    return new WebApplicationOptions
    {
        Args = arguments,
        WebRootPath = webRoot,
    };
}
