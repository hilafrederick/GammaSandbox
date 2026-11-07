using System;
using System.Collections.Generic;

namespace GammaSandbox.Models;

public enum EfficiencyKind { Unavailable, Fepe, Apparent }

// Immutable normalization/interpretation, independent of mutable measured counts.
public sealed record EfficiencyAssessment
{
    public EfficiencyKind Kind { get; init; }
    public double EnergyKeV { get; init; }
    public double EmittedPhotons { get; init; }
    public string Status { get; init; } = "Awaiting acquisition";
    public string Details { get; init; } = "Acquire a spectrum before calculating an efficiency.";
    public bool PotentialSumming { get; init; }
    public bool CanCalculate => Kind != EfficiencyKind.Unavailable && double.IsFinite(EmittedPhotons) && EmittedPhotons > 0;
    public string KindDisplay => Kind switch { EfficiencyKind.Fepe => "FEPE", EfficiencyKind.Apparent => "Apparent", _ => "Unavailable" };
    public string BadgeBackground => Kind switch { EfficiencyKind.Fepe => "#DCFCE7", EfficiencyKind.Apparent => "#FEF3C7", _ => "#F1F5F9" };
    public string BadgeForeground => Kind switch { EfficiencyKind.Fepe => "#166534", EfficiencyKind.Apparent => "#92400E", _ => "#475569" };
    public const string UncertaintyNote = "Statistical counting uncertainty only; unresolved interference, coincidence summing and normalization uncertainties are not included.";
    public static EfficiencyAssessment AwaitingAcquisition { get; } = new();
    public static EfficiencyAssessment Unavailable(string status, string details) => new() { Status = status, Details = details };

    public double? Percent(double netCounts) => CanCalculate ? Math.Max(0, netCounts / EmittedPhotons * 100) : null;
    public double? UncertaintyPercent(double countingSigma) => CanCalculate ? Math.Max(0, countingSigma / EmittedPhotons * 100) : null;

    public string Display(double netCounts, double countingSigma)
    {
        if (!CanCalculate) return "—";
        double value = Percent(netCounts)!.Value, sigma = UncertaintyPercent(countingSigma)!.Value;
        string format = value >= 1 ? "F2" : value >= .01 || value <= 0 ? "F3" : "E2";
        return $"{value.ToString(format)}% ± {sigma.ToString(format)}%";
    }

    public string StatusDisplay(double netCounts, double countingSigma, bool manual)
    {
        var messages = new List<string> { Status };
        if (CanCalculate)
        {
            if (PotentialSumming) messages.Add("Summing possible");
            if (netCounts <= 0) messages.Add("No positive net area");
            else if (countingSigma / netCounts > .2) messages.Add("Low statistics");
        }
        if (manual) messages.Add("Manual bounds");
        return string.Join(" · ", messages);
    }

    public string DetailsDisplay(double netCounts, double countingSigma, bool manual)
    {
        var messages = new List<string> { Details };
        if (CanCalculate)
        {
            messages.Add($"Normalization: {EnergyKeV:F3} keV line, {EmittedPhotons:G8} emitted photons.");
            if (PotentialSumming)
                messages.Add("The source library includes cascade/sum emissions. Coincidence summing may change the peak area; no summing correction is applied.");
            if (netCounts <= 0)
                messages.Add("The ROI has no positive net area; the displayed nonnegative ratio is not evidence of a detected peak.");
            else if (countingSigma / netCounts > .2)
                messages.Add("The relative statistical uncertainty exceeds 20%; the result has low statistical precision.");
            messages.Add(UncertaintyNote);
        }
        if (manual) messages.Add("ROI boundaries were selected manually; verify that the limits include the intended peak and suitable background regions.");
        return string.Join(Environment.NewLine, messages);
    }
}
