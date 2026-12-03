using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using FindJobHelper.Configuration;
using FindJobHelper.Core;

namespace FindJobHelper.CVGeneration;

public abstract class CvLayoutException : Exception
{
    protected CvLayoutException(string message)
        : base(message)
    {
    }

    protected CvLayoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

[SuppressMessage(
    category: "CodingRules",
    checkId: "CR1400",
    Justification = "Subclassed by CvMeasurementInvariantException; kept unsealed to preserve the public exception hierarchy.")]
public class CvMeasurementException : CvLayoutException
{
    public CvMeasurementException(string message)
        : base(message)
    {
    }

    public CvMeasurementException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    private protected CvMeasurementException(
        string message,
        string? line = null,
        string? correlationToken = null,
        string? missingCorrelations = null,
        int? resultCount = null,
        int? requestCount = null,
        LatexMeasurementKind? measurementKind = null,
        string? contentHash = null)
        : base(message)
    {
        Line = line;
        CorrelationToken = correlationToken;
        MissingCorrelations = missingCorrelations;
        ResultCount = resultCount;
        RequestCount = requestCount;
        MeasurementKind = measurementKind;
        ContentHash = contentHash;
    }

    public string? Line { get; }

    public string? CorrelationToken { get; }

    public string? MissingCorrelations { get; }

    public int? ResultCount { get; }

    public int? RequestCount { get; }

    internal LatexMeasurementKind? MeasurementKind { get; }

    public string? ContentHash { get; }

    internal static CvMeasurementException MalformedResultLine(string line)
    {
        var message = $"Malformed LaTeX measurement result line: '{line}'.";
        return new(message: message, line: line);
    }

    internal static CvMeasurementException MalformedResultField(string line)
    {
        var message = $"Malformed LaTeX measurement result field in '{line}'.";
        return new(message: message, line: line);
    }

    internal static CvMeasurementException UnknownCorrelation(string correlationToken)
    {
        var message = $"Unknown LaTeX measurement correlation '{correlationToken}'.";
        return new(message: message, correlationToken: correlationToken);
    }

    internal static CvMeasurementException DuplicateCorrelation(string correlationToken)
    {
        var message = $"Duplicate LaTeX measurement correlation '{correlationToken}'.";
        return new(message: message, correlationToken: correlationToken);
    }

    internal static CvMeasurementException MissingResults(string missingCorrelations)
    {
        var message = $"Missing LaTeX measurement results for: {missingCorrelations}.";
        return new(message: message, missingCorrelations: missingCorrelations);
    }

    internal static CvMeasurementException MalformedCorrelationToken(string line)
    {
        var message = $"Malformed correlation token in '{line}'.";
        return new(message: message, line: line);
    }

    internal static CvMeasurementException MalformedMetadata(string line)
    {
        var message = $"Malformed LaTeX measurement metadata in '{line}'.";
        return new(message: message, line: line);
    }

    internal static CvMeasurementException MetadataMismatch(string correlationToken)
    {
        var message = $"LaTeX measurement metadata mismatch for correlation '{correlationToken}'.";
        return new(message: message, correlationToken: correlationToken);
    }

    internal static CvMeasurementException InvalidHeight(string correlationToken)
    {
        var message = $"Invalid LaTeX measurement height for correlation '{correlationToken}'.";
        return new(message: message, correlationToken: correlationToken);
    }

    internal static CvMeasurementException ResultCountMismatch(int resultCount, int requestCount)
    {
        var message = $"The measurement runner returned {resultCount} results for {requestCount} requests.";
        return new(message: message, resultCount: resultCount, requestCount: requestCount);
    }

    internal static CvMeasurementException OmittedCorrelation(MeasurementCorrelationId correlationId)
    {
        var correlationToken = correlationId.ToString();
        var message = $"The measurement runner omitted correlation '{correlationToken}'.";
        return new(message: message, correlationToken: correlationToken);
    }

