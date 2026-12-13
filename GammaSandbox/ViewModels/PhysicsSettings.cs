using System;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    private PhysicsConfiguration _physics = PhysicsConfiguration.Default;
    private bool _spectrumPhysicsInvalidated;
    private string? _configurationSpectrumPhysicsSummary;
    public PhysicsConfiguration Physics
    {
        get => _physics;
        set
        {
            if (!CanEditParameters) throw new InvalidOperationException("Physics settings are frozen during acquisition or trajectory generation. Stop the active operation first.");
            var impact = PreviewDirectPhysicsChange(value);
            if (!impact.Changes.Physics) return;
            _physics = value;
            InvalidateAppliedPhysics();
            StatusText = "Physics changed. Existing spectrum retains its physics metadata; the next acquisition starts a new spectrum.";
        }
    }

    public ConfigurationImpact PreviewDirectPhysicsChange(PhysicsConfiguration value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        bool changed = value != _physics;
        return new(new ConfigurationChanges(changed ? [SetupSection.Physics] : [],
            Spectrum: changed, Physics: changed), RetainedResults, DirectPhysics: true);
    }

    private void InvalidateAppliedPhysics()
    {
        _spectrumPhysicsInvalidated = CurrentSpectrum != null;
        DeleteSharedEngineStatus();
        ClearTrajectories();
        NotifyPhysicsSettings();
        OnPropertyChanged(nameof(IsSpectrumStale));
        OnPropertyChanged(nameof(CanContinue));
        NotifyAcquisitionState();
    }

    public string[] EmConstructorNames { get; } = { "Standard EM Option 1", "Standard EM Option 2", "Standard EM Option 3", "Standard EM Option 4", "Livermore", "Penelope" };
    public string[] ProcessOverrideNames { get; } = { "Use constructor default", "Enabled", "Disabled (experimental)" };
    public int EmConstructorIndex { get => (int)Physics.Constructor; set => EditPhysics(Physics with { Constructor = (EmConstructor)value }); }
    public decimal GammaProductionCutMm { get => (decimal)Physics.GammaCutMm; set => EditPhysics(Physics with { GammaCutMm = (double)value }); }
    public decimal ElectronProductionCutMm { get => (decimal)Physics.ElectronCutMm; set => EditPhysics(Physics with { ElectronCutMm = (double)value }); }
    public decimal PositronProductionCutMm { get => (decimal)Physics.PositronCutMm; set => EditPhysics(Physics with { PositronCutMm = (double)value }); }
    public int FluorescenceOverrideIndex { get => (int)Physics.Fluorescence; set => EditPhysics(Physics with { Fluorescence = (ProcessOverride)value }); }
    public int AugerOverrideIndex { get => (int)Physics.Auger; set => EditPhysics(Physics with { Auger = (ProcessOverride)value }); }
    public int RayleighOverrideIndex { get => (int)Physics.Rayleigh; set => EditPhysics(Physics with { Rayleigh = (ProcessOverride)value }); }
    public int BremsstrahlungOverrideIndex { get => (int)Physics.Bremsstrahlung; set => EditPhysics(Physics with { Bremsstrahlung = (ProcessOverride)value }); }
    public bool CorrelatedGamma { get => Physics.CorrelatedGamma; set => EditPhysics(Physics with { CorrelatedGamma = value }); }
    public string PhysicsDescription => Physics.Description + " " + ConstructorExplanation(Physics.Constructor);
    private static string ConstructorExplanation(EmConstructor c) => c switch
    {
        EmConstructor.StandardOption1 or EmConstructor.StandardOption2 => "Options 1 and 2 use different standard transport settings and omit Rayleigh. The retained radioactive-decay constructor enables atomic relaxation. Compare them for the energy range and geometry of your experiment.",
        EmConstructor.StandardOption3 => "Option 3 uses standard EM models and transport settings with atomic relaxation and Rayleigh.",
        EmConstructor.StandardOption4 => "Option 4 uses its own combination of low-energy and standard EM models. This is GammaSandbox's established default.",
        EmConstructor.Livermore => "Livermore uses evaluated low-energy photon/electron data with standard models at higher energies.",
        _ => "Penelope uses Penelope low-energy models with standard models at higher energies."
    };
    public string PhysicsValidationMessage { get; private set; } = "";
    internal string? RejectedPhysicsEditor { get; private set; }
    public string SpectrumPhysicsSummary => CurrentSpectrum?.Metadata.Physics?.Summary ?? _configurationSpectrumPhysicsSummary ?? "No native physics provenance recorded for the displayed spectrum.";
    public void ResetPhysicsDefaults() => EditPhysics(PhysicsConfiguration.Default);
    private void EditPhysics(PhysicsConfiguration value, [System.Runtime.CompilerServices.CallerMemberName] string? editor = null)
    {
        try { Physics = value; PhysicsValidationMessage = ""; }
        catch (ArgumentException e) { PhysicsValidationMessage = e.Message; }
        catch (InvalidOperationException e) { PhysicsValidationMessage = e.Message; }
        RejectedPhysicsEditor = PhysicsValidationMessage.Length == 0 ? null : editor;
        NotifyPhysicsSettings();
    }
    private void NotifyPhysicsSettings()
    {
        foreach (var name in new[] { nameof(Physics), nameof(EmConstructorIndex), nameof(GammaProductionCutMm), nameof(ElectronProductionCutMm), nameof(PositronProductionCutMm), nameof(FluorescenceOverrideIndex), nameof(AugerOverrideIndex), nameof(RayleighOverrideIndex), nameof(BremsstrahlungOverrideIndex), nameof(CorrelatedGamma), nameof(PhysicsDescription), nameof(PhysicsValidationMessage), nameof(SpectrumPhysicsSummary) })
            OnPropertyChanged(name);
    }
}
