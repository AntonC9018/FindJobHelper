using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class LatexmkProgressParserTests
{
    [Fact]
    public void NormalTwoPlusOnePasses_ReportExpectedMilestones()
    {
        var progress = new ProgressTestReporter();
        var parser = new LatexmkProgressParser(progress);

        parser.ParseLine("Run number 1 of rule 'xelatex'");
        parser.ParseLine("Output written on main.xdv (1 page, 123 bytes).");
        parser.ParseLine("Run number 2 of rule 'xelatex'");
        parser.ParseLine("Output written on main.xdv (1 page, 456 bytes).");
        parser.ParseLine("Run number 1 of rule 'xdvipdfmx'");

        Assert.Equal(expected: 2, actual: parser.StartedXeLatexPassCount);
        Assert.Equal(expected: 1, actual: parser.StartedPdfConversionPassCount);
        Assert.Contains(
            progress.Reports,
            static report => HasProgress(report, completedWorkUnits: 1));
        Assert.Contains(
            progress.Reports,
            static report => HasProgress(report, completedWorkUnits: 2));
        Assert.DoesNotContain(
            progress.Reports,
            static report => report.CompletedWorkUnits == 3);

        static bool HasProgress(ProgressReport report, double completedWorkUnits)
        {
            if (report.CompletedWorkUnits != completedWorkUnits)
            {
                return false;
            }

            if (report.TotalWorkUnits != 3)
            {
                return false;
            }

            return true;
        }

        parser.CompleteConversionAndValidation();

        Assert.Equal(expected: new ProgressReport(CompletedWorkUnits: 3, TotalWorkUnits: 3, "Rendering PDF"), actual: progress.Last);
    }

    [Fact]
    public void AdditionalPasses_KeepMilestoneAndUpdateRetainedWarning()
    {
        var progress = new ProgressTestReporter();
        var parser = new LatexmkProgressParser(progress);
        parser.ParseLine("Run number 1 of rule 'xelatex'");
        parser.ParseLine("Output written on main.xdv");
        parser.ParseLine("Run number 2 of rule 'xelatex'");
        parser.ParseLine("Output written on main.xdv");

        parser.ParseLine("Run number 3 of rule 'xelatex'");
        Assert.Equal(expected: 2, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(
            expected: "Rendering PDF — taking longer than expected: " +
            "XeLaTeX pass 3; expected 2",
            actual: progress.Last.Detail);
        parser.ParseLine("Output written on main.xdv");
        Assert.Equal(expected: 2, actual: progress.Last.CompletedWorkUnits);

        parser.ParseLine("Run number 2 of rule 'xdvipdfmx'");
        Assert.Equal(expected: 2, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(
            expected: "Rendering PDF — taking longer than expected: " +
            "xdvipdfmx pass 2; expected 1",
            actual: progress.Last.Detail);

        parser.CompleteConversionAndValidation();

        Assert.Equal(expected: 3, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(
            expected: "Rendering PDF — taking longer than expected: " +
            "xdvipdfmx pass 2; expected 1",
            actual: progress.Last.Detail);
    }

    [Fact]
    public void MalformedAndUnrelatedOutput_IsIgnored()
    {
        var progress = new ProgressTestReporter();
        var parser = new LatexmkProgressParser(progress);

        parser.ParseLine("Run number nope of rule 'xelatex'");
        parser.ParseLine("Run number 1 of rule 'pdflatex'");
        parser.ParseLine("Output written on main.pdf");
        parser.ParseLine("Output written on main.xdv");

        Assert.Single(progress.Reports);
        Assert.Equal(expected: 0, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(expected: 0, actual: parser.StartedXeLatexPassCount);
        Assert.Equal(expected: 0, actual: parser.StartedPdfConversionPassCount);
    }

    [Fact]
    public void CompilationFailure_DoesNotCreditConversionOrValidation()
    {
        var progress = new ProgressTestReporter();
        var parser = new LatexmkProgressParser(progress);
        parser.ParseLine("Run number 1 of rule 'xelatex'");
        parser.ParseLine("Output written on main.xdv");
        parser.ParseLine("Run number 2 of rule 'xelatex'");
        parser.ParseLine("! Undefined control sequence.");

        Assert.Equal(expected: 1, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(expected: 3, actual: progress.Last.TotalWorkUnits);
    }

    [Fact]
    public void BulletMarkers_ReportCurrentBulletAndCreditEachBulletOncePerPass()
    {
        var progress = new ProgressTestReporter();
        var plan = CreateTwoBulletPlan();
        var parser = new LatexmkProgressParser(progress, plan);

        parser.ParseLine("Run number 1 of rule 'xelatex'");
        parser.ParseLine(MarkerLine(
            LatexProgressMarkerEvent.Started,
            bulletNumber: 1));
        Assert.Equal(expected: 0, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(expected: 7, actual: progress.Last.TotalWorkUnits);
        Assert.Equal(
            expected: "Rendering PDF — XeLaTeX 1/2 — Work Experience / Example — " +
            "bullet 1/2 (1/2 overall)",
            actual: progress.Last.Detail);

        var firstCompletion = MarkerLine(
            LatexProgressMarkerEvent.Completed,
            bulletNumber: 1);
        parser.ParseLine(firstCompletion);
        parser.ParseLine(firstCompletion);
        Assert.Equal(expected: 1, actual: progress.Last.CompletedWorkUnits);

        parser.ParseLine(MarkerLine(
            LatexProgressMarkerEvent.Started,
            bulletNumber: 2));
        parser.ParseLine(MarkerLine(
            LatexProgressMarkerEvent.Completed,
            bulletNumber: 2));
        Assert.Equal(expected: 2, actual: progress.Last.CompletedWorkUnits);
        parser.ParseLine("Output written on main.xdv");
        Assert.Equal(expected: 3, actual: progress.Last.CompletedWorkUnits);

        parser.ParseLine("Run number 2 of rule 'xelatex'");
        parser.ParseLine(firstCompletion);
        Assert.Equal(expected: 4, actual: progress.Last.CompletedWorkUnits);
        parser.ParseLine(MarkerLine(
            LatexProgressMarkerEvent.Completed,
            bulletNumber: 2));
        Assert.Equal(expected: 5, actual: progress.Last.CompletedWorkUnits);
        parser.ParseLine("Output written on main.xdv");
        Assert.Equal(expected: 6, actual: progress.Last.CompletedWorkUnits);

        parser.ParseLine("Run number 1 of rule 'xdvipdfmx'");
        parser.CompleteConversionAndValidation();
        Assert.Equal(expected: new ProgressReport(CompletedWorkUnits: 7, TotalWorkUnits: 7, "Rendering PDF"), actual: progress.Last);
    }

    [Fact]
    public void PassCompletion_CreditsMarkersMissingFromForwardedOutput()
    {
        var progress = new ProgressTestReporter();
        var parser = new LatexmkProgressParser(
            progress,
            CreateTwoBulletPlan());

        parser.ParseLine("Run number 1 of rule 'xelatex'");
        parser.ParseLine("Output written on main.xdv");

        Assert.Equal(expected: 3, actual: progress.Last.CompletedWorkUnits);
        Assert.Equal(expected: 7, actual: progress.Last.TotalWorkUnits);
    }

    private static LatexRenderProgressPlan CreateTwoBulletPlan()
    {
        return new([
            new(
                new(
                    LatexProgressMarkerCategory.RenderBullet,
                    1),
                Section: "Work Experience",
                ExperienceTitle: "Example",
                ItemNumber: 1,
                ItemCount: 2),
            new(
                new(
                    LatexProgressMarkerCategory.RenderBullet,
                    2),
                Section: "Work Experience",
                ExperienceTitle: "Example",
                ItemNumber: 2,
                ItemCount: 2),
        ]);
    }

    private static string MarkerLine(
        LatexProgressMarkerEvent markerEvent,
        int bulletNumber)
    {
        return LatexProgressMarkerProtocol.FormatLogLine(
            markerEvent,
            new(
                LatexProgressMarkerCategory.RenderBullet,
                bulletNumber));
    }
}
