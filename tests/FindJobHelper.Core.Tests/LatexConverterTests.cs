using FindJobHelper.CVGeneration;

namespace FindJobHelper.Core.Tests;

public sealed class LatexConverterTests
{
    [Fact]
    public void EscapesEveryLatexSpecialCharacter()
    {
        Assert.Equal(
            expected: @"plain\textbackslash{}\{\}\#\$\%\&\_\^{}\~{}",
            actual: LatexConverter.ToLatexString(@"plain\{}#$%&_^~").ToString());
    }

    [Fact]
    public void ConvertsRegularAndNullableStrings()
    {
        var regular = new RegularString("a&b");
        var escapedRegular = LatexConverter.ToLatexString(regular)
            .ToString();
        Assert.Equal(expected: @"a\&b", actual: escapedRegular);

        var nullable = new NullableRegularString("a_b");
        var escapedNullable = LatexConverter.ToLatexString(nullable)
            .ToString();
        Assert.Equal(expected: @"a\_b", actual: escapedNullable);

        var escapedNull = LatexConverter.ToLatexString(NullableRegularString.Null)
            .ToString();
        Assert.Equal(expected: string.Empty, actual: escapedNull);
    }

    [Fact]
    public void EscapedValueFormatsDirectlyIntoDestination()
    {
        var value = LatexConverter.ToLatexString(@"a&b");
        Span<char> destination = stackalloc char[4];

        var success = value.TryFormat(destination, out var charsWritten, default, null);

        Assert.True(success);
        Assert.Equal(expected: 4, actual: charsWritten);
        Assert.True(destination.SequenceEqual(@"a\&b"));
    }

    [Fact]
    public void RegularStringsReturnUnescapedSourceText()
    {
        const string source = @"plain\{}#$%&_^~";

        var regular = new RegularString(source);
        var nullable = new NullableRegularString(source);
        Assert.Equal(expected: source, actual: regular.ToString());
        Assert.Equal(expected: source, actual: nullable.ToString());
        Assert.Equal(expected: string.Empty, actual: NullableRegularString.Null.ToString());
    }
}
