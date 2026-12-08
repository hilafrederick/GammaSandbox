using System;
using System.Collections.Generic;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public sealed record ConfigurationIssue(SetupSection Section, string Property, string Message, string? MaterialId = null, string? CustomObjectId = null);

public sealed record GeometryWarningSummary(
    bool HasGeometryWarning,
    string SummaryMessage,
    IReadOnlyList<string> Messages,
    IReadOnlySet<EnvironmentCustomObject> OverlappingCustomObjects,
    SetupSection PrimarySection = SetupSection.Environment)
{
    public static GeometryWarningSummary None { get; } = new(
        false,
        string.Empty,
        Array.Empty<string>(),
        new HashSet<EnvironmentCustomObject>(ReferenceEqualityComparer.Instance));
}

public partial class MainViewModel
{
    private GeometryWarningSummary? _cachedGeometryWarning;

    public bool HasGeometryWarning => GetGeometryWarningSummary().HasGeometryWarning;
    public string GeometryWarningBannerText => GetGeometryWarningSummary().SummaryMessage;
    public SetupSection PrimaryGeometryWarningSection => GetGeometryWarningSummary().PrimarySection;

    internal void InvalidateGeometryWarningCache()
    {
        bool hadWarning = _cachedGeometryWarning?.HasGeometryWarning ?? false;
        string? prevText = _cachedGeometryWarning?.SummaryMessage;
        _cachedGeometryWarning = null;
        if (Avalonia.Application.Current != null && !Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(NotifyGeometryWarningProperties);
            return;
        }
        NotifyGeometryWarningProperties(hadWarning, prevText);
    }

    private void NotifyGeometryWarningProperties() => NotifyGeometryWarningProperties(hadWarning: null, prevText: null);

    private void NotifyGeometryWarningProperties(bool? hadWarning, string? prevText)
    {
        // Recompute once if listeners exist or state may have changed so HUD/status bar stay synchronized.
        var current = GetGeometryWarningSummary();
        if (hadWarning != current.HasGeometryWarning || !string.Equals(prevText, current.SummaryMessage, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(HasGeometryWarning));
            OnPropertyChanged(nameof(GeometryWarningBannerText));
            OnPropertyChanged(nameof(PrimaryGeometryWarningSection));
        }
    }

    public GeometryWarningSummary GetGeometryWarningSummary()
    {
        if (_cachedGeometryWarning != null)
            return _cachedGeometryWarning;

        var issues = new List<ConfigurationIssue>();
        var overlappingObjects = new HashSet<EnvironmentCustomObject>(ReferenceEqualityComparer.Instance);
        var envBounds = ComputeEnvironmentGeometryBounds();
        CollectEnvironmentDimensionIssues(envBounds, issues);
        CollectCustomObjectIssues(envBounds, knownMaterials: null, issues, overlappingObjects);

        // Also capture physical container/detector dimension errors that prevent valid transport.
        try { DetectorValidation.Validate(CreateSimulationConfig()); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OverflowException)
        {
            issues.Add(new(SetupSection.Detector, nameof(DetectorRadiusMm), ex.Message));
        }
        CollectSourceContainerDimensionIssues(issues);

        if (issues.Count == 0)
        {
            _cachedGeometryWarning = GeometryWarningSummary.None;
            return _cachedGeometryWarning;
        }

        var distinctMessages = issues.Select(i => i.Message).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToArray();
        string summary = distinctMessages.Length switch
        {
            0 => string.Empty,
            1 => distinctMessages[0],
            _ => $"{distinctMessages[0]} (+{distinctMessages.Length - 1} more)"
        };
        _cachedGeometryWarning = new GeometryWarningSummary(
            true, summary, distinctMessages, overlappingObjects, issues[0].Section);
        return _cachedGeometryWarning;
    }
    /// <summary>Validates the complete proposed transaction, including definitions not currently selected.</summary>
    public IReadOnlyList<ConfigurationIssue> ValidateConfiguration(bool allowMaterialNormalization = false)
    {
        var issues = new List<ConfigurationIssue>();
        void Check(SetupSection section, string property, Action action)
        {
            try { action(); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or OverflowException)
            {
                if (section == SetupSection.Detector)
                    property = e.Message switch
                    {
                        var m when m.Contains("response", StringComparison.OrdinalIgnoreCase) || m.Contains("resolution", StringComparison.OrdinalIgnoreCase) => nameof(CoeffA),
                        var m when m.Contains("Well", StringComparison.OrdinalIgnoreCase) => nameof(WellRadiusMm),
                        var m when m.Contains("bore", StringComparison.OrdinalIgnoreCase) || m.Contains("contact", StringComparison.OrdinalIgnoreCase) => nameof(CoaxialCoreRadiusMm),
                        var m when m.StartsWith("Density") => nameof(DetectorDensityGcm3),
                        var m when m.StartsWith("Length") => nameof(DetectorLengthMm),
                        var m when m.StartsWith("Width") => nameof(WidthMm),
                        var m when m.StartsWith("Height") => nameof(HeightMm),
                        var m when m.StartsWith("Dead layers") => nameof(FrontDeadLayerMm),
                        _ => property
                    };
                issues.Add(new(section, property, e.Message));
            }
        }
        void Number(SetupSection section, string property, double minimum = 0, bool strict = false, double maximum = double.MaxValue)
        {
            double value = Convert.ToDouble(GetType().GetProperty(property)!.GetValue(this));
            if (!double.IsFinite(value) || (strict ? value <= minimum : value < minimum) || value > maximum)
                issues.Add(new(section, property, $"{property}: enter a finite value {(strict ? "greater than" : "at least")} {minimum:G} and at most {maximum:G}."));
        }
        void Numbers(SetupSection section, string names, bool strict = false)
        { foreach (var name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries)) Number(section, name, strict: strict); }

