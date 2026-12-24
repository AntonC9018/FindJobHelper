using System.ComponentModel;
using System.Diagnostics;

namespace FindJobHelper.Generation;

/// <summary>Why <c>xelatex --version</c> did not succeed.</summary>
internal abstract record XeLatexProbeFailure
{
    private XeLatexProbeFailure()
    {
    }

    public abstract string Description { get; }

    public sealed record StartError(string Error) : XeLatexProbeFailure
    {
        public override string Description => $"could not be run: {Error}";
    }

    public sealed record TimedOut(TimeSpan Timeout) : XeLatexProbeFailure
    {
        public override string Description =>
            FormattableString.Invariant($"timed out after {Timeout.TotalSeconds} s");
    }

    public sealed record NonzeroExit(int ExitCode, string? FirstErrorLine) : XeLatexProbeFailure
    {
        public override string Description
        {
            get
            {
                if (FirstErrorLine is null)
                {
                    return $"exit code {ExitCode}";
                }

                return $"exit code {ExitCode}: {FirstErrorLine}";
            }
        }
    }
}

internal static class XeLatexProbe
{
    // Bounds the wait for stderr when a surviving descendant keeps the pipe open.
    private static readonly TimeSpan ErrorOutputTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Returns <see langword="null"/> when the executable runs.</summary>
    public static XeLatexProbeFailure? Run(string xelatexPath, TimeSpan timeout)
    {
        try
        {
            using var process = Process.Start(CreateStartInfo(xelatexPath));
            if (process is null)
            {
                return new XeLatexProbeFailure.StartError("no process was created");
            }

            var firstErrorLine = new TaskCompletionSource<string?>();
            process.OutputDataReceived += static (_, _) => { };
            process.ErrorDataReceived += (_, eventArgs) =>
                CaptureFirstLine(firstErrorLine, eventArgs.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            TryCloseStandardInput(process);

            if (!process.WaitForExit(timeout))
            {
                TryKillProcess(process);
                return new XeLatexProbeFailure.TimedOut(timeout);
            }

            if (process.ExitCode == 0)
            {
                return null;
            }

            string? errorLine = null;
            if (firstErrorLine.Task.Wait(ErrorOutputTimeout))
            {
                errorLine = firstErrorLine.Task.Result;
            }

            return new XeLatexProbeFailure.NonzeroExit(process.ExitCode, errorLine);
        }
        catch (Exception exception) when (IsProcessFailure(exception))
        {
            return new XeLatexProbeFailure.StartError(exception.Message);
        }
    }

    private static ProcessStartInfo CreateStartInfo(string xelatexPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = xelatexPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("--version");
        return startInfo;
    }

    private static void CaptureFirstLine(TaskCompletionSource<string?> firstLine, string? line)
    {
        if (line is null)
        {
            firstLine.TrySetResult(null);
            return;
        }
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        firstLine.TrySetResult(line.Trim());
    }

    private static bool IsProcessFailure(Exception exception)
    {
        if (exception is Win32Exception)
        {
            return true;
        }
        if (exception is IOException)
        {
            return true;
        }
        if (exception is InvalidOperationException)
        {
            return true;
        }
        if (exception is UnauthorizedAccessException)
        {
            return true;
        }
        if (exception is NotSupportedException)
        {
            return true;
        }

        return false;
    }

    private static void TryCloseStandardInput(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (Exception exception) when (
            exception is IOException
                or InvalidOperationException)
        {
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (AggregateException)
        {
        }
        catch (Exception exception) when (IsProcessFailure(exception))
        {
        }
    }
}
