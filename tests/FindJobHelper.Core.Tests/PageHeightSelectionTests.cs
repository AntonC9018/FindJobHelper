using System.Collections.Immutable;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class PageHeightSelectionTests
{
    private static readonly ExperienceKey EducationKey = new("Education");
    private static readonly ExperienceKey WorkKey = new("Work");
    private static readonly ExperienceKey ProjectsKey = new("Projects");

    [Fact]
    public void Selection_SkipsTallCandidateAndAcceptsLaterFit()
    {
        var tag = new Tag("match");
        var tall = Item("tall", tag, 10);
        var shortItem = Item("short", tag, 9);
        var list = Experience("work", ExperienceType.Job, tall, shortItem);
        var database = Database(list);
        var search = Search(tag, new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 2));
        var policy = Policy(
            database,
            pageHeight: 50,
            itemHeights: [40, 10],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = search.Run(database, policy, NoOpProgressReporter.Instance);

        var selectedTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "short" }, actual: selectedTexts);
        Assert.Equal(expected: 30, actual: policy.CurrentHeight.ScaledPoints);
    }

    [Fact]
    public void Selection_ContinuesPastNegativeMmrCandidatesUntilNoBulletFits()
    {
        var tag = new Tag("match");
        var seed = Item("seed", tag, 10);
        var taller = Item("taller", tag, 9);
        var fitting = Item("fitting", tag, 8);
        var list = Experience(
            "work",
            ExperienceType.Job,
            seed,
            taller,
            fitting);
        var database = Database(list);
        var builder = new SearchBuilder();
        var weightedTags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        builder.Tags(weightedTags);
        builder.Mmr(new MmrOptions(
            RelevanceWeight: 0.9f,
            SaturationQuota: 1,
            SaturationPenalty: 1));
        builder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 3;
            });
        var policy = Policy(
            database,
            pageHeight: 40,
            itemHeights: [10, 11, 10],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = builder.Build().Run(database, policy, NoOpProgressReporter.Instance);

        var selectedTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "seed", "fitting" }, actual: selectedTexts);
        Assert.DoesNotContain("taller", selectedTexts);
        Assert.Equal(expected: 40, actual: policy.CurrentHeight.ScaledPoints);
        var fittingTrace = Assert.Single(
            result.Diagnostics.Items,
            x => x.Item.Text.ToString() == "fitting");
        Assert.True(fittingTrace.DebugScore < 0);
        Assert.True(
            fittingTrace.ScoreBreakdown.NormalizedMmrScore < 0);
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(31, false)]
    public void Selection_AcceptsExactPageHeightButRejectsOnePointOver(
        long itemHeight,
        bool expectedSelected)
    {
        var tag = new Tag("match");
        var list = Experience("work", ExperienceType.Job, Item("candidate", tag, 10));
        var database = Database(list);
        var search = Search(tag, new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 1));
        var policy = Policy(
            database,
            pageHeight: 50,
            itemHeights: [itemHeight],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = search.Run(database, policy, NoOpProgressReporter.Instance);

        var hasSelectedEvents = !result.Get(WorkKey).IsEmpty;
        Assert.Equal(expected: expectedSelected, actual: hasSelectedEvents);
    }

    [Fact]
    public void Selection_RejectsDependencyClosureAtomically()
    {
        var tag = new Tag("match");
        var dependency = Item("dependency", tag, 1);
        var dependent = Item("dependent", tag, 10, dependency);
        var fallback = Item("fallback", tag, 9);
        var list = Experience("work", ExperienceType.Job, dependency, dependent, fallback);
        var database = Database(list);
        var search = Search(tag, new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 3));
        var policy = Policy(
            database,
            pageHeight: 45,
            itemHeights: [25, 10, 5],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = search.Run(database, policy, NoOpProgressReporter.Instance);

        var selectedTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "fallback" }, actual: selectedTexts);
    }

    [Fact]
    public void Selection_RejectsIfAnyClosureAtomically()
    {
        var tag = new Tag("match");
        var otherTag = new Tag("other");
        var candidate = Item("candidate", tag, 10);
        var conditional = RequiredItem(
            "conditional",
            otherTag,
            10,
            ItemRequirement.IfAny);
        var fallback = Item("fallback", tag, 9);
        var rejectedList = Experience(
            "rejected",
            ExperienceType.Job,
            candidate,
            conditional);
        var fallbackList = Experience(
            "fallback",
            ExperienceType.Job,
            fallback);
        var database = Database(rejectedList, fallbackList);
        var search = Search(tag, new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 3));
        var policy = Policy(
            database,
            pageHeight: 45,
            itemHeights: [10, 20, 5],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = search.Run(database, policy, NoOpProgressReporter.Instance);

        var selectedTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "fallback" }, actual: selectedTexts);
    }

    [Fact]
    public void Selection_RejectedAlwaysDependencyClosureThrowsRequiredItemException()
    {
        var tag = new Tag("match");
        var otherTag = new Tag("other");
        var dependency = Item("dependency", otherTag, 1);
        var always = RequiredItem(
            "always",
            otherTag,
            10,
            ItemRequirement.Always,
            dependency);
        var list = Experience("required work", ExperienceType.Job, dependency, always);
        var database = Database(list);
        var search = Search(tag, new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 1));
        var policy = Policy(
            database,
            pageHeight: 45,
            itemHeights: [20, 10],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var exception = Assert.Throws<RequiredExperienceItemLayoutException>(() =>
            search.Run(database, policy, NoOpProgressReporter.Instance));

        Assert.Equal(expected: "required work", actual: exception.ExperienceTitle);
        Assert.Equal(expected: "always", actual: exception.ItemText);
        Assert.Contains(expectedSubstring: "one-page", actualString: exception.RejectionReason, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "required work", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "always", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: exception.RejectionReason, actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Selection_PrioritizesSectionMinimumBeforeHigherScoredDiscretionaryItem()
    {
        var tag = new Tag("match");
        var work = Experience("work", ExperienceType.Job, Item("minimum", tag, 5));
        var project = Experience("project", ExperienceType.Project, Item("higher", tag, 10));
        var database = Database(work, project);
        var workSpec = new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 1, Maximum: 1);
        var projectsSpec = new SearchGroupSpec(ProjectsKey, ExperienceType.Project, Minimum: 0, Maximum: 1);
        var search = Search(tag, workSpec, projectsSpec);
        var workBinding = new SectionBindingSpec(WorkKey, Section.WorkExperience);
        var projectsBinding = new SectionBindingSpec(ProjectsKey, Section.PersonalProjects);
        var policy = Policy(
            database,
            pageHeight: 35,
            itemHeights: [10, 10],
            workBinding,
            projectsBinding);

        var result = search.Run(database, policy, NoOpProgressReporter.Instance);

        var selectedWorkTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "minimum" }, actual: selectedWorkTexts);
        Assert.Empty(result.Get(ProjectsKey));
    }

    [Fact]
    public void Selection_ReservesEveryMandatoryHeadingBeforeSelectingBullets()
    {
        var tag = new Tag("match");
        var newest = Experience("newest", ExperienceType.Job, Item("highest", tag, 10));
        var older = Experience("older", ExperienceType.Job, Item("lower", tag, 9));
        var database = Database(newest, older);
        var search = RequiredWorkHeadingsSearch(tag, maximum: 1);
        var policy = Policy(
            database,
            pageHeight: 25,
            itemHeights: [10, 10],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = search.Run(database, policy, NoOpProgressReporter.Instance);

        Assert.Equal(expected: new[] { "newest", "older" }, actual: result.Get(WorkKey)
            .Select(static item => item.Title.Value));
        Assert.All(result.Get(WorkKey), static item => Assert.Empty(item.SubItems));
        Assert.Equal(expected: 25, actual: policy.CurrentHeight.ScaledPoints);
    }

    [Fact]
    public void Selection_AcceptsMandatoryHeadingAtExactPageHeight()
    {
        var tag = new Tag("match");
        var database = Database(Experience("required job", ExperienceType.Job, Item("point", tag, 10)));
        var policy = Policy(
            database,
            pageHeight: 20,
            itemHeights: [10],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = RequiredWorkHeadingsSearch(tag, maximum: 0)
            .Run(database, policy, NoOpProgressReporter.Instance);

        var singleEvent = Assert.Single(result.Get(WorkKey));
        Assert.Empty(singleEvent.SubItems);
        Assert.Equal(expected: 20, actual: policy.CurrentHeight.ScaledPoints);
    }

    [Fact]
    public void Selection_ThrowsWhenMandatoryHeadingExceedsPageByOnePoint()
    {
        var tag = new Tag("match");
        var database = Database(Experience("required job", ExperienceType.Job, Item("point", tag, 10)));
        var policy = Policy(
            database,
            pageHeight: 19,
            itemHeights: [10],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var exception = Assert.Throws<RequiredExperienceHeadingLayoutException>(
            () =>
            RequiredWorkHeadingsSearch(tag, maximum: 0)
                    .Run(database, policy, NoOpProgressReporter.Instance));

        Assert.Contains(expectedSubstring: "required job", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "one-page", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Selection_FirstBulletAfterMandatoryHeadingChargesOnlyChromeUpgrade()
    {
        var tag = new Tag("match");
        var database = Database(Experience("work", ExperienceType.Job, Item("point", tag, 10)));
        var policy = PolicyWithListHeights(
            database,
            pageHeight: 33,
            itemHeights: [10],
            headingHeights: [5],
            chromeHeights: [8],
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = RequiredWorkHeadingsSearch(tag, maximum: 1)
            .Run(database, policy, NoOpProgressReporter.Instance);

        var selectedTexts = SectionTexts(result, WorkKey);
        Assert.Equal(expected: new[] { "point" }, actual: selectedTexts);
        Assert.Equal(expected: 33, actual: policy.CurrentHeight.ScaledPoints);
    }

    [Fact]
    public void Policy_ChargesIncludedStaticSectionsBeforeSelection()
    {
        var tag = new Tag("match");
        var database = Database(Experience("work", ExperienceType.Job, Item("candidate", tag, 10)));
        var identifiedItem = Assert.Single(database.EnumerateExperienceItems());
        var identifiedList = Assert.Single(database.EnumerateExperienceLists());
        var documentHeader = new LatexHeight(10);
        var usablePageHeight = new LatexHeight(29);
        var snapshot = new CvMeasurementSnapshot(
            experienceItems:
                new Dictionary<ExperienceItemId, LatexHeight>
                {
                    [identifiedItem.Id] = new(1),
                },
            experienceHeadings:
                new Dictionary<ExperienceListId, LatexHeight>
                {
                    [identifiedList.Id] = new(1),
                },
            experienceChrome:
                new Dictionary<ExperienceListId, LatexHeight>
                {
                    [identifiedList.Id] = new(1),
                },
            currentPageCompleteSections:
                new Dictionary<Section, LatexHeight>
                {
                    [Section.Languages] = new(20)
                },
            currentPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.Languages] = new(5),
                [Section.WorkExperience] = new(1),
            },
            freshPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.Languages] = new(5),
                [Section.WorkExperience] = new(1),
            },
            documentHeader: documentHeader,
            documentFooter: LatexHeight.Zero,
            usablePageHeight: usablePageHeight);
        var unusedEducation = new ExperienceKey("UnusedEducation");
        var unusedProjects = new ExperienceKey("UnusedProjects");
        var bindings = new CvExperienceSectionBindings(
            educationKey: unusedEducation,
            workKey: WorkKey,
            personalProjectsKey: unusedProjects);

        var exception = Assert.Throws<FixedCvContentLayoutException>(() => new PageLayoutSelectionAdmissionPolicy(
            database,
            snapshot,
            bindings,
            [Section.Languages, Section.WorkExperience],
            CvPageCount.OnePage));

        Assert.Contains(expectedSubstring: "Fixed CV content", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Policy_RejectsExperienceChromeSmallerThanHeading()
    {
        var tag = new Tag("match");
        var database = Database(Experience("work", ExperienceType.Job, Item("point", tag, 10)));

        var exception = Assert.Throws<CvMeasurementInvariantException>(() => PolicyWithListHeights(
            database,
            pageHeight: 50,
            itemHeights: [1],
            headingHeights: [6],
            chromeHeights: [5],
            new SectionBindingSpec(WorkKey, Section.WorkExperience)));

        Assert.Contains(expectedSubstring: "smaller than its heading", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Selection_SkipsCandidateThatWouldRequireThirdConfiguredPageAndAcceptsLaterFit()
    {
        var tag = new Tag("match");
        var education = Experience("education", ExperienceType.BachelorsDegree);
        var work = Experience("work", ExperienceType.Job, Item("too tall", tag, 10));
        var project = Experience("project", ExperienceType.Project, Item("later fit", tag, 9));
        var database = Database(education, work, project);
        SectionBindingSpec[] groups =
        [
            new(EducationKey, Section.Education),
            new(WorkKey, Section.WorkExperience),
            new(ProjectsKey, Section.PersonalProjects),
        ];
        var policy = MultiPagePolicy(
            database,
            pageHeight: 50,
            headerHeight: 35,
            footerHeight: 0,
            itemHeights: [30, 5],
            currentChromeHeight: 5,
            freshChromeHeight: 10,
            pageCount: CvPageCount.Exact(2),
            groups);

        var result = SearchWithRequiredHeadings(tag)
            .Run(database, policy, NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        var projectTexts = SectionTexts(result, ProjectsKey);
        Assert.DoesNotContain("too tall", workTexts);
        Assert.Equal(expected: new[] { "later fit" }, actual: projectTexts);
        Assert.Equal(expected: 2, actual: policy.PredictedPageCount);
    }

    [Fact]
    public void Selection_UnrestrictedModeAllowsMorePagesButKeepsSectionsAtomic()
    {
        var tag = new Tag("match");
        var education = Experience("education", ExperienceType.BachelorsDegree);
        var work = Experience("work", ExperienceType.Job, Item("third-page trigger", tag, 10));
        var project = Experience("project", ExperienceType.Project, Item("also selected", tag, 9));
        var database = Database(education, work, project);
        SectionBindingSpec[] groups =
        [
            new(EducationKey, Section.Education),
            new(WorkKey, Section.WorkExperience),
            new(ProjectsKey, Section.PersonalProjects),
        ];
        var policy = MultiPagePolicy(
            database,
            pageHeight: 50,
            headerHeight: 35,
            footerHeight: 0,
            itemHeights: [30, 5],
            currentChromeHeight: 5,
            freshChromeHeight: 10,
            pageCount: CvPageCount.Unrestricted,
            groups);

        var result = SearchWithRequiredHeadings(tag)
            .Run(database, policy, NoOpProgressReporter.Instance);

        var workTexts = SectionTexts(result, WorkKey);
        var projectTexts = SectionTexts(result, ProjectsKey);
        Assert.Equal(expected: new[] { "third-page trigger" }, actual: workTexts);
        Assert.Equal(expected: new[] { "also selected" }, actual: projectTexts);
        Assert.Equal(expected: 3, actual: policy.PredictedPageCount);
    }

    [Fact]
    public void Selection_UnrestrictedModeStillRejectsAnOversizedIndividualSection()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("work", ExperienceType.Job, Item("oversized", tag, 10)));
        var policy = MultiPagePolicy(
            database,
            pageHeight: 50,
            headerHeight: 0,
            footerHeight: 0,
            itemHeights: [40],
            currentChromeHeight: 5,
            freshChromeHeight: 10,
            pageCount: CvPageCount.Unrestricted,
            new SectionBindingSpec(WorkKey, Section.WorkExperience));

        var result = Search(tag, new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 1))
            .Run(database, policy, NoOpProgressReporter.Instance);

        Assert.Empty(result.Get(WorkKey));
        Assert.Equal(expected: 1, actual: policy.PredictedPageCount);
    }

    [Fact]
    public void Policy_ExactConfiguredCountFailsWhenSelectionUsesFewerPages()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("work", ExperienceType.Job, Item("small", tag, 10)));
        var exactPageCount = CvPageCount.Exact(2);
        var workBinding = new SectionBindingSpec(WorkKey, Section.WorkExperience);
        var policy = MultiPagePolicy(
            database,
            pageHeight: 100,
            headerHeight: 10,
            footerHeight: 0,
            itemHeights: [5],
            currentChromeHeight: 5,
            freshChromeHeight: 10,
            pageCount: exactPageCount,
            workBinding);
        var workSpec = new SearchGroupSpec(WorkKey, ExperienceType.Job, Minimum: 0, Maximum: 1);
        _ = Search(tag, workSpec)
            .Run(database, policy, NoOpProgressReporter.Instance);

        var exception = Assert.Throws<PredictedPageCountMismatchException>(
            policy.RequireExactPageCount);

        Assert.Equal(expected: 2, actual: exception.ConfiguredPageCount);
        Assert.Equal(expected: 1, actual: exception.PredictedPageCount);
    }

    [Fact]
    public void Policy_RejectsStaticSectionWhoseFreshPageRepresentationIsTooTall()
    {
        var tag = new Tag("match");
        var database = Database(
            Experience("work", ExperienceType.Job, Item("small", tag, 10)));
        var identifiedItem = Assert.Single(database.EnumerateExperienceItems());
        var identifiedList = Assert.Single(database.EnumerateExperienceLists());
        var currentChrome = new Dictionary<Section, LatexHeight>
        {
            [Section.Languages] = new(5),
            [Section.WorkExperience] = new(5),
        };
        var freshChrome = new Dictionary<Section, LatexHeight>
        {
            [Section.Languages] = new(20),
            [Section.WorkExperience] = new(10),
        };
        var usablePageHeight = new LatexHeight(50);
        var snapshot = new CvMeasurementSnapshot(
            experienceItems:
                new Dictionary<ExperienceItemId, LatexHeight>
                {
                    [identifiedItem.Id] = new(1),
                },
            experienceHeadings:
                new Dictionary<ExperienceListId, LatexHeight>
                {
                    [identifiedList.Id] = new(5),
                },
            experienceChrome:
                new Dictionary<ExperienceListId, LatexHeight>
                {
                    [identifiedList.Id] = new(5),
                },
            currentPageCompleteSections:
                new Dictionary<Section, LatexHeight>
                {
                    [Section.Languages] = new(40)
                },
            currentPageSectionChrome: currentChrome,
            freshPageSectionChrome: freshChrome,
            documentHeader: LatexHeight.Zero,
            documentFooter: LatexHeight.Zero,
            usablePageHeight: usablePageHeight);
        var bindings = Bindings([new SectionBindingSpec(WorkKey, Section.WorkExperience)]);

        var exception = Assert.Throws<FixedCvContentLayoutException>(() =>
            new PageLayoutSelectionAdmissionPolicy(
                database,
                snapshot,
                bindings,
                [Section.Languages, Section.WorkExperience],
                CvPageCount.Unrestricted));

        Assert.Contains(expectedSubstring: "Languages", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "fresh page", actualString: exception.Message, StringComparison.Ordinal);
    }

    private readonly record struct SectionBindingSpec(
        ExperienceKey Key,
        Section Section);

    private readonly record struct SearchGroupSpec(
        ExperienceKey Key,
        ExperienceType Type,
        int Minimum,
        int Maximum);

    private static ExperienceSearch Search(
        Tag tag,
        params SearchGroupSpec[] groups)
    {
        var builder = new SearchBuilder();
        var weightedTags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        builder.Tags(weightedTags);
        foreach (var group in groups)
        {
            builder.Configure(
                group.Key,
                experience => experience.Type == group.Type,
                options =>
                {
                    options.MinItemBudget = group.Minimum;
                    options.ItemBudget = group.Maximum;
                });
        }
        return builder.Build();
    }

    private static ExperienceSearch RequiredWorkHeadingsSearch(Tag tag, int maximum)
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

    private static ExperienceSearch SearchWithRequiredHeadings(Tag tag)
    {
        var builder = new SearchBuilder();
        var weightedTags = WeightedTags.Create([new ConfiguredTagWeight(tag, 1)]);
        builder.Tags(weightedTags);
        builder.Configure(
            EducationKey,
            static experience => experience.Type.IsDegree(),
            static options =>
            {
                options.ItemBudget = 1;
                options.IncludeEmptyLists = true;
            });
        builder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 1;
                options.IncludeEmptyLists = true;
            });
        builder.Configure(
            ProjectsKey,
            static experience => experience.Type == ExperienceType.Project,
            static options =>
            {
                options.ItemBudget = 1;
                options.IncludeEmptyLists = true;
            });
        return builder.Build();
    }

    private static PageLayoutSelectionAdmissionPolicy Policy(
        ExperienceDatabase database,
        long pageHeight,
        long[] itemHeights,
        params SectionBindingSpec[] groups)
    {
        var listCount = database.Experiences.Length;
        return PolicyWithListHeights(
            database,
            pageHeight,
            itemHeights: itemHeights,
            headingHeights: Enumerable.Repeat(5L, listCount).ToArray(),
            chromeHeights: Enumerable.Repeat(5L, listCount).ToArray(),
            groups);
    }

    private static PageLayoutSelectionAdmissionPolicy PolicyWithListHeights(
        ExperienceDatabase database,
        long pageHeight,
        long[] itemHeights,
        long[] headingHeights,
        long[] chromeHeights,
        params SectionBindingSpec[] groups)
    {
        var items = database.EnumerateExperienceItems().ToArray();
        var lists = database.EnumerateExperienceLists().ToArray();
        Assert.Equal(expected: items.Length, actual: itemHeights.Length);
        Assert.Equal(expected: lists.Length, actual: headingHeights.Length);
        Assert.Equal(expected: lists.Length, actual: chromeHeights.Length);
        var experienceItems = items
            .Select((item, index) =>
            {
                var height = new LatexHeight(itemHeights[index]);
                return (item.Id, Height: height);
            })
            .ToDictionary(keySelector: static x => x.Id, elementSelector: static x => x.Height);
        var experienceHeadings = lists
            .Select((list, index) =>
            {
                var height = new LatexHeight(headingHeights[index]);
                return (list.Id, Height: height);
            })
            .ToDictionary(keySelector: static x => x.Id, elementSelector: static x => x.Height);
        var experienceChrome = lists
            .Select((list, index) =>
            {
                var height = new LatexHeight(chromeHeights[index]);
                return (list.Id, Height: height);
            })
            .ToDictionary(keySelector: static x => x.Id, elementSelector: static x => x.Height);
        var emptyCompleteSections = new Dictionary<Section, LatexHeight>();
        var sections = groups.Select(static group => group.Section).Distinct();
        var currentChrome = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: static _ => new LatexHeight(5));
        var freshChrome = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: static _ => new LatexHeight(5));
        var documentHeader = new LatexHeight(10);
        var usablePageHeight = new LatexHeight(pageHeight);
        var snapshot = new CvMeasurementSnapshot(
            experienceItems: experienceItems,
            experienceHeadings: experienceHeadings,
            experienceChrome: experienceChrome,
            currentPageCompleteSections: emptyCompleteSections,
            currentPageSectionChrome: currentChrome,
            freshPageSectionChrome: freshChrome,
            documentHeader: documentHeader,
            documentFooter: LatexHeight.Zero,
            usablePageHeight: usablePageHeight);
        var bindings = Bindings(groups);
        var sectionOrder = groups
            .Select(static group => group.Section)
            .ToImmutableArray();
        return new(
            database,
            snapshot,
            bindings,
            sectionOrder,
            CvPageCount.OnePage);
    }

    private static PageLayoutSelectionAdmissionPolicy MultiPagePolicy(
        ExperienceDatabase database,
        long pageHeight,
        long headerHeight,
        long footerHeight,
        long[] itemHeights,
        long currentChromeHeight,
        long freshChromeHeight,
        CvPageCount pageCount,
        params SectionBindingSpec[] groups)
    {
        var items = database.EnumerateExperienceItems().ToArray();
        var lists = database.EnumerateExperienceLists().ToArray();
        Assert.Equal(expected: items.Length, actual: itemHeights.Length);
        var sections = groups.Select(static group => group.Section)
            .Distinct()
            .ToArray();
        var experienceItems = items
            .Select((item, index) =>
            {
                var height = new LatexHeight(itemHeights[index]);
                return (item.Id, Height: height);
            })
            .ToDictionary(keySelector: static x => x.Id, elementSelector: static x => x.Height);
        var experienceHeadings = lists.ToDictionary(
            keySelector: static list => list.Id,
            elementSelector: static _ => new LatexHeight(5));
        var experienceChrome = lists.ToDictionary(
            keySelector: static list => list.Id,
            elementSelector: static _ => new LatexHeight(5));
        var emptyCompleteSections = new Dictionary<Section, LatexHeight>();
        var currentChrome = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: _ => new LatexHeight(currentChromeHeight));
        var freshChrome = sections.ToDictionary(
            keySelector: static section => section,
            elementSelector: _ => new LatexHeight(freshChromeHeight));
        var documentHeader = new LatexHeight(headerHeight);
        var documentFooter = new LatexHeight(footerHeight);
        var usablePageHeight = new LatexHeight(pageHeight);
        var snapshot = new CvMeasurementSnapshot(
            experienceItems: experienceItems,
            experienceHeadings: experienceHeadings,
            experienceChrome: experienceChrome,
            currentPageCompleteSections: emptyCompleteSections,
            currentPageSectionChrome: currentChrome,
            freshPageSectionChrome: freshChrome,
            documentHeader: documentHeader,
            documentFooter: documentFooter,
            usablePageHeight: usablePageHeight);
        var bindings = Bindings(groups);
        var sectionOrder = groups
            .Select(static group => group.Section)
            .ToImmutableArray();
        return new(
            database,
            snapshot,
            bindings,
            sectionOrder,
            pageCount);
    }

    private static CvExperienceSectionBindings Bindings(
        IReadOnlyCollection<SectionBindingSpec> groups)
    {
        var education = groups.FirstOrDefault(static group => group.Section == Section.Education).Key;
        var work = groups.FirstOrDefault(static group => group.Section == Section.WorkExperience).Key;
        var projects = groups.FirstOrDefault(static group => group.Section == Section.PersonalProjects).Key;
        var educationKey = education.Value is null
            ? new ExperienceKey("UnusedEducation")
            : education;
        var workKey = work.Value is null
            ? new ExperienceKey("UnusedWork")
            : work;
        var projectsKey = projects.Value is null
            ? new ExperienceKey("UnusedProjects")
            : projects;
        return new(educationKey: educationKey, workKey: workKey, personalProjectsKey: projectsKey);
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
        int score,
        params ExperienceListItem[] dependencies)
    {
        return new()
        {
            Text = RichText.Create($"{new PlainText
            {
                Text = text
            }}"),
            Tags = [new(tag, score)],
            DependsOn = [.. dependencies],
        };
    }

    private static ExperienceListItem RequiredItem(
        string text,
        Tag tag,
        int score,
        ItemRequirement requirement,
        params ExperienceListItem[] dependencies)
    {
        return new()
        {
            Text = RichText.Create($"{new PlainText
            {
                Text = text
            }}"),
            Tags = [new(tag, score)],
            DependsOn = [.. dependencies],
            Required = requirement,
        };
    }

    private static string[] SectionTexts(SearchResult result, ExperienceKey key)
    {
        return Texts(result.Get(key));
    }

    private static string[] Texts(ImmutableArray<Event> events)
    {
        return events.SelectMany(static item => item.SubItems)
                .Select(static item => item.Text.ToString()!)
                .ToArray();
    }
}
