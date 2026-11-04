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
    private string ResolveDecayTimingPolicy() => DecayTiming.Resolve(new SimulationConfig
    {
        EmissionMode = SelectedEmissionMode, Nuclide = SelectedNuclide,
        NuclideMixture = ActiveNuclides.ToList(), DecayTimingMode = _decayTimingMode
    });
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
    public string DecayTimingSummary
    {
        get
        {
            try
            {
                return ResolveDecayTimingPolicy() == DecayTiming.LocalPolicy
                    ? $"Effective policy: Local decay block. Energy deposited in [0, {CoincidenceWindowMicroseconds:G8}) µs after the initiating decay or photon emission is summed into one simulated event. Later deposits are discarded, not recorded as separate pulses. Most prompt cascades already fit within the default cutoff. Descendant continuation stops at defined inventory boundaries."
                    : "Effective policy: Legacy delayed response. Suppresses continuation through radioactive ground-state daughters whose mean lifetime exceeds the cutoff. This is not a strict energy-deposition time gate; delayed isomer emissions may be combined outside its nominal bounds. Automatic preserves this compatibility behavior for the applicable delayed-response sources.";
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
    }
}
