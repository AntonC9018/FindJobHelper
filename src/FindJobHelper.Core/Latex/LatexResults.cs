using System.Collections.Immutable;
using System.Text.RegularExpressions;
using FindJobHelper.Configuration;

namespace FindJobHelper.CVGeneration;

public enum LatexExecutionPhase
{
    HeightMeasurement,
    FinalRendering,
}

public readonly record struct LatexExecutableName(string Value);

public readonly record struct LatexTexFileName(string Value);

public readonly record struct LatexLanguageName(string Value);

public interface ILatexRequirement;

public sealed record ExecutableLatexRequirement(LatexExecutableName Name) : ILatexRequirement;

public sealed record TexFileLatexRequirement(LatexTexFileName FileName) : ILatexRequirement;

public sealed record FontLatexRequirement(
    LatexFontFamilyName FamilyName,
    bool IsManuallySpecified = false) : ILatexRequirement;

public sealed record BabelLanguageLatexRequirement(LatexLanguageName LanguageName) : ILatexRequirement;

public sealed record LatexExecutionOptions
{
    public static LatexExecutionOptions Empty { get; } = new([]);

    public LatexExecutionOptions(
        IEnumerable<ILatexRequirement> requirements,
        string? setupCommandHint = null)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        Requirements = requirements.ToImmutableArray();
        if (Requirements.Any(static requirement => requirement is null))
        {
            throw new ArgumentException(
                message: "LaTeX requirements cannot contain null.",
                paramName: nameof(requirements));
        }

        SetupCommandHint = string.IsNullOrWhiteSpace(setupCommandHint)
            ? null
            : setupCommandHint;
    }

    public ImmutableArray<ILatexRequirement> Requirements { get; }

    public string? SetupCommandHint { get; }
}

public sealed record IncompleteLatexInstallation : ICvMeasurementResult, ICvRenderResult, ILatexMeasurementRunResult
{
    public IncompleteLatexInstallation(
        ILatexRequirement missingRequirement,
        LatexExecutionPhase phase,
        string diagnostic,
        string diagnosticDirectory,
        LatexExecutionOptions executionOptions)
    {
        ArgumentNullException.ThrowIfNull(missingRequirement);

        ArgumentException.ThrowIfNullOrWhiteSpace(diagnostic);
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnosticDirectory);
        MissingRequirement = missingRequirement;
        Phase = phase;
        Diagnostic = diagnostic;
        DiagnosticDirectory = diagnosticDirectory;
        ArgumentNullException.ThrowIfNull(executionOptions);
        ExecutionOptions = executionOptions;
    }

    public ILatexRequirement MissingRequirement { get; }
    public LatexExecutionPhase Phase { get; }
    public string Diagnostic { get; }
    public string DiagnosticDirectory { get; }
    public LatexExecutionOptions ExecutionOptions { get; }
}

public sealed record LatexCompilationFailure(
    LatexExecutionPhase Phase,
    string Diagnostic,
    string DiagnosticDirectory,
    int? ExitCode,
    LatexExecutionOptions ExecutionOptions) : ICvMeasurementResult, ICvRenderResult, ILatexMeasurementRunResult;

public sealed record MeasurementDataFailure(string Diagnostic, string DiagnosticDirectory) : ICvMeasurementResult, ILatexMeasurementRunResult;

public interface ICvMeasurementResult;
public interface IMeasurementLayoutFailure : ICvMeasurementResult;

public sealed record FixedContentLayoutFailure : IMeasurementLayoutFailure;
public sealed record RequiredHeadingLayoutFailure(
    string Heading,
    string RejectionReason) : IMeasurementLayoutFailure;
public sealed record RequiredItemLayoutFailure(
    string ExperienceTitle,
    string ItemText,
    string RejectionReason) : IMeasurementLayoutFailure;
public sealed record SelectionCommitLayoutFailure(string Reason) : IMeasurementLayoutFailure;
public sealed record PredictedPageCountLayoutFailure(
    int ConfiguredPageCount,
    int PredictedPageCount) : IMeasurementLayoutFailure;
public sealed record PageLayoutUnderfillFailure(
    string ConfiguredPages,
    int FirstPage,
    int LastPage,
    ImmutableArray<Section> AssignedSections,
    int RequiredPageCount,
    int NaturallyOccupiedPageCount) : IMeasurementLayoutFailure;

