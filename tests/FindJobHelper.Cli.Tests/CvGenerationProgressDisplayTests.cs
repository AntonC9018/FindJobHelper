using FindJobHelper.CVGeneration;
using FindJobHelper.Generation;
using Spectre.Console.Testing;

namespace MainCli.Tests;

public sealed class CvGenerationProgressDisplayTests
{
    [Fact]
    public async Task InteractiveDisplay_RendersReusableCurrentAndOverallRowsAtOneHundredPercent()
    {
        using var console = new TestConsole();
        console.Interactive().Width(120);
        var display = new InteractiveCvGenerationProgressDisplay(console);
        var plan = new CvGenerationProgressPlan([
            new(
                CvGenerationModule.ComputingHeights,
                "Computing heights"),
            new(
                CvGenerationModule.MatchingExperiences,
                "Matching experiences"),
        ]);

        await display.RunAsync(
            plan,
            context =>
            {
                context.BeginModule(CvGenerationModule.ComputingHeights);
                context.Reporter(CvGenerationModule.ComputingHeights)
                    .Report(new(CompletedWorkUnits: 1, TotalWorkUnits: 1));
                context.BeginModule(CvGenerationModule.MatchingExperiences);
                context.Reporter(CvGenerationModule.MatchingExperiences)
                    .Report(new(CompletedWorkUnits: 1, TotalWorkUnits: 1));
                return Task.FromResult(0);
            },
            CancellationToken.None);

        Assert.Contains(expectedSubstring: "Overall", actualString: console.Output, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "Current task:", actualString: console.Output, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "Matching experiences", actualString: console.Output, StringComparison.Ordinal);
        var renderedLines = console.Lines.ToArray();
        var overallDescriptionLine = Array.FindLastIndex(
            renderedLines,
            IsOverallLine);
        var currentDescriptionLine = Array.FindLastIndex(renderedLines, static line =>
            line.Contains("Current task:", StringComparison.Ordinal));

        static bool IsOverallLine(string line)
        {
            var trimmed = line.AsSpan().TrimEnd();
            return trimmed.SequenceEqual("Overall");
        }
        Assert.True(overallDescriptionLine > 0, console.Output);
        Assert.True(
            currentDescriptionLine > overallDescriptionLine,
            console.Output);
        Assert.DoesNotContain(
            expectedSubstring: "Overall",
            actualString: renderedLines[overallDescriptionLine - 1],
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "100%",
            actualString: renderedLines[overallDescriptionLine - 1],
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            expectedSubstring: "Current task:",
            actualString: renderedLines[currentDescriptionLine - 1],
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "100%",
            actualString: renderedLines[currentDescriptionLine - 1],
            StringComparison.Ordinal);
        Assert.Equal(
            expected: renderedLines[overallDescriptionLine - 1]
                .Count(static character => character == '━'),
            actual: renderedLines[currentDescriptionLine - 1]
                .Count(static character => character == '━'));
    }
}
