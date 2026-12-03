using System.Collections.Immutable;
using CommandDotNet;
using FindJobHelper.Configuration;
using FindJobHelper.Configuration.Json;
using FindJobHelper.Core;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;
using FindJobHelper.ExperienceProject;
using FindJobHelper.Generation;

public sealed class CvGenerationCommand
{
    [Command("example-config", Description = "Print an example JSON CV selection configuration.")]
    public void PrintExampleConfig(
        [Option("master", Description = "Print the master CV configuration example.")]
        bool master = false)
    {
        var examplePath = ConfigExamplePath(master);
        var content = File.ReadAllText(examplePath);
        Console.Write(content);
    }

    [Command("new-config", Description = "Write an example configuration to config.json.")]
    public int NewConfig(
        [Option(
            "output-directory",
            Description = "Destination directory for config.json.")]
        string outputDirectory = ".",
        [Option("master", Description = "Create the master CV configuration example.")]
        bool master = false)
    {
        var fullOutputDirectory = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullOutputDirectory);
        var outputPath = Path.Combine(fullOutputDirectory, "config.json");
        if (File.Exists(outputPath))
        {
            Console.Error.WriteLine(
                $"Cannot create '{outputPath}': the file already exists.");
            return ExitCodes.Error;
        }

        File.Copy(ConfigExamplePath(master), outputPath);
        Console.WriteLine($"Created '{outputPath}'.");
        return ExitCodes.Success;
    }

    [Command("list-tags", Description = "List all tags available for CV selection.")]
    public async Task<int> ListTags(
        ExperienceDatabaseArguments arguments,
        CancellationToken cancellationToken)
    {
        LoadedExperienceDatabaseProvider loadedProvider;
        try
        {
            var database = await ResolveExperienceDatabaseAsync(arguments, cancellationToken);
            loadedProvider = ExperienceDatabaseProviderLoader.Load(database.DllPath);
        }
        catch (ExperienceDatabaseSourceException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceProjectBuildException ex)
        {
            Console.Error.WriteLine($"Experience project build failed: {ex.Message}");
            return ExitCodes.Error;
        }
        catch (ExperienceDatabaseProviderLoadException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (CvLayoutException ex)
        {
            Console.Error.WriteLine($"CV layout validation failed: {ex.Message}");
            return ExitCodes.ValidationError;
        }

        using (loadedProvider)
        {
            var tagsDatabase = loadedProvider.Result.TagsDatabase;
            foreach (var tag in tagsDatabase.TagsGraph.Keys
                         .Select(static tag => tag.Name)
                         .OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static name => name, StringComparer.Ordinal))
            {
                Console.WriteLine(tag);
            }
        }

        return ExitCodes.Success;
    }

    [Command("query", Description = "Query the experience database by tags (dragging related tags by default) and/or text.")]
    public async Task<int> Query(
        QueryExperiencesArguments arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            var database = await ResolveExperienceDatabaseAsync(arguments, cancellationToken);
            ImmutableArray<string> tags = arguments.Tags is null
                ? []
                : [.. arguments.Tags];
            var queryRequest = new ExperienceQueryRequest
            {
                Tags = tags,
                IncludeRelatedTags = arguments.IncludeRelatedTags,
                Text = arguments.Text,
                Type = arguments.Type,
                MatchAllTags = arguments.MatchAllTags,
                Limit = arguments.Limit,
            };
            var pipelineRequest = new ExperienceQueryPipelineRequest
            {
                ExperienceDatabasePath = database.DllPath,
                Query = queryRequest,
            };
            var result = ExperienceQueryPipeline.Query(pipelineRequest, cancellationToken);
            var format = arguments.Format ?? QueryOutputFormat.Text;
            var rendered = ExperienceQueryFormatter.FormatQuery(result, format);
            Console.WriteLine(rendered);
            return ExitCodes.Success;
        }
        catch (UnknownQueryTagException ex)
        {
            Console.Error.WriteLine($"Query error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ArgumentOutOfRangeException ex)
        {
            Console.Error.WriteLine($"Query error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceDatabaseSourceException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceProjectBuildException ex)
        {
            Console.Error.WriteLine($"Experience project build failed: {ex.Message}");
            return ExitCodes.Error;
        }
        catch (ExperienceDatabaseProviderLoadException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (CvLayoutException ex)
        {
            Console.Error.WriteLine($"CV layout validation failed: {ex.Message}");
            return ExitCodes.ValidationError;
        }
    }

    [Command("trace", Description = "Trace CV selection to explain why experiences and items were included or excluded.")]
    public async Task<int> Trace(
        TraceExperiencesArguments arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            var database = await ResolveExperienceDatabaseAsync(arguments, cancellationToken);
            var configuration = await CvSelectionConfigurationLoader.LoadAsync(
                arguments.Config,
                cancellationToken);
            ImmutableArray<string> tags = arguments.Tags is null
                ? []
                : [.. arguments.Tags];
            var filter = new ExperienceSelectionTraceFilter
            {
                ExperienceText = arguments.Experience,
                Tags = tags,
                IncludeRelatedTags = arguments.IncludeRelatedTags,
                Text = arguments.Text,
                OnlyExcluded = arguments.OnlyExcluded,
            };
            var request = new ExperienceTracePipelineRequest
            {
                Config = configuration,
                ExperienceDatabasePath = database.DllPath,
                WorkspaceConfigPath = database.WorkspaceConfigFilePath,
                Filter = filter,
                SkipLayout = arguments.SkipLayout,
                LatexBinDirectory = arguments.LatexBinDirectory,
                Fonts = arguments.FontValues,
            };
            var result = await ExperienceQueryPipeline.TraceAsync(request, cancellationToken);
            if (!result.Success)
            {
                Console.Error.WriteLine(result.Failure!.Message);
                if (result.Failure.Disposition == CvFailureDisposition.Validation)
                {
                    return ExitCodes.ValidationError;
                }

                return ExitCodes.Error;
            }

            var format = arguments.Format ?? QueryOutputFormat.Text;
            var rendered = ExperienceQueryFormatter.FormatTrace(result.Trace!, format);
            Console.WriteLine(rendered);
            return ExitCodes.Success;
        }
        catch (UnknownQueryTagException ex)
        {
            Console.Error.WriteLine($"Trace filter error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (CvConfigurationException ex)
        {
            Console.Error.WriteLine($"Configuration error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceDatabaseSourceException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceProjectBuildException ex)
        {
            Console.Error.WriteLine($"Experience project build failed: {ex.Message}");
            return ExitCodes.Error;
        }
        catch (ExperienceDatabaseProviderLoadException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (LatexFontConfigurationException ex)
        {
            Console.Error.WriteLine($"Configuration error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (CvLayoutException ex)
        {
            Console.Error.WriteLine($"CV layout validation failed: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (FileNotFoundException ex)
        {
            Console.Error.WriteLine($"Configuration error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine($"Configuration error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
    }

    [DefaultCommand]
    public async Task<int> Generate(
        CvGenerationArguments arguments,
        CancellationToken cancellationToken) =>
        await GenerateAsync(arguments, master: false, cancellationToken);

    [Command("master-cv", Description = "Generate a master CV containing every configured experience section.")]
    public async Task<int> MasterCv(
        CvGenerationArguments arguments,
        CancellationToken cancellationToken) =>
        await GenerateAsync(arguments, master: true, cancellationToken);

    private static async Task<int> GenerateAsync(
        CvGenerationArguments arguments,
        bool master,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = master
                ? await GenerateMasterAsync(arguments, cancellationToken)
                : await GenerateStandardAsync(arguments, cancellationToken);
            if (!result.Success)
            {
                Console.Error.WriteLine(result.Failure!.Message);
                return result.Failure.Disposition == CvFailureDisposition.Validation
                    ? ExitCodes.ValidationError
                    : ExitCodes.Error;
            }

            foreach (var artifact in result.Artifacts)
            {
                var publishedPath = result.PublishedPaths[artifact.Kind];
                Console.WriteLine($"Generated '{publishedPath}'.");
            }

            if (arguments.Open)
            {
                ExplorerHelper.OpenFolderAndSelectFile(
                    result.PublishedPaths[result.OpenTarget]);
            }

            return ExitCodes.Success;
        }
        catch (CvConfigurationException ex)
        {
            Console.Error.WriteLine($"Configuration error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceDatabaseSourceException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (ExperienceProjectBuildException ex)
        {
            Console.Error.WriteLine($"Experience project build failed: {ex.Message}");
            return ExitCodes.Error;
        }
        catch (ExperienceDatabaseProviderLoadException ex)
        {
            Console.Error.WriteLine($"Experience database error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (LatexFontConfigurationException ex)
        {
            Console.Error.WriteLine($"Configuration error: {ex.Message}");
            return ExitCodes.ValidationError;
        }
        catch (CvGenerationException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return ExitCodes.Error;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"CV generation failed: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private static async Task<CvGenerationPipelineResult> GenerateStandardAsync(
        CvGenerationArguments arguments,
        CancellationToken cancellationToken)
    {
        var database = await ResolveExperienceDatabaseAsync(arguments, cancellationToken);
        var configuration = await CvSelectionConfigurationLoader.LoadAsync(
            arguments.Config,
            cancellationToken);
        return await CvGenerationPipeline.RunAsync(
            new CvGenerationPipelineRequest
            {
                Config = configuration,
                ExperienceDatabasePath = database.DllPath,
                WorkspaceConfigPath = database.WorkspaceConfigFilePath,
                OutputDirectory = arguments.OutputDirectory,
                OutputFormat = arguments.OutputFormat,
                Debug = arguments.Debug,
                LatexBinDirectory = arguments.LatexBinDirectory,
                Fonts = arguments.FontValues,
                ProgressDisplay = CvGenerationProgressDisplay.CreateDefault(),
            },
            cancellationToken);
    }

    private static async Task<CvGenerationPipelineResult> GenerateMasterAsync(
        CvGenerationArguments arguments,
        CancellationToken cancellationToken)
    {
        var database = await ResolveExperienceDatabaseAsync(arguments, cancellationToken);
        var configuration = await MasterCvConfigurationLoader.LoadAsync(
            arguments.Config,
            cancellationToken);
        return await CvGenerationPipeline.RunMasterAsync(
            new MasterCvGenerationPipelineRequest
            {
                Config = configuration,
                ExperienceDatabasePath = database.DllPath,
                WorkspaceConfigPath = database.WorkspaceConfigFilePath,
                OutputDirectory = arguments.OutputDirectory,
                OutputFormat = arguments.OutputFormat,
                Debug = arguments.Debug,
                LatexBinDirectory = arguments.LatexBinDirectory,
                Fonts = arguments.FontValues,
                ProgressDisplay = CvGenerationProgressDisplay.CreateDefault(),
            },
            cancellationToken);
    }

    private static async Task<ResolvedExperienceDatabase> ResolveExperienceDatabaseAsync(
        ExperienceDatabaseArgumentsBase arguments,
        CancellationToken cancellationToken)
    {
        var request = new ExperienceDatabaseRequest
        {
            ExplicitDllPath = NullIfEmpty(arguments.ExperienceDatabase),
            ExplicitProjectPath = NullIfEmpty(arguments.ExperienceProject),
            NoBuild = arguments.NoBuild,
            ConfigFilePath = WorkspaceConfig.Find(Environment.CurrentDirectory),
        };
        return await ExperienceDatabaseSource.ResolveAsync(request, cancellationToken);
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    internal static string ExampleConfigPath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cv-selection.example.json");
        }
    }

    internal static string MasterExampleConfigPath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "master-cv.example.json");
        }
    }

    private static string ConfigExamplePath(bool master) =>
        master ? MasterExampleConfigPath : ExampleConfigPath;
}

public abstract class ExperienceDatabaseArgumentsBase : IArgumentModel
{
    [Option(
        "experience-database",
        Description = "Path to a DLL containing exactly one public experience database provider. "
            + "Skips the experience project build; when empty, the project comes from "
            + "--experience-project or findjobhelper.config.json.")]
    public string ExperienceDatabase { get; set; } = string.Empty;

    [Option(
        "experience-project",
        Description = "Path to the experience project csproj; overrides 'experienceProject' "
            + "in findjobhelper.config.json.")]
    public string ExperienceProject { get; set; } = string.Empty;

    [Option(
        "no-build",
        Description = "Skip building the experience project; an existing database DLL is required.")]
    public bool NoBuild { get; set; }
}

public sealed class ExperienceDatabaseArguments : ExperienceDatabaseArgumentsBase;

public abstract class LatexRenderArgumentsBase : ExperienceDatabaseArgumentsBase
{
    [Option(
        "latex-bin-directory",
        Description = "Directory containing both latexmk and xelatex. Overrides FINDJOBHELPER_LATEX_BIN_DIRECTORY and automatic discovery.")]
    public string? LatexBinDirectory { get; set; }

    [Option(
        "main-font",
        Description = "Installed LaTeX main font family. Overrides CV_MAIN_FONT; default: Liberation Serif.")]
    public string? MainFont { get; set; }

    [Option(
        "main-font-size",
        Description = "Positive finite LaTeX Scale factor for the main font. Overrides CV_MAIN_FONT_SIZE; default: no Scale option.")]
    public string? MainFontSize { get; set; }

    [Option(
        "sans-font",
        Description = "Installed LaTeX sans-serif font family. Overrides CV_SANS_FONT; default: Liberation Sans.")]
    public string? SansFont { get; set; }

    [Option(
        "sans-font-size",
        Description = "Positive finite LaTeX Scale factor for the sans-serif font. Overrides CV_SANS_FONT_SIZE; default: no Scale option.")]
    public string? SansFontSize { get; set; }

    [Option(
        "mono-font",
        Description = "Installed LaTeX monospaced font family. Overrides CV_MONO_FONT; default: Liberation Mono.")]
    public string? MonoFont { get; set; }

    [Option(
        "mono-font-size",
        Description = "Positive finite LaTeX Scale factor for the monospaced font. Overrides CV_MONO_FONT_SIZE; default: 0.92.")]
    public string? MonoFontSize { get; set; }

    internal LatexFontConfigurationValues FontValues
    {
        get
        {
            LatexFontRoleArray<string?> families = new(
                main: MainFont,
                sans: SansFont,
                monospace: MonoFont);
            LatexFontRoleArray<string?> scales = new(
                main: MainFontSize,
                sans: SansFontSize,
                monospace: MonoFontSize);
            return new(Families: families, Scales: scales);
        }
    }
}

public sealed class QueryExperiencesArguments : ExperienceDatabaseArgumentsBase
{
    [Option(
        "tag",
        Description = "Filter by tag name (repeatable).")]
    public List<string>? Tags { get; set; }

    [Option(
        "include-related-tags",
        BooleanMode = BooleanMode.Explicit,
        Description = "Expand queried tags to related tags via the tag graph (default: true).")]
    public bool IncludeRelatedTags { get; set; } = true;

    [Option(
        "match-all-tags",
        Description = "Require an experience to match every specified tag instead of any tag.")]
    public bool MatchAllTags { get; set; }

    [Option(
        "text",
        Description = "Case-insensitive text search across titles, places, descriptions, items, URLs, and tags.")]
    public string? Text { get; set; }

    [Option(
        "type",
        Description = "Filter by experience type (Job, Project, BachelorsDegree, MastersDegree).")]
    public ExperienceType? Type { get; set; }

    [Option(
        "limit",
        Description = "Maximum number of matching experiences to return.")]
    public int? Limit { get; set; }

    [Option(
        "format",
        Description = "Output format: text or json (default: text).")]
    public QueryOutputFormat? Format { get; set; }
}

public sealed class TraceExperiencesArguments : LatexRenderArgumentsBase
{
    [Option("config", Description = "Path to the JSON CV selection configuration.")]
    public string Config { get; set; } = null!;

    [Option(
        "experience",
        Description = "Filter trace output to experiences whose title or place contains this text.")]
    public string? Experience { get; set; }

    [Option(
        "tag",
        Description = "Filter trace output to items matching the specified tag name(s) (repeatable).")]
    public List<string>? Tags { get; set; }

    [Option(
        "include-related-tags",
        BooleanMode = BooleanMode.Explicit,
        Description = "Expand --tag filters to related tags via the tag graph (default: true).")]
    public bool IncludeRelatedTags { get; set; } = true;

    [Option(
        "text",
        Description = "Filter trace output to experiences or items matching this text.")]
    public string? Text { get; set; }

    [Option(
        "only-excluded",
        Description = "Show only experiences and items that were not selected.")]
    public bool OnlyExcluded { get; set; }

    [Option(
        "skip-layout",
        Description = "Skip XeLaTeX height measurement and trace scoring, MMR ranking, exclusion sets, and budgets only.")]
    public bool SkipLayout { get; set; }

    [Option(
        "format",
        Description = "Output format: text or json (default: text).")]
    public QueryOutputFormat? Format { get; set; }
}

public sealed class CvGenerationArguments : LatexRenderArgumentsBase
{
    [Option("config", Description = "Path to the JSON CV selection configuration.")]
    public string Config { get; set; } = null!;

    [Option("output-directory", Description = "Destination directory for the generated artifact.")]
    public string OutputDirectory { get; set; } = ".";

    [Option(
        "output-format",
        Description =
            "Output format: tex uses the LaTeX renderer and publishes a compiled PDF; md publishes clean Markdown.")]
    public CvOutputFormat OutputFormat { get; set; } = CvOutputFormat.Tex;

    [Option(
        "debug",
        Description =
            "Override --output-format and publish both clean and annotated Markdown without compiling a PDF.")]
    public bool Debug { get; set; }

    [Option("open", Description = "Select the generated artifact after a successful generation.")]
    public bool Open { get; set; }
}
