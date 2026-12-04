using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace GammaSandbox.Models;

/// <summary>
/// Identifies which sections of an experiment configuration are stored and applied by a setup template.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SetupTemplateScope
{
    FullSetup,
    Source,
    Detector,
    Environment,
    Acquisition,
    Physics,
    Materials
}

/// <summary>
/// Strategy applied when an incoming custom material shares an ID with an existing workspace material whose definition differs.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MaterialConflictResolution
{
    Abort,
    KeepExisting,
    OverwriteExisting,
    ImportAsCopy
}

/// <summary>
/// Controls how a template's bundled custom materials interact with unrelated materials in the target workspace.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TemplateMaterialMergeMode
{
    MergeWithWorkspace,
    ReplaceWorkspace
}

/// <summary>
/// Outcome recorded for each custom material processed while applying a setup template.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MaterialResolutionAction
{
    Added,
    MatchedIdentical,
    KeptExisting,
    OverwroteExisting,
    ImportedAsCopy,
    ReplacedWorkspace
}

public sealed record TemplateNuclideItem(
    string NuclideId,
    string NuclideName,
    double ActivityKBq,
    bool IsEnabled,
    double CoolingTimeMinutes,
    double LiveTimeSeconds,
    ActivitySupport? Support = null);

public sealed record TemplateDiscreteLineItem(
    double EnergyKeV,
    double Intensity,
    string Description);

public sealed record TemplateSpectrumBinItem(
    double MinEnergyKeV,
    double MaxEnergyKeV,
    double Weight);

/// <summary>
/// Serialized source emission, sample container, matrix, and encapsulation configuration.
/// </summary>
public sealed class SourceTemplateData
{
    public SourceEmissionMode SelectedEmissionMode { get; set; } = SourceEmissionMode.RadioactiveDecay;
    public int SelectedCocktailPresetIndex { get; set; } = -1;
    public string? SelectedCocktailPresetId { get; set; }
    public int SelectedAddNuclideIndex { get; set; }
    public string? SelectedAddNuclideId { get; set; }
    public int SelectedNuclideIndex { get; set; } = 1;
    public string? SelectedNuclideId { get; set; }
    public double ActivityKBq { get; set; } = 37.0;
    public double CoolingTimeMinutes { get; set; }
    public double LiveTimeSeconds { get; set; } = 60.0;
    public List<TemplateNuclideItem> ActiveNuclides { get; set; } = new();

    public int SelectedDiscretePresetIndex { get; set; }
    public string? SelectedDiscretePresetId { get; set; }
    public PhotonSourceSettings? PhotonSource { get; set; }
    public double NewLineEnergyKeV { get; set; }
    public double NewLineIntensity { get; set; }
    public string NewLineDescription { get; set; } = string.Empty;
    public string DiscreteLinesTextInput { get; set; } = string.Empty;
    public List<TemplateDiscreteLineItem> DiscreteLines { get; set; } = new();

    public int SelectedSpectrumPresetIndex { get; set; }
    public string? SelectedSpectrumPresetId { get; set; }
    public string SpectrumBinsTextInput { get; set; } = string.Empty;
    public List<TemplateSpectrumBinItem> SpectrumBins { get; set; } = new();

    public string SourceGeometry { get; set; } = "point_disk";
    public int SelectedSourceGeometryIndex { get; set; }
    public int SelectedContainerPresetIndex { get; set; }
    public string? SelectedContainerPresetId { get; set; }
    public bool SourceInWell { get; set; }
    public double StandoffDistanceMm { get; set; }
    public double SourceDiskRadiusMm { get; set; }
    public double VialOuterRadiusMm { get; set; }
    public double VialHeightMm { get; set; }
    public double MatrixFillHeightMm { get; set; }
    public double MarinelliOuterRadiusMm { get; set; }
    public double MarinelliTotalHeightMm { get; set; }
    public double MarinelliWellDepthMm { get; set; }
    public double MarinelliAnnularGapMm { get; set; }
    public string MatrixMaterial { get; set; } = "G4_WATER";
    public double MatrixDensityGcm3 { get; set; } = 1.0;
    public double ContainerWallMm { get; set; } = 1.0;
    public string ContainerWallMaterial { get; set; } = "G4_POLYETHYLENE";

