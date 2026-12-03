using System.Globalization;
using System.Text;
using CliWrap;

namespace FindJobHelper.CVGeneration;

internal sealed record LatexMeasurementRequest(
    MeasurementCorrelationId CorrelationId,
    LatexMeasurementCacheKey CacheKey,
    string RenderedFragment,
    LatexMeasurementMode Mode);

internal interface ILatexMeasurementRunResult;

internal sealed record SuccessfulLatexMeasurementRun(
    IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> Measurements) : ILatexMeasurementRunResult;

internal readonly record struct LatexMeasurementRunRequest(
    string TemplatePath,
    IReadOnlyList<LatexMeasurementRequest> Requests,
    LatexFontOptions FontOptions,
    LatexExecutionOptions Options);

internal interface ILatexMeasurementRunner
{
    Task<ILatexMeasurementRunResult> MeasureAsync(
        LatexMeasurementRunRequest request,
        IProgressReporter progress,
        CancellationToken cancellationToken);
}

internal sealed class XeLatexMeasurementRunner : ILatexMeasurementRunner
{
    private readonly LatexExecutablePaths _executables;
    private readonly Func<string> _workingDirectoryFactory;

    internal XeLatexMeasurementRunner(
        LatexExecutablePaths executables,
        Func<string> workingDirectoryFactory)
    {
        ArgumentNullException.ThrowIfNull(executables);
        ArgumentNullException.ThrowIfNull(workingDirectoryFactory);
        _executables = executables;
        _workingDirectoryFactory = workingDirectoryFactory;
    }

