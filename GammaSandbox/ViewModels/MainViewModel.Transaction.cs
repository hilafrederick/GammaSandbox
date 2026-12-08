using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public sealed record SourceNuclideItemSnapshot(
    string NuclideId,
    string NuclideName,
    double ActivityKBq,
    bool IsEnabled,
    double CoolingTimeMinutes,
    double LiveTimeSeconds,
    ActivitySupport? Support = null);

public sealed record DiscreteLineItemSnapshot(
    double EnergyKeV,
    double Intensity,
    string Description);

public sealed record SpectrumBinItemSnapshot(
    double MinEnergyKeV,
    double MaxEnergyKeV,
    double Weight);

public sealed class ExperimentSetupSnapshot
{
    // 1. Source & Nuclide Mixture
    public SourceEmissionMode SelectedEmissionMode { get; init; }
    public int SelectedEmissionModeIndex { get; init; }
    public int SelectedCocktailPresetIndex { get; init; }
    public string? SelectedCocktailPresetId { get; init; }
    public int SelectedAddNuclideIndex { get; init; }
    public string? SelectedAddNuclideId { get; init; }
    public int SelectedNuclideIndex { get; init; }
    public string? SelectedNuclideId { get; init; }
    public double? ActivityKBq { get; init; }
    public double CoolingTimeMinutes { get; init; }
    public double? LiveTimeSeconds { get; init; }
    // Missing fields identify historical snapshots, whose timing semantics must remain legacy.
    public DecayTimingMode DecayTimingMode { get; init; } = DecayTimingMode.LegacyDelayedResponse;
    public double CoincidenceWindowMicroseconds { get; init; } = 10;
    public List<SourceNuclideItemSnapshot> ActiveNuclides { get; init; } = new();

    // 2. Discrete Photon Lines
    public int SelectedDiscretePresetIndex { get; init; }
    public string? SelectedDiscretePresetId { get; init; }
    public PhotonSourceSettings? PhotonSource { get; init; }
    public double NewLineEnergyKeV { get; init; }
    public double NewLineIntensity { get; init; }
    public string NewLineDescription { get; init; } = string.Empty;
    public string DiscreteLinesTextInput { get; init; } = string.Empty;
    public List<DiscreteLineItemSnapshot> DiscreteLines { get; init; } = new();

    // 3. Continuous Spectrum Bins
    public int SelectedSpectrumPresetIndex { get; init; }
    public string SpectrumBinsTextInput { get; init; } = string.Empty;
    public List<SpectrumBinItemSnapshot> SpectrumBins { get; init; } = new();

    // 4. Sample Container & Source Geometry
    public string SourceGeometry { get; init; } = "point_disk";
    public int SelectedSourceGeometryIndex { get; init; }
    public int SelectedContainerPresetIndex { get; init; }
    public bool SourceInWell { get; init; }
    public double StandoffDistanceMm { get; init; }
    public double SourceDiskRadiusMm { get; init; }
    public double VialOuterRadiusMm { get; init; }
    public double VialHeightMm { get; init; }
    public double MatrixFillHeightMm { get; init; }
    public double MarinelliOuterRadiusMm { get; init; }
    public double MarinelliTotalHeightMm { get; init; }
    public double MarinelliWellDepthMm { get; init; }
    public double MarinelliAnnularGapMm { get; init; }
    public string MatrixMaterial { get; init; } = "G4_WATER";
    public double MatrixDensityGcm3 { get; init; } = 1.0;
    public double ContainerWallMm { get; init; } = 1.0;
    public string ContainerWallMaterial { get; init; } = "G4_POLYETHYLENE";

    // Encapsulation
    public int SelectedEncapsulationPresetIndex { get; init; }
    public bool EncapsulationEnabled { get; init; }
    public string EncapsulationPreset { get; init; } = "bare";
    public bool EncapsulationInverted { get; init; }
    public string EncapsulationBodyMaterial { get; init; } = "G4_PLEXIGLASS";
    public double EncapsulationBodyDiameterMm { get; init; } = 25.4;
    public double EncapsulationBodyThicknessMm { get; init; } = 3.18;
    public double EncapsulationWellDiameterMm { get; init; } = 6.35;
    public double EncapsulationWindowThicknessMm { get; init; } = 0.38;
    public string EncapsulationWindowMaterial { get; init; } = "G4_PLEXIGLASS";
    public string EncapsulationPlugMaterial { get; init; } = "Epoxy";
    public double EncapsulationActiveDiameterMm { get; init; } = 5.0;
    public double EncapsulationActiveThicknessMm { get; init; } = 0.10;
    public string EncapsulationBackingMaterial { get; init; } = "Stainless Steel";
    public double EncapsulationBackingThicknessMm { get; init; } = 0.25;
    public bool EncapsulationEdited { get; init; }
    public double SourceXMm { get; init; }
    public double SourceYMm { get; init; }
    public double SourceZMm { get; init; }
    public double SourceTiltThetaDeg { get; init; }
    public double SourceAzimuthPhiDeg { get; init; }

