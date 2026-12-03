using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class LatexProgressMarkerProtocolTests
{
    private readonly record struct MarkerRoundTripCase(
        LatexProgressMarkerEvent Event,
        LatexProgressMarkerCategory Category,
        int Value,
        string ExpectedLogLine);

    [Fact]
    public void Marker_RoundTripsThroughTypeoutAndRealtimeLogParser()
    {
        MarkerRoundTripCase[] cases =
        [
            new(
                Event: LatexProgressMarkerEvent.Started,
                Category: LatexProgressMarkerCategory.Measurement,
                Value: 1,
                ExpectedLogLine: "FJH_PROGRESS_STARTED:M00000001"),
            new(
                Event: LatexProgressMarkerEvent.Completed,
                Category: LatexProgressMarkerCategory.RenderBullet,
                Value: 42,
                ExpectedLogLine: "FJH_PROGRESS_COMPLETED:B00000042"),
        ];

        foreach (var testCase in cases)
        {
            var markerId = new LatexProgressMarkerId(
                testCase.Category,
                testCase.Value);

            var expectedTypeout = $@"\typeout{{{testCase.ExpectedLogLine}}}";
            var renderedTypeout = LatexProgressMarkerProtocol.RenderTypeout(
                testCase.Event,
                markerId);
            Assert.Equal(expected: expectedTypeout, actual: renderedTypeout);
            Assert.True(LatexProgressMarkerProtocol.TryParse(
                $"latex output before {testCase.ExpectedLogLine}",
                out var parsed));
            Assert.Equal(
                expected: new LatexProgressMarker(testCase.Event, markerId),
                actual: parsed);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("FJH_PROGRESS_COMPLETED:")]
    [InlineData("FJH_PROGRESS_COMPLETED:B00000000")]
    [InlineData("FJH_PROGRESS_COMPLETED:B0000000")]
    [InlineData("FJH_PROGRESS_COMPLETED:X00000001")]
    [InlineData("FJH_PROGRESS_COMPLETED:B00000001 trailing")]
    [InlineData("FJH_PROGRESS_FINISHED:B00000001")]
    public void MalformedOrUnrelatedMarker_IsRejected(string line)
    {
        var parsed = LatexProgressMarkerProtocol.TryParse(line, out _);
        Assert.False(parsed);
    }

    [Fact]
    public void MeasurementCompletionParser_UsesSharedProtocolAndFiltersEventsAndCategories()
    {
        var correlationId = new MeasurementCorrelationId(1);
        var cacheKey = new LatexMeasurementCacheKey(
            1,
            LatexMeasurementKind.DocumentHeader,
            new string('a', 64));
        var request = new LatexMeasurementRequest(
            correlationId,
            cacheKey,
            "fragment",
            LatexMeasurementMode.Box);
        var progress = new ProgressTestReporter();
        var parser = new LatexMeasurementCompletionParser(
            [request],
            progress);

        parser.ParseLine(LatexProgressMarkerProtocol.FormatLogLine(
            LatexProgressMarkerEvent.Started,
            request.CorrelationId.ProgressMarkerId));
        var renderBulletCompletion = LatexProgressMarkerProtocol.FormatLogLine(
            LatexProgressMarkerEvent.Completed,
            new(
                LatexProgressMarkerCategory.RenderBullet,
                1));
        parser.ParseLine(renderBulletCompletion);
        Assert.Empty(progress.Reports);

        var completion = LatexProgressMarkerProtocol.FormatLogLine(
            LatexProgressMarkerEvent.Completed,
            request.CorrelationId.ProgressMarkerId);
        parser.ParseLine(completion);
        parser.ParseLine(completion);

        Assert.Equal(
            expected: new ProgressReport(
                CompletedWorkUnits: 1,
                TotalWorkUnits: 1,
                "Computing heights — XeLaTeX measurement completed"),
            actual: progress.Last);
        Assert.Single(progress.Reports);
    }
}