    public async Task<ILatexMeasurementRunResult> MeasureAsync(
        LatexMeasurementRunRequest request,
        IProgressReporter progress,
        CancellationToken cancellationToken)
    {
        var templatePath = request.TemplatePath;
        var requests = request.Requests;
        var fontOptions = request.FontOptions;
        var options = request.Options;
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(fontOptions);
        ArgumentNullException.ThrowIfNull(options);
        progress.Report(new(
            CompletedWorkUnits: 0,
            TotalWorkUnits: requests.Count,
            Detail: "Computing heights — running XeLaTeX measurements"));
        if (requests.Count == 0)
        {
            return new SuccessfulLatexMeasurementRun(
                new Dictionary<MeasurementCorrelationId, LatexHeight>());
        }

        var workingDirectory = _workingDirectoryFactory();
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        Directory.CreateDirectory(workingDirectory);
        var retainWorkingDirectory = false;
        const string texFileName = "measurement.tex";
        const string resultFileName = "measurement-results.txt";
        try
        {
            var source = LatexMeasurementDocument.Generate(templatePath: templatePath, resultFileName: resultFileName, requests, fontOptions);
            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            var texFilePath = Path.Combine(workingDirectory, texFileName);
            await File.WriteAllTextAsync(
                path: texFilePath,
                contents: source,
                encoding,
                cancellationToken);

            var standardOutput = new StringBuilder();
            var standardError = new StringBuilder();
            var progressParser = new LatexMeasurementCompletionParser(
                requests,
                progress);
            var outputTarget = PipeTarget.ToStringBuilder(standardOutput);
            var progressTarget = PipeTarget.ToDelegate(progressParser.ParseLine);
            var mergedOutputTarget = PipeTarget.Merge(outputTarget, progressTarget);
            var errorTarget = PipeTarget.ToStringBuilder(standardError);
            CommandResult result;
            try
            {
                result = await Cli.Wrap(_executables.XeLatex)
                    .DisableOutputWrapping()
                    .WithArguments([
                        .. LatexProcessEnvironment.XeLatexArguments,
                        "-interaction=nonstopmode",
                        "-halt-on-error",
                        "-file-line-error",
                        texFileName,
                    ])
                    .WithWorkingDirectory(workingDirectory)
                    .WithValidation(CommandResultValidation.None)
                    .WithStandardOutputPipe(mergedOutputTarget)
                    .WithStandardErrorPipe(errorTarget)
                    .ExecuteAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                var incomplete = LatexFailureClassifier.ClassifyLaunchFailure(
                    executableName: Path.GetFileName(_executables.XeLatex),
                    LatexExecutionPhase.HeightMeasurement,
                    exception,
                    diagnosticDirectory: workingDirectory,
                    options);
                if (incomplete is not null)
                {
                    return Retain(incomplete);
                }

                var failure = new LatexCompilationFailure(
                    LatexExecutionPhase.HeightMeasurement,
                    Diagnostic: exception.Message,
                    DiagnosticDirectory: workingDirectory,
                    null,
                    options);
                return Retain(failure);
            }
            if (!result.IsSuccess)
            {
                var output = $"{standardError}{Environment.NewLine}{standardOutput}";
                var latexLogPath = Path.Combine(workingDirectory, "measurement.log");
                var latexLog = File.Exists(latexLogPath)
                    ? await File.ReadAllTextAsync(latexLogPath, cancellationToken)
                    : output;
                var incomplete = LatexFailureClassifier.ClassifyLog(
                    log: latexLog,
                    LatexExecutionPhase.HeightMeasurement,
                    diagnosticDirectory: workingDirectory,
                    options);
                if (incomplete is not null)
                {
                    return Retain(incomplete);
                }
                if (CvLatexErrors.ContainsMetadataLeftOverflowMarker(latexLog))
                {
                    return Retain(new MetadataOverflowFailure());
                }
                var diagnostic = LatexFailureClassifier.FirstDiagnostic(
                    log: latexLog,
                    fallback: $"XeLaTeX exited with code {result.ExitCode}.");
                var compilationFailure = new LatexCompilationFailure(
                    LatexExecutionPhase.HeightMeasurement,
                    Diagnostic: diagnostic,
                    DiagnosticDirectory: workingDirectory,
                    result.ExitCode,
                    options);
                return Retain(compilationFailure);
            }

            var resultPath = Path.Combine(workingDirectory, resultFileName);
            if (!File.Exists(resultPath))
            {
                return Retain(new MeasurementDataFailure(
                    Diagnostic: "XeLaTeX completed without producing the height result file.",
                    DiagnosticDirectory: workingDirectory));
            }

            var lines = await File.ReadAllLinesAsync(resultPath, cancellationToken);
            IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> parsed;
            try
            {
                parsed = LatexMeasurementResultParser.ParseAndValidate(lines, requests);
            }
            catch (CvMeasurementException exception)
            {
                return Retain(new MeasurementDataFailure(Diagnostic: exception.Message, DiagnosticDirectory: workingDirectory));
            }
            progressParser.CompleteMissingMeasurements();
            return new SuccessfulLatexMeasurementRun(parsed);
        }
        finally
        {
            try
            {
                if (!retainWorkingDirectory)
                {
                    Directory.Delete(workingDirectory, recursive: true);
                }
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        ILatexMeasurementRunResult Retain(ILatexMeasurementRunResult failure)
        {
            retainWorkingDirectory = true;
            return failure;
        }
    }
}

internal sealed class XeLatexMeasurementRunnerBuilder
{
    private LatexExecutablePaths _executables = LatexExecutablePaths.FromPath;
    private Func<string> _workingDirectoryFactory = CreateDefaultWorkingDirectory;

    private static string CreateDefaultWorkingDirectory()
    {
        var tempRoot = Path.GetTempPath();
        var directoryName = $"FindJobHelper-measurement-{Guid.NewGuid():N}";
        return Path.Combine(tempRoot, directoryName);
    }

    public XeLatexMeasurementRunnerBuilder WithExecutables(LatexExecutablePaths executables)
    {
        ArgumentNullException.ThrowIfNull(executables);
        _executables = executables;
        return this;
    }

    internal XeLatexMeasurementRunnerBuilder WithWorkingDirectoryFactory(
        Func<string> workingDirectoryFactory)
    {
        ArgumentNullException.ThrowIfNull(workingDirectoryFactory);
        _workingDirectoryFactory = workingDirectoryFactory;
        return this;
    }

    public XeLatexMeasurementRunner Build()
    {
        return new(
            _executables,
            _workingDirectoryFactory);
    }
}

internal sealed class LatexMeasurementCompletionParser
{
    private readonly object _sync = new();
    private readonly IReadOnlyList<LatexMeasurementRequest> _requests;
    private readonly HashSet<MeasurementCorrelationId> _expected;
    private readonly HashSet<MeasurementCorrelationId> _completed = [];
    private readonly IProgressReporter _progress;

    public LatexMeasurementCompletionParser(
        IReadOnlyList<LatexMeasurementRequest> requests,
        IProgressReporter progress)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(progress);

        _requests = requests;
        _expected = requests
            .Select(static request => request.CorrelationId)
            .ToHashSet();
        _progress = progress;
    }

    public void ParseLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (!TryParseCompletedMeasurementMarker(line, out var marker))
        {
            return;
        }

        var correlationId = new MeasurementCorrelationId(marker.Id.Value);
        Complete(correlationId);

        static bool TryParseCompletedMeasurementMarker(
            string line,
            out LatexProgressMarker marker)
        {
            if (!LatexProgressMarkerProtocol.TryParse(line, out marker))
            {
                return false;
            }
            if (marker.Event != LatexProgressMarkerEvent.Completed)
            {
                return false;
            }

            if (marker.Id.Category == LatexProgressMarkerCategory.Measurement)
            {
                return true;
            }

            return false;
        }
    }