    // 5. Detector Assembly
    public string DetectorCategory { get; init; } = string.Empty;
    public int SelectedPresetIndex { get; init; }
    public bool DetectorEdited { get; init; }
    public double ResolutionMinKeV { get; init; }
    public double ResolutionMaxKeV { get; init; }
    public string CrystalShape { get; init; } = "cylindrical";
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }
    public double ThicknessMm { get; init; }
    public double FrontDeadLayerMm { get; init; }
    public double SideDeadLayerMm { get; init; }
    public double RearDeadLayerMm { get; init; }
    public bool IndependentGeometry { get; init; }
    public bool UseMaterialDensityOverride { get; init; }
    public bool ExpandedCoaxial { get; init; }
    public string Topology { get; init; } = "solid_cylinder";
    public string DetectorMaterial { get; init; } = "G4_SODIUM_IODIDE";
    public double DetectorRadiusMm { get; init; }
    public double DetectorLengthMm { get; init; }
    public double DetectorDensityGcm3 { get; init; }
    public double CasingThicknessMm { get; init; }
    public double WindowThicknessMm { get; init; }
    public string WindowMaterial { get; init; } = "G4_Al";
    public double ReflectorThicknessMm { get; init; }
    public double OpticalWindowThicknessMm { get; init; }
    public string OpticalWindowMaterial { get; init; } = "G4_SILICON_DIOXIDE";
    public bool EnablePmtBackscatter { get; init; }
    public double PmtLengthMm { get; init; }
    public double PmtDensityGcm3 { get; init; }
    public double WellRadiusMm { get; init; }
    public double WellDepthMm { get; init; }
    public double WellLinerThicknessMm { get; init; }
    public string WellLinerMaterial { get; init; } = "G4_Al";
    public double CoaxialCoreRadiusMm { get; init; }
    public double CoaxialCoreDepthMm { get; init; }
    public double CoaxialBoreTipRadiusMm { get; init; }
    public double CoaxialBulletRadiusMm { get; init; }
    public double CoaxialOuterDeadLayerMm { get; init; }
    public double CoaxialInnerDeadLayerMm { get; init; }
    public double CoaxialContactPinRadiusMm { get; init; }
    public double CoaxialContactPinLengthMm { get; init; }
    // Historical snapshots omit these fields; retain the original native defaults.
    public double CoaxialCopperCupThicknessMm { get; init; } = 0.8;
    public double CoaxialCopperCupLengthMm { get; init; } = 105.0;
    public double CoaxialCopperCupBottomMm { get; init; } = 3.0;
    public double DetectorXMm { get; init; }
    public double DetectorYMm { get; init; }
    public double DetectorZMm { get; init; }
    public double DetectorTiltThetaDeg { get; init; }
    public double DetectorAzimuthPhiDeg { get; init; }
    public double CoeffA { get; init; }
    public double CoeffB { get; init; }
    public double CoeffC { get; init; }

    // 6. Shielding & Environment
    public string EnvironmentPresetId { get; init; } = "shielded_lead_castle";
    public EnvironmentSetupLayout? EnvironmentAccessory { get; init; }
    public string ShieldEnclosureMode { get; init; } = "none";
    public string SurroundingsMode { get; init; } = "open_atmosphere";
    public int SelectedEnvironmentPresetIndex { get; init; }
    public int SelectedAtmosphereIndex { get; init; }
    public bool EnvironmentEdited { get; init; }
    public string EnvironmentProvenance { get; init; } = "preset";
    public bool IsGradedShieldEnabled { get; init; }
    public double RememberedTinThicknessMm { get; init; } = 1.5;
    public double RememberedCopperThicknessMm { get; init; } = 1.0;
    public double EnvironmentLeadThicknessMm { get; init; }
    public double EnvironmentCavityRadiusMm { get; init; }
    public double EnvironmentCavityHeightMm { get; init; }
    public double EnvironmentTinThicknessMm { get; init; }
    public double EnvironmentCopperThicknessMm { get; init; }
    public double EnvironmentTableThicknessMm { get; init; }
    public double EnvironmentTableHeightMm { get; init; }
    public double EnvironmentRoomDistanceM { get; init; }
    public double EnvironmentCeilingHeightM { get; init; }
    public double EnvironmentTableWidthMm { get; init; }
    public double EnvironmentWallThicknessMm { get; init; }
    public string EnvironmentShieldMaterial { get; init; } = "G4_Pb";
    public string EnvironmentTinLinerMaterial { get; init; } = "G4_Sn";
    public string EnvironmentCopperLinerMaterial { get; init; } = "G4_Cu";
    public string EnvironmentTableMaterial { get; init; } = "G4_Al";
    public string EnvironmentWallMaterial { get; init; } = "G4_CONCRETE";
    public List<EnvironmentCustomObject> EnvironmentCustomObjects { get; init; } = new();

    // Custom Materials
    public List<CustomMaterialDefinition> CustomMaterials { get; init; } = new();

    // 7. Acquisition & MCA
    public bool BatchIncrementUsesTime { get; init; }
    public double RequestedBatchTime { get; init; }
    public long TotalEvents { get; init; }
    public double EffectiveEmissionRate { get; init; }
    public int Threads { get; init; }
    public int Channels { get; init; }
    public double MaxEnergyKeV { get; init; }
    public long Seed { get; init; }
    public int RoiBackgroundWidthChannels { get; init; } = 3;

    // 8. Physics Settings
    public PhysicsConfiguration Physics { get; init; } = PhysicsConfiguration.Default;

    public bool HasGeometryChanges(ExperimentSetupSnapshot other)
    {
        if (JsonSerializer.Serialize(CustomMaterials) != JsonSerializer.Serialize(other.CustomMaterials)) return true;
        if (EnvironmentShieldMaterial != other.EnvironmentShieldMaterial || EnvironmentTinLinerMaterial != other.EnvironmentTinLinerMaterial ||
            EnvironmentCopperLinerMaterial != other.EnvironmentCopperLinerMaterial || EnvironmentTableMaterial != other.EnvironmentTableMaterial ||
            EnvironmentWallMaterial != other.EnvironmentWallMaterial) return true;

        if (CrystalShape != other.CrystalShape ||
            WidthMm != other.WidthMm ||
            HeightMm != other.HeightMm ||
            ThicknessMm != other.ThicknessMm ||
            FrontDeadLayerMm != other.FrontDeadLayerMm ||
            SideDeadLayerMm != other.SideDeadLayerMm ||
            RearDeadLayerMm != other.RearDeadLayerMm ||
            Topology != other.Topology ||
            DetectorMaterial != other.DetectorMaterial ||
            DetectorRadiusMm != other.DetectorRadiusMm ||
            DetectorLengthMm != other.DetectorLengthMm ||
            DetectorDensityGcm3 != other.DetectorDensityGcm3 ||
            CasingThicknessMm != other.CasingThicknessMm ||
            WindowThicknessMm != other.WindowThicknessMm ||
            WindowMaterial != other.WindowMaterial ||
            ReflectorThicknessMm != other.ReflectorThicknessMm ||
            OpticalWindowThicknessMm != other.OpticalWindowThicknessMm ||
            OpticalWindowMaterial != other.OpticalWindowMaterial ||
            EnablePmtBackscatter != other.EnablePmtBackscatter ||
            PmtLengthMm != other.PmtLengthMm ||
            WellRadiusMm != other.WellRadiusMm ||
            WellDepthMm != other.WellDepthMm ||
            WellLinerThicknessMm != other.WellLinerThicknessMm ||
            WellLinerMaterial != other.WellLinerMaterial ||
            CoaxialCoreRadiusMm != other.CoaxialCoreRadiusMm ||
            CoaxialCoreDepthMm != other.CoaxialCoreDepthMm ||
            CoaxialBoreTipRadiusMm != other.CoaxialBoreTipRadiusMm ||
            CoaxialBulletRadiusMm != other.CoaxialBulletRadiusMm ||
            CoaxialOuterDeadLayerMm != other.CoaxialOuterDeadLayerMm ||
            CoaxialInnerDeadLayerMm != other.CoaxialInnerDeadLayerMm ||
            CoaxialContactPinRadiusMm != other.CoaxialContactPinRadiusMm ||
            CoaxialContactPinLengthMm != other.CoaxialContactPinLengthMm ||
            CoaxialCopperCupThicknessMm != other.CoaxialCopperCupThicknessMm ||
            CoaxialCopperCupLengthMm != other.CoaxialCopperCupLengthMm ||
            CoaxialCopperCupBottomMm != other.CoaxialCopperCupBottomMm ||
            DetectorXMm != other.DetectorXMm ||
            DetectorYMm != other.DetectorYMm ||
            DetectorZMm != other.DetectorZMm ||
            DetectorTiltThetaDeg != other.DetectorTiltThetaDeg ||
            DetectorAzimuthPhiDeg != other.DetectorAzimuthPhiDeg)
        {
            return true;
        }

        if (SourceGeometry != other.SourceGeometry ||
            SourceInWell != other.SourceInWell ||
            StandoffDistanceMm != other.StandoffDistanceMm ||
            SourceDiskRadiusMm != other.SourceDiskRadiusMm ||
            VialOuterRadiusMm != other.VialOuterRadiusMm ||
            VialHeightMm != other.VialHeightMm ||
            MatrixFillHeightMm != other.MatrixFillHeightMm ||
            MarinelliOuterRadiusMm != other.MarinelliOuterRadiusMm ||
            MarinelliTotalHeightMm != other.MarinelliTotalHeightMm ||
            MarinelliWellDepthMm != other.MarinelliWellDepthMm ||
            MarinelliAnnularGapMm != other.MarinelliAnnularGapMm ||
            MatrixMaterial != other.MatrixMaterial ||
            MatrixDensityGcm3 != other.MatrixDensityGcm3 ||
            ContainerWallMm != other.ContainerWallMm ||
            ContainerWallMaterial != other.ContainerWallMaterial ||
            SelectedEncapsulationPresetIndex != other.SelectedEncapsulationPresetIndex ||
            EncapsulationEnabled != other.EncapsulationEnabled ||
            EncapsulationPreset != other.EncapsulationPreset ||
            EncapsulationInverted != other.EncapsulationInverted ||
            EncapsulationBodyMaterial != other.EncapsulationBodyMaterial ||
            EncapsulationBodyDiameterMm != other.EncapsulationBodyDiameterMm ||
            EncapsulationBodyThicknessMm != other.EncapsulationBodyThicknessMm ||
            EncapsulationWellDiameterMm != other.EncapsulationWellDiameterMm ||
            EncapsulationWindowThicknessMm != other.EncapsulationWindowThicknessMm ||
            EncapsulationWindowMaterial != other.EncapsulationWindowMaterial ||
            EncapsulationPlugMaterial != other.EncapsulationPlugMaterial ||
            EncapsulationActiveDiameterMm != other.EncapsulationActiveDiameterMm ||
            EncapsulationActiveThicknessMm != other.EncapsulationActiveThicknessMm ||
            EncapsulationBackingMaterial != other.EncapsulationBackingMaterial ||
            EncapsulationBackingThicknessMm != other.EncapsulationBackingThicknessMm ||
            EncapsulationEdited != other.EncapsulationEdited ||
            SourceXMm != other.SourceXMm ||
            SourceYMm != other.SourceYMm ||
            SourceZMm != other.SourceZMm ||
            SourceTiltThetaDeg != other.SourceTiltThetaDeg ||
            SourceAzimuthPhiDeg != other.SourceAzimuthPhiDeg)
        {
            return true;
        }

        if (ShieldEnclosureMode != other.ShieldEnclosureMode ||
            SurroundingsMode != other.SurroundingsMode ||
            SelectedEnvironmentPresetIndex != other.SelectedEnvironmentPresetIndex ||
            SelectedAtmosphereIndex != other.SelectedAtmosphereIndex ||
            EnvironmentPresetId != other.EnvironmentPresetId ||
            EnvironmentEdited != other.EnvironmentEdited ||
            IsGradedShieldEnabled != other.IsGradedShieldEnabled ||
            EnvironmentLeadThicknessMm != other.EnvironmentLeadThicknessMm ||
            EnvironmentCavityRadiusMm != other.EnvironmentCavityRadiusMm ||
            EnvironmentCavityHeightMm != other.EnvironmentCavityHeightMm ||
            EnvironmentTinThicknessMm != other.EnvironmentTinThicknessMm ||
            EnvironmentCopperThicknessMm != other.EnvironmentCopperThicknessMm ||
            EnvironmentTableThicknessMm != other.EnvironmentTableThicknessMm ||
            EnvironmentTableHeightMm != other.EnvironmentTableHeightMm ||
            EnvironmentRoomDistanceM != other.EnvironmentRoomDistanceM ||
            EnvironmentCeilingHeightM != other.EnvironmentCeilingHeightM ||
            EnvironmentTableWidthMm != other.EnvironmentTableWidthMm ||
            EnvironmentWallThicknessMm != other.EnvironmentWallThicknessMm)
        {
            return true;
        }

        if (HaveEnabledCustomObjectsPhysicsChanges(EnvironmentCustomObjects, other.EnvironmentCustomObjects))
        {
            return true;
        }

        return false;
    }

    private static bool HaveEnabledCustomObjectsPhysicsChanges(
        IReadOnlyList<EnvironmentCustomObject>? left,
        IReadOnlyList<EnvironmentCustomObject>? right)
    {
        var enabledLeft = (left ?? Array.Empty<EnvironmentCustomObject>()).Where(o => o != null && o.IsEnabled).ToList();
        var enabledRight = (right ?? Array.Empty<EnvironmentCustomObject>()).Where(o => o != null && o.IsEnabled).ToList();
        if (enabledLeft.Count != enabledRight.Count)
            return true;

        for (int i = 0; i < enabledLeft.Count; i++)
        {
            if (!enabledLeft[i].GeometryAndMaterialEquals(enabledRight[i]))
                return true;
        }
        return false;
    }

    private static bool HaveSameFullCustomObjects(
        IReadOnlyList<EnvironmentCustomObject>? left,
        IReadOnlyList<EnvironmentCustomObject>? right)
    {
        var listA = left ?? Array.Empty<EnvironmentCustomObject>();
        var listB = right ?? Array.Empty<EnvironmentCustomObject>();
        if (listA.Count != listB.Count)
            return false;

        for (int i = 0; i < listA.Count; i++)
        {
            var a = listA[i];
            var b = listB[i];
            if (a is null && b is null) continue;
            if (a is null || !a.FullEquals(b))
                return false;
        }
        return true;
    }

    public bool HasSpectrumAffectingChanges(ExperimentSetupSnapshot other)
    {
        if (HasGeometryChanges(other)) return true;

        if (SelectedEmissionMode != other.SelectedEmissionMode) return true;
        if (DecayTimingMode != other.DecayTimingMode || CoincidenceWindowMicroseconds != other.CoincidenceWindowMicroseconds) return true;
        if (PhotonSource != other.PhotonSource) return true;
        if (CoolingTimeMinutes != other.CoolingTimeMinutes) return true;
        if (EffectiveEmissionRate != other.EffectiveEmissionRate) return true;
        if (Channels != other.Channels) return true;
        if (MaxEnergyKeV != other.MaxEnergyKeV) return true;
        if (Seed != other.Seed) return true;

        if (ActiveNuclides.Count != other.ActiveNuclides.Count) return true;
        for (int i = 0; i < ActiveNuclides.Count; i++)
        {
            var a = ActiveNuclides[i];
            var b = other.ActiveNuclides[i];
            if (a.NuclideId != b.NuclideId ||
                a.Support != b.Support ||
                a.IsEnabled != b.IsEnabled ||
                a.ActivityKBq != b.ActivityKBq)
            {
                return true;
            }
        }

        if (DiscreteLines.Count != other.DiscreteLines.Count) return true;
        for (int i = 0; i < DiscreteLines.Count; i++)
        {
            var a = DiscreteLines[i];
            var b = other.DiscreteLines[i];
            if (a.EnergyKeV != b.EnergyKeV ||
                a.Intensity != b.Intensity)
            {
                return true;
            }
        }

        if (SpectrumBins.Count != other.SpectrumBins.Count) return true;
        for (int i = 0; i < SpectrumBins.Count; i++)
        {
            var a = SpectrumBins[i];
            var b = other.SpectrumBins[i];
            if (a.MinEnergyKeV != b.MinEnergyKeV ||
                a.MaxEnergyKeV != b.MaxEnergyKeV ||
                a.Weight != b.Weight)
            {
                return true;
            }
        }

        if (Physics != other.Physics) return true;

        return false;
    }

    public bool HasResolutionCoefficientChanges(ExperimentSetupSnapshot other)
    {
        return CoeffA != other.CoeffA ||
               CoeffB != other.CoeffB ||
               CoeffC != other.CoeffC ||
               ResolutionMinKeV != other.ResolutionMinKeV ||
               ResolutionMaxKeV != other.ResolutionMaxKeV;
    }

    public bool HasExpectedLinesChanges(ExperimentSetupSnapshot other)
    {
        if (PhotonSource != other.PhotonSource) return true;
        if (SelectedEmissionMode != other.SelectedEmissionMode) return true;
        if (MaxEnergyKeV != other.MaxEnergyKeV) return true;

        if (ActiveNuclides.Count != other.ActiveNuclides.Count) return true;
        for (int i = 0; i < ActiveNuclides.Count; i++)
        {
            if (ActiveNuclides[i].NuclideId != other.ActiveNuclides[i].NuclideId ||
                ActiveNuclides[i].Support != other.ActiveNuclides[i].Support ||
                ActiveNuclides[i].IsEnabled != other.ActiveNuclides[i].IsEnabled ||
                Math.Abs(ActiveNuclides[i].ActivityKBq - other.ActiveNuclides[i].ActivityKBq) > 1e-4)
            {
                return true;
            }
        }

        if (DiscreteLines.Count != other.DiscreteLines.Count) return true;
        for (int i = 0; i < DiscreteLines.Count; i++)
        {
            if (Math.Abs(DiscreteLines[i].EnergyKeV - other.DiscreteLines[i].EnergyKeV) > 1e-4 ||
                Math.Abs(DiscreteLines[i].Intensity - other.DiscreteLines[i].Intensity) > 1e-4)
            {
                return true;
            }
        }

        return false;
    }

    public bool HasAnyChanges(ExperimentSetupSnapshot other)
    {
        if (HasSpectrumAffectingChanges(other)) return true;
        if (HasResolutionCoefficientChanges(other)) return true;
        if (Threads != other.Threads) return true;
        if (BatchIncrementUsesTime != other.BatchIncrementUsesTime) return true;
        if (RequestedBatchTime != other.RequestedBatchTime) return true;
        if (TotalEvents != other.TotalEvents) return true;
        if (RoiBackgroundWidthChannels != other.RoiBackgroundWidthChannels) return true;
        if (SelectedCocktailPresetIndex != other.SelectedCocktailPresetIndex) return true;
        if (SelectedDiscretePresetIndex != other.SelectedDiscretePresetIndex) return true;
        if (SelectedSpectrumPresetIndex != other.SelectedSpectrumPresetIndex) return true;
        if (SelectedContainerPresetIndex != other.SelectedContainerPresetIndex) return true;
        if (SelectedPresetIndex != other.SelectedPresetIndex) return true;
        if (DetectorEdited != other.DetectorEdited) return true;
        if (SelectedEnvironmentPresetIndex != other.SelectedEnvironmentPresetIndex || EnvironmentAccessory != other.EnvironmentAccessory) return true;
        if (EnvironmentEdited != other.EnvironmentEdited) return true;
        if (DiscreteLinesTextInput != other.DiscreteLinesTextInput) return true;
        if (SpectrumBinsTextInput != other.SpectrumBinsTextInput) return true;
        if (SelectedAddNuclideIndex != other.SelectedAddNuclideIndex) return true;
        if (SelectedNuclideIndex != other.SelectedNuclideIndex) return true;
        if (ActivityKBq != other.ActivityKBq) return true;
        if (LiveTimeSeconds != other.LiveTimeSeconds) return true;
        if (!HaveSameFullCustomObjects(EnvironmentCustomObjects, other.EnvironmentCustomObjects)) return true;
        return false;
    }
}

