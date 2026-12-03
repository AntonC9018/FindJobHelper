using CodegenCS;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class CvRendererProgressTests
{
    [Fact]
    public void Markdown_CreditsEmptyConfiguredSectionsAndLeavesDiskWriteUnit()
    {
        var model = CreateEmptyModel();
        model.SectionOrder =
        [
            Section.WorkExperience,
            Section.PersonalProjects,
            Section.Languages,
        ];
        var progress = new ProgressTestReporter();
        using var writer = CreateWriter();

        CvMarkdownRenderer.Render(
            model,
            CvMarkdownRenderMode.Clean,
            progress,
            writer);

        Assert.Equal(expected: 8, actual: CvMarkdownRenderer.GetWorkUnitCount(model));
        Assert.Equal(expected: 7, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(expected: 8, actual: progress.Last.TotalWorkUnits);
        Assert.Equal(
            expected: 3,
            actual: progress.Reports.Count(static report =>
                report.Detail == "Creating Markdown files — section"));

        progress.Report(new(CompletedWorkUnits: 8, TotalWorkUnits: 8, "Creating Markdown files"));
        Assert.Equal(
            expected: new ProgressReport(CompletedWorkUnits: 8, TotalWorkUnits: 8, "Creating Markdown files"),
            actual: progress.Last);
    }

    [Fact]
    public void DebugMarkdown_TwoFilesSpanOneCombinedProgressTask()
    {
        var model = CreateEmptyModel();
        model.SectionOrder = [Section.WorkExperience];
        var perFileWork = CvMarkdownRenderer.GetWorkUnitCount(model);
        var totalWork = perFileWork * 2;
        var aggregate = new ProgressTestReporter();

        for (var fileIndex = 0; fileIndex < 2; fileIndex++)
        {
            var fileProgress = new ProgressRangeReporter(
                aggregate,
                offset: fileIndex * perFileWork,
                length: perFileWork,
                targetTotal: totalWork);
            using var writer = CreateWriter();
            var renderMode = fileIndex == 0
                ? CvMarkdownRenderMode.Clean
                : CvMarkdownRenderMode.Annotated;
            CvMarkdownRenderer.Render(
                model,
                renderMode,
                fileProgress,
                writer);
            fileProgress.Report(new(
                CompletedWorkUnits: perFileWork,
                TotalWorkUnits: perFileWork,
                "Creating Markdown files"));
        }

        Assert.Equal(expected: totalWork, actual: aggregate.Last.CompletedWorkUnits);
        Assert.Equal(expected: totalWork, actual: aggregate.Last.TotalWorkUnits);
        Assert.Contains(
            aggregate.Reports,
            report => report.CompletedWorkUnits == perFileWork);
    }

    [Fact]
    public void TexWorkTotal_UsesConfiguredAndExplicitLayoutOccurrences()
    {
        var model = CreateEmptyModel();
        model.SectionOrder =
        [
            Section.Languages,
            Section.WorkExperience,
            Section.PersonalProjects,
        ];
        var explicitLayout = new CvPageLayout([
            new(firstPage: 1, lastPage: 1, [Section.Languages]),
            new(
                firstPage: 2,
                lastPage: 2,
                [Section.WorkExperience, Section.PersonalProjects]),
        ]);

        Assert.Equal(expected: 6, actual: CvTemplate.GetTexWorkUnitCount(model, layout: null));
        Assert.Equal(expected: 6, actual: CvTemplate.GetTexWorkUnitCount(model, explicitLayout));
    }

    [Fact]
    public void ProductionEventRendering_RegistersMarkersAroundEveryExperienceBullet()
    {
        var startDate = new OptionalDateParts(2024);
        var endDate = new OptionalDateParts(2025);
        var @event = new Event
        {
            Title = "Marker example",
            Place = Place.Personal,
            DateRange = DateRange.Completed(start: startDate, end: endDate),
            SubItems =
            [
                CreateSubEvent(new PlainText
                {
                Text = "First bullet"
                }),
                CreateSubEvent(new PlainText
                {
                Text = "Second bullet"
                }),
            ],
        };
        var builder = new LatexRenderProgressBuilder();

        var rendered = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderEvent(
                @event,
                "Work Experience",
                builder));
        var plan = builder.Build();

        Assert.Equal(expected: 2, actual: plan.Bullets.Length);
        foreach (var bullet in plan.Bullets)
        {
            Assert.Contains(
                expectedSubstring: LatexProgressMarkerProtocol.RenderTypeout(
                    LatexProgressMarkerEvent.Started,
                    bullet.MarkerId),
                actualString: rendered,
                StringComparison.Ordinal);
            Assert.Contains(
                expectedSubstring: LatexProgressMarkerProtocol.RenderTypeout(
                    LatexProgressMarkerEvent.Completed,
                    bullet.MarkerId),
                actualString: rendered,
                StringComparison.Ordinal);
        }
        Assert.Equal(
            expected: 7,
            actual: CvTemplate.GetPdfWorkUnitCount(plan.Bullets.Length));

        var measurementFragment = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderEvent(@event));
        Assert.DoesNotContain(
            expectedSubstring: "FJH_PROGRESS_",
            actualString: measurementFragment,
            StringComparison.Ordinal);
    }

    private static SubEvent CreateSubEvent(IRichTextNode text) =>
        new(text, new());

    private static CvDataModel CreateEmptyModel()
    {
        return new()
        {
            Name = new(First: "First", Last: "Last"),
            Profession = new("Developer"),
            CategorizedInfoLists = [],
            CategorizedInfos = [],
        };
    }

    private static CodegenTextWriter CreateWriter()
    {
        return new()
        {
            NewLine = "\n",
            PreserveNonWhitespaceIndentBehavior =
                CodegenTextWriter.PreserveNonWhitespaceIndentBehaviorType
                    .PreservePosition,
        };
    }
}
