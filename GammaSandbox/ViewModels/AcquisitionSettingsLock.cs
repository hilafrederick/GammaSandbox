using System;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    // Display, playback and live progress remain editable. Physical inputs, response,
    // binning and acquisition parameters stay fixed until the active operation ends.
    private static bool IsAcquisitionSetting(string? name) => name != null && (
        name.StartsWith("Detector", StringComparison.Ordinal) ||
        name.StartsWith("Source", StringComparison.Ordinal) ||
        name.StartsWith("Photon", StringComparison.Ordinal) ||
        name.StartsWith("DecayTiming", StringComparison.Ordinal) || name.StartsWith("CoincidenceWindow", StringComparison.Ordinal) ||
        name.StartsWith("Environment", StringComparison.Ordinal) ||
        name.StartsWith("Coaxial", StringComparison.Ordinal) ||
        name.StartsWith("Well", StringComparison.Ordinal) ||
        name.StartsWith("Matrix", StringComparison.Ordinal) ||
        name.StartsWith("Vial", StringComparison.Ordinal) ||
        name.StartsWith("Marinelli", StringComparison.Ordinal) ||
        name is nameof(SelectedNuclideIndex) or nameof(SelectedCocktailPresetIndex) or
            nameof(SelectedContainerPresetIndex) or nameof(SelectedDiscretePresetIndex) or
            nameof(SelectedSpectrumPresetIndex) or nameof(SelectedEmissionMode) or
            nameof(ActivityKBq) or nameof(CoolingTimeMinutes) or nameof(LiveTimeSeconds) or
            nameof(StandoffDistanceMm) or nameof(ContainerWallMm) or
            nameof(EffectiveEmissionRate) or nameof(Topology) or nameof(CrystalShape) or
            nameof(WidthMm) or nameof(HeightMm) or nameof(ThicknessMm) or
            nameof(FrontDeadLayerMm) or nameof(SideDeadLayerMm) or nameof(RearDeadLayerMm) or
            nameof(ReflectorThicknessMm) or nameof(CasingThicknessMm) or nameof(WindowThicknessMm) or
            nameof(WindowMaterial) or nameof(LightGuideThicknessMm) or nameof(OpticalWindowThicknessMm) or
            nameof(OpticalWindowMaterial) or nameof(EnablePmtBackscatter) or nameof(PmtLengthMm) or
            nameof(PmtDensityGcm3) or nameof(CoeffA) or nameof(CoeffB) or nameof(CoeffC) or
            nameof(ResolutionMinKeV) or nameof(ResolutionMaxKeV) or nameof(Threads) or
            nameof(SelectedThreadOption) or nameof(TotalEvents) or nameof(Seed) or
            nameof(Channels) or nameof(MaxEnergyKeV) or nameof(HistoriesToTrace) or
            nameof(HistoriesToTraceInput) or nameof(RecordTrajectories) or nameof(MaxRecordedTrajectories));

    private void InitializeAcquisitionSettingsLock()
    {
        ((AcquisitionSettingsCollection<SourceNuclideItem>)ActiveNuclides).CanEditConfiguration=()=>CanEditParameters;
        ((AcquisitionSettingsCollection<DiscreteLineItem>)DiscreteLines).CanEditConfiguration=()=>CanEditParameters;
        ((AcquisitionSettingsCollection<SpectrumBinItem>)SpectrumBins).CanEditConfiguration=()=>CanEditParameters;
    }
}
