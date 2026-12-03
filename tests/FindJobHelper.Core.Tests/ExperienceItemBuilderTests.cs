using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class ExperienceItemBuilderTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Tag_RejectsNonPositiveConfiguredScores(int score)
    {
        var builder = new ExperienceItemBuilder();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            builder.Tag(new Tag("test"), score));
    }

    [Fact]
    public void Builder_RejectsDuplicateExclusionMembers()
    {
        var databaseBuilder = new ExperienceDatabaseBuilder();
        var place = databaseBuilder.Place("test");
        var exception = Assert.Throws<InvalidOperationException>(BuildJobWithDuplicateExclusion);

        Assert.Contains(expectedSubstring: "duplicate", actualString: exception.Message, StringComparison.OrdinalIgnoreCase);

        void BuildJobWithDuplicateExclusion()
        {
            databaseBuilder.Job(ConfigureJob);
        }

        void ConfigureJob(ExperienceListBuilder experience)
        {
            experience.Title("job");
            experience.Place(place);
            experience.DateRange(CompletedRange(startYear: 2024, endYear: 2025));
            var item = experience.Item(x => x.Text($"item"));
            experience.DoNotIncludeTogether([item, item]);
        }
    }

    [Fact]
    public void Builder_NamedGroupsReuseHandlesAndPreserveFlatDeclarationOrder()
    {
        var databaseBuilder = new ExperienceDatabaseBuilder();
        var place = databaseBuilder.Place("test");
        ExperienceItemGroupBuilder? firstTeaching = null;
        ExperienceItemGroupBuilder? secondTeaching = null;
        ExperienceItemGroupBuilder? automation = null;
        databaseBuilder.Job(experience =>
        {
            experience.Title("job");
            experience.Place(place);
            experience.DateRange(CompletedRange(startYear: 2024, endYear: 2025));

            firstTeaching = experience.Group("teaching");
            automation = experience.Group("automation");
            secondTeaching = experience.Group("teaching");
            firstTeaching.Item(x => x.Text($"teaching one"));
            automation.Item(x => x.Text($"automation"));
            secondTeaching.Item(x => x.Text($"teaching two"));
            experience.Item(x => x.Text($"ungrouped"));
        });

        Assert.Same(expected: firstTeaching, actual: secondTeaching);
        Assert.NotSame(expected: firstTeaching, actual: automation);
        var list = Assert.Single(databaseBuilder.Build().Experiences);
        Assert.Equal(
            expected: ["teaching one", "automation", "teaching two", "ungrouped"],
            actual: list.Items.Select(item => item.Text.ToString()));
        Assert.Equal(expected: ["teaching", "automation"], actual: list.ItemGroups.Select(group => group.Id));
        Assert.Same(expected: list.Items[0], actual: list.ItemGroups[0].Items[0]);
        Assert.Same(expected: list.Items[2], actual: list.ItemGroups[0].Items[1]);
        var automationItem = Assert.Single(list.ItemGroups[1].Items);
        Assert.Same(expected: list.Items[1], actual: automationItem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Builder_InvalidGroupIdsThrow(string? id)
    {
        var databaseBuilder = new ExperienceDatabaseBuilder();
        var place = databaseBuilder.Place("test");
        Assert.Throws<ArgumentException>(BuildJobWithInvalidGroupId);

        void BuildJobWithInvalidGroupId()
        {
            databaseBuilder.Job(ConfigureJob);
        }

        void ConfigureJob(ExperienceListBuilder experience)
        {
            experience.Title("job");
            experience.Place(place);
            experience.DateRange(CompletedRange(startYear: 2024, endYear: 2025));
            experience.Group(id!);
        }
    }

    [Fact]
    public void Builder_EmptyNamedGroupThrows()
    {
        var databaseBuilder = new ExperienceDatabaseBuilder();
        var place = databaseBuilder.Place("test");
        var exception = Assert.Throws<InvalidExperienceListConfigurationException>(BuildJobWithEmptyGroup);

        Assert.Contains(expectedSubstring: "empty", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "at least one", actualString: exception.Message, StringComparison.Ordinal);

        void BuildJobWithEmptyGroup()
        {
            databaseBuilder.Job(ConfigureJob);
        }

        void ConfigureJob(ExperienceListBuilder experience)
        {
            experience.Title("job");
            experience.Place(place);
            experience.DateRange(CompletedRange(startYear: 2024, endYear: 2025));
            experience.Group("empty");
        }
    }

    [Fact]
    public void Builder_ComposesRequirementAndOrderRulesWithRequestedDsl()
    {
        var databaseBuilder = new ExperienceDatabaseBuilder();
        var place = databaseBuilder.Place("test");
        databaseBuilder.Job(experience =>
        {
            experience.Title("job");
            experience.Place(place);
            experience.DateRange(CompletedRange(startYear: 2024, endYear: 2025));

            var intro = experience.Item(x => x.Text($"intro"));
            experience.Item(
                x =>
            {
                x.Text($"conditional");
                x.Required()
                        .BeforeAny()
                        .Required()
                        .BeforeAny();
                x.Order.After(intro);
            });
            experience.Item(
                x =>
            {
                x.Text($"always");
                x.Required()
                        .Always()
                        .Required()
                        .Always();
            });
        });

        var items = Assert.Single(databaseBuilder.Build().Experiences).Items;
        var conditional = items[1];
        var always = items[2];

        Assert.Equal(expected: ItemRequirement.IfAny, actual: conditional.Required);
        Assert.Equal(expected: ItemMove.ToFront, actual: conditional.Order.Move);
        Assert.Same(expected: items[0], actual: Assert.Single(conditional.Order.After));
        Assert.Equal(expected: ItemRequirement.Always, actual: always.Required);
    }

    [Fact]
    public void Builder_TerminalMethodsReturnTheirOwningBuilders()
    {
        var item = new ExperienceItemBuilder();
        var other = new ExperienceItemBuilder();

        Assert.Same(expected: item, actual: item.Required().IfAny());
        Assert.Same(expected: item, actual: item.Required().BeforeAny());
        Assert.Same(expected: item.Order, actual: item.Order.After(other));
        Assert.Same(expected: item.Order, actual: item.Order.Move().ToFront());
    }

    [Theory]
    [InlineData(ItemRequirement.IfAny, ItemRequirement.Always)]
    [InlineData(ItemRequirement.Always, ItemRequirement.IfAny)]
    public void Builder_ConflictingRequirementModesThrowClearConfigurationException(
        ItemRequirement first,
        ItemRequirement second)
    {
        var item = new ExperienceItemBuilder();
        Configure(item, first);

        var exception = Assert.Throws<ConflictingExperienceRequirementException>(() =>
            Configure(item, second));

        Assert.Contains(expectedSubstring: first.ToString(), actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: second.ToString(), actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "cannot", actualString: exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static void Configure(
        ExperienceItemBuilder item,
        ItemRequirement requirement)
    {
        if (requirement == ItemRequirement.IfAny)
        {
            item.Required().IfAny();
        }
        else
        {
            item.Required().Always();
        }
    }

    private static DateRange CompletedRange(int startYear, int endYear)
    {
        var startDate = new OptionalDateParts(startYear);
        var endDate = new OptionalDateParts(endYear);
        return DateRange.Completed(start: startDate, end: endDate);
    }
}
