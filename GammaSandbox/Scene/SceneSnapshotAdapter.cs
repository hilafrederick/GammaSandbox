using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace GammaSandbox.Scene;

/// <summary>
/// Pure read-only normalization and immutable snapshot construction shared by the new 3D and 2D views.
/// Never writes to MainViewModel, SimulationConfig, custom materials, custom objects or saved experiments,
/// and never retains mutable view-model references across render threads.
/// </summary>
public static class SceneSnapshotAdapter
{
    public static GeometryRequest CreateGeometryRequest(
        MainViewModel vm,
        SceneScopeId scope,
        SceneRevisionId revision)
    {
        ArgumentNullException.ThrowIfNull(vm);
        // Read-only extraction via CreateSimulationConfig() + read-only label derivation;
        // CreateSimulationConfig() clones all collections and never mutates vm.
        var config = vm.CreateSimulationConfig();
        string sourceLabel = DetectorSchematicControl.SourceLabel(vm);
        return CreateGeometryRequest(config, scope, revision, sourceLabel);
    }

    public static GeometryRequest CreateGeometryRequest(
        SimulationConfig config,
        SceneScopeId scope,
        SceneRevisionId revision,
        string? sourceDisplayLabel = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var issues = ImmutableArray.CreateBuilder<string>();

        var detector = NormalizeDetector(config, issues);
        var resolvedDet = ResolveDetectorDimensions(detector);
        var source = NormalizeSource(config, detector, resolvedDet, issues);
        var environment = NormalizeEnvironment(config, issues, out var inspectorObjects);
        var customMaterials = NormalizeCustomMaterials(config.CustomMaterials, issues);

        var canonicalInput = new CanonicalGeometryInput(detector, source, environment, customMaterials);

        bool hasIssues = issues.Count > 0;
        GeometryRequestDigest digest = GeometryRequestDigest.Invalid;
        ResolvedSceneDimensions? resolvedScene = null;
        ImmutableArray<SemanticPartDescriptor> semanticParts = ImmutableArray<SemanticPartDescriptor>.Empty;
        SourceEmissionMarker? sourceMarker = null;

        if (!hasIssues)
        {
            try
            {
                digest = canonicalInput.ComputeDigest();
                var resolvedSrc = ResolveSourceDimensions(detector, resolvedDet, source);
                var resolvedEnv = ResolveEnvironmentDimensions(detector, resolvedDet, source, resolvedSrc, environment);
                resolvedScene = new ResolvedSceneDimensions(resolvedDet, resolvedSrc, resolvedEnv);

                string label = string.IsNullOrWhiteSpace(sourceDisplayLabel)
                    ? ResolveSourceLabelFromConfig(config)
                    : sourceDisplayLabel.Trim();
                (semanticParts, sourceMarker) = SemanticPartIndexBuilder.Build(
                    canonicalInput, resolvedScene, inspectorObjects, label);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                issues.Add(ex.Message);
                digest = GeometryRequestDigest.Invalid;
            }
        }

        return new GeometryRequest(
            SchemaVersion: SceneContractVersions.SceneContractVersion,
            Scope: scope,
            Revision: revision,
            Convention: SceneCoordinateConvention.Canonical,
            Validity: digest.IsValid && issues.Count == 0 ? GeometryRequestValidity.Valid : GeometryRequestValidity.Invalid,
            Digest: digest,
            Input: canonicalInput,
            ResolvedDimensions: resolvedScene,
            SemanticParts: semanticParts,
            SourceMarker: sourceMarker,
            InspectorCustomObjects: inspectorObjects,
            ValidationIssues: issues.ToImmutable());
    }

    public static ViewportAppearanceState CreateAppearanceSnapshot(MainViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        return CreateAppearanceSnapshot(
            vm.ColorSettings,
            DetectorSchematicControl.SourceLabel(vm),
            vm.EnvironmentCustomObjects);
    }

    public static ViewportAppearanceState CreateAppearanceSnapshot(
        EventDisplayColorSettings colors,
        string sourceDisplayLabel,
        IEnumerable<EnvironmentCustomObject?>? customObjects = null)
    {
        ArgumentNullException.ThrowIfNull(colors);

        var colorMap = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
        var nameMap = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);

        if (customObjects is not null)
        {
            foreach (var obj in customObjects)
            {
                if (obj is null || string.IsNullOrWhiteSpace(obj.Id)) continue;
                string id = obj.Id.Trim();
                colorMap[id] = CustomObjectGeometry.ResolveBaseColorHex(obj.ColorHex, obj.MaterialId);
                nameMap[id] = string.IsNullOrWhiteSpace(obj.Name) ? id : obj.Name.Trim();
            }
        }