public partial class MainViewModel
{
    public bool IsWorkingCopy => _isWorkingCopy;

    public ExperimentSetupSnapshot CreateConfigurationSnapshot()
    {
        return new ExperimentSetupSnapshot
        {
            // 1. Source & Nuclide Mixture
            SelectedEmissionMode = _selectedEmissionMode,
            SelectedEmissionModeIndex = (int)_selectedEmissionMode,
            SelectedCocktailPresetIndex = _selectedCocktailPresetIndex,
            SelectedCocktailPresetId = _selectedCocktailPresetIndex >= 0 && _selectedCocktailPresetIndex < CocktailPresets.Count
                ? CocktailPresets[_selectedCocktailPresetIndex].Id : null,
            SelectedAddNuclideIndex = _selectedAddNuclideIndex,
            SelectedAddNuclideId = _selectedAddNuclideIndex >= 0 && _selectedAddNuclideIndex < Nuclides.Count
                ? Nuclides[_selectedAddNuclideIndex].Id : null,
            SelectedNuclideIndex = _selectedNuclideIndex,
            SelectedNuclideId = _selectedNuclideIndex >= 0 && _selectedNuclideIndex < Nuclides.Count
                ? Nuclides[_selectedNuclideIndex].Id : null,
            ActivityKBq = _activityKBq,
            CoolingTimeMinutes = _coolingTimeMinutes,
            LiveTimeSeconds = _liveTimeSeconds,
            DecayTimingMode = _decayTimingMode,
            CoincidenceWindowMicroseconds = _coincidenceWindowMicroseconds,
            ActiveNuclides = ActiveNuclides.Select(n => new SourceNuclideItemSnapshot(
                n.Nuclide?.Id ?? string.Empty,
                n.Nuclide?.Name ?? string.Empty,
                n.ActivityKBq,
                n.IsEnabled,
                n.CoolingTimeMinutes,
                n.LiveTimeSeconds,
                n.Support
            )).ToList(),

            // 2. Discrete Lines
            SelectedDiscretePresetIndex = _selectedDiscretePresetIndex,
            SelectedDiscretePresetId = _selectedDiscretePresetIndex >= 0 && _selectedDiscretePresetIndex < DiscreteLinePresets.Count
                ? DiscreteLinePresets[_selectedDiscretePresetIndex].Id : null,
            PhotonSource = SavedPhotonSource,
            NewLineEnergyKeV = _newLineEnergyKeV,
            NewLineIntensity = _newLineIntensity,
            NewLineDescription = _newLineDescription,
            DiscreteLinesTextInput = _discreteLinesTextInput,
            DiscreteLines = DiscreteLines.Select(d => new DiscreteLineItemSnapshot(
                d.EnergyKeV,
                d.Intensity,
                d.Description
            )).ToList(),

            // 3. Continuous Spectrum Bins
            SelectedSpectrumPresetIndex = _selectedSpectrumPresetIndex,
            SpectrumBinsTextInput = _spectrumBinsTextInput,
            SpectrumBins = SpectrumBins.Select(b => new SpectrumBinItemSnapshot(
                b.EMinKeV,
                b.EMaxKeV,
                b.Weight
            )).ToList(),

            // 4. Sample Container & Source Geometry
            SourceGeometry = _sourceGeometry,
            SelectedSourceGeometryIndex = SelectedSourceGeometryIndex,
            SelectedContainerPresetIndex = _selectedContainerPresetIndex,
            SourceInWell = _sourceInWell,
            StandoffDistanceMm = _standoffDistanceMm,
            SourceDiskRadiusMm = _sourceDiskRadiusMm,
            VialOuterRadiusMm = _vialOuterRadiusMm,
            VialHeightMm = _vialHeightMm,
            MatrixFillHeightMm = _matrixFillHeightMm,
            MarinelliOuterRadiusMm = _marinelliOuterRadiusMm,
            MarinelliTotalHeightMm = _marinelliTotalHeightMm,
            MarinelliWellDepthMm = _marinelliWellDepthMm,
            MarinelliAnnularGapMm = _marinelliAnnularGapMm,
            MatrixMaterial = _matrixMaterial,
            MatrixDensityGcm3 = _matrixDensityGcm3,
            ContainerWallMm = _containerWallMm,
            ContainerWallMaterial = _containerWallMaterial,
            SelectedEncapsulationPresetIndex = _selectedEncapsulationPresetIndex,
            EncapsulationEnabled = _encapsulationEnabled,
            EncapsulationPreset = _encapsulationPreset,
            EncapsulationInverted = _encapsulationInverted,
            EncapsulationBodyMaterial = _encapsulationBodyMaterial,
            EncapsulationBodyDiameterMm = _encapsulationBodyDiameterMm,
            EncapsulationBodyThicknessMm = _encapsulationBodyThicknessMm,
            EncapsulationWellDiameterMm = _encapsulationWellDiameterMm,
            EncapsulationWindowThicknessMm = _encapsulationWindowThicknessMm,
            EncapsulationWindowMaterial = _encapsulationWindowMaterial,
            EncapsulationPlugMaterial = _encapsulationPlugMaterial,
            EncapsulationActiveDiameterMm = _encapsulationActiveDiameterMm,
            EncapsulationActiveThicknessMm = _encapsulationActiveThicknessMm,
            EncapsulationBackingMaterial = _encapsulationBackingMaterial,
            EncapsulationBackingThicknessMm = _encapsulationBackingThicknessMm,
            EncapsulationEdited = _encapsulationEdited,
            SourceXMm = _sourceXMm,
            SourceYMm = _sourceYMm,
            SourceZMm = _sourceZMm,
            SourceTiltThetaDeg = _sourceTiltThetaDeg,
            SourceAzimuthPhiDeg = _sourceAzimuthPhiDeg,

            // 5. Detector Assembly
            DetectorCategory = _detectorCategory,
            SelectedPresetIndex = _selectedPresetIndex,
            DetectorEdited = _detectorEdited,
            ResolutionMinKeV = _resolutionMinKeV,
            ResolutionMaxKeV = _resolutionMaxKeV,
            CrystalShape = _crystalShape,
            WidthMm = _widthMm,
            HeightMm = _heightMm,
            ThicknessMm = _thicknessMm,
            FrontDeadLayerMm = _frontDeadLayerMm,
            SideDeadLayerMm = _sideDeadLayerMm,
            RearDeadLayerMm = _rearDeadLayerMm,
            IndependentGeometry = _independentGeometry,
            UseMaterialDensityOverride = _useMaterialDensityOverride,
            ExpandedCoaxial = _expandedCoaxial,
            Topology = _topology,
            DetectorMaterial = _detectorMaterial,
            DetectorRadiusMm = _detectorRadiusMm,
            DetectorLengthMm = _detectorLengthMm,
            DetectorDensityGcm3 = _detectorDensityGcm3,
            CasingThicknessMm = _casingThicknessMm,
            WindowThicknessMm = _windowThicknessMm,
            WindowMaterial = _windowMaterial,
            ReflectorThicknessMm = _reflectorThicknessMm,
            OpticalWindowThicknessMm = _opticalWindowThicknessMm,
            OpticalWindowMaterial = _opticalWindowMaterial,
            EnablePmtBackscatter = _enablePmtBackscatter,
            PmtLengthMm = _pmtLengthMm,
            PmtDensityGcm3 = _pmtDensityGcm3,
            WellRadiusMm = _wellRadiusMm,
            WellDepthMm = _wellDepthMm,
            WellLinerThicknessMm = _wellLinerThicknessMm,
            WellLinerMaterial = _wellLinerMaterial,
            CoaxialCoreRadiusMm = _coaxialCoreRadiusMm,
            CoaxialCoreDepthMm = _coaxialCoreDepthMm,
            CoaxialBoreTipRadiusMm = _coaxialBoreTipRadiusMm,
            CoaxialBulletRadiusMm = _coaxialBulletRadiusMm,
            CoaxialOuterDeadLayerMm = _coaxialOuterDeadLayerMm,
            CoaxialInnerDeadLayerMm = _coaxialInnerDeadLayerMm,
            CoaxialContactPinRadiusMm = _coaxialContactPinRadiusMm,
            CoaxialContactPinLengthMm = _coaxialContactPinLengthMm,
            CoaxialCopperCupThicknessMm = _coaxialCopperCupThicknessMm,
            CoaxialCopperCupLengthMm = _coaxialCopperCupLengthMm,
            CoaxialCopperCupBottomMm = _coaxialCopperCupBottomMm,
            DetectorXMm = _detectorXMm,
            DetectorYMm = _detectorYMm,
            DetectorZMm = _detectorZMm,
            DetectorTiltThetaDeg = _detectorTiltThetaDeg,
            DetectorAzimuthPhiDeg = _detectorAzimuthPhiDeg,
            CoeffA = _coeffA,
            CoeffB = _coeffB,
            CoeffC = _coeffC,

            // 6. Shielding & Environment
            EnvironmentPresetId = _environmentPresetId,
            EnvironmentAccessory = ActiveEnvironmentAccessory,
            ShieldEnclosureMode = _shieldEnclosureMode,
            SurroundingsMode = _surroundingsMode,
            SelectedEnvironmentPresetIndex = _selectedEnvironmentPresetIndex,
            SelectedAtmosphereIndex = SelectedAtmosphereIndex,
            EnvironmentEdited = _environmentEdited,
            EnvironmentProvenance = EnvironmentProvenance,
            IsGradedShieldEnabled = _isGradedShieldEnabled,
            RememberedTinThicknessMm = _rememberedTinThicknessMm,
            RememberedCopperThicknessMm = _rememberedCopperThicknessMm,
            EnvironmentLeadThicknessMm = _environmentLeadThicknessMm,
            EnvironmentCavityRadiusMm = _environmentCavityRadiusMm,
            EnvironmentCavityHeightMm = _environmentCavityHeightMm,
            EnvironmentTinThicknessMm = _environmentTinThicknessMm,
            EnvironmentCopperThicknessMm = _environmentCopperThicknessMm,
            EnvironmentTableThicknessMm = _environmentTableThicknessMm,
            EnvironmentTableHeightMm = _environmentTableHeightMm,
            EnvironmentRoomDistanceM = _environmentRoomDistanceM,
            EnvironmentCeilingHeightM = _environmentCeilingHeightM,
            EnvironmentTableWidthMm = _environmentTableWidthMm,
            EnvironmentWallThicknessMm = _environmentWallThicknessMm,
            EnvironmentShieldMaterial = _environmentShieldMaterial,
            EnvironmentTinLinerMaterial = _environmentTinLinerMaterial,
            EnvironmentCopperLinerMaterial = _environmentCopperLinerMaterial,
            EnvironmentTableMaterial = _environmentTableMaterial,
            EnvironmentWallMaterial = _environmentWallMaterial,
            EnvironmentCustomObjects = _environmentCustomObjects.Select(o => o.Clone()).ToList(),
            CustomMaterials = CustomMaterials.Select(m => m.Clone()).ToList(),

            // 7. Acquisition & MCA
            BatchIncrementUsesTime = _batchIncrementUsesTime,
            RequestedBatchTime = _requestedBatchTime,
            TotalEvents = _totalEvents,
            EffectiveEmissionRate = _effectiveEmissionRate,
            Threads = _threads,
            Channels = _channels,
            MaxEnergyKeV = _maxEnergyKeV,
            Seed = _seed,
            RoiBackgroundWidthChannels = _roiBackgroundWidthChannels,

            // 8. Physics Settings
            Physics = _physics
        };
    }

