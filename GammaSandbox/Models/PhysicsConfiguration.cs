using System;
using System.Text.Json.Serialization;

namespace GammaSandbox.Models;

[JsonConverter(typeof(JsonStringEnumConverter<EmConstructor>))]
public enum EmConstructor
{
    [JsonStringEnumMemberName("standard_option1")] StandardOption1,
    [JsonStringEnumMemberName("standard_option2")] StandardOption2,
    [JsonStringEnumMemberName("standard_option3")] StandardOption3,
    [JsonStringEnumMemberName("standard_option4")] StandardOption4,
    [JsonStringEnumMemberName("livermore")] Livermore,
    [JsonStringEnumMemberName("penelope")] Penelope
}

[JsonConverter(typeof(JsonStringEnumConverter<ProcessOverride>))]
public enum ProcessOverride
{
    [JsonStringEnumMemberName("default")] ConstructorDefault,
    [JsonStringEnumMemberName("enabled")] Enabled,
    [JsonStringEnumMemberName("disabled")] Disabled
}

/// <summary>Immutable requested configuration. All ranges are in mm; no tracking cutoffs.</summary>
public sealed record PhysicsConfiguration
{
    [JsonPropertyName("constructor")] public EmConstructor Constructor { get; init; } = EmConstructor.StandardOption4;
    [JsonPropertyName("gammaCutMm")] public double GammaCutMm { get; init; } = 0.1;
    [JsonPropertyName("electronCutMm")] public double ElectronCutMm { get; init; } = 0.1;
    [JsonPropertyName("positronCutMm")] public double PositronCutMm { get; init; } = 0.1;
    [JsonPropertyName("fluorescence")] public ProcessOverride Fluorescence { get; init; }
    [JsonPropertyName("auger")] public ProcessOverride Auger { get; init; }
    [JsonPropertyName("rayleigh")] public ProcessOverride Rayleigh { get; init; }
    [JsonPropertyName("bremsstrahlung")] public ProcessOverride Bremsstrahlung { get; init; }
    [JsonPropertyName("correlatedGamma")] public bool CorrelatedGamma { get; init; } = true;
    public static PhysicsConfiguration Default { get; } = new();
    [JsonIgnore] public string NativeConstructorName => Constructor switch
    {
        EmConstructor.Livermore => "G4EmLivermore",
        EmConstructor.Penelope => "G4EmPenelope",
        _ => $"G4EmStandard_opt{(int)Constructor + 1}"
    };

    public void Validate()
    {
        if (!Enum.IsDefined(Constructor)) throw new ArgumentException("Unknown electromagnetic constructor.");
        foreach (var (name, value) in new[] { ("Gamma", GammaCutMm), ("Electron", ElectronCutMm), ("Positron", PositronCutMm) })
            if (!double.IsFinite(value) || value < 0.000001 || value > 1000)
                throw new ArgumentException($"{name} production range cut must be finite and between 0.000001 and 1000 mm.");
        foreach (var value in new[] { Fluorescence, Auger, Rayleigh, Bremsstrahlung })
            if (!Enum.IsDefined(value)) throw new ArgumentException("Unknown physics process override.");
        if (Rayleigh == ProcessOverride.Enabled && Constructor is EmConstructor.StandardOption1 or EmConstructor.StandardOption2)
            throw new ArgumentException("Option 1 and Option 2 do not register Rayleigh scattering. Use constructor default or Disabled, or select another constructor.");
        bool fluo = Fluorescence != ProcessOverride.Disabled;
        if (Auger == ProcessOverride.Enabled && !fluo)
            throw new ArgumentException("Auger emission requires atomic relaxation (fluorescence) to be enabled in Geant4. Enable fluorescence or use the Auger constructor default.");
    }

    [JsonIgnore] public bool IsExperimental => !CorrelatedGamma || Fluorescence == ProcessOverride.Disabled || Auger == ProcessOverride.Disabled || Rayleigh == ProcessOverride.Disabled || Bremsstrahlung == ProcessOverride.Disabled;
    [JsonIgnore] public string Description => $"{ConstructorLabel(Constructor)}. " + (IsExperimental ? "Experimental: one or more physical processes or correlations are explicitly disabled. " : "") +
        "Production cuts govern secondary production, not tracking-energy cutoffs for existing particles. Bremsstrahlung applies to transported electrons and positrons only. Atomic de-excitation retains the baseline ignore-production-cuts policy. " +
        (CorrelatedGamma
            ? "Gamma-gamma angular correlation W(θ) is enabled in Geant4 PreInit."
            : "Gamma-gamma angular correlation W(θ) is disabled (isotropic cascade emission).");
    public static string ConstructorLabel(EmConstructor value) => value switch
    {
        EmConstructor.Livermore => "Livermore",
        EmConstructor.Penelope => "Penelope",
        _ => $"Standard EM Option {(int)value + 1}"
    };
}

