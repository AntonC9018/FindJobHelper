using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class ExplicitPageLayoutCalculatorTests
{
    [Fact]
    public void MultipleSectionsShareOneDeclaredPage()
    {
        var layout = Layout(new CvPageLayoutBlock(
                firstPage: 1,
                lastPage: 1,
                [Section.WorkExperience, Section.Education]));

        var workUnit = Unit(Section.WorkExperience, "Job", currentPageHeight: 30, freshPageHeight: 35);
        var educationUnit = Unit(Section.Education, "Degree", currentPageHeight: 40, freshPageHeight: 45);
        var result = Calculate(
            layout,
            header: 10,
            footer: 10,
            workUnit,
            educationUnit);

        Assert.True(result.Fits);
        var block = Assert.Single(result.Blocks);
        Assert.Equal(expected: 1, actual: block.NaturallyOccupiedPageCount);
        Assert.Equal(expected: new[] { 1, 1 }, actual: block.Placements.Select(static x => x.PageNumber));
    }

    [Fact]
    public void AtomicEventMovesIntactAndMakesSectionNaturallySpanTwoPages()
    {
        var layout = Layout(new CvPageLayoutBlock(firstPage: 1, lastPage: 2, [Section.WorkExperience]));

        var firstUnit = Unit(Section.WorkExperience, "First", currentPageHeight: 60, freshPageHeight: 65);
        var secondUnit = Unit(Section.WorkExperience, "Second", currentPageHeight: 50, freshPageHeight: 55);
        var result = Calculate(
            layout,
            header: 0,
            footer: 0,
            firstUnit,
            secondUnit);

        Assert.True(result.Fits);
        var block = Assert.Single(result.Blocks);
        Assert.Equal(expected: 2, actual: block.NaturallyOccupiedPageCount);
        Assert.Equal(expected: new[] { 1, 2 }, actual: block.Placements.Select(static x => x.PageNumber));
        Assert.False(block.Placements[0].UsesFreshPageRepresentation);
        Assert.True(block.Placements[1].UsesFreshPageRepresentation);
        Assert.Equal(expected: 55, actual: block.Placements[1].Height.ScaledPoints);
    }

    [Fact]
    public void EventTooTallForFreshPageReportsSectionAndEvent()
    {
        var layout = Layout(new CvPageLayoutBlock(firstPage: 1, lastPage: 1, [Section.WorkExperience]));

        var oversizedUnit = Unit(
            Section.WorkExperience,
            "Oversized job",
            currentPageHeight: 99,
            freshPageHeight: 101);
        var result = Calculate(
            layout,
            header: 0,
            footer: 0,
            oversizedUnit);

        Assert.False(result.Fits);
        Assert.Equal(expected: ExplicitPageLayoutFailureKind.EventOverflow, actual: result.Failure!.Kind);
        Assert.Equal(expected: Section.WorkExperience, actual: result.Failure.Section);
        Assert.Equal(expected: "Oversized job", actual: result.Failure.EventTitle);
    }

    [Fact]
    public void HeaderAndFooterReducePhysicalCapacityButNotNaturalUsage()
    {
        var layout = Layout(new CvPageLayoutBlock(firstPage: 1, lastPage: 2, [Section.WorkExperience]));

        var jobUnit = Unit(Section.WorkExperience, "Job", currentPageHeight: 30, freshPageHeight: 35);
        var result = Calculate(
            layout,
            header: 80,
            footer: 20,
            jobUnit);

        Assert.True(result.Fits);
        var block = Assert.Single(result.Blocks);
        Assert.Equal(expected: 1, actual: block.NaturallyOccupiedPageCount);
        Assert.Equal(expected: 2, actual: block.PhysicalFirstContentPage);
        Assert.Equal(expected: 2, actual: block.PhysicalLastContentPage);
    }

    [Fact]
    public void FooterReservationAloneCannotMakeContentSatisfyASecondPage()
    {
        var layout = Layout(new CvPageLayoutBlock(firstPage: 1, lastPage: 2, [Section.WorkExperience]));

        var jobUnit = Unit(Section.WorkExperience, "Job", currentPageHeight: 90, freshPageHeight: 95);
        var result = Calculate(
            layout,
            header: 0,
            footer: 80,
            jobUnit);

        Assert.True(result.Fits);
        var block = Assert.Single(result.Blocks);
        Assert.Equal(expected: 1, actual: block.NaturallyOccupiedPageCount);
        Assert.Equal(expected: 1, actual: block.PhysicalLastContentPage);
    }

    private static ExplicitPageLayoutUnit Unit(
        Section section,
        string title,
        long currentPageHeight,
        long freshPageHeight)
    {
        var currentHeight = new LatexHeight(currentPageHeight);
        var freshHeight = new LatexHeight(freshPageHeight);
        return new(section, title, CurrentPageHeight: currentHeight, FreshPageHeight: freshHeight);
    }

    private static ExplicitPageLayoutResult Calculate(
        CvPageLayout layout,
        long header,
        long footer,
        params ExplicitPageLayoutUnit[] units)
    {
        var usablePageHeight = new LatexHeight(100);
        var documentHeaderHeight = new LatexHeight(header);
        var documentFooterHeight = new LatexHeight(footer);
        return ExplicitPageLayoutCalculator.Calculate(
            usablePageHeight: usablePageHeight,
            documentHeaderHeight: documentHeaderHeight,
            documentFooterHeight: documentFooterHeight,
            layout,
            [units]);
    }

    private static CvPageLayout Layout(params CvPageLayoutBlock[] blocks)
        => new([.. blocks]);
}

