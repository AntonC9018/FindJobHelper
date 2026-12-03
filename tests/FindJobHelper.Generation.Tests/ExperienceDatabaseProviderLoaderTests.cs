using System.Runtime.Loader;
using FindJobHelper.Core;
using FindJobHelper.Generation;
using ProviderFixtures.ConstructorThrows;
using ProviderFixtures.CreateThrows;
using ProviderFixtures.MultipleProviders;
using ProviderFixtures.NoConstructor;
using ProviderFixtures.NullResult;
using ProviderFixtures.SyntheticProvider;

namespace FindJobHelper.Generation.Tests;

public sealed class ExperienceDatabaseProviderLoaderTests
{
    [Fact]
    public void Load_AcceptsAbsoluteSyntheticProviderDllPath()
    {
        using var result = ExperienceDatabaseProviderLoader.Load(SyntheticProviderDllPath);

        Assert.NotEmpty(result.Result.TagsDatabase.TagsGraph);
        Assert.NotEmpty(result.Result.ExperienceDatabase.Experiences);
        Assert.NotSame(expected: typeof(ExperienceDatabaseProvider).Assembly, actual: result.Assembly);
        Assert.Equal(expected: SyntheticProviderDllPath, actual: result.Assembly.Location);
        Assert.Equal(expected: "11111111-1111-1111-1111-111111111111", actual: result.UserSecretsId);
    }

    [Fact]
    public void Load_ResolvesRelativePathAgainstCurrentDirectory()
    {
        var relativePath = Path.GetRelativePath(relativeTo: Environment.CurrentDirectory, path: SyntheticProviderDllPath);

        using var result = ExperienceDatabaseProviderLoader.Load(relativePath);

        Assert.NotEmpty(result.Result.ExperienceDatabase.Experiences);
    }

    [Fact]
    public void Load_AllowsSameAssemblyIdentityFromDifferentPaths()
    {
        using var first = ExperienceDatabaseProviderLoader.Load(
            ReloadableProviderDllPath("first"));
        using var second = ExperienceDatabaseProviderLoader.Load(
            ReloadableProviderDllPath("second"));

        var firstTag = Assert.Single(first.Result.TagsDatabase.TagsGraph.Keys);
        var secondTag = Assert.Single(second.Result.TagsDatabase.TagsGraph.Keys);
        Assert.Equal(expected: "first", actual: firstTag.Name);
        Assert.Equal(expected: "second", actual: secondTag.Name);
        Assert.Equal(expected: first.Assembly.GetName().FullName, actual: second.Assembly.GetName().FullName);
        Assert.NotSame(expected: first.Assembly, actual: second.Assembly);
        var firstContext = AssemblyLoadContext.GetLoadContext(first.Assembly);
        var secondContext = AssemblyLoadContext.GetLoadContext(second.Assembly);
        Assert.NotNull(firstContext);
        Assert.NotNull(secondContext);
        Assert.True(firstContext.IsCollectible);
        Assert.True(secondContext.IsCollectible);
        Assert.NotSame(expected: firstContext, actual: secondContext);
        Assert.Null(first.UserSecretsId);
        Assert.Null(second.UserSecretsId);
    }

    [Fact]
    public void Load_RejectsMissingFile()
    {
        var path = CreateTempDllPath("missing");

        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(path));

        Assert.Contains(expectedSubstring: "was not found", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsWrongExtension()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load("provider.csproj"));

        Assert.Contains(expectedSubstring: ".dll extension", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsInvalidBinary()
    {
        var path = CreateTempDllPath("invalid");
        File.WriteAllText(path: path, contents: "not an assembly");
        try
        {
            var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
                () => ExperienceDatabaseProviderLoader.Load(path));

            Assert.Contains(expectedSubstring: "not a valid .NET assembly", actualString: exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_RejectsAssemblyWithoutProvider()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(typeof(Tag).Assembly.Location));

        Assert.Contains(expectedSubstring: "contains no", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsMultipleProviders()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(
                typeof(FirstProvider).Assembly.Location));

        Assert.Contains(expectedSubstring: "multiple provider", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsProviderWithoutPublicParameterlessConstructor()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(
                typeof(ProviderWithoutDefaultConstructor).Assembly.Location));

        Assert.Contains(expectedSubstring: "public parameterless constructor", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_WrapsConstructorFailure()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(
                typeof(ThrowingConstructorProvider).Assembly.Location));

        Assert.Contains(expectedSubstring: "could not be constructed", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "constructor failure", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_WrapsCreateFailure()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(
                typeof(ThrowingCreateProvider).Assembly.Location));

        Assert.Contains(expectedSubstring: "failed while creating", actualString: exception.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "create failure", actualString: exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsNullProviderResult()
    {
        var exception = Assert.Throws<ExperienceDatabaseProviderLoadException>(
            () => ExperienceDatabaseProviderLoader.Load(
                typeof(NullResultProvider).Assembly.Location));

        Assert.Contains(expectedSubstring: "returned a null result", actualString: exception.Message, StringComparison.Ordinal);
    }

    private static string SyntheticProviderDllPath =>
        typeof(ExperienceDatabaseProvider).Assembly.Location;

    private static string CreateTempDllPath(string prefix)
    {
        var tempRoot = Path.GetTempPath();
        var fileName = $"{prefix}-{Guid.NewGuid():N}.dll";
        return Path.Combine(tempRoot, fileName);
    }

    private static string ReloadableProviderDllPath(string variant)
    {
        return Path.Combine(
            AppContext.BaseDirectory,
            "ProviderFixtures",
            variant,
            "ReloadableProvider.dll");
    }
}