/// <summary>Native observations after process construction and cut application.</summary>
public sealed record EffectivePhysicsConfiguration
{
    [JsonPropertyName("constructorName")] public string ConstructorName { get; init; } = "";
    [JsonPropertyName("geant4Version")] public string Geant4Version { get; init; } = "";
    [JsonPropertyName("gammaCutMm")] public double GammaCutMm { get; init; }
    [JsonPropertyName("electronCutMm")] public double ElectronCutMm { get; init; }
    [JsonPropertyName("positronCutMm")] public double PositronCutMm { get; init; }
    [JsonPropertyName("fluorescence")] public bool Fluorescence { get; init; }
    [JsonPropertyName("augerParameter")] public bool AugerParameter { get; init; }
    [JsonPropertyName("auger")] public bool Auger { get; init; }
    [JsonPropertyName("deexcitationIgnoreCut")] public bool DeexcitationIgnoreCut { get; init; }
    [JsonPropertyName("rayleigh")] public bool Rayleigh { get; init; }
    [JsonPropertyName("electronBremsstrahlung")] public bool ElectronBremsstrahlung { get; init; }
    [JsonPropertyName("positronBremsstrahlung")] public bool PositronBremsstrahlung { get; init; }
    [JsonPropertyName("gammaGeneralProcess")] public bool GammaGeneralProcess { get; init; }
    [JsonPropertyName("correlatedGamma")] public bool? CorrelatedGamma { get; init; }
    [JsonPropertyName("maxTwoJ")] public int? MaxTwoJ { get; init; }
}

public sealed record PhysicsProvenance
{
    [JsonPropertyName("requested")] public PhysicsConfiguration Requested { get; init; } = new();
    [JsonPropertyName("constructorDefaults")] public ResolvedProcessDefaults? ConstructorDefaults { get; init; }
    [JsonPropertyName("effective")] public EffectivePhysicsConfiguration Effective { get; init; } = new();

    private static string FormatEffectiveCorrelatedGamma(bool? value, int? maxTwoJ) => value switch
    {
        true => maxTwoJ is int limit ? $"true (maxTwoJ={limit})" : "true",
        false => "false",
        null => "unrecorded (historical Geant4 default false)"
    };

    [JsonIgnore] public string Summary => (Requested.IsExperimental ? "Experimental; " : "") +
        $"{Effective.Geant4Version}; {PhysicsConfiguration.ConstructorLabel(Requested.Constructor)} [{Effective.ConstructorName}]; " +
        $"cuts γ/e−/e+: {Effective.GammaCutMm:G6}/{Effective.ElectronCutMm:G6}/{Effective.PositronCutMm:G6} mm; " +
        $"fluorescence={Effective.Fluorescence}, Auger={Effective.Auger} (parameter={Effective.AugerParameter}), ignore cuts={Effective.DeexcitationIgnoreCut}, " +
        $"Rayleigh={Effective.Rayleigh}, bremsstrahlung e−/e+={Effective.ElectronBremsstrahlung}/{Effective.PositronBremsstrahlung}, " +
        $"correlatedGamma={FormatEffectiveCorrelatedGamma(Effective.CorrelatedGamma, Effective.MaxTwoJ)}; " +
        $"requested F/A/R/B/γcorr={Requested.Fluorescence}/{Requested.Auger}/{Requested.Rayleigh}/{Requested.Bremsstrahlung}/{Requested.CorrelatedGamma}; " +
        "constructor defaults F/A/R/e−B/e+B/γcorr=" + (ConstructorDefaults is { } d
            ? $"{d.Fluorescence}/{d.Auger}/{d.Rayleigh}/{d.ElectronBremsstrahlung}/{d.PositronBremsstrahlung}/{(d.CorrelatedGamma?.ToString() ?? "unrecorded")}" : "unknown");
}

public sealed record ResolvedProcessDefaults
{
    [JsonPropertyName("fluorescence")] public bool Fluorescence { get; init; }
    [JsonPropertyName("auger")] public bool Auger { get; init; }
    [JsonPropertyName("deexcitationIgnoreCut")] public bool DeexcitationIgnoreCut { get; init; }
    [JsonPropertyName("rayleigh")] public bool Rayleigh { get; init; }
    [JsonPropertyName("electronBremsstrahlung")] public bool ElectronBremsstrahlung { get; init; }
    [JsonPropertyName("positronBremsstrahlung")] public bool PositronBremsstrahlung { get; init; }
    [JsonPropertyName("correlatedGamma")] public bool? CorrelatedGamma { get; init; }
}