    public void ApplyConfigurationSnapshot(ExperimentSetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _selectedEmissionMode = snapshot.SelectedEmissionMode;
        _selectedCocktailPresetIndex = snapshot.SelectedCocktailPresetIndex;
        if (snapshot.SelectedCocktailPresetId != null)
            _selectedCocktailPresetIndex = CocktailPresets.ToList().FindIndex(p => p.Id == snapshot.SelectedCocktailPresetId);
        else if ((_selectedCocktailPresetIndex == 2 || _selectedCocktailPresetIndex == 3) &&
                 snapshot.ActiveNuclides.All(n => n.Support == null))
            _selectedCocktailPresetIndex = -1; // Historical mixtures retain their original independent activities.
        _selectedAddNuclideIndex = ResolveNuclideIndex(snapshot.SelectedAddNuclideId, snapshot.SelectedAddNuclideIndex);
        _selectedNuclideIndex = ResolveNuclideIndex(snapshot.SelectedNuclideId, snapshot.SelectedNuclideIndex);
        if (snapshot.ActivityKBq.HasValue)
            _activityKBq = snapshot.ActivityKBq.Value;
        _coolingTimeMinutes = snapshot.CoolingTimeMinutes;
        if (snapshot.LiveTimeSeconds.HasValue)
            _liveTimeSeconds = snapshot.LiveTimeSeconds.Value;
        _decayTimingMode = snapshot.DecayTimingMode;
        _coincidenceWindowMicroseconds = snapshot.CoincidenceWindowMicroseconds;

        ActiveNuclides.Clear();
        foreach (var s in snapshot.ActiveNuclides)
        {
            var nuclide = Nuclides.FirstOrDefault(n => n.Id == s.NuclideId)
                          ?? Nuclides.FirstOrDefault(n => n.Name == s.NuclideName)
                          ?? SelectedNuclide;
            var item = new SourceNuclideItem(nuclide, s.ActivityKBq, s.Support) { IsEnabled = s.IsEnabled };
            item.UpdateTiming(s.CoolingTimeMinutes, s.LiveTimeSeconds);
            item.PropertyChanged += (o, e) => NotifyCocktailMetrics();
            ActiveNuclides.Add(item);
        }

        _selectedDiscretePresetIndex = snapshot.SelectedDiscretePresetIndex;
        if (snapshot.SelectedDiscretePresetId != null)
            _selectedDiscretePresetIndex = DiscreteLinePresets.ToList().FindIndex(p => p.Id == snapshot.SelectedDiscretePresetId);
        _photonPresetId = snapshot.PhotonSource?.PresetId;
        _photonPresetRevision = snapshot.PhotonSource?.Revision ?? 0;
        _photonNormalizationIndex = (int)(snapshot.PhotonSource?.Normalization ?? PhotonNormalization.EmittedPhotonRate);
        _photonParentActivityKBq = snapshot.PhotonSource?.ParentActivityKBq ?? 100;
        _newLineEnergyKeV = snapshot.NewLineEnergyKeV;
        _newLineIntensity = snapshot.NewLineIntensity;
        _newLineDescription = snapshot.NewLineDescription;
        _discreteLinesTextInput = snapshot.DiscreteLinesTextInput;

        DiscreteLines.Clear();
        foreach (var d in snapshot.DiscreteLines)
        {
            var item = new DiscreteLineItem(d.EnergyKeV, d.Intensity, d.Description);
            item.PropertyChanged += (s, e) => HandleDiscreteLineEdit();
            DiscreteLines.Add(item);
        }
        snapshot.PhotonSource?.Validate(DiscreteLines.ToList());

        _selectedSpectrumPresetIndex = snapshot.SelectedSpectrumPresetIndex;
        _spectrumBinsTextInput = snapshot.SpectrumBinsTextInput;

        SpectrumBins.Clear();
        foreach (var b in snapshot.SpectrumBins)
        {
            var item = new SpectrumBinItem(b.MinEnergyKeV, b.MaxEnergyKeV, b.Weight);
            item.PropertyChanged += (s, e) => { FormatSpectrumBinsAsText(); InvalidateDetectorSpectrum(); };
            SpectrumBins.Add(item);
        }

        _sourceGeometry = snapshot.SourceGeometry;
        _selectedContainerPresetIndex = snapshot.SelectedContainerPresetIndex;
        _sourceInWell = snapshot.SourceInWell;
        _standoffDistanceMm = snapshot.StandoffDistanceMm;
        _sourceDiskRadiusMm = snapshot.SourceDiskRadiusMm;
        _vialOuterRadiusMm = snapshot.VialOuterRadiusMm;
        _vialHeightMm = snapshot.VialHeightMm;
        _matrixFillHeightMm = snapshot.MatrixFillHeightMm;
        _marinelliOuterRadiusMm = snapshot.MarinelliOuterRadiusMm;
        _marinelliTotalHeightMm = snapshot.MarinelliTotalHeightMm;
        _marinelliWellDepthMm = snapshot.MarinelliWellDepthMm;
        _marinelliAnnularGapMm = snapshot.MarinelliAnnularGapMm;
        _matrixMaterial = snapshot.MatrixMaterial;
        _matrixDensityGcm3 = snapshot.MatrixDensityGcm3;
        _containerWallMm = snapshot.ContainerWallMm;
        _containerWallMaterial = snapshot.ContainerWallMaterial;
        _selectedEncapsulationPresetIndex = snapshot.SelectedEncapsulationPresetIndex;
        _encapsulationEnabled = snapshot.EncapsulationEnabled;
        _encapsulationPreset = snapshot.EncapsulationPreset;
        _encapsulationInverted = snapshot.EncapsulationInverted;
        _encapsulationBodyMaterial = snapshot.EncapsulationBodyMaterial;
        _encapsulationBodyDiameterMm = snapshot.EncapsulationBodyDiameterMm;
        _encapsulationBodyThicknessMm = snapshot.EncapsulationBodyThicknessMm;
        _encapsulationWellDiameterMm = snapshot.EncapsulationWellDiameterMm;
        _encapsulationWindowThicknessMm = snapshot.EncapsulationWindowThicknessMm;
        _encapsulationWindowMaterial = snapshot.EncapsulationWindowMaterial;
        _encapsulationPlugMaterial = snapshot.EncapsulationPlugMaterial;
        _encapsulationActiveDiameterMm = snapshot.EncapsulationActiveDiameterMm;
        _encapsulationActiveThicknessMm = snapshot.EncapsulationActiveThicknessMm;
        _encapsulationBackingMaterial = snapshot.EncapsulationBackingMaterial;
        _encapsulationBackingThicknessMm = snapshot.EncapsulationBackingThicknessMm;
        _encapsulationEdited = snapshot.EncapsulationEdited;
        _sourceXMm = snapshot.SourceXMm;
        _sourceYMm = snapshot.SourceYMm;
        _sourceZMm = snapshot.SourceZMm;
        _sourceTiltThetaDeg = snapshot.SourceTiltThetaDeg;
        _sourceAzimuthPhiDeg = snapshot.SourceAzimuthPhiDeg;

        _detectorCategory = snapshot.DetectorCategory;
        _selectedPresetIndex = snapshot.SelectedPresetIndex;
        _detectorEdited = snapshot.DetectorEdited;
        _resolutionMinKeV = snapshot.ResolutionMinKeV;
        _resolutionMaxKeV = snapshot.ResolutionMaxKeV;
        _crystalShape = snapshot.CrystalShape;
        _widthMm = snapshot.WidthMm;
        _heightMm = snapshot.HeightMm;
        _thicknessMm = snapshot.ThicknessMm;
        _frontDeadLayerMm = snapshot.FrontDeadLayerMm;
        _sideDeadLayerMm = snapshot.SideDeadLayerMm;
        _rearDeadLayerMm = snapshot.RearDeadLayerMm;
        _independentGeometry = snapshot.IndependentGeometry;
        _useMaterialDensityOverride = snapshot.UseMaterialDensityOverride;
        _expandedCoaxial = snapshot.ExpandedCoaxial;
        _topology = snapshot.Topology;
        _detectorMaterial = snapshot.DetectorMaterial;
        _detectorRadiusMm = snapshot.DetectorRadiusMm;
        _detectorLengthMm = snapshot.DetectorLengthMm;
        _detectorDensityGcm3 = snapshot.DetectorDensityGcm3;
        _casingThicknessMm = snapshot.CasingThicknessMm;
        _windowThicknessMm = snapshot.WindowThicknessMm;
        _windowMaterial = snapshot.WindowMaterial;
        _reflectorThicknessMm = snapshot.ReflectorThicknessMm;
        _opticalWindowThicknessMm = snapshot.OpticalWindowThicknessMm;
        _opticalWindowMaterial = snapshot.OpticalWindowMaterial;
        _enablePmtBackscatter = snapshot.EnablePmtBackscatter;
        _pmtLengthMm = snapshot.PmtLengthMm;
        _pmtDensityGcm3 = snapshot.PmtDensityGcm3;
        _wellRadiusMm = snapshot.WellRadiusMm;
        _wellDepthMm = snapshot.WellDepthMm;
        _wellLinerThicknessMm = snapshot.WellLinerThicknessMm;
        _wellLinerMaterial = snapshot.WellLinerMaterial;
        _coaxialCoreRadiusMm = snapshot.CoaxialCoreRadiusMm;
        _coaxialCoreDepthMm = snapshot.CoaxialCoreDepthMm;
        _coaxialBoreTipRadiusMm = snapshot.CoaxialBoreTipRadiusMm;
        _coaxialBulletRadiusMm = snapshot.CoaxialBulletRadiusMm;
        _coaxialOuterDeadLayerMm = snapshot.CoaxialOuterDeadLayerMm;
        _coaxialInnerDeadLayerMm = snapshot.CoaxialInnerDeadLayerMm;
        _coaxialContactPinRadiusMm = snapshot.CoaxialContactPinRadiusMm;
        _coaxialContactPinLengthMm = snapshot.CoaxialContactPinLengthMm;
        _coaxialCopperCupThicknessMm = snapshot.CoaxialCopperCupThicknessMm;
        _coaxialCopperCupLengthMm = snapshot.CoaxialCopperCupLengthMm;
        _coaxialCopperCupBottomMm = snapshot.CoaxialCopperCupBottomMm;
        _detectorXMm = snapshot.DetectorXMm;
        _detectorYMm = snapshot.DetectorYMm;
        _detectorZMm = snapshot.DetectorZMm;
        _detectorTiltThetaDeg = snapshot.DetectorTiltThetaDeg;
        _detectorAzimuthPhiDeg = snapshot.DetectorAzimuthPhiDeg;
        _coeffA = snapshot.CoeffA;
        _coeffB = snapshot.CoeffB;
        _coeffC = snapshot.CoeffC;

        _environmentPresetId = snapshot.EnvironmentPresetId;
        ActiveEnvironmentAccessory = snapshot.EnvironmentAccessory;
        _shieldEnclosureMode = snapshot.ShieldEnclosureMode;
        _surroundingsMode = snapshot.SurroundingsMode;
        _selectedEnvironmentPresetIndex = snapshot.SelectedEnvironmentPresetIndex;
        _environmentAtmosphere = (snapshot.SelectedAtmosphereIndex == 1) ? "vacuum" : "air";
        _environmentEdited = snapshot.EnvironmentEdited;
        _isGradedShieldEnabled = snapshot.IsGradedShieldEnabled;
        _rememberedTinThicknessMm = snapshot.RememberedTinThicknessMm;
        _rememberedCopperThicknessMm = snapshot.RememberedCopperThicknessMm;
        _environmentLeadThicknessMm = snapshot.EnvironmentLeadThicknessMm;
        _environmentCavityRadiusMm = snapshot.EnvironmentCavityRadiusMm;
        _environmentCavityHeightMm = snapshot.EnvironmentCavityHeightMm;
        _environmentTinThicknessMm = snapshot.EnvironmentTinThicknessMm;
        _environmentCopperThicknessMm = snapshot.EnvironmentCopperThicknessMm;
        _environmentTableThicknessMm = snapshot.EnvironmentTableThicknessMm;
        _environmentTableHeightMm = snapshot.EnvironmentTableHeightMm;
        _environmentRoomDistanceM = snapshot.EnvironmentRoomDistanceM;
        _environmentCeilingHeightM = snapshot.EnvironmentCeilingHeightM;
        _environmentTableWidthMm = snapshot.EnvironmentTableWidthMm;
        _environmentWallThicknessMm = snapshot.EnvironmentWallThicknessMm;
        _environmentShieldMaterial = snapshot.EnvironmentShieldMaterial;
        _environmentTinLinerMaterial = snapshot.EnvironmentTinLinerMaterial;
        _environmentCopperLinerMaterial = snapshot.EnvironmentCopperLinerMaterial;
        _environmentTableMaterial = snapshot.EnvironmentTableMaterial;
        _environmentWallMaterial = snapshot.EnvironmentWallMaterial;

        string? selectedCustomObjectId = SelectedCustomObject?.Id;
        _suppressEnvironmentCustomObjectsEvents = true;
        try
        {
            DetachAllEnvironmentCustomObjectHandlers();
            _environmentCustomObjects.Clear();
            foreach (var customObj in snapshot.EnvironmentCustomObjects ?? Enumerable.Empty<EnvironmentCustomObject>())
            {
                if (customObj == null) continue;
                var clone = customObj.Clone();
                _environmentCustomObjects.Add(clone);
                AttachEnvironmentCustomObjectHandlers(new[] { clone });
            }
        }
        finally
        {
            _suppressEnvironmentCustomObjectsEvents = false;
        }

        string? selectedMaterialId = SelectedCustomMaterial?.Id;
        _suppressMaterialCollectionRefresh = true;
        try
        {
            CustomMaterials.Clear();
            foreach (var cm in snapshot.CustomMaterials)
            {
                CustomMaterials.Add(cm.Clone());
                if (!_isWorkingCopy) DetectorLibrary.RegisterCustomMaterial(cm);
            }
        }
        finally
        {
            _suppressMaterialCollectionRefresh = false;
        }
        SelectedCustomMaterial = CustomMaterials.FirstOrDefault(m => m.Id == selectedMaterialId) ?? CustomMaterials.FirstOrDefault();
        SelectedCustomObject = _environmentCustomObjects.FirstOrDefault(o => string.Equals(o?.Id, selectedCustomObjectId, StringComparison.OrdinalIgnoreCase))
            ?? _environmentCustomObjects.FirstOrDefault();

        _batchIncrementUsesTime = snapshot.BatchIncrementUsesTime;
        _requestedBatchTime = snapshot.RequestedBatchTime;
        _totalEvents = snapshot.TotalEvents;
        _effectiveEmissionRate = snapshot.EffectiveEmissionRate;
        _threads = Math.Clamp(snapshot.Threads, 1, Math.Max(1, _maxProcessors));
        _selectedThreadOption = _availableThreads.FirstOrDefault(t => t.Threads == _threads) ?? _availableThreads.Last();
        _channels = snapshot.Channels;
        _maxEnergyKeV = snapshot.MaxEnergyKeV;
        _seed = snapshot.Seed;
        _roiBackgroundWidthChannels = Math.Clamp(snapshot.RoiBackgroundWidthChannels, 1, 64);

        _physics = snapshot.Physics;

        _materialDropdownWritebackSuppressDepth++;
        try
        {
            InvalidateGeometryWarningCache();
            NotifyCalculatedConfigurationProperties();
        }
        finally
        {
            _materialDropdownWritebackSuppressDepth--;
        }
    }

