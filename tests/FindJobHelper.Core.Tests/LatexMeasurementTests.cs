using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CliWrap;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;
using Microsoft.Data.Sqlite;

namespace FindJobHelper.Core.Tests;

public sealed class LatexMeasurementTests
{
    [Fact]
    public void SnapshotExposesOnlyTheCurrentMeasurementContract()
    {
        Assert.Single(typeof(CvMeasurementSnapshot).GetConstructors());
    }

    [Fact]
    public void Enumeration_AssignsDeterministicPositionBasedIds()
    {
        var database = CreateDatabase(
            CreateRichText(new PlainText
            {
                Text = "one"
            }),
            CreateRichText(new PlainText
            {
                Text = "two"
            }));

        var list = Assert.Single(database.EnumerateExperienceLists());
        var expectedListId = new ExperienceListId(0);
        Assert.Equal(expected: expectedListId, actual: list.Id);

        var items = database.EnumerateExperienceItems().ToArray();
        var firstExpectedId = new ExperienceItemId(expectedListId, 0);
        var secondExpectedId = new ExperienceItemId(expectedListId, 1);
        Assert.Equal(expected: firstExpectedId, actual: items[0].Id);
        Assert.Equal(expected: secondExpectedId, actual: items[1].Id);
        Assert.Equal(expected: items.Select(static item => item.Value), actual: database.Experiences[0].Items);
    }

    [Fact]
    public void ItemIds_WithEqualLocalPositionsInDifferentLists_AreDistinct()
    {
        var first = CreateList(CreateRichText(new PlainText
        {
            Text = "same"
        }));
        var second = CreateList(CreateRichText(new PlainText
        {
            Text = "same"
        }));
        var database = new ExperienceDatabase
        {
            AllPlaces = [],
            Experiences = [first, second]
        };

        var ids = database.EnumerateExperienceItems()
            .Select(static item => item.Id)
            .ToArray();

        Assert.NotEqual(expected: ids[0], actual: ids[1]);
        Assert.Equal(expected: 0, actual: ids[0].Position);
        Assert.Equal(expected: 0, actual: ids[1].Position);
    }

    [Fact]
    public void SnapshotCheckedAccessors_ReportTheMissingTypedId()
    {
        var snapshot = new CvMeasurementSnapshot(
            experienceItems: new Dictionary<ExperienceItemId, LatexHeight>(),
            experienceHeadings: new Dictionary<ExperienceListId, LatexHeight>(),
            experienceChrome: new Dictionary<ExperienceListId, LatexHeight>(),
            currentPageCompleteSections: new Dictionary<Section, LatexHeight>(),
            currentPageSectionChrome: new Dictionary<Section, LatexHeight>(),
            freshPageSectionChrome: new Dictionary<Section, LatexHeight>(),
            documentHeader: LatexHeight.Zero,
            documentFooter: LatexHeight.Zero,
            usablePageHeight: LatexHeight.Zero);
        var missing = new ExperienceItemId(new ExperienceListId(3), 4);

        var exception = Assert.Throws<MissingMeasurementSnapshotEntryException>(() => snapshot.GetExperienceItemHeight(missing));

        Assert.Contains(expectedSubstring: missing.ToString(), actualString: exception.Message);
    }

    [Fact]
    public void SnapshotKeepsDocumentPartsSeparateAndDerivesFreshSectionHeight()
    {
        var headerHeight = new LatexHeight(5);
        var footerHeight = new LatexHeight(6);
        var usableHeight = new LatexHeight(100);
        var snapshot = new CvMeasurementSnapshot(
            experienceItems: new Dictionary<ExperienceItemId, LatexHeight>(),
            experienceHeadings: new Dictionary<ExperienceListId, LatexHeight>(),
            experienceChrome: new Dictionary<ExperienceListId, LatexHeight>(),
            currentPageCompleteSections:
                new Dictionary<Section, LatexHeight>
                {
                    [Section.WorkExperience] = new(40)
                },
            currentPageSectionChrome:
                new Dictionary<Section, LatexHeight>
                {
                    [Section.WorkExperience] = new(10)
                },
            freshPageSectionChrome:
                new Dictionary<Section, LatexHeight>
                {
                    [Section.WorkExperience] = new(15)
                },
            documentHeader: headerHeight,
            documentFooter: footerHeight,
            usablePageHeight: usableHeight);

        Assert.Equal(expected: 5, actual: snapshot.DocumentHeader.ScaledPoints);
        Assert.Equal(expected: 6, actual: snapshot.DocumentFooter.ScaledPoints);
        var freshCompleteHeight = snapshot.GetFreshPageCompleteSectionHeight(Section.WorkExperience);
        Assert.Equal(expected: 45, actual: freshCompleteHeight.ScaledPoints);
        var currentSectionHeight = new LatexHeight(40);
        var derivedFreshHeight = snapshot.DeriveFreshPageSectionHeight(Section.WorkExperience, currentSectionHeight);
        Assert.Equal(expected: 45, actual: derivedFreshHeight.ScaledPoints);
    }

    [Fact]
    public void RichTextHash_IsCanonicalAndStructureSensitive()
    {
        var equivalentA = CreateRichText(
            new PlainText
            {
                Text = "text"
            },
            new StyledText
            {
                Text = "styled",
                Style = StyleFlags.Bold
            },
            new Href
            {
                Url = new Uri("https://example.test/a"),
                Text = new PlainText
                {
                    Text = "link"
                }
            });
        var equivalentB = CreateRichText(
            new PlainText
            {
                Text = "text"
            },
            new StyledText
            {
                Text = "styled",
                Style = StyleFlags.Bold
            },
            new Href
            {
                Url = new Uri("https://example.test/a"),
                Text = new PlainText
                {
                    Text = "link"
                }
            });
        var changedStyle = CreateRichText(
            new PlainText
            {
                Text = "text"
            },
            new StyledText
            {
                Text = "styled",
                Style = StyleFlags.Italic
            },
            new Href
            {
                Url = new Uri("https://example.test/a"),
                Text = new PlainText
                {
                    Text = "link"
                }
            });
        var changedStructure = CreateRichText(
            new RichText
            {
                Items = [new PlainText
            {
            Text = "text"
            }]
            },
            new StyledText
            {
                Text = "styled",
                Style = StyleFlags.Bold
            },
            new Href
            {
                Url = new Uri("https://example.test/a"),
                Text = new PlainText
                {
                    Text = "link"
                }
            });

        var equivalentAHash = RichTextCanonicalHasher.ComputeHash(equivalentA);
        var equivalentBHash = RichTextCanonicalHasher.ComputeHash(equivalentB);
        var changedStyleHash = RichTextCanonicalHasher.ComputeHash(changedStyle);
        var changedStructureHash = RichTextCanonicalHasher.ComputeHash(changedStructure);
        Assert.Equal(expected: equivalentAHash, actual: equivalentBHash);
        Assert.NotEqual(expected: equivalentAHash, actual: changedStyleHash);
        Assert.NotEqual(expected: equivalentAHash, actual: changedStructureHash);
    }

    [Fact]
    public void Protocol_MapsShuffledRowsByCorrelationAndRejectsBadMetadata()
    {
        var requests = CreateProtocolRequests();
        var lines = requests.Reverse()
            .Select((request, index) => ResultLine(request, 100 + index))
            .ToArray();

        var result = LatexMeasurementResultParser.ParseAndValidate(lines, requests);

        var firstCorrelationId = new MeasurementCorrelationId(1);
        var secondCorrelationId = new MeasurementCorrelationId(2);
        Assert.Equal(expected: 101, actual: result[firstCorrelationId].ScaledPoints);
        Assert.Equal(expected: 100, actual: result[secondCorrelationId].ScaledPoints);
        Assert.Throws<CvMeasurementException>(() =>
            LatexMeasurementResultParser.ParseAndValidate([lines[0], lines[0]], requests));
        Assert.Throws<CvMeasurementException>(() =>
            LatexMeasurementResultParser.ParseAndValidate(
                [lines[0].Replace("corr=M00000002", "corr=M00000009"), lines[1]],
                requests));
        Assert.Throws<CvMeasurementException>(() =>
            LatexMeasurementResultParser.ParseAndValidate(
                [lines[0].Replace("corr=M00000002", "corr=B00000002"), lines[1]],
                requests));
        Assert.Throws<CvMeasurementException>(() =>
            LatexMeasurementResultParser.ParseAndValidate(
                [lines[0].Replace("kind=SectionChrome", "kind=DocumentChrome"), lines[1]],
                requests));
    }

    [Fact]
    public void MeasurementDocument_UsesOnlySharedTemplateMeasurementPrimitives()
    {
        var requests = CreateProtocolRequests();

        var source = LatexMeasurementDocument.Generate(
            templatePath: "C:/template.tex", resultFileName: "results.txt", requests, LatexFontOptions.Default);

        Assert.Contains(expectedSubstring: @"\input{C:/template.tex}", actualString: source);
        Assert.Contains(expectedSubstring: @"\cvsetmeasurementbox{", actualString: source);
        Assert.Contains(expectedSubstring: @"\cvsetmeasurementsectionbox{", actualString: source);
        Assert.DoesNotContain(expectedSubstring: @"\begin{flowblock}", actualString: source);
        Assert.DoesNotContain(expectedSubstring: @"\pagegoal", actualString: source);
        Assert.DoesNotContain(expectedSubstring: @"\newpage", actualString: source);
        Assert.DoesNotContain(expectedSubstring: @"\usebox", actualString: source);
        Assert.Contains(
            expectedSubstring: "FJH_PROGRESS_COMPLETED:M00000001",
            actualString: source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            expectedSubstring: "FJH_MEASUREMENT_COMPLETED:",
            actualString: source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "enumitem", actualString: source);
        Assert.DoesNotContain(expectedSubstring: "geometry", actualString: source);
        Assert.Contains(expectedSubstring: @"\setmainfont{Liberation Serif}", actualString: source);
        Assert.Contains(expectedSubstring: @"\setsansfont{Liberation Sans}", actualString: source);
        Assert.Contains(expectedSubstring: @"\setmonofont[Scale=0.92]{Liberation Mono}", actualString: source);
    }