    internal static CvMeasurementException NegativeHeight(MeasurementCorrelationId correlationId)
    {
        var correlationToken = correlationId.ToString();
        var message = $"The measurement runner returned a negative height for '{correlationToken}'.";
        return new(message: message, correlationToken: correlationToken);
    }

    internal static CvMeasurementException HashCollision(LatexMeasurementKind kind, string contentHash)
    {
        var message = $"Hash collision detected for {kind} key '{contentHash}'.";
        return new(message: message, measurementKind: kind, contentHash: contentHash);
    }
}

public sealed class CvMeasurementInvariantException : CvMeasurementException
{
    public CvMeasurementInvariantException(string message)
        : base(message)
    {
    }

    private CvMeasurementInvariantException(
        string message,
        Section? section = null,
        string? experienceTitle = null,
        ExperienceItemId? experienceItemId = null,
        int? expectedItemCount = null,
        int? actualItemCount = null)
        : base(message)
    {
        Section = section;
        ExperienceTitle = experienceTitle;
        ExperienceItemId = experienceItemId;
        ExpectedItemCount = expectedItemCount;
        ActualItemCount = actualItemCount;
    }

    public Section? Section { get; }

    public string? ExperienceTitle { get; }

    public ExperienceItemId? ExperienceItemId { get; }

    public int? ExpectedItemCount { get; }

    public int? ActualItemCount { get; }