public interface ICvRenderResult;
public interface IRenderLayoutFailure : ICvRenderResult;
public interface IRenderValidationFailure : ICvRenderResult;

public sealed record MetadataOverflowFailure : IRenderLayoutFailure, ILatexMeasurementRunResult;
public sealed record SectionOverflowFailure(string? Section) : IRenderLayoutFailure, ILatexMeasurementRunResult;
public sealed record EventOverflowFailure(string? Section, string? Event) : IRenderLayoutFailure, ILatexMeasurementRunResult;

public sealed record PageCountUnavailableFailure(int RequiredPageCount) : IRenderValidationFailure;
public sealed record PageCountMismatchFailure(int RequiredPageCount, int RenderedPageCount) : IRenderValidationFailure;
public sealed record PageLayoutMismatchFailure(string Details) : IRenderValidationFailure;
public sealed record MissingPdfFailure(string ExpectedPath) : IRenderValidationFailure;

public enum CvFailureDisposition
{
    General,
    Validation,
}

public sealed record CvFailurePresentation(string Message, CvFailureDisposition Disposition);

public static class CvFailurePresenter
{
    public static CvFailurePresentation Present(ICvMeasurementResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result switch
        {
        IncompleteLatexInstallation failure => General(Format(failure)),
        LatexCompilationFailure failure => General(Format(failure)),
        MeasurementDataFailure failure => General(
            $"LaTeX measurement data failed: {failure.Diagnostic} Diagnostics: {failure.DiagnosticDirectory}."),
        IMeasurementLayoutFailure failure => Validation(Format(failure)),
        CvMeasurementSnapshot => throw new InvalidOperationException("A successful CV measurement cannot be presented as a failure."),
        _ => throw Unsupported(result),
        };
    }

    public static CvFailurePresentation Present(ICvRenderResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result switch
        {
        IncompleteLatexInstallation failure => General(Format(failure)),
        LatexCompilationFailure failure => General(Format(failure)),
        IRenderLayoutFailure failure => Validation(Format(failure)),
        IRenderValidationFailure failure => Validation(Format(failure)),
        GeneratedCvArtifacts => throw new InvalidOperationException("A successful CV render cannot be presented as a failure."),
        _ => throw Unsupported(result),
        };
    }

    private static InvalidOperationException Unsupported(object value)
    {
        return UnsupportedResultImplementationException.UnsupportedResult(value);
    }

    private static CvFailurePresentation General(string message) =>
        new(message, CvFailureDisposition.General);

    private static CvFailurePresentation Validation(string message) =>
        new(message, CvFailureDisposition.Validation);