    public MainViewModel CreateConfigurationWorkingCopy()
    {
        var copy = new MainViewModel(isWorkingCopy: true);
        var snapshot = CreateConfigurationSnapshot();
        copy.ApplyConfigurationSnapshot(snapshot);
        copy._configurationSpectrumPhysicsSummary = SpectrumPhysicsSummary;
        copy.AppearanceMode = AppearanceMode;
        copy.ColorSettings = ColorSettings.Clone();
        copy.SpectrumColors = SpectrumColors.Clone();
        return copy;
    }

    public void CommitConfigurationFromWorkingCopy(MainViewModel workingCopy)
    {
        ArgumentNullException.ThrowIfNull(workingCopy);
        _colorSettings.PropertyChanged -= OnColorSettingsPropertyChanged;
        _colorSettings = workingCopy.ColorSettings.Clone();
        _colorSettings.PropertyChanged += OnColorSettingsPropertyChanged;
        OnPropertyChanged(nameof(ColorSettings));
        _spectrumColors.PropertyChanged -= OnSpectrumColorsPropertyChanged;
        _spectrumColors = workingCopy.SpectrumColors.Clone();
        _spectrumColors.PropertyChanged += OnSpectrumColorsPropertyChanged;
        OnPropertyChanged(nameof(SpectrumColors));
        ApplyAppAppearance();
        SpectrumThemeChanged?.Invoke();
        var normalized = workingCopy.CreateConfigurationWorkingCopy();
        foreach (var material in normalized.CustomMaterials)
            if (material.CanNormalize && !material.IsNormalized) material.AutoNormalize();
        var errors = normalized.ValidateConfiguration();
        if (errors.Count != 0)
            throw new ArgumentException("Configuration was not saved: " + string.Join("; ", errors.Select(e => e.Message)), nameof(workingCopy));
        var snapshot = normalized.CreateConfigurationSnapshot();
        CommitConfigurationSnapshot(snapshot);
    }