        return new ViewportAppearanceState(
            ThemePreset: colors.Preset,
            IsMonochrome: colors.IsMonochrome,
            UsesNeutralGeometry: colors.UsesNeutralGeometry,
            CrystalFillOpacity: colors.CrystalFillOpacity,
            CrystalOutlineThickness: CanonicalByteWriter.NormalizeSignedZero(colors.CrystalOutlineThickness),
            BackgroundColorHex: colors.BackgroundColorHex ?? EventDisplayColorSettings.DefaultBackgroundHex,
            GridFloorColorHex: colors.GridFloorColorHex ?? EventDisplayColorSettings.DefaultGridHex,
            CrystalColorHex: colors.CrystalColorHex ?? EventDisplayColorSettings.DefaultCrystalHex,
            HousingColorHex: colors.HousingColorHex ?? string.Empty,
            CryostatColorHex: colors.CryostatColorHex ?? string.Empty,
            ShieldLeadColorHex: colors.ShieldLeadColorHex ?? string.Empty,
            ShieldCopperColorHex: colors.ShieldCopperColorHex ?? string.Empty,
            ShieldTinColorHex: colors.ShieldTinColorHex ?? string.Empty,
            SourceContainerColorHex: colors.SourceContainerColorHex ?? string.Empty,
            SourceActiveColorHex: colors.SourceActiveColorHex ?? string.Empty,
            WellCavityColorHex: colors.WellCavityColorHex ?? string.Empty,
            GammaTrackColorHex: colors.GammaTrackColorHex ?? string.Empty,
            ElectronTrackColorHex: colors.ElectronTrackColorHex ?? string.Empty,
            PositronTrackColorHex: colors.PositronTrackColorHex ?? string.Empty,
            AlphaTrackColorHex: colors.AlphaTrackColorHex ?? string.Empty,
            HitMarkerColorHex: colors.HitMarkerColorHex ?? string.Empty,
            SourcePointColorHex: colors.SourcePointColorHex ?? string.Empty,
            GammaTrackThickness: CanonicalByteWriter.NormalizeSignedZero(colors.GammaTrackThickness),
            ElectronTrackThickness: CanonicalByteWriter.NormalizeSignedZero(colors.ElectronTrackThickness),
            PositronTrackThickness: CanonicalByteWriter.NormalizeSignedZero(colors.PositronTrackThickness),
            AlphaTrackThickness: CanonicalByteWriter.NormalizeSignedZero(colors.AlphaTrackThickness),
            SourceDisplayLabel: sourceDisplayLabel ?? string.Empty,
            CustomObjectColorHexById: colorMap.ToImmutable(),
            CustomObjectDisplayNameById: nameMap.ToImmutable());
    }

    public static ViewportLayerState CreateMain3DLayerSnapshot(
        MainViewModel vm,
        bool showCrystal = true,
        bool showHousing = true,
        bool showSource = true,
        bool showGridFloor = true,
        bool showShieldControl = true,
        bool showCustomObjects = true,
        bool isPureGeometryPreview = false)
    {
        ArgumentNullException.ThrowIfNull(vm);
        return new ViewportLayerState(
            ShowCrystal: showCrystal,
            ShowHousing: showHousing,
            ShowSource: showSource,
            ShowGridFloor: showGridFloor,
            ShowShieldEnclosure: showShieldControl && vm.ShowShieldEnclosure,
            ShowCustomEnvironmentObjects: showCustomObjects,
            ShowGammas: !isPureGeometryPreview && vm.ShowGammas,
            ShowElectrons: !isPureGeometryPreview && vm.ShowElectrons,
            ShowPositrons: !isPureGeometryPreview && vm.ShowPositrons,
            ShowAlphas: !isPureGeometryPreview && vm.ShowAlphas,
            ShowHits: !isPureGeometryPreview && vm.ShowHits,
            ShowSourcePoints: isPureGeometryPreview || vm.ShowSourcePoints,
            FilterInteractingOnly: !isPureGeometryPreview && vm.FilterInteractingOnly,
            IsPureGeometryPreview: isPureGeometryPreview,
            SchematicLayers: SchematicLayerFlags.All,
            ShowOverlays: !isPureGeometryPreview,
            CompareWithGeant4Mesh: false);
    }

    internal static ViewportSelectionState CreateSelectionSnapshot(
        string? selectedPartKey,
        ObjectPreview? objectPreview,
        EventSelectionKey? selectedEvent = null)
    {
        var hidden = objectPreview?.Hidden is { Count: > 0 }
            ? objectPreview.Hidden
            : ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase);

        return new ViewportSelectionState(
            SelectedPartKey: string.IsNullOrWhiteSpace(selectedPartKey) ? null : selectedPartKey.Trim(),
            SelectedCustomObjectId: string.IsNullOrWhiteSpace(objectPreview?.SelectedId) ? null : objectPreview.SelectedId.Trim(),
            SelectedEvent: selectedEvent,
            HiddenCustomObjectIds: hidden);
    }

    public static EventDataSnapshot CreateEventSnapshot(
        MainViewModel vm,
        long revision,
        EventBatchIdentity? batchIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(vm);
        return EventSnapshotBuilder.FromSingleBatch(revision, vm.RawTrajectories, batchIdentity);
    }

    private static DetectorGeometryInput NormalizeDetector(
        SimulationConfig config,
        ImmutableArray<string>.Builder issues)
    {
        string topology = NormalizeToken(config.Topology, "solid_cylinder");
        string shape = NormalizeToken(config.CrystalShape, "cylindrical");
        bool isRect = shape == "rectangular";
        bool isCoax = topology == "coaxial";
        bool isWell = topology == "well_type";
        bool usesIndependent = config.UseIndependentGeometry || isRect ||
                               config.FrontDeadLayerMm > 0.0 || config.SideDeadLayerMm > 0.0 || config.RearDeadLayerMm > 0.0;
        bool usesExpandedCoax = config.UseExpandedCoaxial && isCoax;

        CheckFinite(config.DetectorDensityGcm3, "DetectorDensityGcm3", issues);
        CheckFinite(config.DetectorRadiusMm, "DetectorRadiusMm", issues);
        CheckFinite(config.DetectorLengthMm, "DetectorLengthMm", issues);
        CheckFinite(config.WidthMm, "WidthMm", issues);
        CheckFinite(config.HeightMm, "HeightMm", issues);
        CheckFinite(config.ThicknessMm, "ThicknessMm", issues);
        CheckFinite(config.FrontDeadLayerMm, "FrontDeadLayerMm", issues);
        CheckFinite(config.SideDeadLayerMm, "SideDeadLayerMm", issues);
        CheckFinite(config.RearDeadLayerMm, "RearDeadLayerMm", issues);
        CheckFinite(config.ReflectorThicknessMm, "ReflectorThicknessMm", issues);
        CheckFinite(config.CasingThicknessMm, "CasingThicknessMm", issues);
        CheckFinite(config.WindowThicknessMm, "WindowThicknessMm", issues);
        CheckFinite(config.LightGuideThicknessMm, "LightGuideThicknessMm", issues);
        CheckFinite(config.DetectorXMm, "DetectorXMm", issues);
        CheckFinite(config.DetectorYMm, "DetectorYMm", issues);
        CheckFinite(config.DetectorZMm, "DetectorZMm", issues);
        CheckFinite(config.DetectorTiltThetaDeg, "DetectorTiltThetaDeg", issues);
        CheckFinite(config.DetectorAzimuthPhiDeg, "DetectorAzimuthPhiDeg", issues);

        // Validate -1 entrance-window sentinel against native DetectorConfig::Validate() rule:
        // only -1 or finite >= 0 is permitted.
        bool isWindowSentinel = Math.Abs(config.WindowThicknessMm + 1.0) <= 1e-12;
        if (!isWindowSentinel && (!double.IsFinite(config.WindowThicknessMm) || config.WindowThicknessMm < 0.0))
        {
            issues.Add($"Invalid entrance window thickness {config.WindowThicknessMm:G}: must be >= 0 or -1 (inherit casing thickness).");
        }

        double casing = double.IsFinite(config.CasingThicknessMm) ? Math.Max(0.0, config.CasingThicknessMm) : 0.0;
        double reflector = double.IsFinite(config.ReflectorThicknessMm) ? Math.Max(0.0, config.ReflectorThicknessMm) : 0.0;
        double lightGuide = double.IsFinite(config.LightGuideThicknessMm) ? Math.Max(0.0, config.LightGuideThicknessMm) : 0.0;

        var (usedSentinel, _, effectiveWindow) = EffectiveDimensionGuard.ResolveEntranceWindowOnce(
            double.IsFinite(config.WindowThicknessMm) ? config.WindowThicknessMm : 0.0,
            casing,
            isCoax);

        double radiusMm = isRect
            ? Math.Sqrt(Math.Max(0.0, config.WidthMm) * Math.Max(0.0, config.WidthMm) +
                        Math.Max(0.0, config.HeightMm) * Math.Max(0.0, config.HeightMm)) * 0.5
            : config.DetectorRadiusMm;
        double lengthMm = isRect ? config.ThicknessMm : config.DetectorLengthMm;

        WellGeometryInput? wellInput = null;
        if (isWell)
        {
            var well = config.Well ?? new WellConfig();
            CheckFinite(well.RadiusMm, "Well.RadiusMm", issues);
            CheckFinite(well.DepthMm, "Well.DepthMm", issues);
            CheckFinite(well.LinerThicknessMm, "Well.LinerThicknessMm", issues);
            wellInput = new WellGeometryInput(
                RadiusMm: CanonicalByteWriter.NormalizeSignedZero(well.RadiusMm),
                DepthMm: CanonicalByteWriter.NormalizeSignedZero(well.DepthMm),
                LinerThicknessMm: CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, well.LinerThicknessMm)),
                LinerMaterialKey: (well.LinerMaterial ?? "G4_Al").Trim());
        }

        CoaxialGeometryInput? coaxInput = null;
        if (isCoax)
        {
            var c = config.Coaxial ?? new CoaxialConfig();
            CheckFinite(c.CoreRadiusMm, "Coaxial.CoreRadiusMm", issues);
            CheckFinite(c.CoreDepthMm, "Coaxial.CoreDepthMm", issues);
            CheckFinite(c.OuterDeadLayerMm, "Coaxial.OuterDeadLayerMm", issues);
            CheckFinite(c.InnerDeadLayerMm, "Coaxial.InnerDeadLayerMm", issues);
            CheckFinite(c.BulletRadiusMm, "Coaxial.BulletRadiusMm", issues);
            CheckFinite(c.BoreTipRadiusMm, "Coaxial.BoreTipRadiusMm", issues);
            CheckFinite(c.ContactPinRadiusMm, "Coaxial.ContactPinRadiusMm", issues);
            CheckFinite(c.ContactPinLengthMm, "Coaxial.ContactPinLengthMm", issues);
            CheckFinite(c.CopperCupThicknessMm, "Coaxial.CopperCupThicknessMm", issues);
            CheckFinite(c.CopperCupLengthMm, "Coaxial.CopperCupLengthMm", issues);
            CheckFinite(c.CopperCupBottomMm, "Coaxial.CopperCupBottomMm", issues);

            double effCupT = c.CopperCupThicknessMm > 0.001 ? c.CopperCupThicknessMm : 0.8;
            double effCupLen = c.CopperCupLengthMm > 0.001 ? c.CopperCupLengthMm : Math.Max(lengthMm + 35.0, 105.0);
            double effCupBot = c.CopperCupBottomMm > 0.001 ? c.CopperCupBottomMm : 3.0;

            coaxInput = new CoaxialGeometryInput(
                CoreRadiusMm: CanonicalByteWriter.NormalizeSignedZero(c.CoreRadiusMm),
                CoreDepthMm: CanonicalByteWriter.NormalizeSignedZero(c.CoreDepthMm),
                OuterDeadLayerMm: CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, c.OuterDeadLayerMm)),
                InnerDeadLayerMm: CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, c.InnerDeadLayerMm)),
                BulletRadiusMm: CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, c.BulletRadiusMm)),
                BoreTipRadiusMm: CanonicalByteWriter.NormalizeSignedZero(c.BoreTipRadiusMm),
                ContactPinRadiusMm: CanonicalByteWriter.NormalizeSignedZero(c.ContactPinRadiusMm),
                ContactPinLengthMm: CanonicalByteWriter.NormalizeSignedZero(c.ContactPinLengthMm),
                CopperCupThicknessMm: CanonicalByteWriter.NormalizeSignedZero(effCupT),
                CopperCupLengthMm: CanonicalByteWriter.NormalizeSignedZero(effCupLen),
                CopperCupBottomMm: CanonicalByteWriter.NormalizeSignedZero(effCupBot));
        }

        ScintillatorGeometryInput? scintInput = null;
        if (!isCoax && !usesIndependent)
        {
            var s = config.Scintillator ?? new ScintillatorConfig();
            CheckFinite(s.OpticalWindowThicknessMm, "Scintillator.OpticalWindowThicknessMm", issues);
            CheckFinite(s.PmtLengthMm, "Scintillator.PmtLengthMm", issues);
            CheckFinite(s.PmtDensityGcm3, "Scintillator.PmtDensityGcm3", issues);

            double optT = double.IsFinite(s.OpticalWindowThicknessMm) ? Math.Max(0.0, s.OpticalWindowThicknessMm) : 0.0;
            bool pmtEnabled = s.EnablePmtBackscatter;
            double pmtLen = pmtEnabled
                ? (double.IsFinite(s.PmtLengthMm) && s.PmtLengthMm > 0.001 ? s.PmtLengthMm : 20.0)
                : 0.0;
            double pmtDens = pmtEnabled
                ? (double.IsFinite(s.PmtDensityGcm3) && s.PmtDensityGcm3 > 0.05 ? s.PmtDensityGcm3 : 0.6)
                : 0.0;

            scintInput = new ScintillatorGeometryInput(
                OpticalWindowThicknessMm: CanonicalByteWriter.NormalizeSignedZero(optT),
                OpticalWindowMaterialKey: optT > 0.001 ? (s.OpticalWindowMaterial ?? "G4_Pyrex_Glass").Trim() : string.Empty,
                EnablePmtBackscatter: pmtEnabled,
                PmtLengthMm: CanonicalByteWriter.NormalizeSignedZero(pmtLen),
                PmtDensityGcm3: CanonicalByteWriter.NormalizeSignedZero(pmtDens));
        }

        return new DetectorGeometryInput(
            Topology: topology,
            CrystalShape: shape,
            UseIndependentGeometry: usesIndependent,
            UseMaterialDensityOverride: config.UseMaterialDensityOverride,
            UseExpandedCoaxial: usesExpandedCoax,
            MaterialKey: (config.DetectorMaterial ?? "G4_SODIUM_IODIDE").Trim(),
            DensityGcm3: CanonicalByteWriter.NormalizeSignedZero(config.DetectorDensityGcm3),
            RadiusMm: CanonicalByteWriter.NormalizeSignedZero(radiusMm),
            LengthMm: CanonicalByteWriter.NormalizeSignedZero(lengthMm),
            WidthMm: isRect ? CanonicalByteWriter.NormalizeSignedZero(config.WidthMm) : 0.0,
            HeightMm: isRect ? CanonicalByteWriter.NormalizeSignedZero(config.HeightMm) : 0.0,
            ThicknessMm: isRect ? CanonicalByteWriter.NormalizeSignedZero(config.ThicknessMm) : 0.0,
            FrontDeadLayerMm: usesIndependent ? CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, config.FrontDeadLayerMm)) : 0.0,
            SideDeadLayerMm: usesIndependent ? CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, config.SideDeadLayerMm)) : 0.0,
            RearDeadLayerMm: usesIndependent ? CanonicalByteWriter.NormalizeSignedZero(Math.Max(0.0, config.RearDeadLayerMm)) : 0.0,
            ReflectorThicknessMm: usesIndependent || isCoax ? 0.0 : CanonicalByteWriter.NormalizeSignedZero(reflector),
            CasingThicknessMm: CanonicalByteWriter.NormalizeSignedZero(casing),
            RequestedWindowThicknessMm: CanonicalByteWriter.NormalizeSignedZero(config.WindowThicknessMm),
            UsedWindowSentinel: usedSentinel,
            EffectiveWindowThicknessMm: effectiveWindow.ValueMm,
            WindowMaterialKey: effectiveWindow.ValueMm > 0.0 ? (config.WindowMaterial ?? "G4_Al").Trim() : string.Empty,
            LightGuideThicknessMm: usesIndependent || isCoax ? 0.0 : CanonicalByteWriter.NormalizeSignedZero(lightGuide),
            WorldPositionMm: new Vec3D(config.DetectorXMm, config.DetectorYMm, config.DetectorZMm).NormalizeZero(),
            TiltThetaDeg: CanonicalByteWriter.NormalizeSignedZero(config.DetectorTiltThetaDeg),
            AzimuthPhiDeg: CanonicalByteWriter.NormalizeSignedZero(config.DetectorAzimuthPhiDeg),
            Well: wellInput,
            Coaxial: coaxInput,
            Scintillator: scintInput);
    }

    private static SourceGeometryInput NormalizeSource(
        SimulationConfig config,
        DetectorGeometryInput det,
        ResolvedDetectorDimensions detRes,
        ImmutableArray<string>.Builder issues)
    {
        string geom = NormalizeToken(config.SourceGeometry, "point_disk");
        bool inWell = config.SourceInWell && detRes.IsWellType;

        CheckFinite(config.StandoffDistanceMm, "StandoffDistanceMm", issues);
        CheckFinite(config.SourceDiskRadiusMm, "SourceDiskRadiusMm", issues);
        CheckFinite(config.SourceXMm, "SourceXMm", issues);
        CheckFinite(config.SourceYMm, "SourceYMm", issues);
        CheckFinite(config.SourceZMm, "SourceZMm", issues);
        CheckFinite(config.SourceTiltThetaDeg, "SourceTiltThetaDeg", issues);
        CheckFinite(config.SourceAzimuthPhiDeg, "SourceAzimuthPhiDeg", issues);

        double standoff = double.IsFinite(config.StandoffDistanceMm) ? Math.Max(0.0, config.StandoffDistanceMm) : 0.0;
        double diskRadius = config.SourceDiskRadiusMm > 0.0 ? config.SourceDiskRadiusMm : 2.5;
        if (inWell)
            diskRadius = Math.Max(0.5, Math.Min(diskRadius, Math.Max(1.0, detRes.EffectiveWellRadiusMm) - 0.5));

        VialGeometryInput? vialInput = null;
        MarinelliGeometryInput? marInput = null;
        EncapsulationGeometryInput? encInput = null;

        if (geom == "cylinder_vial")
        {
            var vial = config.Vial ?? new VialConfig();
            var mat = config.Matrix ?? new SourceMatrixConfig();
            CheckFinite(vial.OuterRadiusMm, "Vial.OuterRadiusMm", issues);
            CheckFinite(vial.HeightMm, "Vial.HeightMm", issues);
            CheckFinite(mat.FillHeightMm, "Matrix.FillHeightMm", issues);
            CheckFinite(mat.ContainerWallMm, "Matrix.ContainerWallMm", issues);
            CheckFinite(mat.DensityGcm3, "Matrix.DensityGcm3", issues);

            double wall = Math.Max(0.5, mat.ContainerWallMm);
            double rOut = Math.Max(wall + 1.0, vial.OuterRadiusMm);
            if (inWell && rOut >= detRes.EffectiveWellRadiusMm)
                rOut = Math.Max(wall + 0.5, Math.Max(1.0, detRes.EffectiveWellRadiusMm) - 0.2);
            double hVial = Math.Max(2.0 * wall + 2.0, vial.HeightMm);
            var effFill = EffectiveDimensionGuard.ResolveVialFillHeightOnce(mat.FillHeightMm, hVial, wall);

            vialInput = new VialGeometryInput(
                OuterRadiusMm: CanonicalByteWriter.NormalizeSignedZero(rOut),
                HeightMm: CanonicalByteWriter.NormalizeSignedZero(hVial),
                FillHeightMm: effFill.ValueMm,
                ContainerWallMm: CanonicalByteWriter.NormalizeSignedZero(wall),
                ContainerWallMaterialKey: string.IsNullOrWhiteSpace(mat.ContainerWallMaterial) ? "G4_POLYETHYLENE" : mat.ContainerWallMaterial.Trim(),
                MatrixMaterialKey: string.IsNullOrWhiteSpace(mat.Material) ? "G4_WATER" : mat.Material.Trim(),
                MatrixDensityGcm3: CanonicalByteWriter.NormalizeSignedZero(mat.DensityGcm3 > 0.0 ? mat.DensityGcm3 : 1.0));
        }
        else if (geom == "marinelli")
        {
            var mar = config.Marinelli ?? new MarinelliConfig();
            var mat = config.Matrix ?? new SourceMatrixConfig();
            CheckFinite(mar.OuterRadiusMm, "Marinelli.OuterRadiusMm", issues);
            CheckFinite(mar.TotalHeightMm, "Marinelli.TotalHeightMm", issues);
            CheckFinite(mar.WellDepthMm, "Marinelli.WellDepthMm", issues);
            CheckFinite(mar.AnnularGapMm, "Marinelli.AnnularGapMm", issues);
            CheckFinite(mat.FillHeightMm, "Matrix.FillHeightMm", issues);
            CheckFinite(mat.ContainerWallMm, "Matrix.ContainerWallMm", issues);
            CheckFinite(mat.DensityGcm3, "Matrix.DensityGcm3", issues);

            double wall = Math.Max(0.5, mat.ContainerWallMm);
            double gap = Math.Max(0.5, mar.AnnularGapMm);
            double rCav = detRes.OuterRadiusMm + gap;
            double rOut = Math.Max(rCav + 2.0 * wall + 5.0, mar.OuterRadiusMm);
            double dWell = Math.Max(10.0, mar.WellDepthMm);
            double hTotal = Math.Max(dWell + 15.0, mar.TotalHeightMm);
            double fillH = Math.Max(EffectiveDimensionGuard.NativeMarinelliFillFloorMm, mat.FillHeightMm);

            marInput = new MarinelliGeometryInput(
                OuterRadiusMm: CanonicalByteWriter.NormalizeSignedZero(rOut),
                TotalHeightMm: CanonicalByteWriter.NormalizeSignedZero(hTotal),
                WellDepthMm: CanonicalByteWriter.NormalizeSignedZero(dWell),
                AnnularGapMm: CanonicalByteWriter.NormalizeSignedZero(gap),
                FillHeightMm: CanonicalByteWriter.NormalizeSignedZero(fillH),
                ContainerWallMm: CanonicalByteWriter.NormalizeSignedZero(wall),
                ContainerWallMaterialKey: string.IsNullOrWhiteSpace(mat.ContainerWallMaterial) ? "G4_POLYETHYLENE" : mat.ContainerWallMaterial.Trim(),
                MatrixMaterialKey: string.IsNullOrWhiteSpace(mat.Material) ? "G4_WATER" : mat.Material.Trim(),
                MatrixDensityGcm3: CanonicalByteWriter.NormalizeSignedZero(mat.DensityGcm3 > 0.0 ? mat.DensityGcm3 : 1.0));
        }
        else if (config.Encapsulation is { Enabled: true } enc)
        {
            CheckFinite(enc.BodyDiameterMm, "Encapsulation.BodyDiameterMm", issues);
            CheckFinite(enc.BodyThicknessMm, "Encapsulation.BodyThicknessMm", issues);
            CheckFinite(enc.WellDiameterMm, "Encapsulation.WellDiameterMm", issues);
            CheckFinite(enc.WindowThicknessMm, "Encapsulation.WindowThicknessMm", issues);
            CheckFinite(enc.ActiveDiameterMm, "Encapsulation.ActiveDiameterMm", issues);
            CheckFinite(enc.ActiveThicknessMm, "Encapsulation.ActiveThicknessMm", issues);
            CheckFinite(enc.BackingThicknessMm, "Encapsulation.BackingThicknessMm", issues);

            bool isFoil = enc.IsCompositeFoil;
            var foilLayers = isFoil
                ? enc.FoilLayers.Select(l => new FoilLayerInput(
                    l.Name ?? string.Empty,
                    (l.Material ?? string.Empty).Trim(),
                    CanonicalByteWriter.NormalizeSignedZero(l.ThicknessMm),
                    CanonicalByteWriter.NormalizeSignedZero(l.DensityGcm3))).ToImmutableArray()
                : ImmutableArray<FoilLayerInput>.Empty;

            double bodyThickness;
            double activeThickness;
            double windowThickness;
            double backingThickness;
            double wellDiameter;
            double activeDiameter;
            double activePlaneFromFront;

            if (isFoil)
            {
                bodyThickness = foilLayers.Sum(l => l.ThicknessMm);
                activeThickness = 0.0;
                windowThickness = enc.ActivePlaneFromFrontMm;
                backingThickness = Math.Max(0.0, bodyThickness - windowThickness);
                wellDiameter = enc.BodyDiameterMm;
                activeDiameter = enc.ActiveDiameterMm;
                activePlaneFromFront = enc.ActivePlaneFromFrontMm;
            }
            else
            {
                double rBody = Math.Max(1.0, enc.BodyDiameterMm * 0.5);
                double rWell = Math.Max(0.5, Math.Min(rBody - 0.2, enc.WellDiameterMm * 0.5));
                double rAct = Math.Max(0.2, Math.Min(rWell - 0.1, enc.ActiveDiameterMm * 0.5));
                windowThickness = Math.Max(0.0, enc.WindowThicknessMm);
                activeThickness = Math.Max(0.01, enc.ActiveThicknessMm);
                backingThickness = Math.Max(0.0, enc.BackingThicknessMm);
                bodyThickness = Math.Max(0.5, enc.BodyThicknessMm);
                if (windowThickness + activeThickness + backingThickness > bodyThickness)
                    bodyThickness = windowThickness + activeThickness + backingThickness + 0.1;
                wellDiameter = 2.0 * rWell;
                activeDiameter = 2.0 * rAct;
                activePlaneFromFront = 0.0;
            }

            encInput = new EncapsulationGeometryInput(
                Enabled: true,
                PresetId: (enc.Preset ?? "bare").Trim(),
                Inverted: enc.Inverted,
                IsCompositeFoil: isFoil,
                BodyMaterialKey: isFoil ? string.Empty : (enc.BodyMaterial ?? "G4_PLEXIGLASS").Trim(),
                BodyDiameterMm: CanonicalByteWriter.NormalizeSignedZero(isFoil ? enc.BodyDiameterMm : Math.Max(2.0, enc.BodyDiameterMm)),
                BodyThicknessMm: CanonicalByteWriter.NormalizeSignedZero(bodyThickness),
                WellDiameterMm: CanonicalByteWriter.NormalizeSignedZero(wellDiameter),
                WindowThicknessMm: CanonicalByteWriter.NormalizeSignedZero(windowThickness),
                WindowMaterialKey: isFoil ? string.Empty : (enc.WindowMaterial ?? "G4_PLEXIGLASS").Trim(),
                PlugMaterialKey: isFoil ? string.Empty : (enc.PlugMaterial ?? "Epoxy").Trim(),
                ActiveDiameterMm: CanonicalByteWriter.NormalizeSignedZero(activeDiameter),
                ActiveThicknessMm: CanonicalByteWriter.NormalizeSignedZero(activeThickness),
                BackingMaterialKey: isFoil ? string.Empty : (enc.BackingMaterial ?? "G4_PLEXIGLASS").Trim(),
                BackingThicknessMm: CanonicalByteWriter.NormalizeSignedZero(backingThickness),
                FoilLayers: foilLayers,
                ActivePlaneFromFrontMm: CanonicalByteWriter.NormalizeSignedZero(activePlaneFromFront));
        }

        return new SourceGeometryInput(
            Geometry: geom,
            InWell: inWell,
            StandoffDistanceMm: CanonicalByteWriter.NormalizeSignedZero(standoff),
            DiskRadiusMm: geom == "point_disk" && encInput is null ? CanonicalByteWriter.NormalizeSignedZero(diskRadius) : 0.0,
            DetectorLocalOffsetMm: new Vec3D(config.SourceXMm, config.SourceYMm, config.SourceZMm).NormalizeZero(),
            TiltThetaDeg: CanonicalByteWriter.NormalizeSignedZero(config.SourceTiltThetaDeg),
            AzimuthPhiDeg: CanonicalByteWriter.NormalizeSignedZero(config.SourceAzimuthPhiDeg),
            Vial: vialInput,
            Marinelli: marInput,
            Encapsulation: encInput);
    }

    private static EnvironmentGeometryInput NormalizeEnvironment(
        SimulationConfig config,
        ImmutableArray<string>.Builder issues,
        out ImmutableArray<CustomObjectInspectorEntry> inspectorObjects)
    {
        var env = config.Environment ?? new EnvironmentConfig();
        string surroundings = NormalizeToken(env.Surroundings, "open_atmosphere");
        string rawAtm = NormalizeToken(env.Atmosphere, "air");
        bool isVacuum = surroundings == "vacuum_chamber" || rawAtm is "vacuum" or "void";
        string canonicalAtm = isVacuum ? "vacuum" : "air";
        string atmMaterial = isVacuum ? "G4_Galactic" : "G4_AIR";

        bool isShield = env.IsShieldEnclosure;
        bool isRoom = env.IsCountingRoom;

        ShieldGeometryInput? shieldInput = null;
        if (isShield)
        {
            CheckFinite(env.LeadThicknessMm, "Environment.LeadThicknessMm", issues);
            CheckFinite(env.TinThicknessMm, "Environment.TinThicknessMm", issues);
            CheckFinite(env.CopperThicknessMm, "Environment.CopperThicknessMm", issues);
            CheckFinite(env.CavityRadiusMm, "Environment.CavityRadiusMm", issues);
            CheckFinite(env.CavityHeightMm, "Environment.CavityHeightMm", issues);

            double tPb = double.IsFinite(env.LeadThicknessMm) ? Math.Max(0.0, env.LeadThicknessMm) : 0.0;
            double tSn = double.IsFinite(env.TinThicknessMm) ? Math.Max(0.0, env.TinThicknessMm) : 0.0;
            double tCu = double.IsFinite(env.CopperThicknessMm) ? Math.Max(0.0, env.CopperThicknessMm) : 0.0;

            shieldInput = new ShieldGeometryInput(
                ShieldMaterialKey: (env.ShieldMaterial ?? "G4_Pb").Trim(),
                TinLinerMaterialKey: (env.TinLinerMaterial ?? "G4_Sn").Trim(),
                CopperLinerMaterialKey: (env.CopperLinerMaterial ?? "G4_Cu").Trim(),
                LeadThicknessMm: CanonicalByteWriter.NormalizeSignedZero(tPb),
                TinThicknessMm: CanonicalByteWriter.NormalizeSignedZero(tSn),
                CopperThicknessMm: CanonicalByteWriter.NormalizeSignedZero(tCu),
                CavityRadiusMm: CanonicalByteWriter.NormalizeSignedZero(env.CavityRadiusMm),
                CavityHeightMm: CanonicalByteWriter.NormalizeSignedZero(env.CavityHeightMm));
        }

        CountingRoomGeometryInput? roomInput = null;
        if (isRoom)
        {
            CheckFinite(env.TableThicknessMm, "Environment.TableThicknessMm", issues);
            CheckFinite(env.TableWidthMm, "Environment.TableWidthMm", issues);
            CheckFinite(env.TableHeightMm, "Environment.TableHeightMm", issues);
            CheckFinite(env.RoomDistanceM, "Environment.RoomDistanceM", issues);
            CheckFinite(env.CeilingHeightM, "Environment.CeilingHeightM", issues);
            CheckFinite(env.WallThicknessMm, "Environment.WallThicknessMm", issues);

            roomInput = new CountingRoomGeometryInput(
                TableMaterialKey: (env.TableMaterial ?? "G4_Al").Trim(),
                WallMaterialKey: (env.WallMaterial ?? "G4_CONCRETE").Trim(),
                TableThicknessMm: CanonicalByteWriter.NormalizeSignedZero(env.TableThicknessMm),
                TableWidthMm: CanonicalByteWriter.NormalizeSignedZero(env.TableWidthMm),
                TableHeightMm: CanonicalByteWriter.NormalizeSignedZero(env.TableHeightMm),
                RoomDistanceM: CanonicalByteWriter.NormalizeSignedZero(env.RoomDistanceM),
                CeilingHeightM: CanonicalByteWriter.NormalizeSignedZero(env.CeilingHeightM),
                WallThicknessMm: CanonicalByteWriter.NormalizeSignedZero(env.WallThicknessMm));
        }

        var enabledBuilder = ImmutableArray.CreateBuilder<CustomObjectGeometryInput>();
        var inspectorBuilder = ImmutableArray.CreateBuilder<CustomObjectInspectorEntry>();

        if (env.CustomObjects is not null)
        {
            for (int i = 0; i < env.CustomObjects.Count; i++)
            {
                var obj = env.CustomObjects[i];
                if (obj is null) continue;

                string id = string.IsNullOrWhiteSpace(obj.Id) ? $"obj_{i + 1}" : obj.Id.Trim();
                string displayName = string.IsNullOrWhiteSpace(obj.Name) ? id : obj.Name.Trim();
                string shape = EnvironmentObjectShapes.Normalize(obj.Shape);
                string openEnds = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds);
                bool isBoxFamily = shape is EnvironmentObjectShapes.Box or EnvironmentObjectShapes.HollowBox;
                var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();

                var geomInput = new CustomObjectGeometryInput(
                    ObjectId: id,
                    IsAccessoryObject: obj.IsPresetObject && obj.IsAccessoryObject,
                    NormalizedShape: shape,
                    MaterialKey: (obj.MaterialId ?? string.Empty).Trim(),
                    RadiusMm: shape == EnvironmentObjectShapes.Cylinder ? SafeNorm(obj.RadiusMm) : 0.0,
                    InnerRadiusMm: shape is EnvironmentObjectShapes.Tube ? SafeNorm(obj.InnerRadiusMm) : shape == EnvironmentObjectShapes.Sphere ? SafeNorm(sIn) : 0.0,
                    OuterRadiusMm: shape is EnvironmentObjectShapes.Tube ? SafeNorm(obj.OuterRadiusMm) : shape == EnvironmentObjectShapes.Sphere ? SafeNorm(sOut) : 0.0,
                    HeightMm: shape is EnvironmentObjectShapes.Cylinder or EnvironmentObjectShapes.Tube or EnvironmentObjectShapes.Cone ? SafeNorm(obj.HeightMm) : 0.0,
                    StartPhiDeg: isBoxFamily ? 0.0 : SafeNorm(obj.StartPhiDeg),
                    DeltaPhiDeg: isBoxFamily ? 360.0 : SafeNorm(obj.DeltaPhiDeg),
                    InnerRadiusBottomMm: shape == EnvironmentObjectShapes.Cone ? SafeNorm(obj.InnerRadiusBottomMm) : 0.0,
                    OuterRadiusBottomMm: shape == EnvironmentObjectShapes.Cone ? SafeNorm(obj.OuterRadiusBottomMm) : 0.0,
                    InnerRadiusTopMm: shape == EnvironmentObjectShapes.Cone ? SafeNorm(obj.InnerRadiusTopMm) : 0.0,
                    OuterRadiusTopMm: shape == EnvironmentObjectShapes.Cone ? SafeNorm(obj.OuterRadiusTopMm) : 0.0,
                    SizeXMm: shape == EnvironmentObjectShapes.Box ? SafeNorm(obj.SizeXMm) : 0.0,
                    SizeYMm: shape == EnvironmentObjectShapes.Box ? SafeNorm(obj.SizeYMm) : 0.0,
                    SizeZMm: shape == EnvironmentObjectShapes.Box ? SafeNorm(obj.SizeZMm) : 0.0,
                    OuterSizeXMm: shape == EnvironmentObjectShapes.HollowBox ? SafeNorm(obj.OuterSizeXMm) : 0.0,
                    OuterSizeYMm: shape == EnvironmentObjectShapes.HollowBox ? SafeNorm(obj.OuterSizeYMm) : 0.0,
                    OuterSizeZMm: shape == EnvironmentObjectShapes.HollowBox ? SafeNorm(obj.OuterSizeZMm) : 0.0,
                    WallThicknessMm: shape == EnvironmentObjectShapes.HollowBox ? SafeNorm(obj.WallThicknessMm) : 0.0,
                    NormalizedOpenEnds: shape == EnvironmentObjectShapes.HollowBox ? openEnds : EnvironmentObjectOpenEnds.None,
                    WorldPositionMm: new Vec3D(obj.XMm, obj.YMm, obj.ZMm).NormalizeZero(),
                    RotXDeg: SafeNorm(obj.RotXDeg),
                    RotYDeg: SafeNorm(obj.RotYDeg),
                    RotZDeg: SafeNorm(obj.RotZDeg));

                bool renderable = CustomObjectGeometry.HasRenderableShape(obj, out _);
                inspectorBuilder.Add(new CustomObjectInspectorEntry(
                    ObjectId: id,
                    DisplayName: displayName,
                    IsEnabled: obj.IsEnabled,
                    IsRenderable: renderable,
                    IsPresetObject: obj.IsPresetObject,
                    IsAccessoryObject: obj.IsPresetObject && obj.IsAccessoryObject,
                    NormalizedShape: shape,
                    MaterialKey: geomInput.MaterialKey,
                    GeometryInput: geomInput));

                if (obj.IsEnabled)
                {
                    if (!renderable)
                        issues.Add($"Enabled custom object '{displayName}' has invalid or non-finite shape parameters.");
                    enabledBuilder.Add(geomInput);
                }
            }
        }

        inspectorObjects = inspectorBuilder.ToImmutable();
        return new EnvironmentGeometryInput(
            CanonicalAtmosphere: canonicalAtm,
            AtmosphereMaterialKey: atmMaterial,
            IsShieldEnclosure: isShield,
            IsCountingRoom: isRoom,
            Shield: shieldInput,
            CountingRoom: roomInput,
            EnabledCustomObjects: enabledBuilder.ToImmutable());
    }

    private static ImmutableArray<CustomMaterialInput> NormalizeCustomMaterials(
        IReadOnlyList<CustomMaterialDefinition>? materials,
        ImmutableArray<string>.Builder issues)
    {
        if (materials is null || materials.Count == 0)
            return ImmutableArray<CustomMaterialInput>.Empty;

        var list = new List<CustomMaterialInput>(materials.Count);
        foreach (var m in materials)
        {
            if (m is null) continue;
            string id = (m.Id ?? string.Empty).Trim();
            string name = (m.Name ?? string.Empty).Trim();
            CheckFinite(m.DensityGcm3, $"CustomMaterial[{id}].DensityGcm3", issues);

            var rawElements = m.Elements ?? [];
            double total = 0.0;
            bool validFractions = true;
            foreach (var el in rawElements)
            {
                if (el is null) continue;
                if (!double.IsFinite(el.MassFractionPercent) || el.MassFractionPercent < 0.0)
                {
                    issues.Add($"Custom material '{id}' has invalid mass fraction for '{el.ElementSymbol}'.");
                    validFractions = false;
                }
                else
                {
                    total += el.MassFractionPercent;
                }
            }

            var normElements = ImmutableArray.CreateBuilder<MaterialElementInput>(rawElements.Count);
            if (validFractions && total > 0.0)
            {
                foreach (var el in rawElements
                    .Where(e => e is not null && e.MassFractionPercent > 0.0)
                    .OrderBy(e => (e.ElementSymbol ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    normElements.Add(new MaterialElementInput(
                        Symbol: (el.ElementSymbol ?? string.Empty).Trim(),
                        NormalizedMassFraction: CanonicalByteWriter.NormalizeSignedZero(el.MassFractionPercent / total)));
                }
            }

            list.Add(new CustomMaterialInput(
                Id: id,
                Name: name,
                DensityGcm3: CanonicalByteWriter.NormalizeSignedZero(m.DensityGcm3),
                Elements: normElements.ToImmutable()));
        }

        return list
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    private static ResolvedDetectorDimensions ResolveDetectorDimensions(DetectorGeometryInput d)
    {
        bool isRect = d.CrystalShape == "rectangular";
        bool isCoax = d.Topology == "coaxial";
        bool isWell = d.Topology == "well_type";

        double crystalAxial = isRect ? d.ThicknessMm : d.LengthMm;
        double crystalBoundR = isRect ? Math.Sqrt(d.WidthMm * d.WidthMm + d.HeightMm * d.HeightMm) * 0.5 : d.RadiusMm;
        var detWorld = new RigidTransform3D(d.WorldPositionMm, Mat3D.FromYThenZDeg(d.TiltThetaDeg, d.AzimuthPhiDeg));

        double optT = d.Scintillator?.OpticalWindowThicknessMm ?? 0.0;
        double pmtLen = d.Scintillator?.PmtLengthMm ?? 0.0;
        var effWin = new EffectiveLengthMm(d.EffectiveWindowThicknessMm, IsResolved: true);

        ResolvedCoaxialDimensions? coaxRes = null;
        double outerRadius;
        double frontWindowZ;
        double rearBottomZ;

        if (isCoax && d.Coaxial is { } c)
        {
            double outerR = crystalBoundR + c.OuterDeadLayerMm;
            double outerTop = 0.5 * crystalAxial + c.OuterDeadLayerMm;
            double cupR = outerR + c.CopperCupThicknessMm;
            double cupBotZ = outerTop - c.CopperCupLengthMm;
            double hookBotZ = cupBotZ - c.CopperCupBottomMm;
            double vacR = cupR + 6.2;
            double vacTop = outerTop + 6.5;
            double vacBot = hookBotZ - 25.0;
            double sideT = Math.Max(0.1, d.CasingThicknessMm);
            double cryoR = vacR + sideT;
            double frontZ = vacTop + effWin.ValueMm;
            double cryoBot = vacBot - sideT;

            coaxRes = new ResolvedCoaxialDimensions(
                OuterRadiusMm: outerR,
                OuterCrystalTopMm: outerTop,
                CopperThicknessMm: c.CopperCupThicknessMm,
                CupLengthMm: c.CopperCupLengthMm,
                CupBottomMm: c.CopperCupBottomMm,
                CupRadiusMm: cupR,
                CupBottomZMm: cupBotZ,
                HookBottomZMm: hookBotZ,
                VacuumRadiusMm: vacR,
                VacuumTopMm: vacTop,
                VacuumBottomMm: vacBot,
                SideThicknessMm: sideT,
                EffectiveWindowThickness: effWin,
                CryostatRadiusMm: cryoR,
                FrontWindowZMm: frontZ,
                CryostatBottomMm: cryoBot);

            outerRadius = cryoR;
            frontWindowZ = frontZ;
            rearBottomZ = cryoBot;
        }
        else
        {
            outerRadius = crystalBoundR + d.ReflectorThicknessMm + d.CasingThicknessMm;
            frontWindowZ = 0.5 * crystalAxial + d.ReflectorThicknessMm + effWin.ValueMm;
            rearBottomZ = Math.Min(
                -0.5 * crystalAxial - optT - pmtLen - d.CasingThicknessMm,
                -0.5 * crystalAxial - d.ReflectorThicknessMm - d.CasingThicknessMm);
        }

        double effWellR = isWell && d.Well is { } w ? Math.Max(1.0, w.RadiusMm) : 0.0;
        double effWellD = isWell && d.Well is { } wd ? Math.Min(Math.Max(0.0, crystalAxial - 5.0), Math.Max(2.0, wd.DepthMm)) : 0.0;

        BoundingBox3D crystalBounds = isRect
            ? BoundingBox3D.FromOrientedBox(detWorld, new Vec3D(0.5 * d.WidthMm, 0.5 * d.HeightMm, 0.5 * d.ThicknessMm))
            : BoundingBox3D.FromOrientedCylinder(detWorld, d.RadiusMm, -0.5 * crystalAxial, 0.5 * crystalAxial);

        BoundingBox3D assemblyBounds = isRect
            ? BoundingBox3D.FromOrientedBox(
                RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (rearBottomZ + frontWindowZ)), Mat3D.Identity)),
                new Vec3D(0.5 * d.WidthMm + d.CasingThicknessMm, 0.5 * d.HeightMm + d.CasingThicknessMm, 0.5 * (frontWindowZ - rearBottomZ)))
            : BoundingBox3D.FromOrientedCylinder(detWorld, outerRadius, rearBottomZ, frontWindowZ);

        return new ResolvedDetectorDimensions(
            IsRectangular: isRect,
            IsCoaxial: isCoax,
            IsWellType: isWell,
            UsesIndependentGeometry: d.UseIndependentGeometry,
            CrystalBoundingRadiusMm: crystalBoundR,
            CrystalAxialLengthMm: crystalAxial,
            CrystalWidthMm: isRect ? d.WidthMm : 2.0 * d.RadiusMm,
            CrystalHeightMm: isRect ? d.HeightMm : 2.0 * d.RadiusMm,
            OuterRadiusMm: outerRadius,
            FrontWindowZMm: frontWindowZ,
            RearBottomZMm: rearBottomZ,
            EffectiveWindowThickness: effWin,
            ReflectorThicknessMm: d.ReflectorThicknessMm,
            CasingThicknessMm: d.CasingThicknessMm,
            OpticalWindowThicknessMm: optT,
            PmtLengthMm: pmtLen,
            EffectiveWellRadiusMm: effWellR,
            EffectiveWellDepthMm: effWellD,
            Coaxial: coaxRes,
            WorldTransform: detWorld,
            CrystalWorldBoundsMm: crystalBounds,
            AssemblyWorldBoundsMm: assemblyBounds);
    }

    private static ResolvedSourceDimensions ResolveSourceDimensions(
        DetectorGeometryInput det,
        ResolvedDetectorDimensions detRes,
        SourceGeometryInput src)
    {
        double faceZ = src.InWell
            ? 0.5 * detRes.CrystalAxialLengthMm - detRes.EffectiveWellDepthMm
            : detRes.FrontWindowZMm;
        double baseZLocal = faceZ + src.StandoffDistanceMm + src.DetectorLocalOffsetMm.Z;

        double wall = src.Vial?.ContainerWallMm ?? src.Marinelli?.ContainerWallMm ?? 0.5;
        double vialR = src.Vial?.OuterRadiusMm ?? 0.0;
        double vialH = src.Vial?.HeightMm ?? 0.0;
        double vialMatrixR = src.Vial is not null ? Math.Max(0.0, vialR - wall) : 0.0;
        var effVialFill = src.Vial is not null
            ? new EffectiveLengthMm(src.Vial.FillHeightMm, IsResolved: true)
            : new EffectiveLengthMm(0.0, IsResolved: true);

        double marCavR = src.Marinelli is not null ? detRes.OuterRadiusMm + src.Marinelli.AnnularGapMm : 0.0;
        double marR = src.Marinelli?.OuterRadiusMm ?? 0.0;
        double marDepth = src.Marinelli?.WellDepthMm ?? 0.0;
        double marTotalH = src.Marinelli?.TotalHeightMm ?? 0.0;
        var effMarFill = src.Marinelli is not null
            ? new EffectiveLengthMm(src.Marinelli.FillHeightMm, IsResolved: true)
            : new EffectiveLengthMm(0.0, IsResolved: true);

        double marAnnFill = 0.0;
        double marTopFill = 0.0;
        if (src.Marinelli is not null)
        {
            double hAnnMax = marDepth + wall;
            double hTopMax = Math.Max(0.0, (marTotalH - wall) - hAnnMax);
            if (effMarFill.ValueMm <= hAnnMax)
            {
                marAnnFill = effMarFill.ValueMm;
            }
            else
            {
                marAnnFill = hAnnMax;
                marTopFill = Math.Min(hTopMax, effMarFill.ValueMm - hAnnMax);
            }
        }

        bool encEnabled = src.Encapsulation is { Enabled: true };
        bool isFoil = src.Encapsulation is { Enabled: true, IsCompositeFoil: true };
        bool isInverted = src.Encapsulation is { Enabled: true, Inverted: true };
        double bodyR = encEnabled ? 0.5 * src.Encapsulation!.BodyDiameterMm : 0.0;
        double bodyT = encEnabled ? src.Encapsulation!.BodyThicknessMm : 0.0;
        double insertR = encEnabled ? 0.5 * src.Encapsulation!.WellDiameterMm : 0.0;
        double activeR = encEnabled ? 0.5 * src.Encapsulation!.ActiveDiameterMm : 0.0;
        double activeT = encEnabled ? src.Encapsulation!.ActiveThicknessMm : 0.0;
        double winT = encEnabled ? src.Encapsulation!.WindowThicknessMm : 0.0;
        double backT = encEnabled ? src.Encapsulation!.BackingThicknessMm : 0.0;
        double activePlaneFromFront = isFoil ? src.Encapsulation!.ActivePlaneFromFrontMm : 0.0;

        double effEmissionOffsetFromFront = 0.0;
        if (isFoil)
        {
            effEmissionOffsetFromFront = isInverted
                ? bodyT - activePlaneFromFront
                : activePlaneFromFront;
        }
        else if (encEnabled)
        {
            double normalCenterFromFront = winT + 0.5 * activeT;
            effEmissionOffsetFromFront = isInverted ? bodyT - normalCenterFromFront : normalCenterFromFront;
        }
        else if (src.Vial is not null || src.Marinelli is not null)
        {
            effEmissionOffsetFromFront = wall;
        }

        return new ResolvedSourceDimensions(
            Geometry: src.Geometry,
            InWell: src.InWell,
            FrontWindowZMm: detRes.FrontWindowZMm,
            SourceBaseZLocalMm: baseZLocal,
            DiskRadiusMm: src.DiskRadiusMm,
            WallMm: wall,
            VialRadiusMm: vialR,
            VialHeightMm: vialH,
            VialMatrixRadiusMm: vialMatrixR,
            EffectiveVialFillHeight: effVialFill,
            MarinelliCavityRadiusMm: marCavR,
            MarinelliOuterRadiusMm: marR,
            MarinelliWellDepthMm: marDepth,
            MarinelliTotalHeightMm: marTotalH,
            EffectiveMarinelliFillHeight: effMarFill,
            MarinelliAnnularFillHeightMm: marAnnFill,
            MarinelliTopFillHeightMm: marTopFill,
            EncapsulationEnabled: encEnabled,
            IsCompositeFoil: isFoil,
            IsInverted: isInverted,
            BodyRadiusMm: bodyR,
            BodyThicknessMm: bodyT,
            InsertRadiusMm: insertR,
            ActiveRadiusMm: activeR,
            ActiveThicknessMm: activeT,
            WindowThicknessMm: winT,
            BackingThicknessMm: backT,
            ActivePlaneFromFrontMm: activePlaneFromFront,
            EffectiveEmissionOffsetFromFrontMm: CanonicalByteWriter.NormalizeSignedZero(effEmissionOffsetFromFront));
    }

    private static ResolvedEnvironmentDimensions ResolveEnvironmentDimensions(
        DetectorGeometryInput det,
        ResolvedDetectorDimensions detRes,
        SourceGeometryInput src,
        ResolvedSourceDimensions srcRes,
        EnvironmentGeometryInput env)
    {
        double zSrcBotLocal;
        double zSrcTopLocal;
        double rSrcLocal;
        if (srcRes.Geometry == "cylinder_vial")
        {
            rSrcLocal = srcRes.VialRadiusMm;
            zSrcBotLocal = srcRes.SourceBaseZLocalMm;
            zSrcTopLocal = zSrcBotLocal + srcRes.VialHeightMm;
        }
        else if (srcRes.Geometry == "marinelli")
        {
            rSrcLocal = Math.Max(detRes.OuterRadiusMm + 10.0, srcRes.MarinelliOuterRadiusMm);
            double zMarCeil = detRes.FrontWindowZMm + src.StandoffDistanceMm + src.DetectorLocalOffsetMm.Z;
            zSrcBotLocal = zMarCeil - srcRes.MarinelliWellDepthMm;
            zSrcTopLocal = zSrcBotLocal + srcRes.MarinelliTotalHeightMm;
        }
        else if (srcRes.EncapsulationEnabled)
        {
            rSrcLocal = srcRes.BodyRadiusMm;
            zSrcBotLocal = srcRes.SourceBaseZLocalMm;
            zSrcTopLocal = zSrcBotLocal + srcRes.BodyThicknessMm;
        }
        else
        {
            rSrcLocal = srcRes.DiskRadiusMm;
            zSrcBotLocal = srcRes.SourceBaseZLocalMm;
            zSrcTopLocal = zSrcBotLocal;
        }

        double zLocalMin = Math.Min(detRes.RearBottomZMm, zSrcBotLocal);
        double zLocalMax = Math.Max(detRes.FrontWindowZMm, zSrcTopLocal);
        double cavityCenterZ = 0.5 * (zLocalMin + zLocalMax);

        var srcLocalWorld = RigidTransform3D.Compose(
            detRes.WorldTransform,
            new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, 0.0), Mat3D.Identity));
        var combinedBounds = detRes.AssemblyWorldBoundsMm.Union(
            BoundingBox3D.FromOrientedCylinder(srcLocalWorld, rSrcLocal, zSrcBotLocal, zSrcTopLocal));

        double rWorldMax = Math.Max(
            double.Hypot(Math.Max(Math.Abs(combinedBounds.MinMm.X), Math.Abs(combinedBounds.MaxMm.X)),
                         Math.Max(Math.Abs(combinedBounds.MinMm.Y), Math.Abs(combinedBounds.MaxMm.Y))),
            detRes.OuterRadiusMm);
        double zWorldMin = combinedBounds.MinMm.Z;
        double zWorldMax = combinedBounds.MaxMm.Z;

        double rCav = env.IsShieldEnclosure && env.Shield is not null
            ? Math.Max(0.0, env.Shield.CavityRadiusMm)
            : Math.Max(1.0, rWorldMax + 1.0);
        double hCav = env.IsShieldEnclosure && env.Shield is not null
            ? Math.Max(0.0, env.Shield.CavityHeightMm)
            : Math.Max(2.0, (zWorldMax - zWorldMin) + 2.0);
        double zCavBot = cavityCenterZ - 0.5 * hCav;
        double zCavTop = cavityCenterZ + 0.5 * hCav;

        double tCu = env.Shield?.CopperThicknessMm ?? 0.0;
        double tSn = env.Shield?.TinThicknessMm ?? 0.0;
        double tPb = env.Shield?.LeadThicknessMm ?? 0.0;
        double tShell = tCu + tSn + tPb;
        double rShieldOuter = rCav + tShell;
        double zShieldBot = zCavBot - tShell;
        double zShieldTop = zCavTop + tShell;

        double tTable = env.CountingRoom?.TableThicknessMm ?? 0.0;
        double wTable = env.CountingRoom?.TableWidthMm ?? 0.0;
        double hTable = env.CountingRoom?.TableHeightMm ?? 0.0;
        double roomDistMm = (env.CountingRoom?.RoomDistanceM ?? 0.0) * 1000.0;
        double ceilingHeightMm = (env.CountingRoom?.CeilingHeightM ?? 0.0) * 1000.0;
        double wallThickMm = env.CountingRoom?.WallThicknessMm ?? 0.0;

        bool isLyingDown = Math.Abs(det.TiltThetaDeg * Mat3D.DegToRad - Math.PI / 2.0) < 0.25;
        double tableCenterX = 0.0;
        double tableLengthX = Math.Max(0.0, wTable);
        double tableWidthY = Math.Max(0.0, wTable);
        double zTableTop = env.IsShieldEnclosure
            ? zShieldBot - 1.0
            : zWorldMin - 2.0;
        if (!env.IsShieldEnclosure && isLyingDown)
            tableCenterX = detRes.CrystalAxialLengthMm * 0.25 + src.StandoffDistanceMm * 0.5;

        double effectiveTableLengthX = env.IsShieldEnclosure ? Math.Max(tableLengthX, 2.0 * rShieldOuter + 100.0) : tableLengthX;
        double effectiveTableWidthY = env.IsShieldEnclosure ? Math.Max(tableWidthY, 2.0 * rShieldOuter + 100.0) : tableWidthY;
        if (!env.IsShieldEnclosure && isLyingDown)
            effectiveTableLengthX = Math.Max(tableLengthX, detRes.CrystalAxialLengthMm + src.StandoffDistanceMm + 300.0);

        // Include enabled preset accessory bounds matching DetectorConstruction.cc:1486-1546.
        BoundingBox3D accBounds = BoundingBox3D.Empty;
        foreach (var obj in env.EnabledCustomObjects)
        {
            if (!obj.IsAccessoryObject) continue;
            if (CustomObjectGeometry.TryComputeWorldBounds(in obj, out var b))
                accBounds = accBounds.Union(b);
        }
        if (!env.IsShieldEnclosure && !accBounds.IsEmpty)
        {
            zTableTop = Math.Min(zTableTop, accBounds.MinMm.Z - 2.0);
            double xLo = Math.Min(tableCenterX - 0.5 * effectiveTableLengthX, accBounds.MinMm.X - 50.0);
            double xHi = Math.Max(tableCenterX + 0.5 * effectiveTableLengthX, accBounds.MaxMm.X + 50.0);
            tableCenterX = 0.5 * (xLo + xHi);
            effectiveTableLengthX = xHi - xLo;
            double halfY = Math.Max(Math.Abs(accBounds.MinMm.Y), Math.Abs(accBounds.MaxMm.Y)) + 50.0;
            effectiveTableWidthY = Math.Max(effectiveTableWidthY, 2.0 * halfY);
        }

        double zTableBot = zTableTop - Math.Max(0.0, tTable);
        double zFloor = zTableTop - Math.Max(0.0, hTable);
        double zCeiling = zFloor + Math.Max(0.0, ceilingHeightMm);

        return new ResolvedEnvironmentDimensions(
            CavityCenterZMm: cavityCenterZ,
            CavityRadiusMm: rCav,
            CavityHeightMm: hCav,
            CavityZBotMm: zCavBot,
            CavityZTopMm: zCavTop,
            LinerCuMm: tCu,
            LinerSnMm: tSn,
            LeadThicknessMm: tPb,
            ShieldOuterRadiusMm: rShieldOuter,
            ShieldZBotMm: zShieldBot,
            ShieldZTopMm: zShieldTop,
            TableCenterXMm: tableCenterX,
            TableLengthXMm: effectiveTableLengthX,
            TableWidthYMm: effectiveTableWidthY,
            TableZBotMm: zTableBot,
            TableZTopMm: zTableTop,
            RoomFloorZMm: zFloor,
            RoomCeilingZMm: zCeiling,
            RoomWallDistanceMm: Math.Max(0.0, roomDistMm),
            RoomWallThicknessMm: Math.Max(0.0, wallThickMm));
    }

    private static string ResolveSourceLabelFromConfig(SimulationConfig config)
    {
        if (config.EmissionMode == SourceEmissionMode.DiscreteLines) return "Discrete lines";
        if (config.EmissionMode == SourceEmissionMode.HistogramSpectrum) return "Binned spectrum";
        var active = config.NuclideMixture?.Where(n => n != null && n.IsEnabled).ToArray() ?? [];
        if (active.Length == 1) return active[0].Nuclide?.Name ?? config.Source ?? "Source";
        if (active.Length > 1) return $"{active.Length} nuclides";
        return config.Nuclide?.Name ?? config.Source ?? "Source";
    }

    private static string NormalizeToken(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim().ToLowerInvariant();

    private static double SafeNorm(double value) =>
        double.IsFinite(value) ? CanonicalByteWriter.NormalizeSignedZero(value) : value;

    private static void CheckFinite(double value, string field, ImmutableArray<string>.Builder issues)
    {
        if (!double.IsFinite(value))
            issues.Add($"{field} must be finite.");
    }
}