public sealed class ExplicitPageLayoutSelectionTests
{
    private static readonly ExperienceKey EducationKey = new("Education");
    private static readonly ExperienceKey WorkKey = new("Work");
    private static readonly ExperienceKey ProjectsKey = new("Projects");

    [Fact]
    public void CandidateCrossingBlockBoundaryIsRejectedAndLaterFitIsSelected()
    {
        var tag = new Tag("match");
        var tooTallItem = Item("too tall", tag, 10);
        var laterFitItem = Item("later fit", tag, 9);
        var work = Experience(
            "Job",
            ExperienceType.Job,
            tooTallItem,
            laterFitItem);
        var database = Database(work);
        var layout = new CvPageLayout([
            new(firstPage: 1, lastPage: 1, [Section.WorkExperience]),
            new(firstPage: 2, lastPage: 2, [Section.Languages]),
        ]);
        var policy = Policy(
            database,
            layout,
            pageHeight: 100,
            headerHeight: 20,
            footerHeight: 0,
            itemHeights: [75, 10],
            eventBaseHeight: 5,
            sectionStartHeight: 5);

        var result = WorkSearch(tag, maximum: 1)
            .Run(database, policy, NoOpProgressReporter.Instance);

        Assert.Equal(
            expected: new[] { "later fit" },
            actual: result.Get(WorkKey)
                .SelectMany(static @event => @event.SubItems)
                .Select(static item => item.Text.ToString()));
    }