    public void CommitConfigurationSnapshot(ExperimentSetupSnapshot newSnapshot)
    {
        ArgumentNullException.ThrowIfNull(newSnapshot);

        var currentSnapshot = CreateConfigurationSnapshot();
        if (!newSnapshot.HasAnyChanges(currentSnapshot))
        {
            return;
        }

        bool geometryChanged = newSnapshot.HasGeometryChanges(currentSnapshot);
        bool spectrumChanged = newSnapshot.HasSpectrumAffectingChanges(currentSnapshot);
        bool physicsChanged = newSnapshot.Physics != currentSnapshot.Physics;
        bool resolutionChanged = newSnapshot.HasResolutionCoefficientChanges(currentSnapshot);
        bool linesChanged = newSnapshot.HasExpectedLinesChanges(currentSnapshot);
        bool roiAnalysisChanged = newSnapshot.RoiBackgroundWidthChannels != currentSnapshot.RoiBackgroundWidthChannels;
        var selectedRoi = SelectedRoi;

        _isApplyingTransaction = true;
        try
        {
            ApplyConfigurationSnapshot(newSnapshot);
        }
        finally
        {
            _isApplyingTransaction = false;
        }

        if (physicsChanged)
        {
            _spectrumPhysicsInvalidated = CurrentSpectrum != null;
            DeleteSharedEngineStatus();
            ClearTrajectories();
            NotifyPhysicsSettings();
            OnPropertyChanged(nameof(IsSpectrumStale));
            OnPropertyChanged(nameof(CanContinue));
            StatusText = "Physics changed. Existing spectrum retains its physics metadata; the next acquisition starts a new spectrum.";
        }

        if (spectrumChanged)
        {
            InvalidateDetectorSpectrum();
        }
        else if (resolutionChanged)
        {
            OnResolutionCoefficientsChanged();
        }
        else if (roiAnalysisChanged && _rois.Count > 0)
        {
            RecalculateRois();
        }

        if (geometryChanged)
        {
            GeometryChanged?.Invoke();
        }

        if (linesChanged || spectrumChanged)
        {
            RefreshExpectedEmissionLines();
            UpdateExpectedLinesMatchingRois();
        }

        if (roiAnalysisChanged && selectedRoi != null && _rois.Contains(selectedRoi))
            SelectedRoi = selectedRoi;

        SpectrumDisplayOptionsChanged?.Invoke();
        StatusText = "Experiment configuration committed.";
    }