    public int SelectedEncapsulationPresetIndex { get; set; }
    public string? SelectedEncapsulationPresetId { get; set; }
    public bool EncapsulationEnabled { get; set; }
    public string EncapsulationPreset { get; set; } = "bare";
    public bool EncapsulationInverted { get; set; }
    public string EncapsulationBodyMaterial { get; set; } = "G4_PLEXIGLASS";
    public double EncapsulationBodyDiameterMm { get; set; } = 25.4;
    public double EncapsulationBodyThicknessMm { get; set; } = 3.18;
    public double EncapsulationWellDiameterMm { get; set; } = 6.35;
    public double EncapsulationWindowThicknessMm { get; set; } = 0.38;
    public string EncapsulationWindowMaterial { get; set; } = "G4_PLEXIGLASS";
    public string EncapsulationPlugMaterial { get; set; } = "Epoxy";
    public double EncapsulationActiveDiameterMm { get; set; } = 5.0;
    public double EncapsulationActiveThicknessMm { get; set; } = 0.10;
    public string EncapsulationBackingMaterial { get; set; } = "Stainless Steel";
    public double EncapsulationBackingThicknessMm { get; set; } = 0.25;
    public bool EncapsulationEdited { get; set; }
    public double SourceXMm { get; set; }
    public double SourceYMm { get; set; }
    public double SourceZMm { get; set; }
    public double SourceTiltThetaDeg { get; set; }
    public double SourceAzimuthPhiDeg { get; set; }

    public SourceTemplateData Clone()
    {
        var copy = (SourceTemplateData)MemberwiseClone();
        copy.ActiveNuclides = ActiveNuclides.ToList();
        copy.DiscreteLines = DiscreteLines.ToList();
        copy.SpectrumBins = SpectrumBins.ToList();
        return copy;
    }
}

/// <summary>
/// Serialized detector assembly, crystal geometry, pose, and resolution response configuration.
/// </summary>
public sealed class DetectorTemplateData
{
    public string DetectorCategory { get; set; } = string.Empty;
    public int SelectedPresetIndex { get; set; }
    public string? SelectedDetectorPresetId { get; set; }
    public bool DetectorEdited { get; set; }
    public double ResolutionMinKeV { get; set; } = 1.0;
    public double ResolutionMaxKeV { get; set; } = 3000.0;
    public string CrystalShape { get; set; } = "cylindrical";
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public double ThicknessMm { get; set; }
    public double FrontDeadLayerMm { get; set; }
    public double SideDeadLayerMm { get; set; }
    public double RearDeadLayerMm { get; set; }
    public bool IndependentGeometry { get; set; }
    public bool UseMaterialDensityOverride { get; set; }
    public bool ExpandedCoaxial { get; set; }
    public string Topology { get; set; } = "solid_cylinder";
    public string DetectorMaterial { get; set; } = "G4_SODIUM_IODIDE";
    public double DetectorRadiusMm { get; set; }
    public double DetectorLengthMm { get; set; }
    public double DetectorDensityGcm3 { get; set; }
    public double CasingThicknessMm { get; set; }
    public double WindowThicknessMm { get; set; }
    public string WindowMaterial { get; set; } = "G4_Al";
    public double ReflectorThicknessMm { get; set; }
    public double OpticalWindowThicknessMm { get; set; }
    public string OpticalWindowMaterial { get; set; } = "G4_SILICON_DIOXIDE";
    public bool EnablePmtBackscatter { get; set; }
    public double PmtLengthMm { get; set; }
    public double PmtDensityGcm3 { get; set; }
    public double WellRadiusMm { get; set; }
    public double WellDepthMm { get; set; }
    public double WellLinerThicknessMm { get; set; }
    public string WellLinerMaterial { get; set; } = "G4_Al";
    public double CoaxialCoreRadiusMm { get; set; }
    public double CoaxialCoreDepthMm { get; set; }
    public double CoaxialBoreTipRadiusMm { get; set; }
    public double CoaxialBulletRadiusMm { get; set; }
    public double CoaxialOuterDeadLayerMm { get; set; }
    public double CoaxialInnerDeadLayerMm { get; set; }
    public double CoaxialContactPinRadiusMm { get; set; }
    public double CoaxialContactPinLengthMm { get; set; }
    public double CoaxialCopperCupThicknessMm { get; set; } = 0.8;
    public double CoaxialCopperCupLengthMm { get; set; } = 105.0;
    public double CoaxialCopperCupBottomMm { get; set; } = 3.0;
    public double DetectorXMm { get; set; }
    public double DetectorYMm { get; set; }
    public double DetectorZMm { get; set; }
    public double DetectorTiltThetaDeg { get; set; }
    public double DetectorAzimuthPhiDeg { get; set; }
    public double CoeffA { get; set; }
    public double CoeffB { get; set; }
    public double CoeffC { get; set; }

