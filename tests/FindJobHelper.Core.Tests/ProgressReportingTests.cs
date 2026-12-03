using System.Reflection;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class ProgressReportingTests
{
    [Theory]
    [InlineData(-1, 10, 0)]
    [InlineData(5, 10, 0.5)]
    [InlineData(20, 10, 1)]
    [InlineData(0, 0, 1)]
    public void ProgressFraction_Clamps(
        double completed,
        double total,
        double expected)
    {
        var report = new ProgressReport(CompletedWorkUnits: completed, TotalWorkUnits: total);
        var fraction = ProgressMath.Fraction(report);
        Assert.Equal(expected: expected, actual: fraction);
    }

    [Fact]
    public void GenerationApis_RequireProgressArguments()
    {
        var runMethods = typeof(ExperienceSearch)
            .GetMethods(
                BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.Instance)
            .Where(static method => method.Name == nameof(ExperienceSearch.Run))
            .ToArray();
        Assert.All(runMethods, AssertMethodRequiresProgressReporter);

        AssertProgressParameter(
            typeof(LatexMeasurementService),
            nameof(LatexMeasurementService.MeasureAsync));
        AssertProgressParameter(
            @type: typeof(CvTemplate),
            nameof(CvTemplate.Generate),
            progressType: typeof(LatexProgressReporters));
        AssertProgressParameter(
            typeof(CvMarkdownRenderer),
            "Render");
        AssertProgressParameter(
            typeof(ILatexMeasurementRunner),
            nameof(ILatexMeasurementRunner.MeasureAsync));

        static void AssertMethodRequiresProgressReporter(MethodInfo method)
        {
            var parameters = method.GetParameters();
            Assert.Contains(
                parameters,
                static parameter => parameter.ParameterType == typeof(IProgressReporter));
        }
    }

    [Fact]
    public void NoOpReporter_IsReusableSingleton()
    {
        Assert.Same(
            expected: NoOpProgressReporter.Instance,
            actual: NoOpProgressReporter.Instance);

        NoOpProgressReporter.Instance.Report(new(CompletedWorkUnits: 1, TotalWorkUnits: 1, "done"));
    }

    private static void AssertProgressParameter(
        Type type,
        string methodName,
        Type? progressType = null)
    {
        var methods = type
            .GetMethods(
                BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.Static
                | BindingFlags.Instance)
            .Where(method => method.Name == methodName)
            .ToArray();
        var expectedProgressType = progressType ?? typeof(IProgressReporter);

        Assert.NotEmpty(methods);
        Assert.All(methods, AssertMethodHasProgressType);

        void AssertMethodHasProgressType(MethodInfo method)
        {
            var parameters = method.GetParameters();
            Assert.Contains(
                parameters,
                parameter => parameter.ParameterType == expectedProgressType);
        }
    }
}
