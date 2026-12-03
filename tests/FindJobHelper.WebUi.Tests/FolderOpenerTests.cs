using System.ComponentModel;
using System.Diagnostics;
using FindJobHelper.WebUi;

namespace FindJobHelper.WebUi.Tests;

public sealed class FolderOpenerTests
{
    [Fact]
    public void OpenFolder_OnWindows_LaunchesExplorerWithTheFolderViaShell()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Windows,
            startProcess: info => Record(started, info));

        opener.OpenFolder(@"C:\data\208_middle_java_developer_peratera");

        var launch = Assert.Single(started);
        Assert.Equal(expected: "explorer.exe", actual: launch.FileName);
        Assert.Equal(
            expected: @"C:\data\208_middle_java_developer_peratera",
            actual: Assert.Single(launch.ArgumentList));
        Assert.True(launch.UseShellExecute);
    }

    [Fact]
    public void OpenFolder_OnMacOS_LaunchesOpenWithTheFolder()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.MacOS,
            startProcess: info => Record(started, info));

        opener.OpenFolder("/Users/anton/data/208_middle_java_developer_peratera");

        var launch = Assert.Single(started);
        Assert.Equal(expected: "open", actual: launch.FileName);
        Assert.Equal(
            expected: "/Users/anton/data/208_middle_java_developer_peratera",
            actual: Assert.Single(launch.ArgumentList));
        Assert.False(launch.UseShellExecute);
    }

    [Fact]
    public void OpenFolder_UnderWsl_LaunchesExplorerWithTheConvertedWindowsPath()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info => Record(started, info),
            resolveWindowsPath: folder =>
            {
                var windowsRelative = folder.Replace(oldChar: '/', newChar: '\\');
                return $@"\\wsl.localhost\Ubuntu{windowsRelative}";
            });

        opener.OpenFolder("/home/anton/coding/cvs/FindJobWorkspace-webui/data/208");

        var launch = Assert.Single(started);
        Assert.Equal(expected: "explorer.exe", actual: launch.FileName);
        Assert.Equal(
            expected: @"\\wsl.localhost\Ubuntu\home\anton\coding\cvs\FindJobWorkspace-webui\data\208",
            actual: Assert.Single(launch.ArgumentList));
        Assert.False(launch.UseShellExecute);
    }

    [Fact]
    public void OpenFolder_UnderWsl_WhenTheWindowsPathIsUnavailable_FallsBackToXdgOpen()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info => Record(started, info),
            resolveWindowsPath: _ => null);

        opener.OpenFolder("/home/anton/data/208");

        var launch = Assert.Single(started);
        Assert.Equal(expected: "xdg-open", actual: launch.FileName);
        Assert.Equal(expected: "/home/anton/data/208", actual: Assert.Single(launch.ArgumentList));
        Assert.False(launch.UseShellExecute);
    }

    [Fact]
    public void OpenFolder_OnPlainLinux_UsesXdgOpenDirectly()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Linux,
            startProcess: info => Record(started, info));

        opener.OpenFolder("/home/anton/data/208");

        var launch = Assert.Single(started);
        Assert.Equal(expected: "xdg-open", actual: launch.FileName);
        Assert.Equal(expected: "/home/anton/data/208", actual: Assert.Single(launch.ArgumentList));
    }

    [Fact]
    public void OpenFolder_UnderWsl_WhenInteropIsDown_FallsBackToXdgOpen()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info =>
            {
                started.Add(info);
                if (info.FileName == "explorer.exe")
                {
                    // NativeErrorCode 8 is the ENOEXEC the UI reported when the
                    // WSLInterop binfmt handler was missing.
                    throw new Win32Exception(8, "Exec format error");
                }

                return null;
            },
            resolveWindowsPath: _ => @"\\wsl.localhost\Ubuntu\tmp");

        opener.OpenFolder("/tmp");

        Assert.Equal(expected: 2, actual: started.Count);
        Assert.Equal(expected: "explorer.exe", actual: started[0].FileName);
        Assert.Equal(expected: "xdg-open", actual: started[1].FileName);
    }

    [Fact]
    public void OpenFolder_UnderWsl_WhenInteropIsDownAndXdgOpenAlsoFails_ReportsInteropRemediation()
    {
        const string explorerFailure = "Exec format error";
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info =>
            {
                if (info.FileName == "explorer.exe")
                {
                    throw new Win32Exception(8, explorerFailure);
                }

                throw new InvalidOperationException("no xdg-open");
            },
            resolveWindowsPath: _ => @"\\wsl.localhost\Ubuntu\tmp");

        var failure = Assert.Throws<FolderOpenException>(() => opener.OpenFolder("/tmp"));

        Assert.Contains(expectedSubstring: "wsl --shutdown", actualString: failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: explorerFailure, actualString: failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "no xdg-open", actualString: failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenFolder_UnderWsl_WhenInteropIsDownAndXdgOpenExitsNonZero_ReportsInteropRemediation()
    {
        if (!File.Exists("/bin/sh"))
        {
            return;
        }

        const string explorerFailure = "Exec format error";
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info =>
            {
                started.Add(info);
                if (info.FileName == "explorer.exe")
                {
                    throw new Win32Exception(8, explorerFailure);
                }

                return StartExitProcess(3);
            },
            resolveWindowsPath: _ => @"\\wsl.localhost\Ubuntu\tmp");

        var failure = Assert.Throws<FolderOpenException>(() => opener.OpenFolder("/tmp"));

        Assert.Equal(expected: 2, actual: started.Count);
        Assert.Contains(expectedSubstring: "wsl --shutdown", actualString: failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: explorerFailure, actualString: failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "exit code 3", actualString: failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenFolder_OnPlainLinux_WhenXdgOpenExitsNonZero_ThrowsInsteadOfSilentlySucceeding()
    {
        if (!File.Exists("/bin/sh"))
        {
            return;
        }

        var opener = new FolderOpener(
            DesktopEnvironment.Linux,
            startProcess: _ => StartExitProcess(3));

        var failure = Assert.Throws<FolderOpenException>(() => opener.OpenFolder("/tmp"));

        Assert.Equal(expected: 3, actual: failure.ExitCode);
        Assert.Equal(expected: "/tmp", actual: failure.TargetPath);
        Assert.Contains(expectedSubstring: "xdg-open", actualString: failure.Message, StringComparison.Ordinal);
        Assert.Contains(expectedSubstring: "exit code 3", actualString: failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "wsl --shutdown", actualString: failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenFolder_UnderWsl_WhenInteropIsDownButXdgOpenSucceeds_ReturnsNormally()
    {
        if (!File.Exists("/bin/true"))
        {
            return;
        }

        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info =>
            {
                started.Add(info);
                if (info.FileName == "explorer.exe")
                {
                    throw new Win32Exception(8, "Exec format error");
                }

                return Process.Start(new ProcessStartInfo
                {
                    FileName = "/bin/true",
                    UseShellExecute = false,
                });
            },
            resolveWindowsPath: _ => @"\\wsl.localhost\Ubuntu\tmp");

        opener.OpenFolder("/tmp");

        Assert.Equal(expected: 2, actual: started.Count);
        Assert.Equal(expected: "explorer.exe", actual: started[0].FileName);
        Assert.Equal(expected: "xdg-open", actual: started[1].FileName);
    }

    [Fact]
    public void OpenFolder_UnderWsl_WhenExplorerFailsWithANonWin32Error_FallsBackToXdgOpen()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info =>
            {
                started.Add(info);
                if (info.FileName == "explorer.exe")
                {
                    throw new InvalidOperationException("boom");
                }

                return null;
            },
            resolveWindowsPath: _ => @"\\wsl.localhost\Ubuntu\tmp");

        opener.OpenFolder("/tmp");

        Assert.Equal(expected: 2, actual: started.Count);
        Assert.Equal(expected: "explorer.exe", actual: started[0].FileName);
        Assert.Equal(expected: "xdg-open", actual: started[1].FileName);
    }

    [Theory]
    [InlineData(@"\\wsl.localhost\Ubuntu\tmp", new[] { @"\\wsl.localhost\Ubuntu\tmp" }, null)]
    [InlineData("stale", new[] { "live-newest", "live-older" }, "live-newest")]
    [InlineData(null, new[] { "live-newest", "live-older" }, "live-newest")]
    [InlineData("   ", new[] { "live" }, "live")]
    [InlineData("stale", new string[0], null)]
    [InlineData(null, new string[0], null)]
    public void PickInteropReplacement_KeepsLiveSocketsAndSwitchesAwayFromStaleOnes(
        string? current,
        string[] newestFirstCandidates,
        string? expected)
    {
        Assert.Equal(expected: expected, actual: FolderOpener.PickInteropReplacement(current, newestFirstCandidates));
    }

    [Fact]
    public void TryConvertToWindowsPath_WithoutWslDistroName_ReturnsNullWithoutStartingWslpath()
    {
        var started = new List<ProcessStartInfo>();
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: info => Record(started, info),
            wslDistroName: () => null);

        Assert.Null(opener.TryConvertToWindowsPath("/tmp"));
        Assert.Empty(started);
    }

    [Fact]
    public void TryConvertToWindowsPath_WhenWslpathCannotStart_ReturnsNull()
    {
        var opener = new FolderOpener(
            DesktopEnvironment.Wsl,
            startProcess: _ => throw new Win32Exception(2, "No such file or directory"),
            wslDistroName: () => "Ubuntu");

        Assert.Null(opener.TryConvertToWindowsPath("/tmp"));
    }

    [Fact]
    public void TryConvertToWindowsPath_ConvertsAFolderUnderRealWsl()
    {
        if (Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") is null)
        {
            // Plain Linux (CI): wslpath does not exist, and returning null
            // without throwing is the correct behavior there as well.
            return;
        }

        var opener = new FolderOpener(DesktopEnvironment.Wsl);

        var converted = opener.TryConvertToWindowsPath("/tmp");

        Assert.NotNull(converted);
        Assert.StartsWith(expectedStartString: @"\\", actualString: converted, StringComparison.Ordinal);
        Assert.EndsWith(expectedEndString: "tmp", actualString: converted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, @"\\wsl.localhost\Ubuntu\tmp", @"\\wsl.localhost\Ubuntu\tmp")]
    [InlineData(0, @"  \\wsl.localhost\Ubuntu\tmp  ", @"\\wsl.localhost\Ubuntu\tmp")]
    [InlineData(0, "", null)]
    [InlineData(0, "   ", null)]
    [InlineData(0, null, null)]
    [InlineData(1, @"\\wsl.localhost\Ubuntu\tmp", null)]
    public void ParseWslPathOutput_KeepsOnlySuccessfulNonEmptyConversions(
        int exitCode,
        string? firstOutputLine,
        string? expected)
    {
        Assert.Equal(expected: expected, actual: FolderOpener.ParseWslPathOutput(exitCode, firstOutputLine));
    }

    private static Process? Record(List<ProcessStartInfo> started, ProcessStartInfo info)
    {
        started.Add(info);
        return null;
    }

    /// <summary>Stands in for xdg-open with a real process that exits with the given code.</summary>
    private static Process StartExitProcess(int exitCode)
    {
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = "/bin/sh",
            ArgumentList = { "-c", $"exit {exitCode}" },
            UseShellExecute = false,
        });
        Assert.NotNull(process);
        return process;
    }
}
