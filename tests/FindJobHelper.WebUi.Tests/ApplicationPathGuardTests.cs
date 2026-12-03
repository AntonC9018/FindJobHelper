using FindJobHelper.WebUi;

namespace FindJobHelper.WebUi.Tests;

public sealed class ApplicationPathGuardTests
{
    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("sub/file.txt")]
    [InlineData(@"sub\file.txt")]
    [InlineData("a..b.txt")]
    [InlineData("")]
    [InlineData("   ")]
    public void TryResolveFile_RejectsUnsafeNames(string fileName)
    {
        var folder = Path.Combine(Path.GetTempPath(), "fjh-guard-test");

        var resolved = ApplicationPathGuard.TryResolveFile(
            folder: folder,
            fileName: fileName,
            fullPath: out var fullPath);

        Assert.False(resolved);
        Assert.Null(fullPath);
    }

    [Fact]
    public void TryResolveFile_ResolvesPlainFileInsideFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "fjh-guard-test");

        var resolved = ApplicationPathGuard.TryResolveFile(
            folder: folder,
            fileName: "config.json",
            fullPath: out var fullPath);

        Assert.True(resolved);
        var expectedPath = Path.GetFullPath(Path.Combine(folder, "config.json"));
        Assert.Equal(expected: expectedPath, actual: fullPath);
    }

    [Fact]
    public void TryResolveOutputDirectory_RejectsParentTraversalAndRootedPaths()
    {
        var folder = Path.Combine(Path.GetTempPath(), "fjh-guard-test");

        var escaped = ApplicationPathGuard.TryResolveOutputDirectory(
            folder: folder,
            requested: "../outside",
            fullPath: out _,
            error: out var escapedError);
        var rooted = ApplicationPathGuard.TryResolveOutputDirectory(
            folder: folder,
            requested: Path.GetTempPath(),
            fullPath: out _,
            error: out var rootedError);

        Assert.False(escaped);
        Assert.NotNull(escapedError);
        Assert.False(rooted);
        Assert.NotNull(rootedError);
    }

    [Fact]
    public void TryResolveOutputDirectory_AllowsSubdirectoryAndDefaultsToFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "fjh-guard-test");

        var defaulted = ApplicationPathGuard.TryResolveOutputDirectory(
            folder: folder,
            requested: null,
            fullPath: out var defaultPath,
            error: out var defaultError);
        var nested = ApplicationPathGuard.TryResolveOutputDirectory(
            folder: folder,
            requested: "out/debug",
            fullPath: out var nestedPath,
            error: out var nestedError);

        Assert.True(defaulted);
        Assert.Null(defaultError);
        Assert.Equal(expected: folder, actual: defaultPath);

        Assert.True(nested);
        Assert.Null(nestedError);
        var expectedNested = Path.GetFullPath(Path.Combine(folder, "out/debug"));
        Assert.Equal(expected: expectedNested, actual: nestedPath);
    }
}
