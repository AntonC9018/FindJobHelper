using FindJobHelper.Configuration;
using FindJobHelper.Configuration.Json;
using FindJobHelper.Core;
using FindJobHelper.Generation;
using ProviderFixtures.SyntheticProvider;

namespace FindJobHelper.Generation.Tests;

public sealed class ExperienceQueryPipelineTests
{
    [Fact]
    public void Query_LoadsSyntheticProviderAndRespectsIncludeRelatedTags()
    {
        var withRelated = ExperienceQueryPipeline.Query(new ExperienceQueryPipelineRequest
        {
            ExperienceDatabasePath = SyntheticProviderDllPath,
            Query = new ExperienceQueryRequest
            {
                Tags = [".NET"],
            },
        });

        Assert.True(withRelated.IncludeRelatedTags);
        Assert.Equal(expected: 4, actual: withRelated.TotalMatchingExperiences);

        var directOnly = ExperienceQueryPipeline.Query(new ExperienceQueryPipelineRequest
        {
            ExperienceDatabasePath = SyntheticProviderDllPath,
            Query = new ExperienceQueryRequest
            {
                Tags = [".NET"],
                IncludeRelatedTags = false,
            },
        });

        Assert.False(directOnly.IncludeRelatedTags);
        Assert.Equal(expected: 2, actual: directOnly.TotalMatchingExperiences);
        Assert.Equal(
            expected: ["Example Software Engineer", "Example Computer Science Degree"],
            actual: directOnly.Matches.Select(static match => match.Title));
    }

    [Fact]
    public async Task TraceAsync_SkipLayout_ExplainsIncludedAndExcludedSyntheticItems()
    {
        var config = CvSelectionConfigurationLoader.Parse(
            """
            {
              "requiredTags": [
                { "name": ".NET", "weight": 1.0 }
              ],
              "skills": ["Backend"],
              "technologies": [".NET"],
              "mmr": {
                "relevanceWeight": 0.72,
                "saturationQuota": 2,
                "saturationPenalty": 0.18
              },
              "sectionOrder": [
                "WorkExperience",
                "PersonalProjects"
              ],
              "selection": {
                "workExperience": {
                  "itemBudget": 1
                },
                "personalProjects": {
                  "itemBudget": 0
                }
              }
            }
            """);

        var result = await ExperienceQueryPipeline.TraceAsync(
            request: new ExperienceTracePipelineRequest
            {
                Config = config,
                ExperienceDatabasePath = SyntheticProviderDllPath,
                SkipLayout = true,
                Filter = new ExperienceSelectionTraceFilter
                {
                    OnlyExcluded = true,
                },
            },
            cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Trace);
        Assert.False(result.Trace.LayoutEvaluated);

        var portfolio = Assert.Single(
            result.Trace.Experiences,
            static experience => experience.Title == "Example Portfolio Project");
        var portfolioItem = Assert.Single(portfolio.Items);
        Assert.Equal(expected: ExperienceItemTraceOutcome.ZeroItemBudget, actual: portfolioItem.Outcome);

        var documentationEngineer = Assert.Single(
            result.Trace.Experiences,
            static experience => experience.Title == "Example Documentation Engineer");
        Assert.True(documentationEngineer.IncludedAsEmptyHeading);
        var documentationItem = Assert.Single(documentationEngineer.Items);
        Assert.Equal(
            expected: ExperienceItemTraceOutcome.SectionBudgetExhausted,
            actual: documentationItem.Outcome);
    }

    private static string SyntheticProviderDllPath
    {
        get
        {
            return typeof(ExperienceDatabaseProvider).Assembly.Location;
        }
    }
}
