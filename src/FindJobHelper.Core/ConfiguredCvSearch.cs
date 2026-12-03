using System.Collections.Immutable;
using FindJobHelper.Configuration;
using FindJobHelper.Core.Helper;
using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core;

public sealed record ConfiguredCvSearch(
    ExperienceSearch Search,
    CvExperienceSectionBindings Sections,
    ImmutableArray<RegularString> Skills,
    ImmutableArray<RegularString> Technologies,
    ImmutableArray<Section> SectionOrder,
    CvPageCount PageCount,
    CvPageLayout? PageLayout)
{
    public SearchResult Run(
        ExperienceDatabase database,
        CvMeasurementSnapshot measurements,
        IProgressReporter progress)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(measurements);
        ArgumentNullException.ThrowIfNull(progress);

        var admissionPolicy = new PageLayoutSelectionAdmissionPolicy(
            database,
            measurements,
            Sections,
            SectionOrder,
            PageCount,
            PageLayout);
        var result = Search.Run(database, admissionPolicy, progress);
        if (PageLayout is null)
        {
            admissionPolicy.RequireExactPageCount();
        }
        else
        {
            admissionPolicy.RequireCompletePageLayout();
        }

        return result;
    }

    public ExperienceSelectionTrace RunTrace(
        ExperienceDatabase database,
        CvMeasurementSnapshot measurements,
        IProgressReporter progress)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(measurements);
        ArgumentNullException.ThrowIfNull(progress);

        PageLayoutSelectionAdmissionPolicy admissionPolicy;
        try
        {
            admissionPolicy = new PageLayoutSelectionAdmissionPolicy(
                database,
                measurements,
                Sections,
                SectionOrder,
                PageCount,
                PageLayout);
        }
        catch (CvLayoutException ex)
        {
            return Search.RunAbortedLayoutTrace(
                database: database,
                layoutError: ex.Message,
                progress: progress);
        }

        var execution = Search.RunForTrace(
            database: database,
            admissionPolicy: admissionPolicy,
            progress: progress);
        var layoutValidationError = execution.LayoutError;
        if (layoutValidationError is null)
        {
            try
            {
                if (PageLayout is null)
                {
                    admissionPolicy.RequireExactPageCount();
                }
                else
                {
                    admissionPolicy.RequireCompletePageLayout();
                }
            }
            catch (CvLayoutException ex)
            {
                layoutValidationError = ex.Message;
            }
        }

        return execution.Trace with
        {
            LayoutEvaluated = true,
            LayoutValidationError = layoutValidationError,
        };
    }

    public ExperienceSelectionTrace RunTraceWithoutLayout(
        ExperienceDatabase database,
        IProgressReporter progress)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(progress);

        var result = Search.Run(database.Experiences, progress);
        return result.Trace;
    }
}