    [Fact]
    public void DocumentHeaderMeasurementFlushesPageGlueWithoutFixedSizeCorrection()
    {
        var request = RawRequest(
            1,
            LatexMeasurementKind.DocumentHeader,
            "header",
            LatexMeasurementMode.DocumentHeader);

        var source = LatexMeasurementDocument.Generate(
            templatePath: "C:/template.tex",
            resultFileName: "results.txt",
            [request],
            LatexFontOptions.Default);

        Assert.Contains(expectedSubstring: @"\nointerlineskip\vbox{}", actualString: source, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: @"\cvmeasurementsentinelsection", actualString: source, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "2.5pt", actualString: source, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionSectionUsesLabelledAtomicCurrentAndFreshWrappers()
    {
        var sectionChrome = CvLatexFragmentRenderer.RenderSectionChrome(Section.WorkExperience);
        var sectionFragment = CvLatexFragmentRenderer.RenderProductionSection(
            Section.WorkExperience,
            sectionChrome);
        var rendered = CvLatexFragmentRenderer.Materialize(sectionFragment);
        var template = File.ReadAllText(ProductionTemplatePath);

        Assert.Contains(expectedSubstring: @"\begin{flowblock}{ WorkExperience }", actualString: rendered, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\newcommand{\cvflowblockcurrentcontent}", actualString: template, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\newcommand{\cvflowblockfreshcontent}", actualString: template, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\cvsetflowcontentbox{\flowcurrentbox}{\cvflowblockcurrentcontent{\BODY}}", actualString: template, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\cvsetflowcontentbox{\flowfreshbox}{\cvflowblockfreshcontent{\BODY}}", actualString: template, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\nointerlineskip\box\flowcurrentbox", actualString: template, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\nointerlineskip\box\flowfreshbox", actualString: template, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "+1pt", actualString: template, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: CvLatexErrors.SectionPageOverflowMarker, actualString: template, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "Large blocks become breakable", actualString: template, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentHeader_IncludesFirstSectionSpacing()
    {
        var headerFragment = CvLatexFragmentRenderer.RenderDocumentHeader(CreateEmptyModel());
        var header = CvLatexFragmentRenderer.Materialize(headerFragment);

        Assert.Contains(expectedSubstring: @"\vspace{\cvsectionspacing}", actualString: header);
    }

    [Fact]
    public void Renderer_ConvertsRichTextAtLatexBoundaryAndOmitsNullText()
    {
        var @event = new Event
        {
            Title = "Title",
            Place = Place.Personal,
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Text = new StyledText
            {
                Text = "description_&",
                Style = StyleFlags.Italic,
            },
            SubItems =
            [
                CreateSubEvent(new PlainText
                {
                Text = "bullet_&"
                }),
            ],
        };

        var renderedEvent = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderEvent(@event));
        var renderedNullEvent = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderEvent(@event with
            {
                Text = null,
                SubItems = [],
            }));

        Assert.Contains(expectedSubstring: @"\cveventitem{bullet\_\&}", actualString: renderedEvent, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\textit{description\_\&}", actualString: renderedEvent, StringComparison.Ordinal);
        Assert.EndsWith(expectedEndString: "{}{}{}", actualString: renderedNullEvent, StringComparison.Ordinal);

        var model = CreateEmptyModel();
        model.Summary = new PlainText
        {
            Text = "summary_&"
        };
        var renderedHeader = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderDocumentHeader(model));
        model.Summary = null;
        var renderedHeaderWithoutSummary = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderDocumentHeader(model));

        Assert.Contains(expectedSubstring: @"\cvsection{Summary}", actualString: renderedHeader, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"summary\_\&", actualString: renderedHeader, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: @"\cvsection{Summary}", actualString: renderedHeaderWithoutSummary, StringComparison.Ordinal);

        var list = new ExperienceList
        {
            Title = "List",
            Place = Place.Personal,
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Type = ExperienceType.Project,
            Description = new PlainText
            {
                Text = "list_&"
            },
            Items =
            [
                new ExperienceListItem
                {
                    Text = new StyledText
                    {
                        Text = "item_&",
                        Style = StyleFlags.Bold,
                    },
                },
            ],
        };
        var renderedChrome = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderExperienceChrome(list));
        var itemFragment = CvLatexFragmentRenderer.RenderExperienceItem(list.Items[0]);
        var renderedItem = CvLatexFragmentRenderer.Materialize(itemFragment);

        Assert.Contains(expectedSubstring: @"list\_\&", actualString: renderedChrome, StringComparison.Ordinal);
        Assert.Equal(expected: @"\textbf{item\_\&}", actual: renderedItem);
    }

