using FindJobHelper.Configuration;
using FindJobHelper.Core;

namespace FindJobHelper.CVGeneration;

public sealed class LatexMeasurementService
{
    private readonly LatexHeightCache _cache;
    private readonly ILatexMeasurementRunner _runner;
    private readonly int _ruleVersion;

    public LatexMeasurementService(LatexExecutablePaths executables)
        : this(
            LatexHeightCache.DefaultPath,
            new XeLatexMeasurementRunnerBuilder()
                .WithExecutables(executables)
                .Build(),
            LatexMeasurementRules.CurrentVersion)
    {
    }

    internal LatexMeasurementService(
        string cachePath,
        ILatexMeasurementRunner runner,
        int ruleVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);
        ArgumentNullException.ThrowIfNull(runner);
        if (ruleVersion < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ruleVersion));
        }

        _cache = new LatexHeightCache(cachePath, ruleVersion);
        _runner = runner;
        _ruleVersion = ruleVersion;
    }

    public async Task<ICvMeasurementResult> MeasureAsync(
        ExperienceDatabase database,
        CvDataModel currentModel,
        string templatePath,
        IProgressReporter progress,
        LatexFontOptions fontOptions,
        LatexExecutionOptions executionOptions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(currentModel);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(fontOptions);
        ArgumentNullException.ThrowIfNull(executionOptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);
        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException(message: "The production LaTeX template was not found.", fileName: templatePath);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var measuredSections = currentModel.SectionOrder.Distinct().ToArray();
        var graph = BuildRequestGraph(database, currentModel, measuredSections);
        var totalWorkUnits = graph.WorkItems.Count + 1;
        progress.Report(new(
            CompletedWorkUnits: 0,
            TotalWorkUnits: totalWorkUnits,
            Detail: "Computing heights"));
        await _cache.InitializeAsync(cancellationToken);
        var hits = await _cache.LoadAsync(graph.WorkItems.Keys.ToArray(), fontOptions, cancellationToken);

        var completedWorkUnits = 0;
        foreach (var workItem in graph.WorkItems.Values)
        {
            if (!hits.TryGetValue(workItem.Key, out var height))
            {
                continue;
            }

            graph.Populate(workItem.Destinations, height);
            completedWorkUnits++;
            progress.Report(new(
                CompletedWorkUnits: completedWorkUnits,
                TotalWorkUnits: totalWorkUnits,
                Detail: "Computing heights — cached measurement"));
        }

        var misses = graph.WorkItems.Values
            .Where(workItem => !hits.ContainsKey(workItem.Key))
            .ToArray();
        if (misses.Length > 0)
        {
            var requests = new LatexMeasurementRequest[misses.Length];
            for (var i = 0; i < misses.Length; i++)
            {
                requests[i] = new(
                    new MeasurementCorrelationId(i + 1),
                    misses[i].Key,
                    misses[i].RenderedFragment,
                    misses[i].Mode);
            }

            var fullTemplatePath = Path.GetFullPath(templatePath);
            var rangeReporter = new ProgressRangeReporter(
                progress,
                offset: completedWorkUnits,
                length: requests.Length,
                targetTotal: totalWorkUnits);
            var runRequest = new LatexMeasurementRunRequest(
                TemplatePath: fullTemplatePath,
                Requests: requests,
                FontOptions: fontOptions,
                Options: executionOptions);
            var runResult = await _runner.MeasureAsync(
                runRequest,
                rangeReporter,
                cancellationToken);
            IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> measured;
            switch (runResult)
            {
                case SuccessfulLatexMeasurementRun success:
                    measured = success.Measurements;
                    break;
                case IncompleteLatexInstallation incomplete:
                    return incomplete;
                case LatexCompilationFailure compilation:
                    return compilation;
                case MeasurementDataFailure data:
                    return data;
                case MetadataOverflowFailure:
                    return new FixedContentLayoutFailure();
                case IRenderLayoutFailure:
                    throw new InvalidOperationException(
                        "The measurement runner returned an unsupported rendering layout failure.");
                default:
                    throw UnsupportedResultImplementationException.UnsupportedMeasurementRunnerResult(runResult);
            }
            try
            {
                ValidateRunnerResults(requests, measured);
            }
            catch (CvMeasurementException exception)
            {
                var templateDirectory = Path.GetDirectoryName(fullTemplatePath)!;
                return new MeasurementDataFailure(
                    Diagnostic: exception.Message,
                    DiagnosticDirectory: templateDirectory);
            }
            cancellationToken.ThrowIfCancellationRequested();

            var cacheValues = new Dictionary<LatexMeasurementCacheKey, LatexHeight>(requests.Length);
            for (var i = 0; i < requests.Length; i++)
            {
                var request = requests[i];
                cacheValues.Add(request.CacheKey, measured[request.CorrelationId]);
            }

            await _cache.StoreAsync(cacheValues, fontOptions, cancellationToken);
            foreach (var miss in misses)
            {
                graph.Populate(miss.Destinations, cacheValues[miss.Key]);
            }
        }

        graph.VerifyComplete(database, measuredSections);
        var snapshot = CvMeasurementSnapshot.CreateFrozen(
            experienceItems: graph.ExperienceItems,
            experienceHeadings: graph.ExperienceHeadings,
            experienceChrome: graph.ExperienceChrome,
            currentPageCompleteSections: graph.CurrentPageCompleteSections,
            currentPageSectionChrome: graph.CurrentPageSectionChrome,
            freshPageSectionChrome: graph.FreshPageSectionChrome,
            currentPageSplitSectionStart: graph.CurrentPageSplitSectionStart,
            freshPageSplitSectionStart: graph.FreshPageSplitSectionStart,
            splitSectionEnd: graph.SplitSectionEnd!.Value,
            freshPageContinuation: graph.FreshPageContinuation!.Value,
            currentPageExplicitStaticSections: graph.CurrentPageExplicitStaticSections,
            freshPageExplicitStaticSections: graph.FreshPageExplicitStaticSections,
            documentHeader: graph.DocumentHeader!.Value,
            documentFooter: graph.DocumentFooter!.Value,
            usablePageHeight: graph.UsablePageHeight!.Value);
        progress.Report(new(
            CompletedWorkUnits: totalWorkUnits,
            TotalWorkUnits: totalWorkUnits,
            Detail: "Computing heights"));
        return snapshot;
    }

    internal int GetWorkUnitCount(
        ExperienceDatabase database,
        CvDataModel currentModel)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(currentModel);

        var measuredSections = currentModel.SectionOrder.Distinct().ToArray();
        return checked(
            BuildRequestGraph(database, currentModel, measuredSections)
                .WorkItems.Count
            + 1);
    }

    private RequestGraph BuildRequestGraph(
        ExperienceDatabase database,
        CvDataModel currentModel,
        IReadOnlyList<Section> measuredSections)
    {
        var graph = new RequestGraph(_ruleVersion);
        foreach (var identified in database.EnumerateExperienceItems())
        {
            var fragment = CvLatexFragmentRenderer.Materialize(
                CvLatexFragmentRenderer.RenderExperienceItem(identified.Value));
            var key = new LatexMeasurementCacheKey(
                _ruleVersion,
                LatexMeasurementKind.ExperienceItem,
                RichTextCanonicalHasher.ComputeHash(identified.Value.Text));
            graph.Add(
                key,
                fragment,
                LatexMeasurementMode.ExperienceItemMarginal,
                MeasurementDestination.ForExperienceItem(identified.Id));
        }

        foreach (var identified in database.EnumerateExperienceLists())
        {
            var renderedHeading =
                CvLatexFragmentRenderer.RenderExperienceHeading(identified.Value);
            var headingFragment =
                CvLatexFragmentRenderer.Materialize(renderedHeading);
            var headingKey = CreateFragmentKey(
                LatexMeasurementKind.ExperienceHeading,
                headingFragment);
            var headingDestination =
                MeasurementDestination.ForExperienceHeading(identified.Id);
            graph.Add(
                headingKey,
                headingFragment,
                LatexMeasurementMode.Box,
                headingDestination);

            var renderedChrome =
                CvLatexFragmentRenderer.RenderExperienceChrome(identified.Value);
            var fragment = CvLatexFragmentRenderer.Materialize(renderedChrome);
            var chromeKey = CreateFragmentKey(
                LatexMeasurementKind.ExperienceChrome,
                fragment);
            var chromeMode = identified.Value.Urls.IsEmpty
                ? LatexMeasurementMode.ExperienceChromeWithoutPermanentItems
                : LatexMeasurementMode.Box;
            var chromeDestination =
                MeasurementDestination.ForExperienceChrome(identified.Id);
            graph.Add(
                chromeKey,
                fragment,
                chromeMode,
                chromeDestination);
        }

        foreach (var section in measuredSections)
        {
            var isStaticSection = section == Section.Languages;
            var chrome = CvLatexFragmentRenderer.Materialize(
                CvLatexFragmentRenderer.RenderSectionChrome(section));
            var currentChromeDestination = MeasurementDestination.ForCurrentPageSectionChrome(section);
            AddFragment(
                graph,
                LatexMeasurementKind.SectionChrome,
                chrome,
                LatexMeasurementMode.SectionChrome,
                currentChromeDestination,
                section);
            var freshChromeDestination = MeasurementDestination.ForFreshPageSectionChrome(section);
            AddFragment(
                graph,
                LatexMeasurementKind.FreshPageSectionChrome,
                chrome,
                LatexMeasurementMode.FreshPageSectionChrome,
                freshChromeDestination,
                section);
            if (!isStaticSection)
            {
                var currentSplitStartDestination =
                    MeasurementDestination.ForCurrentPageSplitSectionStart(section);
                AddFragment(
                    graph,
                    LatexMeasurementKind.SplitSectionStart,
                    chrome,
                    LatexMeasurementMode.SplitSectionStart,
                    currentSplitStartDestination,
                    section);
                var freshSplitStartDestination =
                    MeasurementDestination.ForFreshPageSplitSectionStart(section);
                AddFragment(
                    graph,
                    LatexMeasurementKind.FreshPageSplitSectionStart,
                    chrome,
                    LatexMeasurementMode.FreshPageSplitSectionStart,
                    freshSplitStartDestination,
                    section);
            }

            if (CvLatexFragmentRenderer.IsSectionEmpty(section, currentModel))
            {
                graph.CurrentPageCompleteSections.Add(section, LatexHeight.Zero);
                if (isStaticSection)
                {
                    graph.CurrentPageExplicitStaticSections.Add(section, LatexHeight.Zero);
                    graph.FreshPageExplicitStaticSections.Add(section, LatexHeight.Zero);
                }
                continue;
            }

            var complete = CvLatexFragmentRenderer.Materialize(
                CvLatexFragmentRenderer.RenderSectionInner(
                    section,
                    currentModel));
            var kind = isStaticSection
                ? LatexMeasurementKind.StaticSection
                : LatexMeasurementKind.CompleteSection;
            var completeDestination = MeasurementDestination.ForCompleteSection(section);
            AddFragment(
                graph,
                kind,
                complete,
                LatexMeasurementMode.FlowBlock,
                completeDestination,
                section);
            if (isStaticSection)
            {
                var explicitCurrent = $@"\cvflowblockfitskip{complete}\cvexplicitsectionend";
                var explicitFresh =
                    $@"\cvflowblocknewpageskip\cvflowblockfitskip{complete}\cvexplicitsectionend";
                var explicitCurrentDestination =
                    MeasurementDestination.ForCurrentPageExplicitStaticSection(section);
                AddFragment(
                    graph,
                    LatexMeasurementKind.ExplicitStaticSection,
                    explicitCurrent,
                    LatexMeasurementMode.Box,
                    explicitCurrentDestination,
                    section);
                var explicitFreshDestination =
                    MeasurementDestination.ForFreshPageExplicitStaticSection(section);
                AddFragment(
                    graph,
                    LatexMeasurementKind.FreshPageExplicitStaticSection,
                    explicitFresh,
                    LatexMeasurementMode.Box,
                    explicitFreshDestination,
                    section);
            }
        }

        var splitEndDestination = MeasurementDestination.ForSplitSectionEnd();
        AddFragment(
            graph,
            LatexMeasurementKind.SplitSectionEnd,
            string.Empty,
            LatexMeasurementMode.SplitSectionEnd,
            splitEndDestination);
        var freshContinuationDestination = MeasurementDestination.ForFreshPageContinuation();
        AddFragment(
            graph,
            LatexMeasurementKind.FreshPageContinuation,
            string.Empty,
            LatexMeasurementMode.FreshPageContinuation,
            freshContinuationDestination);

        var documentHeader = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderDocumentHeader(currentModel));
        var documentHeaderDestination = MeasurementDestination.ForDocumentHeader();
        AddFragment(
            graph,
            LatexMeasurementKind.DocumentHeader,
            documentHeader,
            LatexMeasurementMode.DocumentHeader,
            documentHeaderDestination);

        var documentFooter = CvLatexFragmentRenderer.Materialize(
            CvLatexFragmentRenderer.RenderDocumentFooter(currentModel));
        if (documentFooter.Length == 0)
        {
            graph.Populate(
                [MeasurementDestination.ForDocumentFooter()],
                LatexHeight.Zero);
        }
        else
        {
            var documentFooterDestination = MeasurementDestination.ForDocumentFooter();
            AddFragment(
                graph,
                LatexMeasurementKind.DocumentFooter,
                documentFooter,
                LatexMeasurementMode.Box,
                documentFooterDestination);
        }

        const string usablePageFragment = @"\rule{0pt}{\textheight}";
        var usablePageHeightDestination = MeasurementDestination.ForUsablePageHeight();
        AddFragment(
            graph,
            LatexMeasurementKind.UsablePageHeight,
            usablePageFragment,
            LatexMeasurementMode.Box,
            usablePageHeightDestination);
        return graph;
    }

    private void AddFragment(
        RequestGraph graph,
        LatexMeasurementKind kind,
        string fragment,
        LatexMeasurementMode mode,
        MeasurementDestination destination,
        Section? section = null)
    {
        var key = CreateFragmentKey(kind, fragment, section);
        graph.Add(key, fragment, mode, destination);
    }

    private LatexMeasurementCacheKey CreateFragmentKey(
        LatexMeasurementKind kind,
        string fragment,
        Section? section = null)
        => new(_ruleVersion, kind, LatexFragmentHasher.Compute(kind, fragment, section));

    private static void ValidateRunnerResults(
        IReadOnlyList<LatexMeasurementRequest> requests,
        IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> results)
    {
        if (results.Count != requests.Count)
        {
            throw CvMeasurementException.ResultCountMismatch(
                resultCount: results.Count,
                requestCount: requests.Count);
        }

        foreach (var request in requests)
        {
            if (!results.TryGetValue(request.CorrelationId, out var height))
            {
                throw CvMeasurementException.OmittedCorrelation(request.CorrelationId);
            }
            if (height.ScaledPoints < 0)
            {
                throw CvMeasurementException.NegativeHeight(request.CorrelationId);
            }
        }
    }

    private sealed class RequestGraph(int ruleVersion)
    {
        public Dictionary<LatexMeasurementCacheKey, MeasurementWorkItem> WorkItems { get; } = new();
        public Dictionary<ExperienceItemId, LatexHeight> ExperienceItems { get; } = new();
        public Dictionary<ExperienceListId, LatexHeight> ExperienceHeadings { get; } = new();
        public Dictionary<ExperienceListId, LatexHeight> ExperienceChrome { get; } = new();
        public Dictionary<Section, LatexHeight> CurrentPageCompleteSections { get; } = new();
        public Dictionary<Section, LatexHeight> CurrentPageSectionChrome { get; } = new();
        public Dictionary<Section, LatexHeight> FreshPageSectionChrome { get; } = new();
        public Dictionary<Section, LatexHeight> CurrentPageSplitSectionStart { get; } = new();
        public Dictionary<Section, LatexHeight> FreshPageSplitSectionStart { get; } = new();
        public Dictionary<Section, LatexHeight> CurrentPageExplicitStaticSections { get; } = new();
        public Dictionary<Section, LatexHeight> FreshPageExplicitStaticSections { get; } = new();
        public LatexHeight? SplitSectionEnd { get; private set; }
        public LatexHeight? FreshPageContinuation { get; private set; }
        public LatexHeight? DocumentHeader { get; private set; }
        public LatexHeight? DocumentFooter { get; private set; }
        public LatexHeight? UsablePageHeight { get; private set; }

        public void Add(
            LatexMeasurementCacheKey key,
            string renderedFragment,
            LatexMeasurementMode mode,
            MeasurementDestination destination)
        {
            if (key.RuleVersion != ruleVersion)
            {
                throw new CvMeasurementException(
                    "A request graph key used the wrong rule version.");
            }

            if (!WorkItems.TryGetValue(key, out var workItem))
            {
                workItem = new(key, renderedFragment, mode);
                WorkItems.Add(key, workItem);
            }
            else if (HasCollision(workItem, renderedFragment, mode))
            {
                throw CvMeasurementException.HashCollision(key.Kind, key.ContentHash);
            }

            workItem.Destinations.Add(destination);
        }

        public void Populate(
            IReadOnlyList<MeasurementDestination> destinations,
            LatexHeight height)
        {
            foreach (var destination in destinations)
            {
                switch (destination.Kind)
                {
                    case MeasurementDestinationKind.ExperienceItem:
                        ExperienceItems[destination.ExperienceItemId] = height;
                        break;
                    case MeasurementDestinationKind.ExperienceHeading:
                        ExperienceHeadings[destination.ExperienceListId] = height;
                        break;
                    case MeasurementDestinationKind.ExperienceChrome:
                        ExperienceChrome[destination.ExperienceListId] = height;
                        break;
                    case MeasurementDestinationKind.CompleteSection:
                        CurrentPageCompleteSections[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.CurrentPageSectionChrome:
                        CurrentPageSectionChrome[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.FreshPageSectionChrome:
                        FreshPageSectionChrome[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.CurrentPageSplitSectionStart:
                        CurrentPageSplitSectionStart[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.FreshPageSplitSectionStart:
                        FreshPageSplitSectionStart[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.SplitSectionEnd:
                        SplitSectionEnd = height;
                        break;
                    case MeasurementDestinationKind.FreshPageContinuation:
                        FreshPageContinuation = height;
                        break;
                    case MeasurementDestinationKind.CurrentPageExplicitStaticSection:
                        CurrentPageExplicitStaticSections[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.FreshPageExplicitStaticSection:
                        FreshPageExplicitStaticSections[destination.Section] = height;
                        break;
                    case MeasurementDestinationKind.DocumentHeader:
                        DocumentHeader = height;
                        break;
                    case MeasurementDestinationKind.DocumentFooter:
                        DocumentFooter = height;
                        break;
                    case MeasurementDestinationKind.UsablePageHeight:
                        UsablePageHeight = height;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }
        }

        public void VerifyComplete(
            ExperienceDatabase database,
            IReadOnlyCollection<Section> measuredSections)
        {
            var expectedItems = database.Experiences.Sum(static list => list.Items.Length);
            if (ExperienceItems.Count != expectedItems)
            {
                throw CvMeasurementInvariantException.IncompleteExperienceItems(
                    expectedItemCount: expectedItems,
                    actualItemCount: ExperienceItems.Count);
            }
            if (ExperienceChrome.Count != database.Experiences.Length)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: experience chrome is missing.");
            }
            if (ExperienceHeadings.Count != database.Experiences.Length)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: experience headings are missing.");
            }
            if (!ContainsExactly(CurrentPageCompleteSections, measuredSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: complete sections are missing.");
            }
            if (!ContainsExactly(CurrentPageSectionChrome, measuredSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: section chrome is missing.");
            }
            if (!ContainsExactly(FreshPageSectionChrome, measuredSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: section chrome is missing.");
            }
            var dynamicSections = measuredSections
                .Where(static section => section != Section.Languages)
                .ToArray();
            if (!ContainsExactly(CurrentPageSplitSectionStart, dynamicSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: split-section measurements are missing.");
            }
            if (!ContainsExactly(FreshPageSplitSectionStart, dynamicSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: split-section measurements are missing.");
            }
            if (SplitSectionEnd is null)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: split-section measurements are missing.");
            }
            if (FreshPageContinuation is null)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: split-section measurements are missing.");
            }
            var staticSections = measuredSections
                .Where(static section => section == Section.Languages)
                .ToArray();
            if (!ContainsExactly(CurrentPageExplicitStaticSections, staticSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: explicit static-section measurements are missing.");
            }
            if (!ContainsExactly(FreshPageExplicitStaticSections, staticSections))
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: explicit static-section measurements are missing.");
            }
            if (DocumentHeader is null)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: document chrome is missing.");
            }
            if (DocumentFooter is null)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: document chrome is missing.");
            }
            if (UsablePageHeight is null)
            {
                throw new CvMeasurementInvariantException(
                    "Incomplete measurement snapshot: usable page height is missing.");
            }

            foreach (var identified in database.EnumerateExperienceLists())
            {
                if (ExperienceChrome[identified.Id].ScaledPoints
                    < ExperienceHeadings[identified.Id].ScaledPoints)
                {
                    throw CvMeasurementInvariantException.ExperienceChromeSmallerThanHeading(identified.Value.Title);
                }
            }

            foreach (var section in measuredSections)
            {
                var currentChrome = CurrentPageSectionChrome[section].ScaledPoints;
                var freshChrome = FreshPageSectionChrome[section].ScaledPoints;
                var complete = CurrentPageCompleteSections[section].ScaledPoints;
                if (HasNegativeHeight(currentChrome, freshChrome, complete))
                {
                    throw CvMeasurementInvariantException.NegativeSectionHeights(section);
                }
                if (freshChrome < currentChrome)
                {
                    throw CvMeasurementInvariantException.ShorterFreshSectionWrapper(section);
                }
                if (HasNegativeDerivedFreshHeight(
                        complete: complete,
                        currentChrome: currentChrome,
                        freshChrome: freshChrome))
                {
                    throw CvMeasurementInvariantException.NegativeDerivedFreshPageHeight(section);
                }
                if (section == Section.Languages)
                {
                    var currentExplicitStatic =
                        CurrentPageExplicitStaticSections[section].ScaledPoints;
                    var freshExplicitStatic =
                        FreshPageExplicitStaticSections[section].ScaledPoints;
                    if (HasNegativeHeight(
                            currentExplicitStatic,
                            freshExplicitStatic))
                    {
                        throw CvMeasurementInvariantException.NegativeExplicitStaticSectionHeights(section);
                    }
                    if (freshExplicitStatic < currentExplicitStatic)
                    {
                        throw CvMeasurementInvariantException.ShorterFreshExplicitStaticSection(section);
                    }
                }
                else
                {
                    var currentStart = CurrentPageSplitSectionStart[section].ScaledPoints;
                    var freshStart = FreshPageSplitSectionStart[section].ScaledPoints;
                    if (HasNegativeHeight(currentStart, freshStart))
                    {
                        throw CvMeasurementInvariantException.NegativeSplitSectionStartHeights(section);
                    }
                    if (freshStart < currentStart)
                    {
                        throw CvMeasurementInvariantException.ShorterFreshSplitSectionStartForm(section);
                    }
                }
            }

            var splitSectionEnd = SplitSectionEnd.Value.ScaledPoints;
            var freshPageContinuation =
                FreshPageContinuation.Value.ScaledPoints;
            if (HasNegativeHeight(splitSectionEnd, freshPageContinuation))
            {
                throw new CvMeasurementInvariantException(
                    "Split-section ending and fresh-page continuation heights cannot be negative.");
            }
        }

        private static bool ContainsExactly(
            IReadOnlyDictionary<Section, LatexHeight> measurements,
            IReadOnlyCollection<Section> expectedSections)
        {
            if (measurements.Count != expectedSections.Count)
            {
                return false;
            }
            foreach (var section in expectedSections)
            {
                if (!measurements.ContainsKey(section))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool HasCollision(
            MeasurementWorkItem workItem,
            string renderedFragment,
            LatexMeasurementMode mode)
        {
            if (workItem.RenderedFragment != renderedFragment)
            {
                return true;
            }

            if (workItem.Mode != mode)
            {
                return true;
            }

            return false;
        }

        private static bool HasNegativeHeight(params long[] heights)
        {
            foreach (var height in heights)
            {
                if (height < 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasNegativeDerivedFreshHeight(
            long complete,
            long currentChrome,
            long freshChrome)
        {
            if (complete <= 0)
            {
                return false;
            }

            var freshHeight = checked(complete - currentChrome + freshChrome);
            if (freshHeight < 0)
            {
                return true;
            }

            return false;
        }
    }

    private sealed class MeasurementWorkItem(
        LatexMeasurementCacheKey key,
        string renderedFragment,
        LatexMeasurementMode mode)
    {
        public LatexMeasurementCacheKey Key { get; } = key;
        public string RenderedFragment { get; } = renderedFragment;
        public LatexMeasurementMode Mode { get; } = mode;
        public List<MeasurementDestination> Destinations { get; } = new();
    }

    private enum MeasurementDestinationKind
    {
        ExperienceItem,
        ExperienceHeading,
        ExperienceChrome,
        CompleteSection,
        CurrentPageSectionChrome,
        FreshPageSectionChrome,
        CurrentPageSplitSectionStart,
        FreshPageSplitSectionStart,
        SplitSectionEnd,
        FreshPageContinuation,
        CurrentPageExplicitStaticSection,
        FreshPageExplicitStaticSection,
        DocumentHeader,
        DocumentFooter,
        UsablePageHeight,
    }

    private readonly record struct MeasurementDestination(
        MeasurementDestinationKind Kind,
        ExperienceItemId ExperienceItemId,
        ExperienceListId ExperienceListId,
        Section Section)
    {
        public static MeasurementDestination ForExperienceItem(ExperienceItemId id)
            => new(MeasurementDestinationKind.ExperienceItem, id, default, default);

        public static MeasurementDestination ForExperienceHeading(ExperienceListId id)
            => new(MeasurementDestinationKind.ExperienceHeading, default, id, default);

        public static MeasurementDestination ForExperienceChrome(ExperienceListId id)
            => new(MeasurementDestinationKind.ExperienceChrome, default, id, default);

        public static MeasurementDestination ForCompleteSection(Section section)
            => new(MeasurementDestinationKind.CompleteSection, default, default, section);

        public static MeasurementDestination ForCurrentPageSectionChrome(Section section)
            => new(MeasurementDestinationKind.CurrentPageSectionChrome, default, default, section);

        public static MeasurementDestination ForFreshPageSectionChrome(Section section)
            => new(MeasurementDestinationKind.FreshPageSectionChrome, default, default, section);

        public static MeasurementDestination ForCurrentPageSplitSectionStart(Section section)
            => new(MeasurementDestinationKind.CurrentPageSplitSectionStart, default, default, section);

        public static MeasurementDestination ForFreshPageSplitSectionStart(Section section)
            => new(MeasurementDestinationKind.FreshPageSplitSectionStart, default, default, section);

        public static MeasurementDestination ForSplitSectionEnd()
            => new(MeasurementDestinationKind.SplitSectionEnd, default, default, default);

        public static MeasurementDestination ForFreshPageContinuation()
            => new(MeasurementDestinationKind.FreshPageContinuation, default, default, default);

        public static MeasurementDestination ForCurrentPageExplicitStaticSection(Section section)
            => new(MeasurementDestinationKind.CurrentPageExplicitStaticSection, default, default, section);

        public static MeasurementDestination ForFreshPageExplicitStaticSection(Section section)
            => new(MeasurementDestinationKind.FreshPageExplicitStaticSection, default, default, section);

        public static MeasurementDestination ForDocumentHeader()
            => new(MeasurementDestinationKind.DocumentHeader, default, default, default);

        public static MeasurementDestination ForDocumentFooter()
            => new(MeasurementDestinationKind.DocumentFooter, default, default, default);

        public static MeasurementDestination ForUsablePageHeight()
            => new(MeasurementDestinationKind.UsablePageHeight, default, default, default);
    }
}