    public void CompleteMissingMeasurements()
    {
        foreach (var request in _requests)
        {
            Complete(request.CorrelationId);
        }
    }

    private void Complete(MeasurementCorrelationId correlationId)
    {
        lock (_sync)
        {
            if (!_expected.Contains(correlationId))
            {
                return;
            }
            if (!_completed.Add(correlationId))
            {
                return;
            }

            _progress.Report(new(
                CompletedWorkUnits: _completed.Count,
                TotalWorkUnits: _requests.Count,
                Detail: "Computing heights — XeLaTeX measurement completed"));
        }
    }
}

internal static class LatexMeasurementDocument
{
    public static string Generate(
        string templatePath,
        string resultFileName,
        IReadOnlyList<LatexMeasurementRequest> requests,
        LatexFontOptions fontOptions)
    {
        ArgumentNullException.ThrowIfNull(fontOptions);
        var normalizedTemplatePath = templatePath.Replace('\\', '/');
        var source = new StringBuilder();
        source.Append("\\input{")
            .Append(normalizedTemplatePath)
            .AppendLine("}");
        source.AppendLine(LatexFontConfigurationRenderer.Render(fontOptions));
        source.AppendLine(@"\begin{document}");
        source.AppendLine(@"\pagestyle{fancy}");
        source.AppendLine(@"\newwrite\fjhmeasurementresults");
        source.AppendLine(@"\newcount\fjhmeasurementpage");
        source.AppendLine(@"\newdimen\fjhmeasurementpagetotal");
        source.Append("\\immediate\\openout\\fjhmeasurementresults=")
            .AppendLine(resultFileName);

        foreach (var request in requests)
        {
            if (request.Mode is LatexMeasurementMode.DocumentHeader or LatexMeasurementMode.PageStart)
            {
                source.AppendLine($$"""
                    \clearpage
                    \begingroup
                    \fjhmeasurementpagetotal=\pagetotal
                    {{request.RenderedFragment}}
                    \par
                    % A zero-height box makes TeX account for pending vertical
                    % glue without adding an assumed measurement correction.
                    \nointerlineskip\vbox{}
                    \dimen0=\dimexpr\pagetotal-\fjhmeasurementpagetotal\relax
                    \setbox\cvmeasurementbox=\vbox to \dimen0{\vfil}
                    \immediate\write\fjhmeasurementresults{FJH1|corr={{request.CorrelationId}}|rule={{request.CacheKey.RuleVersion.ToString(CultureInfo.InvariantCulture)}}|kind={{request.CacheKey.Kind}}|sha256={{request.CacheKey.ContentHash}}|height-sp=\number\dimexpr\ht\cvmeasurementbox+\dp\cvmeasurementbox\relax}
                    {{LatexProgressMarkerProtocol.RenderTypeout(
                        LatexProgressMarkerEvent.Completed,
                        request.CorrelationId.ProgressMarkerId)}}
                    \endgroup
                    \clearpage
                    """);
                continue;
            }

            var setBoxCommand = request.Mode switch
            {
                LatexMeasurementMode.Box => @"\cvsetmeasurementbox",
                LatexMeasurementMode.FlowBlock => @"\cvsetmeasurementsectionbox",
                LatexMeasurementMode.FreshPageFlowBlock => @"\cvsetmeasurementfreshsectionbox",
                LatexMeasurementMode.SectionChrome => @"\cvsetmeasurementsectionchromebox",
                LatexMeasurementMode.FreshPageSectionChrome => @"\cvsetmeasurementfreshsectionchromebox",
                LatexMeasurementMode.SplitSectionStart => @"\cvsetmeasurementsplitsectionstartbox",
                LatexMeasurementMode.FreshPageSplitSectionStart => @"\cvsetmeasurementfreshsplitsectionstartbox",
                LatexMeasurementMode.SplitSectionEnd => @"\cvsetmeasurementsplitsectionendbox",
                LatexMeasurementMode.FreshPageContinuation => @"\cvsetmeasurementfreshcontinuationbox",
                LatexMeasurementMode.ExperienceItemMarginal => @"\cvsetmeasurementitembox",
                LatexMeasurementMode.ExperienceChromeWithoutPermanentItems => @"\cvsetmeasurementexperiencechromebox",
                _ => throw new ArgumentOutOfRangeException(nameof(request.Mode), request.Mode, null),
            };
            source.AppendLine($$"""
                \begingroup
                \fjhmeasurementpage=\value{page}
                \fjhmeasurementpagetotal=\pagetotal
                {{setBoxCommand}}{
                {{request.RenderedFragment}}
                }
                \ifnum\value{page}=\fjhmeasurementpage\else\errmessage{FJH measurement changed page counter}\fi
                \ifdim\pagetotal=\fjhmeasurementpagetotal\else\errmessage{FJH measurement changed pagetotal}\fi
                \immediate\write\fjhmeasurementresults{FJH1|corr={{request.CorrelationId}}|rule={{request.CacheKey.RuleVersion.ToString(CultureInfo.InvariantCulture)}}|kind={{request.CacheKey.Kind}}|sha256={{request.CacheKey.ContentHash}}|height-sp=\number\dimexpr\ht\cvmeasurementbox+\dp\cvmeasurementbox\relax}
                {{LatexProgressMarkerProtocol.RenderTypeout(
                    LatexProgressMarkerEvent.Completed,
                    request.CorrelationId.ProgressMarkerId)}}
                \endgroup
                """);
        }

        source.AppendLine(@"\immediate\closeout\fjhmeasurementresults");
        source.AppendLine(@"\end{document}");
        return source.ToString();
    }
}

