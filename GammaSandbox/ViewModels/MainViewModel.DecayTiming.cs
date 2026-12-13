using System;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    private DecayTimingMode _decayTimingMode;
    private double _coincidenceWindowMicroseconds = 10;
    public string[] DecayTimingOptions { get; } = { "Automatic source policy", "Local decay block", "Legacy delayed response" };
    public int DecayTimingModeIndex
    {
        get => (int)_decayTimingMode;
        set
        {
            if (value is < 0 or > 2) return;
            if (SetField(ref _decayTimingMode, (DecayTimingMode)value)) NotifyTimingSettingsChanged();
        }
    }
    public double CoincidenceWindowMicroseconds
    {
        get => _coincidenceWindowMicroseconds;
        set
        {
            if (!double.IsFinite(value) || value < .000001 || value > 1e9) return;
            if (SetField(ref _coincidenceWindowMicroseconds, value)) NotifyTimingSettingsChanged();
        }
    }
    private SimulationConfig BuildTimingPreviewConfig() => new()
    {
        EmissionMode = SelectedEmissionMode,
        Nuclide = SelectedNuclide,
        NuclideMixture = ActiveNuclides.ToList(),
        DecayTimingMode = _decayTimingMode,
        CoincidenceWindowSeconds = _coincidenceWindowMicroseconds * 1.0e-6
    };
    private string ResolveDecayTimingPolicy() => DecayTiming.Resolve(BuildTimingPreviewConfig());
    internal string? EffectiveDecayPolicy
    {
        get
        {
            try { return ResolveDecayTimingPolicy(); }
            catch (ArgumentException) { return null; }
        }
    }
    public string DecayTimingCutoffLabel
    {
        get
        {
            try
            {
                return ResolveDecayTimingPolicy() == DecayTiming.LocalPolicy
                    ? "Decay-event energy-deposition cutoff (µs):"
                    : "Daughter mean-lifetime cutoff (µs):";
            }
            catch (ArgumentException) { return "Decay-event cutoff (µs):"; }
        }
    }
    public bool HasLateDecayWarning => !string.IsNullOrEmpty(LateDecayWarningText);
    public string LateDecayWarningText
    {
        get
        {
            var metadata = _currentSpectrum?.Metadata;
            if (metadata?.TimingDiagnostics?.LateDecays is { Count: > 0 } late &&
                metadata.CoincidenceWindowSeconds is not (> 0 and < double.PositiveInfinity) && late.Values.Any(v => v > 0))
                return $"Late IT decays were gated out. The recorded cutoff is unknown. " +
                    string.Join(", ", late.Where(p => p.Value > 0).Select(p => $"{p.Key} ({p.Value:N0})"));
            return DecayTiming.FormatLateDecayWarning(metadata) ?? string.Empty;
        }
    }
    public string DecayTimingSummary
    {
        get
        {
            try
            {
                var previewConfig = BuildTimingPreviewConfig();
                string resolved = DecayTiming.Resolve(previewConfig);
                string summary = resolved == DecayTiming.LocalPolicy
                    ? $"Effective policy: Local decay block. Energy deposited in [0, {CoincidenceWindowMicroseconds:G8}) µs after the initiating decay or photon emission is summed into one simulated event. Later deposits are discarded, not recorded as separate pulses. Most prompt cascades already fit within the default cutoff. Descendant continuation stops at defined inventory boundaries."
                    : "Effective policy: Legacy delayed response. Suppresses continuation through radioactive ground-state daughters whose mean lifetime exceeds the cutoff. This is not a strict energy-deposition time gate; delayed isomer emissions may be combined outside its nominal bounds. Automatic preserves this compatibility behavior for the applicable delayed-response sources.";
                string? advisory = DecayTiming.BuildProvenanceAdvisory(previewConfig, resolved);
                if (!string.IsNullOrEmpty(advisory)) summary += "\n" + advisory;
                return summary;
            }
            catch (ArgumentException ex) { return ex.Message; }
        }
    }
    private void NotifyTimingSettingsChanged()
    {
        InvalidateDetectorSpectrum();
        OnPropertyChanged(nameof(DecayTimingModeIndex));
        OnPropertyChanged(nameof(CoincidenceWindowMicroseconds));
        NotifyDecayTimingPresentationChanged();
        NotifyBatchIncrement();
    }
    private void NotifyDecayTimingPresentationChanged()
    {
        OnPropertyChanged(nameof(DecayTimingCutoffLabel));
        OnPropertyChanged(nameof(DecayTimingSummary));
        OnPropertyChanged(nameof(HasLateDecayWarning));
        OnPropertyChanged(nameof(LateDecayWarningText));
    }
}
