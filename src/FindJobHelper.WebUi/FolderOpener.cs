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

/// <summary>
/// Opens application folders in the OS file manager. Under WSL the folder is
/// converted to its \\wsl.localhost form and handed to Windows Explorer via
/// interop, so it opens on the Windows side. Interop can be down while the
/// web UI runs: the WSLInterop binfmt handler disappears after sleep/resume
/// and long VM sessions, and every Windows binary then fails to exec with
/// "Exec format error" (ENOEXEC). Since nothing inside WSL can start a
/// Windows process at that point, the opener degrades to xdg-open and, when
/// that fails too, surfaces the interop cause with its remediation instead
/// of the raw ENOEXEC message.
/// </summary>
public sealed class FolderOpener
{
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
        _wslDistroName = wslDistroName
            ?? (() => Environment.GetEnvironmentVariable("WSL_DISTRO_NAME"));
    }

    /// <summary>Builds an opener for the environment the process runs in.</summary>
    public static FolderOpener Detect() => new(DetectEnvironment());

    /// <summary>Detects the desktop environment, recognizing WSL via WSL_DISTRO_NAME.</summary>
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

        if (OperatingSystem.IsLinux()
            && Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") is not null)
        {
            return DesktopEnvironment.Wsl;
        }

        return DesktopEnvironment.Linux;
    }

    /// <summary>Opens <paramref name="folder"/> in the environment's file manager.</summary>
    public void OpenFolder(string folder)
    {
        switch (_environment)
        {
            case DesktopEnvironment.Windows:
                _startProcess(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    ArgumentList = { folder },
                    UseShellExecute = true,
                });
                return;
            case DesktopEnvironment.MacOS:
                _startProcess(new ProcessStartInfo
                {
                    FileName = "open",
                    ArgumentList = { folder },
                    UseShellExecute = false,
                });
                return;
        }

        Exception? interopFailure = null;
        if (_environment == DesktopEnvironment.Wsl)
        {
            // Best-effort: a stale inherited WSL_INTEROP breaks explorer.exe.
            RefreshWslInterop();

            var windowsPath = _resolveWindowsPath(folder);
            if (windowsPath is not null)
            {
                try
                {
                    _startProcess(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        ArgumentList = { windowsPath },
                        UseShellExecute = false,
                    });
                    return;
                }
                catch (Exception ex) when (ex is Win32Exception
                    or IOException
                    or InvalidOperationException
                    or UnauthorizedAccessException)
                {
                    // Any spawn failure means the same: nothing inside WSL can
                    // start a Windows process right now.
                    interopFailure = ex;
                }
            }
        }

        // xdg-open spawning is not the folder opening: under WSL it delegates
        // to explorer.exe and exits non-zero when interop is down, so wait.
        Process? fallback = null;
        Exception? fallbackStartFailure = null;
        try
        {
            fallback = _startProcess(new ProcessStartInfo
            {
                FileName = "xdg-open",
                ArgumentList = { folder },
                UseShellExecute = false,
            });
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
                throw interopFailure is not null
                    ? InteropAndFallbackFailed(
                        interopFailure,
                        fallbackStartFailure.Message,
                        fallbackStartFailure)
                    : FallbackStartFailed(fallbackStartFailure);
            }

            if (fallbackExitCode is not null && fallbackExitCode != 0)
            {
                throw interopFailure is not null
                    ? InteropAndFallbackFailed(
                        interopFailure,
                        $"exit code {fallbackExitCode}",
                        interopFailure)
                    : FallbackExitedNonZero(folder, fallbackExitCode.Value);
            }
        }
    }

    private const string WslShutdownRemediation =
        "WSL interop is down — run 'wsl --shutdown' in PowerShell, reopen the workspace shell, and try again.";

    private static InvalidOperationException InteropAndFallbackFailed(
        Exception interopFailure,
        string fallbackDetail,
        Exception inner)
    {
        return new InvalidOperationException(
            $"Windows Explorer could not be started from WSL ({interopFailure.Message}); "
            + $"{WslShutdownRemediation} The xdg-open fallback failed too: {fallbackDetail}.",
            inner);
    }

    private static InvalidOperationException FallbackStartFailed(Exception startFailure)
    {
        return new InvalidOperationException(
            $"Could not open the folder: {startFailure.Message}",
            startFailure);
    }

    private static InvalidOperationException FallbackExitedNonZero(string folder, int exitCode)
    {
        return new InvalidOperationException(
            $"xdg-open could not open '{folder}' (exit code {exitCode}).");
    }

    /// <summary>
    /// Waits for the xdg-open fallback to report without taking ownership:
    /// the caller disposes the handle. Null means the outcome is unknown —
    /// no process handle, a wait error, or still running past the timeout —
    /// and the launch is treated as success, since the process did spawn.
    /// </summary>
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

    private const int XdgOpenWaitMs = 10_000;

    /// <summary>
    /// Best-effort re-point of WSL_INTEROP at a live socket. The variable is
    /// inherited once at server startup and goes stale when WSL recreates
    /// the socket; children of this process inherit the refreshed value.
    /// Never throws: a missing /run/WSL just means this is not WSL.
    /// </summary>
    private static void RefreshWslInterop()
    {
        try
        {
            var current = Environment.GetEnvironmentVariable("WSL_INTEROP");
            if (!string.IsNullOrWhiteSpace(current) && File.Exists(current))
            {
                return;
            }

            const string runtimeDir = "/run/WSL";
            if (!Directory.Exists(runtimeDir))
            {
                return;
            }

            var newestFirst = Directory.GetFiles(runtimeDir, "*_interop")
                .OrderByDescending(static path => new FileInfo(path).LastWriteTimeUtc)
                .ToList();
            var replacement = PickInteropReplacement(current, newestFirst);
            if (replacement is not null)
            {
                Environment.SetEnvironmentVariable("WSL_INTEROP", replacement);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Selects the replacement WSL_INTEROP socket from live candidates,
    /// newest first. Returns null to keep the current value.
    /// </summary>
    internal static string? PickInteropReplacement(string? current, IReadOnlyList<string> newestFirstCandidates)
    {
        if (!string.IsNullOrWhiteSpace(current)
            && newestFirstCandidates.Contains(current, StringComparer.Ordinal))
        {
            return null;
        }

        return newestFirstCandidates.Count > 0 ? newestFirstCandidates[0] : null;
    }

    /// <summary>
    /// Converts a Linux path to its Windows form via wslpath. Null means no
    /// Windows path is available, which sends the caller to the xdg-open
    /// fallback instead of launching explorer.exe with a bogus argument.
    /// </summary>
    public string? TryConvertToWindowsPath(string folder)
    {
        if (_wslDistroName() is null)
        {
            return null;
        }

        try
        {
            using var conversion = _startProcess(new ProcessStartInfo
            {
                FileName = "wslpath",
                ArgumentList = { "-w", folder },
                UseShellExecute = false,
                RedirectStandardOutput = true,
            });
            if (conversion is null)
            {
                return null;
            }

            if (!conversion.WaitForExit(5000))
            {
                try
                {
                    conversion.Kill();
                }
                catch
                {
                }

                return null;
            }

            return ParseWslPathOutput(conversion.ExitCode, conversion.StandardOutput.ReadLine());
        }
        catch
        {
            // Missing wslpath binary, spawn failure, or unreadable output all
            // mean the conversion is unavailable, not that the folder is bad.
            return null;
        }
    }

    /// <summary>Reads the trimmed first wslpath line for exit code 0, else null.</summary>
    internal static string? ParseWslPathOutput(int exitCode, string? firstOutputLine)
    {
        if (exitCode != 0)
        {
            return null;
        }

        var line = firstOutputLine?.Trim();
        return string.IsNullOrWhiteSpace(line) ? null : line;
    }
}
