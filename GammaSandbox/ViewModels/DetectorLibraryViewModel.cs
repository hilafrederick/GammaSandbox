using System;
using System.Collections.Generic;
using System.Linq;
using GammaSandbox.Models;
using GammaSandbox.Services;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    private string _detectorCategory = DetectorLibrary.Categories[2];
    private bool _detectorEdited;
    private string _crystalShape = "cylindrical";
    private double _widthMm=15, _heightMm=15, _thicknessMm=10, _frontDeadLayerMm, _sideDeadLayerMm, _rearDeadLayerMm;
    private bool _independentGeometry;
    private bool _useMaterialDensityOverride;
    private bool _expandedCoaxial;
    private double _resolutionMinKeV=1, _resolutionMaxKeV=3000;
    private IReadOnlyList<DetectorPresetChoice>? _detectorPresetChoices;
    private bool _updatingDetectorBrowser;
    public double ResolutionMinKeV { get => _resolutionMinKeV; set { if(SetField(ref _resolutionMinKeV,value)) OnResolutionCoefficientsChanged(); } }
    public double ResolutionMaxKeV { get => _resolutionMaxKeV; set { if(SetField(ref _resolutionMaxKeV,value)) OnResolutionCoefficientsChanged(); } }
    public string ResolutionValidationMessage
    {
        get
        {
            if(SelectedDetectorPresetId is "nai-3x3" or "hpge-bulletized") return "Legacy authoritative response; original extrapolation behavior retained.";
            try { DetectorValidation.ValidateResolution(CoeffA,CoeffB,CoeffC,ResolutionMinKeV,Math.Max(ResolutionMaxKeV,MaxEnergyKeV)); }
            catch(ArgumentException ex) { return "Invalid response: " + ex.Message; }
            return MaxEnergyKeV>ResolutionMaxKeV ? "Extrapolation: histogram extends beyond the response reference range." : "Representative Gaussian response; valid positive widths over the configured range.";
        }
    }
    public IReadOnlyList<string> DetectorCategories => DetectorLibrary.Categories;
    public IReadOnlyList<string> AvailableCrystalShapes { get; } = new[] { "cylindrical", "rectangular" };
    public int SetupShapeIndex
    {
        get => IsRectangular ? 1 : 0;
        set
        {
            if (!CanEditParameters || IsApplyingBulkUpdate || value is < 0 or > 1 || value == SetupShapeIndex) return;
            if (value == 1) Topology = "solid_cylinder";
            CrystalShape = AvailableCrystalShapes[value];
        }
    }
    public int SetupTopologyIndex
    {
        get => Topology switch { "solid_cylinder" => 0, "well_type" => 1, "coaxial" => 2, _ => -1 };
        set
        {
            if (CanEditParameters && !IsApplyingBulkUpdate && !IsRectangular && value >= 0 && value < AvailableTopologies.Count)
                Topology = AvailableTopologies[value];
        }
    }
    public string DetectorCategory
    {
        get => _detectorCategory;
        set
        {
            if (!CanEditParameters || !SetField(ref _detectorCategory, value)) return;
            if (!_isApplyingPreset && Presets.ElementAtOrDefault(SelectedPresetIndex)?.Family != value)
            {
                int first = Presets.FindIndex(p => p.Family == value);
                if (first >= 0) ApplyPreset(first);
            }
            NotifyDetectorBrowser();
        }
    }
    public IReadOnlyList<DetectorPreset> CategoryDetectorPresets => Presets.Where(p => p.Family == DetectorCategory).ToArray();
    public IReadOnlyList<DetectorPresetChoice> DetectorPresetChoices => _detectorPresetChoices ??= BuildDetectorPresetChoices();
    public DetectorPresetChoice? SelectedDetectorPresetChoice
    {
        get => DetectorPresetChoices.FirstOrDefault(c => _detectorEdited ? c.IsCurrentCustom : c.Preset == BrowserDetectorPreset);
        set
        {
            if (_updatingDetectorBrowser || !CanEditParameters || value?.Preset == null || value.IsCurrentCustom) return;
            BrowserDetectorPreset = value.Preset;
        }
    }
    public string DetectorPresetAvailabilityMessage => DetectorPresetChoices.Count == 0 ? "No presets are available for this detector family. Choose another family." : "";
    public string ResolutionReferenceRangeText => $"Resolution model reference range: {ResolutionMinKeV:G6}–{ResolutionMaxKeV:G6} keV";
    public bool ShowDetectorDeadLayers => ShowInactiveDeadLayers || IsCoaxial;

    private IReadOnlyList<DetectorPresetChoice> BuildDetectorPresetChoices()
    {
        var choices = CategoryDetectorPresets.Select(p => new DetectorPresetChoice(p.Name, p.BadgeText, p)).ToList();
        if (_detectorEdited && DetectorCategories.Contains(DetectorCategory))
            choices.Insert(0, new("Custom detector", "Custom", null, true));
        return choices;
    }

    private void NotifyDetectorBrowser()
    {
        if (_updatingDetectorBrowser) return;
        _updatingDetectorBrowser = true;
        try
        {
            _detectorPresetChoices = null;
            foreach (string name in new[] { nameof(CategoryDetectorPresets), nameof(DetectorPresetChoices), nameof(SelectedDetectorPresetChoice), nameof(DetectorPresetAvailabilityMessage), nameof(ResolutionReferenceRangeText), nameof(ShowDetectorDeadLayers) })
                OnPropertyChanged(name);
        }
        finally { _updatingDetectorBrowser = false; }
    }
    public DetectorPreset? BrowserDetectorPreset { get => Presets.ElementAtOrDefault(SelectedPresetIndex); set { if(value != null) { int i=Presets.IndexOf(value); if(i==SelectedPresetIndex) ApplyPreset(i); else SelectedPresetIndex=i; } } }
    public string SelectedDetectorPresetId { get => _detectorEdited ? "custom" : Presets.ElementAtOrDefault(SelectedPresetIndex)?.Id ?? "custom"; set { int i=Presets.FindIndex(p=>p.Id==value); if(i>=0) { if(i==SelectedPresetIndex) ApplyPreset(i); else SelectedPresetIndex=i; } else throw new ArgumentException("Unknown detector preset ID: " + value); } }
    public string CrystalShape { get => _crystalShape; set { if(SetField(ref _crystalShape,value)) { OnPropertyChanged(nameof(IsRectangular)); OnPropertyChanged(nameof(ShowScintillatorOpticalControls)); OnPropertyChanged(nameof(ShowInactiveDeadLayers)); DetectorGeometryEdited(); } } }
    public bool IsRectangular => CrystalShape == "rectangular";
    public double CrystalAxialLengthMm => IsRectangular ? ThicknessMm : DetectorLengthMm;
    public double CrystalBoundingRadiusMm => IsRectangular ? Math.Sqrt(WidthMm*WidthMm+HeightMm*HeightMm)/2 : DetectorRadiusMm;
    public bool UsesIndependentGeometry => _independentGeometry || IsRectangular || FrontDeadLayerMm>0 || SideDeadLayerMm>0 || RearDeadLayerMm>0;
    public bool UsesExpandedCoaxial => _expandedCoaxial && IsCoaxial;
    public double IndependentActiveVolumeMm3
    {
        get
        {
            double length=(IsRectangular?ThicknessMm:DetectorLengthMm)-FrontDeadLayerMm-RearDeadLayerMm;
            if(IsRectangular) return (WidthMm-2*SideDeadLayerMm)*(HeightMm-2*SideDeadLayerMm)*length;
            double v=Math.PI*Math.Pow(DetectorRadiusMm-SideDeadLayerMm,2)*length;
            if(IsWellType) v-=Math.PI*Math.Pow(WellRadiusMm+WellLinerThicknessMm+FrontDeadLayerMm,2)*(WellDepthMm+WellLinerThicknessMm);
            return v;
        }
    }
    public double WidthMm { get => _widthMm; set { if(SetField(ref _widthMm,value)) DetectorGeometryEdited(); } }
    public double HeightMm { get => _heightMm; set { if(SetField(ref _heightMm,value)) DetectorGeometryEdited(); } }
    public double ThicknessMm { get => _thicknessMm; set { if(SetField(ref _thicknessMm,value)) DetectorGeometryEdited(); } }
    public double FrontDeadLayerMm { get => _frontDeadLayerMm; set { if(SetField(ref _frontDeadLayerMm,value)) DetectorGeometryEdited(); } }
    public double SideDeadLayerMm { get => _sideDeadLayerMm; set { if(SetField(ref _sideDeadLayerMm,value)) DetectorGeometryEdited(); } }
    public double RearDeadLayerMm { get => _rearDeadLayerMm; set { if(SetField(ref _rearDeadLayerMm,value)) DetectorGeometryEdited(); } }
    internal string CrystalDimensionsLabel
    {
        get
        {
            if (IsRectangular) return $"Rectangular · {WidthMm:G6} × {HeightMm:G6} × {ThicknessMm:G6} mm (W × H × T)";
            if (UsesExpandedCoaxial)
                return $"Coaxial · Ø{2 * (DetectorRadiusMm + CoaxialOuterDeadLayerMm):G6} × {DetectorLengthMm + CoaxialOuterDeadLayerMm:G6} mm (outer Ge)";
            string shape = IsWellType ? "Well cylinder" : IsCoaxial ? "Coaxial cylinder" : "Solid cylinder";
            return $"{shape} · Ø{2 * DetectorRadiusMm:G6} × {DetectorLengthMm:G6} mm";
        }
    }

    internal string DetectorDisplayName
    {
        get
        {
            if (!_detectorEdited) return DetectorSummaryBadge;
            string label = SelectedDetectorMaterialItem is { } item && item.Id == DetectorMaterial
                ? item.Name : CurrentDetectorMaterialInfo?.Label ?? "unknown material";
            return $"Custom ({label})";
        }
    }
    internal double EntranceWindowThicknessMm => WindowThicknessMm < 0 ? CasingThicknessMm : WindowThicknessMm;
    internal string EntranceWindowLabel => SelectedWindowMaterialItem is { } item && item.Id == WindowMaterial ? item.Name : "Unknown material";

    public string DetectorTechnicalSummary => BuildDetectorSummary(forDisplay: true);

    // The report and configuration retain the original identifiers and assumptions.
    private string BuildDetectorSummary(bool forDisplay)
    {
        var p = Presets.ElementAtOrDefault(SelectedPresetIndex);
        if (p == null) return "Custom detector";
        if (!_detectorEdited && !forDisplay) return p.TechnicalSummary.Replace(" Range:", " Resolution model reference:");
        var current = DetectorLibrary.Clone(p);
        if (_detectorEdited)
        {
            current.Material=DetectorMaterial; current.DensityGcm3=DetectorDensityGcm3; current.Shape=CrystalShape; current.Topology=Topology;
            current.RadiusMm=DetectorRadiusMm; current.LengthMm=DetectorLengthMm; current.WidthMm=WidthMm; current.HeightMm=HeightMm; current.ThicknessMm=ThicknessMm;
            current.CoeffA=CoeffA; current.CoeffB=CoeffB; current.CoeffC=CoeffC; current.Provenance="custom (edited preset)";
            current.ResolutionMinKeV=ResolutionMinKeV; current.ResolutionMaxKeV=ResolutionMaxKeV;
            current.FrontDeadLayerMm=FrontDeadLayerMm; current.SideDeadLayerMm=SideDeadLayerMm; current.RearDeadLayerMm=RearDeadLayerMm;
            current.ReflectorThicknessMm=ReflectorThicknessMm; current.CasingThicknessMm=CasingThicknessMm; current.WindowThicknessMm=WindowThicknessMm; current.WindowMaterial=WindowMaterial;
            current.Scintillator=new() {OpticalWindowThicknessMm=OpticalWindowThicknessMm,OpticalWindowMaterial=OpticalWindowMaterial,EnablePmtBackscatter=EnablePmtBackscatter,PmtLengthMm=PmtLengthMm,PmtDensityGcm3=PmtDensityGcm3};
            current.Coaxial.OuterDeadLayerMm=CoaxialOuterDeadLayerMm; current.Coaxial.InnerDeadLayerMm=CoaxialInnerDeadLayerMm;
            current.Coaxial.CopperCupThicknessMm=CoaxialCopperCupThicknessMm;
            current.Coaxial.CopperCupLengthMm=CoaxialCopperCupLengthMm;
            current.Coaxial.CopperCupBottomMm=CoaxialCopperCupBottomMm;
            current.Assumptions=$"Edited from {p.Id}; inspect the current dimensions and passive layers. Original preset assumptions may no longer apply.";
            current.ResolutionProvenance="User-edited configuration; original preset reference is not a calibration of these edits.";
        }
        if (forDisplay)
        {
            current.WindowThicknessMm = EntranceWindowThicknessMm;
            current.WindowMaterial = EntranceWindowLabel;
            if (SelectedOpticalWindowMaterialItem is { } rear && rear.Id == current.Scintillator.OpticalWindowMaterial)
                current.Scintillator.OpticalWindowMaterial = rear.Name;
        }
        return current.BuildTechnicalSummary(CurrentDetectorMaterialInfo?.Label, forDisplay ? CrystalDimensionsLabel : null)
            .Replace(" Range:", " Resolution model reference:");
    }
    private void DetectorGeometryEdited() { InvalidateDetectorSpectrum(); GeometryChanged?.Invoke(); }
    private void MarkDetectorEdited(string? name)
    {
        if (name == nameof(CrystalShape)) OnPropertyChanged(nameof(SetupShapeIndex));
        if (name == nameof(Topology)) OnPropertyChanged(nameof(SetupTopologyIndex));
        if (_isApplyingPreset || _isApplyingTransaction) return;
        if (name is "Topology" or "DetectorMaterial" or "CrystalShape")
        {
            OnPropertyChanged(nameof(ShowScintillatorOpticalControls));
            OnPropertyChanged(nameof(ShowInactiveDeadLayers));
            SanitizeContextSensitiveDetectorFields();
        }
        if (name is "DetectorMaterial" or "DetectorDensityGcm3" or "DetectorRadiusMm" or "DetectorLengthMm" or "Topology" or "CrystalShape" or "WidthMm" or "HeightMm" or "ThicknessMm" or "CoeffA" or "CoeffB" or "CoeffC" or "ResolutionMinKeV" or "ResolutionMaxKeV" or "ReflectorThicknessMm" or "CasingThicknessMm" or "WindowThicknessMm" or "WindowMaterial" or "LightGuideThicknessMm" or "FrontDeadLayerMm" or "SideDeadLayerMm" or "RearDeadLayerMm" || name?.StartsWith("Coaxial") == true || name?.StartsWith("Well") == true || name is "EnablePmtBackscatter" or "OpticalWindowThicknessMm" or "OpticalWindowMaterial" or "PmtLengthMm" or "PmtDensityGcm3")
        {
            bool newlyCustom = !_detectorEdited;
            _detectorEdited=true;
            if (newlyCustom) NotifyDetectorBrowser();
            OnPropertyChanged(nameof(ShowDetectorDeadLayers));
            OnPropertyChanged(nameof(DetectorTechnicalSummary)); OnPropertyChanged(nameof(SelectedDetectorPresetId)); OnPropertyChanged(nameof(DetectorSummaryBadge));
        }
    }

    private void SanitizeContextSensitiveDetectorFields()
    {
        if (!ShowInactiveDeadLayers)
        {
            _frontDeadLayerMm = 0;
            _sideDeadLayerMm = 0;
            _rearDeadLayerMm = 0;
            _independentGeometry = false;
            OnPropertyChanged(nameof(FrontDeadLayerMm));
            OnPropertyChanged(nameof(SideDeadLayerMm));
            OnPropertyChanged(nameof(RearDeadLayerMm));
            OnPropertyChanged(nameof(UsesIndependentGeometry));
        }
        if (!ShowScintillatorOpticalControls)
        {
            _reflectorThicknessMm = 0;
            _opticalWindowThicknessMm = 0;
            _lightGuideThicknessMm = 0;
            _enablePmtBackscatter = false;
            OnPropertyChanged(nameof(ReflectorThicknessMm));
            OnPropertyChanged(nameof(OpticalWindowThicknessMm));
            OnPropertyChanged(nameof(LightGuideThicknessMm));
            OnPropertyChanged(nameof(EnablePmtBackscatter));
        }
    }

    private void ApplyLibraryFields(DetectorPreset p)
    {
        _resolutionMinKeV=p.ResolutionMinKeV; _resolutionMaxKeV=p.ResolutionMaxKeV;
        OnPropertyChanged(nameof(ResolutionMinKeV)); OnPropertyChanged(nameof(ResolutionMaxKeV));
        CrystalShape=p.Shape; WidthMm=p.WidthMm; HeightMm=p.HeightMm; ThicknessMm=p.ThicknessMm;
        _independentGeometry=p.UseIndependentGeometry;
        _useMaterialDensityOverride=p.UseMaterialDensityOverride || p.UseIndependentGeometry;
        _expandedCoaxial=p.UseExpandedCoaxial;
        FrontDeadLayerMm=p.FrontDeadLayerMm; SideDeadLayerMm=p.SideDeadLayerMm; RearDeadLayerMm=p.RearDeadLayerMm;
        CoaxialCopperCupThicknessMm=p.Coaxial.CopperCupThicknessMm;
        CoaxialCopperCupLengthMm=p.Coaxial.CopperCupLengthMm;
        CoaxialCopperCupBottomMm=p.Coaxial.CopperCupBottomMm;
        // Restore historical inactive values too: they are present in legacy IPC even when unused.
        if(p.Topology != "well_type") { WellRadiusMm=8.5; WellDepthMm=39; WellLinerThicknessMm=0.5; WellLinerMaterial="G4_Al"; }
        if(p.Topology != "coaxial") { CoaxialCoreRadiusMm=5; CoaxialCoreDepthMm=50; CoaxialOuterDeadLayerMm=0.7; CoaxialInnerDeadLayerMm=0.3; CoaxialBulletRadiusMm=8; CoaxialBoreTipRadiusMm=5; CoaxialContactPinRadiusMm=1.2; CoaxialContactPinLengthMm=20; }
        _detectorEdited=p.IsCustom;
        DetectorCategory=p.Family;
        OnPropertyChanged(nameof(BrowserDetectorPreset)); OnPropertyChanged(nameof(DetectorTechnicalSummary)); OnPropertyChanged(nameof(SelectedDetectorPresetId));
    }

    public string SaveDetectorConfiguration()
    {
        var config = CreateSimulationConfig();
        foreach (var material in config.CustomMaterials)
        {
            if (material.CanNormalize && !material.IsNormalized) material.AutoNormalize();
            var errors = material.ValidationErrors().ToArray();
            if (errors.Length > 0) throw new ArgumentException(material.Name + ": " + string.Join("; ", errors));
        }
        return DetectorConfigurationPersistence.Save(config);
    }
    public void LoadDetectorConfiguration(string json)
    {
        if (!CanEditParameters) return;
        var c=DetectorConfigurationPersistence.Load(json);
        int index=Presets.FindIndex(p=>p.Id==c.DetectorPresetId);
        // Old full configurations had no preset ID. Keep the full values; never reinterpret by name.
        if(index<0) index=0;
        ApplyPreset(index);
        var builtin=CreateSimulationConfig();
        _isApplyingPreset=true;
        try
        {
            Topology=c.Topology; DetectorMaterial=c.DetectorMaterial; DetectorDensityGcm3=c.DetectorDensityGcm3;
            CrystalShape=c.CrystalShape; WidthMm=c.WidthMm; HeightMm=c.HeightMm; ThicknessMm=c.ThicknessMm;
            DetectorRadiusMm=c.DetectorRadiusMm; DetectorLengthMm=c.DetectorLengthMm;
            _independentGeometry=c.UseIndependentGeometry;
            _useMaterialDensityOverride=c.UseMaterialDensityOverride;
            _expandedCoaxial=c.UseExpandedCoaxial;
            _resolutionMinKeV=c.ResolutionMinKeV; _resolutionMaxKeV=c.ResolutionMaxKeV;
            FrontDeadLayerMm=c.FrontDeadLayerMm; SideDeadLayerMm=c.SideDeadLayerMm; RearDeadLayerMm=c.RearDeadLayerMm;
            ReflectorThicknessMm=c.ReflectorThicknessMm; CasingThicknessMm=c.CasingThicknessMm; WindowThicknessMm=c.WindowThicknessMm; WindowMaterial=c.WindowMaterial; LightGuideThicknessMm=c.LightGuideThicknessMm;
            WellRadiusMm=c.Well.RadiusMm; WellDepthMm=c.Well.DepthMm; WellLinerThicknessMm=c.Well.LinerThicknessMm; WellLinerMaterial=c.Well.LinerMaterial;
            CoaxialCoreRadiusMm=c.Coaxial.CoreRadiusMm; CoaxialCoreDepthMm=c.Coaxial.CoreDepthMm; CoaxialOuterDeadLayerMm=c.Coaxial.OuterDeadLayerMm; CoaxialInnerDeadLayerMm=c.Coaxial.InnerDeadLayerMm; CoaxialBulletRadiusMm=c.Coaxial.BulletRadiusMm; CoaxialBoreTipRadiusMm=c.Coaxial.BoreTipRadiusMm; CoaxialContactPinRadiusMm=c.Coaxial.ContactPinRadiusMm; CoaxialContactPinLengthMm=c.Coaxial.ContactPinLengthMm;
            CoaxialCopperCupThicknessMm=c.Coaxial.CopperCupThicknessMm;
            CoaxialCopperCupLengthMm=c.Coaxial.CopperCupLengthMm;
            CoaxialCopperCupBottomMm=c.Coaxial.CopperCupBottomMm;
            OpticalWindowThicknessMm=c.Scintillator.OpticalWindowThicknessMm; OpticalWindowMaterial=c.Scintillator.OpticalWindowMaterial; EnablePmtBackscatter=c.Scintillator.EnablePmtBackscatter; PmtLengthMm=c.Scintillator.PmtLengthMm; PmtDensityGcm3=c.Scintillator.PmtDensityGcm3;
            DetectorXMm=c.DetectorXMm; DetectorYMm=c.DetectorYMm; DetectorZMm=c.DetectorZMm; DetectorTiltThetaDeg=c.DetectorTiltThetaDeg; DetectorAzimuthPhiDeg=c.DetectorAzimuthPhiDeg;
            SourceInWell=c.SourceInWell;
            _coeffA=c.ResolutionCoeffA; _coeffB=c.ResolutionCoeffB; _coeffC=c.ResolutionCoeffC;
            OnPropertyChanged(nameof(CoeffA)); OnPropertyChanged(nameof(CoeffB)); OnPropertyChanged(nameof(CoeffC)); OnResolutionCoefficientsChanged();
            _detectorEdited=c.DetectorPresetId=="custom" || string.IsNullOrEmpty(c.DetectorPresetId);
            if(!_detectorEdited)
            {
                var expected=Geant4SimulationService.DetectorPayload(builtin);
                var loaded=Geant4SimulationService.DetectorPayload(c);
                foreach(string key in new[]{"x_mm","y_mm","z_mm","theta_deg","phi_deg"}) {expected.Remove(key);loaded.Remove(key);}
                _detectorEdited=!System.Text.Json.Nodes.JsonNode.DeepEquals(expected,loaded) || c.ResolutionCoeffA!=builtin.ResolutionCoeffA || c.ResolutionCoeffB!=builtin.ResolutionCoeffB || c.ResolutionCoeffC!=builtin.ResolutionCoeffC || c.ResolutionMinKeV!=builtin.ResolutionMinKeV || c.ResolutionMaxKeV!=builtin.ResolutionMaxKeV;
            }
        }
        finally { _isApplyingPreset=false; }
        OnPropertyChanged(nameof(SelectedPresetIndex)); OnPropertyChanged(nameof(BrowserDetectorPreset)); OnPropertyChanged(nameof(DetectorTechnicalSummary)); OnPropertyChanged(nameof(SelectedDetectorPresetId));
        NotifyDetectorBrowser();
        GeometryChanged?.Invoke(); InvalidateDetectorSpectrum();
    }
}
