using System;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    private string? _photonPresetId;
    private int _photonPresetRevision;
    private int _photonNormalizationIndex;
    private double _photonParentActivityKBq = 100;

    public string[] PhotonNormalizationOptions { get; } = { "Emitted photons / second", "Parent-equivalent activity" };
    public bool HasEvaluatedPhotonPreset => _photonPresetId != null;
    public bool IsParentPhotonNormalization => IsDiscreteLinesMode && HasEvaluatedPhotonPreset && _photonNormalizationIndex == 1;
    public bool CanEditPhotonRate => !IsRadioactiveDecayMode && !IsParentPhotonNormalization;
    public int PhotonNormalizationIndex
    {
        get => _photonNormalizationIndex;
        set
        {
            if (!CanEditParameters || value is < 0 or > 1 || (value == 1 && !HasEvaluatedPhotonPreset)) return;
            if (SetField(ref _photonNormalizationIndex, value)) NotifyPhotonSettingsChanged();
        }
    }
    public double PhotonParentActivityKBq
    {
        get => _photonParentActivityKBq;
        set
        {
            if (!CanEditParameters || !double.IsFinite(value) || value <= 0 || value > 1e9) return;
            if (SetField(ref _photonParentActivityKBq, value)) NotifyPhotonSettingsChanged();
        }
    }
    private PhotonSourceSettings? SavedPhotonSource => _photonPresetId != null
        ? new(_photonPresetId, _photonPresetRevision, (PhotonNormalization)_photonNormalizationIndex,
            _photonParentActivityKBq, CoolingTimeMinutes * 60) : null;
    public PhotonSourceSettings? CurrentPhotonSource => IsDiscreteLinesMode ? SavedPhotonSource : null;

    public string DiscreteIntensityLabel => HasEvaluatedPhotonPreset ? "Yield / parent decay" : "Relative weight";
    public string PhotonSourceSummary
    {
        get
        {
            var d = _photonPresetId == null ? null : EquilibriumPhotonLibrary.Find(_photonPresetId);
            return d == null ? $"Relative weights · {EffectiveEmissionRate:G8} photons/s. Set the direct rate in Acquisition & MCA." :
                $"{d.SelectedYield:G8} selected photons per parent-equivalent decay. " +
                (IsParentPhotonNormalization ? $"{PhotonParentActivityKBq:G6} kBq before cooling → {EffectiveEmissionRate:G8} photons/s at acquisition start. " :
                    $"Direct rate: {EffectiveEmissionRate:G8} photons/s. ") +
                "The model excludes omitted emissions, source betas, cascade summing and random pileup.";
        }
    }

    public void ApplyDiscreteLinesPresetById(string id)
    {
        if (!CanEditParameters) return;
        int index = DiscreteLinePresets.ToList().FindIndex(p => p.Id == id);
        if (index < 0) throw new ArgumentException($"Unknown photon preset: {id}");
        SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
        _selectedDiscretePresetIndex = index;
        OnPropertyChanged(nameof(SelectedDiscretePresetIndex));
        ApplyDiscreteLinesPreset(DiscreteLinePresets[index]);
    }

    private void NotifyPhotonSettingsChanged()
    {
        InvalidateDetectorSpectrum();
        foreach (var name in new[] { nameof(HasEvaluatedPhotonPreset), nameof(IsParentPhotonNormalization), nameof(CanEditPhotonRate),
            nameof(PhotonNormalizationIndex), nameof(PhotonParentActivityKBq), nameof(CurrentPhotonSource),
            nameof(EffectiveEmissionRate), nameof(PhotonSourceSummary), nameof(DiscreteIntensityLabel) }) OnPropertyChanged(name);
        NotifyBatchIncrement();
    }

    private void HandleDiscreteLineEdit()
    {
        if (_photonPresetId != null)
        {
            try { new PhotonSourceSettings(_photonPresetId, _photonPresetRevision,
                (PhotonNormalization)_photonNormalizationIndex, _photonParentActivityKBq, CoolingTimeMinutes * 60).Validate(DiscreteLines.ToList()); }
            catch (ArgumentException)
            {
                _photonPresetId = null;
                _photonNormalizationIndex = 0;
                _selectedDiscretePresetIndex = -1;
                OnPropertyChanged(nameof(SelectedDiscretePresetIndex));
            }
        }
        if (_photonPresetId == null && _selectedDiscretePresetIndex >= 0)
            SelectedDiscretePresetIndex = -1;
        FormatDiscreteLinesAsText();
        NotifyPhotonSettingsChanged();
        UpdateRoiSeedingForCurrentMode();
        RefreshExpectedEmissionLines();
        SpectrumDisplayOptionsChanged?.Invoke();
    }
}