    [Fact]
    public void HeaderCannotSatisfyAnUnderfilledTwoPageRange()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("Job", ExperienceType.Job, Item("unused", tag, 1)));
        var layout = new CvPageLayout([
            new(firstPage: 1, lastPage: 2, [Section.WorkExperience]),
        ]);
        var policy = Policy(
            database,
            layout,
            pageHeight: 100,
            headerHeight: 80,
            footerHeight: 0,
            itemHeights: [1],
            eventBaseHeight: 30,
            sectionStartHeight: 0);

        _ = WorkSearch(tag, maximum: 0)
            .Run(database, policy, NoOpProgressReporter.Instance);
        var exception = Assert.Throws<CvPageLayoutUnderfillException>(
            policy.RequireCompletePageLayout);

        Assert.Equal(expected: "1-2", actual: exception.ConfiguredPages);
        Assert.Equal(expected: new[] { Section.WorkExperience }, actual: exception.AssignedSections);
        Assert.Equal(expected: 2, actual: exception.RequiredPageCount);
        Assert.Equal(expected: 1, actual: exception.NaturallyOccupiedPageCount);
    }

    [Fact]
    public void OneSectionCanNaturallyCompleteAConfiguredTwoPageRange()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("Newest", ExperienceType.Job, Item("unused 1", tag, 1)),
            Experience("Older", ExperienceType.Job, Item("unused 2", tag, 1)));
        var layout = new CvPageLayout([
            new(firstPage: 1, lastPage: 2, [Section.WorkExperience]),
        ]);
        var policy = Policy(
            database,
            layout,
            pageHeight: 100,
            headerHeight: 0,
            footerHeight: 0,
            itemHeights: [1, 1],
            eventBaseHeight: 60,
            sectionStartHeight: 5);

        _ = WorkSearch(tag, maximum: 0)
            .Run(database, policy, NoOpProgressReporter.Instance);

        policy.RequireCompletePageLayout();
    }

    [Fact]
    public void CompletenessChecksEveryBlock()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("Job", ExperienceType.Job, Item("unused work", tag, 1)),
            Experience("Project", ExperienceType.Project, Item("unused project", tag, 1)));
        var layout = new CvPageLayout([
            new(firstPage: 1, lastPage: 1, [Section.WorkExperience]),
            new(firstPage: 2, lastPage: 2, [Section.PersonalProjects]),
        ]);
        var policy = Policy(
            database,
            layout,
            pageHeight: 100,
            headerHeight: 0,
            footerHeight: 0,
            itemHeights: [1, 1],
            eventBaseHeight: 30,
            sectionStartHeight: 5);

        _ = WorkAndProjectSearch(tag)
            .Run(database, policy, NoOpProgressReporter.Instance);

        policy.RequireCompletePageLayout();
    }

    [Fact]
    public void EmptyFirstBlockFailsEvenThoughHeaderAndForcedBreakCouldProduceTotalPages()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("Job", ExperienceType.Job, Item("unused", tag, 1)));
        var layout = new CvPageLayout([
            new(firstPage: 1, lastPage: 1, [Section.Languages]),
            new(firstPage: 2, lastPage: 2, [Section.WorkExperience]),
        ]);
        var policy = Policy(
            database,
            layout,
            pageHeight: 100,
            headerHeight: 20,
            footerHeight: 0,
            itemHeights: [1],
            eventBaseHeight: 30,
            sectionStartHeight: 5);

        _ = WorkSearch(tag, maximum: 0)
            .Run(database, policy, NoOpProgressReporter.Instance);
        var exception = Assert.Throws<CvPageLayoutUnderfillException>(
            policy.RequireCompletePageLayout);

        Assert.Equal(expected: "1", actual: exception.ConfiguredPages);
        Assert.Equal(expected: 0, actual: exception.NaturallyOccupiedPageCount);
        Assert.Equal(expected: new[] { Section.Languages }, actual: exception.AssignedSections);
    }

    private static ExperienceSearch WorkSearch(Tag tag, int maximum)
    {
        var builder = new SearchBuilder();
        var weightedTags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        builder.Tags(weightedTags);
        builder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            options =>
            {
                options.ItemBudget = maximum;
                options.IncludeEmptyLists = true;
            });
        return builder.Build();
    }

    private static ExperienceSearch WorkAndProjectSearch(Tag tag)
    {
        var builder = new SearchBuilder();
        var weightedTags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        builder.Tags(weightedTags);
        builder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 0;
                options.IncludeEmptyLists = true;
            });
        builder.Configure(
            ProjectsKey,
            static experience => experience.Type == ExperienceType.Project,
            static options =>
            {
                options.ItemBudget = 0;
                options.IncludeEmptyLists = true;
            });
        return builder.Build();
    }

    private static PageLayoutSelectionAdmissionPolicy Policy(
        ExperienceDatabase database,
        CvPageLayout layout,
        long pageHeight,
        long headerHeight,
        long footerHeight,
        long[] itemHeights,
        long eventBaseHeight,
        long sectionStartHeight)
    {
        var items = database.EnumerateExperienceItems().ToArray();
        var lists = database.EnumerateExperienceLists().ToArray();
        Assert.Equal(expected: items.Length, actual: itemHeights.Length);
        var sections = layout.SectionOrder;
        var currentChrome = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: _ => new LatexHeight(sectionStartHeight));
        var freshChrome = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: _ => new LatexHeight(sectionStartHeight));
        var completeSections = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: static _ => LatexHeight.Zero);
        var itemHeightMap = items
            .Select((item, index) =>
            {
                var height = new LatexHeight(itemHeights[index]);
                return (item.Id, Height: height);
            })
            .ToDictionary(keySelector: static pair => pair.Id, elementSelector: static pair => pair.Height);
        var headingHeightMap = lists.ToDictionary(
            keySelector: static list => list.Id,
            elementSelector: _ => new LatexHeight(eventBaseHeight));
        var chromeHeightMap = lists.ToDictionary(
            keySelector: static list => list.Id,
            elementSelector: _ => new LatexHeight(eventBaseHeight));
        var documentHeader = new LatexHeight(headerHeight);
        var documentFooter = new LatexHeight(footerHeight);
        var usablePageHeight = new LatexHeight(pageHeight);
        var snapshot = new CvMeasurementSnapshot(
            experienceItems: itemHeightMap,
            experienceHeadings: headingHeightMap,
            experienceChrome: chromeHeightMap,
            currentPageCompleteSections: completeSections,
            currentPageSectionChrome: currentChrome,
            freshPageSectionChrome: freshChrome,
            documentHeader: documentHeader,
            documentFooter: documentFooter,
            usablePageHeight: usablePageHeight,
            currentPageSplitSectionStart: currentChrome,
            freshPageSplitSectionStart: freshChrome,
            splitSectionEnd: LatexHeight.Zero,
            freshPageContinuation: LatexHeight.Zero);
        var bindings = new CvExperienceSectionBindings(
            educationKey: EducationKey,
            workKey: WorkKey,
            personalProjectsKey: ProjectsKey);
        var exactPageCount = CvPageCount.Exact(layout.PageCount);
        return new(
            database,
            snapshot,
            bindings,
            layout.SectionOrder,
            exactPageCount,
            layout);
    }

    private static ExperienceDatabase Database(params ExperienceList[] lists)
    {
        return new()
        {
            AllPlaces = [],
            Experiences = [.. lists],
        };
    }

    private static ExperienceList Experience(
        string title,
        ExperienceType type,
        params ExperienceListItem[] items)
    {
        var startDate = new OptionalDateParts(2020);
        var endDate = new OptionalDateParts(2021);
        return new()
        {
            Title = title,
            Place = Place.Personal,
            DateRange = DateRange.Completed(start: startDate, end: endDate),
            Type = type,
            Items = [.. items],
        };
    }

    private static ExperienceListItem Item(
        string text,
        Tag tag,
        int score)
    {
        return new()
        {
            Text = RichText.Create($"{new PlainText
            {
                Text = text
            }}"),
            Tags = [new(tag, score)],
        };
    }
}
