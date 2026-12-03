using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class LatexFailureClassifierTests
{
    private static readonly LatexExecutionOptions Options = new(
        [
            new ExecutableLatexRequirement(new("xelatex")),
            new ExecutableLatexRequirement(new("latexmk")),
            new TexFileLatexRequirement(new("needspace.sty")),
            new FontLatexRequirement(new("Liberation Serif")),
            new BabelLanguageLatexRequirement(new("romanian")),
        ],
        "./scripts/setup-latex.sh");

    [Theory]
    [InlineData("xelatex", LatexExecutionPhase.HeightMeasurement)]
    [InlineData("latexmk", LatexExecutionPhase.FinalRendering)]
    public void LaunchFailureIdentifiesDeclaredExecutable(
        string executable,
        LatexExecutionPhase phase)
    {
        var launchException = new MissingExecutableTestException(executable);
        var result = LatexFailureClassifier.ClassifyLaunchFailure(
            executableName: executable,
            phase,
            launchException,
            diagnosticDirectory: "/diagnostics",
            Options);

        var failure = Assert.IsType<IncompleteLatexInstallation>(result);
        var requirement = Assert.IsType<ExecutableLatexRequirement>(
            failure.MissingRequirement);
        Assert.Equal(expected: executable, actual: requirement.Name.Value);
        Assert.Equal(expected: phase, actual: failure.Phase);
        Assert.Equal(expected: "/diagnostics", actual: failure.DiagnosticDirectory);
        var presentation = CvFailurePresenter.Present((ICvMeasurementResult) failure);
        Assert.EndsWith(
            expectedEndString: "Make sure all LaTeX dependencies are installed, run ./scripts/setup-latex.sh, then retry.",
            actualString: presentation.Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "! LaTeX Error: File `needspace.sty' not found.",
        typeof(TexFileLatexRequirement))]
    [InlineData(
        "Package fontspec Error:\nThe font \"Liberation Serif\" cannot be found.",
        typeof(FontLatexRequirement))]
    [InlineData(
        "! Package babel Error: Unknown option 'romanian'.",
        typeof(BabelLanguageLatexRequirement))]
    public void LogClassificationRecognizesDeclaredResource(
        string log,
        Type expectedRequirementType)
    {
        foreach (var phase in Enum.GetValues<LatexExecutionPhase>())
        {
            var failure = LatexFailureClassifier.ClassifyLog(
                log: log,
                phase,
                diagnosticDirectory: "/diagnostics",
                Options);

            Assert.NotNull(failure);
            Assert.IsType(expectedRequirementType, failure.MissingRequirement);
            Assert.False(string.IsNullOrWhiteSpace(failure.Diagnostic));
        }
    }

    [Theory]
    [InlineData("! An unknown catastrophic TeX failure.")]
    [InlineData("Package fontspec Warning: Font shape unavailable; substituting.")]
    public void UnknownFailuresAndWarningsAreNotSetupFailures(string log)
    {
        Assert.Null(LatexFailureClassifier.ClassifyLog(
            log: log,
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            Options));
    }

    [Theory]
    [InlineData("Custom Main")]
    [InlineData("Custom Sans")]
    [InlineData("Custom Mono")]
    public void ManuallySpecifiedMissingFontHasFocusedPresentation(string familyName)
    {
        var options = new LatexExecutionOptions([
            new FontLatexRequirement(new(familyName), IsManuallySpecified: true),
        ]);

        var failure = LatexFailureClassifier.ClassifyLog(
            log: $"Package fontspec Error:\nThe font \"{familyName}\" cannot be found.",
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            options);

        var expectedMessage = $"Manually specified LaTeX font is missing: “{familyName}”.";
        var presentation = CvFailurePresenter.Present((ICvRenderResult) failure!);
        Assert.Equal(expected: expectedMessage, actual: presentation.Message);
    }

    [Fact]
    public void DuplicateMissingFontPrefersManuallySpecifiedRequirement()
    {
        var options = new LatexExecutionOptions([
            new FontLatexRequirement(new("Liberation Serif")),
            new FontLatexRequirement(new("liberation serif"), IsManuallySpecified: true),
        ]);

        var failure = LatexFailureClassifier.ClassifyLog(
            log: "Package fontspec Error:\nThe font \"Liberation Serif\" cannot be found.",
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            options);

        var presentation = CvFailurePresenter.Present((ICvRenderResult) failure!);
        Assert.Equal(
            expected: "Manually specified LaTeX font is missing: “liberation serif”.",
            actual: presentation.Message);
    }

    [Fact]
    public void DefaultMissingFontRetainsInstallationPresentation()
    {
        var failure = LatexFailureClassifier.ClassifyLog(
            log: "Package fontspec Error:\nThe font \"Liberation Serif\" cannot be found.",
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            Options);

        var message = CvFailurePresenter.Present((ICvRenderResult) failure!).Message;
        Assert.StartsWith(
            expectedStartString: "Missing LaTeX requirement 'Liberation Serif' during final rendering.",
            actualString: message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyFirstMissingFontCanBeClassified()
    {
        var options = new LatexExecutionOptions([
            new FontLatexRequirement(new("Manual Font"), IsManuallySpecified: true),
        ]);
        var log = "Package fontspec Error: The font \"Unmatched Font\" cannot be found.\n"
            + "Package fontspec Error: The font \"Manual Font\" cannot be found.";

        Assert.Null(LatexFailureClassifier.ClassifyLog(
            log: log,
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            options));
    }

    [Theory]
    [InlineData("! Undefined control sequence.\n! LaTeX Error: File `needspace.sty' not found.")]
    [InlineData("! FJH_EVENT_PAGE_OVERFLOW: WorkExperience / 1\n! LaTeX Error: File `needspace.sty' not found.")]
    public void DeclaredInstallationFailureHasPriorityOverOtherDiagnostics(string log)
    {
        var failure = LatexFailureClassifier.ClassifyLog(
            log: log,
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            Options);

        Assert.IsType<TexFileLatexRequirement>(failure!.MissingRequirement);
    }

    [Fact]
    public void FirstCausalMissingRequirementWinsOverLaterOverflow()
    {
        var failure = LatexFailureClassifier.ClassifyLog(
            log: "! LaTeX Error: File `needspace.sty' not found.\n! FJH_EVENT_PAGE_OVERFLOW: WorkExperience / 1",
            LatexExecutionPhase.FinalRendering,
            diagnosticDirectory: "/diagnostics",
            Options);

        Assert.IsType<TexFileLatexRequirement>(failure!.MissingRequirement);
    }

    [Fact]
    public void UndeclaredResourceIsNotASetupFailure()
    {
        Assert.Null(LatexFailureClassifier.ClassifyLog(
            log: "! LaTeX Error: File `undeclared.sty' not found.",
            LatexExecutionPhase.HeightMeasurement,
            diagnosticDirectory: "/diagnostics",
            Options));
    }

    [Fact]
    public void MessageWithoutHintUsesTheShortGuidance()
    {
        var options = new LatexExecutionOptions([
            new TexFileLatexRequirement(new("needspace.sty")),
        ]);
        var failure = LatexFailureClassifier.ClassifyLog(
            log: "! LaTeX Error: File `needspace.sty' not found.",
            LatexExecutionPhase.HeightMeasurement,
            diagnosticDirectory: "/diagnostics",
            options);

        var presentation = CvFailurePresenter.Present((ICvMeasurementResult) failure!);
        Assert.EndsWith(
            expectedEndString: "Make sure all LaTeX dependencies are installed, then retry.",
            actualString: presentation.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownRequirementIsRejectedAtConsumptionBoundary()
    {
        ILatexRequirement requirement = new UnsupportedRequirement();

        Assert.Throws<UnsupportedLatexRequirementTestException>(() => Describe(requirement));

        static string Describe(ILatexRequirement value)
        {
            return value switch
            {
                ExecutableLatexRequirement executable => executable.Name.Value,
                TexFileLatexRequirement file => file.FileName.Value,
                FontLatexRequirement font => font.FamilyName.Value,
                BabelLanguageLatexRequirement language => language.LanguageName.Value,
                _ => throw new UnsupportedLatexRequirementTestException(value.GetType()),
            };
        }
    }

    [Fact]
    public async Task MeasurementLaunchFailureRetainsItsDiagnosticDirectory()
    {
        var runner = new XeLatexMeasurementRunnerBuilder()
            .WithExecutables(new LatexExecutablePaths(
                Latexmk: "unused-latexmk",
                XeLatex: "missing-xelatex.exe"))
            .Build();
        var request = CreateMeasurementRequest();
        var executionOptions = new LatexExecutionOptions(
            [new ExecutableLatexRequirement(new("missing-xelatex"))],
            "setup");
        var runRequest = new LatexMeasurementRunRequest(
            TemplatePath: "template.tex",
            Requests: [request],
            FontOptions: LatexFontOptions.Default,
            Options: executionOptions);
        var result = await runner.MeasureAsync(
            runRequest,
            NoOpProgressReporter.Instance,
            CancellationToken.None);

        var failure = Assert.IsType<IncompleteLatexInstallation>(result);
        try
        {
            Assert.True(Directory.Exists(failure.DiagnosticDirectory));
            var measurementTexPath = Path.Combine(failure.DiagnosticDirectory, "measurement.tex");
            Assert.True(File.Exists(measurementTexPath));
        }
        finally
        {
            Directory.Delete(failure.DiagnosticDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task CancelledMeasurementDeletesItsWorkingDirectory()
    {
        var workingDirectoryName = $"fjh-cancel-cleanup-{Guid.NewGuid():N}";
        var workingDirectory = Path.Combine(Path.GetTempPath(), workingDirectoryName);
        var runner = new XeLatexMeasurementRunnerBuilder()
            .WithExecutables(new LatexExecutablePaths(
                Latexmk: "unused-latexmk",
                XeLatex: "unused-xelatex"))
            .WithWorkingDirectoryFactory(() => workingDirectory)
            .Build();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var request = CreateMeasurementRequest();
        var runRequest = new LatexMeasurementRunRequest(
            TemplatePath: "template.tex",
            Requests: [request],
            FontOptions: LatexFontOptions.Default,
            Options: Options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.MeasureAsync(
            runRequest,
            NoOpProgressReporter.Instance,
            cancellation.Token));

        Assert.False(Directory.Exists(workingDirectory));
    }

    private static LatexMeasurementRequest CreateMeasurementRequest()
    {
        var correlationId = new MeasurementCorrelationId(1);
        var cacheKey = new LatexMeasurementCacheKey(
            1,
            LatexMeasurementKind.ExperienceItem,
            new string('0', 64));
        return new(correlationId, cacheKey, "text", LatexMeasurementMode.Box);
    }

    private sealed class UnsupportedRequirement : ILatexRequirement;

    private sealed class MissingExecutableTestException(string executableName)
        : FileNotFoundException($"Cannot start {executableName}.")
    {
        public string ExecutableName { get; } = executableName;
    }

    private sealed class UnsupportedLatexRequirementTestException(Type requirementType)
        : InvalidOperationException($"Unsupported requirement '{requirementType.FullName}'.")
    {
        public Type RequirementType { get; } = requirementType;
    }
}
