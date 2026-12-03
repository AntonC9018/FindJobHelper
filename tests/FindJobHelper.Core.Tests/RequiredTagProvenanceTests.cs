using System.Collections.Immutable;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class RequiredTagProvenanceTests
{
    private static readonly ExperienceKey WorkKey = new("Work");

    [Fact]
    public void Match_DirectBoostAppliesOnlyToExactTagsAndFullAliases()
    {
        var builder = new TagsDatabaseBuilder();
        var direct = builder.Tag("Direct", "Alias");
        var partial = builder.Tag("Partial");
        var oneWay = builder.Tag("One Way");
        var middle = builder.Tag("Middle");
        var transitive = builder.Tag("Transitive");
        direct.IsIncludedIn(partial)
            .By(0.6f)
            .WhichIsIncludedInIt()
            .By(0.2f);
        direct.IsIncludedIn(oneWay)
            .Fully()
            .WhichIsIncludedInIt()
            .By(0.2f);
        direct.IsIncludedIn(middle)
            .By(0.9f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        middle.IsIncludedIn(transitive)
            .By(0.9f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        var query = Build(builder).Weighted([new NamedTagWeight("Direct", 1)]);

        AssertMatch("Direct", expectedBase: 10, expectedDirect: 10, expectedBonus: 5);
        AssertMatch("Alias", expectedBase: 10, expectedDirect: 10, expectedBonus: 5);
        AssertMatch("Partial", expectedBase: 6, expectedDirect: 0, expectedBonus: 0);
        AssertMatch("One Way", expectedBase: 10, expectedDirect: 0, expectedBonus: 0);
        AssertMatch("Transitive", expectedBase: 8, expectedDirect: 0, expectedBonus: 0);

        AssertOriginDirect(query, "Direct", expectedDirect: true);
        AssertOriginDirect(query, "Alias", expectedDirect: true);
        AssertOriginDirect(query, "Partial", expectedDirect: false);
        AssertOriginDirect(query, "One Way", expectedDirect: false);
        AssertOriginDirect(query, "Transitive", expectedDirect: false);

        void AssertOriginDirect(
            WeightedTags queryTags,
            string tagName,
            bool expectedDirect)
        {
            var found = queryTags.TryGetValue(new(tagName), out var projection);
            Assert.True(found);
            var origin = Assert.Single(projection.Origins);
            Assert.Equal(expected: expectedDirect, actual: origin.IsDirect);
        }

        void AssertMatch(
            string tag,
            float expectedBase,
            float expectedDirect,
            float expectedBonus)
        {
            var scored = query.Match([new(new(tag), 10)], directMatchBoost: 0.5f);
            var match = Assert.Single(scored.Matches);
            Assert.Equal(expected: expectedBase, actual: match.BaseContribution, tolerance: 0.0001f);
            Assert.Equal(expected: expectedDirect, actual: match.DirectContribution, tolerance: 0.0001f);
            Assert.Equal(expected: expectedBonus, actual: match.DirectMatchBonus, tolerance: 0.0001f);
            Assert.Equal(
                expected: expectedBase + expectedBonus,
                actual: match.RelevanceContribution,
                tolerance: 0.0001f);
        }
    }

    [Fact]
    public void Match_UsesWeakerDirectContributionWhenIndirectMatchIsStronger()
    {
        var builder = new TagsDatabaseBuilder();
        var indirect = builder.Tag("Indirect");
        var target = builder.Tag("Target");
        indirect.IsIncludedIn(target)
            .Fully()
            .WhichIsIncludedInIt()
            .By(0.1f);
        var query = Build(builder)
            .Weighted([
            new NamedTagWeight("Indirect", 1),
            new NamedTagWeight("Target", 0.4f),
        ]);

        var scored = query.Match(
            [new(new("Target"), 10)],
            directMatchBoost: 0.5f);
        var match = Assert.Single(scored.Matches);

        Assert.Equal(expected: 1, actual: match.Projection.MaximumCoefficient);
        Assert.Equal(expected: 0.4f, actual: match.Projection.MaximumDirectCoefficient);
        Assert.Equal(expected: 10, actual: match.BaseContribution);
        Assert.Equal(expected: 4, actual: match.DirectContribution);
        Assert.Equal(expected: 2, actual: match.DirectMatchBonus);
        Assert.Equal(expected: 12, actual: match.RelevanceContribution);
        Assert.Equal(expected: 10, actual: scored.BaseRelevance);
        Assert.Equal(expected: 2, actual: scored.DirectMatchBonus);
        Assert.Equal(expected: 12, actual: scored.Sum);
        Assert.Equal(expected: 14, actual: scored.RequirementCoverage.Values.Sum());
    }

    [Fact]
    public void Match_AddsPerTagBonusesAndDoesNotBoostNonPositiveContributions()
    {
        var first = new Tag("First");
        var second = new Tag("Second");
        var query = WeightedTags.Create([
            new ConfiguredTagWeight(first, 1),
            new ConfiguredTagWeight(second, 0.5f),
        ]);

        var positive = query.Match([
            new(first, 10),
            new(second, 8),
        ], directMatchBoost: 0.5f);
        var negative = query.Match([
            new(first, -10),
        ], directMatchBoost: 0.5f);

        Assert.Equal(expected: 14, actual: positive.BaseRelevance);
        Assert.Equal(expected: 7, actual: positive.DirectMatchBonus);
        Assert.Equal(expected: 21, actual: positive.Sum);
        var negativeMatch = Assert.Single(negative.Matches);
        Assert.Equal(expected: 0, actual: negativeMatch.DirectMatchBonus);
        Assert.Equal(expected: -10, actual: negative.Sum);
    }

    [Fact]
    public void Match_BoostsDoNotAlterRequirementCoverage()
    {
        var builder = new TagsDatabaseBuilder();
        var exact = builder.Tag("Exact");
        var indirect = builder.Tag("Indirect");
        exact.IsIncludedIn(indirect)
            .By(0.5f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        var query = Build(builder).Weighted([new NamedTagWeight("Exact", 1)]);
        var exactRef = new TagReference(new("Exact"), 4);
        var indirectRef = new TagReference(new("Indirect"), 6);
        var tags = ImmutableArray.Create(
            item1: exactRef,
            item2: indirectRef);

        var unboosted = query.Match(tags);
        var boosted = query.Match(tags, directMatchBoost: 2);

        Assert.Equal(
            expected: unboosted.RequirementCoverage.OrderBy(static x => x.Key.Name),
            actual: boosted.RequirementCoverage.OrderBy(static x => x.Key.Name));
        Assert.Equal(
            expected: unboosted.RequirementGroupCoverage.OrderBy(
                static x => x.Key.CanonicalTag.Name),
            actual: boosted.RequirementGroupCoverage.OrderBy(
                static x => x.Key.CanonicalTag.Name));
        Assert.Equal(expected: 7, actual: unboosted.Sum);
        Assert.Equal(expected: 15, actual: boosted.Sum);
    }

    [Fact]
    public void Weighted_AliasesUseOneCanonicalGroupAndMaximumWeight()
    {
        var builder = new TagsDatabaseBuilder();
        var dotnet = builder.Tag(".NET", "DotNet", "C#");
        var unity = builder.Tag("Unity");
        dotnet.IsIncludedIn(unity)
            .By(0.5f)
            .WhichIsIncludedInIt()
            .By(0.2f);
        var database = Build(builder);
        var equalWeights = database.Weighted([
            new NamedTagWeight("C#", 1.5f),
            new NamedTagWeight(".NET", 1.5f),
        ]);

        var group = Assert.Single(equalWeights.RequiredTagGroups);
        Assert.Equal(expected: ".NET", actual: group.CanonicalTag.Name);
        Assert.Equal(expected: 1.5f, actual: group.MaximumWeight);
        Assert.Equal(
            expected: new[] { "C#", ".NET" },
            actual: group.ConfiguredTags.Select(x => x.Tag.Name));
        AssertProjection(equalWeights, ".NET", 1.5f, group);
        AssertProjection(equalWeights, "C#", 1.5f, group);
        AssertProjection(equalWeights, "Unity", 0.75f, group);

        var matches = equalWeights.Match([
            new(new(".NET"), 2),
            new(new("Unity"), 4),
        ]);

        Assert.Equal(expected: 6, actual: matches.Sum);
        var singleCoverage = Assert.Single(matches.RequirementCoverage);
        Assert.Equal(expected: 6, actual: singleCoverage.Value);
        Assert.All(
            matches.Matches,
            match =>
            {
                var origin = Assert.Single(match.Projection.Origins);
                Assert.Same(expected: group, actual: origin.RequiredTagGroup);
            });

        var unequalWeights = database.Weighted([
            new NamedTagWeight("C#", 1),
            new NamedTagWeight(".NET", 2),
        ]);
        var unequalGroup = Assert.Single(unequalWeights.RequiredTagGroups);
        Assert.Equal(expected: 2, actual: unequalGroup.MaximumWeight);
        AssertProjection(
            unequalWeights,
            "Unity",
            expectedMaximum: 1,
            unequalGroup);
    }

    [Fact]
    public void Match_KeepsUnequalOriginsWhileRawUsesMaximum()
    {
        var fixture = UnequalOriginDatabase();
        var query = fixture.Database.Weighted([
            new NamedTagWeight(fixture.First.Name, 1),
            new NamedTagWeight(fixture.Second.Name, 1),
        ]);

        var found = query.TryGetValue(fixture.Target, out var projection);
        Assert.True(found);
        Assert.Equal(expected: 0.8f, actual: projection.MaximumCoefficient, tolerance: 0.0001f);
        Assert.Equal(
            expected: new[] { 0.8f, 0.6f },
            actual: projection.Origins
                .Select(x => x.Coefficient)
                .OrderDescending()
                .ToArray());

        var matches = query.Match([new(fixture.Target, 10)]);
        Assert.Equal(expected: 8, actual: matches.Sum);
        Assert.Equal(
            expected: new[] { 8f, 6f },
            actual: matches.RequirementCoverage.Values
                .OrderDescending()
                .ToArray());

        var mmr = new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 10,
            SaturationPenalty: 0);
        var sharedTargetItem = Item("shared target", new TagReference(fixture.Target, 20));
        var firstExactItem = Item("first exact", new TagReference(fixture.First, 8));
        var secondExactItem = Item("second exact", new TagReference(fixture.Second, 7));
        var result = Run(
            query,
            minimum: 3,
            maximum: 3,
            mmr: mmr,
            sharedTargetItem,
            firstExactItem,
            secondExactItem);

        var firstExact = Trace(result, "first exact");
        var secondExact = Trace(result, "second exact");
        Assert.Equal(
            expected: 0.8f,
            actual: firstExact.ScoreBreakdown.MaximumCosineSimilarity,
            tolerance: 0.0001f);
        Assert.Equal(
            expected: 0.6f,
            actual: secondExact.ScoreBreakdown.MaximumCosineSimilarity,
            tolerance: 0.0001f);
    }

    [Fact]
    public void Weighted_TransitiveTargetsRetainOnlyTheExplicitOrigin()
    {
        var builder = new TagsDatabaseBuilder();
        var a = builder.Tag("A");
        var b = builder.Tag("B");
        var c = builder.Tag("C");
        var d = builder.Tag("D");
        var alternate = builder.Tag("Alternate");
        Link(left: a, right: b, 0.9f);
        Link(left: b, right: c, 0.9f);
        Link(left: c, right: d, 0.9f);
        Link(left: a, right: alternate, 0.85f);
        Link(left: alternate, right: d, 0.85f);
        var database = Build(builder);
        var query = database.Weighted([new NamedTagWeight("A", 1)]);
        var group = Assert.Single(query.RequiredTagGroups);

        AssertProjection(query, "B", 0.9f, group);
        AssertProjection(query, "C", 0.8f, group);
        var dProjection = AssertProjection(query, "D", 0.7f, group);
        Assert.Single(dProjection.Origins);

        foreach (var target in new[] { new Tag("B"), new Tag("C"), new Tag("D") })
        {
            var coverage = query.Match([new(target, 10)]).RequirementCoverage;
            var requirement = Assert.Single(coverage);
            Assert.Equal(expected: group.CanonicalTag, actual: requirement.Key);
            Tag[] unexpectedTags = [new("B"), new("C"), new("Alternate")];
            Assert.DoesNotContain(coverage.Keys, unexpectedTags.Contains);
        }
    }

    [Theory]
    [InlineData("Unity", 0.5f)]
    [InlineData("Game Programming", 0.4f)]
    public void IndirectCandidateCannotEscapeCanonicalSaturation(
        string indirectTagName,
        float overlap)
    {
        var builder = new TagsDatabaseBuilder();
        var dotnet = builder.Tag(".NET", "C#");
        var indirect = builder.Tag(indirectTagName);
        var diverse = builder.Tag("Playwright");
        dotnet.IsIncludedIn(indirect)
            .By(overlap)
            .WhichIsIncludedInIt()
            .By(0.1f);
        var database = Build(builder);
        var query = database.Weighted([
            new NamedTagWeight(".NET", 1),
            new NamedTagWeight("Playwright", 1),
        ]);

        var mmr = new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 0.5f);
        var dotnetTag = new Tag(".NET");
        var indirectTag = new Tag(indirectTagName);
        var playwrightTag = new Tag("Playwright");
        var exactItem = Item("exact", new TagReference(dotnetTag, 10));
        var indirectItem = Item("indirect", new TagReference(indirectTag, 10));
        var diverseItem = Item("diverse", new TagReference(playwrightTag, 4));
        var result = Run(
            query,
            minimum: 3,
            maximum: 3,
            mmr: mmr,
            exactItem,
            indirectItem,
            diverseItem);

        var exact = Trace(result, "exact");
        var indirectTrace = Trace(result, "indirect");
        var diverseTrace = Trace(result, "diverse");
        Assert.True(
            exact.ScoreBreakdown.SelectionOrdinal
            < diverseTrace.ScoreBreakdown.SelectionOrdinal);
        Assert.True(
            diverseTrace.ScoreBreakdown.SelectionOrdinal
            < indirectTrace.ScoreBreakdown.SelectionOrdinal);
        Assert.Equal(
            expected: 1,
            actual: indirectTrace.ScoreBreakdown.Saturation,
            tolerance: 0.0001f);
        var indirectCoverage = Assert.Single(indirectTrace.Matches.RequirementCoverage);
        Assert.Equal(expected: ".NET", actual: indirectCoverage.Key.Name);
    }

    [Fact]
    public void PureRelevanceAndLowerBoundContinueUsingMaximumRawRelevance()
    {
        var fixture = UnequalOriginDatabase();
        var query = fixture.Database.Weighted([
            new NamedTagWeight(fixture.First.Name, 1),
            new NamedTagWeight(fixture.Second.Name, 1),
        ]);
        var pureRelevance = new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0);

        var sharedCoverageItem = Item("shared coverage", new TagReference(fixture.Target, 10));
        var higherRawItem = Item("higher raw", new TagReference(fixture.First, 9));
        var selected = Run(
            query,
            minimum: 0,
            maximum: 1,
            mmr: pureRelevance,
            sharedCoverageItem,
            higherRawItem);

        var selectedEvent = Assert.Single(selected.Get(WorkKey));
        var selectedSubItem = Assert.Single(selectedEvent.SubItems);
        Assert.Equal(expected: "higher raw", actual: selectedSubItem.Text.ToString());
        Assert.Equal(expected: 8, actual: query.Match([new(fixture.Target, 10)]).Sum);
        Assert.Equal(
            expected: 14,
            actual: query.Match([new(fixture.Target, 10)])
                .RequirementCoverage.Values
                .Sum());

        var thresholdItem = Item("shared coverage", new TagReference(fixture.Target, 10));
        var thresholded = Run(
            query,
            minimum: 0,
            maximum: 1,
            mmr: pureRelevance,
            scoreLowerBound: 8.5f,
            thresholdItem);
        Assert.Empty(thresholded.Get(WorkKey));
    }

    [Fact]
    public void RequiredAndDependencyItemsRegisterCoverageBeforeRanking()
    {
        var fixture = IndirectCoverageDatabase();
        var query = fixture.Database.Weighted([
            new NamedTagWeight(fixture.DotNet.Name, 1),
            new NamedTagWeight(fixture.Diverse.Name, 1),
        ]);
        var mmr = new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 0.5f);

        var required = Item(
            "required indirect",
            ItemRequirement.Always,
            [],
            new TagReference(fixture.Unity, 10));
        var redundantIndirect = Item("redundant indirect", new TagReference(fixture.Game, 10));
        var diverseRequired = Item("diverse", new TagReference(fixture.Diverse, 3));
        var requiredResult = Run(
            query,
            minimum: 0,
            maximum: 2,
            mmr: mmr,
            required,
            redundantIndirect,
            diverseRequired);
        Assert.Equal(
            expected: new[] { "required indirect", "diverse" },
            actual: Texts(requiredResult));

        var dependency = Item("dependency indirect", new TagReference(fixture.Unity, 10));
        var dependent = Item(
            "dependent",
            ItemRequirement.None,
            [dependency],
            new TagReference(fixture.Diverse, 10));
        var afterDependency = Item("after dependency", new TagReference(fixture.Game, 10));
        var dependencyResult = Run(
            query,
            minimum: 3,
            maximum: 3,
            mmr: mmr,
            dependent,
            afterDependency,
            dependency);
        var dependencyTrace = Trace(
            dependencyResult,
            "dependency indirect");
        var laterTrace = Trace(dependencyResult, "after dependency");
        Assert.Equal(expected: SelectionItemReason.Dependency, actual: dependencyTrace.Reason);
        Assert.True(
            dependencyTrace.ScoreBreakdown.SelectionOrdinal
            < laterTrace.ScoreBreakdown.SelectionOrdinal);
        Assert.True(laterTrace.ScoreBreakdown.Saturation > 0);
    }

    [Fact]
    public void MinimumFilledItemsRegisterCoverageBeforeTheNextMinimum()
    {
        var fixture = IndirectCoverageDatabase();
        var query = fixture.Database.Weighted([new NamedTagWeight(fixture.DotNet.Name, 1)]);
        var mmr = new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 1);
        var exactItem = Item("exact", new TagReference(fixture.DotNet, 10));
        var firstMinimumItem = Item("first minimum", new TagReference(fixture.Unity, 10));
        var secondMinimumItem = Item("second minimum", new TagReference(fixture.Game, 10));

        var result = Run(
            query,
            minimum: 3,
            maximum: 3,
            mmr: mmr,
            exactItem,
            firstMinimumItem,
            secondMinimumItem);

        var firstMinimum = Trace(result, "first minimum");
        var secondMinimum = Trace(result, "second minimum");
        Assert.Equal(
            expected: 1,
            actual: firstMinimum.ScoreBreakdown.Saturation,
            tolerance: 0.0001f);
        Assert.Equal(
            expected: 2,
            actual: secondMinimum.ScoreBreakdown.Saturation,
            tolerance: 0.0001f);
        Assert.True(secondMinimum.DebugScore < 0);
        Assert.Equal(
            expected: secondMinimum.ScoreBreakdown.NormalizedMmrScore,
            actual: secondMinimum.DebugScore);
    }

    private readonly record struct UnequalOriginTagFixture(
        TagsDatabase Database,
        Tag First,
        Tag Second,
        Tag Target);

    private readonly record struct IndirectCoverageTagFixture(
        TagsDatabase Database,
        Tag DotNet,
        Tag Unity,
        Tag Game,
        Tag Diverse);

    private static UnequalOriginTagFixture UnequalOriginDatabase()
    {
        var builder = new TagsDatabaseBuilder();
        var first = builder.Tag("First");
        var second = builder.Tag("Second");
        var target = builder.Tag("Target");
        first.IsIncludedIn(target)
            .By(0.8f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        second.IsIncludedIn(target)
            .By(0.6f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        var database = Build(builder);
        var firstTag = new Tag(first.Name);
        var secondTag = new Tag(second.Name);
        var targetTag = new Tag(target.Name);
        return new(
            Database: database,
            First: firstTag,
            Second: secondTag,
            Target: targetTag);
    }

    private static IndirectCoverageTagFixture IndirectCoverageDatabase()
    {
        var builder = new TagsDatabaseBuilder();
        var dotnet = builder.Tag(".NET", "C#");
        var unity = builder.Tag("Unity");
        var game = builder.Tag("Game Programming");
        var diverse = builder.Tag("Playwright");
        dotnet.IsIncludedIn(unity)
            .By(0.5f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        dotnet.IsIncludedIn(game)
            .By(0.4f)
            .WhichIsIncludedInIt()
            .By(0.1f);
        var database = Build(builder);
        var dotnetTag = new Tag(dotnet.Name);
        var unityTag = new Tag(unity.Name);
        var gameTag = new Tag(game.Name);
        var diverseTag = new Tag(diverse.Name);
        return new(
            Database: database,
            DotNet: dotnetTag,
            Unity: unityTag,
            Game: gameTag,
            Diverse: diverseTag);
    }

    private static void Link(
        TagBuilder left,
        TagBuilder right,
        float overlap)
    {
        left.IsIncludedIn(right)
            .By(overlap)
            .WhichIsIncludedInIt()
            .By(overlap);
    }

    private static TagsDatabase Build(TagsDatabaseBuilder builder)
    {
        var result = builder.Build();
        Assert.Empty(result.Errors ?? []);
        return result.Database!;
    }

    private static WeightedTagProjection AssertProjection(
        WeightedTags query,
        string target,
        float expectedMaximum,
        RequiredTagGroup expectedGroup)
    {
        Assert.True(query.TryGetValue(new(target), out var projection));
        Assert.Equal(
            expected: expectedMaximum,
            actual: projection.MaximumCoefficient,
            tolerance: 0.0001f);
        Assert.Contains(
            projection.Origins,
            origin => ReferenceEquals(
                objA: expectedGroup,
                objB: origin.RequiredTagGroup));
        return projection;
    }

    private static SearchResult Run(
        WeightedTags query,
        int minimum,
        int maximum,
        MmrOptions mmr,
        params ExperienceListItem[] items)
    {
        return Run(
            query,
            minimum: minimum,
            maximum: maximum,
            mmr,
            scoreLowerBound: 0,
            items);
    }

    private static SearchResult Run(
        WeightedTags query,
        int minimum,
        int maximum,
        MmrOptions mmr,
        float scoreLowerBound,
        params ExperienceListItem[] items)
    {
        var builder = new SearchBuilder();
        builder.Tags(query);
        builder.Mmr(mmr);
        builder.Configure(
            WorkKey,
            static _ => true,
            options =>
            {
                options.MinItemBudget = minimum;
                options.ItemBudget = maximum;
                options.ScoreLowerBound = scoreLowerBound;
            });
        var startDate = new OptionalDateParts(2025);
        var endDate = new OptionalDateParts(2026);
        return builder.Build()
            .Run([
            new()
            {
                Title = "work",
                Place = new("test"),
                DateRange = DateRange.Completed(start: startDate, end: endDate),
                Type = ExperienceType.Job,
                Items = items.ToImmutableArray(),
            },
        ], NoOpProgressReporter.Instance);
    }

    private static SelectionItemTrace Trace(
        SearchResult result,
        string text)
    {
        return Assert.Single(
            result.Diagnostics.Items,
            x => x.Item.Text.ToString() == text);
    }

    private static string[] Texts(SearchResult result)
    {
        return result.Get(WorkKey)
            .SelectMany(x => x.SubItems)
            .Select(x => x.Text.ToString()!)
            .ToArray();
    }

    private static ExperienceListItem Item(
        string text,
        params TagReference[] tags)
    {
        return Item(text, ItemRequirement.None, [], tags);
    }

    private static ExperienceListItem Item(
        string text,
        ItemRequirement required,
        ImmutableArray<ExperienceListItem> dependencies,
        params TagReference[] tags)
    {
        return new()
        {
            Text = new PlainText
            {
                Text = text
            },
            Required = required,
            DependsOn = dependencies,
            Tags = tags.ToImmutableArray(),
        };
    }
}