    public DetectorTemplateData Clone() => (DetectorTemplateData)MemberwiseClone();
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EnvironmentSetupLayout
{
    AttenuationPlate,
    LowEnergyFilter,
    BackscatterBlock,
    LeadBrickCave
}

/// <summary>
/// Serialized shielding enclosure, graded liner, atmosphere, and counting-room configuration.
/// </summary>
public sealed class EnvironmentTemplateData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvironmentSetupLayout? FitToAssembly { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvironmentSetupLayout? Accessory { get; set; }

    public string EnvironmentPresetId { get; set; } = "shielded_lead_castle";
    public string ShieldEnclosureMode { get; set; } = "none";
    public string SurroundingsMode { get; set; } = "open_atmosphere";
    public int SelectedEnvironmentPresetIndex { get; set; }
    public int SelectedAtmosphereIndex { get; set; }
    public bool EnvironmentEdited { get; set; }
    public string EnvironmentProvenance { get; set; } = "preset";
    public bool IsGradedShieldEnabled { get; set; }
    public double RememberedTinThicknessMm { get; set; } = 1.5;
    public double RememberedCopperThicknessMm { get; set; } = 1.0;
    public double EnvironmentLeadThicknessMm { get; set; }
    public double EnvironmentCavityRadiusMm { get; set; }
    public double EnvironmentCavityHeightMm { get; set; }
    public double EnvironmentTinThicknessMm { get; set; }
    public double EnvironmentCopperThicknessMm { get; set; }
    public double EnvironmentTableThicknessMm { get; set; }
    public double EnvironmentTableHeightMm { get; set; }
    public double EnvironmentRoomDistanceM { get; set; }
    public double EnvironmentCeilingHeightM { get; set; }
    public double EnvironmentTableWidthMm { get; set; }
    public double EnvironmentWallThicknessMm { get; set; }
    public string EnvironmentShieldMaterial { get; set; } = "G4_Pb";
    public string EnvironmentTinLinerMaterial { get; set; } = "G4_Sn";
    public string EnvironmentCopperLinerMaterial { get; set; } = "G4_Cu";
    public string EnvironmentTableMaterial { get; set; } = "G4_Al";
    public string EnvironmentWallMaterial { get; set; } = "G4_CONCRETE";
    public List<EnvironmentCustomObject> CustomObjects { get; set; } = new();

    public EnvironmentTemplateData Clone()
    {
        var copy = (EnvironmentTemplateData)MemberwiseClone();
        copy.CustomObjects = (CustomObjects ?? new List<EnvironmentCustomObject>())
            .Where(o => o != null)
            .Select(o => o.Clone())
            .ToList();
        return copy;
    }
}

/// <summary>
/// Serialized acquisition timing, event count, threading, RNG seed, and MCA binning settings.
/// </summary>
public sealed class AcquisitionTemplateData
{
    public bool BatchIncrementUsesTime { get; set; }
    public double RequestedBatchTime { get; set; }
    public long TotalEvents { get; set; }
    public double EffectiveEmissionRate { get; set; }
    public int Threads { get; set; }
    public int Channels { get; set; }
    public double MaxEnergyKeV { get; set; }
    public long Seed { get; set; }
    public int RoiBackgroundWidthChannels { get; set; } = 3;

    public AcquisitionTemplateData Clone() => (AcquisitionTemplateData)MemberwiseClone();
}

/// <summary>
/// Serialized Geant4 electromagnetic/decay physics and coincidence-timing settings.
/// </summary>
public sealed class PhysicsTemplateData
{
    public PhysicsConfiguration Physics { get; set; } = PhysicsConfiguration.Default;
    public DecayTimingMode DecayTimingMode { get; set; } = DecayTimingMode.LegacyDelayedResponse;
    public double CoincidenceWindowMicroseconds { get; set; } = 10.0;

    public PhysicsTemplateData Clone() => (PhysicsTemplateData)MemberwiseClone();
}

/// <summary>
/// Versioned template document storing a full experiment setup or an isolated scoped component alongside bundled custom materials.
/// </summary>
public sealed class SetupTemplateDocument
{
    public const string CurrentSchemaId = "gammasandbox.setup_template";
    public const int CurrentSchemaVersion = 1;

