using FindJobHelper.Generation;

namespace FindJobHelper.Generation.Tests;

public sealed class CvArtifactPlanTests
{
    [Fact]
    public void Create_TexPublishesAndOpensPdf()
    {
        var plan = CvArtifactPlan.Create(CvOutputFormat.Tex, isDebug: false);

        AssertPlan(
            plan,
            CvArtifactKind.Pdf,
            new CvPlannedArtifact(CvArtifactKind.Pdf, "ExampleAlex.pdf"));
    }

    [Fact]
    public void Create_MdPublishesAndOpensCleanMarkdown()
    {
        var plan = CvArtifactPlan.Create(CvOutputFormat.Md, isDebug: false);

        AssertPlan(
            plan,
            CvArtifactKind.CleanMarkdown,
            new CvPlannedArtifact(
                CvArtifactKind.CleanMarkdown,
                "ExampleAlex.md"));
    }

    [Theory]
    [InlineData(CvOutputFormat.Tex)]
    [InlineData(CvOutputFormat.Md)]
    public void Create_DebugOverridesFormatAndPrefersAnnotatedMarkdown(
        CvOutputFormat outputFormat)
    {
        var plan = CvArtifactPlan.Create(outputFormat, isDebug: true);

        CvPlannedArtifact cleanArtifact = new(
            CvArtifactKind.CleanMarkdown,
            "ExampleAlex.md");
        CvPlannedArtifact annotatedArtifact = new(
            CvArtifactKind.AnnotatedMarkdown,
            "ExampleAlex-debug.md");
        AssertPlan(
            plan,
            CvArtifactKind.AnnotatedMarkdown,
            cleanArtifact,
            annotatedArtifact);
    }

    private static void AssertPlan(
        CvArtifactPlan plan,
        CvArtifactKind expectedOpenTarget,
        params CvPlannedArtifact[] expectedArtifacts)
    {
        Assert.Equal(expected: expectedArtifacts, actual: plan.Artifacts.ToArray());
        Assert.Equal(expected: expectedOpenTarget, actual: plan.OpenTarget);
    }
}
