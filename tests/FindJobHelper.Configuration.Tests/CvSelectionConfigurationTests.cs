using System.Text.Json;
using System.Text.Json.Nodes;
using FindJobHelper.Configuration;
using FindJobHelper.Configuration.Json;
using FindJobHelper.Core;
using FindJobHelper.CVGeneration;
using ProviderFixtures.SyntheticProvider;

namespace FindJobHelper.Configuration.Tests;

public sealed class CvSelectionConfigurationTests
{
    [Fact]
    public void CvPageCount_HasExplicitExactAndUnrestrictedSemantics()
    {
        var unrestricted = CvPageCount.Unrestricted;
        var exact = CvPageCount.Exact(3);

        Assert.True(unrestricted.IsUnrestricted);
        Assert.False(unrestricted.IsExact);
        Assert.Null(unrestricted.ExactCount);
        Assert.True(exact.IsExact);
        Assert.False(exact.IsUnrestricted);
        Assert.Equal(expected: 3, actual: exact.ExactCount);
        Assert.Equal(expected: "Exactly 3 pages", actual: exact.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => CvPageCount.Exact(0));
    }

    [Fact]
    public void DomainConfiguration_DoesNotExposeJsonPresenceTracking()
    {
        var propertyNames = typeof(CvSelectionConfiguration)
            .GetProperties()
            .Select(static property => property.Name)
            .ToArray();

        Assert.Contains(nameof(CvSelectionConfiguration.PageCount), propertyNames);
        Assert.DoesNotContain("LimitToOnePage", propertyNames);
        Assert.DoesNotContain("IsLimitToOnePageSpecified", propertyNames);
        Assert.DoesNotContain("IsPageCountSpecified", propertyNames);
    }

    [Fact]
    public async Task LoadAsync_MapsSelectionConfiguration()
    {
        var configuration = await CvSelectionConfigurationLoader.LoadAsync(
            FixturePath,
            CancellationToken.None);
        var tagsDatabase = TagsDatabaseFactory.Create().TagsDatabase;

        var search = configuration.BuildSearch(tagsDatabase);

        Assert.Equal(expected: new[] { "E2E Skill" }, actual: search.Skills.Select(x => x.Value));
        Assert.Equal(expected: new[] { "E2E JSON Configuration" }, actual: search.Technologies.Select(x => x.Value));
        Assert.Equal(
            expected: new[]
            {
                Section.WorkExperience,
                Section.PersonalProjects,
                Section.Education,
            },
            actual: search.SectionOrder);
        Assert.Equal(expected: "Education", actual: search.Sections.EducationKey.Value);
        Assert.Equal(expected: "Work", actual: search.Sections.WorkKey.Value);
        Assert.Equal(expected: "PersonalProjects", actual: search.Sections.PersonalProjectsKey.Value);
        Assert.Equal(expected: 0, actual: configuration.Selection.Education.MinItemBudget);
        Assert.Equal(expected: 1, actual: configuration.Selection.Education.ItemBudget);
        Assert.Equal(expected: 0, actual: configuration.Selection.Education.RecencyBoost);
        Assert.Equal(expected: 0, actual: configuration.Selection.WorkExperience.RecencyBoost);
        Assert.Equal(expected: 0, actual: configuration.Selection.PersonalProjects.RecencyBoost);
        Assert.Equal(expected: 0f, actual: configuration.Selection.Default.DirectMatchBoost);
        Assert.Equal(expected: 0f, actual: configuration.Selection.Education.DirectMatchBoost);
        Assert.Equal(expected: 0f, actual: configuration.Selection.WorkExperience.DirectMatchBoost);
        Assert.Equal(expected: 0f, actual: configuration.Selection.PersonalProjects.DirectMatchBoost);
        Assert.Equal(expected: CvPageCount.OnePage, actual: configuration.PageCount);
        Assert.Equal(expected: CvPageCount.OnePage, actual: search.PageCount);
        Assert.Null(configuration.PageLayout);
        Assert.Null(search.PageLayout);
    }

    [Fact]
    public async Task LoadAsync_MapsProfessionAndCanonicalizesKnownHeaderLinks()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("profession", "Platform Engineer")
            .SetJson(
                path: "header.links.order",
                json: """
                ["portfolio", "YOUTUBE", "LinkedIn", "github"]
                """)
            .ToJsonString();

        var configuration = await LoadAsync(json);

