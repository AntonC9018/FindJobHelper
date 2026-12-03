using System.Collections.Immutable;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class ExperienceSelectionTraceTests
{
    private static readonly ExperienceKey WorkKey = new("Work");
    private static readonly ExperienceKey ProjectsKey = new("Projects");

    [Fact]
    public void Trace_RecordsSelectedDependenciesBudgetThresholdExclusionAndOutsideSections()
    {
        var dotnetTag = new Tag(".NET");
        var unrelatedTag = new Tag("Unrelated");

        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");
        var personal = dbBuilder.Place(Place.Personal);
        var university = dbBuilder.Place("State University");

        dbBuilder.Job(job =>
        {
            job.Title("Senior Backend Engineer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));

            var prerequisite = job.Item(item =>
            {
                item.Text($"Migrated shared CI pipelines.");
                item.Tag(unrelatedTag, 1);
            });
            var primary = job.Item(item =>
            {
                item.Text($"Led .NET platform rewrite.");
                item.Tag(dotnetTag, 10);
            });
            primary.DependsOn(prerequisite);

            var conflicting = job.Item(item =>
            {
                item.Text($"Alternative phrasing of .NET rewrite.");
                item.Tag(dotnetTag, 9);
            });
            job.DoNotIncludeTogether([primary, conflicting]);

            job.Item(item =>
            {
                item.Text($"Low-signal .NET patch.");
                item.Tag(dotnetTag, 1);
            });

            job.Item(item =>
            {
                item.Text($"Maintained unrelated legacy script.");
                item.Tag(unrelatedTag, 8);
            });

            job.Item(item =>
            {
                item.Text($"Second strong .NET bullet.");
                item.Tag(dotnetTag, 8);
            });

            job.Item(item =>
            {
                item.Text($"Third strong .NET bullet blocked by section budget.");
                item.Tag(dotnetTag, 7);
            });
        });

        dbBuilder.PersonalProject(project =>
        {
            project.Title("Zero Budget Project");
            project.Place(personal);
            var start = new OptionalDateParts(Year: 2025, Month: 1);
            project.DateRange(DateRange.Ongoing(start));
            project.Item(item =>
            {
                item.Text($"Built a side project in .NET.");
                item.Tag(dotnetTag, 10);
            });
        });

        dbBuilder.BachelorsDegree(degree =>
        {
            degree.Title("BSc Computer Science");
            degree.Place(university);
            var start = new OptionalDateParts(Year: 2016, Month: 9);
            var end = new OptionalDateParts(Year: 2020, Month: 6);
            degree.DateRange(DateRange.Completed(start: start, end: end));
            degree.Item(item =>
            {
                item.Text($"Studied compilers.");
                item.Tag(dotnetTag, 5);
            });
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        searchBuilder.Tags(WeightedTags.Create([new ConfiguredTagWeight(dotnetTag, 1.0f)]));
        searchBuilder.Mmr(new MmrOptions(
            RelevanceWeight: 1.0f,
            SaturationQuota: 10,
            SaturationPenalty: 0.0f));
        searchBuilder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 3;
                options.ScoreLowerBound = 3.0f;
            });
        searchBuilder.Configure(
            ProjectsKey,
            static experience => experience.Type == ExperienceType.Project,
            static options =>
            {
                options.ItemBudget = 0;
            });

        var search = searchBuilder.Build();
        var result = search.Run(database.Experiences, NoOpProgressReporter.Instance);
        var trace = result.Trace;

        Assert.False(trace.LayoutEvaluated);
        Assert.Null(trace.LayoutValidationError);

        var jobTrace = Assert.Single(trace.Experiences, static e => e.Title == "Senior Backend Engineer");
        Assert.True(jobTrace.Included);
        Assert.False(jobTrace.IncludedAsEmptyHeading);
        Assert.Equal(expected: 3, actual: jobTrace.SelectedItemCount);

        var primaryTrace = FindItem(jobTrace, "Led .NET platform rewrite.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.Selected, actual: primaryTrace.Outcome);
        Assert.Equal(expected: "Direct", actual: primaryTrace.SelectionReason);
        Assert.NotNull(primaryTrace.ScoreBreakdown);
        Assert.Single(primaryTrace.MatchedTags);

        var dependencyTrace = FindItem(jobTrace, "Migrated shared CI pipelines.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.Selected, actual: dependencyTrace.Outcome);
        Assert.Equal(expected: "Dependency", actual: dependencyTrace.SelectionReason);
        Assert.Equal(expected: "Led .NET platform rewrite.", actual: dependencyTrace.DependencyOfText);

        var conflictTrace = FindItem(jobTrace, "Alternative phrasing of .NET rewrite.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.ExclusionSetConflict, actual: conflictTrace.Outcome);

        var thresholdTrace = FindItem(jobTrace, "Low-signal .NET patch.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.BelowScoreLowerBound, actual: thresholdTrace.Outcome);
        Assert.Equal(expected: 3.0f, actual: thresholdTrace.ScoreLowerBound);

        var noTagTrace = FindItem(jobTrace, "Maintained unrelated legacy script.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.NoTagMatches, actual: noTagTrace.Outcome);

        var budgetTrace = FindItem(jobTrace, "Third strong .NET bullet blocked by section budget.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.SectionBudgetExhausted, actual: budgetTrace.Outcome);

        var projectTrace = Assert.Single(trace.Experiences, static e => e.Title == "Zero Budget Project");
        Assert.False(projectTrace.Included);
        var projectItem = Assert.Single(projectTrace.Items);
        Assert.Equal(expected: ExperienceItemTraceOutcome.ZeroItemBudget, actual: projectItem.Outcome);
        Assert.Contains(
            expectedSubstring: "section item budget is 0",
            actualString: projectTrace.Summary,
            StringComparison.Ordinal);

        var degreeTrace = Assert.Single(trace.Experiences, static e => e.Title == "BSc Computer Science");
        Assert.Null(degreeTrace.Section);
        Assert.False(degreeTrace.Included);
        var degreeItem = Assert.Single(degreeTrace.Items);
        Assert.Equal(expected: ExperienceItemTraceOutcome.OutsideConfiguredSections, actual: degreeItem.Outcome);
    }

    [Fact]
    public void Trace_RecordsNonPositiveMmrScoreAndAdmissionPolicyRejection()
    {
        var dotnetTag = new Tag(".NET");
        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");

        dbBuilder.Job(job =>
        {
            job.Title("Platform Engineer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));
            job.Item(item =>
            {
                item.Text($"Built first .NET service.");
                item.Tag(dotnetTag, 10);
            });
            job.Item(item =>
            {
                item.Text($"Built second .NET service.");
                item.Tag(dotnetTag, 2);
            });
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        searchBuilder.Tags(WeightedTags.Create([new ConfiguredTagWeight(dotnetTag, 1.0f)]));
        searchBuilder.Mmr(new MmrOptions(
            RelevanceWeight: 0.7f,
            SaturationQuota: 1,
            SaturationPenalty: 1.0f));
        searchBuilder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 5;
            });

        var search = searchBuilder.Build();
        var mmrResult = search.Run(database.Experiences, NoOpProgressReporter.Instance);
        var mmrJob = Assert.Single(mmrResult.Trace.Experiences);
        var secondMmrItem = FindItem(mmrJob, "Built second .NET service.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.NonPositiveMmrScore, actual: secondMmrItem.Outcome);
        Assert.NotNull(secondMmrItem.ScoreBreakdown);
        Assert.True(secondMmrItem.ScoreBreakdown.NormalizedMmrScore <= 0.0f);

        var rejectingPolicy = new RejectingSecondItemPolicy();
        var policyResult = search.Run(
            database: database,
            admissionPolicy: rejectingPolicy,
            progress: NoOpProgressReporter.Instance);
        var policyJob = Assert.Single(policyResult.Trace.Experiences);
        var rejectedItem = FindItem(policyJob, "Built second .NET service.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.AdmissionPolicyRejected, actual: rejectedItem.Outcome);
        Assert.Equal(expected: "Exceeded single-page height limit.", actual: rejectedItem.RejectionDetail);
    }

    [Fact]
    public void TraceFilter_FiltersByExperienceTagsIncludeRelatedAndOnlyExcluded()
    {
        var tagsBuilder = new TagsDatabaseBuilder();
        var dotnet = tagsBuilder.Tag(".NET");
        var testing = tagsBuilder.Tag("Testing");
        testing.IsIncludedIn(dotnet)
            .By(0.4f)
            .WhichIsIncludedInIt()
            .By(0.2f);
        var tagsDatabase = tagsBuilder.Build().Database!;

        var dotnetTag = new Tag(".NET");
        var testingTag = new Tag("Testing");

        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");
        dbBuilder.Job(job =>
        {
            job.Title("Core Services Engineer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));
            job.Item(item =>
            {
                item.Text($"Built .NET APIs.");
                item.Tag(dotnetTag, 10);
            });
            job.Item(item =>
            {
                item.Text($"Expanded integration testing.");
                item.Tag(testingTag, 9);
            });
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        var dotnetWeights = new[] { new NamedTagWeight(Tag: ".NET", Weight: 1.0f) };
        searchBuilder.Tags(tagsDatabase.Weighted(dotnetWeights));
        searchBuilder.Configure(
            WorkKey,
            static experience => experience.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 1;
            });

        var bindings = new CvExperienceSectionBindings(
            educationKey: new ExperienceKey("Education"),
            workKey: WorkKey,
            personalProjectsKey: ProjectsKey);
        var configuredSearch = new ConfiguredCvSearch(
            Search: searchBuilder.Build(),
            Sections: bindings,
            Skills: [],
            Technologies: [],
            SectionOrder: [Section.WorkExperience],
            PageCount: CvPageCount.OnePage,
            PageLayout: null);
        var trace = configuredSearch.RunTraceWithoutLayout(database, NoOpProgressReporter.Instance);

        var withRelated = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                Tags = [".NET"],
                IncludeRelatedTags = true,
                OnlyExcluded = true,
            },
            tagsDatabase: tagsDatabase);
        var withRelatedJob = Assert.Single(withRelated.Experiences);
        var relatedItem = Assert.Single(withRelatedJob.Items);
        Assert.Equal(expected: "Expanded integration testing.", actual: relatedItem.Text);
        Assert.Equal(expected: ExperienceItemTraceOutcome.SectionBudgetExhausted, actual: relatedItem.Outcome);

        var directOnly = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                Tags = [".NET"],
                IncludeRelatedTags = false,
                OnlyExcluded = true,
            },
            tagsDatabase: tagsDatabase);
        Assert.Empty(directOnly.Experiences);
    }

    [Fact]
    public void TraceFilter_MatchesExperienceDescriptionExperienceUrlsAndItemUrls()
    {
        var tagsBuilder = new TagsDatabaseBuilder();
        tagsBuilder.Tag(".NET");
        var tagsDatabase = tagsBuilder.Build().Database!;
        var dotnetTag = new Tag(".NET");

        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");
        dbBuilder.Job(job =>
        {
            job.Title("Systems Engineer");
            job.Place(acme);
            job.Description($"Owned observability telemetry pipelines.");
            job.Url("https://example.test/acme-team");
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));
            job.Item(item =>
            {
                var link = new Href
                {
                    Url = new Uri("https://example.test/embed/456"),
                    Text = new PlainText
                    {
                        Text = "spec",
                    },
                };
                item.Text($"Built a .NET collector ({link}).");
                item.Url("https://example.test/collector-pr");
                item.Tag(dotnetTag, 10);
            });
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        var dotnetWeights = new[] { new NamedTagWeight(Tag: ".NET", Weight: 1.0f) };
        searchBuilder.Tags(tagsDatabase.Weighted(dotnetWeights));
        searchBuilder.Configure(
            WorkKey,
            static list => list.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 1;
            });

        var bindings = new CvExperienceSectionBindings(
            educationKey: new ExperienceKey("Education"),
            workKey: WorkKey,
            personalProjectsKey: ProjectsKey);
        var configuredSearch = new ConfiguredCvSearch(
            Search: searchBuilder.Build(),
            Sections: bindings,
            Skills: [],
            Technologies: [],
            SectionOrder: [Section.WorkExperience],
            PageCount: CvPageCount.OnePage,
            PageLayout: null);
        var trace = configuredSearch.RunTraceWithoutLayout(database, NoOpProgressReporter.Instance);

        var byDescription = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                Text = "observability telemetry",
            },
            tagsDatabase: tagsDatabase);
        Assert.Single(byDescription.Experiences);

        var byExperienceUrl = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                Text = "acme-team",
            },
            tagsDatabase: tagsDatabase);
        Assert.Single(byExperienceUrl.Experiences);

        var byItemUrl = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                Text = "collector-pr",
            },
            tagsDatabase: tagsDatabase);
        var matchedExperience = Assert.Single(byItemUrl.Experiences);
        Assert.Single(matchedExperience.Items);

        var byEmbeddedLink = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                Text = "embed/456",
            },
            tagsDatabase: tagsDatabase);
        Assert.Single(byEmbeddedLink.Experiences);

        var experienceFilterByDescription = trace.Filter(
            filter: new ExperienceSelectionTraceFilter
            {
                ExperienceText = "observability telemetry",
            },
            tagsDatabase: tagsDatabase);
        Assert.Empty(experienceFilterByDescription.Experiences);
    }

    [Fact]
    public void RunTrace_WithMeasurements_CapturesLayoutValidationErrorWithoutLosingTrace()
    {
        var tagsBuilder = new TagsDatabaseBuilder();
        tagsBuilder.Tag(".NET");
        var tagsDatabase = tagsBuilder.Build().Database!;
        var dotnetTag = new Tag(".NET");

        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");
        dbBuilder.Job(job =>
        {
            job.Title("Backend Developer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));
            job.Item(item =>
            {
                item.Text($"Built a .NET service.");
                item.Tag(dotnetTag, 10);
            });
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        var dotnetWeights = new[] { new NamedTagWeight(Tag: ".NET", Weight: 1.0f) };
        searchBuilder.Tags(tagsDatabase.Weighted(dotnetWeights));
        searchBuilder.Configure(
            WorkKey,
            static list => list.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 1;
            });

        var listId = new ExperienceListId(0);
        var itemId = new ExperienceItemId(listId, 0);
        var documentHeader = new LatexHeight(100);
        var documentFooter = new LatexHeight(20);
        var usablePageHeight = new LatexHeight(1000);
        var measurements = new CvMeasurementSnapshot(
            experienceItems: new Dictionary<ExperienceItemId, LatexHeight>
            {
                [itemId] = new LatexHeight(20),
            },
            experienceHeadings: new Dictionary<ExperienceListId, LatexHeight>
            {
                [listId] = new LatexHeight(30),
            },
            experienceChrome: new Dictionary<ExperienceListId, LatexHeight>
            {
                [listId] = new LatexHeight(40),
            },
            currentPageCompleteSections: new Dictionary<Section, LatexHeight>(),
            currentPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.WorkExperience] = new LatexHeight(20),
            },
            freshPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.WorkExperience] = new LatexHeight(20),
            },
            documentHeader: documentHeader,
            documentFooter: documentFooter,
            usablePageHeight: usablePageHeight);

        var bindings = new CvExperienceSectionBindings(
            educationKey: new ExperienceKey("Education"),
            workKey: WorkKey,
            personalProjectsKey: ProjectsKey);
        var twoPages = CvPageCount.Exact(2);
        var configuredSearch = new ConfiguredCvSearch(
            Search: searchBuilder.Build(),
            Sections: bindings,
            Skills: [],
            Technologies: [],
            SectionOrder: [Section.WorkExperience],
            PageCount: twoPages,
            PageLayout: null);
        var trace = configuredSearch.RunTrace(
            database: database,
            measurements: measurements,
            progress: NoOpProgressReporter.Instance);

        Assert.True(trace.LayoutEvaluated);
        Assert.NotNull(trace.LayoutValidationError);
        var tracedExperience = Assert.Single(trace.Experiences);
        Assert.True(tracedExperience.Included);
        var tracedItem = Assert.Single(tracedExperience.Items);
        Assert.Equal(expected: ExperienceItemTraceOutcome.Selected, actual: tracedItem.Outcome);
    }

    [Fact]
    public void Trace_AlwaysItemBlockedByExclusionSetWithoutTagMatches_ReportsExclusionSetConflict()
    {
        var dotnetTag = new Tag(".NET");
        var unrelatedTag = new Tag("Unrelated");
        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");

        dbBuilder.Job(job =>
        {
            job.Title("Principal Engineer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));
            var firstAlways = job.Item(item =>
            {
                item.Text($"Always item one.");
                item.Tag(dotnetTag, 10);
                item.Required().Always();
            });
            var secondAlways = job.Item(item =>
            {
                item.Text($"Always item two without matching tags.");
                item.Tag(unrelatedTag, 5);
                item.Required().Always();
            });
            job.DoNotIncludeTogether([firstAlways, secondAlways]);
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        searchBuilder.Tags(WeightedTags.Create([new ConfiguredTagWeight(dotnetTag, 1.0f)]));
        searchBuilder.Configure(
            WorkKey,
            static list => list.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 5;
            });

        var search = searchBuilder.Build();
        var result = search.Run(database.Experiences, NoOpProgressReporter.Instance);
        var jobTrace = Assert.Single(result.Trace.Experiences);
        var secondTrace = FindItem(jobTrace, "Always item two without matching tags.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.ExclusionSetConflict, actual: secondTrace.Outcome);
    }

    [Fact]
    public void RunTrace_CapturesFixedContentOverflowAndRequiredItemOverflowWithoutLosingPriorSelections()
    {
        var tagsBuilder = new TagsDatabaseBuilder();
        tagsBuilder.Tag(".NET");
        var tagsDatabase = tagsBuilder.Build().Database!;
        var dotnetTag = new Tag(".NET");

        var dbBuilder = new ExperienceDatabaseBuilder();
        var acme = dbBuilder.Place("Acme Corp");
        dbBuilder.Job(job =>
        {
            job.Title("Staff Engineer");
            job.Place(acme);
            var start = new OptionalDateParts(Year: 2024, Month: 1);
            job.DateRange(DateRange.Ongoing(start));
            job.Item(item =>
            {
                item.Text($"First required bullet.");
                item.Tag(dotnetTag, 10);
                item.Required().Always();
            });
            job.Item(item =>
            {
                item.Text($"Oversized required bullet.");
                item.Tag(dotnetTag, 9);
                item.Required().Always();
            });
            job.Item(item =>
            {
                item.Text($"Unreached normal bullet.");
                item.Tag(dotnetTag, 8);
            });
        });

        var database = dbBuilder.Build();
        var searchBuilder = new SearchBuilder();
        var dotnetWeights = new[] { new NamedTagWeight(Tag: ".NET", Weight: 1.0f) };
        searchBuilder.Tags(tagsDatabase.Weighted(dotnetWeights));
        searchBuilder.Configure(
            WorkKey,
            static list => list.Type == ExperienceType.Job,
            static options =>
            {
                options.ItemBudget = 5;
            });

        var bindings = new CvExperienceSectionBindings(
            educationKey: new ExperienceKey("Education"),
            workKey: WorkKey,
            personalProjectsKey: ProjectsKey);
        var configuredSearch = new ConfiguredCvSearch(
            Search: searchBuilder.Build(),
            Sections: bindings,
            Skills: [],
            Technologies: [],
            SectionOrder: [Section.WorkExperience],
            PageCount: CvPageCount.OnePage,
            PageLayout: null);

        var listId = new ExperienceListId(0);
        var firstItemId = new ExperienceItemId(listId, 0);
        var secondItemId = new ExperienceItemId(listId, 1);
        var thirdItemId = new ExperienceItemId(listId, 2);

        var fixedOverflowHeader = new LatexHeight(900);
        var fixedOverflowFooter = new LatexHeight(200);
        var usableHeight = new LatexHeight(1000);
        var fixedOverflowMeasurements = new CvMeasurementSnapshot(
            experienceItems: new Dictionary<ExperienceItemId, LatexHeight>
            {
                [firstItemId] = new LatexHeight(20),
                [secondItemId] = new LatexHeight(20),
                [thirdItemId] = new LatexHeight(20),
            },
            experienceHeadings: new Dictionary<ExperienceListId, LatexHeight>
            {
                [listId] = new LatexHeight(30),
            },
            experienceChrome: new Dictionary<ExperienceListId, LatexHeight>
            {
                [listId] = new LatexHeight(40),
            },
            currentPageCompleteSections: new Dictionary<Section, LatexHeight>(),
            currentPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.WorkExperience] = new LatexHeight(20),
            },
            freshPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.WorkExperience] = new LatexHeight(20),
            },
            documentHeader: fixedOverflowHeader,
            documentFooter: fixedOverflowFooter,
            usablePageHeight: usableHeight);

        var fixedOverflowTrace = configuredSearch.RunTrace(
            database: database,
            measurements: fixedOverflowMeasurements,
            progress: NoOpProgressReporter.Instance);
        Assert.True(fixedOverflowTrace.LayoutEvaluated);
        Assert.NotNull(fixedOverflowTrace.LayoutValidationError);
        var fixedOverflowJob = Assert.Single(fixedOverflowTrace.Experiences);
        Assert.Equal(expected: 0, actual: fixedOverflowJob.SelectedItemCount);
        Assert.All(
            fixedOverflowJob.Items,
            item =>
            {
                Assert.Equal(
                    expected: ExperienceItemTraceOutcome.AdmissionPolicyRejected,
                    actual: item.Outcome);
                Assert.Equal(
                    expected: fixedOverflowTrace.LayoutValidationError,
                    actual: item.RejectionDetail);
            });

        var normalHeader = new LatexHeight(100);
        var normalFooter = new LatexHeight(20);
        var requiredOverflowMeasurements = new CvMeasurementSnapshot(
            experienceItems: new Dictionary<ExperienceItemId, LatexHeight>
            {
                [firstItemId] = new LatexHeight(20),
                [secondItemId] = new LatexHeight(950),
                [thirdItemId] = new LatexHeight(20),
            },
            experienceHeadings: new Dictionary<ExperienceListId, LatexHeight>
            {
                [listId] = new LatexHeight(30),
            },
            experienceChrome: new Dictionary<ExperienceListId, LatexHeight>
            {
                [listId] = new LatexHeight(40),
            },
            currentPageCompleteSections: new Dictionary<Section, LatexHeight>(),
            currentPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.WorkExperience] = new LatexHeight(20),
            },
            freshPageSectionChrome: new Dictionary<Section, LatexHeight>
            {
                [Section.WorkExperience] = new LatexHeight(20),
            },
            documentHeader: normalHeader,
            documentFooter: normalFooter,
            usablePageHeight: usableHeight);

        var requiredOverflowTrace = configuredSearch.RunTrace(
            database: database,
            measurements: requiredOverflowMeasurements,
            progress: NoOpProgressReporter.Instance);
        Assert.True(requiredOverflowTrace.LayoutEvaluated);
        Assert.NotNull(requiredOverflowTrace.LayoutValidationError);
        var requiredOverflowJob = Assert.Single(requiredOverflowTrace.Experiences);
        var firstTrace = FindItem(requiredOverflowJob, "First required bullet.");
        var secondTrace = FindItem(requiredOverflowJob, "Oversized required bullet.");
        var thirdTrace = FindItem(requiredOverflowJob, "Unreached normal bullet.");
        Assert.Equal(expected: ExperienceItemTraceOutcome.Selected, actual: firstTrace.Outcome);
        Assert.Equal(expected: ExperienceItemTraceOutcome.AdmissionPolicyRejected, actual: secondTrace.Outcome);
        Assert.NotNull(secondTrace.RejectionDetail);
        Assert.Equal(expected: ExperienceItemTraceOutcome.AdmissionPolicyRejected, actual: thirdTrace.Outcome);
        Assert.Equal(expected: requiredOverflowTrace.LayoutValidationError, actual: thirdTrace.RejectionDetail);
    }

    private static ExperienceItemTrace FindItem(ExperienceListTrace experience, string text)
    {
        return Assert.Single(experience.Items, item => item.Text == text);
    }

    private sealed class RejectingSecondItemPolicy : ISelectionAdmissionPolicy
    {
        public bool PrioritizeMinimums => false;

        public bool FillAvailableCapacity => true;

        public SelectionAdmissionDecision Evaluate(SelectionAdmission admission)
        {
            if (admission.Items.Any(static item => item.Text.ToString() == "Built second .NET service."))
            {
                return SelectionAdmissionDecision.Reject("Exceeded single-page height limit.");
            }

            return SelectionAdmissionDecision.Accepted;
        }

        public void Commit(SelectionAdmission admission)
        {
        }
    }
}
