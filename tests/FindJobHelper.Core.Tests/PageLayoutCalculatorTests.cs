using FindJobHelper.Configuration;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class PageLayoutCalculatorTests
{
    [Fact]
    public void SectionThatDoesNotFitRemainderMovesIntactToSecondPage()
    {
        var workSection = SectionHeights(Section.WorkExperience, currentPageHeight: 50, freshPageHeight: 55);
        var result = Calculate(
            pageHeight: 100,
            header: 60,
            footer: 0,
            workSection);

        Assert.True(result.Fits);
        Assert.Equal(expected: 2, actual: result.PageCount);
        var placement = Assert.Single(result.Placements);
        Assert.Equal(expected: 2, actual: placement.PageNumber);
        Assert.True(placement.UsesFreshPageRepresentation);
        Assert.Equal(expected: 55, actual: placement.Height.ScaledPoints);
    }

    [Fact]
    public void HeaderIsChargedOnlyOnPageOneAndFooterFollowsFinalSection()
    {
        var workSection = SectionHeights(Section.WorkExperience, currentPageHeight: 30, freshPageHeight: 35);
        var projectsSection = SectionHeights(Section.PersonalProjects, currentPageHeight: 55, freshPageHeight: 60);
        var result = Calculate(
            pageHeight: 100,
            header: 80,
            footer: 10,
            workSection,
            projectsSection);

        Assert.True(result.Fits);
        Assert.Equal(expected: 2, actual: result.PageCount);
        Assert.Equal(
            expected: new[] { (2, true), (2, false) },
            actual: result.Placements.Select(static placement =>
                (placement.PageNumber, placement.UsesFreshPageRepresentation)));
        Assert.Equal(expected: 2, actual: result.FooterPageNumber);
    }

    [Fact]
    public void FooterStartsAnotherPageWhenItDoesNotFitAfterFinalSection()
    {
        var workSection = SectionHeights(Section.WorkExperience, currentPageHeight: 60, freshPageHeight: 65);
        var result = Calculate(
            pageHeight: 100,
            header: 20,
            footer: 25,
            workSection);

        Assert.True(result.Fits);
        Assert.Equal(expected: 2, actual: result.PageCount);
        Assert.Equal(expected: 2, actual: result.FooterPageNumber);
    }

    [Fact]
    public void OrderedSectionsPackAcrossThreePagesWithoutReordering()
    {
        var workSection = SectionHeights(Section.WorkExperience, currentPageHeight: 65, freshPageHeight: 70);
        var projectsSection = SectionHeights(Section.PersonalProjects, currentPageHeight: 40, freshPageHeight: 45);
        var educationSection = SectionHeights(Section.Education, currentPageHeight: 50, freshPageHeight: 55);
        var languagesSection = SectionHeights(Section.Languages, currentPageHeight: 40, freshPageHeight: 45);
        var result = Calculate(
            pageHeight: 100,
            header: 30,
            footer: 5,
            workSection,
            projectsSection,
            educationSection,
            languagesSection);

        Assert.True(result.Fits);
        Assert.Equal(expected: 3, actual: result.PageCount);
        Assert.Equal(
            expected: new[]
            {
                Section.WorkExperience,
                Section.PersonalProjects,
                Section.Education,
                Section.Languages,
            },
            actual: result.Placements.Select(static placement => placement.Section));
        Assert.Equal(expected: new[] { 1, 2, 2, 3 }, actual: result.Placements.Select(static x => x.PageNumber));
    }

    [Fact]
    public void FreshPageSectionOverUsableHeightIsRejectedEvenWhenCurrentFormFits()
    {
        var workSection = SectionHeights(Section.WorkExperience, currentPageHeight: 90, freshPageHeight: 101);
        var result = Calculate(
            pageHeight: 100,
            header: 0,
            footer: 0,
            workSection);

        Assert.False(result.Fits);
        Assert.Equal(expected: PageLayoutFailureKind.SectionOverflow, actual: result.Failure!.Kind);
        Assert.Equal(expected: Section.WorkExperience, actual: result.Failure.Section);
    }

    [Fact]
    public void ConfiguredPageCapRejectsLayoutThatNeedsAnotherPage()
    {
        var usablePageHeight = new LatexHeight(100);
        var workSection = SectionHeights(Section.WorkExperience, currentPageHeight: 80, freshPageHeight: 85);
        var educationSection = SectionHeights(Section.Education, currentPageHeight: 30, freshPageHeight: 35);
        var result = PageLayoutCalculator.Calculate(
            usablePageHeight: usablePageHeight,
            documentHeaderHeight: LatexHeight.Zero,
            documentFooterHeight: LatexHeight.Zero,
            [workSection, educationSection],
            pageCount: CvPageCount.OnePage);

        Assert.False(result.Fits);
        Assert.Equal(expected: PageLayoutFailureKind.PageCountExceeded, actual: result.Failure!.Kind);
    }

    private static PageLayoutSection SectionHeights(
        Section section,
        long currentPageHeight,
        long freshPageHeight)
    {
        var currentHeight = new LatexHeight(currentPageHeight);
        var freshHeight = new LatexHeight(freshPageHeight);
        return new(section, CurrentPageHeight: currentHeight, FreshPageHeight: freshHeight);
    }

    private static PageLayoutResult Calculate(
        long pageHeight,
        long header,
        long footer,
        params PageLayoutSection[] sections)
    {
        var usablePageHeight = new LatexHeight(pageHeight);
        var documentHeaderHeight = new LatexHeight(header);
        var documentFooterHeight = new LatexHeight(footer);
        return PageLayoutCalculator.Calculate(
            usablePageHeight: usablePageHeight,
            documentHeaderHeight: documentHeaderHeight,
            documentFooterHeight: documentFooterHeight,
            sections);
    }
}
