using System.Text.RegularExpressions;
using FindJobHelper.CVGeneration;
using UglyToad.PdfPig;

namespace FindJobHelper.Core.Tests;

public sealed partial class GeneratedPdfFontTests
{
    private static readonly LatexFontRoleArray<string> Sentinels = new(
        main: "MAINROLESENTINEL",
        sans: "SANSROLESENTINEL",
        monospace: "MONOROLESENTINEL");

    [Fact]
    public async Task GeneratedPdf_EmbedsEachConfiguredFontForItsFamilyRole()
    {
        using var fixture = new GeneratedPdfFixture();
        var mainFamily = new LatexFontFamilyName("Liberation Sans");
        var sansFamily = new LatexFontFamilyName("Liberation Serif");
        var monospaceFamily = new LatexFontFamilyName("Liberation Mono");
        var families = new LatexFontRoleArray<LatexFontFamilyName>(
            main: mainFamily,
            sans: sansFamily,
            monospace: monospaceFamily);
        var fonts = new LatexFontOptions(
            families: families,
            scales: LatexFontOptions.Default.Scales);

        var reporters = new LatexProgressReporters(
            Tex: NoOpProgressReporter.Instance,
            Pdf: NoOpProgressReporter.Instance);
        var result = await CvTemplate.Generate(new()
        {
            TemplatePath = fixture.TemplatePath,
            OutputDirectory = fixture.OutputDirectory,
            Model = CreateEmptyModel(),
            FontOptions = fonts,
            CancellationToken = CancellationToken.None,
        }, reporters);

        var artifacts = Assert.IsType<GeneratedCvArtifacts>(result);
        using var document = PdfDocument.Open(artifacts.PdfPath);
        var words = document.GetPages()
            .SelectMany(static page => page.GetWords())
            .ToArray();

        foreach (var role in LatexFontRoles.All)
        {
            AssertSentinelUsesFont(words, Sentinels[role], fonts[role]);
        }
    }

    private static void AssertSentinelUsesFont(
        IEnumerable<UglyToad.PdfPig.Content.Word> words,
        string sentinel,
        LatexFontFamilyName expectedFont)
    {
        var word = Assert.Single(words, word => word.Text == sentinel);
        var observedFonts = word.Letters
            .Select(static letter => NormalizeEmbeddedFontName(
                Assert.IsType<string>(letter.FontName)))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var expectedFontName = NormalizeEmbeddedFontName(expectedFont.Value);
        var observedFontName = Assert.Single(observedFonts);
        Assert.Equal(expected: expectedFontName, actual: observedFontName);
    }

    private static string NormalizeEmbeddedFontName(string name)
    {
        var prefixRegex = SubsetPrefix();
        var withoutSubsetPrefix = prefixRegex.Replace(input: name, replacement: string.Empty);
        var withoutEncodingSuffix = withoutSubsetPrefix;
        if (withoutSubsetPrefix.EndsWith("-Identity-H", StringComparison.Ordinal))
        {
            withoutEncodingSuffix = withoutSubsetPrefix[..^"-Identity-H".Length];
        }

        var withoutSpaces = withoutEncodingSuffix.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (withoutSpaces == "LMMono10-Regular")
        {
            return "LatinModernMono";
        }

        return withoutSpaces;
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

    [GeneratedRegex(@"^[A-Z]{6}\+")]
    private static partial Regex SubsetPrefix();

    private sealed class GeneratedPdfFixture : IDisposable
    {
        private readonly string _directory;

        public string OutputDirectory => Path.Combine(_directory, "output");
        public string TemplatePath => Path.Combine(_directory, "font-role-test.tex");

        public GeneratedPdfFixture()
        {
            var directoryName = $"fjh-pdf-fonts-{Guid.NewGuid():N}";
            _directory = Path.Combine(Path.GetTempPath(), directoryName);
            Directory.CreateDirectory(_directory);
            var assemblyDirectory = Path.GetDirectoryName(typeof(CvTemplate).Assembly.Location)!;
            var productionTemplatePath = Path.Combine(
                    assemblyDirectory,
                    "data",
                    "cv_template_config.tex")
                .Replace('\\', '/');
            var sentinelContent = string.Join('\n', LatexFontRoles.All.Select(role =>
                $"  {{\\{LatexFontRoles.FamilyCommands[role]} {Sentinels[role]}\\par}}%"));
            File.WriteAllText(
                path: TemplatePath,
                contents: $$"""
                \input{{{productionTemplatePath}}}
                \AtBeginDocument{%
                {{sentinelContent}}
                }
                """);
        }

        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }
}