internal static class LatexMeasurementResultParser
{
    public static IReadOnlyDictionary<MeasurementCorrelationId, LatexHeight> ParseAndValidate(
        IEnumerable<string> lines,
        IReadOnlyList<LatexMeasurementRequest> requests)
    {
        var expected = requests.ToDictionary(
            keySelector: static request => request.CorrelationId,
            elementSelector: static request => request);
        var results = new Dictionary<MeasurementCorrelationId, LatexHeight>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = line.Split('|');
            if (fields.Length != 6)
            {
                throw CvMeasurementException.MalformedResultLine(line);
            }
            if (fields[0] != "FJH1")
            {
                throw CvMeasurementException.MalformedResultLine(line);
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 1; i < fields.Length; i++)
            {
                var equals = fields[i].IndexOf('=');
                if (equals <= 0)
                {
                    throw CvMeasurementException.MalformedResultField(line);
                }
                var key = fields[i][..equals];
                var fieldValue = fields[i][(equals + 1)..];
                if (!values.TryAdd(key, fieldValue))
                {
                    throw CvMeasurementException.MalformedResultField(line);
                }
            }

            RequireKeys(values, line, "corr", "rule", "kind", "sha256", "height-sp");
            var correlationToken = values["corr"];
            var correlation = ParseCorrelation(value: correlationToken, line: line);
            if (!expected.TryGetValue(correlation, out var request))
            {
                throw CvMeasurementException.UnknownCorrelation(correlationToken);
            }
            if (results.ContainsKey(correlation))
            {
                throw CvMeasurementException.DuplicateCorrelation(correlationToken);
            }

            ValidateMetadata(values, request);
            var height = ParseHeight(values);
            var latexHeight = new LatexHeight(height);
            results.Add(correlation, latexHeight);
        }

