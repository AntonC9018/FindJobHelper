using System.ComponentModel;
using System.Diagnostics;

namespace FindJobHelper.WebUi;

/// <summary>Desktop environment the web UI process runs in.</summary>
public enum DesktopEnvironment
{
    Windows,
    MacOS,
    Linux,

    /// <summary>Linux under the Windows Subsystem for Linux.</summary>
    Wsl,
}

public sealed class FolderOpenException : InvalidOperationException
{
    private const string WslShutdownRemediation =
        "WSL interop is down — run 'wsl --shutdown' in PowerShell, reopen the workspace shell, and try again.";

    private FolderOpenException(
        string message,
        Exception? innerException = null,
        string? targetPath = null,
        int? exitCode = null)
        : base(message, innerException)
    {
        TargetPath = targetPath;
        ExitCode = exitCode;
    }

    public string? TargetPath { get; }

    public int? ExitCode { get; }

    internal static FolderOpenException InteropAndFallbackFailed(
        Exception interopFailure,
        string fallbackDetail,
        Exception inner)
    {
        var message =
            $"Windows Explorer could not be started from WSL ({interopFailure.Message}); {WslShutdownRemediation} The xdg-open fallback failed too: {fallbackDetail}.";
        return new FolderOpenException(message: message, innerException: inner);
    }

    internal static FolderOpenException FallbackStartFailed(Exception startFailure)
    {
        var message = $"Could not open the folder: {startFailure.Message}";
        return new FolderOpenException(message: message, innerException: startFailure);
    }

    internal static FolderOpenException FallbackExitedNonZero(string folder, int exitCode)
    {
        var message = $"xdg-open could not open '{folder}' (exit code {exitCode}).";
        return new FolderOpenException(
            message: message,
            targetPath: folder,
            exitCode: exitCode);
    }

    internal static FolderOpenException VsCodeLaunchFailed(string filePath, Exception inner)
    {
        var message = $"Could not launch VS Code ('code {filePath}'): {inner.Message}";
        return new FolderOpenException(
            message: message,
            innerException: inner,
            targetPath: filePath);
    }
}

/// <summary>
/// Opens application folders in the OS file manager and files in VS Code.
/// Handles WSL Explorer interop and degrades cleanly to <c>xdg-open</c> when
/// WSL interop is unavailable.
/// </summary>
public sealed class FolderOpener
{
    private const int XdgOpenWaitMs = 10_000;
    private const int WslPathWaitMs = 5_000;

    /// <summary>Seam for starting processes; <see cref="Process.Start(ProcessStartInfo)"/> by default.</summary>
    public delegate Process? StartProcess(ProcessStartInfo info);

    /// <summary>Seam for converting a Linux path to its Windows form; null means no conversion is available.</summary>
    public delegate string? ResolveWindowsPath(string linuxPath);

    private readonly DesktopEnvironment _environment;
    private readonly StartProcess _startProcess;
    private readonly ResolveWindowsPath _resolveWindowsPath;
    private readonly Func<string?> _wslDistroName;

    public FolderOpener(
        DesktopEnvironment environment,
        StartProcess? startProcess = null,
        ResolveWindowsPath? resolveWindowsPath = null,
        Func<string?>? wslDistroName = null)
    {
        _environment = environment;
        _startProcess = startProcess ?? Process.Start;
        _resolveWindowsPath = resolveWindowsPath ?? TryConvertToWindowsPath;
        _wslDistroName = wslDistroName ?? ReadWslDistroName;
    }

    public static FolderOpener Detect() => new(DetectEnvironment());

    public static DesktopEnvironment DetectEnvironment()
    {
        if (OperatingSystem.IsWindows())
        {
            return DesktopEnvironment.Windows;
        }

        if (OperatingSystem.IsMacOS())
        {
            return DesktopEnvironment.MacOS;
        }

        if (OperatingSystem.IsLinux())
        {
            var distroName = Environment.GetEnvironmentVariable("WSL_DISTRO_NAME");
            if (distroName is not null)
            {
                return DesktopEnvironment.Wsl;
            }
        }

        return DesktopEnvironment.Linux;
    }

    public void OpenFolder(string folder)
    {
        if (_environment == DesktopEnvironment.Windows)
        {
            LaunchDetached(
                fileName: "explorer.exe",
                argument: folder,
                useShellExecute: true);
            return;
        }

        if (_environment == DesktopEnvironment.MacOS)
        {
            LaunchDetached(
                fileName: "open",
                argument: folder,
                useShellExecute: false);
            return;
        }

        Exception? interopFailure = null;
        if (_environment == DesktopEnvironment.Wsl)
        {
            var openedViaInterop = TryOpenInWslExplorer(folder, out interopFailure);
            if (openedViaInterop)
            {
                return;
            }
        }

        OpenWithXdgOpen(folder, interopFailure);
    }