    private static string Format(IncompleteLatexInstallation failure)
    {
        if (failure.MissingRequirement is FontLatexRequirement { IsManuallySpecified: true } font)
        {
            return $"Manually specified LaTeX font is missing: “{font.FamilyName.Value}”.";
        }

        var requirement = failure.MissingRequirement switch
        {
            ExecutableLatexRequirement value => value.Name.Value,
            TexFileLatexRequirement value => value.FileName.Value,
            FontLatexRequirement value => value.FamilyName.Value,
            BabelLanguageLatexRequirement value => value.LanguageName.Value,
            _ => throw Unsupported(failure.MissingRequirement),
        };
        var phase = failure.Phase switch
        {
            LatexExecutionPhase.HeightMeasurement => "height measurement",
            LatexExecutionPhase.FinalRendering => "final rendering",
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure.Phase, null),
        };
        var guidance = failure.ExecutionOptions.SetupCommandHint is null
            ? "Make sure all LaTeX dependencies are installed, then retry."
            : $"Make sure all LaTeX dependencies are installed, run {failure.ExecutionOptions.SetupCommandHint}, then retry.";
        return $"Missing LaTeX requirement '{requirement}' during {phase}. {failure.Diagnostic} Diagnostics: {failure.DiagnosticDirectory}. {guidance}";
    }

    private static string Format(LatexCompilationFailure failure) =>
        $"LaTeX execution failed during {failure.Phase}: {failure.Diagnostic} Diagnostics: {failure.DiagnosticDirectory}.";

    private static string Format(IMeasurementLayoutFailure failure)
    {
        return failure switch
        {
            FixedContentLayoutFailure => CvMetadataOverflowException.ErrorMessage,
            RequiredHeadingLayoutFailure value =>
                new RequiredExperienceHeadingLayoutException(heading: value.Heading, rejectionReason: value.RejectionReason).Message,
            RequiredItemLayoutFailure value =>
                new RequiredExperienceItemLayoutException(
                    experienceTitle: value.ExperienceTitle,
                    itemText: value.ItemText,
                    rejectionReason: value.RejectionReason).Message,
            SelectionCommitLayoutFailure value => value.Reason,
            PredictedPageCountLayoutFailure value =>
                new PredictedPageCountMismatchException(
                    configuredPageCount: value.ConfiguredPageCount,
                    predictedPageCount: value.PredictedPageCount).Message,
            PageLayoutUnderfillFailure value => FormatPageLayoutUnderfill(value),
            _ => throw Unsupported(failure),
        };
    }

    private static string FormatPageLayoutUnderfill(PageLayoutUnderfillFailure failure)
    {
        var sections = string.Join(
            ", ",
            failure.AssignedSections.Select(static section => section.ToDisplayString()));
        return $"Explicit layout block {failure.ConfiguredPages} ({sections}) requires {failure.RequiredPageCount} page(s), but its selected section content naturally occupies {failure.NaturallyOccupiedPageCount} page(s). Explicit layouts are not padded with blank pages.";
    }

    private static string Format(IRenderLayoutFailure failure)
    {
        return failure switch
        {
            MetadataOverflowFailure => CvMetadataOverflowException.ErrorMessage,
            SectionOverflowFailure value => new CvSectionPageOverflowException(value.Section).Message,
            EventOverflowFailure value => new CvEventPageOverflowException(sectionLabel: value.Section, eventLabel: value.Event).Message,
            _ => throw Unsupported(failure),
        };
    }

    private static string Format(IRenderValidationFailure failure)
    {
        return failure switch
        {
            PageCountUnavailableFailure value => new RenderedPageCountUnavailableException(value.RequiredPageCount).Message,
            PageCountMismatchFailure value => new RenderedPageCountMismatchException(configuredPageCount: value.RequiredPageCount, renderedPageCount: value.RenderedPageCount).Message,
            PageLayoutMismatchFailure value => new RenderedPageLayoutMismatchException(value.Details).Message,
            MissingPdfFailure => new CvPdfNotProducedException().Message,
            _ => throw Unsupported(failure),
        };
    }
}

internal static partial class LatexFailureClassifier
{
    [GeneratedRegex(@"(?m)^! LaTeX Error: File [`']([^`']+)[`'] not found\.", RegexOptions.CultureInvariant)]
    private static partial Regex MissingTexFileRegex();

    [GeneratedRegex("""(?im)(?:fontspec error:[\s\S]{0,500}?the font|the font)\s*[`"']([^`"']+)[`"']\s*(?:cannot|could not) be found""", RegexOptions.CultureInvariant)]
    private static partial Regex MissingFontRegex();

    [GeneratedRegex(@"(?im)(?:!?\s*package babel error:.*(?:unknown option|language definition file)\s*[`']([^`']+)[`']|unknown language [`']([^`']+)[`'])", RegexOptions.CultureInvariant)]
    private static partial Regex MissingBabelLanguageRegex();

    [GeneratedRegex(@"(?m)^!.*$|(?m)^.+:\d+:.*$", RegexOptions.CultureInvariant)]
    private static partial Regex FatalDiagnosticRegex();