    public string Schema { get; set; } = CurrentSchemaId;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();
    public SetupTemplateScope Scope { get; set; } = SetupTemplateScope.FullSetup;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ModifiedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string AppVersion { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SourceTemplateData? Source { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DetectorTemplateData? Detector { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EnvironmentTemplateData? Environment { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AcquisitionTemplateData? Acquisition { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PhysicsTemplateData? Physics { get; set; }

    public List<CustomMaterialDefinition> CustomMaterials { get; set; } = new();

    public SetupTemplateDocument Clone()
    {
        return new SetupTemplateDocument
        {
            Schema = Schema,
            SchemaVersion = SchemaVersion,
            Id = Id,
            Name = Name,
            Description = Description,
            Author = Author,
            Tags = Tags.ToList(),
            Scope = Scope,
            CreatedUtc = CreatedUtc,
            ModifiedUtc = ModifiedUtc,
            AppVersion = AppVersion,
            Source = Source?.Clone(),
            Detector = Detector?.Clone(),
            Environment = Environment?.Clone(),
            Acquisition = Acquisition?.Clone(),
            Physics = Physics?.Clone(),
            CustomMaterials = CustomMaterials.Select(m => m.Clone()).ToList()
        };
    }
}

/// <summary>
/// Lightweight metadata summary returned when enumerating saved templates from disk.
/// </summary>
public sealed record SetupTemplateSummary(
    string Id,
    string Name,
    string Description,
    string Author,
    IReadOnlyList<string> Tags,
    SetupTemplateScope Scope,
    int SchemaVersion,
    DateTimeOffset CreatedUtc,
    DateTimeOffset ModifiedUtc,
    string FilePath,
    int CustomMaterialCount,
    IReadOnlyList<string> CustomMaterialNames);

public sealed record SetupTemplateLibraryIssue(string FilePath, string Reason);

public sealed record SetupTemplateLibraryListing(
    IReadOnlyList<SetupTemplateSummary> Templates,
    IReadOnlyList<SetupTemplateLibraryIssue> Issues);

/// <summary>
/// Describes a differing custom material definition with the same ID between workspace and template.
/// </summary>
public sealed record MaterialConflict(
    string MaterialId,
    CustomMaterialDefinition ExistingMaterial,
    CustomMaterialDefinition IncomingMaterial,
    IReadOnlyList<string> Differences);

/// <summary>
/// Categorizes bundled custom materials against a target workspace prior to applying a template.
/// </summary>
public sealed record MaterialConflictAnalysis(
    IReadOnlyList<CustomMaterialDefinition> IdenticalMaterials,
    IReadOnlyList<CustomMaterialDefinition> NewMaterials,
    IReadOnlyList<MaterialConflict> Conflicts)
{
    public bool HasConflicts => Conflicts.Count > 0;
}

/// <summary>
/// Audit record describing how an individual custom material was resolved during template application.
/// </summary>
public sealed record MaterialResolutionRecord(
    string OriginalId,
    string ResolvedId,
    string ResolvedName,
    MaterialResolutionAction Action);

/// <summary>
/// Options controlling material merge behavior, conflict handling, normalization, and validation during template apply.
/// </summary>
public sealed class SetupTemplateApplyOptions
{
    public TemplateMaterialMergeMode? MaterialMergeMode { get; set; }
    public MaterialConflictResolution ConflictResolution { get; set; } = MaterialConflictResolution.Abort;
    public Dictionary<string, MaterialConflictResolution> PerMaterialResolutions { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public Func<MaterialConflict, MaterialConflictResolution>? ConflictResolver { get; set; }
    public bool AutoNormalizeMaterials { get; set; } = true;
    public bool ValidateResult { get; set; } = true;
    public bool AllowGeometryWarnings { get; set; }
    public bool CommitChanges { get; set; } = true;
}

/// <summary>
/// Result returned when applying a setup template to a configuration snapshot or view model.
/// </summary>
public sealed class SetupTemplateApplyResult
{
    public bool Succeeded { get; init; }
    public double? AdjustedSourceStandoffMm { get; init; }
    public bool AbortedDueToMaterialConflicts { get; init; }
    public IReadOnlyList<MaterialConflict> UnresolvedConflicts { get; init; } = Array.Empty<MaterialConflict>();
    public IReadOnlyList<MaterialResolutionRecord> MaterialResolutions { get; init; } = Array.Empty<MaterialResolutionRecord>();
    public IReadOnlyDictionary<string, string> RemappedMaterialIds { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> ValidationErrors { get; init; } = Array.Empty<string>();
    public string? ErrorMessage { get; init; }
}
