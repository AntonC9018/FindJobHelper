using FindJobHelper.Configuration;
using FindJobHelper.Core;
using FindJobHelper.CVGeneration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FindJobHelper.Generation;

public sealed record ExperienceQueryPipelineRequest
{
    public required string ExperienceDatabasePath { get; init; }

    public required ExperienceQueryRequest Query { get; init; }
}

public sealed record ExperienceTracePipelineRequest
{
    public required CvSelectionConfiguration Config { get; init; }

    public required string ExperienceDatabasePath { get; init; }

    public string? WorkspaceConfigPath { get; init; }

    public ExperienceSelectionTraceFilter? Filter { get; init; }

    /// <summary>
    /// When <see langword="true"/>, skips XeLaTeX height measurement and traces
    /// tag scoring, MMR ranking, exclusion sets, and item budgets only.
    /// </summary>
    public bool SkipLayout { get; init; }

    public string? TemplatePath { get; init; }

    public string? LatexBinDirectory { get; init; }

    public LatexFontConfigurationValues? Fonts { get; init; }

    public PersonalInfoOptions? PersonalInfo { get; init; }
}

public sealed record ExperienceTracePipelineResult
{
    public bool Success => Failure is null;

    public ExperienceSelectionTrace? Trace { get; init; }

    public CvFailurePresentation? Failure { get; init; }
}

public static class ExperienceQueryPipeline
{
    public static ExperienceQueryResult Query(
        ExperienceQueryPipelineRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Query);
        cancellationToken.ThrowIfCancellationRequested();

        using var loadedProvider = ExperienceDatabaseProviderLoader.Load(
            request.ExperienceDatabasePath);
        var providerResult = loadedProvider.Result;
        return ExperienceQueryEngine.Execute(
            database: providerResult.ExperienceDatabase,
            tagsDatabase: providerResult.TagsDatabase,
            request: request.Query,
            cancellationToken: cancellationToken);
    }

    public static async Task<ExperienceTracePipelineResult> TraceAsync(
        ExperienceTracePipelineRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Config);
        cancellationToken.ThrowIfCancellationRequested();

        using var loadedProvider = ExperienceDatabaseProviderLoader.Load(
            request.ExperienceDatabasePath);
        var providerResult = loadedProvider.Result;
        var configuredSearch = request.Config.BuildSearch(providerResult.TagsDatabase);

        ExperienceSelectionTrace rawTrace;
        if (request.SkipLayout)
        {
            rawTrace = configuredSearch.RunTraceWithoutLayout(
                database: providerResult.ExperienceDatabase,
                progress: NoOpProgressReporter.Instance,
                cancellationToken: cancellationToken);
        }
        else
        {
            var layoutOutcome = await RunWithLayoutAsync(
                request: request,
                loadedProvider: loadedProvider,
                configuredSearch: configuredSearch,
                cancellationToken: cancellationToken);
            if (layoutOutcome.Failure is not null)
            {
                return layoutOutcome;
            }

            rawTrace = layoutOutcome.Trace!;
        }

        var filteredTrace = request.Filter is null
            ? rawTrace
            : rawTrace.Filter(
                filter: request.Filter,
                tagsDatabase: providerResult.TagsDatabase);

        return new ExperienceTracePipelineResult
        {
            Trace = filteredTrace,
        };
    }

    private static async Task<ExperienceTracePipelineResult> RunWithLayoutAsync(
        ExperienceTracePipelineRequest request,
        LoadedExperienceDatabaseProvider loadedProvider,
        ConfiguredCvSearch configuredSearch,
        CancellationToken cancellationToken)
    {
        var providerResult = loadedProvider.Result;
        var templatePath = CvGenerationPipeline.ResolveTemplatePath(request.TemplatePath);
        var latexExecutables = LatexBinaryDirectoryResolver.Resolve(request.LatexBinDirectory);
        var fontConfiguration = CvGenerationPipeline.ResolveFonts(request.Fonts);
        var latexExecutionOptions = CvGenerationPipeline.CreateLatexExecutionOptions(fontConfiguration);

        await using var serviceProvider = await CvGenerationAppConfiguration.CreateApp(
            userSecretsId: loadedProvider.UserSecretsId,
            workspaceConfigPath: request.WorkspaceConfigPath,
            latexExecutables.Paths,
            cancellationToken);
        var personalInfo = request.PersonalInfo is { } providedPersonalInfo
            ? CvGenerationPipeline.ClonePersonalInfo(providedPersonalInfo)
            : serviceProvider.GetRequiredService<IOptions<PersonalInfoOptions>>().Value;
        var baseModel = CvGenerationPipeline.CreateBaseCvDataModel(
            configuration: request.Config,
            personalInfo: personalInfo,
            isMaster: false);

        var measurementService = serviceProvider.GetRequiredService<LatexMeasurementService>();
        var measurementResult = await measurementService.MeasureAsync(
            providerResult.ExperienceDatabase,
            baseModel,
            templatePath,
            NoOpProgressReporter.Instance,
            fontConfiguration.Options,
            latexExecutionOptions,
            cancellationToken);
        if (measurementResult is not CvMeasurementSnapshot measurementSnapshot)
        {
            var failure = CvFailurePresenter.Present(measurementResult);
            return new ExperienceTracePipelineResult
            {
                Failure = failure,
            };
        }

        var trace = configuredSearch.RunTrace(
            database: providerResult.ExperienceDatabase,
            measurements: measurementSnapshot,
            progress: NoOpProgressReporter.Instance,
            cancellationToken: cancellationToken);
        return new ExperienceTracePipelineResult
        {
            Trace = trace,
        };
    }
}
