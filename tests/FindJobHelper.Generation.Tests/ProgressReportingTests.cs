using FindJobHelper.Generation;

namespace FindJobHelper.Generation.Tests;

public sealed class ProgressReportingTests
{
    [Theory]
    [InlineData(1, 1, 100, 25)]
    [InlineData(1, 2, 50, 12.5)]
    [InlineData(0, 0, 100, 25)]
    public void EqualShareAggregation_ReportsModuleAndOverallShares(
        double completed,
        double total,
        double expectedModule,
        double expectedOverall)
    {
        var aggregator = new EqualShareProgressAggregator(CreatePdfPlan());

        var update = aggregator.Update(
            CvGenerationModule.ComputingHeights,
            new(CompletedWorkUnits: completed, TotalWorkUnits: total));

        Assert.Equal(expected: expectedModule, actual: update.ModulePercentage);
        Assert.Equal(expected: expectedOverall, actual: update.OverallPercentage);
    }

    [Fact]
    public void EqualShareAggregation_CombinesCompletedAndPartialModules()
    {
        var aggregator = new EqualShareProgressAggregator(CreatePdfPlan());
        aggregator.Update(CvGenerationModule.ComputingHeights, new(CompletedWorkUnits: 1, TotalWorkUnits: 1));
        aggregator.Update(CvGenerationModule.MatchingExperiences, new(CompletedWorkUnits: 1, TotalWorkUnits: 1));

        var update = aggregator.Update(
            CvGenerationModule.CreatingTexFile,
            new(CompletedWorkUnits: 1, TotalWorkUnits: 2));

        Assert.Equal(expected: 50, actual: update.ModulePercentage);
        Assert.Equal(expected: 62.5, actual: update.OverallPercentage);
    }

    [Fact]
    public void EqualShareAggregation_ClampsAndRemainsMonotonic()
    {
        var aggregator = new EqualShareProgressAggregator(CreatePdfPlan());
        var negative = aggregator.Update(
            CvGenerationModule.ComputingHeights,
            new(CompletedWorkUnits: -20, TotalWorkUnits: 100));
        var half = aggregator.Update(
            CvGenerationModule.ComputingHeights,
            new(CompletedWorkUnits: 50, TotalWorkUnits: 100));
        var regressive = aggregator.Update(
            CvGenerationModule.ComputingHeights,
            new(CompletedWorkUnits: 25, TotalWorkUnits: 100));
        var excessive = aggregator.Update(
            CvGenerationModule.ComputingHeights,
            new(CompletedWorkUnits: 150, TotalWorkUnits: 100));

        Assert.Equal(expected: 0, actual: negative.ModulePercentage);
        Assert.Equal(expected: 50, actual: half.ModulePercentage);
        Assert.Equal(expected: 50, actual: regressive.ModulePercentage);
        Assert.Equal(expected: 100, actual: excessive.ModulePercentage);
    }

    private static CvGenerationProgressPlan CreatePdfPlan()
    {
        return new([
            new(CvGenerationModule.ComputingHeights, "Computing heights"),
            new(CvGenerationModule.MatchingExperiences, "Matching experiences"),
            new(CvGenerationModule.CreatingTexFile, "Creating TeX file"),
            new(CvGenerationModule.RenderingPdf, "Rendering PDF"),
        ]);
    }
}