    public static IncompleteLatexInstallation? ClassifyLaunchFailure(
        string executableName,
        LatexExecutionPhase phase,
        Exception exception,
        string diagnosticDirectory,
        LatexExecutionOptions options)
    {
        var normalizedExecutableName = Path.GetFileNameWithoutExtension(executableName);
        var requirement = options.Requirements.FirstOrDefault(
            requirement => MatchesExecutable(requirement, normalizedExecutableName));
        if (requirement is null)
        {
            return null;
        }

        return new(
            requirement,
            phase,
            diagnostic: exception.Message,
            diagnosticDirectory: diagnosticDirectory,
            options);

        static bool MatchesExecutable(
            ILatexRequirement requirement,
            string normalizedExecutableName)
        {
            if (requirement is not ExecutableLatexRequirement executable)
            {
                return false;
            }

            var configuredName = Path.GetFileNameWithoutExtension(executable.Name.Value);
            if (string.Equals(
                    configuredName,
                    normalizedExecutableName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }
    }

    public static IncompleteLatexInstallation? ClassifyLog(
        string log,
        LatexExecutionPhase phase,
        string diagnosticDirectory,
        LatexExecutionOptions options)
    {
        ArgumentNullException.ThrowIfNull(log);
        var missingTexFileRegex = MissingTexFileRegex();
        var missingBabelLanguageRegex = MissingBabelLanguageRegex();
        var rules = new LatexLogRequirementRule[]
        {
            new(
                missingTexFileRegex,
                static match => match.Groups[1].Value,
                MatchesTexFile),
            new(
                missingBabelLanguageRegex,
                GetBabelLanguage,
                MatchesBabelLanguage),
        };
        var candidates = rules
            .SelectMany(rule => rule.FindMatches(log, options.Requirements))
            .Concat(FindFirstMissingFont(log, options.Requirements))
            .OrderBy(static candidate => candidate.Index)
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }

        var first = candidates[0];

        return new(
            first.Requirement,
            phase,
            diagnostic: first.Diagnostic,
            diagnosticDirectory: diagnosticDirectory,
            options);

        static string GetBabelLanguage(Match match)
        {
            var group = match.Groups[1].Success
                ? match.Groups[1]
                : match.Groups[2];
            return group.Value;
        }

        static bool MatchesTexFile(ILatexRequirement requirement, string value)
        {
            if (requirement is not TexFileLatexRequirement file)
            {
                return false;
            }

            if (string.Equals(
                    file.FileName.Value,
                    value,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        static bool MatchesBabelLanguage(ILatexRequirement requirement, string value)
        {
            if (requirement is not BabelLanguageLatexRequirement language)
            {
                return false;
            }

            if (string.Equals(
                    language.LanguageName.Value,
                    value,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

    }

    private static IEnumerable<LatexLogRequirementMatch> FindFirstMissingFont(
        string log,
        IEnumerable<ILatexRequirement> requirements)
    {
        var match = MissingFontRegex().Match(log);
        if (!match.Success)
        {
            yield break;
        }

        var familyName = match.Groups[1].Value;
        var requirement = requirements
            .OfType<FontLatexRequirement>()
            .Where(font => string.Equals(
                font.FamilyName.Value,
                familyName,
                StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static font => font.IsManuallySpecified)
            .FirstOrDefault();
        if (requirement is not null)
        {
            yield return new(match.Index, requirement, match.Value.Trim());
        }
    }

    public static string FirstDiagnostic(string log, string fallback)
    {
        var match = FatalDiagnosticRegex().Match(log);
        if (match.Success)
        {
            return match.Value.Trim();
        }

        return fallback;
    }
}

internal sealed class UnsupportedResultImplementationException : InvalidOperationException
{
    private UnsupportedResultImplementationException(
        Type resultType,
        string message)
        : base(message)
    {
        ResultType = resultType;
    }

    public Type ResultType { get; }

    public static UnsupportedResultImplementationException UnsupportedResult(object value)
    {
        var resultType = value.GetType();
        var message = $"Unsupported result implementation '{resultType.FullName}'.";
        return new(resultType: resultType, message: message);
    }

    public static UnsupportedResultImplementationException UnsupportedMeasurementRunnerResult(object value)
    {
        var resultType = value.GetType();
        var message = $"Unsupported measurement runner result implementation '{resultType.FullName}'.";
        return new(resultType: resultType, message: message);
    }
}

internal sealed record LatexLogRequirementMatch(
    int Index,
    ILatexRequirement Requirement,
    string Diagnostic);

internal sealed class LatexLogRequirementRule(
    Regex pattern,
    Func<Match, string> readIdentifier,
    Func<ILatexRequirement, string, bool> matchesRequirement)
{
    public IEnumerable<LatexLogRequirementMatch> FindMatches(
        string log,
        IEnumerable<ILatexRequirement> requirements)
    {
        foreach (Match match in pattern.Matches(log))
        {
            var identifier = readIdentifier(match);
            var requirement = requirements.FirstOrDefault(
                item => matchesRequirement(item, identifier));
            if (requirement is not null)
            {
                yield return new(
                    match.Index,
                    requirement,
                    match.Value.Trim());
            }
        }
    }
}
