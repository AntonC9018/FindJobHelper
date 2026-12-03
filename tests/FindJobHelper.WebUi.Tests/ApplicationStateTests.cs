using FindJobHelper.WebUi;

namespace FindJobHelper.WebUi.Tests;

public sealed class ApplicationStateTests
{
    [Theory]
    [InlineData("interview", ApplicationState.Interview)]
    [InlineData("interviewing", ApplicationState.Interview)]
    [InlineData("rejection", ApplicationState.Rejection)]
    [InlineData("rejected", ApplicationState.Rejection)]
    [InlineData("closed", ApplicationState.Closed)]
    [InlineData("CLOSED", ApplicationState.Closed)]
    [InlineData("n/a", ApplicationState.NotApplicable)]
    public void TryParseWireName_ResolvesEveryStateAndItsAliases(
        string value,
        ApplicationState expected)
    {
        var parsed = ApplicationStateExtensions.TryParseWireName(value, out var state);

        Assert.True(parsed);
        Assert.Equal(expected: expected, actual: state);
    }

    [Fact]
    public void TryParseWireName_ForAnUnknownValue_ReportsNoState()
    {
        var parsed = ApplicationStateExtensions.TryParseWireName("ghosted", out var state);

        Assert.False(parsed);
        Assert.Equal(expected: ApplicationState.Added, actual: state);
    }

    [Fact]
    public void AllWireNames_RoundTripThroughToWireName()
    {
        foreach (var wireName in ApplicationStateExtensions.AllWireNames)
        {
            var parsed = ApplicationStateExtensions.TryParseWireName(wireName, out var state);

            Assert.True(parsed);
            Assert.Equal(expected: wireName, actual: state.ToWireName());
        }
    }

    [Theory]
    [InlineData("n/a (closed)")]
    [InlineData("N/A (Closed)")]
    [InlineData("N/A closed")]
    [InlineData("n/a - closed")]
    public void DeriveFromStatus_ForLegacyClosedText_PromotesToClosedWithoutANote(string raw)
    {
        var (state, note) = ApplicationStateExtensions.DeriveFromStatus(raw);

        Assert.Equal(expected: ApplicationState.Closed, actual: state);
        Assert.Null(note);
    }

    [Theory]
    [InlineData("n/a (mexico)")]
    [InlineData("N/A (US-only)")]
    [InlineData("N/A doesn't exist")]
    public void DeriveFromStatus_ForOtherNotApplicableReasons_KeepsTheNote(string raw)
    {
        var (state, note) = ApplicationStateExtensions.DeriveFromStatus(raw);

        Assert.Equal(expected: ApplicationState.NotApplicable, actual: state);
        Assert.Equal(expected: raw, actual: note);
    }

    [Theory]
    [InlineData("interview", ApplicationState.Interview)]
    [InlineData("interview scheduled", ApplicationState.Interview)]
    [InlineData("rejected", ApplicationState.Rejection)]
    [InlineData("rejection", ApplicationState.Rejection)]
    public void DeriveFromStatus_ForTheNewStates_ResolvesThem(string raw, ApplicationState expected)
    {
        var (state, _) = ApplicationStateExtensions.DeriveFromStatus(raw);

        Assert.Equal(expected: expected, actual: state);
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("Closed")]
    public void PromoteLegacyNotApplicable_WithAClosedNote_PromotesAndDropsTheNote(string note)
    {
        var (state, promotedNote) = ApplicationStateExtensions.PromoteLegacyNotApplicable(
            raw: "n/a",
            note: note);

        Assert.Equal(expected: ApplicationState.Closed, actual: state);
        Assert.Null(promotedNote);
    }

    [Fact]
    public void PromoteLegacyNotApplicable_WithARejectedNote_PromotesAndDropsTheNote()
    {
        var (state, promotedNote) = ApplicationStateExtensions.PromoteLegacyNotApplicable(
            raw: "n/a",
            note: "rejected");

        Assert.Equal(expected: ApplicationState.Rejection, actual: state);
        Assert.Null(promotedNote);
    }

    [Fact]
    public void PromoteLegacyNotApplicable_WithAnotherReason_KeepsTheNoteItWasGiven()
    {
        var (state, note) = ApplicationStateExtensions.PromoteLegacyNotApplicable(
            raw: "n/a",
            note: "drugs");

        Assert.Equal(expected: ApplicationState.NotApplicable, actual: state);
        Assert.Equal(expected: "drugs", actual: note);
    }

    [Theory]
    [InlineData("closed")]
    [InlineData("rejected")]
    public void TryParse_ForALegacyNotApplicableMetadata_PromotesToTheDedicatedState(string note)
    {
        var json = $$"""
            {
              "title": "Engineer",
              "company": "Example",
              "state": "n/a",
              "state_note": "{{note}}"
            }
            """;

        var parsed = ApplicationMetadata.TryParse(json: json, out var metadata, error: out var error);

        Assert.Null(error);
        Assert.NotNull(metadata);
        var expectedState = note == "closed" ? "closed" : "rejection";
        Assert.Equal(expected: expectedState, actual: metadata.State);
        Assert.Null(metadata.StateNote);
    }

    [Fact]
    public void TryParse_ForAnUnrelatedNotApplicableNote_KeepsBothTheStateAndTheNote()
    {
        const string json = """
            {
              "title": "Engineer",
              "company": "Example",
              "state": "n/a",
              "state_note": "US"
            }
            """;

        var parsed = ApplicationMetadata.TryParse(json: json, out var metadata, error: out var error);

        Assert.Null(error);
        Assert.NotNull(metadata);
        Assert.Equal(expected: "n/a", actual: metadata.State);
        Assert.Equal(expected: "US", actual: metadata.StateNote);
    }

    [Fact]
    public void PatchStateJson_WritesTheNewStateToBothStateKeys()
    {
        const string json = """
            { "title": "Engineer", "company": "Example", "state": "sent" }
            """;

        var patched = ApplicationMetadata.PatchStateJson(json: json, stateWireName: "interview", note: null);

        Assert.Contains(expectedSubstring: "\"state\": \"interview\"", actualString: patched, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "\"status\": \"interview\"", actualString: patched, StringComparison.Ordinal);
    }
}