    [Fact]
    public void Renderer_EscapesAllFormatNeutralStructuralData()
    {
        var model = CreateEmptyModel();
        model.Name = new(First: "First#", Last: "Last%");
        model.Profession = new("R&D_{Lead}");
        model.CategorizedInfos =
        [
            new(new Category("Label#"), @"value\%"),
            new(new Category("URL&", IsUrl: true), "https://example.test/a_b?x=1&y=2"),
        ];
        model.CategorizedInfoLists =
        [
            new(new Category("Skills_"), ["C#", "R&D"]),
        ];
        model.Website = "https://site.test/a_b";
        model.GitHub = @"https://github.test/a\b";

        var header = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderDocumentHeader(model));
        var footer = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderDocumentFooter(model));

        Assert.Contains(expectedSubstring: @"Last\% First\#", actualString: header, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"R\&D\_\{Lead\}", actualString: header, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\textbf{Label\#:} value\textbackslash{}\%", actualString: header, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\textbf{URL\&:} \url{https://example.test/a\_b?x=1\&y=2}", actualString: header, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\textbf{Skills\_:} C\#, R\&D", actualString: header, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\url{ https://site.test/a\_b }", actualString: footer, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\url{ https://github.test/a\textbackslash{}b }", actualString: footer, StringComparison.Ordinal);

        var language = new Language(Name: "Lang#", ShortName: "L%");
        var proficiencyLevel = new LanguageProficiencyLevel("C&");
        var languageInfo = new LanguageProficiencyInfo(
            language,
            proficiencyLevel,
            [new("read_write")]);
        var languagesFragment = CvLatexFragmentRenderer.RenderLanguagesSectionInner([languageInfo]);
        var languages = CvLatexFragmentRenderer.Materialize(languagesFragment);
        Assert.Contains(expectedSubstring: @"Lang\# & C\& & read\_write", actualString: languages, StringComparison.Ordinal);

        var @event = new Event
        {
            Title = "Title#%&_{",
            Place = new("Place\\{}"),
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Text = new PlainText
            {
                Text = "summary#%&_\\"
            },
            SubItems = [CreateSubEvent(new PlainText
            {
            Text = "bullet#%&_\\"
            })],
            Urls = ["https://event.test/a_b?x=1&y=2"],
        };
        var renderedEvent = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderEvent(@event));

        Assert.Contains(expectedSubstring: @"Title\#\%\&\_\{", actualString: renderedEvent, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"Place\textbackslash{}\{\}", actualString: renderedEvent, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\url{https://event.test/a\_b?x=1\&y=2}", actualString: renderedEvent, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"summary\#\%\&\_\textbackslash{}", actualString: renderedEvent, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"bullet\#\%\&\_\textbackslash{}", actualString: renderedEvent, StringComparison.Ordinal);

        var experience = new ExperienceList
        {
            Title = "Experience&Title",
            Place = new("Experience_Place"),
            DateRange = CompletedRange(startYear: 2024, endYear: 2025),
            Type = ExperienceType.Project,
            Description = new PlainText
            {
                Text = "description{rich}"
            },
            Urls = ["https://experience.test/a#b"],
            Items = [],
        };
        var renderedExperience = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderExperienceChrome(experience));

        Assert.Contains(expectedSubstring: @"Experience\&Title", actualString: renderedExperience, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"Experience\_Place", actualString: renderedExperience, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"\url{https://experience.test/a\#b}", actualString: renderedExperience, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: @"description\{rich\}", actualString: renderedExperience, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Service_DeduplicatesDuplicateItemsAndWarmCacheSkipsRunner()
    {
        using var fixture = new CacheFixture();
        var sameA = CreateRichText(new PlainText
        {
            Text = "duplicate"
        });
        var sameB = CreateRichText(new PlainText
        {
            Text = "duplicate"
        });
        var database = CreateDatabase(sameA, sameB);
        var model = CreateEmptyModel();
        var runner = new RecordingRunner();
        var service = new LatexMeasurementService(fixture.CachePath, runner, ruleVersion: 17);
        var coldProgress = new ProgressTestReporter();
        var warmProgress = new ProgressTestReporter();

        var cold = await service.MeasureAsync(
            database,
            model,
            fixture.TemplatePath,
            coldProgress,
            CancellationToken.None);
        var warm = await service.MeasureAsync(
            database,
            model,
            fixture.TemplatePath,
            warmProgress,
            CancellationToken.None);

        Assert.Equal(expected: 1, actual: runner.CallCount);
        Assert.Single(runner.Batches[0].Where(static request => request.CacheKey.Kind == LatexMeasurementKind.ExperienceItem));
        Assert.Single(runner.Batches[0].Where(static request => request.CacheKey.Kind == LatexMeasurementKind.ExperienceHeading));
        Assert.DoesNotContain(
            runner.Batches[0],
            static request => request.CacheKey.Kind == LatexMeasurementKind.DocumentFooter);
        Assert.Equal(expected: 2, actual: cold.ExperienceItems.Count);
        Assert.Single(cold.ExperienceHeadings);
        Assert.Equal(expected: LatexHeight.Zero, actual: cold.DocumentFooter);
        var listId = new ExperienceListId(0);
        var firstItemId = new ExperienceItemId(listId, 0);
        var secondItemId = new ExperienceItemId(listId, 1);
        var firstMeasuredHeight = cold.GetExperienceItemHeight(firstItemId);
        var secondMeasuredHeight = cold.GetExperienceItemHeight(secondItemId);
        Assert.Equal(expected: firstMeasuredHeight, actual: secondMeasuredHeight);
        Assert.Equal(expected: cold.DocumentHeader, actual: warm.DocumentHeader);
        Assert.Equal(expected: cold.DocumentFooter, actual: warm.DocumentFooter);
        Assert.Equal(expected: cold.ExperienceItems, actual: warm.ExperienceItems);
        var expectedWorkUnits = service.GetWorkUnitCount(database, model);
        Assert.Equal(
            expected: new ProgressReport(
                CompletedWorkUnits: expectedWorkUnits,
                TotalWorkUnits: expectedWorkUnits,
                "Computing heights"),
            actual: coldProgress.Last);
        Assert.Equal(
            expected: coldProgress.Last.CompletedWorkUnits,
            actual: warmProgress.Last.CompletedWorkUnits);
        Assert.Equal(
            expected: expectedWorkUnits - 1,
            actual: warmProgress.Reports.Count(static report =>
                report.Detail == "Computing heights — cached measurement"));
        Assert.Equal(expected: cold.ExperienceHeadings, actual: warm.ExperienceHeadings);
        Assert.Equal(expected: cold.ExperienceChrome, actual: warm.ExperienceChrome);
        Assert.Equal(expected: cold.CurrentPageCompleteSections, actual: warm.CurrentPageCompleteSections);
        Assert.Equal(expected: cold.DocumentHeader, actual: warm.DocumentHeader);
        Assert.Equal(expected: cold.DocumentFooter, actual: warm.DocumentFooter);
        Assert.Equal(expected: cold.CurrentPageSectionChrome, actual: warm.CurrentPageSectionChrome);
        Assert.Equal(expected: cold.FreshPageSectionChrome, actual: warm.FreshPageSectionChrome);
    }

    [Fact]
    public async Task CacheScopesMeasurementsByEffectiveFontConfigurationAndReusesEarlierContext()
    {
        using var fixture = new CacheFixture();
        var database = CreateDatabase(CreateRichText(new PlainText
        {
            Text = "font-sensitive"
        }));
        var model = CreateEmptyModel();
        var runner = new RecordingRunner();
        var service = new LatexMeasurementService(fixture.CachePath, runner, ruleVersion: 23);
        var original = LatexFontOptions.Default;
        var changedMain = WithFont(original, LatexFontRole.Main, "Noto Serif");
        var changedSans = WithFont(original, LatexFontRole.Sans, "Noto Sans");
        var changedMono = WithFont(original, LatexFontRole.Mono, "Noto Sans Mono");
        var changedMainScale = WithScale(original, LatexFontRole.Main, 1.1);
        var changedSansScale = WithScale(original, LatexFontRole.Sans, 1.2);
        var changedMonoScale = WithScale(original, LatexFontRole.Mono, 0.8);

        var fontConfigurations = new[]
        {
            original,
            original,
            changedMain,
            changedSans,
            changedMono,
            changedMainScale,
            changedSansScale,
            changedMonoScale,
            original,
        };
        foreach (var fonts in fontConfigurations)
        {
            var result = await service.MeasureAsync(
                database,
                model,
                fixture.TemplatePath,
                NoOpProgressReporter.Instance,
                fonts,
                LatexExecutionOptions.Empty,
                CancellationToken.None);
            Assert.IsType<CvMeasurementSnapshot>(result);
        }

        Assert.Equal(expected: 7, actual: runner.CallCount);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = fixture.CachePath,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT run.run_id, run.rule_version, run.main_font, run.sans_font, run.mono_font,
                   run.main_scale, run.sans_scale, run.mono_scale, COUNT(height.run_id)
            FROM latex_measurement_run AS run
            INNER JOIN latex_height_measurement AS height ON height.run_id = run.run_id
            GROUP BY run.run_id
            ORDER BY run.run_id;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        var contexts = new List<FontCacheContext>();
        while (await reader.ReadAsync())
        {
            var id = reader.GetInt64(0);
            var rule = reader.GetInt32(1);
            var main = reader.GetString(2);
            var sans = reader.GetString(3);
            var mono = reader.GetString(4);
            var mainScale = reader.GetString(5);
            var sansScale = reader.GetString(6);
            var monoScale = reader.GetString(7);
            var heights = reader.GetInt64(8);
            contexts.Add(new(
                Id: id,
                Rule: rule,
                Main: main,
                Sans: sans,
                Mono: mono,
                MainScale: mainScale,
                SansScale: sansScale,
                MonoScale: monoScale,
                Heights: heights));
        }

        Assert.Equal(expected: 7, actual: contexts.Count);
        Assert.All(contexts, context =>
        {
            Assert.Equal(expected: 23, actual: context.Rule);
            Assert.True(context.Heights > 0);
        });
        Assert.Contains(contexts, context =>
        {
            if (context.Main != "Liberation Serif")
            {
                return false;
            }

            if (context.Sans != "Liberation Sans")
            {
                return false;
            }

            if (context.Mono != "Liberation Mono")
            {
                return false;
            }

            if (context.MainScale != string.Empty)
            {
                return false;
            }

            if (context.SansScale != string.Empty)
            {
                return false;
            }

            if (context.MonoScale != "0.92")
            {
                return false;
            }

            return true;
        });
        Assert.Contains(contexts, context => context.Main == "Noto Serif");
        Assert.Contains(contexts, context => context.Sans == "Noto Sans");
        Assert.Contains(contexts, context => context.Mono == "Noto Sans Mono");
        Assert.Contains(contexts, context => context.MainScale == "1.1");
        Assert.Contains(contexts, context => context.SansScale == "1.2");
        Assert.Contains(contexts, context => context.MonoScale == "0.8");

    }

    private static LatexFontOptions WithFont(
        LatexFontOptions original,
        LatexFontRole role,
        string familyName)
    {
        var replacement = new LatexFontFamilyName(familyName);
        var main = original.Families.Main;
        var sans = original.Families.Sans;
        var monospace = original.Families.Monospace;
        switch (role)
        {
            case LatexFontRole.Main:
                main = replacement;
                break;
            case LatexFontRole.Sans:
                sans = replacement;
                break;
            case LatexFontRole.Mono:
                monospace = replacement;
                break;
        }

        var families = new LatexFontRoleArray<LatexFontFamilyName>(
            main: main,
            sans: sans,
            monospace: monospace);
        return new(
            families: families,
            scales: original.Scales);
    }

    private static LatexFontOptions WithScale(
        LatexFontOptions original,
        LatexFontRole role,
        double value)
    {
        var replacement = new LatexFontScale(value);
        var main = original.Scales.Main;
        var sans = original.Scales.Sans;
        var monospace = original.Scales.Monospace;
        switch (role)
        {
            case LatexFontRole.Main:
                main = replacement;
                break;
            case LatexFontRole.Sans:
                sans = replacement;
                break;
            case LatexFontRole.Mono:
                monospace = replacement;
                break;
        }

        var scales = new LatexFontRoleArray<LatexFontScale?>(
            main: main,
            sans: sans,
            monospace: monospace);
        return new(
            families: original.Families,
            scales: scales);
    }

    private sealed record FontCacheContext(
        long Id,
        int Rule,
        string Main,
        string Sans,
        string Mono,
        string MainScale,
        string SansScale,
        string MonoScale,
        long Heights);

    [Fact]
    public async Task VersionTwoCacheIsRecreatedWithoutReusingScaleAgnosticHeights()
    {
        using var fixture = new CacheFixture();
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = fixture.CachePath,
            Pooling = false,
        }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE latex_measurement_run (
                    run_id INTEGER PRIMARY KEY,
                    rule_version INTEGER NOT NULL,
                    main_font TEXT NOT NULL,
                    sans_font TEXT NOT NULL,
                    mono_font TEXT NOT NULL,
                    UNIQUE (rule_version, main_font, sans_font, mono_font));
                CREATE TABLE latex_height_measurement (
                    run_id INTEGER NOT NULL REFERENCES latex_measurement_run(run_id) ON DELETE CASCADE,
                    measurement_kind TEXT NOT NULL,
                    content_hash TEXT NOT NULL,
                    height_sp INTEGER NOT NULL,
                    PRIMARY KEY (run_id, measurement_kind, content_hash));
                INSERT INTO latex_measurement_run
                    (run_id, rule_version, main_font, sans_font, mono_font)
                VALUES (1, 31, 'Liberation Serif', 'Liberation Sans', 'Liberation Mono');
                INSERT INTO latex_height_measurement VALUES (1, 'ExperienceItem', 'unsafe', 42);
                PRAGMA user_version=2;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var cache = new LatexHeightCache(fixture.CachePath, ruleVersion: 31);
        await cache.InitializeAsync(CancellationToken.None);
        var key = new LatexMeasurementCacheKey(31, LatexMeasurementKind.ExperienceItem, "unsafe");
        var loaded = await cache.LoadAsync([key], LatexFontOptions.Default, CancellationToken.None);

        Assert.Empty(loaded);
    }

    [Fact]
    public async Task Service_AllowsOmittedSectionsAndKeepsSpecializedMeasurementsSparse()
    {
        using var fixture = new CacheFixture();
        var database = CreateDatabase(CreateRichText(new PlainText
        {
            Text = "item"
        }));
        var model = CreateEmptyModel();
        model.SectionOrder = [Section.WorkExperience];
        var runner = new RecordingRunner();
        var service = new LatexMeasurementService(fixture.CachePath, runner, ruleVersion: 18);

        var snapshot = await service.MeasureAsync(
            database,
            model,
            fixture.TemplatePath,
            NoOpProgressReporter.Instance,
            CancellationToken.None);

        var completeSection = Assert.Single(snapshot.CurrentPageCompleteSections);
        Assert.Equal(expected: Section.WorkExperience, actual: completeSection.Key);
        var currentChrome = Assert.Single(snapshot.CurrentPageSectionChrome);
        Assert.Equal(expected: Section.WorkExperience, actual: currentChrome.Key);
        var freshChrome = Assert.Single(snapshot.FreshPageSectionChrome);
        Assert.Equal(expected: Section.WorkExperience, actual: freshChrome.Key);
        var currentSplitStart = Assert.Single(snapshot.CurrentPageSplitSectionStart);
        Assert.Equal(expected: Section.WorkExperience, actual: currentSplitStart.Key);
        var freshSplitStart = Assert.Single(snapshot.FreshPageSplitSectionStart);
        Assert.Equal(expected: Section.WorkExperience, actual: freshSplitStart.Key);
        Assert.Empty(snapshot.CurrentPageExplicitStaticSections);
        Assert.Empty(snapshot.FreshPageExplicitStaticSections);
        Assert.DoesNotContain(
            Assert.Single(runner.Batches),
            static request =>
                request.CacheKey.Kind
                    is LatexMeasurementKind.ExplicitStaticSection
                    or LatexMeasurementKind.FreshPageExplicitStaticSection);
    }

    [Fact]
    public async Task ChangedRuleVersionPurgesAndRecomputesAllRequiredKeys()
    {
        using var fixture = new CacheFixture();
        var database = CreateDatabase(CreateRichText(new PlainText
        {
            Text = "item"
        }));
        var model = CreateEmptyModel();
        var firstRunner = new RecordingRunner();
        await new LatexMeasurementService(fixture.CachePath, firstRunner, 1)
            .MeasureAsync(database, model, fixture.TemplatePath, NoOpProgressReporter.Instance, CancellationToken.None);
        var secondRunner = new RecordingRunner();

        await new LatexMeasurementService(fixture.CachePath, secondRunner, 2)
            .MeasureAsync(database, model, fixture.TemplatePath, NoOpProgressReporter.Instance, CancellationToken.None);

        Assert.Equal(expected: 1, actual: firstRunner.CallCount);
        Assert.Equal(expected: 1, actual: secondRunner.CallCount);
        Assert.Equal(expected: firstRunner.Batches[0].Count, actual: secondRunner.Batches[0].Count);
    }

    [Fact]
    public async Task PartialCache_MeasuresOnlyTheNewContentKey()
    {
        using var fixture = new CacheFixture();
        var model = CreateEmptyModel();
        var firstDatabase = CreateDatabase(CreateRichText(new PlainText
        {
            Text = "first"
        }));
        await new LatexMeasurementService(fixture.CachePath, new RecordingRunner(), 1)
            .MeasureAsync(firstDatabase, model, fixture.TemplatePath, NoOpProgressReporter.Instance, CancellationToken.None);
        var expandedDatabase = CreateDatabase(
            CreateRichText(new PlainText
            {
                Text = "first"
            }),
            CreateRichText(new PlainText
            {
                Text = "new"
            }));
        var partialRunner = new RecordingRunner();

        await new LatexMeasurementService(fixture.CachePath, partialRunner, 1)
            .MeasureAsync(expandedDatabase, model, fixture.TemplatePath, NoOpProgressReporter.Instance, CancellationToken.None);

        var request = Assert.Single(Assert.Single(partialRunner.Batches));
        Assert.Equal(expected: LatexMeasurementKind.ExperienceItem, actual: request.CacheKey.Kind);
    }

    [Fact]
    public async Task FailedCompilation_DoesNotCommitAnyMissRows()
    {
        using var fixture = new CacheFixture();
        var database = CreateDatabase(CreateRichText(new PlainText
        {
            Text = "item"
        }));
        var model = CreateEmptyModel();
        var failing = new ThrowingRunner();
        var failedProgress = new ProgressTestReporter();
        await Assert.ThrowsAsync<CvMeasurementException>(() =>
            new LatexMeasurementService(fixture.CachePath, failing, 1)
                .MeasureAsync(
                    database,
                    model,
                    fixture.TemplatePath,
                    failedProgress,
                    CancellationToken.None));
        var retry = new RecordingRunner();

        await new LatexMeasurementService(fixture.CachePath, retry, 1)
            .MeasureAsync(database, model, fixture.TemplatePath, NoOpProgressReporter.Instance, CancellationToken.None);

        var retryBatch = Assert.Single(retry.Batches);
        Assert.Equal(expected: failing.RequestCount, actual: retryBatch.Count);
        Assert.True(
            failedProgress.Last.CompletedWorkUnits
            < failedProgress.Last.TotalWorkUnits);
    }

    [Fact]
    public async Task CancellationAfterCompilation_DoesNotCommitAnyMissRows()
    {
        using var fixture = new CacheFixture();
        var database = CreateDatabase(CreateRichText(new PlainText
        {
            Text = "item"
        }));
        var model = CreateEmptyModel();
        using var cancellation = new CancellationTokenSource();
        var cancellingRunner = new CancellingRunner(cancellation);
        var cancelledProgress = new ProgressTestReporter();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new LatexMeasurementService(fixture.CachePath, cancellingRunner, 1)
                .MeasureAsync(
                    database,
                    model,
                    fixture.TemplatePath,
                    cancelledProgress,
                    cancellation.Token));
        var retry = new RecordingRunner();

        await new LatexMeasurementService(fixture.CachePath, retry, 1)
            .MeasureAsync(database, model, fixture.TemplatePath, NoOpProgressReporter.Instance, CancellationToken.None);

        var retryBatch = Assert.Single(retry.Batches);
        Assert.Equal(expected: cancellingRunner.RequestCount, actual: retryBatch.Count);
        Assert.True(
            cancelledProgress.Last.CompletedWorkUnits
            < cancelledProgress.Last.TotalWorkUnits);
    }

    [Fact]
    public async Task HiddenBoxBatch_IsPageAndOrderIndependent()
    {
        var assemblyDirectory = Path.GetDirectoryName(typeof(CvTemplate).Assembly.Location)!;
        var templatePath = Path.Combine(
            assemblyDirectory,
            "data",
            "cv_template_config.tex");
        var requests = Enumerable.Range(start: 1, count: 4)
            .Select(position =>
            {
                var correlationId = new MeasurementCorrelationId(position);
                var cacheKey = new LatexMeasurementCacheKey(
                    1,
                    LatexMeasurementKind.ExperienceItem,
                    position.ToString("x64"));
                return new LatexMeasurementRequest(
                    correlationId,
                    cacheKey,
                    @"\rule{0pt}{900pt}",
                    LatexMeasurementMode.Box);
            })
            .ToArray();
        var runner = new XeLatexMeasurementRunnerBuilder().Build();

        var batch = await runner.MeasureAsync(templatePath, requests, NoOpProgressReporter.Instance, CancellationToken.None);
        var reversed = await runner.MeasureAsync(templatePath, requests.Reverse()
            .ToArray(), NoOpProgressReporter.Instance, CancellationToken.None);
        var alone = await runner.MeasureAsync(templatePath, [requests[0]], NoOpProgressReporter.Instance, CancellationToken.None);

        foreach (var request in requests)
        {
            Assert.Equal(expected: alone[requests[0].CorrelationId], actual: batch[request.CorrelationId]);
            Assert.Equal(expected: batch[request.CorrelationId], actual: reversed[request.CorrelationId]);
        }
    }

    [Fact]
    public async Task ProductionEventAndSectionHeights_EqualTheirMeasuredComponents()
    {
        var firstText = CreateRichText(new PlainText
        {
            Text = "A short first measured bullet."
        });
        var secondText = CreateRichText(new PlainText
        {
            Text = "A longer second measured bullet which wraps far enough to exercise the production item width and line spacing consistently.",
        });
        var list = CreateList(firstText, secondText);
        var @event = new Event
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Text = list.Description,
            Urls = list.Urls,
            SubItems =
            [
                CreateSubEvent(firstText),
                CreateSubEvent(secondText),
            ],
        };
        var linkedList = new ExperienceList
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
            Type = list.Type,
            Description = list.Description,
            Items = [list.Items[0]],
            Urls = ["https://example.test/project"],
        };
        var linkedEvent = @event with
        {
            SubItems = [CreateSubEvent(firstText)],
            Urls = linkedList.Urls,
        };
        var headingOnlyEvent = new Event
        {
            Title = list.Title,
            Place = list.Place,
            DateRange = list.DateRange,
        };
        var documentModel = CreateEmptyModel();
        documentModel.WorkExperiences = [@event];
        documentModel.SectionOrder = [Section.WorkExperience];
        var completeWorkSection = CvLatexFragmentRenderer.RenderEventsSectionInner(
            documentModel.WorkExperiences,
            "Work Experience");
        FormattableString completeDocument = $"{CvLatexFragmentRenderer.RenderDocumentHeader(documentModel)}{CvLatexFragmentRenderer.RenderProductionSection(Section.WorkExperience, completeWorkSection)}{CvLatexFragmentRenderer.RenderDocumentFooter(documentModel)}";
        var completeProjectSection = CvLatexFragmentRenderer.RenderEventsSectionInner(
            [@event],
            "Personal Projects");
        FormattableString twoSectionDocument = $"{CvLatexFragmentRenderer.RenderDocumentHeader(documentModel)}{CvLatexFragmentRenderer.RenderProductionSection(Section.WorkExperience, completeWorkSection)}{CvLatexFragmentRenderer.RenderProductionSection(Section.PersonalProjects, completeProjectSection)}{CvLatexFragmentRenderer.RenderDocumentFooter(documentModel)}";
        FormattableString explicitCurrentUnit =
            $"{FormattableStringFactory.Create(@"\cvflowblockfitskip")}{CvLatexFragmentRenderer.RenderSectionChrome(Section.WorkExperience)}{CvLatexFragmentRenderer.RenderEvent(@event)}{FormattableStringFactory.Create(@"\cvexplicitsectionend")}";
        FormattableString explicitFreshUnit =
            $"{FormattableStringFactory.Create(@"\cvflowblocknewpageskip\cvflowblockfitskip")}{CvLatexFragmentRenderer.RenderSectionChrome(Section.WorkExperience)}{CvLatexFragmentRenderer.RenderEvent(@event)}{FormattableStringFactory.Create(@"\cvexplicitsectionend")}";
        FormattableString explicitFreshContinuationUnit =
            $"{FormattableStringFactory.Create(@"\cvflowblocknewpageskip")}{CvLatexFragmentRenderer.RenderEvent(@event)}{FormattableStringFactory.Create(@"\cvexplicitsectionend")}";
        var languagesInner = CvLatexFragmentRenderer.RenderLanguagesSectionInner(
            [new(Language.English, LanguageProficiencyLevel.C2)]);
        FormattableString explicitCurrentStaticUnit =
            $"{FormattableStringFactory.Create(@"\cvflowblockfitskip")}{languagesInner}{FormattableStringFactory.Create(@"\cvexplicitsectionend")}";
        FormattableString explicitFreshStaticUnit =
            $"{FormattableStringFactory.Create(@"\cvflowblocknewpageskip\cvflowblockfitskip")}{languagesInner}{FormattableStringFactory.Create(@"\cvexplicitsectionend")}";
        var workSectionInner = CvLatexFragmentRenderer.RenderEventsSectionInner([@event], "Work Experience");
        var twoEventsInner = CvLatexFragmentRenderer.RenderEventsSectionInner([@event, @event], "Work Experience");
        var experienceChromeFragment = CvLatexFragmentRenderer.RenderExperienceChrome(list);
        var firstItemFragment = CvLatexFragmentRenderer.RenderExperienceItem(list.Items[0]);
        var secondItemFragment = CvLatexFragmentRenderer.RenderExperienceItem(list.Items[1]);
        var eventFragment = CvLatexFragmentRenderer.RenderEvent(@event);
        var sectionChromeFragment = CvLatexFragmentRenderer.RenderSectionChrome(Section.WorkExperience);
        var linkedChromeFragment = CvLatexFragmentRenderer.RenderExperienceChrome(linkedList);
        var linkedItemFragment = CvLatexFragmentRenderer.RenderExperienceItem(linkedList.Items[0]);
        var linkedEventFragment = CvLatexFragmentRenderer.RenderEvent(linkedEvent);
        var documentHeaderFragment = CvLatexFragmentRenderer.RenderDocumentHeader(documentModel);
        var experienceHeadingFragment = CvLatexFragmentRenderer.RenderExperienceHeading(list);
        var headingOnlyEventFragment = CvLatexFragmentRenderer.RenderEvent(headingOnlyEvent);
        var emptyFragment = FormattableStringFactory.Create(string.Empty);
        var requests = new[]
        {
            FragmentRequest(1, LatexMeasurementKind.ExperienceChrome, experienceChromeFragment, LatexMeasurementMode.ExperienceChromeWithoutPermanentItems),
            FragmentRequest(2, LatexMeasurementKind.ExperienceItem, firstItemFragment, LatexMeasurementMode.ExperienceItemMarginal),
            FragmentRequest(3, LatexMeasurementKind.ExperienceItem, secondItemFragment, LatexMeasurementMode.ExperienceItemMarginal),
            FragmentRequest(4, LatexMeasurementKind.CompleteSection, eventFragment, LatexMeasurementMode.Box),
            FragmentRequest(5, LatexMeasurementKind.SectionChrome, sectionChromeFragment, LatexMeasurementMode.SectionChrome),
            FragmentRequest(6, LatexMeasurementKind.CompleteSection, workSectionInner, LatexMeasurementMode.FlowBlock),
            RawRequest(7, LatexMeasurementKind.UsablePageHeight, @"\rule{0pt}{\textheight}", LatexMeasurementMode.Box),
            FragmentRequest(8, LatexMeasurementKind.CompleteSection, twoEventsInner, LatexMeasurementMode.FlowBlock),
            FragmentRequest(9, LatexMeasurementKind.ExperienceChrome, linkedChromeFragment, LatexMeasurementMode.Box),
            FragmentRequest(10, LatexMeasurementKind.ExperienceItem, linkedItemFragment, LatexMeasurementMode.ExperienceItemMarginal),
            FragmentRequest(11, LatexMeasurementKind.CompleteSection, linkedEventFragment, LatexMeasurementMode.Box),
            FragmentRequest(12, LatexMeasurementKind.DocumentHeader, documentHeaderFragment, LatexMeasurementMode.DocumentHeader),
            FragmentRequest(14, LatexMeasurementKind.CompleteSection, completeDocument, LatexMeasurementMode.PageStart),
            FragmentRequest(15, LatexMeasurementKind.CompleteSection, completeProjectSection, LatexMeasurementMode.FlowBlock),
            FragmentRequest(16, LatexMeasurementKind.CompleteSection, twoSectionDocument, LatexMeasurementMode.PageStart),
            FragmentRequest(17, LatexMeasurementKind.ExperienceHeading, experienceHeadingFragment, LatexMeasurementMode.Box),
            FragmentRequest(18, LatexMeasurementKind.CompleteSection, headingOnlyEventFragment, LatexMeasurementMode.Box),
            FragmentRequest(19, LatexMeasurementKind.FreshPageSectionChrome, sectionChromeFragment, LatexMeasurementMode.FreshPageSectionChrome),
            FragmentRequest(20, LatexMeasurementKind.CompleteSection, workSectionInner, LatexMeasurementMode.FreshPageFlowBlock),
            FragmentRequest(21, LatexMeasurementKind.SplitSectionStart, sectionChromeFragment, LatexMeasurementMode.SplitSectionStart),
            FragmentRequest(22, LatexMeasurementKind.FreshPageSplitSectionStart, sectionChromeFragment, LatexMeasurementMode.FreshPageSplitSectionStart),
            FragmentRequest(23, LatexMeasurementKind.SplitSectionEnd, emptyFragment, LatexMeasurementMode.SplitSectionEnd),
            FragmentRequest(24, LatexMeasurementKind.FreshPageContinuation, emptyFragment, LatexMeasurementMode.FreshPageContinuation),
            FragmentRequest(25, LatexMeasurementKind.CompleteSection, explicitCurrentUnit, LatexMeasurementMode.Box),
            FragmentRequest(26, LatexMeasurementKind.CompleteSection, explicitFreshUnit, LatexMeasurementMode.Box),
            FragmentRequest(27, LatexMeasurementKind.CompleteSection, explicitFreshContinuationUnit, LatexMeasurementMode.Box),
            FragmentRequest(28, LatexMeasurementKind.ExplicitStaticSection, explicitCurrentStaticUnit, LatexMeasurementMode.Box),
            FragmentRequest(29, LatexMeasurementKind.FreshPageExplicitStaticSection, explicitFreshStaticUnit, LatexMeasurementMode.Box),
            FragmentRequest(30, LatexMeasurementKind.CompleteSection, explicitCurrentStaticUnit, LatexMeasurementMode.Box),
            FragmentRequest(31, LatexMeasurementKind.CompleteSection, explicitFreshStaticUnit, LatexMeasurementMode.Box),
        };
        var runner = new XeLatexMeasurementRunnerBuilder().Build();

        var measured = await runner.MeasureAsync(ProductionTemplatePath, requests, NoOpProgressReporter.Instance, CancellationToken.None);

        var experienceChromePoints = Points(1);
        var item1Points = Points(2);
        var item2Points = Points(3);
        var singleEventPoints = Points(4);
        var sectionChromePoints = Points(5);
        var workSectionPoints = Points(6);
        var usablePageHeightPoints = Points(7);
        var twoEventsSectionPoints = Points(8);
        var linkedChromePoints = Points(9);
        var linkedItemPoints = Points(10);
        var linkedEventPoints = Points(11);
        var documentHeaderPoints = Points(12);
        var completeDocumentPoints = Points(14);
        var completeProjectSectionPoints = Points(15);
        var twoSectionDocumentPoints = Points(16);
        var experienceHeadingHeight = Height(17);
        var headingOnlyEventHeight = Height(18);
        var experienceChromeHeight = Height(1);
        var freshSectionChromePoints = Points(19);
        var freshWorkSectionPoints = Points(20);
        var splitSectionStartPoints = Points(21);
        var freshSplitSectionStartPoints = Points(22);
        var splitSectionEndPoints = Points(23);
        var freshPageContinuationPoints = Points(24);
        var explicitCurrentUnitPoints = Points(25);
        var explicitFreshUnitPoints = Points(26);
        var explicitFreshContinuationUnitPoints = Points(27);
        var explicitCurrentStaticHeight = Height(28);
        var explicitFreshStaticHeight = Height(29);
        var completeCurrentStaticHeight = Height(30);
        var completeFreshStaticHeight = Height(31);

        var eventComponents = experienceChromePoints + item1Points + item2Points;
        Assert.True(
            singleEventPoints == eventComponents,
            $"chrome={experienceChromePoints}, item1={item1Points}, item2={item2Points}, event={singleEventPoints}");
        Assert.Equal(
            expected: workSectionPoints,
            actual: sectionChromePoints + singleEventPoints);
        Assert.Equal(
            expected: twoEventsSectionPoints,
            actual: sectionChromePoints + (2 * singleEventPoints));
        Assert.Equal(
            expected: linkedEventPoints,
            actual: linkedChromePoints + linkedItemPoints);
        Assert.Equal(expected: experienceHeadingHeight, actual: headingOnlyEventHeight);
        Assert.Equal(expected: experienceChromeHeight, actual: experienceHeadingHeight);
        Assert.Equal(
            expected: freshWorkSectionPoints,
            actual: freshSectionChromePoints + singleEventPoints);
        Assert.Equal(
            expected: freshWorkSectionPoints,
            actual: workSectionPoints - sectionChromePoints + freshSectionChromePoints);
        Assert.True(freshSectionChromePoints >= sectionChromePoints);
        Assert.Equal(
            expected: explicitCurrentUnitPoints,
            actual: splitSectionStartPoints + singleEventPoints + splitSectionEndPoints);
        Assert.Equal(
            expected: explicitFreshUnitPoints,
            actual: freshSplitSectionStartPoints + singleEventPoints + splitSectionEndPoints);
        Assert.True(freshPageContinuationPoints > 0);
        Assert.Equal(
            expected: explicitFreshContinuationUnitPoints,
            actual: freshPageContinuationPoints + singleEventPoints + splitSectionEndPoints);
        Assert.Equal(expected: completeCurrentStaticHeight, actual: explicitCurrentStaticHeight);
        Assert.Equal(expected: completeFreshStaticHeight, actual: explicitFreshStaticHeight);
        Assert.Equal(
            expected: completeDocumentPoints,
            actual: documentHeaderPoints + workSectionPoints);
        Assert.Equal(
            expected: twoSectionDocumentPoints,
            actual: documentHeaderPoints + workSectionPoints + completeProjectSectionPoints);
        Assert.True(usablePageHeightPoints > workSectionPoints);

        LatexHeight Height(int id)
        {
            var correlationId = new MeasurementCorrelationId(id);
            return measured[correlationId];
        }

        long Points(int id)
        {
            return Height(id).ScaledPoints;
        }
    }

    [Fact]
    public async Task ProductionRendersControlledAtomicSectionsOnExactlyTwoPages()
    {
        var shortDirectory = TempDirectory("fjh-short-pages");
        var twoPageDirectory = TempDirectory("fjh-two-pages");
        try
        {
            var shortModel = CreateEmptyModel();
            shortModel.SectionOrder = [];
            var shortTexProgress = new ProgressTestReporter();
            var shortPdfProgress = new ProgressTestReporter();
            var shortReporters = new LatexProgressReporters(Tex: shortTexProgress, Pdf: shortPdfProgress);
            await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = shortDirectory,
                Model = shortModel,
                CancellationToken = CancellationToken.None,
                PageCount = CvPageCount.OnePage,
            }, shortReporters);

            var twoPageModel = CreateEmptyModel();
            twoPageModel.SectionOrder =
            [
                Section.WorkExperience,
                Section.PersonalProjects,
            ];
            twoPageModel.WorkExperiences = CreateRenderedEvents("Work", 12);
            twoPageModel.PersonalProjects = CreateRenderedEvents("Project", 12);
            var twoPageTexProgress = new ProgressTestReporter();
            var twoPagePdfProgress = new ProgressTestReporter();
            var twoPageReporters = new LatexProgressReporters(Tex: twoPageTexProgress, Pdf: twoPagePdfProgress);
            await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = twoPageDirectory,
                Model = twoPageModel,
                CancellationToken = CancellationToken.None,
                PageCount = CvPageCount.Exact(2),
            }, twoPageReporters);

            Assert.Equal(expected: 1, actual: ReadPageCount(shortDirectory));
            Assert.Equal(expected: 2, actual: ReadPageCount(twoPageDirectory));
            AssertExpectedPdfProgress(
                shortPdfProgress,
                expectedBulletCount: 0);
            AssertExpectedPdfProgress(
                twoPagePdfProgress,
                expectedBulletCount: 24);
            AssertExpectedLatexmkPasses(shortDirectory);
            AssertExpectedLatexmkPasses(twoPageDirectory);
            Assert.Equal(
                expected: shortTexProgress.Last.TotalWorkUnits,
                actual: shortTexProgress.Last.CompletedWorkUnits);
            Assert.Equal(
                expected: twoPageTexProgress.Last.TotalWorkUnits,
                actual: twoPageTexProgress.Last.CompletedWorkUnits);
            Assert.Empty(await ReadPdfFooters(shortDirectory));

            var twoPageFooters = await ReadPdfFooters(twoPageDirectory);
            AssertFooterLayout(
                twoPageFooters,
                expectedPageCount: 2);
        }
        finally
        {
            if (Directory.Exists(shortDirectory))
            {
                Directory.Delete(shortDirectory, recursive: true);
            }
            if (Directory.Exists(twoPageDirectory))
            {
                Directory.Delete(twoPageDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExplicitProductionLayoutRendersControlledFourPagePdfWithMarkers()
    {
        var outputDirectory = TempDirectory("fjh-explicit-four-pages");
        try
        {
            var model = CreateEmptyModel();
            model.Languages =
            [
                new(Language.English, LanguageProficiencyLevel.C2),
            ];
            model.Educations = CreateRenderedEvents("Education", 1);
            model.WorkExperiences = CreateRenderedEvents("Work", 20);
            model.PersonalProjects = CreateRenderedEvents("Project", 2);
            model.GitHub = "https://github.test/example";
            var layout = new CvPageLayout([
                new(firstPage: 1, lastPage: 1, [Section.Languages, Section.Education]),
                new(firstPage: 2, lastPage: 3, [Section.WorkExperience]),
                new(firstPage: 4, lastPage: 4, [Section.PersonalProjects]),
            ]);
            model.SectionOrder = layout.SectionOrder;
            var texProgress = new ProgressTestReporter();
            var pdfProgress = new ProgressTestReporter();
            var reporters = new LatexProgressReporters(Tex: texProgress, Pdf: pdfProgress);

            await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = outputDirectory,
                Model = model,
                CancellationToken = CancellationToken.None,
                PageCount = CvPageCount.Exact(layout.PageCount),
                PageLayout = layout,
            }, reporters);

            Assert.Equal(expected: 4, actual: ReadPageCount(outputDirectory));
            AssertExpectedPdfProgress(
                pdfProgress,
                expectedBulletCount: 23);
            AssertExpectedLatexmkPasses(outputDirectory);
            Assert.Equal(
                expected: CvTemplate.GetTexWorkUnitCount(model, layout),
                actual: texProgress.Last.CompletedWorkUnits);
            AssertFooterLayout(
                await ReadPdfFooters(outputDirectory),
                expectedPageCount: 4);
            var log = File.ReadAllText(Path.Combine(outputDirectory, "main.log"));
            var markers = LatexExplicitLayoutMarkerParser.Parse(log);
            Assert.Equal(
                expected: new Dictionary<int, int>
                {
                    [1] = 1,
                    [2] = 2,
                    [3] = 4
                },
                actual: markers.BlockStartPages);
            Assert.Equal(
                expected: new Dictionary<int, int>
                {
                    [1] = 1,
                    [2] = 3,
                    [3] = 4
                },
                actual: markers.BlockEndPages);
            Assert.Equal(expected: 4, actual: markers.FooterPage);

            var extractedTextPath = Path.Combine(outputDirectory, "main.txt");
            await Cli.Wrap("pdftotext")
                .WithArguments([
                    Path.Combine(outputDirectory, "main.pdf"),
                    extractedTextPath,
                ])
                .ExecuteAsync();
            var extractedText = File.ReadAllText(extractedTextPath);
            Assert.Equal(expected: 1, actual: CountOccurrences(value: extractedText, searchValue: "Work Experience"));
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OversizedSingleSectionRaisesNamedOverflowInsteadOfSplitting()
    {
        var outputDirectory = TempDirectory("fjh-section-overflow");
        try
        {
            var model = CreateEmptyModel();
            model.SectionOrder = [Section.WorkExperience];
            model.WorkExperiences = CreateRenderedEvents("Oversized", 24);
            var texProgress = new ProgressTestReporter();
            var pdfProgress = new ProgressTestReporter();
            var reporters = new LatexProgressReporters(Tex: texProgress, Pdf: pdfProgress);

            var result = await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = outputDirectory,
                Model = model,
                CancellationToken = CancellationToken.None,
            }, reporters);
            var exception = Assert.IsType<SectionOverflowFailure>(result);

            var presentation = CvFailurePresenter.Present(result);
            Assert.Contains(expectedSubstring: "WorkExperience", actualString: presentation.Message, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "single page", actualString: presentation.Message, StringComparison.Ordinal);
            Assert.Equal(
                expected: texProgress.Last.TotalWorkUnits,
                actual: texProgress.Last.CompletedWorkUnits);
            Assert.True(
                pdfProgress.Last.CompletedWorkUnits
                < pdfProgress.Last.TotalWorkUnits);
            var log = File.ReadAllText(Path.Combine(outputDirectory, "main.log"));
            Assert.Contains(expectedSubstring: CvLatexErrors.SectionPageOverflowMarker, actualString: log, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FlowingItemsLayout_SplitsExperienceBetweenBulletsWithoutRepeatingHeading()
    {
        var outputDirectory = TempDirectory("fjh-flowing-items");
        try
        {
            var model = CreateEmptyModel();
            model.DocumentTitle = new("Master Resume");
            model.SectionOrder = [Section.WorkExperience];
            var startDate = new OptionalDateParts(2020);
            var endDate = new OptionalDateParts(2025);
            model.WorkExperiences =
            [
                new Event
                {
                    Title = "Long flowing job",
                    Place = Place.Personal,
                    DateRange = DateRange.Completed(start: startDate, end: endDate),
                    SubItems = Enumerable.Range(start: 1, count: 60)
                        .Select(position => CreateSubEvent(new PlainText
                        {
                            Text = $"Flowing bullet {position} remains an indivisible rendered item.",
                        }))
                        .ToImmutableArray(),
                },
            ];

            var reporters = NoOpReporters();
            var result = await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = outputDirectory,
                Model = model,
                LayoutMode = CvLatexLayoutMode.FlowingItems,
                PageCount = CvPageCount.Unrestricted,
                CancellationToken = CancellationToken.None,
            }, reporters);

            var artifacts = Assert.IsType<GeneratedCvArtifacts>(result);
            Assert.True((await ReadPdfFooters(outputDirectory)).Count > 1);
            var extractedTextPath = Path.Combine(outputDirectory, "main.txt");
            await Cli.Wrap("pdftotext")
                .WithArguments([artifacts.PdfPath, extractedTextPath])
                .ExecuteAsync();
            var extractedText = await File.ReadAllTextAsync(extractedTextPath);
            Assert.Equal(expected: 1, actual: CountOccurrences(value: extractedText, searchValue: "Long flowing job"));
            Assert.Contains(expectedSubstring: "Flowing bullet 1", actualString: extractedText, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Flowing bullet 60", actualString: extractedText, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: "Master Resume", actualString: extractedText, StringComparison.Ordinal);

            var source = await File.ReadAllTextAsync(
                Path.Combine(outputDirectory, "main.tex"));
            Assert.Contains(expectedSubstring: @"\begin{cvflowingopening}", actualString: source, StringComparison.Ordinal);
            Assert.DoesNotContain(
                expectedSubstring: @"\begin{flowblock}{ WorkExperience }",
                actualString: source,
                StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExplicitOversizedEventReportsItsSectionAndTitle()
    {
        var outputDirectory = TempDirectory("fjh-event-overflow");
        try
        {
            var model = CreateEmptyModel();
            model.SectionOrder = [Section.WorkExperience];
            model.WorkExperiences =
            [
                new Event
                {
                    Title = "Indivisible oversized job",
                    Place = Place.Personal,
                    DateRange = CompletedRange(startYear: 2020, endYear: 2021),
                    SubItems = Enumerable.Range(start: 1, count: 100)
                        .Select(position => new SubEvent(
                            new PlainText
                            {
                                Text = $"A complete bullet {position} that belongs to the same atomic event.",
                            },
                            new()))
                        .ToImmutableArray(),
                },
            ];
            var layout = new CvPageLayout([
                new(firstPage: 1, lastPage: 1, [Section.WorkExperience]),
            ]);

            var reporters = NoOpReporters();
            var result = await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = outputDirectory,
                Model = model,
                CancellationToken = CancellationToken.None,
                PageCount = CvPageCount.OnePage,
                PageLayout = layout,
            }, reporters);
            var exception = Assert.IsType<EventOverflowFailure>(result);

            Assert.Equal(expected: "WorkExperience", actual: exception.Section);
            Assert.Equal(expected: "Indivisible oversized job", actual: exception.Event);
            var presentation = CvFailurePresenter.Present(result);
            Assert.Contains(
                expectedSubstring: "Indivisible oversized job",
                actualString: presentation.Message,
                StringComparison.Ordinal);
            var log = File.ReadAllText(Path.Combine(outputDirectory, "main.log"));
            Assert.Contains(
                expectedSubstring: CvLatexErrors.EventPageOverflowMarker,
                actualString: log,
                StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExactRenderedPageCountRejectsBothTooFewAndTooManyPages()
    {
        var tooFewDirectory = TempDirectory("fjh-too-few-pages");
        var tooManyDirectory = TempDirectory("fjh-too-many-pages");
        try
        {
            var onePageModel = CreateEmptyModel();
            onePageModel.SectionOrder = [];
            var reporters = NoOpReporters();
            var tooFewResult = await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = tooFewDirectory,
                Model = onePageModel,
                CancellationToken = CancellationToken.None,
                PageCount = CvPageCount.Exact(2),
            }, reporters);
            var tooFew = Assert.IsType<PageCountMismatchFailure>(tooFewResult);
            var tooFewPresentation = CvFailurePresenter.Present(tooFewResult);
            Assert.Equal(
                expected: "Configured pageCount 2, but the rendered PDF contains 1 pages",
                actual: tooFewPresentation.Message);

            var twoPageModel = CreateEmptyModel();
            twoPageModel.SectionOrder =
            [
                Section.WorkExperience,
                Section.PersonalProjects,
            ];
            twoPageModel.WorkExperiences = CreateRenderedEvents("Work", 12);
            twoPageModel.PersonalProjects = CreateRenderedEvents("Project", 12);
            var tooManyResult = await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = tooManyDirectory,
                Model = twoPageModel,
                CancellationToken = CancellationToken.None,
                PageCount = CvPageCount.OnePage,
            }, reporters);
            var tooMany = Assert.IsType<PageCountMismatchFailure>(tooManyResult);
            var tooManyPresentation = CvFailurePresenter.Present(tooManyResult);
            Assert.Equal(
                expected: "Configured pageCount 1, but the rendered PDF contains 2 pages",
                actual: tooManyPresentation.Message);
        }
        finally
        {
            if (Directory.Exists(tooFewDirectory))
            {
                Directory.Delete(tooFewDirectory, recursive: true);
            }
            if (Directory.Exists(tooManyDirectory))
            {
                Directory.Delete(tooManyDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("Output written on main.pdf (1 page, 123 bytes).", 1)]
    [InlineData("Output written on main.xdv (37 pages, 123 bytes).", 37)]
    public void LatexPageCountParserReadsProductionLogLine(string log, int expected)
    {
        var parsed = LatexLogPageCountParser.TryParse(log, out var actual);
        Assert.True(parsed);
        Assert.Equal(expected: expected, actual: actual);
        var parsedEmpty = LatexLogPageCountParser.TryParse("No pages of output.", out _);
        Assert.False(parsedEmpty);
    }

    [Theory]
    [InlineData(
        """
        FJH_LAYOUT_BLOCK_START:1:1
        FJH_LAYOUT_BLOCK_END:1:1
        FJH_LAYOUT_BLOCK_START:2:2
        FJH_LAYOUT_FOOTER:2
        Output written on main.pdf (2 pages, 123 bytes).
        """,
        "end marker for block 2")]
    [InlineData(
        """
        FJH_LAYOUT_BLOCK_START:1:1
        FJH_LAYOUT_BLOCK_END:1:2
        FJH_LAYOUT_BLOCK_START:2:2
        FJH_LAYOUT_BLOCK_END:2:2
        FJH_LAYOUT_FOOTER:2
        Output written on main.pdf (2 pages, 123 bytes).
        """,
        "block 1 ends on physical page 2")]
    [InlineData(
        """
        FJH_LAYOUT_BLOCK_START:1:1
        FJH_LAYOUT_BLOCK_END:1:1
        FJH_LAYOUT_BLOCK_START:2:2
        FJH_LAYOUT_BLOCK_END:2:2
        FJH_LAYOUT_FOOTER:1
        Output written on main.pdf (2 pages, 123 bytes).
        """,
        "footer is on physical page 1")]
    [InlineData(
        """
        FJH_LAYOUT_BLOCK_START:1:1
        FJH_LAYOUT_BLOCK_END:1:1
        FJH_LAYOUT_BLOCK_START:2:2
        FJH_LAYOUT_BLOCK_END:2:2
        FJH_LAYOUT_FOOTER:2
        Output written on main.pdf (3 pages, 123 bytes).
        """,
        "PDF contains 3")]
    public void ExplicitRenderedLayoutRejectsMissingOrMismatchedMarkers(
        string log,
        string expectedMessage)
    {
        var layout = new CvPageLayout([
            new(firstPage: 1, lastPage: 1, [Section.WorkExperience]),
            new(firstPage: 2, lastPage: 2, [Section.Education]),
        ]);

        var exception = Assert.Throws<RenderedPageLayoutMismatchException>(() =>
            CvTemplate.VerifyExplicitRenderedLayout(layout, log));

        Assert.Contains(expectedSubstring: expectedMessage, actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProductionGeneration_SupportsLongSkillListsWithWrapping()
    {
        var outputDirectory = TempDirectory("fjh-wrapped-technologies");
        try
        {
            var model = CreateEmptyModel();
            model.SectionOrder = [];
            model.CategorizedInfoLists =
            [
                new(
                    Category.Skills,
                    Enumerable.Repeat<RegularString>("Extremely Long Skill Name", 30)
                        .ToImmutableArray()),
            ];
            model.CategorizedInfos = [new(Category.Location, "Example City, Example Country")];

            var reporters = NoOpReporters();
            var result = await CvTemplate.Generate(new()
            {
                TemplatePath = ProductionTemplatePath,
                OutputDirectory = outputDirectory,
                Model = model,
                CancellationToken = CancellationToken.None,
            }, reporters);
            var generated = Assert.IsType<GeneratedCvArtifacts>(result);

            Assert.True(File.Exists(generated.PdfPath), "Expected the wrapped expertise layout to produce a PDF.");
            var header = CvLatexFragmentRenderer.Materialize(
                CvLatexFragmentRenderer.RenderDocumentHeader(model));
            Assert.Contains(expectedSubstring: @"\begin{cvexpertisetable}", actualString: header, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: @"\expertiserow{Skills}", actualString: header, StringComparison.Ordinal);
            Assert.Contains(expectedSubstring: @"\begin{cvcontactmetadatatable}", actualString: header, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    private static IReadOnlyList<LatexMeasurementRequest> CreateProtocolRequests()
    {
        var firstCorrelationId = new MeasurementCorrelationId(1);
        var firstCacheKey = new LatexMeasurementCacheKey(1, LatexMeasurementKind.DocumentHeader, new string('a', 64));
        var secondCorrelationId = new MeasurementCorrelationId(2);
        var secondCacheKey = new LatexMeasurementCacheKey(1, LatexMeasurementKind.SectionChrome, new string('b', 64));
        return
        [
            new(firstCorrelationId, firstCacheKey, "first", LatexMeasurementMode.Box),
            new(secondCorrelationId, secondCacheKey, "second", LatexMeasurementMode.FlowBlock),
        ];
    }

    private static void AssertExpectedPdfProgress(
        ProgressTestReporter progress,
        int expectedBulletCount)
    {
        var expectedWorkUnitCount =
            CvTemplate.GetPdfWorkUnitCount(expectedBulletCount);
        Assert.Contains(
            progress.Reports,
            report => HasProgress(report, completedWorkUnits: 1));
        Assert.Contains(
            progress.Reports,
            report => HasProgress(
                report,
                completedWorkUnits: expectedWorkUnitCount - 1));
        Assert.Equal(
            expected: expectedWorkUnitCount,
            actual: progress.Last.CompletedWorkUnits);

        bool HasProgress(ProgressReport report, double completedWorkUnits)
        {
            if (report.CompletedWorkUnits != completedWorkUnits)
            {
                return false;
            }

            if (report.TotalWorkUnits != expectedWorkUnitCount)
            {
                return false;
            }

            return true;
        }
        Assert.Equal(
            expected: expectedWorkUnitCount,
            actual: progress.Last.TotalWorkUnits);
        if (expectedBulletCount > 0)
        {
            Assert.Contains(
                progress.Reports,
                static report => report.Detail?.Contains(
                    "bullet",
                    StringComparison.OrdinalIgnoreCase) == true);
        }
        Assert.DoesNotContain(
            progress.Reports,
            static report => report.Detail?.Contains(
                "taking longer than expected",
                StringComparison.OrdinalIgnoreCase) == true);
    }

    private static void AssertExpectedLatexmkPasses(string outputDirectory)
    {
        var parser = new LatexmkProgressParser(
            NoOpProgressReporter.Instance);
        foreach (var line in File.ReadLines(
                     Path.Combine(outputDirectory, "log-stdout.txt")))
        {
            parser.ParseLine(line);
        }

        Assert.Equal(
            expected: CvTemplate.ExpectedXeLatexPassCount,
            actual: parser.StartedXeLatexPassCount);
        Assert.Equal(
            expected: CvTemplate.ExpectedPdfConversionPassCount,
            actual: parser.StartedPdfConversionPassCount);
    }

    private static LatexMeasurementRequest FragmentRequest(
        int id,
        LatexMeasurementKind kind,
        FormattableString fragment,
        LatexMeasurementMode mode)
    {
        var materializedFragment = CvLatexFragmentRenderer.Materialize(fragment);
        return RawRequest(id, kind, materializedFragment, mode);
    }

    private static LatexMeasurementRequest RawRequest(
        int id,
        LatexMeasurementKind kind,
        string fragment,
        LatexMeasurementMode mode)
    {
        var correlationId = new MeasurementCorrelationId(id);
        var cacheKey = new LatexMeasurementCacheKey(2, kind, id.ToString("x64"));
        return new(correlationId, cacheKey, fragment, mode);
    }

    private static LatexProgressReporters NoOpReporters()
    {
        return new(Tex: NoOpProgressReporter.Instance, Pdf: NoOpProgressReporter.Instance);
    }

    private static string TempDirectory(string prefix)
    {
        var directoryName = $"{prefix}-{Guid.NewGuid():N}";
        return Path.Combine(Path.GetTempPath(), directoryName);
    }

    private static DateRange CompletedRange(int startYear, int endYear)
    {
        var startDate = new OptionalDateParts(startYear);
        var endDate = new OptionalDateParts(endYear);
        return DateRange.Completed(start: startDate, end: endDate);
    }

    private static string ProductionTemplatePath
    {
        get
        {
            var assemblyDirectory = Path.GetDirectoryName(typeof(CvTemplate).Assembly.Location)!;
            return Path.Combine(
                assemblyDirectory,
                "data",
                "cv_template_config.tex");
        }
    }

    private static int ReadPageCount(string outputDirectory)
    {
        var log = File.ReadAllText(Path.Combine(outputDirectory, "main.log"));
        var parsed = LatexLogPageCountParser.TryParse(log, out var pageCount);
        var outputLines = log.Split('\n')
            .Where(static line => line.Contains("Output", StringComparison.OrdinalIgnoreCase));
        var joinedOutputLines = string.Join(" | ", outputLines);
        var failureMessage = $"LaTeX log did not contain its standard output page-count line. Output lines: {joinedOutputLines}";
        Assert.True(parsed, failureMessage);
        return pageCount;
    }

    private static async Task<IReadOnlyList<PdfFooter>> ReadPdfFooters(string outputDirectory)
    {
        var bboxPath = Path.Combine(outputDirectory, "main-bbox.html");
        await Cli.Wrap("pdftotext")
            .WithArguments([
                "-bbox-layout",
                Path.Combine(outputDirectory, "main.pdf"),
                bboxPath,
            ])
            .ExecuteAsync();

        var document = XDocument.Load(bboxPath);
        var footers = new List<PdfFooter>();
        var pageNumber = 0;
        foreach (var page in document.Descendants()
            .Where(static element => element.Name.LocalName == "page"))
        {
            pageNumber++;
            var widthText = page.Attribute("width")!.Value;
            var pageWidth = double.Parse(
                widthText,
                System.Globalization.CultureInfo.InvariantCulture);
            foreach (var line in page.Descendants()
                .Where(static element => element.Name.LocalName == "line"))
            {
                var words = line.Descendants()
                    .Where(static element => element.Name.LocalName == "word")
                    .ToArray();
                var text = string.Join(" ", words.Select(static word => word.Value));
                if (!Regex.IsMatch(input: text, pattern: @"^Page \d+ of \d+$", RegexOptions.CultureInvariant))
                {
                    continue;
                }

                footers.Add(new PdfFooter(
                    PageNumber: pageNumber,
                    Text: text,
                    PageWidth: pageWidth,
                    XMin: words.Min(static word => ParseCoordinate(word, "xMin")),
                    XMax: words.Max(static word => ParseCoordinate(word, "xMax"))));
            }
        }

        return footers;
    }

    private static double ParseCoordinate(XElement element, string attributeName)
    {
        var attributeValue = element.Attribute(attributeName)!.Value;
        return double.Parse(
            attributeValue,
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void AssertFooterLayout(
        IReadOnlyList<PdfFooter> footers,
        int expectedPageCount)
    {
        Assert.Equal(expected: expectedPageCount, actual: footers.Count);
        for (var pageNumber = 1; pageNumber <= expectedPageCount; pageNumber++)
        {
            var footer = Assert.Single(footers, footer => footer.PageNumber == pageNumber);
            Assert.Equal(expected: $"Page {pageNumber} of {expectedPageCount}", actual: footer.Text);
            Assert.InRange(
                actual: Math.Abs(((footer.XMin + footer.XMax) / 2) - (footer.PageWidth / 2)),
                low: 0,
                high: 1);
            Assert.InRange(actual: footer.XMin, low: 0, high: footer.PageWidth);
            Assert.InRange(actual: footer.XMax, low: 0, high: footer.PageWidth);
        }
    }

    private sealed record PdfFooter(
        int PageNumber,
        string Text,
        double PageWidth,
        double XMin,
        double XMax);

    private static ImmutableArray<Event> CreateRenderedEvents(string prefix, int count)
    {
        var dateRange = CompletedRange(startYear: 2020, endYear: 2021);
        return Enumerable.Range(start: 1, count: count)
                .Select(position => new Event
                {
                    Title = $"{prefix} event {position}",
                    Place = Place.Personal,
                    DateRange = dateRange,
                    SubItems =
                    [
                        CreateSubEvent(new PlainText
                        {
                        Text = "A production bullet used to create a controlled atomic section."
                        }),
                    ],
                })
                .ToImmutableArray();
    }

    private static string ResultLine(LatexMeasurementRequest request, long height)
        => $"FJH1|corr={request.CorrelationId}|rule={request.CacheKey.RuleVersion}|kind={request.CacheKey.Kind}|sha256={request.CacheKey.ContentHash}|height-sp={height}";

    private static SubEvent CreateSubEvent(IRichTextNode text) =>
        new(text, new());

    private static int CountOccurrences(string value, string searchValue)
    {
        var count = 0;
        var startIndex = 0;
        while ((startIndex = value.IndexOf(searchValue, startIndex, StringComparison.Ordinal)) >= 0)
        {
            count++;
            startIndex += searchValue.Length;
        }

        return count;
    }

    private static ExperienceDatabase CreateDatabase(params IRichTextNode[] items)
    {
        return new()
        {
            AllPlaces = [],
            Experiences = [CreateList(items)],
        };
    }

    private static ExperienceList CreateList(params IRichTextNode[] items)
    {
        return new()
        {
            Title = "Title",
            Place = Place.Personal,
            DateRange = CompletedRange(startYear: 2020, endYear: 2021),
            Type = ExperienceType.Project,
            Items = items.Select(static text => new ExperienceListItem
            {
                Text = text
            })
                .ToImmutableArray(),
        };
    }

    private static RichText CreateRichText(params IRichTextNode[] items)
    {
        return new()
        {
            Items = [.. items],
        };
    }

    private static CvDataModel CreateEmptyModel()
    {
        return new()
        {
            Name = new(First: "First", Last: "Last"),
            Profession = new("Developer"),
            CategorizedInfoLists = [],
            CategorizedInfos = [],
        };
    }

    private sealed class RecordingRunner : ILatexMeasurementRunner
    {
        public int CallCount { get; private set; }
        public List<IReadOnlyList<LatexMeasurementRequest>> Batches { get; } = [];

        public Task<ILatexMeasurementRunResult> MeasureAsync(
            LatexMeasurementRunRequest request,
            IProgressReporter progress,
            CancellationToken cancellationToken)
        {
            var requests = request.Requests;
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new(CompletedWorkUnits: 0, TotalWorkUnits: requests.Count));
            CallCount++;
            Batches.Add(requests.ToArray());
            IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> result = requests.ToDictionary(
                keySelector: static entry => entry.CorrelationId,
                elementSelector: static entry => new LatexHeight(10_000 + entry.CorrelationId.Value));
            for (var i = 0; i < requests.Count; i++)
            {
                progress.Report(new(CompletedWorkUnits: i + 1, TotalWorkUnits: requests.Count));
            }
            return Task.FromResult<ILatexMeasurementRunResult>(new SuccessfulLatexMeasurementRun(result));
        }
    }

    private sealed class ThrowingRunner : ILatexMeasurementRunner
    {
        public int RequestCount { get; private set; }

        public Task<ILatexMeasurementRunResult> MeasureAsync(
            LatexMeasurementRunRequest request,
            IProgressReporter progress,
            CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            var requests = request.Requests;
            progress.Report(new(CompletedWorkUnits: 0, TotalWorkUnits: requests.Count));
            RequestCount = requests.Count;
            throw new CvMeasurementException("simulated compilation failure");
        }
    }

    private sealed class CancellingRunner(CancellationTokenSource cancellation) : ILatexMeasurementRunner
    {
        public int RequestCount { get; private set; }

        public Task<ILatexMeasurementRunResult> MeasureAsync(
            LatexMeasurementRunRequest request,
            IProgressReporter progress,
            CancellationToken cancellationToken)
        {
            var requests = request.Requests;
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(new(CompletedWorkUnits: 0, TotalWorkUnits: requests.Count));
            RequestCount = requests.Count;
            IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> result = requests.ToDictionary(
                keySelector: static entry => entry.CorrelationId,
                elementSelector: static entry => new LatexHeight(42));
            for (var i = 0; i < requests.Count; i++)
            {
                progress.Report(new(CompletedWorkUnits: i + 1, TotalWorkUnits: requests.Count));
            }
            cancellation.Cancel();
            return Task.FromResult<ILatexMeasurementRunResult>(new SuccessfulLatexMeasurementRun(result));
        }
    }

    private sealed class CacheFixture : IDisposable
    {
        private readonly string _directory = TempDirectory("fjh-measurement-test");
        public string CachePath => Path.Combine(_directory, "cache.sqlite3");
        public string TemplatePath => Path.Combine(_directory, "template.tex");

        public CacheFixture()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(path: TemplatePath, contents: "% test template");
        }

        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }
}