    internal static CvMeasurementInvariantException NegativeCurrentPageSectionHeight(Section section)
    {
        var message = $"Current-page height for section '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException NegativeDerivedFreshPageHeight(Section section)
    {
        var message = $"Derived fresh-page height for section '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException IncompleteExperienceItems(
        int expectedItemCount,
        int actualItemCount)
    {
        var message =
            $"Incomplete measurement snapshot: expected {expectedItemCount} experience items, found {actualItemCount}.";
        return new(
            message: message,
            expectedItemCount: expectedItemCount,
            actualItemCount: actualItemCount);
    }

    internal static CvMeasurementInvariantException NegativeExperienceHeights(RegularString experienceTitle)
    {
        var title = experienceTitle.Value;
        var message = $"Measured experience heights for '{title}' cannot be negative.";
        return new(message: message, experienceTitle: title);
    }

    internal static CvMeasurementInvariantException ExperienceChromeSmallerThanHeading(RegularString experienceTitle)
    {
        var title = experienceTitle.Value;
        var message = $"Measured experience chrome for '{title}' is smaller than its heading.";
        return new(message: message, experienceTitle: title);
    }

    internal static CvMeasurementInvariantException NegativeExperienceItemHeight(ExperienceItemId experienceItemId)
    {
        var message = $"Measured height for experience item '{experienceItemId}' cannot be negative.";
        return new(message: message, experienceItemId: experienceItemId);
    }

    internal static CvMeasurementInvariantException NegativeSectionChrome(Section section)
    {
        var message = $"Measured section chrome for '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException ShorterFreshSectionWrapper(Section section)
    {
        var message = $"Fresh-page wrapper for section '{section}' is shorter than its current-page wrapper.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException NegativeSplitSectionStart(Section section)
    {
        var message = $"Measured split-section start for '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException ShorterFreshSplitSectionStart(Section section)
    {
        var message = $"Fresh-page split-section start for '{section}' is shorter than its current-page form.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException NegativeCompleteSectionHeight(Section section)
    {
        var message = $"Measured complete height for section '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException NegativeSectionHeights(Section section)
    {
        var message = $"Measured heights for section '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException NegativeExplicitStaticSectionHeights(Section section)
    {
        var message = $"Measured explicit static-section heights for '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException ShorterFreshExplicitStaticSection(Section section)
    {
        var message = $"Fresh-page explicit static section '{section}' is shorter than its current-page form.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException NegativeSplitSectionStartHeights(Section section)
    {
        var message = $"Measured split-section start heights for '{section}' cannot be negative.";
        return new(message: message, section: section);
    }

    internal static CvMeasurementInvariantException ShorterFreshSplitSectionStartForm(Section section)
    {
        var message = $"Fresh-page split-section start for '{section}' is shorter than its current-page form.";
        return new(message: message, section: section);
    }
}

public sealed class FixedCvContentLayoutException : CvLayoutException
{
    public FixedCvContentLayoutException(string message)
        : base(message)
    {
    }

    private FixedCvContentLayoutException(
        string message,
        string layoutDescription,
        string failureMessage)
        : base(message)
    {
        LayoutDescription = layoutDescription;
        FailureMessage = failureMessage;
    }

    public string? LayoutDescription { get; }

    public string? FailureMessage { get; }

    internal static FixedCvContentLayoutException CannotSatisfy(
        string layoutDescription,
        string failureMessage)
    {
        var message = $"Fixed CV content cannot satisfy the {layoutDescription}: {failureMessage}";
        return new(
            message: message,
            layoutDescription: layoutDescription,
            failureMessage: failureMessage);
    }
}

public sealed class RequiredExperienceHeadingLayoutException : CvLayoutException
{
    public RequiredExperienceHeadingLayoutException(string heading, string rejectionReason)
        : base(FormatMessage(heading: heading, rejectionReason: rejectionReason))
    {
        Heading = heading;
        RejectionReason = rejectionReason;
    }

    public string Heading { get; }

    public string RejectionReason { get; }

    private static string FormatMessage(string heading, string rejectionReason)
    {
        var punctuation = rejectionReason.EndsWith(".", StringComparison.Ordinal)
            ? string.Empty
            : ".";
        return $"Required experience heading for '{heading}' could not be included because {rejectionReason}{punctuation}";
    }
}

public sealed class RequiredExperienceItemLayoutException : CvLayoutException
{
    public RequiredExperienceItemLayoutException(
        string experienceTitle,
        string itemText,
        string rejectionReason)
        : base(FormatMessage(experienceTitle: experienceTitle, itemText: itemText, rejectionReason: rejectionReason))
    {
        ExperienceTitle = experienceTitle;
        ItemText = itemText;
        RejectionReason = rejectionReason;
    }

    public string ExperienceTitle { get; }

    public string ItemText { get; }

    public string RejectionReason { get; }

    private static string FormatMessage(
        string experienceTitle,
        string itemText,
        string rejectionReason)
    {
        var punctuation = rejectionReason.EndsWith(".", StringComparison.Ordinal)
            ? string.Empty
            : ".";
        return $"Required experience item '{itemText}' from '{experienceTitle}' could not be included because {rejectionReason}{punctuation}";
    }
}

public sealed class CvSelectionCommitException : CvLayoutException
{
    public CvSelectionCommitException(string message)
        : base(message)
    {
    }

    private CvSelectionCommitException(
        string message,
        string layoutDescription,
        string failureMessage)
        : base(message)
    {
        LayoutDescription = layoutDescription;
        FailureMessage = failureMessage;
    }

    public string? LayoutDescription { get; }

    public string? FailureMessage { get; }

    internal static CvSelectionCommitException CommittedSelectionNoLongerFits(
        string layoutDescription,
        string failureMessage)
    {
        var message = $"Committed selection no longer satisfies the {layoutDescription}: {failureMessage}";
        return new(
            message: message,
            layoutDescription: layoutDescription,
            failureMessage: failureMessage);
    }

    internal static CvSelectionCommitException SelectedContentDoesNotFit(
        string layoutDescription,
        string failureMessage)
    {
        var message = $"Selected content does not fit the {layoutDescription}: {failureMessage}";
        return new(
            message: message,
            layoutDescription: layoutDescription,
            failureMessage: failureMessage);
    }
}

public sealed class PredictedPageCountMismatchException : CvLayoutException
{
    public PredictedPageCountMismatchException(int configuredPageCount, int predictedPageCount)
        : base(
            $"Configured pageCount {configuredPageCount}, but the selected CV is predicted to contain {predictedPageCount} page(s). The exact page count cannot be reached without inserting blank pages.")
    {
        ConfiguredPageCount = configuredPageCount;
        PredictedPageCount = predictedPageCount;
    }

    public int ConfiguredPageCount { get; }

    public int PredictedPageCount { get; }
}

public sealed class CvPageLayoutUnderfillException : CvLayoutException
{
    public CvPageLayoutUnderfillException(
        CvPageLayoutBlock block,
        int naturallyOccupiedPageCount)
        : base(FormatMessage(block, naturallyOccupiedPageCount))
    {
        ArgumentNullException.ThrowIfNull(block);
        if (naturallyOccupiedPageCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(naturallyOccupiedPageCount));
        }

        ConfiguredPages = block.ConfiguredPages;
        FirstPage = block.FirstPage;
        LastPage = block.LastPage;
        AssignedSections = block.Sections;
        RequiredPageCount = block.AllocatedPageCount;
        NaturallyOccupiedPageCount = naturallyOccupiedPageCount;
    }

    public string ConfiguredPages { get; }

    public int FirstPage { get; }

    public int LastPage { get; }

    public ImmutableArray<Section> AssignedSections { get; }

    public int RequiredPageCount { get; }

    public int NaturallyOccupiedPageCount { get; }

    private static string FormatMessage(
        CvPageLayoutBlock block,
        int naturallyOccupiedPageCount)
    {
        ArgumentNullException.ThrowIfNull(block);
        var sections = string.Join(
            ", ",
            block.Sections.Select(static section => section.ToDisplayString()));
        return $"Explicit layout block {block.ConfiguredPages} ({sections}) requires {block.AllocatedPageCount} page(s), but its selected section content naturally occupies {naturallyOccupiedPageCount} page(s). Explicit layouts are not padded with blank pages.";
    }
}

public abstract class CvLatexException : CvLayoutException
{
    protected CvLatexException(string message)
        : base(message)
    {
    }
}

public sealed class CvMetadataOverflowException : CvLatexException
{
    public const string ErrorMessage = "Left-side metadata must fit within its column.";

    public CvMetadataOverflowException()
        : base(ErrorMessage)
    {
    }
}

public sealed class CvSectionPageOverflowException : CvLatexException
{
    public CvSectionPageOverflowException(string? sectionLabel)
        : base(sectionLabel is null or ""
            ? "A CV section exceeds the usable height of a single page."
            : $"CV section '{sectionLabel}' exceeds the usable height of a single page.")
    {
        SectionLabel = sectionLabel;
    }

    public string? SectionLabel { get; }
}

public sealed class CvEventPageOverflowException : CvLatexException
{
    public CvEventPageOverflowException(
        string? sectionLabel,
        string? eventLabel)
        : base(sectionLabel is null or ""
            ? "A complete CV event exceeds the usable height of a fresh page."
            : eventLabel is null or ""
                ? $"A complete event in CV section '{sectionLabel}' exceeds the usable height of a fresh page."
                : $"CV event '{eventLabel}' in section '{sectionLabel}' exceeds the usable height of a fresh page.")
    {
        SectionLabel = sectionLabel;
        EventLabel = eventLabel;
    }

    public string? SectionLabel { get; }

    public string? EventLabel { get; }
}

public sealed class CvLatexCompilationException : CvLatexException
{
    public CvLatexCompilationException(string message)
        : base(message)
    {
    }
}

public sealed class RenderedPageCountUnavailableException : CvLatexException
{
    public RenderedPageCountUnavailableException(int configuredPageCount)
        : base(
            $"Configured pageCount {configuredPageCount}, but the LaTeX log does not contain a parseable rendered page count.")
    {
        ConfiguredPageCount = configuredPageCount;
    }

    public int ConfiguredPageCount { get; }
}

public sealed class RenderedPageCountMismatchException : CvLatexException
{
    public RenderedPageCountMismatchException(int configuredPageCount, int renderedPageCount)
        : base(
            $"Configured pageCount {configuredPageCount}, but the rendered PDF contains {renderedPageCount} pages")
    {
        ConfiguredPageCount = configuredPageCount;
        RenderedPageCount = renderedPageCount;
    }

    public int ConfiguredPageCount { get; }

    public int RenderedPageCount { get; }
}

public sealed class RenderedPageLayoutMismatchException : CvLatexException
{
    public RenderedPageLayoutMismatchException(string details)
        : base($"The rendered PDF does not match the explicit page layout: {details}")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(details);
        Details = details;
    }

    private RenderedPageLayoutMismatchException(
        string details,
        int? declaredPageCount = null,
        int? renderedPageCount = null,
        int? blockNumber = null,
        string? configuredPages = null,
        int? actualPage = null,
        int? declaredPage = null)
        : this(details)
    {
        DeclaredPageCount = declaredPageCount;
        RenderedPageCount = renderedPageCount;
        BlockNumber = blockNumber;
        ConfiguredPages = configuredPages;
        ActualPage = actualPage;
        DeclaredPage = declaredPage;
    }

    public string Details { get; }

    public int? DeclaredPageCount { get; }

    public int? RenderedPageCount { get; }

    public int? BlockNumber { get; }

    public string? ConfiguredPages { get; }

    public int? ActualPage { get; }

    public int? DeclaredPage { get; }

    internal static RenderedPageLayoutMismatchException PageCountMismatch(
        int declaredPageCount,
        int renderedPageCount)
    {
        var details =
            $"the layout declares {declaredPageCount} page(s), but the PDF contains {renderedPageCount} page(s).";
        return new(
            details: details,
            declaredPageCount: declaredPageCount,
            renderedPageCount: renderedPageCount);
    }

    internal static RenderedPageLayoutMismatchException MissingBlockStartMarker(
        int blockNumber,
        string configuredPages)
    {
        var details = $"the start marker for block {blockNumber} ({configuredPages}) is missing.";
        return new(
            details: details,
            blockNumber: blockNumber,
            configuredPages: configuredPages);
    }

    internal static RenderedPageLayoutMismatchException BlockStartPageMismatch(
        int blockNumber,
        int actualPage,
        int declaredPage)
    {
        var details =
            $"block {blockNumber} starts on physical page {actualPage}, not declared page {declaredPage}.";
        return new(
            details: details,
            blockNumber: blockNumber,
            actualPage: actualPage,
            declaredPage: declaredPage);
    }

    internal static RenderedPageLayoutMismatchException MissingBlockEndMarker(
        int blockNumber,
        string configuredPages)
    {
        var details = $"the end marker for block {blockNumber} ({configuredPages}) is missing.";
        return new(
            details: details,
            blockNumber: blockNumber,
            configuredPages: configuredPages);
    }

    internal static RenderedPageLayoutMismatchException BlockEndPageMismatch(
        int blockNumber,
        int actualPage,
        int declaredPage)
    {
        var details =
            $"block {blockNumber} ends on physical page {actualPage}, not declared page {declaredPage}.";
        return new(
            details: details,
            blockNumber: blockNumber,
            actualPage: actualPage,
            declaredPage: declaredPage);
    }

    internal static RenderedPageLayoutMismatchException FooterPageMismatch(
        int actualPage,
        int declaredPage)
    {
        var details =
            $"the footer is on physical page {actualPage}, not final declared page {declaredPage}.";
        return new(
            details: details,
            actualPage: actualPage,
            declaredPage: declaredPage);
    }
}

public sealed class CvPdfNotProducedException : CvLatexException
{
    public CvPdfNotProducedException()
        : base("LaTeX completed without creating a PDF.")
    {
    }
}