    private int ResolveNuclideIndex(string? nuclideId, int fallbackIndex)
    {
        if (!string.IsNullOrWhiteSpace(nuclideId))
        {
            for (int i = 0; i < Nuclides.Count; i++)
            {
                if (string.Equals(Nuclides[i].Id, nuclideId, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }

        if (Nuclides.Count == 0)
            return 0;

        return Math.Clamp(fallbackIndex, 0, Nuclides.Count - 1);
    }

    internal void NotifyGeometryChanged() => GeometryChanged?.Invoke();

    private void NotifyCalculatedConfigurationProperties()
    {
        NotifyDetectorBrowser();
        NotifyNuclideBrowser();
        RefreshAllMaterialDropdowns();
        RefreshMaterialLibrary();
        NotifyMaterialLibrarySelection();
        NotifyPhysicsSettings();
        NotifyCocktailMetrics();
        NotifyBatchIncrement();
        OnPropertyChanged(nameof(SelectedEmissionMode));
        OnPropertyChanged(nameof(SelectedEmissionModeIndex));
        OnPropertyChanged(nameof(IsRadioactiveDecayMode));
        OnPropertyChanged(nameof(IsDiscreteLinesMode));
        OnPropertyChanged(nameof(IsHistogramSpectrumMode));
        OnPropertyChanged(nameof(SourceSummaryBadge));
        OnPropertyChanged(nameof(SelectedCocktailPresetIndex));
        OnPropertyChanged(nameof(SelectedDiscretePresetIndex));
        OnPropertyChanged(nameof(DecayTimingModeIndex));
        OnPropertyChanged(nameof(CoincidenceWindowMicroseconds));
        NotifyDecayTimingPresentationChanged();
        OnPropertyChanged(nameof(HasEvaluatedPhotonPreset));
        OnPropertyChanged(nameof(IsParentPhotonNormalization));
        OnPropertyChanged(nameof(CanEditPhotonRate));
        OnPropertyChanged(nameof(PhotonNormalizationIndex));
        OnPropertyChanged(nameof(PhotonParentActivityKBq));
        OnPropertyChanged(nameof(PhotonSourceSummary));
        OnPropertyChanged(nameof(DiscreteIntensityLabel));
        OnPropertyChanged(nameof(SelectedSpectrumPresetIndex));
        OnPropertyChanged(nameof(SelectedSourceGeometryIndex));
        OnPropertyChanged(nameof(SelectedContainerPresetIndex));
        OnPropertyChanged(nameof(SourceGeometry));
        OnPropertyChanged(nameof(IsPointDisk));
        OnPropertyChanged(nameof(IsVial));
        OnPropertyChanged(nameof(IsMarinelli));
        OnPropertyChanged(nameof(IsCylinderContainer));
        OnPropertyChanged(nameof(IsMarinelliContainer));
        OnPropertyChanged(nameof(CanBeInWell));
        OnPropertyChanged(nameof(IsVialExceedingWell));
        OnPropertyChanged(nameof(VialWellWarningNote));
        OnPropertyChanged(nameof(StandoffLabelText));
        OnPropertyChanged(nameof(StandoffDistanceMm));
        OnPropertyChanged(nameof(SourceDiskRadiusMm));
        OnPropertyChanged(nameof(VialDiameterMm));
        OnPropertyChanged(nameof(VialHeightMm));
        OnPropertyChanged(nameof(VialFillVolumeMl));
        OnPropertyChanged(nameof(MarinelliVolumeMl));
        OnPropertyChanged(nameof(ContainerWallMm));
        OnPropertyChanged(nameof(ContainerWallMaterial));
        OnPropertyChanged(nameof(SelectedContainerWallMaterialItem));
        OnPropertyChanged(nameof(SelectedEncapsulationPresetIndex));
        OnPropertyChanged(nameof(EncapsulationEnabled));
        OnPropertyChanged(nameof(EncapsulationPreset));
        OnPropertyChanged(nameof(EncapsulationInverted));
        OnPropertyChanged(nameof(IsCustomEncapsulation));
        OnPropertyChanged(nameof(EncapsulationBodyMaterial));
        OnPropertyChanged(nameof(SelectedEncapsulationBodyMaterialItem));
        OnPropertyChanged(nameof(EncapsulationBodyDiameterMm));
        OnPropertyChanged(nameof(EncapsulationBodyThicknessMm));
        OnPropertyChanged(nameof(EncapsulationWellDiameterMm));
        OnPropertyChanged(nameof(EncapsulationWindowThicknessMm));
        OnPropertyChanged(nameof(EncapsulationWindowMaterial));
        OnPropertyChanged(nameof(SelectedEncapsulationWindowMaterialItem));
        OnPropertyChanged(nameof(EncapsulationPlugMaterial));
        OnPropertyChanged(nameof(SelectedEncapsulationPlugMaterialItem));
        OnPropertyChanged(nameof(EncapsulationActiveDiameterMm));
        OnPropertyChanged(nameof(EncapsulationActiveThicknessMm));
        OnPropertyChanged(nameof(EncapsulationBackingMaterial));
        OnPropertyChanged(nameof(SelectedEncapsulationBackingMaterialItem));
        OnPropertyChanged(nameof(EncapsulationBackingThicknessMm));
        OnPropertyChanged(nameof(IsEncapsulationEdited));
        OnPropertyChanged(nameof(EncapsulationSummaryBadge));
        OnPropertyChanged(nameof(IsCompositeFoilSource));
        OnPropertyChanged(nameof(ShowLegacyEncapsulationSummary));
        OnPropertyChanged(nameof(MatrixDensityGcm3));
        OnPropertyChanged(nameof(SourceXMm));
        OnPropertyChanged(nameof(SourceYMm));
        OnPropertyChanged(nameof(SourceZMm));
        OnPropertyChanged(nameof(SourceTiltThetaDeg));
        OnPropertyChanged(nameof(SourceAzimuthPhiDeg));
        OnPropertyChanged(nameof(DetectorCategory));
        OnPropertyChanged(nameof(CategoryDetectorPresets));
        OnPropertyChanged(nameof(SelectedPresetIndex));
        OnPropertyChanged(nameof(BrowserDetectorPreset));
        OnPropertyChanged(nameof(SelectedDetectorPresetId));
        OnPropertyChanged(nameof(DetectorSummaryBadge));
        OnPropertyChanged(nameof(DetectorTechnicalSummary));
        OnPropertyChanged(nameof(ResolutionValidationMessage));
        OnPropertyChanged(nameof(ResolutionMinKeV));
        OnPropertyChanged(nameof(ResolutionMaxKeV));
        OnPropertyChanged(nameof(CrystalShape));
        OnPropertyChanged(nameof(IsRectangular));
        OnPropertyChanged(nameof(WidthMm));
        OnPropertyChanged(nameof(HeightMm));
        OnPropertyChanged(nameof(ThicknessMm));
        OnPropertyChanged(nameof(FrontDeadLayerMm));
        OnPropertyChanged(nameof(SideDeadLayerMm));
        OnPropertyChanged(nameof(RearDeadLayerMm));
        OnPropertyChanged(nameof(Topology));
        OnPropertyChanged(nameof(IsSolidCylinder));
        OnPropertyChanged(nameof(IsWellType));
        OnPropertyChanged(nameof(IsCoaxial));
        OnPropertyChanged(nameof(IsScintillator));
        OnPropertyChanged(nameof(ShowScintillatorOpticalControls));
        OnPropertyChanged(nameof(ShowInactiveDeadLayers));
        OnPropertyChanged(nameof(DetectorMaterial));
        OnPropertyChanged(nameof(DetectorRadiusMm));
        OnPropertyChanged(nameof(DetectorLengthMm));
        OnPropertyChanged(nameof(DetectorDensityGcm3));
        OnPropertyChanged(nameof(CasingThicknessMm));
        OnPropertyChanged(nameof(WindowThicknessMm));
        OnPropertyChanged(nameof(WindowMaterial));
        OnPropertyChanged(nameof(ReflectorThicknessMm));
        OnPropertyChanged(nameof(OpticalWindowThicknessMm));
        OnPropertyChanged(nameof(EnablePmtBackscatter));
        OnPropertyChanged(nameof(PmtLengthMm));
        OnPropertyChanged(nameof(WellRadiusMm));
        OnPropertyChanged(nameof(WellDepthMm));
        OnPropertyChanged(nameof(WellLinerThicknessMm));
        OnPropertyChanged(nameof(WellLinerMaterial));
        OnPropertyChanged(nameof(CoaxialCoreRadiusMm));
        OnPropertyChanged(nameof(CoaxialCoreDepthMm));
        OnPropertyChanged(nameof(CoaxialBoreTipRadiusMm));
        OnPropertyChanged(nameof(CoaxialBulletRadiusMm));
        OnPropertyChanged(nameof(CoaxialOuterDeadLayerMm));
        OnPropertyChanged(nameof(CoaxialInnerDeadLayerMm));
        OnPropertyChanged(nameof(CoaxialContactPinRadiusMm));
        OnPropertyChanged(nameof(CoaxialContactPinLengthMm));
        OnPropertyChanged(nameof(CoaxialCopperCupThicknessMm));
        OnPropertyChanged(nameof(CoaxialCopperCupLengthMm));
        OnPropertyChanged(nameof(CoaxialCopperCupBottomMm));
        OnPropertyChanged(nameof(DetectorXMm));
        OnPropertyChanged(nameof(DetectorYMm));
        OnPropertyChanged(nameof(DetectorZMm));
        OnPropertyChanged(nameof(DetectorTiltThetaDeg));
        OnPropertyChanged(nameof(DetectorAzimuthPhiDeg));
        OnPropertyChanged(nameof(CoeffA));
        OnPropertyChanged(nameof(CoeffB));
        OnPropertyChanged(nameof(CoeffC));
        OnPropertyChanged(nameof(ResolutionReadoutText));
        OnPropertyChanged(nameof(ResolutionFormulaText));
        OnPropertyChanged(nameof(FwhmKeV662));
        OnPropertyChanged(nameof(ResolutionPct662));
        OnPropertyChanged(nameof(McaSummaryBadge));
        OnPropertyChanged(nameof(ShieldEnclosureMode));
        OnPropertyChanged(nameof(SurroundingsMode));
        OnPropertyChanged(nameof(SelectedShieldEnclosureIndex));
        OnPropertyChanged(nameof(SelectedSurroundingsIndex));
        OnPropertyChanged(nameof(SelectedEnvironmentPresetIndex));
        OnPropertyChanged(nameof(SelectedDisplayEnvironmentPresetIndex));
        NotifyEnvironmentAccessorySelection();
        OnPropertyChanged(nameof(SelectedAtmosphereIndex));
        OnPropertyChanged(nameof(SelectedEnvironmentPreset));
        OnPropertyChanged(nameof(IsCustomEnvironmentPreset));
        OnPropertyChanged(nameof(IsCustomEnvironment));
        OnPropertyChanged(nameof(IsEnvironmentEdited));
        OnPropertyChanged(nameof(EnvironmentProvenance));
        OnPropertyChanged(nameof(IsShieldEnclosure));
        OnPropertyChanged(nameof(IsCountingRoom));
        OnPropertyChanged(nameof(HasLinerLayers));
        OnPropertyChanged(nameof(IsGradedShieldEnabled));
        OnPropertyChanged(nameof(EnvironmentPhysicsNote));
        OnPropertyChanged(nameof(EnvironmentInfoText));
        OnPropertyChanged(nameof(ShieldingSummaryBadge));
        OnPropertyChanged(nameof(EnvironmentBadgeText));
        OnPropertyChanged(nameof(EnvironmentLeadThicknessMm));
        OnPropertyChanged(nameof(EnvironmentCavityRadiusMm));
        OnPropertyChanged(nameof(EnvironmentCavityHeightMm));
        OnPropertyChanged(nameof(EnvironmentTinThicknessMm));
        OnPropertyChanged(nameof(EnvironmentCopperThicknessMm));
        OnPropertyChanged(nameof(EnvironmentTableThicknessMm));
        OnPropertyChanged(nameof(EnvironmentTableHeightMm));
        OnPropertyChanged(nameof(EnvironmentTableWidthMm));
        OnPropertyChanged(nameof(EnvironmentRoomDistanceM));
        OnPropertyChanged(nameof(EnvironmentCeilingHeightM));
        OnPropertyChanged(nameof(EnvironmentWallThicknessMm));
        OnPropertyChanged(nameof(EnvironmentCustomObjects));
        NotifyEnvironmentCustomObjectsListChanged();
        NotifySelectedCustomObjectChanged();
        OnPropertyChanged(nameof(BatchIncrementModeIndex));
        OnPropertyChanged(nameof(BatchIncrementValue));
        OnPropertyChanged(nameof(EffectiveEmissionRate));
        OnPropertyChanged(nameof(Threads));
        OnPropertyChanged(nameof(SelectedThreadOption));
        OnPropertyChanged(nameof(ThreadLoadText));
        OnPropertyChanged(nameof(Channels));
        OnPropertyChanged(nameof(MaxEnergyKeV));
        OnPropertyChanged(nameof(EnergyBinWidthKeV));
        OnPropertyChanged(nameof(EnergyBinWidthText));
        OnPropertyChanged(nameof(Seed));
        OnPropertyChanged(nameof(RoiBackgroundWidthChannels));
        OnPropertyChanged(string.Empty);
    }
}
