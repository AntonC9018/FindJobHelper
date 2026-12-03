using FindJobHelper.Core;
using FindJobHelper.CVGeneration;

namespace ProviderFixtures.SyntheticProvider;

public static class ExperienceDatabaseFactory
{
    public static ExperienceDatabase Create(SyntheticTags tags)
    {
        var builder = new ExperienceDatabaseBuilder();
        var exampleCompany = builder.Place("Example Company");
        var exampleUniversity = builder.Place("Example University");
        var personal = builder.Place(Place.Personal);

        builder.Job(job =>
        {
            job.Title("Example Software Engineer");
            job.Place(exampleCompany);
            var start = new OptionalDateParts(Year: 2022, Month: 1);
            var end = new OptionalDateParts(Year: 2024, Month: 12);
            var dateRange = DateRange.Completed(start: start, end: end);
            job.DateRange(dateRange);
            job.Item(item =>
            {
                item.Text($"Built a fictional .NET service for example users.");
                item.Tag(tags.DotNet, 10);
            });
            job.Item(item =>
            {
                item.Text($"Added deterministic automated tests.");
                item.Tag(tags.Testing, 8);
            });
        });

        builder.Job(job =>
        {
            job.Title("Example Documentation Engineer");
            job.Place(exampleCompany);
            var start = new OptionalDateParts(Year: 2020, Month: 1);
            var end = new OptionalDateParts(Year: 2021, Month: 12);
            var dateRange = DateRange.Completed(start: start, end: end);
            job.DateRange(dateRange);
            job.Item(item =>
            {
                item.Text($"Maintained fictional documentation for example readers.");
                item.Tag(tags.Documentation, 6);
            });
        });

        builder.PersonalProject(project =>
        {
            project.Title("Example Portfolio Project");
            project.Place(personal);
            var start = new OptionalDateParts(Year: 2025, Month: 1);
            var dateRange = DateRange.Ongoing(start);
            project.DateRange(dateRange);
            project.Item(item =>
            {
                item.Text($"Documented a fictional public sample.");
                item.Tag(tags.Documentation, 7);
            });
        });

        builder.BachelorsDegree(degree =>
        {
            degree.Title("Example Computer Science Degree");
            degree.Place(exampleUniversity);
            var start = new OptionalDateParts(Year: 2018, Month: 9);
            var end = new OptionalDateParts(Year: 2022, Month: 6);
            var dateRange = DateRange.Completed(start: start, end: end);
            degree.DateRange(dateRange);
            degree.Item(item =>
            {
                item.Text($"Studied software engineering with fictional coursework.");
                item.Tag(tags.DotNet, 4);
            });
        });

        return builder.Build();
    }
}
