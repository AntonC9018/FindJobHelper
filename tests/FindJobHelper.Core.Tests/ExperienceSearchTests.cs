using System.Collections.Immutable;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

#pragma warning disable CS0618 // Legacy budget alias compatibility coverage.

public sealed class ExperienceSearchTests
{
    private static readonly ExperienceKey WorkKey = new("Work");
    private static readonly ExperienceKey ProjectKey = new("Project");

    [Fact]
    public void Search_ExclusionKeepsHigherRankedItemAndUsesUnrelatedFallback()
    {
        var tag = new Tag("a");
        var high = TaggedItem("high", tag, 10);
        var conflicting = TaggedItem("conflicting", tag, 9);
        var fallback = TaggedItem("fallback", tag, 8);
        var list = Experience("work", ExperienceType.Job, 2025, high, conflicting, fallback);
        list = new ExperienceList
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Type = list.Type,
            Items = list.Items,
            ItemExclusionSets = [new ExperienceItemExclusionSet
            {
            Items = [high, conflicting]
            }],
        };
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Mmr(new MmrOptions(RelevanceWeight: 1, 1, SaturationPenalty: 0));
        builder.Configure(WorkKey, _ => true, options =>
        {
            options.ItemBudget = 2;
        });

        var result = builder.Build().Run([list], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "high", "fallback" }, actual: workTexts);
        Assert.DoesNotContain(
            result.Diagnostics.Items,
            trace => ReferenceEquals(objA: trace.Item, objB: conflicting));
    }

    [Fact]
    public void Search_MutuallyExclusiveAlwaysItemsKeepFirstCandidate()
    {
        var tag = new Tag("a");
        var first = RequiredTaggedItem(
            "first",
            ItemRequirement.Always,
            tag,
            1);
        var excluded = RequiredTaggedItem(
            "excluded",
            ItemRequirement.Always,
            tag,
            1);
        var list = Experience("work", ExperienceType.Job, 2025, first, excluded);
        list = new ExperienceList
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Type = list.Type,
            Items = list.Items,
            ItemExclusionSets =
            [
                new ExperienceItemExclusionSet
                {
                    Items = [first, excluded],
                },
            ],
        };
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(WorkKey, _ => true, options =>
        {
            options.ItemBudget = 1;
        });

        var result = builder.Build().Run([list], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "first" }, actual: workTexts);
    }

    [Fact]
    public void Search_RejectsCandidateWhenDependencyClosureContainsMutuallyExclusiveItems()
    {
        var tag = new Tag("a");
        var dependency = TaggedItem("dependency", tag, 1);
        var candidate = TaggedItemDependingOn("candidate", [dependency], tag, 10);
        var list = Experience("work", ExperienceType.Job, 2025, dependency, candidate);
        list = new ExperienceList
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Type = list.Type,
            Items = list.Items,
            ItemExclusionSets = [new ExperienceItemExclusionSet
            {
            Items = [dependency, candidate]
            }],
        };
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(WorkKey, _ => true, options =>
        {
            options.ItemBudget = 2;
        });

        var result = builder.Build().Run([list], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "dependency" }, actual: workTexts);
    }

    [Fact]
    public void Search_DefaultsMissingBudgetsToUnboundedRange()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(WorkKey, _ => true);

        var firstItem = TaggedItem("first", tag, 10);
        var secondItem = TaggedItem("second", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                firstItem,
                secondItem),
        ], NoOpProgressReporter.Instance);
        var budget = Assert.Single(result.Diagnostics.Budgets);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "first", "second" }, actual: workTexts);
        Assert.Equal(expected: 0, actual: budget.RequestedMinimum);
        Assert.Equal(expected: int.MaxValue, actual: budget.RequestedMaximum);
    }

    [Fact]
    public void Search_UsesSharedMmrAcrossPredicates()
    {
        var tagA = new Tag("a");
        var tagB = new Tag("b");

        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tagA, 1),
            new ConfiguredTagWeight(tagB, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 0.5f));
        builder.ConfigureDefaults(opts =>
        {
            opts.ItemBudget = 1;
            opts.ScoreLowerBound = 0;
        });
        builder.Configure(WorkKey, e => e.Type == ExperienceType.Job);
        builder.Configure(ProjectKey, e => e.Type == ExperienceType.Project);

        var workItemA = TaggedItem("work-a", tagA, 10);
        var projectItemA = TaggedItem("project-a", tagA, 9);
        var projectItemB = TaggedItem("project-b", tagB, 5);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                workItemA),
            Experience(
                "project",
                ExperienceType.Project,
                2024,
                projectItemA,
                projectItemB),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        var projectTexts = SectionTexts(result, ProjectKey);
        Assert.Equal(expected: new[] { "work-a" }, actual: workTexts);
        Assert.Equal(expected: new[] { "project-b" }, actual: projectTexts);
    }

    [Fact]
    public void Search_AppliesBudgetsPerPredicate()
    {
        var tagA = new Tag("a");
        var tagB = new Tag("b");
        var tagC = new Tag("c");

        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tagA, 1),
            new ConfiguredTagWeight(tagB, 1),
            new ConfiguredTagWeight(tagC, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.ConfigureDefaults(opts =>
        {
            opts.ItemBudget = 1;
            opts.ScoreLowerBound = 0;
        });
        builder.Configure(WorkKey, e => e.Type == ExperienceType.Job);
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var workItemA = TaggedItem("work-a", tagA, 10);
        var projectItemB = TaggedItem("project-b", tagB, 9);
        var projectItemC = TaggedItem("project-c", tagC, 8);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                workItemA),
            Experience(
                "project",
                ExperienceType.Project,
                2024,
                projectItemB,
                projectItemC),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        var projectTexts = SectionTexts(result, ProjectKey);
        Assert.Equal(expected: new[] { "work-a" }, actual: workTexts);
        Assert.Equal(
            expected: new[] { "project-b", "project-c" },
            actual: projectTexts);
    }

    [Fact]
    public void Search_AppliesItemBudgetOption()
    {
        var tagA = new Tag("a");
        var tagB = new Tag("b");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tagA, 1),
            new ConfiguredTagWeight(tagB, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.MinItemBudget = 0;
                opts.ItemBudget = 2;
            });

        var firstItem = TaggedItem("first", tagA, 10);
        var secondItem = TaggedItem("second", tagB, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                firstItem,
                secondItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "first", "second" }, actual: workTexts);
        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 0, actual: budget.RequestedMinimum);
        Assert.Equal(expected: 2, actual: budget.RequestedMaximum);
        Assert.Equal(expected: 0, actual: budget.RemainingMaximumBudget);
    }

    [Fact]
    public void Search_PreservesOneSeedPerListWhenMmrScoreIsZero()
    {
        var tagA = new Tag("a");
        var tagB = new Tag("b");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tagA, 1),
            new ConfiguredTagWeight(tagB, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var firstItem = TaggedItem("first", tagA, 10);
        var secondItem = TaggedItem("second", tagB, 9);
        var result = builder.Build()
            .Run([
            Experience("first", ExperienceType.Job, 2025, firstItem),
            Experience("second", ExperienceType.Job, 2024, secondItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "first", "second" }, actual: workTexts);
    }

    [Fact]
    public void Search_CanRankItemsGloballyWithoutPreservingEveryList()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            opts =>
            {
                opts.ItemBudget = 2;
                opts.PreserveOneItemPerList = false;
            });

        var strongestItem = TaggedItem("strongest", tag, 10);
        var secondStrongestItem = TaggedItem("second strongest", tag, 9);
        var weakItem = TaggedItem("weak", tag, 1);
        var result = builder.Build()
            .Run([
            Experience(
                "strong",
                ExperienceType.Project,
                2025,
                strongestItem,
                secondStrongestItem),
            Experience(
                "weak",
                ExperienceType.Project,
                2024,
                weakItem),
        ], NoOpProgressReporter.Instance);

        var projectTexts = SectionTexts(result, ProjectKey);
        Assert.Equal(
            expected: new[] { "strongest", "second strongest" },
            actual: projectTexts);
    }

    [Fact]
    public void Search_SkipsNonSeedZeroScoreCandidatesAfterMinimumIsMet()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var seedItem = TaggedItem("seed", tag, 10);
        var skippedItem = TaggedItem("skipped", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                seedItem,
                skippedItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "seed" }, actual: workTexts);
    }

    [Fact]
    public void Search_UnconstrainedRunStopsAtNonPositiveMmrScore()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 1));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job);

        var seedItem = TaggedItem("seed", tag, 10);
        var negativeItem = TaggedItem("negative", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                seedItem,
                negativeItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "seed" }, actual: workTexts);
        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: int.MaxValue, actual: budget.RequestedMaximum);
        Assert.Equal(expected: 1, actual: budget.ActualCount);
    }

    [Fact]
    public void Search_UsesZeroScoreCandidateToMeetMinimum()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.MinItemBudget = 2;
                opts.ItemBudget = 2;
            });

        var seedItem = TaggedItem("seed", tag, 10);
        var minimumItem = TaggedItem("minimum", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                seedItem,
                minimumItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "seed", "minimum" }, actual: workTexts);
    }

    [Fact]
    public void Search_DoesNotUseLowerBoundRejectedCandidateToMeetMinimum()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.MinItemBudget = 2;
                opts.ItemBudget = 2;
                opts.ScoreLowerBound = 5;
            });

        var seedItem = TaggedItem("seed", tag, 10);
        var rejectedItem = TaggedItem("rejected", tag, 4);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                seedItem,
                rejectedItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "seed" }, actual: workTexts);
        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 2, actual: budget.RequestedMinimum);
        Assert.Equal(expected: 1, actual: budget.ActualCount);
    }

    [Fact]
    public void Search_RejectsMinimumBudgetAboveTotal()
    {
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(new Tag("a"), 1),
        ]));
        builder.Configure(
            WorkKey,
            _ => true,
            opts =>
            {
                opts.MinItemBudget = 2;
                opts.ItemBudget = 1;
            });

        var exception = Assert.Throws<ArgumentException>(() => builder.Build());

        Assert.Contains(expectedSubstring: "must not exceed", actualString: exception.Message);
    }

    [Fact]
    public void SearchBuilder_UsesConfiguredBudgets()
    {
        var tag = new Tag("a");
        var tags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        var builder = NewBuilder(tags);
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            static _ => true,
            options =>
            {
                options.MinItemBudget = 2;
                options.ItemBudget = 2;
                options.ScoreLowerBound = 0;
            });

        var seedItem = TaggedItem("seed", tag, 10);
        var minimumItem = TaggedItem("minimum", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                seedItem,
                minimumItem),
        ], NoOpProgressReporter.Instance)
            .Get(WorkKey);

        Assert.Equal(expected: new[] { "seed", "minimum" }, actual: Texts(result));
    }

    [Fact]
    public void SearchBuilder_DefaultsMissingBudgetsToUnboundedRange()
    {
        var tag = new Tag("a");
        var tags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        var builder = NewBuilder(tags);
        builder.Configure(WorkKey, static _ => true);

        var firstItem = TaggedItem("first", tag, 10);
        var secondItem = TaggedItem("second", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                firstItem,
                secondItem),
        ], NoOpProgressReporter.Instance);
        var budget = Assert.Single(result.Diagnostics.Budgets);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "first", "second" }, actual: workTexts);
        Assert.Equal(expected: 0, actual: budget.RequestedMinimum);
        Assert.Equal(expected: int.MaxValue, actual: budget.RequestedMaximum);
    }

    [Fact]
    public void Search_AppliesLowerBoundPerPredicate()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 5;
            });
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 6;
            });

        var workItemA = TaggedItem("work-a", tag, 5);
        var projectItemA = TaggedItem("project-a", tag, 5);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                workItemA),
            Experience(
                "project",
                ExperienceType.Project,
                2024,
                projectItemA),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "work-a" }, actual: workTexts);
        Assert.Empty(result.Get(ProjectKey));
    }

    [Fact]
    public void Search_ReportsMatchedDebugTagsAndTotals()
    {
        var tagA = new Tag("a");
        var tagB = new Tag("b");
        var unmatched = new Tag("unmatched");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tagA, 0.5f),
            new ConfiguredTagWeight(tagB, 2f),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 0;
            });

        var refA = new TagReference(tagA, 8);
        var refB = new TagReference(tagB, 3);
        var refUnmatched = new TagReference(unmatched, 10);
        var sourceItem = Item(
            "work-a",
            refA,
            refB,
            refUnmatched);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                sourceItem),
        ], NoOpProgressReporter.Instance);

        var @event = Assert.Single(result.Get(WorkKey));
        var subItem = Assert.Single(@event.SubItems);
        var eventDebugTags = @event.DebugInfo.TagScores
            .Select(x => new ExpectedDebugTagScore(x.Tag.Value, x.Score))
            .ToArray();
        var debugTags = subItem.DebugInfo.TagScores
            .Select(x => new ExpectedDebugTagScore(x.Tag.Value, x.Score))
            .ToArray();

        Assert.Equal(expected: 0.72f, actual: @event.DebugInfo.Score, tolerance: 0.0001f);
        Assert.Equal(expected: 0.72f, actual: subItem.DebugInfo.Score, tolerance: 0.0001f);
        Assert.Same(expected: sourceItem.Text, actual: subItem.Text);
        ExpectedDebugTagScore[] expectedScores =
        [
            new(Tag: "b", Score: 6f),
            new(Tag: "a", Score: 4f),
        ];
        Assert.Equal(expected: expectedScores, actual: eventDebugTags);
        Assert.Equal(expected: expectedScores, actual: debugTags);
    }

    [Fact]
    public void Search_DebugScoreReflectsMmrPenalties()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 0.5f));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
                opts.ScoreLowerBound = 0;
            });

        var firstItem = TaggedItem("first", tag, 10);
        var secondItem = TaggedItem("second", tag, 9);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                firstItem,
                secondItem),
        ], NoOpProgressReporter.Instance);

        var subItems = Assert.Single(result.Get(WorkKey)).SubItems;
        Assert.Equal(expected: 2, actual: subItems.Length);
        Assert.Equal(expected: 0.9f, actual: subItems[0].DebugInfo.Score, tolerance: 0.0001f);
        Assert.InRange(actual: subItems[1].DebugInfo.Score, low: 0.209f, high: 0.211f);
        var singleTagScore = Assert.Single(subItems[1].DebugInfo.TagScores);
        Assert.Equal(expected: 9, actual: singleTagScore.Score);
        var singleCoverage = Assert.Single(subItems[1].DebugInfo.RequirementCoverage);
        Assert.Equal(expected: 9, actual: singleCoverage.Score);
        var breakdown = Assert.IsType<MmrScoreBreakdown>(
            subItems[1].DebugInfo.MmrScoreBreakdown);
        Assert.InRange(
            actual: breakdown.NormalizedMmrScore,
            low: 0.209f,
            high: 0.211f);
    }

    [Fact]
    public void Search_RecencyBoostFavorsNewerRemainingCandidate()
    {
        var tag = new Tag("a");
        var newerSeed = TaggedItem("newer-seed", tag, 10);
        var newerExtra = TaggedItem("newer-extra", tag, 8);
        var newer = Experience(
            "newer",
            ExperienceType.Job,
            2024,
            newerSeed,
            newerExtra);
        var olderSeed = TaggedItem("older-seed", tag, 10);
        var olderExtra = TaggedItem("older-extra", tag, 9);
        var older = Experience(
            "older",
            ExperienceType.Job,
            2019,
            olderSeed,
            olderExtra);

        var withoutBoost = Run(recencyBoost: 0);
        var withBoost = Run(recencyBoost: 0.5f);

        var withoutBoostTexts = SectionTexts(withoutBoost, WorkKey);
        var withBoostTexts = SectionTexts(withBoost, WorkKey);
        Assert.Equal(
            expected: new[] { "newer-seed", "older-seed", "older-extra" },
            actual: withoutBoostTexts);
        Assert.Equal(
            expected: new[] { "newer-seed", "newer-extra", "older-seed" },
            actual: withBoostTexts);

        SearchResult Run(float recencyBoost)
        {
            var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
            builder.Mmr(new MmrOptions(
                RelevanceWeight: 1,
                SaturationQuota: 1,
                SaturationPenalty: 0));
            builder.Configure(
                WorkKey,
                e => e.Type == ExperienceType.Job,
                options =>
                {
                    options.ItemBudget = 3;
                    options.RecencyBoost = recencyBoost;
                });
            return builder.Build().Run([older, newer], NoOpProgressReporter.Instance);
        }
    }

    [Fact]
    public void Search_DirectBoostCanMoveCandidateAcrossScoreLowerBound()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            _ => true,
            options =>
            {
                options.ItemBudget = 1;
                options.ScoreLowerBound = 5;
                options.DirectMatchBoost = 0.5f;
            });

        var boostedItem = TaggedItem("boosted", tag, 4);
        var result = builder.Build()
            .Run([
            Experience("work", ExperienceType.Job, 2025, boostedItem),
        ], NoOpProgressReporter.Instance);
        var trace = Assert.Single(result.Diagnostics.Items);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "boosted" }, actual: workTexts);
        Assert.Equal(expected: 4, actual: trace.ScoreBreakdown.BaseRelevance);
        Assert.Equal(expected: 2, actual: trace.ScoreBreakdown.DirectMatchBonus);
        Assert.Equal(expected: 6, actual: trace.ScoreBreakdown.RawRelevance);
    }

    [Fact]
    public void Search_ComposesDirectAndRecencyBonusesAdditivelyBeforeMmr()
    {
        var tagBuilder = new TagsDatabaseBuilder();
        var indirect = tagBuilder.Tag("Indirect");
        var target = tagBuilder.Tag("Target");
        indirect.IsIncludedIn(target)
            .Fully()
            .WhichIsIncludedInIt()
            .By(0.1f);
        var tagsResult = tagBuilder.Build();
        Assert.Empty(tagsResult.Errors ?? []);
        var query = tagsResult.Database!.Weighted([
            new NamedTagWeight("Indirect", 1),
            new NamedTagWeight("Target", 0.4f),
        ]);
        var builder = NewBuilder(query);
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 10,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            _ => true,
            options =>
            {
                options.ItemBudget = 2;
                options.DirectMatchBoost = 0.5f;
                options.RecencyBoost = 0.25f;
            });

        var targetTag = new Tag("Target");
        var olderItem = TaggedItem("older", targetTag, 10);
        var newerItem = TaggedItem("newer", targetTag, 10);
        var result = builder.Build()
            .Run([
            Experience("older", ExperienceType.Job, 2019, olderItem),
            Experience("newer", ExperienceType.Job, 2024, newerItem),
        ], NoOpProgressReporter.Instance);
        var breakdown = Assert.Single(
            result.Diagnostics.Items,
            x => x.Event.Title.Value == "newer").ScoreBreakdown;

        Assert.Equal(expected: 10, actual: breakdown.BaseRelevance);
        Assert.Equal(expected: 2, actual: breakdown.DirectMatchBonus);
        Assert.Equal(expected: 12, actual: breakdown.RawRelevance);
        Assert.Equal(expected: 0.25f, actual: breakdown.AppliedRecencyBoost);
        Assert.Equal(expected: 2.5f, actual: breakdown.RecencyBonus);
        Assert.Equal(expected: 14.5f, actual: breakdown.AdjustedPreMmrRelevance);
        Assert.Equal(expected: 1, actual: breakdown.NormalizedMmrScore);
    }

    [Fact]
    public void Search_RequiredAndDependencyItemsUseResolvedSectionDirectBoost()
    {
        var tag = new Tag("a");
        var dependency = TaggedItem("dependency", tag, 4);
        var dependent = TaggedItemDependingOn(
            "dependent",
            [dependency],
            tag,
            10);
        var always = RequiredTaggedItem(
            "always",
            ItemRequirement.Always,
            tag,
            6);
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            _ => true,
            options =>
            {
                options.ItemBudget = 3;
                options.DirectMatchBoost = 0.5f;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                always,
                dependent,
                dependency),
        ], NoOpProgressReporter.Instance);
        var byText = result.Diagnostics.Items.ToDictionary(
            keySelector: x => x.Item.Text.ToString()!,
            elementSelector: x => x);

        Assert.Equal(expected: 3, actual: byText.Count);
        Assert.Equal(expected: 3, actual: byText["always"].ScoreBreakdown.DirectMatchBonus);
        Assert.Equal(expected: 5, actual: byText["dependent"].ScoreBreakdown.DirectMatchBonus);
        Assert.Equal(expected: 2, actual: byText["dependency"].ScoreBreakdown.DirectMatchBonus);
        Assert.Equal(expected: SelectionItemReason.RequiredAlways, actual: byText["always"].Reason);
        Assert.Equal(expected: SelectionItemReason.Dependency, actual: byText["dependency"].Reason);
    }

    [Fact]
    public void Search_BoostsDoNotChangeSimilaritySaturationOrCoverage()
    {
        var tag = new Tag("a");
        var firstItem = TaggedItem("first", tag, 10);
        var secondItem = TaggedItem("second", tag, 9);
        var experiences = new[]
        {
            Experience("newer", ExperienceType.Job, 2024, firstItem),
            Experience("older", ExperienceType.Job, 2019, secondItem),
        };

        var unboosted = Run(directMatchBoost: 0, recencyBoost: 0);
        var boosted = Run(directMatchBoost: 0.5f, recencyBoost: 0.5f);
        var unboostedSecond = Assert.Single(
            unboosted.Diagnostics.Items,
            x => x.Item.Text.ToString() == "second");
        var boostedSecond = Assert.Single(
            boosted.Diagnostics.Items,
            x => x.Item.Text.ToString() == "second");

        Assert.Equal(
            expected: unboostedSecond.Matches.RequirementCoverage.OrderBy(
                static x => x.Key.Name),
            actual: boostedSecond.Matches.RequirementCoverage.OrderBy(
                static x => x.Key.Name));
        Assert.Equal(
            expected: unboostedSecond.ScoreBreakdown.MaximumCosineSimilarity,
            actual: boostedSecond.ScoreBreakdown.MaximumCosineSimilarity);
        Assert.Equal(
            expected: unboostedSecond.ScoreBreakdown.Saturation,
            actual: boostedSecond.ScoreBreakdown.Saturation);

        SearchResult Run(float directMatchBoost, float recencyBoost)
        {
            var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
            builder.Mmr(new MmrOptions(
                RelevanceWeight: 0.9f,
                SaturationQuota: 1,
                SaturationPenalty: 0.2f));
            builder.Configure(
                WorkKey,
                _ => true,
                options =>
                {
                    options.ItemBudget = 2;
                    options.DirectMatchBoost = directMatchBoost;
                    options.RecencyBoost = recencyBoost;
                });
            return builder.Build()
                .Run(
                experiences,
                NoOpProgressReporter.Instance);
        }
    }

    [Fact]
    public void Search_RecencyBoostInterpolatesLinearlyBetweenSectionDates()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 3;
                options.RecencyBoost = 0.5f;
            });

        var oldestItem = TaggedItem("oldest", tag, 10);
        var middleItem = TaggedItem("middle", tag, 10);
        var newestItem = TaggedItem("newest", tag, 10);
        var result = builder.Build()
            .Run([
            Experience("oldest", ExperienceType.Job, 2019, oldestItem),
            Experience("middle", ExperienceType.Job, 2024, middleItem),
            Experience("newest", ExperienceType.Job, 2029, newestItem),
        ], NoOpProgressReporter.Instance);

        var oldest = Assert.Single(result.Diagnostics.Items, x => x.Event.Title.Value == "oldest");
        var middle = Assert.Single(result.Diagnostics.Items, x => x.Event.Title.Value == "middle");
        var newest = Assert.Single(result.Diagnostics.Items, x => x.Event.Title.Value == "newest");
        Assert.Equal(expected: 10, actual: oldest.ScoreBreakdown.AdjustedPreMmrRelevance);
        Assert.InRange(
            actual: middle.ScoreBreakdown.AdjustedPreMmrRelevance,
            low: 12.5f,
            high: 12.501f);
        Assert.Equal(expected: 15, actual: newest.ScoreBreakdown.AdjustedPreMmrRelevance);
        Assert.InRange(actual: oldest.DebugScore, low: 0.666f, high: 0.667f);
        Assert.InRange(actual: middle.DebugScore, low: 0.833f, high: 0.834f);
        Assert.Equal(expected: 1, actual: newest.DebugScore);
        var newestTagScore = Assert.Single(newest.DebugTagScores);
        Assert.Equal(expected: 10, actual: newestTagScore.Score);
    }

    [Fact]
    public void Search_RecencyBoostDoesNothingWithoutDateSpread()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 2;
                options.RecencyBoost = 10;
            });

        var firstItem = TaggedItem("first", tag, 10);
        var secondItem = TaggedItem("second", tag, 10);
        var result = builder.Build()
            .Run([
            Experience("first", ExperienceType.Job, 2024, firstItem),
            Experience("second", ExperienceType.Job, 2024, secondItem),
        ], NoOpProgressReporter.Instance);

        Assert.All(result.Diagnostics.Items, item =>
        {
            Assert.Equal(expected: 0, actual: item.ScoreBreakdown.RecencyBonus);
            Assert.Equal(expected: 10, actual: item.ScoreBreakdown.AdjustedPreMmrRelevance);
            Assert.Equal(expected: 1, actual: item.DebugScore);
        });
    }

    [Fact]
    public void Search_RecencyBoostDoesNotAffectScoreLowerBound()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 1;
                options.ScoreLowerBound = 5;
                options.RecencyBoost = 10;
            });

        var eligibleItem = TaggedItem("eligible", tag, 5);
        var belowThresholdItem = TaggedItem("below threshold", tag, 4);
        var result = builder.Build()
            .Run([
            Experience("older", ExperienceType.Job, 2019, eligibleItem),
            Experience("newer", ExperienceType.Job, 2024, belowThresholdItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "eligible" }, actual: workTexts);
        var trace = Assert.Single(result.Diagnostics.Items);
        Assert.Equal(expected: 5, actual: trace.ScoreBreakdown.BaseRelevance);
        Assert.Equal(expected: 0, actual: trace.ScoreBreakdown.RecencyBonus);
        Assert.Equal(expected: 0.72f, actual: trace.DebugScore, tolerance: 0.0001f);
    }

    [Fact]
    public void Search_RecencyBoostUsesIndependentSectionDateRanges()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 2;
                options.RecencyBoost = 0.5f;
            });
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            options =>
            {
                options.ItemBudget = 2;
                options.RecencyBoost = 1;
            });

        var oldWorkItem = TaggedItem("old work", tag, 10);
        var newWorkItem = TaggedItem("new work", tag, 10);
        var oldProjectItem = TaggedItem("old project", tag, 10);
        var newProjectItem = TaggedItem("new project", tag, 10);
        var result = builder.Build()
            .Run([
            Experience("old work", ExperienceType.Job, 1999, oldWorkItem),
            Experience("new work", ExperienceType.Job, 2009, newWorkItem),
            Experience("old project", ExperienceType.Project, 2019, oldProjectItem),
            Experience("new project", ExperienceType.Project, 2020, newProjectItem),
        ], NoOpProgressReporter.Instance);

        AssertBreakdown("old work", adjusted: 10, normalizedRank: 0.5f);
        AssertBreakdown("new work", adjusted: 15, normalizedRank: 0.75f);
        AssertBreakdown("old project", adjusted: 10, normalizedRank: 0.5f);
        AssertBreakdown("new project", adjusted: 20, normalizedRank: 1);

        void AssertBreakdown(
            string title,
            float adjusted,
            float normalizedRank)
        {
            var trace = Assert.Single(
                result.Diagnostics.Items,
                x => x.Event.Title.Value == title);
            Assert.Equal(
                expected: adjusted,
                actual: trace.ScoreBreakdown.AdjustedPreMmrRelevance);
            Assert.Equal(
                expected: normalizedRank,
                actual: trace.DebugScore,
                tolerance: 0.0001f);
        }
    }

    [Fact]
    public void Search_RecencyBoostTreatsOngoingExperienceAsEndingToday()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 2;
                options.RecencyBoost = 0.5f;
            });
        var search = builder.Build();

        var completedRange = CompletedRange(startYear: 2019, endYear: 2020);
        var completedItem = TaggedItem("completed", tag, 10);
        var ongoingStart = new OptionalDateParts(Year: 2024, Month: 6);
        var ongoingRange = DateRange.Ongoing(ongoingStart);
        var ongoingItem = TaggedItem("ongoing", tag, 10);
        var referenceDate = new DateOnly(year: 2025, month: 7, day: 1);
        var result = search.Run(
            [
                ExperienceInRange(
                    "completed",
                    ExperienceType.Job,
                    completedRange,
                    completedItem),
                ExperienceInRange(
                    "ongoing",
                    ExperienceType.Job,
                    ongoingRange,
                    ongoingItem),
            ],
            referenceDate,
            NoOpProgressReporter.Instance);

        var completed = Assert.Single(
            result.Diagnostics.Items,
            x => x.Event.Title.Value == "completed");
        var ongoing = Assert.Single(
            result.Diagnostics.Items,
            x => x.Event.Title.Value == "ongoing");
        Assert.Equal(expected: 10, actual: completed.ScoreBreakdown.AdjustedPreMmrRelevance);
        Assert.Equal(expected: 15, actual: ongoing.ScoreBreakdown.AdjustedPreMmrRelevance);
        Assert.InRange(actual: completed.DebugScore, low: 0.666f, high: 0.667f);
        Assert.Equal(expected: 1, actual: ongoing.DebugScore);
    }

    [Fact]
    public void Search_RecencyBoostOnlyScalesMmrRelevance()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 0.2f));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 2;
                options.RecencyBoost = 0.5f;
            });

        var olderItem = TaggedItem("older", tag, 10);
        var newerItem = TaggedItem("newer", tag, 10);
        var result = builder.Build()
            .Run([
            Experience("older", ExperienceType.Job, 2019, olderItem),
            Experience("newer", ExperienceType.Job, 2024, newerItem),
        ], NoOpProgressReporter.Instance);

        var newer = Assert.Single(
            result.Diagnostics.Items,
            x => x.Event.Title.Value == "newer");
        var older = Assert.Single(
            result.Diagnostics.Items,
            x => x.Event.Title.Value == "older");
        Assert.Equal(expected: 15, actual: newer.ScoreBreakdown.AdjustedPreMmrRelevance);
        Assert.Equal(expected: 10, actual: older.ScoreBreakdown.AdjustedPreMmrRelevance);
        var newerCoverage = Assert.Single(newer.Matches.RequirementCoverage);
        var olderCoverage = Assert.Single(older.Matches.RequirementCoverage);
        Assert.Equal(expected: 10, actual: newerCoverage.Value);
        Assert.Equal(expected: 10, actual: olderCoverage.Value);
        Assert.Equal(expected: 1, actual: older.ScoreBreakdown.MaximumCosineSimilarity);
        Assert.Equal(expected: 1, actual: older.ScoreBreakdown.Saturation);
        Assert.Equal(expected: 0.3f, actual: older.DebugScore, tolerance: 0.0001f);
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ScoreBoost_RejectsInvalidValue(float value)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ScoreBoost(value));

        Assert.Equal(expected: "value", actual: exception.ParamName);
    }

    [Fact]
    public void Search_IncludeEmptyListsRetainsHeadingsAndSuppressesEmptyBodyMetadata()
    {
        var matching = new Tag("matching");
        var unrelated = new Tag("unrelated");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(matching, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 5;
                opts.IncludeEmptyLists = true;
            });
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var unmatchedWorkItem = TaggedItem("unmatched", unrelated, 10);
        var newestUnmatchedJob = ExperienceWithMetadata(
            "newest unmatched job",
            ExperienceType.Job,
            2025,
            unmatchedWorkItem);
        var matchedWorkItem = TaggedItem("matched", matching, 10);
        var olderMatchedJob = ExperienceWithMetadata(
            "older matched job",
            ExperienceType.Job,
            2024,
            matchedWorkItem);
        var unmatchedProjectItem = TaggedItem("project", unrelated, 10);
        var unmatchedProject = ExperienceWithMetadata(
            "unmatched project",
            ExperienceType.Project,
            2026,
            unmatchedProjectItem);

        var result = builder.Build()
            .Run([
            olderMatchedJob,
            unmatchedProject,
            newestUnmatchedJob,
        ], NoOpProgressReporter.Instance);

        var work = result.Get(WorkKey);
        Assert.Equal(
            expected: new[] { "newest unmatched job", "older matched job" },
            actual: work.Select(static item => item.Title.Value));
        Assert.Empty(work[0].SubItems);
        Assert.Null(work[0].Text);
        Assert.Empty(work[0].Urls);
        var secondWorkTexts = Texts([work[1]]);
        Assert.Equal(expected: new[] { "matched" }, actual: secondWorkTexts);
        Assert.NotNull(work[1].Text);
        Assert.Equal(
            expected: new[] { "https://example.test/experience" },
            actual: work[1].Urls.Select(static url => url.Value));
        Assert.Empty(result.Get(ProjectKey));

        var workBudget = Assert.Single(result.Diagnostics.Budgets.Where(x => x.Section == WorkKey));
        Assert.Equal(expected: 1, actual: workBudget.ActualCount);
        Assert.Equal(expected: 0, actual: workBudget.RemainingMaximumBudget);
        Assert.Single(result.Diagnostics.Items);
    }

    [Fact]
    public void Search_IncludeEmptyListsStillEmitsHeadingsAtZeroItemBudget()
    {
        var tag = new Tag("matching");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 0;
                opts.IncludeEmptyLists = true;
            });

        var pointItem = TaggedItem("point", tag, 10);
        var result = builder.Build()
            .Run([
            Experience("work", ExperienceType.Job, 2025, pointItem),
        ], NoOpProgressReporter.Instance);

        var work = Assert.Single(result.Get(WorkKey));
        Assert.Empty(work.SubItems);
        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 0, actual: budget.ActualCount);
        Assert.Equal(expected: 0, actual: budget.RemainingMaximumBudget);
    }

    [Fact]
    public void Search_KnownKeyWithNoCandidatesReturnsEmpty()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 0;
            });

        var workItemA = TaggedItem("work-a", tag, 10);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                workItemA),
        ], NoOpProgressReporter.Instance);

        Assert.Empty(result.Get(ProjectKey));
    }

    [Fact]
    public void Search_UnknownKeyThrows()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            ProjectKey,
            e => e.Type == ExperienceType.Project,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var result = builder.Build().Run([], NoOpProgressReporter.Instance);

        Assert.Throws<UnknownExperienceSearchKeyException>(() => result.Get(new("Missing")));
    }

    [Fact]
    public void Search_DuplicateKeyThrows()
    {
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(new Tag("a"), 1),
        ]));
        builder.Configure(WorkKey, _ => true);
        builder.Configure(WorkKey, _ => false);

        Assert.Throws<DuplicateExperienceSearchKeyException>(() => builder.Build());
    }

    [Fact]
    public void Search_MultiplePredicateMatchThrows()
    {
        var tag = new Tag("a");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            _ => true,
            opts =>
            {
                opts.ItemBudget = 1;
            });
        builder.Configure(
            ProjectKey,
            _ => true,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var search = builder.Build();
        var ambiguousItem = TaggedItem("work-a", tag, 10);
        var exception = Assert.Throws<MultipleSearchPredicateMatchException>(() => search.Run([
            Experience(
                "ambiguous",
                ExperienceType.Job,
                2025,
                ambiguousItem),
        ], NoOpProgressReporter.Instance));

        Assert.Contains(expectedSubstring: WorkKey.Value, actualString: exception.Message);
        Assert.Contains(expectedSubstring: ProjectKey.Value, actualString: exception.Message);
    }

    [Fact]
    public void Search_SelectedDependentIncludesUnmatchedDependency()
    {
        var tag = new Tag("a");
        var dependency = Item("dependency");
        var dependent = TaggedItemDependingOn("dependent", [dependency], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.RecencyBoost = 0.5f;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                dependent,
                dependency),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "dependency", "dependent" }, actual: workTexts);
        Assert.Equal(
            expected: new[]
            {
                SelectionItemReason.Dependency,
                SelectionItemReason.Direct,
            },
            actual: result.Diagnostics.Items.Select(x => x.Reason).ToArray());
    }

    [Fact]
    public void Search_DependencyAppearsBeforeDependent()
    {
        var tag = new Tag("a");
        var dependency = TaggedItem("dependency", tag, 1);
        var dependent = TaggedItemDependingOn("dependent", [dependency], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                dependent,
                dependency),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "dependency", "dependent" }, actual: workTexts);
    }

    [Fact]
    public void Search_DependencyClosureCanExceedBudget()
    {
        var tag = new Tag("a");
        var dependency = Item("dependency");
        var dependent = TaggedItemDependingOn("dependent", [dependency], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                dependent,
                dependency),
        ], NoOpProgressReporter.Instance);

        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 0, actual: budget.RequestedMinimum);
        Assert.Equal(expected: 1, actual: budget.RequestedMaximum);
        Assert.Equal(expected: 2, actual: budget.ActualCount);
        Assert.Equal(expected: -1, actual: budget.RemainingMaximumBudget);
    }

    [Fact]
    public void Search_IfAnyIsScopedToTheSameExperience()
    {
        var tag = new Tag("match");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var selectedItem = TaggedItem("selected", tag, 10);
        var sameListConditional = RequiredItem("same-list conditional", ItemRequirement.IfAny);
        var otherListConditional = RequiredItem("other-list conditional", ItemRequirement.IfAny);
        var result = builder.Build()
            .Run([
            Experience(
                "matched",
                ExperienceType.Job,
                2025,
                selectedItem,
                sameListConditional),
            Experience(
                "unmatched",
                ExperienceType.Job,
                2024,
                otherListConditional),
        ], NoOpProgressReporter.Instance);

        var events = result.Get(WorkKey);
        var matchedEvent = Assert.Single(events);
        Assert.Equal(expected: "matched", actual: matchedEvent.Title.Value);
        Assert.Equal(
            expected: new[] { "selected", "same-list conditional" },
            actual: Texts(events));
    }

    [Fact]
    public void Search_EmptyHeadingDoesNotTriggerOnlyIfAnyItem()
    {
        var tag = new Tag("match");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.IncludeEmptyLists = true;
            });

        var conditionalItem = RequiredItem("conditional", ItemRequirement.IfAny);
        var result = builder.Build()
            .Run([
            Experience(
                "heading only",
                ExperienceType.Job,
                2025,
                conditionalItem),
        ], NoOpProgressReporter.Instance);

        var singleEvent = Assert.Single(result.Get(WorkKey));
        Assert.Empty(singleEvent.SubItems);
        Assert.Empty(result.Diagnostics.Items);
    }

    [Fact]
    public void Search_SelectingSoleIfAnyItemNormallyIsAllowed()
    {
        var tag = new Tag("match");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var conditionalMatch = RequiredTaggedItem(
            "conditional match",
            ItemRequirement.IfAny,
            tag,
            10);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                conditionalMatch),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "conditional match" }, actual: workTexts);
        var diagnosticItem = Assert.Single(result.Diagnostics.Items);
        Assert.Equal(
            expected: SelectionItemReason.Direct,
            actual: diagnosticItem.Reason);
    }

    [Fact]
    public void Search_SelectingOneIfAnyItemTriggersOtherIfAnySiblings()
    {
        var tag = new Tag("match");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var matchedConditional = RequiredTaggedItem(
            "matched conditional",
            ItemRequirement.IfAny,
            tag,
            10);
        var unmatchedConditional = RequiredItem(
            "unmatched conditional",
            ItemRequirement.IfAny);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                matchedConditional,
                unmatchedConditional),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(
            expected: new[] { "matched conditional", "unmatched conditional" },
            actual: workTexts);
        Assert.Equal(
            expected: new[]
            {
                SelectionItemReason.Direct,
                SelectionItemReason.RequiredIfAny,
            },
            actual: result.Diagnostics.Items.Select(trace => trace.Reason).ToArray());
    }

    [Fact]
    public void Search_IfAnyClosureIncludesMultipleItemsAndDependenciesOnce()
    {
        var tag = new Tag("match");
        var dependency = Item("shared dependency");
        var first = RequiredTaggedItemDependingOn(
            "first conditional",
            ItemRequirement.IfAny,
            [dependency],
            tag,
            1);
        var second = RequiredItemDependingOn(
            "second conditional",
            ItemRequirement.IfAny,
            [dependency]);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 5;
            });

        var selectedItem = TaggedItem("selected", tag, 10);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                dependency,
                first,
                second,
                selectedItem),
        ], NoOpProgressReporter.Instance);

        var texts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: 4, actual: texts.Length);
        Assert.Equal(expected: 4, actual: texts.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("selected", texts);
        Assert.Contains("shared dependency", texts);
        Assert.Contains("first conditional", texts);
        Assert.Contains("second conditional", texts);

        var reasons = result.Diagnostics.Items.ToDictionary(
            keySelector: trace => trace.Item.Text.ToString()!,
            elementSelector: trace => trace.Reason);
        Assert.Equal(expected: SelectionItemReason.Direct, actual: reasons["selected"]);
        Assert.Equal(expected: SelectionItemReason.Dependency, actual: reasons["shared dependency"]);
        Assert.Equal(expected: SelectionItemReason.RequiredIfAny, actual: reasons["first conditional"]);
        Assert.Equal(expected: SelectionItemReason.RequiredIfAny, actual: reasons["second conditional"]);

        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 1, actual: budget.RequestedMaximum);
        Assert.Equal(expected: 4, actual: budget.ActualCount);
        Assert.Equal(expected: -3, actual: budget.RemainingMaximumBudget);
    }

    [Fact]
    public void Search_AlwaysWorksWithoutTagMatchAndTriggersIfAny()
    {
        var queryTag = new Tag("query");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(queryTag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var alwaysItem = RequiredItem("always", ItemRequirement.Always);
        var conditionalItem = RequiredItem("conditional", ItemRequirement.IfAny);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                alwaysItem,
                conditionalItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(
            expected: new[] { "always", "conditional" },
            actual: workTexts);
        Assert.Equal(
            expected: new[]
            {
                SelectionItemReason.RequiredAlways,
                SelectionItemReason.RequiredIfAny,
            },
            actual: result.Diagnostics.Items.Select(x => x.Reason).ToArray());

        var budget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 1, actual: budget.RequestedMaximum);
        Assert.Equal(expected: 2, actual: budget.ActualCount);
        Assert.Equal(expected: -1, actual: budget.RemainingMaximumBudget);
    }

    [Fact]
    public void Search_ZeroBudgetGroupSuppressesAlwaysItems()
    {
        var matchingTag = new Tag("matching");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(matchingTag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 0;
            });

        var alwaysItem = RequiredItem("always", ItemRequirement.Always);
        var result = builder.Build()
            .Run([
            Experience(
                "disabled",
                ExperienceType.Job,
                2025,
                alwaysItem),
        ], NoOpProgressReporter.Instance);

        Assert.Empty(result.Get(WorkKey));
    }

    [Fact]
    public void Search_ThesisTagHasNoImplicitRequirementBehavior()
    {
        var matchingTag = new Tag("matching");
        var thesisTag = new Tag("Thesis");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(matchingTag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var selectedItem = TaggedItem("selected", matchingTag, 10);
        var thesisItem = TaggedItem("ordinary thesis tag", thesisTag, 10);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                selectedItem,
                thesisItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "selected" }, actual: workTexts);
    }

    [Fact]
    public void Search_RequiredContentIsRegisteredWithMmr()
    {
        var repeatedTag = new Tag("repeated");
        var diverseTag = new Tag("diverse");
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(repeatedTag, 1),
            new ConfiguredTagWeight(diverseTag, 1),
        ]));
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 0.5f));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var alwaysItem = RequiredTaggedItem(
            "always",
            ItemRequirement.Always,
            repeatedTag,
            10);
        var redundantItem = TaggedItem("redundant", repeatedTag, 9);
        var diverseItem = TaggedItem("diverse", diverseTag, 5);
        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                alwaysItem,
                redundantItem,
                diverseItem),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(
            expected: new[] { "always", "diverse" },
            actual: workTexts);
    }

    [Fact]
    public void Search_DependencyCycleThrows()
    {
        var tag = new Tag("a");
        var first = TaggedItem("first", tag, 10);
        var second = TaggedItemDependingOn("second", [first], tag, 9);
        SetDependencies(first, second);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var search = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => search.Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                first,
                second),
        ], NoOpProgressReporter.Instance));
        Assert.Contains(expectedSubstring: "Cycle detected in DependsOn", actualString: exception.Message);
    }

    [Fact]
    public void Search_SharedDependenciesAreIncludedOnce()
    {
        var tag = new Tag("a");
        var dependency = Item("dependency");
        var first = TaggedItemDependingOn("first", [dependency], tag, 10);
        var second = TaggedItemDependingOn("second", [dependency], tag, 9);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 3;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                first,
                second,
                dependency),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(
            expected: new[] { "dependency", "first", "second" },
            actual: workTexts);
    }

    [Fact]
    public void Search_LowerBoundDoesNotRemoveRequiredDependencies()
    {
        var tag = new Tag("a");
        var dependency = TaggedItem("dependency", tag, 1);
        var dependent = TaggedItemDependingOn("dependent", [dependency], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
                opts.ScoreLowerBound = 5;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                dependency,
                dependent),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "dependency", "dependent" }, actual: workTexts);
    }

    [Fact]
    public void Search_AfterDoesNotSelectUnmatchedPredecessor()
    {
        var tag = new Tag("a");
        var predecessor = Item("predecessor");
        var ordered = TaggedItemAfter("ordered", [predecessor], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                ordered,
                predecessor),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "ordered" }, actual: workTexts);
        var singleDiagnostic = Assert.Single(result.Diagnostics.Items);
        Assert.Equal(expected: SelectionItemReason.Direct, actual: singleDiagnostic.Reason);
        var singleBudget = Assert.Single(result.Diagnostics.Budgets);
        Assert.Equal(expected: 1, actual: singleBudget.ActualCount);
    }

    [Fact]
    public void Search_AfterOrdersPredecessorWhenBothAreSelected()
    {
        var tag = new Tag("a");
        var predecessor = TaggedItem("predecessor", tag, 9);
        var ordered = TaggedItemAfter("ordered", [predecessor], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                ordered,
                predecessor),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "predecessor", "ordered" }, actual: workTexts);
        Assert.All(
            result.Diagnostics.Items,
            trace => Assert.Equal(expected: SelectionItemReason.Direct, actual: trace.Reason));
    }

    [Fact]
    public void Search_AfterSupportsTransitiveOrderingAmongSelectedItems()
    {
        var tag = new Tag("a");
        var first = TaggedItem("first", tag, 8);
        var second = TaggedItemAfter("second", [first], tag, 9);
        var third = TaggedItemAfter("third", [second], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 3;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                third,
                second,
                first),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "first", "second", "third" }, actual: workTexts);
    }

    [Fact]
    public void Search_AfterIsTransitiveThroughUnselectedItems()
    {
        var tag = new Tag("a");
        var third = TaggedItem("third", tag, 8);
        var second = ItemAfter("second", [third]);
        var first = TaggedItemAfter("first", [second], tag, 10);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
                opts.ScoreLowerBound = 1;
            });

        var result = builder.Build()
            .Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                first,
                second,
                third),
        ], NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "third", "first" }, actual: workTexts);
    }

    [Fact]
    public void Search_OrderOnlyCycleThrows()
    {
        var tag = new Tag("a");
        var first = TaggedItem("first", tag, 10);
        var second = TaggedItemAfter("second", [first], tag, 9);
        SetAfter(first, second);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 2;
            });

        var search = builder.Build();
        var exception = Assert.Throws<InvalidOperationException>(() => search.Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                first,
                second),
        ], NoOpProgressReporter.Instance));

        Assert.Contains(expectedSubstring: "Cycle detected in ordering relationships", actualString: exception.Message);
    }

    [Fact]
    public void Search_MixedDependencyAndOrderingCycleThrows()
    {
        var tag = new Tag("a");
        var first = TaggedItem("first", tag, 10);
        var second = ItemAfter("second", [first]);
        SetDependencies(first, second);
        var builder = NewBuilder(WeightedTags.Create([
            new ConfiguredTagWeight(tag, 1),
        ]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            opts =>
            {
                opts.ItemBudget = 1;
            });

        var search = builder.Build();
        var exception = Assert.Throws<InvalidOperationException>(() => search.Run([
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                first,
                second),
        ], NoOpProgressReporter.Instance));

        Assert.Contains(expectedSubstring: "Cycle detected in ordering relationships", actualString: exception.Message);
    }

    [Fact]
    public void Search_ReportsScoringSelectionRequiredDependenciesAndAssembly()
    {
        var tag = new Tag("match");
        var dependency = Item("dependency");
        var candidate = TaggedItemDependingOn(
            "candidate",
            [dependency],
            tag,
            10);
        var required = RequiredItem(
            "required",
            ItemRequirement.IfAny);
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            e => e.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = 3;
            });
        var progress = new ProgressTestReporter();

        var result = builder.Build()
            .Run(
            [
                Experience(
                    "work",
                    ExperienceType.Job,
                    2025,
                    candidate,
                    dependency,
                    required),
            ],
            progress);

        var orderedTexts = SectionTexts(result, WorkKey)
            .Order()
            .ToArray();
        Assert.Equal(
            expected: new[] { "candidate", "dependency", "required" },
            actual: orderedTexts);
        Assert.Equal(expected: new ProgressReport(CompletedWorkUnits: 7, TotalWorkUnits: 7, "Matching experiences"), actual: progress.Last);
        Assert.Contains(
            progress.Reports,
            static report => report.Detail?.Contains(
                "scanned and scored",
                StringComparison.Ordinal) == true);
        Assert.Contains(
            progress.Reports,
            static report => report.Detail?.Contains(
                "required or dependent",
                StringComparison.Ordinal) == true);
        Assert.Contains(
            progress.Reports,
            static report => report.Detail?.Contains(
                "candidate selected",
                StringComparison.Ordinal) == true);
        Assert.True(IsMonotonic(progress.Reports));
    }

    [Fact]
    public void Search_NoCandidatesAndRejectedCandidates_StillCompleteRealWork()
    {
        var tag = new Tag("match");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            _ => true,
            options =>
            {
                options.ItemBudget = 1;
                options.ScoreLowerBound = 20;
            });
        var rejectedProgress = new ProgressTestReporter();

        var belowThresholdItem = TaggedItem("below threshold", tag, 10);
        _ = builder.Build()
            .Run(
            [
                Experience(
                    "work",
                    ExperienceType.Job,
                    2025,
                    belowThresholdItem),
            ],
            rejectedProgress);

        Assert.Equal(expected: 3, actual: rejectedProgress.Last.CompletedWorkUnits);
        Assert.Equal(expected: 3, actual: rejectedProgress.Last.TotalWorkUnits);
        Assert.Contains(
            rejectedProgress.Reports,
            static report => report.Detail?.Contains(
                "rejected by score",
                StringComparison.Ordinal) == true);

        var emptyProgress = new ProgressTestReporter();
        _ = builder.Build().Run([], emptyProgress);
        Assert.Equal(expected: new ProgressReport(CompletedWorkUnits: 1, TotalWorkUnits: 1, "Matching experiences"), actual: emptyProgress.Last);
    }

    [Fact]
    public void Search_RealAndNoOpProgressProduceIdenticalResults()
    {
        var tag = new Tag("match");
        var builder = NewBuilder(WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]));
        builder.Configure(
            WorkKey,
            _ => true,
            options =>
            {
                options.ItemBudget = 1;
            });
        var search = builder.Build();
        var firstItem = TaggedItem("first", tag, 10);
        var secondItem = TaggedItem("second", tag, 9);
        var experiences = new[]
        {
            Experience(
                "work",
                ExperienceType.Job,
                2025,
                firstItem,
                secondItem),
        };

        var withProgress = search.Run(
            experiences,
            new ProgressTestReporter());
        var withNoOp = search.Run(
            experiences,
            NoOpProgressReporter.Instance);

        var noOpTexts = SectionTexts(withNoOp, WorkKey);
        var progressTexts = SectionTexts(withProgress, WorkKey);
        Assert.Equal(
            expected: noOpTexts,
            actual: progressTexts);
        Assert.Equal(
            expected: withNoOp.Diagnostics.Items.Select(static item => item.DebugScore),
            actual: withProgress.Diagnostics.Items.Select(static item => item.DebugScore));
        Assert.Equal(
            expected: withNoOp.Diagnostics.Items.Select(static item => item.Reason),
            actual: withProgress.Diagnostics.Items.Select(static item => item.Reason));
    }

    private readonly record struct ExpectedDebugTagScore(string Tag, float Score);

    private static SearchBuilder NewBuilder(WeightedTags tags)
    {
        var builder = new SearchBuilder();
        builder.Tags(tags);
        return builder;
    }

    private static string[] SectionTexts(SearchResult result, ExperienceKey key)
    {
        return Texts(result.Get(key));
    }

    private static string[] Texts(ImmutableArray<Event> events)
    {
        return events
            .SelectMany(e => e.SubItems)
            .Select(x => x.Text.ToString()!)
            .ToArray();
    }

    private static bool IsMonotonic(
        IReadOnlyList<ProgressReport> reports)
    {
        double previous = 0;
        foreach (var report in reports)
        {
            var current = ProgressMath.Fraction(report);
            if (current < previous)
            {
                return false;
            }
            previous = current;
        }
        return true;
    }

    private static DateRange CompletedRange(int startYear, int endYear)
    {
        var startDate = new OptionalDateParts(Year: startYear);
        var endDate = new OptionalDateParts(Year: endYear);
        return DateRange.Completed(start: startDate, end: endDate);
    }

    private static ExperienceList Experience(
        string title,
        ExperienceType type,
        int year,
        params ExperienceListItem[] items)
    {
        var dateRange = CompletedRange(startYear: year, endYear: year + 1);
        return ExperienceInRange(
            title,
            type,
            dateRange,
            items);
    }

    private static ExperienceList ExperienceInRange(
        string title,
        ExperienceType type,
        DateRange dateRange,
        params ExperienceListItem[] items)
    {
        return new()
        {
            Title = title,
            Place = new("test"),
            DateRange = dateRange,
            Items = items.ToImmutableArray(),
            Type = type,
        };
    }

    private static ExperienceList ExperienceWithMetadata(
        string title,
        ExperienceType type,
        int year,
        params ExperienceListItem[] items)
    {
        return new()
        {
            Title = title,
            Place = new("test"),
            DateRange = CompletedRange(startYear: year, endYear: year + 1),
            Description = new PlainText
            {
                Text = "description"
            },
            Items = items.ToImmutableArray(),
            Type = type,
            Urls = ["https://example.test/experience"],
        };
    }

    private static ExperienceListItem TaggedItem(
        string text,
        Tag tag,
        int score)
    {
        var tagReference = new TagReference(tag, score);
        return Item(text, tagReference);
    }

    private static ExperienceListItem Item(
        string text,
        params TagReference[] tags)
    {
        return ItemDependingOn(text, [], tags);
    }

    private static ExperienceListItem TaggedItemDependingOn(
        string text,
        ExperienceListItem[] dependencies,
        Tag tag,
        int score)
    {
        var tagReference = new TagReference(tag, score);
        return ItemDependingOn(text, dependencies, tagReference);
    }

    private static ExperienceListItem ItemDependingOn(
        string text,
        ExperienceListItem[] dependencies,
        params TagReference[] tags)
    {
        return new()
        {
            Text = RichText.Create($"{new PlainText
            {
                Text = text
            }}"),
            Tags = tags.ToImmutableArray(),
            DependsOn = dependencies.ToImmutableArray(),
        };
    }

    private static ExperienceListItem RequiredTaggedItem(
        string text,
        ItemRequirement requirement,
        Tag tag,
        int score)
    {
        var tagReference = new TagReference(tag, score);
        return RequiredItem(text, requirement, tagReference);
    }

    private static ExperienceListItem RequiredItem(
        string text,
        ItemRequirement requirement,
        params TagReference[] tags)
    {
        return RequiredItemDependingOn(text, requirement, [], tags);
    }

    private static ExperienceListItem RequiredTaggedItemDependingOn(
        string text,
        ItemRequirement requirement,
        ExperienceListItem[] dependencies,
        Tag tag,
        int score)
    {
        var tagReference = new TagReference(tag, score);
        return RequiredItemDependingOn(text, requirement, dependencies, tagReference);
    }

    private static ExperienceListItem RequiredItemDependingOn(
        string text,
        ItemRequirement requirement,
        ExperienceListItem[] dependencies,
        params TagReference[] tags)
    {
        return new()
        {
            Text = RichText.Create($"{new PlainText
            {
                Text = text
            }}"),
            Tags = tags.ToImmutableArray(),
            DependsOn = dependencies.ToImmutableArray(),
            Required = requirement,
        };
    }

    private static ExperienceListItem TaggedItemAfter(
        string text,
        ExperienceListItem[] predecessors,
        Tag tag,
        int score)
    {
        var tagReference = new TagReference(tag, score);
        return ItemAfter(text, predecessors, tagReference);
    }

    private static ExperienceListItem ItemAfter(
        string text,
        ExperienceListItem[] predecessors,
        params TagReference[] tags)
    {
        var item = Item(text, tags);
        typeof(ExperienceListItem)
            .GetProperty(nameof(ExperienceListItem.Order))!
            .SetValue(obj: item, value: new ItemOrder
            {
                After = predecessors.ToImmutableArray(),
            });
        return item;
    }

    private static void SetDependencies(
        ExperienceListItem item,
        params ExperienceListItem[] dependencies)
    {
        typeof(ExperienceListItem)
            .GetProperty(nameof(ExperienceListItem.DependsOn))!
            .SetValue(obj: item, value: dependencies.ToImmutableArray());
    }

    private static void SetAfter(
        ExperienceListItem item,
        params ExperienceListItem[] predecessors)
    {
        typeof(ExperienceListItem)
            .GetProperty(nameof(ExperienceListItem.Order))!
            .SetValue(obj: item, value: new ItemOrder
            {
                After = predecessors.ToImmutableArray(),
            });
    }
}