        Assert.Equal(expected: "Platform Engineer", actual: configuration.Profession);
        Assert.Equal(
            expected: new[]
            {
                HeaderLinkName.Portfolio,
                HeaderLinkName.YouTube,
                HeaderLinkName.LinkedIn,
                HeaderLinkName.GitHub,
            },
            actual: configuration.HeaderLinkOrder);
    }

    [Fact]
    public async Task LoadAsync_UsesDefaultHeaderOrderForNullAndEmptyCustomOrderForEmptyArray()
    {
        var nullOrderJson = (await ReadFixtureTreeAsync())
            .Set("header.links.order", null)
            .ToJsonString();
        var emptyOrderJson = (await ReadFixtureTreeAsync())
            .SetJson(path: "header.links.order", json: "[]")
            .ToJsonString();

        var nullOrderConfiguration = await LoadAsync(nullOrderJson);
        var emptyOrderConfiguration = await LoadAsync(emptyOrderJson);

        Assert.True(nullOrderConfiguration.HeaderLinkOrder.IsDefault);
        Assert.False(emptyOrderConfiguration.HeaderLinkOrder.IsDefault);
        Assert.Empty(emptyOrderConfiguration.HeaderLinkOrder);
    }

    [Fact]
    public async Task LoadAsync_RejectsDuplicateKnownHeaderLinksIgnoringCase()
    {
        var json = (await ReadFixtureTreeAsync())
            .SetJson(path: "header.links.order", json: """["GitHub", "github"]""")
            .ToJsonString();

        var exception = await LoadInvalidAsync(json, buildSearch: false);

        Assert.Contains(
            expectedSubstring: "Header link 'GitHub' is configured more than once",
            actualString: exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_PreservesUnknownHeaderLinkNames()
    {
        var json = (await ReadFixtureTreeAsync())
            .SetJson(path: "header.links.order", json: """["Mastodon"]""")
            .ToJsonString();

        var configuration = await LoadAsync(json);

        var name = Assert.Single(configuration.HeaderLinkOrder);
        Assert.Equal(expected: new HeaderLinkName("Mastodon"), actual: name);
    }

    [Fact]
    public async Task LoadAsync_MapsFourPageExplicitLayoutAndDerivesFlattenedOrder()
    {
        var json = await WithSectionOrderAsync(
            """
            [
              { "page": 1, "sections": ["Languages", "Education"] },
              { "pages": "2-3", "sections": ["WorkExperience"] },
              { "page": 4, "sections": ["PersonalProjects"] }
            ]
            """);

        var configuration = await LoadAsync(json);
        var search = configuration.BuildSearch(TagsDatabaseFactory.Create().TagsDatabase);

        var layout = Assert.IsType<CvPageLayout>(configuration.PageLayout);
        Assert.Same(expected: layout, actual: search.PageLayout);
        Assert.Equal(expected: CvPageCount.Exact(4), actual: configuration.PageCount);
        Assert.Equal(expected: CvPageCount.Exact(4), actual: search.PageCount);
        Assert.Equal(expected: 4, actual: layout.PageCount);
        Assert.Equal(
            expected: new[]
            {
                Section.Languages,
                Section.Education,
                Section.WorkExperience,
                Section.PersonalProjects,
            },
            actual: layout.SectionOrder);
        Assert.True(layout.SectionOrder.SequenceEqual(configuration.SectionOrder));
        Assert.Collection(
            layout.Blocks,
            block =>
            {
                Assert.Equal(expected: 1, actual: block.FirstPage);
                Assert.Equal(expected: 1, actual: block.LastPage);
                Assert.Equal(expected: 1, actual: block.AllocatedPageCount);
                Assert.Equal(
                    expected: new[] { Section.Languages, Section.Education },
                    actual: block.Sections);
            },
            block =>
            {
                Assert.Equal(expected: 2, actual: block.FirstPage);
                Assert.Equal(expected: 3, actual: block.LastPage);
                Assert.Equal(expected: 2, actual: block.AllocatedPageCount);
                Assert.Equal(expected: new[] { Section.WorkExperience }, actual: block.Sections);
            },
            block =>
            {
                Assert.Equal(expected: 4, actual: block.FirstPage);
                Assert.Equal(expected: 4, actual: block.LastPage);
                Assert.Equal(expected: new[] { Section.PersonalProjects }, actual: block.Sections);
            });
    }

    [Fact]
    public void SectionOrderCollectionConverter_RoundTripsPageRangeSyntax()
    {
        const string json =
            """[{"page":1,"sections":["Languages"]},{"pages":"2-3","sections":["WorkExperience"]}]""";

        var sectionOrder = JsonSerializer.Deserialize<SectionOrderCollection>(json);

        Assert.NotNull(sectionOrder);
        Assert.Empty(sectionOrder.ValidationErrors);
        Assert.True(sectionOrder.IsExplicit);
        Assert.Equal(
            expected: new[] { Section.Languages, Section.WorkExperience },
            actual: sectionOrder.Sections);
        var sectionOrderLayout = Assert.IsType<CvPageLayout>(sectionOrder.PageLayout);
        Assert.Equal(expected: 3, actual: sectionOrderLayout.PageCount);
        Assert.Equal(expected: json, actual: JsonSerializer.Serialize(sectionOrder));
        var sectionOrderProperty = typeof(JsonCvSelectionConfiguration)
            .GetProperty(nameof(JsonCvSelectionConfiguration.SectionOrder))!;
        Assert.Equal(
            expected: typeof(SectionOrderCollection),
            actual: sectionOrderProperty.PropertyType);
    }

    [Fact]
    public async Task LoadAsync_AcceptsMatchingPageCountWithExplicitLayout()
    {
        var json = await WithSectionOrderAsync(
            """
            [
              { "page": 1, "sections": ["Languages", "Education"] },
              { "pages": "2-3", "sections": ["WorkExperience"] },
              { "page": 4, "sections": ["PersonalProjects"] }
            ]
            """);
        var document = TestJsonTree.Parse(json)
            .Set("pageCount", 4);

        var configuration = await LoadAsync(document.ToJsonString());
        var search = configuration.BuildSearch(TagsDatabaseFactory.Create().TagsDatabase);

        Assert.Equal(expected: CvPageCount.Exact(4), actual: configuration.PageCount);
        Assert.Equal(expected: CvPageCount.Exact(4), actual: search.PageCount);
        var layout = Assert.IsType<CvPageLayout>(configuration.PageLayout);
        Assert.Equal(expected: 4, actual: layout.PageCount);
        Assert.Same(expected: configuration.PageLayout, actual: search.PageLayout);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task LoadAsync_RejectsMismatchedPageCountWithExplicitLayout(int pageCount)
    {
        var json = await WithSectionOrderAsync(
            """
            [
              { "page": 1, "sections": ["Languages"] },
              { "pages": "2-4", "sections": ["WorkExperience"] }
            ]
            """);
        var document = TestJsonTree.Parse(json)
            .Set("pageCount", pageCount);

        var exception = await LoadInvalidAsync(document.ToJsonString(), buildSearch: false);

        Assert.Contains(expectedSubstring: $"'pageCount' is {pageCount}", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "object-form 'sectionOrder' defines 4 page(s)",
            actualString: exception.Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("null")]
    public async Task LoadAsync_RejectsInvalidPageCountWithExplicitLayoutWithoutMismatch(
        string pageCount)
    {
        var json = await WithSectionOrderAsync(
            """[{ "page": 1, "sections": ["WorkExperience"] }]""");
        var document = TestJsonTree.Parse(json)
            .SetJson(path: "pageCount", json: pageCount);

        var exception = await LoadInvalidAsync(document.ToJsonString(), buildSearch: false);

        Assert.Contains(
            expectedSubstring: "'pageCount' must be a positive 32-bit integer",
            actualString: exception.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            expectedSubstring: "object-form 'sectionOrder' defines",
            actualString: exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_RejectsLimitToOnePageWithExplicitLayout()
    {
        var json = await WithSectionOrderAsync(
            """[{ "page": 1, "sections": ["WorkExperience"] }]""");
        var document = TestJsonTree.Parse(json)
            .Set("limitToOnePage", false);

        var exception = await LoadInvalidAsync(document.ToJsonString(), buildSearch: false);

        Assert.Contains(expectedSubstring: "limitToOnePage", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "derived", actualString: exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(
        """["Languages", { "page": 1, "sections": ["WorkExperience"] }]""",
        "mixed")]
    [InlineData(
        """[{ "pages": "1-1", "sections": ["WorkExperience"] }]""",
        "start is less than end")]
    [InlineData(
        """[{ "pages": "1 - 2", "sections": ["WorkExperience"] }]""",
        "start-end")]
    [InlineData(
        """[{ "page": 1, "pages": "1-2", "sections": ["WorkExperience"] }]""",
        "exactly one")]
    [InlineData(
        """[{ "page": 1, "sections": [] }]""",
        "at least one")]
    [InlineData(
        """[{ "page": 1, "sections": ["NotASection"] }]""",
        "valid section")]
    [InlineData(
        """[{ "page": 1, "sections": ["Languages"] }, { "page": 3, "sections": ["WorkExperience"] }]""",
        "requires page 2")]
    [InlineData(
        """[{ "page": 1, "sections": ["Languages"] }, { "page": 1, "sections": ["WorkExperience"] }]""",
        "overlaps")]
    [InlineData(
        """[{ "page": 2, "sections": ["Languages"] }, { "page": 1, "sections": ["WorkExperience"] }]""",
        "unordered")]
    [InlineData(
        """[{ "page": 1, "sections": ["Languages"] }, { "page": 2, "sections": ["Languages"] }]""",
        "more than once")]
    [InlineData(
        """[{ "page": 1, "sections": ["Languages"], "unexpected": true }]""",
        "unknown property")]
    [InlineData(
        """[{ "page": 1, "sections": ["Languages", "Languages"] }]""",
        "more than once")]
    public async Task LoadAsync_RejectsInvalidExplicitLayouts(
        string sectionOrder,
        string expectedMessage)
    {
        var json = await WithSectionOrderAsync(sectionOrder);

        var exception = await LoadInvalidAsync(json, buildSearch: false);

        Assert.Contains(
            expectedSubstring: expectedMessage,
            actualString: exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoadAsync_MapsRecencyBoost()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("selection.workExperience.recencyBoost", 0.25)
            .ToJsonString();

        var configuration = await LoadAsync(json);

        Assert.Equal(expected: 0.25f, actual: configuration.Selection.WorkExperience.RecencyBoost);
        Assert.Equal(expected: 0, actual: configuration.Selection.Education.RecencyBoost);
        Assert.Equal(expected: 0, actual: configuration.Selection.PersonalProjects.RecencyBoost);
    }

    [Fact]
    public async Task LoadAsync_MapsDirectMatchBoostOverrides()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("selection.default.directMatchBoost", 0.25)
            .Set("selection.workExperience.directMatchBoost", 0.5)
            .Set("selection.personalProjects.directMatchBoost", 0)
            .ToJsonString();

        var configuration = await LoadAsync(json);

        Assert.Equal(expected: 0.25f, actual: configuration.Selection.Default.DirectMatchBoost);
        Assert.Equal(expected: 0f, actual: configuration.Selection.Education.DirectMatchBoost);
        Assert.Equal(expected: 0.5f, actual: configuration.Selection.WorkExperience.DirectMatchBoost);
        Assert.Equal(expected: 0, actual: configuration.Selection.PersonalProjects.DirectMatchBoost);
    }

    [Fact]
    public void SelectionOptionsConfiguration_DirectMatchBoostDefaultsToZero()
    {
        var configuration = new SelectionOptionsConfiguration();
        var options = new SearchPredicateOptions
        {
            DirectMatchBoost = 0.25f,
        };

        configuration.Apply(options);

        Assert.Equal(expected: 0f, actual: configuration.DirectMatchBoost);
        Assert.Equal(expected: 0.25f, actual: options.DirectMatchBoost.Value);
        Assert.Equal(
            expected: default,
            actual: new SearchPredicateOptions().DirectMatchBoost);
    }

    [Fact]
    public void SelectionOptionsConfiguration_OmittedSectionValuesPreserveDefaults()
    {
        var defaults = new SelectionOptionsConfiguration
        {
            MinItemBudget = 2,
            ItemBudget = 8,
            ScoreLowerBound = 0.4f,
            RecencyBoost = 0.3f,
            DirectMatchBoost = 0.2f,
        };
        var section = new SelectionOptionsConfiguration
        {
            ItemBudget = 5,
        };
        var options = new SearchPredicateOptions();

        defaults.Apply(options);
        section.Apply(options);

        Assert.Equal(expected: 2, actual: options.MinItemBudget);
        Assert.Equal(expected: 5, actual: options.ItemBudget);
        Assert.Equal(expected: 0.4f, actual: options.ScoreLowerBound);
        Assert.Equal(expected: 0.3f, actual: options.RecencyBoost.Value);
        Assert.Equal(expected: 0.2f, actual: options.DirectMatchBoost.Value);
    }

    [Fact]
    public async Task LoadAsync_AllowsCommentsAndTrailingCommas()
    {
        var json = await ReadFixtureAsync();
        var openBraceEnd = json.IndexOf('{') + 1;
        json = json.Insert(openBraceEnd, "\n  // Job-specific CV settings");
        var closeBraceIndex = json.LastIndexOf('}');
        json = json.Insert(closeBraceIndex, ",");

        var configuration = await LoadAsync(json);

        Assert.Equal(expected: CvPageCount.OnePage, actual: configuration.PageCount);
    }

    [Fact]
    public async Task BuildSearch_AlwaysIncludesEveryWorkExperienceHeading()
    {
        var configuration = await CvSelectionConfigurationLoader.LoadAsync(
            FixturePath,
            CancellationToken.None);
        var (tags, tagsDatabase) = TagsDatabaseFactory.Create();
        var database = ExperienceDatabaseFactory.Create(tags);
        var configured = configuration.BuildSearch(tagsDatabase);

        var result = configured.Search.Run(
            database.Experiences,
            NoOpProgressReporter.Instance);

        var expectedTitles = database.Experiences
            .Where(static experience => experience.Type == ExperienceType.Job)
            .OrderByDescending(static experience => experience.DateRange, DateRangeComparer.ByEnd)
            .Select(static experience => experience.Title.Value)
            .ToArray();
        var work = result.Get(configured.Sections.WorkKey);
        Assert.Equal(expected: expectedTitles, actual: work.Select(static experience => experience.Title.Value));
        Assert.Contains(work, static experience => experience.SubItems.IsEmpty);
    }

    [Fact]
    public async Task BuildSearch_DoesNotForceAWorkExperienceItemPerHeading()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("mmr.relevanceWeight", 0)
            .Set("mmr.saturationPenalty", 0)
            .ToJsonString();
        var configuration = await LoadAsync(json);
        var (tags, tagsDatabase) = TagsDatabaseFactory.Create();
        var database = ExperienceDatabaseFactory.Create(tags);
        var configured = configuration.BuildSearch(tagsDatabase);

        var result = configured.Search.Run(
            database.Experiences,
            NoOpProgressReporter.Instance);

        var work = result.Get(configured.Sections.WorkKey);
        var expectedHeadingCount = database.Experiences.Count(
            static experience => experience.Type == ExperienceType.Job);
        Assert.Equal(expected: expectedHeadingCount, actual: work.Length);
        Assert.All(work, static experience => Assert.Empty(experience.SubItems));
    }

    [Fact]
    public async Task LoadAsync_LegacyPageFlagDefaultsToOnePageAndMapsFalseToUnrestricted()
    {
        var omitted = (await ReadFixtureTreeAsync())
            .Remove("limitToOnePage")
            .ToJsonString();
        var disabled = (await ReadFixtureTreeAsync())
            .Set("limitToOnePage", false)
            .ToJsonString();

        var omittedConfiguration = await LoadAsync(omitted);
        var disabledConfiguration = await LoadAsync(disabled);
        var tags = TagsDatabaseFactory.Create().TagsDatabase;

        Assert.Equal(expected: CvPageCount.OnePage, actual: omittedConfiguration.PageCount);
        var omittedSearch = omittedConfiguration.BuildSearch(tags);
        Assert.Equal(expected: CvPageCount.OnePage, actual: omittedSearch.PageCount);
        Assert.Equal(expected: CvPageCount.Unrestricted, actual: disabledConfiguration.PageCount);
        var disabledSearch = disabledConfiguration.BuildSearch(tags);
        Assert.Equal(expected: CvPageCount.Unrestricted, actual: disabledSearch.PageCount);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(int.MaxValue)]
    public async Task LoadAsync_MapsAnyPositivePageCount(int pageCount)
    {
        var json = (await ReadFixtureTreeAsync())
            .Remove("limitToOnePage")
            .Set("pageCount", pageCount)
            .ToJsonString();

        var configuration = await LoadAsync(json);
        var search = configuration.BuildSearch(TagsDatabaseFactory.Create().TagsDatabase);

        Assert.Equal(expected: CvPageCount.Exact(pageCount), actual: configuration.PageCount);
        Assert.Equal(expected: CvPageCount.Exact(pageCount), actual: search.PageCount);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("null")]
    [InlineData("2.5")]
    [InlineData("\"2\"")]
    [InlineData("true")]
    [InlineData("2147483648")]
    public async Task LoadAsync_RejectsInvalidPageCount(string value)
    {
        var json = (await ReadFixtureTreeAsync())
            .Remove("limitToOnePage")
            .SetJson(path: "pageCount", json: value)
            .ToJsonString();

        var exception = await LoadInvalidAsync(json, buildSearch: false);

        Assert.Contains(expectedSubstring: "pageCount", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_RejectsPageCountTogetherWithLegacyFlag()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("pageCount", 2)
            .ToJsonString();

        var exception = await LoadInvalidAsync(json, buildSearch: false);

        Assert.Contains(expectedSubstring: "cannot both be supplied", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_RejectsMissingSkills()
    {
        var withoutSkills = (await ReadFixtureTreeAsync())
            .Remove("skills")
            .ToJsonString();

        var exception = await LoadInvalidAsync(withoutSkills, buildSearch: false);

        Assert.Contains(expectedSubstring: "skills", actualString: exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoadAsync_RejectsNonBooleanLimitToOnePage()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("limitToOnePage", "yes")
            .ToJsonString();

        var exception = await LoadInvalidAsync(json, buildSearch: false);

        Assert.Contains(expectedSubstring: "limitToOnePage", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mmr.relevanceWeight", "1.1", "mmr.relevanceWeight")]
    [InlineData("selection.education.itemBudget", "-1", "must be non-negative")]
    [InlineData("selection.education.minItemBudget", "-1", "minItemBudget")]
    [InlineData("selection.education.minItemBudget", "2", "must not exceed")]
    [InlineData("selection.education.recencyBoost", "-0.1", "recencyBoost")]
    [InlineData("selection.education.directMatchBoost", "-0.1", "directMatchBoost")]
    public async Task LoadAsync_RejectsInvalidSelectionValues(
        string path,
        string value,
        string expectedMessage)
    {
        var mutated = (await ReadFixtureTreeAsync())
            .SetJson(path: path, json: value)
            .ToJsonString();

        var exception = await LoadInvalidAsync(mutated, buildSearch: true);

        Assert.Contains(expectedSubstring: expectedMessage, actualString: exception.Message);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void SelectionOptionsConfiguration_RejectsNonFiniteRecencyBoost(float recencyBoost)
    {
        var options = new SelectionOptionsConfiguration
        {
            ScoreLowerBound = 0,
            RecencyBoost = recencyBoost,
        };
        var errors = new List<string>();

        options.CollectValidationErrors("selection.workExperience", errors);

        Assert.Contains(
            "'selection.workExperience.recencyBoost' must be finite and non-negative.",
            errors);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void SelectionOptionsConfiguration_RejectsNonFiniteDirectMatchBoost(
        float directMatchBoost)
    {
        var options = new SelectionOptionsConfiguration
        {
            ScoreLowerBound = 0,
            DirectMatchBoost = directMatchBoost,
        };
        var errors = new List<string>();

        options.CollectValidationErrors("selection.workExperience", errors);

        Assert.Contains(
            "'selection.workExperience.directMatchBoost' must be finite and non-negative.",
            errors);
    }

    [Fact]
    public async Task LoadAsync_MapsMinimumAndTotalSelectionBudgets()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("selection.education.minItemBudget", 1)
            .Set("selection.education.itemBudget", 2)
            .ToJsonString();

        var configuration = await LoadAsync(json);

        Assert.Equal(expected: 1, actual: configuration.Selection.Education.MinItemBudget);
        Assert.Equal(expected: 2, actual: configuration.Selection.Education.ItemBudget);
    }

    [Fact]
    public async Task LoadAsync_DefaultsMissingSelectionBudgetsToUnboundedRange()
    {
        var json = (await ReadFixtureTreeAsync())
            .Remove("selection.education.itemBudget")
            .ToJsonString();

        var configuration = await LoadAsync(json);
        var options = new SearchPredicateOptions();
        configuration.Selection.Education.Apply(options);

        Assert.Equal(expected: 0, actual: configuration.Selection.Education.MinItemBudget);
        Assert.Null(configuration.Selection.Education.ItemBudget);
        Assert.Equal(expected: 0, actual: options.MinItemBudget);
        Assert.Equal(expected: int.MaxValue, actual: options.ItemBudget);
    }

    [Fact]
    public async Task LoadAsync_AllowsEmptySelectionAndDefaultsEverySection()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set("selection", new JsonObject())
            .ToJsonString();

        var configuration = await LoadAsync(json);

        Assert.All(configuration.Selection.Options, options =>
        {
            Assert.Equal(expected: 0, actual: options.MinItemBudget);
            Assert.Null(options.ItemBudget);
            Assert.Equal(expected: 0, actual: options.ScoreLowerBound);
            Assert.Equal(expected: 0, actual: options.RecencyBoost);
            Assert.Equal(expected: 0f, actual: options.DirectMatchBoost);
        });

        _ = configuration.BuildSearch(TagsDatabaseFactory.Create().TagsDatabase);
    }

    [Fact]
    public async Task LoadAsync_AllowsPartialSectionConfiguration()
    {
        var json = (await ReadFixtureTreeAsync())
            .Set(
                "selection",
                new JsonObject
                {
                    ["workExperience"] = new JsonObject
                    {
                        ["recencyBoost"] = 0.25,
                    },
                })
            .ToJsonString();

        var configuration = await LoadAsync(json);

        Assert.Null(configuration.Selection.Education.ItemBudget);
        Assert.Equal(expected: 0.25f, actual: configuration.Selection.WorkExperience.RecencyBoost);
        Assert.Null(configuration.Selection.PersonalProjects.ItemBudget);
    }

    [Fact]
    public async Task LoadAsync_RejectsDuplicateSections()
    {
        var json = await ReadFixtureTreeAsync();
        var sectionOrder = json.Array("sectionOrder");
        var personalProjectsIndex = sectionOrder
            .Select(static (section, index) => (section, index))
            .Single(x => x.section?.GetValue<string>() == "PersonalProjects")
            .index;
        sectionOrder[personalProjectsIndex] = "WorkExperience";

        var exception = await LoadInvalidAsync(json.ToJsonString(), buildSearch: false);

        Assert.Contains(expectedSubstring: "occurs more than once", actualString: exception.Message);
    }

    [Fact]
    public async Task LoadAsync_ReportsAllShapeErrorsTogether()
    {
        var invalidJson = await ReadFixtureTreeAsync();
        invalidJson.Array("requiredTags")[0]!.AsObject()["weight"] = 0;
        invalidJson.Array("skills")[0] = " ";
        invalidJson.Array("technologies")[0] = " ";
        invalidJson
            .Set("mmr.relevanceWeight", 1.1)
            .Set("mmr.saturationQuota", 0)
            .Set("mmr.saturationPenalty", -1)
            .Set("selection.education.itemBudget", -1)
            .Set("selection.education.scoreLowerBound", -1)
            .Set("selection.workExperience.itemBudget", -1)
            .Set("selection.workExperience.scoreLowerBound", -1)
            .Set("selection.personalProjects.itemBudget", -1)
            .Set("selection.personalProjects.scoreLowerBound", -1);
        var sectionOrder = invalidJson.Array("sectionOrder");
        var personalProjectsIndex = sectionOrder
            .Select(static (section, index) => (section, index))
            .Single(x => x.section?.GetValue<string>() == "PersonalProjects")
            .index;
        sectionOrder[personalProjectsIndex] = "WorkExperience";

        var exception = await LoadInvalidAsync(
            invalidJson.ToJsonString(),
            buildSearch: false);

        Assert.Equal(expected: 13, actual: exception.Errors.Length);
        Assert.Contains(exception.Errors, error => error.Contains("required tag", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(exception.Errors, error => error.Contains("skills", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(exception.Errors, error => error.Contains("technologies", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(exception.Errors, error => error.Contains("mmr.relevanceWeight", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, error => error.Contains("selection.workExperience.itemBudget", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, error => error.Contains("occurs more than once", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadAsync_RejectsUnknownAndDuplicateTags()
    {
        var duplicateTag = await ReadFixtureTreeAsync();
        duplicateTag.Array("requiredTags")
            .Add(new JsonObject
        {
            ["name"] = ".net",
            ["weight"] = 1,
        });
        var duplicateException = await LoadInvalidAsync(
            duplicateTag.ToJsonString(),
            buildSearch: false);
        Assert.Contains(expectedSubstring: "more than once", actualString: duplicateException.Message);

        var unknownTag = await ReadFixtureTreeAsync();
        unknownTag.Array("requiredTags")[0]!.AsObject()["name"] =
            "No Such Tag";
        var unknownException = await LoadInvalidAsync(
            unknownTag.ToJsonString(),
            buildSearch: true);
        Assert.Contains(expectedSubstring: "was not found", actualString: unknownException.Message);
    }

    [Fact]
    public async Task LoadAsync_RejectsUnknownOrMissingJsonMembers()
    {
        var unknownPropertyException = await LoadInvalidAsync(
            """
            {
              "requiredTags": [{ "name": ".NET", "weight": 1 }],
              "skills": ["Backend Development"],
              "technologies": [".NET"],
              "mmr": { "relevanceWeight": 0.72, "saturationQuota": 2, "saturationPenalty": 0.18 },
              "selection": {
                "education": { "itemBudget": 1, "scoreLowerBound": 0 },
                "workExperience": { "itemBudget": 1, "scoreLowerBound": 0 },
                "personalProjects": { "itemBudget": 1, "scoreLowerBound": 0 }
              },
              "sectionOrder": ["WorkExperience"],
              "unexpected": true
            }
            """,
            buildSearch: false);
        Assert.Contains(expectedSubstring: "could not be mapped", actualString: unknownPropertyException.Message, StringComparison.OrdinalIgnoreCase);

        var missingMemberException = await LoadInvalidAsync("{}", buildSearch: false);
        Assert.Contains(expectedSubstring: "required properties", actualString: missingMemberException.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Parse_MapsValidConfigurationAndAllowsCommentsAndTrailingCommas()
    {
        var json = await ReadFixtureAsync();
        var openBraceEnd = json.IndexOf('{') + 1;
        json = json.Insert(openBraceEnd, "\n  // In-memory editor config");
        var closeBraceIndex = json.LastIndexOf('}');
        json = json.Insert(closeBraceIndex, ",");

        var parsed = CvSelectionConfigurationLoader.Parse(json);
        var loaded = await CvSelectionConfigurationLoader.LoadAsync(
            FixturePath,
            CancellationToken.None);

        Assert.Equal(expected: loaded.PageCount, actual: parsed.PageCount);
        Assert.Equal(expected: loaded.Skills.ToArray(), actual: parsed.Skills.ToArray());
        Assert.Equal(expected: loaded.Technologies.ToArray(), actual: parsed.Technologies.ToArray());
        Assert.Equal(expected: loaded.SectionOrder.ToArray(), actual: parsed.SectionOrder.ToArray());
        Assert.Equal(expected: loaded.Mmr, actual: parsed.Mmr);
        Assert.Equal(
            expected: loaded.Selection.Education.ItemBudget,
            actual: parsed.Selection.Education.ItemBudget);
    }

    [Fact]
    public void Parse_ThrowsCvConfigurationException_OnMalformedJsonUsingSourceName()
    {
        var defaultSourceException = Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse("{ invalid"));
        var customSourceException = Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse(
                json: "{ invalid",
                sourceName: "editor-buffer.json"));

        Assert.Contains(
            expectedSubstring: "'config.json'",
            actualString: defaultSourceException.Message,
            StringComparison.Ordinal);
        Assert.Equal(expected: "config.json", actual: defaultSourceException.SourceName);
        Assert.IsType<JsonException>(defaultSourceException.InnerException);

        Assert.Contains(
            expectedSubstring: "'editor-buffer.json'",
            actualString: customSourceException.Message,
            StringComparison.Ordinal);
        Assert.Equal(expected: "editor-buffer.json", actual: customSourceException.SourceName);
        Assert.IsType<JsonException>(customSourceException.InnerException);
    }

    [Fact]
    public void Parse_ThrowsCvConfigurationException_OnNullJsonLiteralOrEmptyInput()
    {
        var nullLiteralException = Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse("null"));
        var emptyInputException = Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse(string.Empty));

        Assert.Equal(
            expected: "The configuration file must contain a JSON object.",
            actual: nullLiteralException.Message);
        Assert.Contains(
            expectedSubstring: "'config.json'",
            actualString: emptyInputException.Message,
            StringComparison.Ordinal);
        Assert.IsType<JsonException>(emptyInputException.InnerException);
    }

    [Fact]
    public async Task Parse_ThrowsCvConfigurationException_OnDomainValidationErrors()
    {
        var invalidTree = await ReadFixtureTreeAsync();
        invalidTree.Array("skills")[0] = " ";
        var invalidJson = invalidTree
            .Set("mmr.relevanceWeight", 1.5)
            .ToJsonString();

        var exception = Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse(invalidJson));

        Assert.Equal(expected: 2, actual: exception.Errors.Length);
        Assert.Contains(
            exception.Errors,
            error => error.Contains("skills", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(
            exception.Errors,
            error => error.Contains("mmr.relevanceWeight", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Parse_ThrowsCvConfigurationException_OnMissingRequiredJsonMembers()
    {
        var missingSkillsJson = (await ReadFixtureTreeAsync())
            .Remove("skills")
            .ToJsonString();

        var exception = Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse(missingSkillsJson));

        Assert.Equal(expected: "config.json", actual: exception.SourceName);
        Assert.IsType<JsonException>(exception.InnerException);
        Assert.Contains(
            expectedSubstring: "skills",
            actualString: exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_ThrowsArgumentNullException_WhenJsonIsNull()
    {
        Assert.Throws<ArgumentNullException>(
            () => CvSelectionConfigurationLoader.Parse(null!));
    }

    [Fact]
    public async Task CreateSerializerOptions_ReturnsIndependentCopyMatchingLoaderOptions()
    {
        var options = CvSelectionConfigurationLoader.CreateSerializerOptions();

        Assert.True(options.AllowTrailingCommas);
        Assert.Equal(expected: JsonCommentHandling.Skip, actual: options.ReadCommentHandling);
        Assert.Equal(expected: JsonNamingPolicy.CamelCase, actual: options.PropertyNamingPolicy);
        Assert.False(options.PropertyNameCaseInsensitive);
        Assert.Equal(
            expected: System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            actual: options.UnmappedMemberHandling);
        Assert.Contains(
            options.Converters,
            static converter => converter is System.Text.Json.Serialization.JsonStringEnumConverter<Section>);

        options.PropertyNameCaseInsensitive = true;
        options.UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip;
        options.Converters.Clear();

        var freshOptions = CvSelectionConfigurationLoader.CreateSerializerOptions();
        Assert.False(freshOptions.PropertyNameCaseInsensitive);
        Assert.Equal(
            expected: System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            actual: freshOptions.UnmappedMemberHandling);
        Assert.Contains(
            freshOptions.Converters,
            static converter => converter is System.Text.Json.Serialization.JsonStringEnumConverter<Section>);

        var fixtureWithUnknownMember = (await ReadFixtureTreeAsync())
            .Set("unexpected", true)
            .ToJsonString();
        Assert.Throws<CvConfigurationException>(
            () => CvSelectionConfigurationLoader.Parse(fixtureWithUnknownMember));
    }

    private static async Task<CvConfigurationException> LoadInvalidAsync(string json, bool buildSearch)
    {
        var tempDirectory = Path.GetTempPath();
        var fileName = $"FindJobHelper-config-{Guid.NewGuid():N}.json";
        var path = Path.Combine(tempDirectory, fileName);
        try
        {
            await File.WriteAllTextAsync(path: path, contents: json);
            var exception = await Assert.ThrowsAsync<CvConfigurationException>(async () =>
            {
                var configuration = await CvSelectionConfigurationLoader.LoadAsync(
                    path,
                    CancellationToken.None);
                if (buildSearch)
                {
                    configuration.BuildSearch(TagsDatabaseFactory.Create().TagsDatabase);
                }
            });
            return exception;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<CvSelectionConfiguration> LoadAsync(string json)
    {
        var tempDirectory = Path.GetTempPath();
        var fileName = $"FindJobHelper-config-{Guid.NewGuid():N}.json";
        var path = Path.Combine(tempDirectory, fileName);
        try
        {
            await File.WriteAllTextAsync(path: path, contents: json);
            return await CvSelectionConfigurationLoader.LoadAsync(path, CancellationToken.None);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task<string> ReadFixtureAsync() => File.ReadAllTextAsync(FixturePath);

    private static async Task<TestJsonTree> ReadFixtureTreeAsync() =>
        TestJsonTree.Parse(await ReadFixtureAsync());

    private static async Task<string> WithSectionOrderAsync(string sectionOrder)
    {
        return (await ReadFixtureTreeAsync())
            .Remove("limitToOnePage")
            .Remove("pageCount")
            .SetJson(path: "sectionOrder", json: sectionOrder)
            .ToJsonString();
    }

    private static string FixturePath
    {
        get
        {
            return Path.Combine(
                AppContext.BaseDirectory,
                "data",
                "cli-e2e-config.json");
        }
    }
}