        if (results.Count != expected.Count)
        {
            var missing = expected.Keys.Where(id => !results.ContainsKey(id));
            var missingText = string.Join(", ", missing);
            throw CvMeasurementException.MissingResults(missingText);
        }

        return results;
    }

    private static MeasurementCorrelationId ParseCorrelation(string value, string line)
    {
        if (!LatexProgressMarkerId.TryParse(
                value.AsSpan(),
                out var markerId))
        {
            throw CvMeasurementException.MalformedCorrelationToken(line);
        }
        if (markerId.Category != LatexProgressMarkerCategory.Measurement)
        {
            throw CvMeasurementException.MalformedCorrelationToken(line);
        }
        return new(markerId.Value);
    }

    private static void RequireKeys(
        IReadOnlyDictionary<string, string> values,
        string line,
        params string[] keys)
    {
        if (values.Count != keys.Length)
        {
            throw CvMeasurementException.MalformedMetadata(line);
        }
        foreach (var key in keys)
        {
            if (!values.ContainsKey(key))
            {
                throw CvMeasurementException.MalformedMetadata(line);
            }
        }
    }

    private static bool IsSha256(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }
        foreach (var character in value)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateMetadata(
        IReadOnlyDictionary<string, string> values,
        LatexMeasurementRequest request)
    {
        var correlation = values["corr"];
        if (!int.TryParse(
                values["rule"],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var rule))
        {
            throw CvMeasurementException.MetadataMismatch(correlation);
        }
        if (rule != request.CacheKey.RuleVersion)
        {
            throw CvMeasurementException.MetadataMismatch(correlation);
        }

        var expectedKind = request.CacheKey.Kind.ToString();
        if (values["kind"] != expectedKind)
        {
            throw CvMeasurementException.MetadataMismatch(correlation);
        }

        var hash = values["sha256"];
        if (!IsSha256(hash))
        {
            throw CvMeasurementException.MetadataMismatch(correlation);
        }
        if (hash != request.CacheKey.ContentHash)
        {
            throw CvMeasurementException.MetadataMismatch(correlation);
        }
    }

    private static long ParseHeight(IReadOnlyDictionary<string, string> values)
    {
        var correlation = values["corr"];
        if (!long.TryParse(
                values["height-sp"],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var height))
        {
            throw CvMeasurementException.InvalidHeight(correlation);
        }
        if (height < 0)
        {
            throw CvMeasurementException.InvalidHeight(correlation);
        }

        return height;
    }
}
