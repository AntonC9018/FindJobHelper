using System.Globalization;
using System.Text.RegularExpressions;

namespace FindJobHelper.CVGeneration;

internal sealed partial class LatexmkProgressParser
{
    private readonly object _sync = new();
    private readonly IProgressReporter _progress;
    private readonly LatexRenderProgressPlan _renderProgressPlan;
    private readonly HashSet<int> _startedXeLatexPasses = [];
    private readonly HashSet<int> _completedXeLatexPasses = [];
    private readonly HashSet<int> _startedPdfConversionPasses = [];
    private readonly HashSet<CompletedRenderBullet> _completedRenderBullets = [];
    private int? _activeXeLatexPass;
    private LatexRenderBullet? _activeRenderBullet;
    private string? _overrunDetail;

    public LatexmkProgressParser(
        IProgressReporter progress,
        LatexRenderProgressPlan? renderProgressPlan = null)
    {
        ArgumentNullException.ThrowIfNull(progress);
        _progress = progress;
        _renderProgressPlan =
            renderProgressPlan ?? LatexRenderProgressPlan.Empty;
        Report();
    }

    public int StartedXeLatexPassCount
    {
        get
        {
            lock (_sync)
            {
                return _startedXeLatexPasses.Count;
            }
        }
    }

    public int StartedPdfConversionPassCount
    {
        get
        {
            lock (_sync)
            {
                return _startedPdfConversionPasses.Count;
            }
        }
    }

    public void ParseLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        lock (_sync)
        {
            var run = RuleRunRegex().Match(line);
            if (TryParseRunNumber(run, out var passNumber))
            {
                switch (run.Groups["rule"].Value)
                {
                    case "xelatex":
                        _activeXeLatexPass = passNumber;
                        _activeRenderBullet = null;
                        _startedXeLatexPasses.Add(passNumber);
                        if (passNumber > CvTemplate.ExpectedXeLatexPassCount)
                        {
                            _overrunDetail =
                                $"Rendering PDF — taking longer than expected: XeLaTeX pass {passNumber}; expected {CvTemplate.ExpectedXeLatexPassCount}";
                        }
                        Report();
                        return;
                    case "xdvipdfmx":
                        _activeRenderBullet = null;
                        _startedPdfConversionPasses.Add(passNumber);
                        if (passNumber
                            > CvTemplate.ExpectedPdfConversionPassCount)
                        {
                            _overrunDetail =
                                $"Rendering PDF — taking longer than expected: xdvipdfmx pass {passNumber}; expected {CvTemplate.ExpectedPdfConversionPassCount}";
                        }
                        Report();
                        return;
                }
            }

            if (TryResolveRenderBullet(
                    line,
                    out var markerPass,
                    out var marker,
                    out var bullet))
            {
                _activeRenderBullet = bullet;
                if (marker.Event == LatexProgressMarkerEvent.Completed)
                {
                    _completedRenderBullets.Add(new(
                        markerPass,
                        marker.Id));
                }
                Report();
                return;
            }

            if (TryCompleteActivePass(line, out var activePass))
            {
                CompleteMissingBullets(activePass);
                _activeXeLatexPass = null;
                _activeRenderBullet = null;
                Report();
            }
        }
    }

    public void CompleteConversionAndValidation()
    {
        lock (_sync)
        {
            var totalWorkUnits = CvTemplate.GetPdfWorkUnitCount(
                _renderProgressPlan.Bullets.Length);
            _progress.Report(new(
                CompletedWorkUnits: totalWorkUnits,
                TotalWorkUnits: totalWorkUnits,
                Detail: CurrentDetail()));
        }
    }

    private void Report()
    {
        var completedExpectedPasses = _completedXeLatexPasses.Count(
            static pass =>
                pass <= CvTemplate.ExpectedXeLatexPassCount);
        var completedExpectedBullets = _completedRenderBullets.Count(
            static completion =>
                completion.Pass <= CvTemplate.ExpectedXeLatexPassCount);
        var totalWorkUnits = CvTemplate.GetPdfWorkUnitCount(
            _renderProgressPlan.Bullets.Length);
        _progress.Report(new(
            CompletedWorkUnits:
                completedExpectedPasses + completedExpectedBullets,
            TotalWorkUnits: totalWorkUnits,
            Detail: CurrentDetail()));
    }

    private void CompleteMissingBullets(int pass)
    {
        foreach (var bullet in _renderProgressPlan.Bullets)
        {
            _completedRenderBullets.Add(new(
                pass,
                bullet.MarkerId));
        }
    }

    private string CurrentDetail()
    {
        var baseDetail = _overrunDetail ?? "Rendering PDF";
        if (_activeXeLatexPass is not { } pass)
        {
            return baseDetail;
        }
        if (_activeRenderBullet is not { } bullet)
        {
            return baseDetail;
        }

        var expectedPassCount = CvTemplate.ExpectedXeLatexPassCount.ToString(CultureInfo.InvariantCulture);
        var passText = pass.ToString(CultureInfo.InvariantCulture);
        var passDetail = pass <= CvTemplate.ExpectedXeLatexPassCount
            ? $"{passText}/{expectedPassCount}"
            : passText;
        var itemNumber = bullet.ItemNumber.ToString(CultureInfo.InvariantCulture);
        var itemCount = bullet.ItemCount.ToString(CultureInfo.InvariantCulture);
        var markerNumber = bullet.MarkerId.Value.ToString(CultureInfo.InvariantCulture);
        var totalBullets = _renderProgressPlan.Bullets.Length.ToString(CultureInfo.InvariantCulture);
        return $"{baseDetail} — XeLaTeX {passDetail} — {bullet.Section} / {bullet.ExperienceTitle} — bullet {itemNumber}/{itemCount} ({markerNumber}/{totalBullets} overall)";
    }

    private readonly record struct CompletedRenderBullet(
        int Pass,
        LatexProgressMarkerId MarkerId);

    private static bool TryParseRunNumber(Match run, out int passNumber)
    {
        passNumber = default;
        if (!run.Success)
        {
            return false;
        }
        if (!int.TryParse(
                run.Groups["number"].Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out passNumber))
        {
            return false;
        }

        if (passNumber > 0)
        {
            return true;
        }

        return false;
    }

    private bool TryResolveRenderBullet(
        string line,
        out int markerPass,
        out LatexProgressMarker marker,
        out LatexRenderBullet bullet)
    {
        markerPass = default;
        marker = default;
        bullet = default;
        if (_activeXeLatexPass is not { } activePass)
        {
            return false;
        }
        if (!LatexProgressMarkerProtocol.TryParse(line, out marker))
        {
            return false;
        }
        if (!_renderProgressPlan.TryGetBullet(marker.Id, out bullet))
        {
            return false;
        }

        markerPass = activePass;
        return true;
    }

    private bool TryCompleteActivePass(string line, out int activePass)
    {
        activePass = default;
        if (_activeXeLatexPass is not { } pass)
        {
            return false;
        }
        if (!line.Contains(
                "Output written on main.xdv",
                StringComparison.Ordinal))
        {
            return false;
        }
        if (!_completedXeLatexPasses.Add(pass))
        {
            return false;
        }

        activePass = pass;
        return true;
    }

    [GeneratedRegex(
        @"Run number (?<number>\d+) of rule '(?<rule>xelatex|xdvipdfmx)'",
        RegexOptions.CultureInvariant)]
    private static partial Regex RuleRunRegex();
}
