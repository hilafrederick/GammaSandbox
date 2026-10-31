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
    public string DecayTimingSummary
    {
        get
        {
            try
            {
                var config = new SimulationConfig { EmissionMode = SelectedEmissionMode, Nuclide = SelectedNuclide,
                    NuclideMixture = ActiveNuclides.ToList(), DecayTimingMode = _decayTimingMode };
                return DecayTiming.Resolve(config) == DecayTiming.LocalPolicy
                    ? $"Local response window: [0, {CoincidenceWindowMicroseconds:G8}) µs from the initiating decay/emission. Nuclear continuation stops at defined inventory boundaries; no random pileup."
                    : "Legacy response: mean-lifetime ground-state cutoff; delayed isomer emissions may be combined outside the nominal window. Preserves historical calibration responses.";
            }
            catch (ArgumentException ex) { return ex.Message; }
        }
    }
    private void NotifyTimingSettingsChanged()
    {
        InvalidateDetectorSpectrum();
        OnPropertyChanged(nameof(DecayTimingModeIndex));
        OnPropertyChanged(nameof(CoincidenceWindowMicroseconds));
        OnPropertyChanged(nameof(DecayTimingSummary));
        NotifyBatchIncrement();
    }
}
