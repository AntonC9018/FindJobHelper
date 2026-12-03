using System.Collections.Immutable;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class ExperienceListSorterTests
{
    [Fact]
    public void OrderItems_InterleavedSelectedGroupsBecomeContiguousAtEarliestMember()
    {
        var a1 = Item("a1");
        var b1 = Item("b1");
        var a2 = Item("a2");
        var ungrouped = Item("ungrouped");
        var b2 = Item("b2");
        var list = List(
            [a1, b1, a2, ungrouped, b2],
            new ExperienceItemGroup
            {
                Id = "a",
                Items = [a1, a2]
            },
            new ExperienceItemGroup
            {
                Id = "b",
                Items = [b1, b2]
            });

        var ordered = list.OrderItems([b1, a1, ungrouped, b2, a2]);

        Assert.Equal(
            expected: ["b1", "b2", "a1", "a2", "ungrouped"],
            actual: ordered.Select(item => item.Text.ToString()));
    }

    [Fact]
    public void OrderItems_PartialGroupSelectionDoesNotAddMembers()
    {
        var a1 = Item("a1");
        var other = Item("other");
        var a2 = Item("a2");
        var list = List(
            [a1, other, a2],
            new ExperienceItemGroup
            {
                Id = "a",
                Items = [a1, a2]
            });

        var ordered = list.OrderItems([other, a2]);

        Assert.Equal(expected: ["other", "a2"], actual: ordered.Select(item => item.Text.ToString()));
    }

    [Fact]
    public void OrderItems_GroupInterleavingConstraintThrowsClearConflict()
    {
        var a1 = Item("a1");
        var middle = new ExperienceListItem
        {
            Text = RichText.Create($"{Text("middle")}"),
            Order = new()
            {
                After = [a1]
            },
        };
        var a2 = new ExperienceListItem
        {
            Text = RichText.Create($"{Text("a2")}"),
            Order = new()
            {
                After = [middle]
            },
        };
        var list = List(
            [a1, middle, a2],
            new ExperienceItemGroup
            {
                Id = "a",
                Items = [a1, a2]
            });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            list.OrderItems([a1, middle, a2]));

        Assert.Contains(expectedSubstring: "interleave", actualString: exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expectedSubstring: "group", actualString: exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OrderItems_RejectsForeignAndMultiplyGroupedItems()
    {
        var member = Item("member");
        var foreign = Item("foreign");
        var foreignList = List(
            [member],
            new ExperienceItemGroup
            {
                Id = "foreign",
                Items = [foreign]
            });
        var foreignException = Assert.Throws<InvalidExperienceListConfigurationException>(() =>
            foreignList.OrderItems([member]));
        Assert.Contains(
            expectedSubstring: "does not belong",
            actualString: foreignException.Message,
            StringComparison.Ordinal);

        var duplicateList = List(
            [member],
            new ExperienceItemGroup
            {
                Id = "one",
                Items = [member]
            },
            new ExperienceItemGroup
            {
                Id = "two",
                Items = [member]
            });
        var duplicateException = Assert.Throws<InvalidOperationException>(() =>
            duplicateList.OrderItems([member]));
        Assert.Contains(
            expectedSubstring: "more than one",
            actualString: duplicateException.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AllEvents_OrderAfterOrdersItemsWithoutChangingSelection()
    {
        var predecessor = Item("predecessor");
        var ordered = new ExperienceListItem
        {
            Text = RichText.Create($"{Text("ordered")}"),
            Order = new()
            {
                After = [predecessor],
            },
        };
        var list = new ExperienceList
        {
            Title = "test",
            Place = new("test"),
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Items = [ordered, predecessor],
            Type = ExperienceType.Job,
        };

        var texts = Assert.Single(new[] { list }.AllEvents())
            .SubItems
            .Select(x => x.Text.ToString()!)
            .ToArray();

        Assert.Equal(expected: new[] { "predecessor", "ordered" }, actual: texts);
    }

    [Fact]
    public void AllEvents_SelectedFrontItemAppearsFirst()
    {
        var ordinary = Item("ordinary");
        var front = FrontItem("front");
        var list = List(ordinary, front);

        var texts = Assert.Single(new[] { list }.AllEvents())
            .SubItems
            .Select(x => x.Text.ToString()!)
            .ToArray();

        Assert.Equal(expected: new[] { "front", "ordinary" }, actual: texts);
    }

    [Fact]
    public void AllEvents_ExplicitRelationshipCanReorderFrontItems()
    {
        var secondFront = FrontItem("second front");
        var firstFront = new ExperienceListItem
        {
            Text = RichText.Create($"{Text("first front")}"),
            Order = new()
            {
                Move = ItemMove.ToFront,
                After = [secondFront],
            },
        };
        var list = List(
            firstFront,
            secondFront,
            Item("ordinary"));

        var texts = Assert.Single(new[] { list }.AllEvents())
            .SubItems
            .Select(x => x.Text.ToString()!)
            .ToArray();

        Assert.Equal(
            expected: new[] { "second front", "first front", "ordinary" },
            actual: texts);
    }

    [Fact]
    public void AllEvents_MutuallyExclusiveItemsKeepFirstDeclaration()
    {
        var first = Item("first");
        var excluded = Item("excluded");
        var unrelated = Item("unrelated");
        var list = List(first, excluded, unrelated);
        list = new ExperienceList
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Items = list.Items,
            Type = list.Type,
            ItemExclusionSets =
            [
                new ExperienceItemExclusionSet
                {
                    Items = [first, excluded],
                },
            ],
        };

        var texts = Assert.Single(new[] { list }.AllEvents())
            .SubItems
            .Select(static item => item.Text.ToString())
            .ToArray();

        Assert.Equal(expected: new[] { "first", "unrelated" }, actual: texts);
    }

    [Fact]
    public void AllEvents_OmitsItemWhoseDependencyWasExcluded()
    {
        var winner = Item("winner");
        var excludedDependency = Item("excluded dependency");
        var dependent = new ExperienceListItem
        {
            Text = RichText.Create($"{Text("dependent")}"),
            DependsOn = [excludedDependency],
        };
        var list = List(winner, dependent, excludedDependency);
        list = new ExperienceList
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Items = list.Items,
            Type = list.Type,
            ItemExclusionSets =
            [
                new ExperienceItemExclusionSet
                {
                    Items = [winner, excludedDependency],
                },
            ],
        };

        var texts = Assert.Single(new[] { list }.AllEvents())
            .SubItems
            .Select(static item => item.Text.ToString())
            .ToArray();

        Assert.Equal(expected: new[] { "winner" }, actual: texts);
    }

    [Fact]
    public void Search_UnmatchedFrontItemRemainsUnselected()
    {
        var tag = new Tag("match");

        var texts = SelectTexts(
            tags: WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]),
            budget: 1,
            scoreLowerBound: 0,
            mmr: MmrOptions.Default,
            items:
            [
                FrontItem("front"),
                TaggedItem("selected", tag, 10),
            ]);

        Assert.Equal(expected: new[] { "selected" }, actual: texts);
    }

    [Fact]
    public void Search_MultipleFrontItemsFormStableDeclarationOrderPrefix()
    {
        var tag = new Tag("match");
        var mmr = new MmrOptions(
            RelevanceWeight: 1,
            SaturationQuota: 1,
            SaturationPenalty: 0);

        var texts = SelectTexts(
            tags: WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]),
            budget: 3,
            scoreLowerBound: 0,
            mmr: mmr,
            items:
            [
                FrontTaggedItem("front-first", tag, 8),
                TaggedItem("ordinary", tag, 10),
                FrontTaggedItem("front-second", tag, 9),
            ]);

        Assert.Equal(
            expected: new[] { "front-first", "front-second", "ordinary" },
            actual: texts);
    }

    [Fact]
    public void Search_ContradictoryFrontAndAfterRelationshipsThrowCycle()
    {
        var tag = new Tag("match");
        var ordinary = TaggedItem("ordinary", tag, 10);
        var front = new ExperienceListItem
        {
            Text = RichText.Create($"{Text("front")}"),
            Tags = [new(tag, 9)],
            Order = new()
            {
                Move = ItemMove.ToFront,
                After = [ordinary],
            },
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            SelectTexts(
                tags: WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]),
                budget: 2,
                scoreLowerBound: 0,
                mmr: MmrOptions.Default,
                items: [ordinary, front]));

        Assert.Contains(
            expectedSubstring: "Cycle detected in ordering relationships",
            actualString: exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SelectEvents_WithPureRelevanceKeepsSimilarHighScoringItems()
    {
        var selectedText = SelectTexts(
            budget: 3,
            mmr: new(
                RelevanceWeight: 1f,
                SaturationQuota: 1,
                SaturationPenalty: 0f));

        // With pure relevance, MMR ignores redundancy and saturation, so the
        // three highest raw scores all come from the same tag cluster.
        Assert.Equal(
            expected: new[] { "repeated-best", "repeated-second", "repeated-third" },
            actual: selectedText);
    }

    [Fact]
    public void SelectEvents_WithQuotaOneDiversifiesImmediately()
    {
        var selectedText = SelectTexts(
            budget: 2,
            mmr: new(
                RelevanceWeight: 0.9f,
                SaturationQuota: 1,
                SaturationPenalty: 0.5f));

        // Quota 1 makes the second "a" item saturated. Even though it has a
        // higher raw score than "different", the different tag should win.
        Assert.Equal(expected: new[] { "repeated-best", "different" }, actual: selectedText);
    }

    [Fact]
    public void SelectEvents_WithQuotaTwoAllowsOneRepeatThenDiversifies()
    {
        var selectedText = SelectTexts(
            budget: 3,
            mmr: new(
                RelevanceWeight: 0.9f,
                SaturationQuota: 2,
                SaturationPenalty: 0.5f));

        // Quota 2 allows one repeated "a" item. The third repeated item is the
        // first one over quota, so selection switches to the different tag.
        Assert.Equal(
            expected: new[] { "repeated-best", "repeated-second", "different" },
            actual: selectedText);
    }

    [Fact]
    public void SelectEvents_DoesNotDiversifyToItemsBelowLowerBound()
    {
        var selectedText = SelectTexts(
            budget: 2,
            scoreLowerBound: 6,
            mmr: new(
                RelevanceWeight: 0.9f,
                SaturationQuota: 1,
                SaturationPenalty: 0.5f));

        // ScoreLowerBound filters out "different" before MMR runs because its
        // raw score is 5, so the selector must keep the next eligible repeat.
        Assert.Equal(expected: new[] { "repeated-best", "repeated-second" }, actual: selectedText);
    }

    [Fact]
    public void SelectEvents_MatchesItemsRelatedToQueryThroughAnotherTag()
    {
        var query = new Tag("query");
        var related = new Tag("related");
        var tags = BuildTagsDatabase(
            tags =>
        {
            tags.Query.IsIncludedIn(tags.Bridge)
                    .By(0.8f)
                    .WhichIsIncludedInIt()
                    .By(0.8f);
            tags.Bridge.IsIncludedIn(tags.Related)
                    .By(0.8f)
                    .WhichIsIncludedInIt()
                    .By(0.8f);
        });

        var relatedItem = TaggedItem("related-item", related, 10);
        var selectedText = SelectTexts(
            tags: tags.Weighted([new ConfiguredTagWeight(query, 1f)]),
            budget: 1,
            scoreLowerBound: 5,
            mmr: MmrOptions.Default,
            items: [relatedItem]);

        // TagsDatabase.Weighted is the parameter source that expands "query"
        // through "bridge" into "related", so this non-exact item still passes.
        Assert.Equal(expected: new[] { "related-item" }, actual: selectedText);
    }

    [Fact]
    public void SelectEvents_CanSelectItemThatAlsoOverlapsSelectedTags()
    {
        var selectedTag = new Tag("selected");
        var newTag = new Tag("new");
        var mmr = new MmrOptions(
            RelevanceWeight: 0.6f,
            SaturationQuota: 1,
            SaturationPenalty: 0.2f);
        var selectedBest = TaggedItem("selected-best", selectedTag, 10);
        var selectedRef = new TagReference(selectedTag, 1);
        var newTagRef = new TagReference(newTag, 8);
        var overlapPlusNew = Item(
            "overlap-plus-new",
            selectedRef,
            newTagRef);
        var onlyNewWeaker = TaggedItem("only-new-weaker", newTag, 4);

        var selectedText = SelectTexts(
            tags: WeightedTags.Create([
                new ConfiguredTagWeight(selectedTag, 1),
                new ConfiguredTagWeight(newTag, 1),
            ]),
            budget: 2,
            scoreLowerBound: 0,
            mmr: mmr,
            items: [
                selectedBest,
                overlapPlusNew,
                onlyNewWeaker,
            ]);

        // "overlap-plus-new" shares an already-selected tag, so redundancy and
        // saturation lower its MMR score. They do not exclude it, and its high
        // new-tag score still beats the weaker clean alternative.
        Assert.Equal(expected: new[] { "selected-best", "overlap-plus-new" }, actual: selectedText);
    }

    private static string[] SelectTexts(
        int budget,
        MmrOptions mmr,
        float scoreLowerBound = 0)
    {
        var tagA = new Tag("a");
        var tagB = new Tag("b");

        var repeatedBest = TaggedItem("repeated-best", tagA, 10);
        var repeatedSecond = TaggedItem("repeated-second", tagA, 9);
        var repeatedThird = TaggedItem("repeated-third", tagA, 8);
        var different = TaggedItem("different", tagB, 5);

        return SelectTexts(
            tags: WeightedTags.Create([
                new ConfiguredTagWeight(tagA, 1),
                new ConfiguredTagWeight(tagB, 1),
            ]),
            budget: budget,
            scoreLowerBound: scoreLowerBound,
            mmr: mmr,
            items: [
                repeatedBest,
                repeatedSecond,
                repeatedThird,
                different,
            ]);
    }

    private static string[] SelectTexts(
        WeightedTags tags,
        int budget,
        float scoreLowerBound,
        MmrOptions mmr,
        params ExperienceListItem[] items)
    {
        var list = List(items);

        var key = new ExperienceKey("Default");
        var builder = new SearchBuilder();
        builder.Tags(tags);
        builder.Mmr(mmr);
        builder.Configure(
            key,
            static _ => true,
            options =>
            {
                options.ItemBudget = budget;
                options.ScoreLowerBound = scoreLowerBound;
            });
        var events = builder.Build()
            .Run([list], NoOpProgressReporter.Instance)
            .Get(key);

        return Assert.Single(events)
            .SubItems
            .Select(x => x.Text.ToString()!)
            .ToArray();
    }

    private static TagsDatabase BuildTagsDatabase(Action<TestTagBuilders> configure)
    {
        var builder = new TagsDatabaseBuilder();
        var query = builder.Tag("query");
        var bridge = builder.Tag("bridge");
        var related = builder.Tag("related");
        var tags = new TestTagBuilders(
            Query: query,
            Bridge: bridge,
            Related: related);

        configure(tags);
        var result = builder.Build();
        Assert.Empty(result.Errors ?? []);
        return result.Database!;
    }

    private readonly record struct TestTagBuilders(
        TagBuilder Query,
        TagBuilder Bridge,
        TagBuilder Related);

    private static ExperienceListItem Item(
        string text,
        params TagReference[] tags)
    {
        var richText = Text(text);
        return RichTextItem(richText, tags);
    }

    private static ExperienceListItem TaggedItem(
        string text,
        Tag tag,
        int score)
    {
        var richText = Text(text);
        var tagReference = new TagReference(tag, score);
        return RichTextItem(richText, tagReference);
    }

    private static ExperienceListItem RichTextItem(
        IRichTextNode text,
        params TagReference[] tags)
    {
        return new()
        {
            Text = RichText.Create($"{text}"),
            Tags = tags.ToImmutableArray(),
        };
    }

    private static ExperienceListItem FrontItem(string text)
    {
        var richText = Text(text);
        return FrontRichTextItem(richText);
    }

    private static ExperienceListItem FrontTaggedItem(
        string text,
        Tag tag,
        int score)
    {
        var richText = Text(text);
        var tagReference = new TagReference(tag, score);
        return FrontRichTextItem(richText, tagReference);
    }

    private static ExperienceListItem FrontRichTextItem(
        IRichTextNode text,
        params TagReference[] tags)
    {
        return new()
        {
            Text = RichText.Create($"{text}"),
            Tags = tags.ToImmutableArray(),
            Order = new()
            {
                Move = ItemMove.ToFront,
            },
        };
    }

    private static ExperienceList List(
        params ExperienceListItem[] items)
    {
        return new()
        {
            Title = "test",
            Place = new("test"),
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Items = items.ToImmutableArray(),
            Type = ExperienceType.Job,
        };
    }

    private static ExperienceList List(
        ExperienceListItem[] items,
        params ExperienceItemGroup[] groups)
    {
        return new()
        {
            Title = "test",
            Place = new("test"),
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Items = items.ToImmutableArray(),
            ItemGroups = groups.ToImmutableArray(),
            Type = ExperienceType.Job,
        };
    }

    private static DateRange CompletedRange(int startYear, int endYear)
    {
        var startDate = new OptionalDateParts(Year: startYear);
        var endDate = new OptionalDateParts(Year: endYear);
        return DateRange.Completed(start: startDate, end: endDate);
    }

    private static IRichTextNode Text(string text)
    {
        return new PlainText
        {
            Text = text,
        };
    }
}