    public void OpenFileInVsCode(string filePath)
    {
        try
        {
            LaunchDetached(
                fileName: "code",
                argument: filePath,
                useShellExecute: false);
        }
        catch (Exception ex)
        {
            throw FolderOpenException.VsCodeLaunchFailed(filePath, ex);
        }
    }

    public string? TryConvertToWindowsPath(string folder)
    {
        if (_wslDistroName() is null)
        {
            return null;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "wslpath",
                UseShellExecute = false,
                RedirectStandardOutput = true,
            };
            startInfo.ArgumentList.Add("-w");
            startInfo.ArgumentList.Add(folder);
            using var conversion = _startProcess(startInfo);
            if (conversion is null)
            {
                return null;
            }

            if (!conversion.WaitForExit(WslPathWaitMs))
            {
                TryKillProcess(conversion);
                return null;
            }

            var outputLine = conversion.StandardOutput.ReadLine();
            var parsed = ParseWslPathOutput(conversion.ExitCode, outputLine);
            if (parsed is not null)
            {
                return parsed;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    internal static string? PickInteropReplacement(
        string? current,
        IReadOnlyList<string> newestFirstCandidates)
    {
        if (!string.IsNullOrWhiteSpace(current))
        {
            if (newestFirstCandidates.Contains(current, StringComparer.Ordinal))
            {
                return null;
            }
        }

        if (newestFirstCandidates.Count > 0)
        {
            return newestFirstCandidates[0];
        }

        return null;
    }

    internal static string? ParseWslPathOutput(int exitCode, string? firstOutputLine)
    {
        if (exitCode != 0)
        {
            return null;
        }

        var line = firstOutputLine?.Trim();
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        return line;
    }

    private bool TryOpenInWslExplorer(string folder, out Exception? failure)
    {
        failure = null;
        RefreshWslInterop();
        var windowsPath = _resolveWindowsPath(folder);
        if (windowsPath is null)
        {
            return false;
        }

        try
        {
            LaunchDetached(
                fileName: "explorer.exe",
                argument: windowsPath,
                useShellExecute: false);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception
            or IOException
            or InvalidOperationException
            or UnauthorizedAccessException)
        {
            failure = ex;
            return false;
        }
    }

    private void OpenWithXdgOpen(string folder, Exception? interopFailure)
    {
        Process? fallback = null;
        Exception? fallbackStartFailure = null;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "xdg-open",
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(folder);
            fallback = _startProcess(startInfo);
        }
        catch (Exception ex)
        {
            fallbackStartFailure = ex;
        }

        using (fallback)
        {
            var fallbackExitCode = WaitForXdgOpenExit(fallback);
            if (fallbackStartFailure is not null)
            {
                if (interopFailure is not null)
                {
                    throw FolderOpenException.InteropAndFallbackFailed(
                        interopFailure: interopFailure,
                        fallbackDetail: fallbackStartFailure.Message,
                        inner: fallbackStartFailure);
                }

                throw FolderOpenException.FallbackStartFailed(fallbackStartFailure);
            }

            if (fallbackExitCode is not null && fallbackExitCode != 0)
            {
                if (interopFailure is not null)
                {
                    throw FolderOpenException.InteropAndFallbackFailed(
                        interopFailure: interopFailure,
                        fallbackDetail: $"exit code {fallbackExitCode}",
                        inner: interopFailure);
                }

                throw FolderOpenException.FallbackExitedNonZero(folder, fallbackExitCode.Value);
            }
        }
    }

    private void LaunchDetached(string fileName, string argument, bool useShellExecute)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = useShellExecute,
        };
        startInfo.ArgumentList.Add(argument);
        using var process = _startProcess(startInfo);
    }

    private static int? WaitForXdgOpenExit(Process? fallback)
    {
        if (fallback is null)
        {
            return null;
        }

        try
        {
            if (!fallback.WaitForExit(XdgOpenWaitMs))
            {
                return null;
            }

            return fallback.ExitCode;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void RefreshWslInterop()
    {
        try
        {
            var current = Environment.GetEnvironmentVariable("WSL_INTEROP");
            if (!string.IsNullOrWhiteSpace(current))
            {
                if (File.Exists(current))
                {
                    return;
                }
            }

            const string runtimeDir = "/run/WSL";
            if (!Directory.Exists(runtimeDir))
            {
                return;
            }

            var newestFirst = Directory.GetFiles(path: runtimeDir, searchPattern: "*_interop")
                .OrderByDescending(static path => new FileInfo(path).LastWriteTimeUtc)
                .ToList();
            var replacement = PickInteropReplacement(current, newestFirst);
            if (replacement is not null)
            {
                Environment.SetEnvironmentVariable(variable: "WSL_INTEROP", value: replacement);
            }
        }
        catch
        {
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            process.Kill();
        }
        catch
        {
        }
    }

    private static string? ReadWslDistroName()
    {
        return Environment.GetEnvironmentVariable("WSL_DISTRO_NAME");
    }
}