        Check(SetupSection.Physics, nameof(Physics), () => Physics.Validate());
        if (!string.IsNullOrEmpty(PhysicsValidationMessage)) issues.Add(new(SetupSection.Physics, nameof(Physics), PhysicsValidationMessage));
        Check(SetupSection.Detector, nameof(DetectorRadiusMm), () => DetectorValidation.Validate(CreateSimulationConfig()));
        if (!DetectorCategories.Contains(DetectorCategory) || SelectedDetectorPresetChoice == null)
            issues.Add(new(SetupSection.Detector, nameof(SelectedDetectorPresetChoice), "Choose a detector family and preset, or a valid custom detector."));
        Numbers(SetupSection.Detector, "ResolutionMinKeV ResolutionMaxKeV", true);
        if (ResolutionMaxKeV < ResolutionMinKeV)
            issues.Add(new(SetupSection.Detector, nameof(ResolutionMaxKeV), "The resolution reference maximum must be at least its minimum."));
        Check(SetupSection.Source, nameof(SelectedEmissionModeIndex), () =>
        {
            var config = CreateSimulationConfig();
            try { _ = DecayTiming.Resolve(config); }
            catch (ArgumentException e)
            {
                issues.Add(new(SetupSection.Physics, nameof(DecayTimingModeIndex), e.Message));
                return;
            }
            SourceModel.Validate(config);
        });
        Numbers(SetupSection.Acquisition, "MaxEnergyKeV BatchIncrementValue", true);
        Number(SetupSection.Physics, nameof(CoincidenceWindowMicroseconds), .000001, maximum: 1e9);
        Number(SetupSection.Acquisition, nameof(Channels), 1, maximum: 1_048_576);
        Number(SetupSection.Acquisition, nameof(RoiBackgroundWidthChannels), 1, maximum: 64);
        Number(SetupSection.Acquisition, nameof(Threads), 1, maximum: 1024);
        Number(SetupSection.Acquisition, nameof(Seed), 1, maximum: int.MaxValue);
        if (!IsRadioactiveDecayMode) Number(SetupSection.Acquisition, nameof(EffectiveEmissionRate), strict: true);
        Numbers(SetupSection.Source, "SourceDiskRadiusMm");
        if (IsRadioactiveDecayMode) Number(SetupSection.Source, nameof(CoolingTimeMinutes));
        foreach (var name in new[] { nameof(SourceXMm), nameof(SourceYMm), nameof(SourceZMm), nameof(DetectorXMm), nameof(DetectorYMm), nameof(DetectorZMm), nameof(StandoffDistanceMm) })
            Number(name.StartsWith("Detector") ? SetupSection.Detector : SetupSection.Source, name, -double.MaxValue);
        Number(SetupSection.Source, nameof(SourceTiltThetaDeg), maximum: 180);
        Number(SetupSection.Source, nameof(SourceAzimuthPhiDeg), maximum: 360);
        Number(SetupSection.Detector, nameof(DetectorTiltThetaDeg), maximum: 180);
        Number(SetupSection.Detector, nameof(DetectorAzimuthPhiDeg), maximum: 360);
        if (IsRadioactiveDecayMode && ActiveNuclides.Count == 0)
            issues.Add(new(SetupSection.Source, nameof(ActiveNuclides), "Add at least one radioactive nuclide to the source."));
        else if (IsRadioactiveDecayMode && !ActiveNuclides.Any(n => n.IsEnabled))
            issues.Add(new(SetupSection.Source, nameof(ActiveNuclides), "Enable at least one radioactive nuclide."));
        if (IsDiscreteLinesMode && (DiscreteLines.Count == 0 || DiscreteLines.Any(l => !double.IsFinite(l.EnergyKeV) || l.EnergyKeV <= 0 || !double.IsFinite(l.Intensity) || l.Intensity < 0) || !DiscreteLines.Any(l => l.Intensity > 0)))
            issues.Add(new(SetupSection.Source, nameof(DiscreteLines), "Photon lines require positive finite energies, nonnegative intensities, and a positive total intensity."));
        if (IsHistogramSpectrumMode && (SpectrumBins.Count == 0 || SpectrumBins.Any(b => !double.IsFinite(b.EMinKeV + b.EMaxKeV + b.Weight) || b.EMinKeV < 0 || b.EMaxKeV <= b.EMinKeV || b.Weight < 0) || !SpectrumBins.Any(b => b.Weight > 0)))
            issues.Add(new(SetupSection.Source, nameof(SpectrumBins), "Spectrum bins require ordered finite energy bounds, nonnegative weights, and a positive total weight."));
        if (!IsPointDisk)
        {
            Numbers(SetupSection.Source, "MatrixDensityGcm3 MatrixFillHeightMm", true);
            Numbers(SetupSection.Source, "ContainerWallMm");
            CollectSourceContainerDimensionIssues(issues);
        }
        if (EncapsulationEnabled)
        {
            Numbers(SetupSection.Source, "EncapsulationBodyDiameterMm EncapsulationBodyThicknessMm EncapsulationActiveDiameterMm", true);
            Numbers(SetupSection.Source, "EncapsulationActiveThicknessMm", !IsCompositeFoilSource);
            Numbers(SetupSection.Source, "EncapsulationWindowThicknessMm EncapsulationBackingThicknessMm EncapsulationWellDiameterMm");
        }
        var envBounds = ComputeEnvironmentGeometryBounds();
        if (IsShieldEnclosure || ShieldEnclosureMode != "none")
        {
            Numbers(SetupSection.Environment, "EnvironmentLeadThicknessMm EnvironmentTinThicknessMm EnvironmentCopperThicknessMm");
            Numbers(SetupSection.Environment, "EnvironmentCavityRadiusMm EnvironmentCavityHeightMm", true);
        }
        if (SurroundingsMode != "open_atmosphere")
        {
            Numbers(SetupSection.Environment, "EnvironmentTableThicknessMm EnvironmentTableWidthMm EnvironmentTableHeightMm", true);
        }
        if (IsCountingRoom)
        {
            Numbers(SetupSection.Environment, "EnvironmentRoomDistanceM EnvironmentCeilingHeightM EnvironmentWallThicknessMm", true);
        }
        CollectEnvironmentDimensionIssues(envBounds, issues);

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var material in CustomMaterials)
        {
            foreach (var error in material.ValidationErrors(allowMaterialNormalization))
                issues.Add(new(SetupSection.Materials, error.StartsWith("Density") ? "SelectedCustomMaterial.DensityGcm3" : error.Contains("mass", StringComparison.OrdinalIgnoreCase) ? "MaterialCompositionStatus" : error.Contains("element") ? "ElementSymbol" : "SelectedCustomMaterial.Name", $"{material.Name}: {error}", material.Id));
            if (!ids.Add(material.Id)) issues.Add(new(SetupSection.Materials, nameof(SelectedCustomMaterial), $"Duplicate material ID: {material.Id}", material.Id));
        }
        // Validate the stored identity, not a selector adapter which may display a fallback option.
        var knownMaterials = new HashSet<string>(BuiltinMaterials.Select(m => m.Id).Concat(DetectorLibrary.Materials.Keys), StringComparer.OrdinalIgnoreCase);
        foreach (var property in GetType().GetProperties().Where(p => p.Name.StartsWith("Available") && p.PropertyType == typeof(IReadOnlyList<MaterialDropdownItem>)))
            foreach (var option in (IReadOnlyList<MaterialDropdownItem>)property.GetValue(this)!)
                if (!option.IsHeader) knownMaterials.Add(option.Id);
        knownMaterials.Add("G4_SILICON_DIOXIDE"); knownMaterials.Add("Epoxy");
        foreach (var material in CustomMaterials) { knownMaterials.Add(material.Id); knownMaterials.Add(material.Name); }
        foreach (var (name, field, section, active) in new[]
        {
            (nameof(DetectorMaterial), "SelectedDetectorMaterialItem", SetupSection.Detector, true),
            (nameof(WindowMaterial), "SelectedWindowMaterialItem", SetupSection.Detector, true),
            (nameof(WellLinerMaterial), "SelectedWellLinerMaterialItem", SetupSection.Detector, IsWellType),
            (nameof(OpticalWindowMaterial), "SelectedOpticalWindowMaterialItem", SetupSection.Detector, ShowScintillatorOpticalControls),
            (nameof(MatrixMaterial), "SelectedMatrixMaterialItem", SetupSection.Source, !IsPointDisk),
            (nameof(ContainerWallMaterial), "SelectedContainerWallMaterialItem", SetupSection.Source, !IsPointDisk),
            (nameof(EnvironmentShieldMaterial), "SelectedShieldMaterialItem", SetupSection.Environment, IsShieldEnclosure),
            (nameof(EnvironmentTinLinerMaterial), "SelectedTinLinerMaterialItem", SetupSection.Environment, IsShieldEnclosure && EnvironmentTinThicknessMm > 0),
            (nameof(EnvironmentCopperLinerMaterial), "SelectedCopperLinerMaterialItem", SetupSection.Environment, IsShieldEnclosure && EnvironmentCopperThicknessMm > 0),
            (nameof(EnvironmentTableMaterial), "SelectedTableMaterialItem", SetupSection.Environment, SurroundingsMode != "open_atmosphere"),
            (nameof(EnvironmentWallMaterial), "SelectedWallMaterialItem", SetupSection.Environment, SurroundingsMode == "counting_room"),
            (nameof(EncapsulationBodyMaterial), "SelectedEncapsulationBodyMaterialItem", SetupSection.Source, EncapsulationEnabled),
            (nameof(EncapsulationWindowMaterial), "SelectedEncapsulationWindowMaterialItem", SetupSection.Source, EncapsulationEnabled),
            (nameof(EncapsulationBackingMaterial), "SelectedEncapsulationBackingMaterialItem", SetupSection.Source, EncapsulationEnabled)
        })
        {
            if (active && !knownMaterials.Contains((string)GetType().GetProperty(name)!.GetValue(this)!))
                issues.Add(new(section, field, "Select an existing material: " + name));
        }

        CollectCustomObjectIssues(envBounds, knownMaterials, issues, overlappingObjects: null);
        return issues;
    }

    private void CollectSourceContainerDimensionIssues(List<ConfigurationIssue> issues)
    {
        if (!IsPointDisk)
        {
            if (IsVial && double.IsFinite(VialOuterRadiusMm) && double.IsFinite(VialHeightMm)
                && double.IsFinite(ContainerWallMm) && double.IsFinite(MatrixFillHeightMm)
                && (MatrixFillHeightMm + ContainerWallMm > VialHeightMm || ContainerWallMm >= VialOuterRadiusMm))
            {
                issues.Add(new(SetupSection.Source, nameof(MatrixFillHeightMm), "The sample and container wall must fit inside the vial."));
            }
            if (IsMarinelli && double.IsFinite(MarinelliTotalHeightMm) && double.IsFinite(MarinelliWellDepthMm)
                && double.IsFinite(MatrixFillHeightMm)
                && (MarinelliWellDepthMm >= MarinelliTotalHeightMm || MatrixFillHeightMm > MarinelliTotalHeightMm))
            {
                issues.Add(new(SetupSection.Source, nameof(MarinelliWellDepthMm), "Marinelli well depth and fill must fit within the total height."));
            }
        }
        if (EncapsulationEnabled
            && double.IsFinite(EncapsulationBodyDiameterMm) && double.IsFinite(EncapsulationActiveDiameterMm)
            && double.IsFinite(EncapsulationWellDiameterMm) && double.IsFinite(EncapsulationBodyThicknessMm)
            && double.IsFinite(EncapsulationActiveThicknessMm)
            && (EncapsulationActiveDiameterMm > EncapsulationBodyDiameterMm || EncapsulationWellDiameterMm > EncapsulationBodyDiameterMm || EncapsulationActiveThicknessMm > EncapsulationBodyThicknessMm))
        {
            issues.Add(new(SetupSection.Source, nameof(EncapsulationBodyDiameterMm), "Encapsulation contents must fit inside its body."));
        }
    }

    private void CollectEnvironmentDimensionIssues(EnvironmentGeometryBounds envBounds, List<ConfigurationIssue> issues)
    {
        if (IsShieldEnclosure)
        {
            if (double.IsFinite(EnvironmentCavityRadiusMm) && EnvironmentCavityRadiusMm > 0 && envBounds.HasCavityRadiusOverlap)
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentCavityRadiusMm),
                    $"Cavity radius ({EnvironmentCavityRadiusMm:F1} mm) overlaps the detector/source assembly (minimum {envBounds.MinCavityRadiusMm:F1} mm required)."));
            if (double.IsFinite(EnvironmentCavityHeightMm) && EnvironmentCavityHeightMm > 0 && envBounds.HasCavityHeightOverlap)
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentCavityHeightMm),
                    $"Cavity height ({EnvironmentCavityHeightMm:F1} mm) overlaps the detector/source assembly (minimum {envBounds.MinCavityHeightMm:F1} mm required)."));
        }
        if (SurroundingsMode != "open_atmosphere")
        {
            if (envBounds.HasTableHeightOverlap)
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentTableHeightMm), "Table height must exceed the benchtop thickness."));
            if (IsCountingRoom && double.IsFinite(EnvironmentTableWidthMm) && EnvironmentTableWidthMm > 0 && envBounds.HasTableWidthOverlap)
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentTableWidthMm),
                    $"Table width ({EnvironmentTableWidthMm:F1} mm) is narrower than the setup footprint (minimum {envBounds.MinTableWidthMm:F1} mm required)."));
        }
        if (IsCountingRoom)
        {
            if (double.IsFinite(EnvironmentRoomDistanceM) && EnvironmentRoomDistanceM > 0 && envBounds.HasRoomWallOverlap)
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentRoomDistanceM),
                    $"Wall distance ({EnvironmentRoomDistanceM:F2} m) overlaps the bench or assembly (minimum {envBounds.MinRoomWallDistanceMm / 1000.0:F2} m required)."));
            if (double.IsFinite(EnvironmentCeilingHeightM) && EnvironmentCeilingHeightM > 0 && envBounds.HasRoomCeilingOverlap)
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentCeilingHeightM),
                    $"Ceiling height ({EnvironmentCeilingHeightM:F2} m) overlaps the bench, shield, or detector (minimum {envBounds.MinCeilingHeightMm / 1000.0:F2} m required)."));
        }
    }

    private void CollectCustomObjectIssues(
        EnvironmentGeometryBounds envBounds,
        IReadOnlySet<string>? knownMaterials,
        List<ConfigurationIssue> issues,
        HashSet<EnvironmentCustomObject>? overlappingObjects)
    {
        if (EnvironmentCustomObjects == null || EnvironmentCustomObjects.Count == 0)
            return;

        foreach (var obj in EnvironmentCustomObjects)
        {
            if (obj == null)
            {
                issues.Add(new(SetupSection.Environment, nameof(EnvironmentCustomObjects), "Environment custom object entry cannot be null."));
                continue;
            }

            foreach (var objErr in obj.ValidateParameters(knownMaterials))
            {
                string fieldProp = objErr.PropertyName switch
                {
                    nameof(EnvironmentCustomObject.MaterialId) => nameof(SelectedCustomObjectMaterialItem),
                    nameof(EnvironmentCustomObject.Shape) => nameof(SelectedCustomObjectShapeOption),
                    nameof(EnvironmentCustomObject.OpenEnds) => nameof(SelectedCustomObjectOpenEndOption),
                    _ => $"SelectedCustomObject.{objErr.PropertyName}"
                };
                issues.Add(new(SetupSection.Environment, fieldProp, objErr.Message, CustomObjectId: obj.Id));
            }
        }

        EnvironmentObjectGeometry.CollectOverlaps(this, envBounds, issues, overlappingObjects);

        if (IsWellType && SourceInWell)
        {
            foreach (var obj in EnvironmentCustomObjects)
            {
                if (obj is { IsEnabled: true, IsPresetObject: true, IsAccessoryObject: true } &&
                    (obj.Id.StartsWith("attenuation_", StringComparison.Ordinal) ||
                     obj.Id.StartsWith("low_energy_filter", StringComparison.Ordinal)))
                {
                    overlappingObjects?.Add(obj);
                    string label = string.IsNullOrWhiteSpace(obj.Name) ? obj.Id : obj.Name;
                    issues.Add(new(SetupSection.Environment, nameof(EnvironmentCustomObjects),
                        $"Custom object '{label}' sits outside the well opening and cannot intercept an in-well source; move the source outside the well.",
                        CustomObjectId: obj.Id));
                }
            }
        }
    }
}
