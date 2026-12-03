using FindJobHelper.Configuration;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class CvFailurePresenterTests
{
    [Fact]
    public void InstallationFailureUsesCompleteFactsAndGeneralDisposition()
    {
        var needspaceRequirement = new TexFileLatexRequirement(new("needspace.sty"));
        var options = new LatexExecutionOptions(
            [needspaceRequirement],
            "./scripts/setup-latex.sh");
        var failure = new IncompleteLatexInstallation(
            needspaceRequirement,
            LatexExecutionPhase.FinalRendering,
            diagnostic: "missing file",
            diagnosticDirectory: "/diagnostics",
            options);

        var presentation = CvFailurePresenter.Present((ICvRenderResult) failure);

        Assert.Same(expected: options, actual: failure.ExecutionOptions);
        Assert.Equal(expected: CvFailureDisposition.General, actual: presentation.Disposition);
        Assert.Contains(expectedSubstring: "needspace.sty", actualString: presentation.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "./scripts/setup-latex.sh", actualString: presentation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderLayoutFailureUsesFactsAndValidationDisposition()
    {
        ICvRenderResult result = new EventOverflowFailure(
            Section: "Work Experience",
            Event: "Large event");

        var presentation = CvFailurePresenter.Present(result);

        Assert.Equal(expected: CvFailureDisposition.Validation, actual: presentation.Disposition);
        Assert.Equal(
            expected: "CV event 'Large event' in section 'Work Experience' exceeds the usable height of a fresh page.",
            actual: presentation.Message);
    }

    [Fact]
    public void SuccessNullAndUnsupportedImplementationsAreInvariantViolations()
    {
        ICvMeasurementResult successfulMeasurement = CvMeasurementSnapshot.CreateFrozen(
            experienceItems: new Dictionary<ExperienceItemId, LatexHeight>(),
            experienceHeadings: new Dictionary<ExperienceListId, LatexHeight>(),
            experienceChrome: new Dictionary<ExperienceListId, LatexHeight>(),
            currentPageCompleteSections: new Dictionary<Section, LatexHeight>(),
            currentPageSectionChrome: new Dictionary<Section, LatexHeight>(),
            freshPageSectionChrome: new Dictionary<Section, LatexHeight>(),
            currentPageSplitSectionStart: new Dictionary<Section, LatexHeight>(),
            freshPageSplitSectionStart: new Dictionary<Section, LatexHeight>(),
            splitSectionEnd: LatexHeight.Zero,
            freshPageContinuation: LatexHeight.Zero,
            currentPageExplicitStaticSections: new Dictionary<Section, LatexHeight>(),
            freshPageExplicitStaticSections: new Dictionary<Section, LatexHeight>(),
            documentHeader: LatexHeight.Zero,
            documentFooter: LatexHeight.Zero,
            usablePageHeight: LatexHeight.Zero);
        ICvRenderResult successfulRender = new GeneratedCvArtifacts("cv.pdf");

        Assert.Throws<ArgumentNullException>(() => CvFailurePresenter.Present((ICvMeasurementResult) null!));
        Assert.Throws<ArgumentNullException>(() => CvFailurePresenter.Present((ICvRenderResult) null!));
        var unsupportedMeasurementException = Assert.Throws<UnsupportedResultImplementationException>(
            () => CvFailurePresenter.Present(new UnsupportedMeasurementResult()));
        Assert.Contains(
            typeof(UnsupportedMeasurementResult).FullName!,
            unsupportedMeasurementException.Message,
            StringComparison.Ordinal);
        var unsupportedRenderException = Assert.Throws<UnsupportedResultImplementationException>(
            () => CvFailurePresenter.Present(new UnsupportedRenderResult()));
        Assert.Contains(
            typeof(UnsupportedRenderResult).FullName!,
            unsupportedRenderException.Message,
            StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => CvFailurePresenter.Present(successfulMeasurement));
        Assert.Throws<InvalidOperationException>(() => CvFailurePresenter.Present(successfulRender));
    }

    private sealed class UnsupportedMeasurementResult : ICvMeasurementResult;
    private sealed class UnsupportedRenderResult : ICvRenderResult;
}
