using System;
using System.Collections.Immutable;
using System.Globalization;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

/// <summary>
/// Distinguishes physical Geant4 volumes, multi-placement assemblies and zero-thickness annotations/planes.
/// </summary>
public enum SceneElementKind
{
    PhysicalVolume,
    Assembly,
    ZeroThicknessAnnotation
}

public enum PartShapeKind
{
    Cylinder,
    HollowCylinder,
    BulletizedCoaxial,
    Box,
    HollowBox,
    Cone,
    Sphere,
    AnnularBeaker,
    PlanarDisk,
    GapSpan,
    CompositeAssembly,
    Unknown
}

public enum SourceEmissionRegionKind
{
    PlanarDisk,
    VolumetricCylinder,
    VolumetricMarinelli,
    VolumetricCapsuleCore
}

/// <summary>
/// Stable setup-dialog navigation target associated with a semantic part.
/// </summary>
public sealed record SetupFieldTarget(
    SetupSection Section,
    string PropertyName,
    string? CustomObjectId = null);

/// <summary>
/// Typed double-precision millimetre dimensions for a semantic part, preventing string parsing
/// and preventing secondary UI clamps on already-resolved physical dimensions.
/// </summary>
public sealed record PartDimensionsMetadata(
    bool DimensionsResolved,
    double? OuterRadiusMm = null,
    double? InnerRadiusMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    double? HeightMm = null,
    double? WallThicknessMm = null,
    double? StartPhiDeg = null,
    double? DeltaPhiDeg = null,
    string Summary = "")
{
    public static string FormatMm(double mm) =>
        mm is > 0.0 and < 1.0
            ? string.Create(CultureInfo.InvariantCulture, $"{mm * 1000.0:G8} µm")
            : string.Create(CultureInfo.InvariantCulture, $"{mm:G8} mm");
}

/// <summary>
/// Stable semantic descriptor for one physical volume, assembly or zero-thickness annotation in the scene.
/// Contains zero rendering types (no Avalonia Brush/Pen/Geometry).
/// </summary>
public sealed record SemanticPartDescriptor(
    string PartKey,
    string? ParentAssemblyKey,
    SceneElementKind ElementKind,
    bool HasPhysicalSolid,
    bool IsSensitiveVolume,
    string DisplayName,
    PartShapeKind ShapeKind,
    PartDimensionsMetadata Dimensions,
    string MaterialKey,
    SetupFieldTarget SetupTarget,
    CoordinateFrame ReferenceFrame,
    RigidTransform3D WorldTransform,
    BoundingBox3D WorldBoundsMm,
    bool IsEnabled = true,
    bool IsValid = true,
    string? CustomObjectId = null)
{
    public bool IsZeroThickness => ElementKind == SceneElementKind.ZeroThicknessAnnotation;
}

/// <summary>
/// Explicit physical representation of the active emission region or zero-thickness emission plane
/// (even when no physical active solid exists, such as bare point_disk or Type M composite foil).
/// Decorative viewport strokes are kept strictly separate from this physical descriptor.
/// </summary>
public sealed record SourceEmissionMarker(
    string PartKey,
    SourceEmissionRegionKind RegionKind,
    bool HasPhysicalSolid,
    bool IsZeroThicknessPlane,
    CoordinateFrame Frame,
    Vec3D CenterWorldMm,
    Vec3D NormalWorld,
    double RadiusMm,
    double InnerRadiusMm,
    double AxialExtentMm,
    double DistanceFromSourceFrontMm,
    bool IsInverted,
    RigidTransform3D SourceAssemblyWorldTransform,
    RigidTransform3D EmissionLocalToWorldTransform,
    double? AnnularHeightMm = null,
    double? TopDiskHeightMm = null);

/// <summary>
/// Pure builder deriving stable semantic part keys, assemblies, zero-thickness annotations and
/// the physical source emission marker from normalized canonical inputs and resolved dimensions.
/// </summary>
public static class SemanticPartIndexBuilder
{
    public static (ImmutableArray<SemanticPartDescriptor> Parts, SourceEmissionMarker SourceMarker) Build(
        CanonicalGeometryInput input,
        ResolvedSceneDimensions resolved,
        ImmutableArray<CustomObjectInspectorEntry> inspectorCustomObjects,
        string sourceDisplayLabel)
    {
        var parts = ImmutableArray.CreateBuilder<SemanticPartDescriptor>();
        var det = input.Detector;
        var detRes = resolved.Detector;
        var src = input.Source;
        var srcRes = resolved.Source;
        var env = input.Environment;
        var envRes = resolved.Environment;
        var detWorld = detRes.WorldTransform;

        // 1. Source assembly, sub-parts and exact source emission marker
        var (sourceMarker, sourceParts) = BuildSourcePartsAndMarker(det, detRes, src, srcRes, sourceDisplayLabel);
        parts.AddRange(sourceParts);

        // 2. Standoff zero-thickness annotation
        double standoff = src.StandoffDistanceMm;
        double standoffFaceZ = srcRes.InWell
            ? detRes.CrystalAxialLengthMm / 2.0 - detRes.EffectiveWellDepthMm
            : detRes.FrontWindowZMm;
        double standoffMidZ = standoffFaceZ + 0.5 * standoff;
        var standoffTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, standoffMidZ), Mat3D.Identity));
        var standoffBounds = BoundingBox3D.FromOrientedCylinder(detWorld, 0.0, standoffFaceZ, standoffFaceZ + standoff);
        parts.Add(new SemanticPartDescriptor(
            PartKey: "standoff",
            ParentAssemblyKey: null,
            ElementKind: SceneElementKind.ZeroThicknessAnnotation,
            HasPhysicalSolid: false,
            IsSensitiveVolume: false,
            DisplayName: "Standoff",
            ShapeKind: PartShapeKind.GapSpan,
            Dimensions: new PartDimensionsMetadata(true, HeightMm: standoff, Summary: PartDimensionsMetadata.FormatMm(standoff)),
            MaterialKey: string.Empty,
            SetupTarget: new SetupFieldTarget(SetupSection.Source, "StandoffDistanceMm"),
            ReferenceFrame: CoordinateFrame.DetectorLocalMm,
            WorldTransform: standoffTransform,
            WorldBoundsMm: standoffBounds));

        // 3. Detector assembly & constituent volumes/assemblies
        parts.Add(new SemanticPartDescriptor(
            PartKey: "detector",
            ParentAssemblyKey: null,
            ElementKind: SceneElementKind.Assembly,
            HasPhysicalSolid: true,
            IsSensitiveVolume: false,
            DisplayName: "Detector assembly",
            ShapeKind: PartShapeKind.CompositeAssembly,
            Dimensions: new PartDimensionsMetadata(
                true,
                OuterRadiusMm: detRes.OuterRadiusMm,
                WidthMm: detRes.IsRectangular ? detRes.CrystalWidthMm + 2.0 * detRes.CasingThicknessMm : 2.0 * detRes.OuterRadiusMm,
                DepthMm: detRes.IsRectangular ? detRes.CrystalHeightMm + 2.0 * detRes.CasingThicknessMm : 2.0 * detRes.OuterRadiusMm,
                HeightMm: detRes.FrontWindowZMm - detRes.RearBottomZMm,
                Summary: detRes.IsRectangular
                    ? $"{detRes.CrystalWidthMm + 2.0 * detRes.CasingThicknessMm:G8} × {detRes.CrystalHeightMm + 2.0 * detRes.CasingThicknessMm:G8} × {detRes.FrontWindowZMm - detRes.RearBottomZMm:G8} mm"
                    : $"Ø{2.0 * detRes.OuterRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(detRes.FrontWindowZMm - detRes.RearBottomZMm)}"),
            MaterialKey: det.MaterialKey,
            SetupTarget: new SetupFieldTarget(SetupSection.Detector, detRes.IsRectangular ? "WidthMm" : "DetectorRadiusMm"),
            ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
            WorldTransform: detWorld,
            WorldBoundsMm: detRes.AssemblyWorldBoundsMm));

        parts.Add(new SemanticPartDescriptor(
            PartKey: "crystal",
            ParentAssemblyKey: "detector",
            ElementKind: SceneElementKind.PhysicalVolume,
            HasPhysicalSolid: true,
            IsSensitiveVolume: true,
            DisplayName: "Crystal",
            ShapeKind: detRes.IsRectangular
                ? PartShapeKind.Box
                : detRes.IsCoaxial ? PartShapeKind.BulletizedCoaxial
                : detRes.IsWellType ? PartShapeKind.HollowCylinder : PartShapeKind.Cylinder,
            Dimensions: new PartDimensionsMetadata(
                true,
                OuterRadiusMm: detRes.IsRectangular ? null : det.RadiusMm,
                WidthMm: detRes.IsRectangular ? det.WidthMm : 2.0 * det.RadiusMm,
                DepthMm: detRes.IsRectangular ? det.HeightMm : 2.0 * det.RadiusMm,
                HeightMm: detRes.CrystalAxialLengthMm,
                Summary: detRes.IsRectangular
                    ? $"W × H × T {det.WidthMm:G8} × {det.HeightMm:G8} × {detRes.CrystalAxialLengthMm:G8} mm"
                    : $"Ø{2.0 * det.RadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(detRes.CrystalAxialLengthMm)}"),
            MaterialKey: det.MaterialKey,
            SetupTarget: new SetupFieldTarget(SetupSection.Detector, detRes.IsRectangular ? "WidthMm" : "DetectorRadiusMm"),
            ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
            WorldTransform: detWorld,
            WorldBoundsMm: detRes.CrystalWorldBoundsMm));

        double housingSide = detRes.Coaxial?.SideThicknessMm ?? detRes.CasingThicknessMm;
        if (detRes.Coaxial is not null || detRes.CasingThicknessMm > 0.0)
        {
            parts.Add(new SemanticPartDescriptor(
                PartKey: "housing",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: detRes.IsCoaxial ? "Cryostat" : "Housing",
                ShapeKind: detRes.IsRectangular ? PartShapeKind.HollowBox : PartShapeKind.HollowCylinder,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: detRes.OuterRadiusMm,
                    HeightMm: detRes.FrontWindowZMm - detRes.RearBottomZMm,
                    WallThicknessMm: housingSide,
                    Summary: $"Side wall {PartDimensionsMetadata.FormatMm(housingSide)}"),
                MaterialKey: "G4_Al",
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "CasingThicknessMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: detWorld,
                WorldBoundsMm: detRes.AssemblyWorldBoundsMm));
        }

        double effWin = detRes.EffectiveWindowThickness.ConsumeExact();
        if (effWin > 0.0)
        {
            double zWinMid = detRes.FrontWindowZMm - 0.5 * effWin;
            var winTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zWinMid), Mat3D.Identity));
            var winBounds = detRes.IsRectangular
                ? BoundingBox3D.FromOrientedBox(winTransform, new Vec3D(0.5 * detRes.CrystalWidthMm + detRes.CasingThicknessMm, 0.5 * detRes.CrystalHeightMm + detRes.CasingThicknessMm, 0.5 * effWin))
                : BoundingBox3D.FromOrientedCylinder(detWorld, detRes.OuterRadiusMm, detRes.FrontWindowZMm - effWin, detRes.FrontWindowZMm);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "window",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Entrance window",
                ShapeKind: detRes.IsRectangular ? PartShapeKind.Box : detRes.IsWellType ? PartShapeKind.HollowCylinder : PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: detRes.IsRectangular ? null : detRes.OuterRadiusMm,
                    HeightMm: effWin,
                    Summary: PartDimensionsMetadata.FormatMm(effWin)),
                MaterialKey: det.WindowMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "WindowThicknessMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: winTransform,
                WorldBoundsMm: winBounds));
        }

        if (!detRes.UsesIndependentGeometry && !detRes.IsCoaxial && detRes.ReflectorThicknessMm > 0.0)
        {
            double zRefMid = 0.5 * (detRes.CrystalAxialLengthMm + detRes.ReflectorThicknessMm);
            var refTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zRefMid), Mat3D.Identity));
            var refBounds = BoundingBox3D.FromOrientedCylinder(detWorld, detRes.CrystalBoundingRadiusMm + detRes.ReflectorThicknessMm, -0.5 * detRes.CrystalAxialLengthMm, 0.5 * detRes.CrystalAxialLengthMm + detRes.ReflectorThicknessMm);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "reflector",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Front reflector",
                ShapeKind: PartShapeKind.CompositeAssembly,
                Dimensions: new PartDimensionsMetadata(true, WallThicknessMm: detRes.ReflectorThicknessMm, Summary: PartDimensionsMetadata.FormatMm(detRes.ReflectorThicknessMm)),
                MaterialKey: "MgO_Reflector",
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "ReflectorThicknessMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: refTransform,
                WorldBoundsMm: refBounds));
        }

        if (detRes.OpticalWindowThicknessMm > 0.0)
        {
            double zOptTop = -0.5 * detRes.CrystalAxialLengthMm;
            double zOptBot = zOptTop - detRes.OpticalWindowThicknessMm;
            var optTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (zOptBot + zOptTop)), Mat3D.Identity));
            var optBounds = BoundingBox3D.FromOrientedCylinder(detWorld, detRes.CrystalBoundingRadiusMm + detRes.ReflectorThicknessMm, zOptBot, zOptTop);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "optical",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Optical window",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: detRes.CrystalBoundingRadiusMm + detRes.ReflectorThicknessMm, HeightMm: detRes.OpticalWindowThicknessMm, Summary: PartDimensionsMetadata.FormatMm(detRes.OpticalWindowThicknessMm)),
                MaterialKey: det.Scintillator?.OpticalWindowMaterialKey ?? "G4_Pyrex_Glass",
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "OpticalWindowThicknessMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: optTransform,
                WorldBoundsMm: optBounds));
        }

        if (detRes.PmtLengthMm > 0.0)
        {
            double zPmtTop = -0.5 * detRes.CrystalAxialLengthMm - detRes.OpticalWindowThicknessMm;
            double zPmtBot = zPmtTop - detRes.PmtLengthMm;
            var pmtTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (zPmtBot + zPmtTop)), Mat3D.Identity));
            var pmtBounds = BoundingBox3D.FromOrientedCylinder(detWorld, detRes.CrystalBoundingRadiusMm + detRes.ReflectorThicknessMm, zPmtBot, zPmtTop);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "pmt",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "PMT base",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: detRes.CrystalBoundingRadiusMm + detRes.ReflectorThicknessMm, HeightMm: detRes.PmtLengthMm, Summary: $"Length {PartDimensionsMetadata.FormatMm(detRes.PmtLengthMm)}"),
                MaterialKey: "PMT_Dynode_Mat",
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "PmtLengthMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: pmtTransform,
                WorldBoundsMm: pmtBounds));
        }

        if (detRes.IsWellType && det.Well is { } well)
        {
            double zWellTop = 0.5 * detRes.CrystalAxialLengthMm;
            double zWellBot = zWellTop - detRes.EffectiveWellDepthMm;
            var wellTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (zWellBot + zWellTop)), Mat3D.Identity));
            var wellBounds = BoundingBox3D.FromOrientedCylinder(detWorld, detRes.EffectiveWellRadiusMm + well.LinerThicknessMm, zWellBot - well.LinerThicknessMm, detRes.FrontWindowZMm);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "well",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: well.LinerThicknessMm > 0.0,
                IsSensitiveVolume: false,
                DisplayName: "Sample well",
                ShapeKind: PartShapeKind.HollowCylinder,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    InnerRadiusMm: detRes.EffectiveWellRadiusMm,
                    OuterRadiusMm: detRes.EffectiveWellRadiusMm + well.LinerThicknessMm,
                    HeightMm: detRes.EffectiveWellDepthMm,
                    WallThicknessMm: well.LinerThicknessMm,
                    Summary: $"Ø{2.0 * detRes.EffectiveWellRadiusMm:G8} mm · depth {PartDimensionsMetadata.FormatMm(detRes.EffectiveWellDepthMm)}"),
                MaterialKey: well.LinerMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "WellRadiusMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: wellTransform,
                WorldBoundsMm: wellBounds));
        }

        if (detRes.IsCoaxial && det.Coaxial is { } coax && detRes.Coaxial is { } coaxRes)
        {
            double zRear = -0.5 * detRes.CrystalAxialLengthMm;
            double zBoreTop = zRear + coax.CoreDepthMm;
            var boreTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (zRear + zBoreTop)), Mat3D.Identity));
            var boreBounds = BoundingBox3D.FromOrientedCylinder(detWorld, coax.CoreRadiusMm, zRear, zBoreTop);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "bore",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Rear bore",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: coax.CoreRadiusMm,
                    HeightMm: coax.CoreDepthMm,
                    Summary: $"Ø{2.0 * coax.CoreRadiusMm:G8} mm · depth {PartDimensionsMetadata.FormatMm(coax.CoreDepthMm)}"),
                MaterialKey: "G4_Galactic",
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "CoaxialCoreRadiusMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: boreTransform,
                WorldBoundsMm: boreBounds));

            if (coax.OuterDeadLayerMm > 0.0)
            {
                var outerTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (detRes.CrystalAxialLengthMm + coax.OuterDeadLayerMm)), Mat3D.Identity));
                var outerBounds = BoundingBox3D.FromOrientedCylinder(detWorld, coaxRes.OuterRadiusMm, zRear, coaxRes.OuterCrystalTopMm);
                parts.Add(new SemanticPartDescriptor(
                    PartKey: "outer",
                    ParentAssemblyKey: "detector",
                    ElementKind: SceneElementKind.PhysicalVolume,
                    HasPhysicalSolid: true,
                    IsSensitiveVolume: false,
                    DisplayName: "Front dead layer",
                    ShapeKind: PartShapeKind.BulletizedCoaxial,
                    Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: coaxRes.OuterRadiusMm, WallThicknessMm: coax.OuterDeadLayerMm, Summary: PartDimensionsMetadata.FormatMm(coax.OuterDeadLayerMm)),
                    MaterialKey: det.MaterialKey,
                    SetupTarget: new SetupFieldTarget(SetupSection.Detector, "CoaxialOuterDeadLayerMm"),
                    ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                    WorldTransform: outerTransform,
                    WorldBoundsMm: outerBounds));
            }
        }

        if (detRes.UsesIndependentGeometry && det.FrontDeadLayerMm > 0.0)
        {
            double zDeadMid = 0.5 * (detRes.CrystalAxialLengthMm - det.FrontDeadLayerMm);
            var deadTransform = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zDeadMid), Mat3D.Identity));
            var deadBounds = detRes.IsRectangular
                ? BoundingBox3D.FromOrientedBox(deadTransform, new Vec3D(0.5 * det.WidthMm, 0.5 * det.HeightMm, 0.5 * det.FrontDeadLayerMm))
                : BoundingBox3D.FromOrientedCylinder(detWorld, det.RadiusMm, 0.5 * detRes.CrystalAxialLengthMm - det.FrontDeadLayerMm, 0.5 * detRes.CrystalAxialLengthMm);
            parts.Add(new SemanticPartDescriptor(
                PartKey: "dead",
                ParentAssemblyKey: "detector",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Front dead layer",
                ShapeKind: detRes.IsRectangular ? PartShapeKind.Box : PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, WallThicknessMm: det.FrontDeadLayerMm, HeightMm: det.FrontDeadLayerMm, Summary: PartDimensionsMetadata.FormatMm(det.FrontDeadLayerMm)),
                MaterialKey: det.MaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Detector, "FrontDeadLayerMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: deadTransform,
                WorldBoundsMm: deadBounds));
        }

        // 4. Environment assemblies & volumes
        AddEnvironmentParts(parts, env, envRes, inspectorCustomObjects);

        return (parts.ToImmutable(), sourceMarker);
    }

    private static (SourceEmissionMarker Marker, ImmutableArray<SemanticPartDescriptor> Parts) BuildSourcePartsAndMarker(
        DetectorGeometryInput det,
        ResolvedDetectorDimensions detRes,
        SourceGeometryInput src,
        ResolvedSourceDimensions srcRes,
        string sourceLabel)
    {
        var parts = ImmutableArray.CreateBuilder<SemanticPartDescriptor>();
        var detWorld = detRes.WorldTransform;
        var srcLocalRot = Mat3D.FromYThenZDeg(src.TiltThetaDeg, src.AzimuthPhiDeg);

        if (srcRes.Geometry == "cylinder_vial" && src.Vial is { } vial)
        {
            double hVial = srcRes.VialHeightMm;
            double rVial = srcRes.VialRadiusMm;
            double wall = srcRes.WallMm;
            double fillH = EffectiveDimensionGuard.ConsumeResolvedVialFillHeightMm(srcRes);
            double rMatrix = srcRes.VialMatrixRadiusMm;
            double zCenterLocal = srcRes.SourceBaseZLocalMm + 0.5 * hVial;

            var vialLocal = new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, zCenterLocal), srcLocalRot);
            var vialWorld = RigidTransform3D.Compose(detWorld, vialLocal);
            var vialBounds = BoundingBox3D.FromOrientedCylinder(vialWorld, rVial, -0.5 * hVial, 0.5 * hVial);

            parts.Add(new SemanticPartDescriptor(
                PartKey: "source",
                ParentAssemblyKey: null,
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Vial",
                ShapeKind: PartShapeKind.HollowCylinder,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: rVial,
                    InnerRadiusMm: rMatrix,
                    HeightMm: hVial,
                    WallThicknessMm: wall,
                    Summary: $"Ø{2.0 * rVial:G8} mm × {PartDimensionsMetadata.FormatMm(hVial)} · wall {PartDimensionsMetadata.FormatMm(wall)}"),
                MaterialKey: vial.ContainerWallMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "VialDiameterMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: vialWorld,
                WorldBoundsMm: vialBounds));

            double zMatrixRel = -0.5 * hVial + wall + 0.5 * fillH;
            var matrixWorld = RigidTransform3D.Compose(vialWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zMatrixRel), Mat3D.Identity));
            var matrixBounds = BoundingBox3D.FromOrientedCylinder(matrixWorld, rMatrix, -0.5 * fillH, 0.5 * fillH);

            parts.Add(new SemanticPartDescriptor(
                PartKey: "matrix",
                ParentAssemblyKey: "source",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: $"{sourceLabel} · sample",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: rMatrix,
                    HeightMm: fillH,
                    Summary: $"Fill {PartDimensionsMetadata.FormatMm(fillH)}"),
                MaterialKey: vial.MatrixMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "VialFillVolumeMl"),
                ReferenceFrame: CoordinateFrame.SourceLocalMm,
                WorldTransform: matrixWorld,
                WorldBoundsMm: matrixBounds));

            var marker = new SourceEmissionMarker(
                PartKey: "matrix",
                RegionKind: SourceEmissionRegionKind.VolumetricCylinder,
                HasPhysicalSolid: true,
                IsZeroThicknessPlane: false,
                Frame: CoordinateFrame.WorldRightHandedZUpMm,
                CenterWorldMm: matrixWorld.TranslationMm.NormalizeZero(),
                NormalWorld: matrixWorld.TransformDirection(Vec3D.UnitZ).Normalized(),
                RadiusMm: rMatrix,
                InnerRadiusMm: 0.0,
                AxialExtentMm: fillH,
                DistanceFromSourceFrontMm: wall,
                IsInverted: false,
                SourceAssemblyWorldTransform: vialWorld,
                EmissionLocalToWorldTransform: matrixWorld);

            return (marker, parts.ToImmutable());
        }

        if (srcRes.Geometry == "marinelli" && src.Marinelli is { } mar)
        {
            double zCavCeil = detRes.FrontWindowZMm + src.StandoffDistanceMm + src.DetectorLocalOffsetMm.Z;
            double zMarBot = zCavCeil - srcRes.MarinelliWellDepthMm;
            double zMarTop = zMarBot + srcRes.MarinelliTotalHeightMm;
            double zMarCenter = 0.5 * (zMarBot + zMarTop);
            double fillH = srcRes.EffectiveMarinelliFillHeight.ConsumeExact();

            var marLocal = new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, zMarCenter), srcLocalRot);
            var marWorld = RigidTransform3D.Compose(detWorld, marLocal);
            var marBounds = BoundingBox3D.FromOrientedCylinder(marWorld, srcRes.MarinelliOuterRadiusMm, -0.5 * srcRes.MarinelliTotalHeightMm, 0.5 * srcRes.MarinelliTotalHeightMm);

            parts.Add(new SemanticPartDescriptor(
                PartKey: "source",
                ParentAssemblyKey: null,
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Marinelli",
                ShapeKind: PartShapeKind.AnnularBeaker,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: srcRes.MarinelliOuterRadiusMm,
                    InnerRadiusMm: srcRes.MarinelliCavityRadiusMm,
                    HeightMm: srcRes.MarinelliTotalHeightMm,
                    WallThicknessMm: srcRes.WallMm,
                    Summary: $"Ø{2.0 * srcRes.MarinelliOuterRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(srcRes.MarinelliTotalHeightMm)} · wall {PartDimensionsMetadata.FormatMm(srcRes.WallMm)}"),
                MaterialKey: mar.ContainerWallMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "MarinelliVolumeMl"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: marWorld,
                WorldBoundsMm: marBounds));

            double rAnnIn = srcRes.MarinelliCavityRadiusMm + srcRes.WallMm;
            double rAnnOut = srcRes.MarinelliOuterRadiusMm - srcRes.WallMm;
            double zMatBotRel = -0.5 * srcRes.MarinelliTotalHeightMm + srcRes.WallMm;
            double zMatCenterRel = zMatBotRel + 0.5 * fillH;
            var matWorld = RigidTransform3D.Compose(marWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zMatCenterRel), Mat3D.Identity));
            var matBounds = BoundingBox3D.FromOrientedCylinder(marWorld, rAnnOut, zMatBotRel, zMatBotRel + fillH);

            parts.Add(new SemanticPartDescriptor(
                PartKey: "matrix",
                ParentAssemblyKey: "source",
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: $"{sourceLabel} · sample",
                ShapeKind: PartShapeKind.AnnularBeaker,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: rAnnOut,
                    InnerRadiusMm: rAnnIn,
                    HeightMm: fillH,
                    Summary: $"Fill {PartDimensionsMetadata.FormatMm(fillH)}"),
                MaterialKey: mar.MatrixMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "MarinelliVolumeMl"),
                ReferenceFrame: CoordinateFrame.SourceLocalMm,
                WorldTransform: matWorld,
                WorldBoundsMm: matBounds));

            var marker = new SourceEmissionMarker(
                PartKey: "matrix",
                RegionKind: SourceEmissionRegionKind.VolumetricMarinelli,
                HasPhysicalSolid: true,
                IsZeroThicknessPlane: false,
                Frame: CoordinateFrame.WorldRightHandedZUpMm,
                CenterWorldMm: matWorld.TranslationMm.NormalizeZero(),
                NormalWorld: marWorld.TransformDirection(Vec3D.UnitZ).Normalized(),
                RadiusMm: rAnnOut,
                InnerRadiusMm: rAnnIn,
                AxialExtentMm: srcRes.MarinelliAnnularFillHeightMm + srcRes.MarinelliTopFillHeightMm,
                DistanceFromSourceFrontMm: srcRes.WallMm,
                IsInverted: false,
                SourceAssemblyWorldTransform: marWorld,
                EmissionLocalToWorldTransform: matWorld,
                AnnularHeightMm: srcRes.MarinelliAnnularFillHeightMm,
                TopDiskHeightMm: srcRes.MarinelliTopFillHeightMm);

            return (marker, parts.ToImmutable());
        }

        if (!srcRes.EncapsulationEnabled || src.Encapsulation is not { Enabled: true } enc)
        {
            var diskLocal = new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, srcRes.SourceBaseZLocalMm), srcLocalRot);
            var diskWorld = RigidTransform3D.Compose(detWorld, diskLocal);
            var diskBounds = BoundingBox3D.FromOrientedCylinder(diskWorld, srcRes.DiskRadiusMm, 0.0, 0.0);

            parts.Add(new SemanticPartDescriptor(
                PartKey: "source",
                ParentAssemblyKey: null,
                ElementKind: SceneElementKind.ZeroThicknessAnnotation,
                HasPhysicalSolid: false,
                IsSensitiveVolume: false,
                DisplayName: $"{sourceLabel} · emission disc",
                ShapeKind: PartShapeKind.PlanarDisk,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: srcRes.DiskRadiusMm,
                    HeightMm: 0.0,
                    Summary: $"Ø{2.0 * srcRes.DiskRadiusMm:G8} mm · zero thickness"),
                MaterialKey: string.Empty,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "SourceDiskRadiusMm"),
                ReferenceFrame: CoordinateFrame.DetectorLocalMm,
                WorldTransform: diskWorld,
                WorldBoundsMm: diskBounds));

            var marker = new SourceEmissionMarker(
                PartKey: "source",
                RegionKind: SourceEmissionRegionKind.PlanarDisk,
                HasPhysicalSolid: false,
                IsZeroThicknessPlane: true,
                Frame: CoordinateFrame.WorldRightHandedZUpMm,
                CenterWorldMm: diskWorld.TranslationMm.NormalizeZero(),
                NormalWorld: diskWorld.TransformDirection(Vec3D.UnitZ).Normalized(),
                RadiusMm: srcRes.DiskRadiusMm,
                InnerRadiusMm: 0.0,
                AxialExtentMm: 0.0,
                DistanceFromSourceFrontMm: 0.0,
                IsInverted: false,
                SourceAssemblyWorldTransform: diskWorld,
                EmissionLocalToWorldTransform: diskWorld);

            return (marker, parts.ToImmutable());
        }

        // Encapsulated source (composite foil stack or standard capsule)
        // Matches DetectorConstruction.cc:1797-1808 and PrimaryGeneratorAction.cc:328-338:
        // R_enc = Rz(srcPhi) * Ry(srcTheta) * (inverted ? Ry(180deg) : I)
        var encLocalRot = enc.Inverted
            ? Mat3D.Multiply(srcLocalRot, Mat3D.RotateY(Math.PI))
            : srcLocalRot;
        double zEncCenter = srcRes.SourceBaseZLocalMm + 0.5 * srcRes.BodyThicknessMm;
        var encLocal = new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, zEncCenter), encLocalRot);
        var encWorld = RigidTransform3D.Compose(detWorld, encLocal);
        var encBounds = BoundingBox3D.FromOrientedCylinder(encWorld, srcRes.BodyRadiusMm, -0.5 * srcRes.BodyThicknessMm, 0.5 * srcRes.BodyThicknessMm);

        parts.Add(new SemanticPartDescriptor(
            PartKey: "source",
            ParentAssemblyKey: null,
            ElementKind: SceneElementKind.Assembly,
            HasPhysicalSolid: true,
            IsSensitiveVolume: false,
            DisplayName: sourceLabel + (enc.IsCompositeFoil ? " · foil disc" : " · capsule"),
            ShapeKind: PartShapeKind.Cylinder,
            Dimensions: new PartDimensionsMetadata(
                true,
                OuterRadiusMm: srcRes.BodyRadiusMm,
                HeightMm: srcRes.BodyThicknessMm,
                Summary: $"Ø{2.0 * srcRes.BodyRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(srcRes.BodyThicknessMm)}"),
            MaterialKey: enc.IsCompositeFoil ? "Composite foil" : enc.BodyMaterialKey,
            SetupTarget: new SetupFieldTarget(SetupSection.Source, enc.IsCompositeFoil ? "SelectedEncapsulationPresetIndex" : "EncapsulationBodyDiameterMm"),
            ReferenceFrame: CoordinateFrame.DetectorLocalMm,
            WorldTransform: encWorld,
            WorldBoundsMm: encBounds));

        if (enc.IsCompositeFoil)
        {
            double upperZ = 0.5 * srcRes.BodyThicknessMm;
            foreach (var layer in enc.FoilLayers)
            {
                double lowerZ = upperZ - layer.ThicknessMm;
                double midZ = 0.5 * (lowerZ + upperZ);
                var layerWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, midZ), Mat3D.Identity));
                var layerBounds = BoundingBox3D.FromOrientedCylinder(encWorld, srcRes.BodyRadiusMm, lowerZ, upperZ);
                parts.Add(new SemanticPartDescriptor(
                    PartKey: "foil/" + layer.MaterialKey,
                    ParentAssemblyKey: "source",
                    ElementKind: SceneElementKind.PhysicalVolume,
                    HasPhysicalSolid: true,
                    IsSensitiveVolume: false,
                    DisplayName: layer.Name,
                    ShapeKind: PartShapeKind.Cylinder,
                    Dimensions: new PartDimensionsMetadata(
                        true,
                        OuterRadiusMm: srcRes.BodyRadiusMm,
                        HeightMm: layer.ThicknessMm,
                        Summary: $"{PartDimensionsMetadata.FormatMm(layer.ThicknessMm)} thick · Ø{2.0 * srcRes.BodyRadiusMm:G8} mm"),
                    MaterialKey: layer.MaterialKey,
                    SetupTarget: new SetupFieldTarget(SetupSection.Source, "SelectedEncapsulationPresetIndex"),
                    ReferenceFrame: CoordinateFrame.SourceLocalMm,
                    WorldTransform: layerWorld,
                    WorldBoundsMm: layerBounds));
                upperZ = lowerZ;
            }

            // Active plane lies strictly at z = -tBody/2 + activePlaneFromFrontMm in the envelope's local frame.
            // When enc.Inverted is true, encWorld already includes Ry(180deg), placing the plane at
            // (tBody - activePlaneFromFrontMm) = 0.0904 mm from the detector-facing front face and flipping its normal.
            double activeZInEnvelope = -0.5 * srcRes.BodyThicknessMm + srcRes.ActivePlaneFromFrontMm;
            var activeWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, activeZInEnvelope), Mat3D.Identity));
            var activeBounds = BoundingBox3D.FromOrientedCylinder(activeWorld, srcRes.ActiveRadiusMm, 0.0, 0.0);

            parts.Add(new SemanticPartDescriptor(
                PartKey: "active",
                ParentAssemblyKey: "source",
                ElementKind: SceneElementKind.ZeroThicknessAnnotation,
                HasPhysicalSolid: false,
                IsSensitiveVolume: false,
                DisplayName: "Emission plane",
                ShapeKind: PartShapeKind.PlanarDisk,
                Dimensions: new PartDimensionsMetadata(
                    true,
                    OuterRadiusMm: srcRes.ActiveRadiusMm,
                    HeightMm: 0.0,
                    Summary: $"Ø{2.0 * srcRes.ActiveRadiusMm:G8} mm · zero thickness"),
                MaterialKey: string.Empty,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "SelectedEncapsulationPresetIndex"),
                ReferenceFrame: CoordinateFrame.SourceLocalMm,
                WorldTransform: activeWorld,
                WorldBoundsMm: activeBounds));

            var foilMarker = new SourceEmissionMarker(
                PartKey: "active",
                RegionKind: SourceEmissionRegionKind.PlanarDisk,
                HasPhysicalSolid: false,
                IsZeroThicknessPlane: true,
                Frame: CoordinateFrame.WorldRightHandedZUpMm,
                CenterWorldMm: activeWorld.TranslationMm.NormalizeZero(),
                NormalWorld: activeWorld.TransformDirection(Vec3D.UnitZ).Normalized(),
                RadiusMm: srcRes.ActiveRadiusMm,
                InnerRadiusMm: 0.0,
                AxialExtentMm: 0.0,
                DistanceFromSourceFrontMm: srcRes.EffectiveEmissionOffsetFromFrontMm,
                IsInverted: enc.Inverted,
                SourceAssemblyWorldTransform: encWorld,
                EmissionLocalToWorldTransform: activeWorld);

            return (foilMarker, parts.ToImmutable());
        }

        // Standard capsule strata
        double tBody = srcRes.BodyThicknessMm;
        if (srcRes.WindowThicknessMm > 0.0)
        {
            double zWin = -0.5 * tBody + 0.5 * srcRes.WindowThicknessMm;
            var winWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zWin), Mat3D.Identity));
            parts.Add(new SemanticPartDescriptor(
                PartKey: "cover",
                ParentAssemblyKey: "source",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Capsule window",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: srcRes.InsertRadiusMm, HeightMm: srcRes.WindowThicknessMm, Summary: PartDimensionsMetadata.FormatMm(srcRes.WindowThicknessMm)),
                MaterialKey: enc.WindowMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "EncapsulationWindowThicknessMm"),
                ReferenceFrame: CoordinateFrame.SourceLocalMm,
                WorldTransform: winWorld,
                WorldBoundsMm: BoundingBox3D.FromOrientedCylinder(winWorld, srcRes.InsertRadiusMm, -0.5 * srcRes.WindowThicknessMm, 0.5 * srcRes.WindowThicknessMm)));
        }

        double zActive = -0.5 * tBody + srcRes.WindowThicknessMm + 0.5 * srcRes.ActiveThicknessMm;
        var capActiveWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zActive), Mat3D.Identity));
        var capActiveBounds = BoundingBox3D.FromOrientedCylinder(capActiveWorld, srcRes.ActiveRadiusMm, -0.5 * srcRes.ActiveThicknessMm, 0.5 * srcRes.ActiveThicknessMm);
        parts.Add(new SemanticPartDescriptor(
            PartKey: "active",
            ParentAssemblyKey: "source",
            ElementKind: SceneElementKind.PhysicalVolume,
            HasPhysicalSolid: true,
            IsSensitiveVolume: false,
            DisplayName: "Active deposit",
            ShapeKind: PartShapeKind.Cylinder,
            Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: srcRes.ActiveRadiusMm, HeightMm: srcRes.ActiveThicknessMm, Summary: $"Ø{2.0 * srcRes.ActiveRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(srcRes.ActiveThicknessMm)}"),
            MaterialKey: enc.PlugMaterialKey,
            SetupTarget: new SetupFieldTarget(SetupSection.Source, "EncapsulationActiveThicknessMm"),
            ReferenceFrame: CoordinateFrame.SourceLocalMm,
            WorldTransform: capActiveWorld,
            WorldBoundsMm: capActiveBounds));

        double plugH = tBody - srcRes.BackingThicknessMm - srcRes.WindowThicknessMm - srcRes.ActiveThicknessMm;
        if (plugH > 1e-8)
        {
            double zPlug = -0.5 * tBody + srcRes.WindowThicknessMm + srcRes.ActiveThicknessMm + 0.5 * plugH;
            var plugWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zPlug), Mat3D.Identity));
            parts.Add(new SemanticPartDescriptor(
                PartKey: "plug",
                ParentAssemblyKey: "source",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Capsule plug",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: srcRes.InsertRadiusMm, HeightMm: plugH, Summary: PartDimensionsMetadata.FormatMm(plugH)),
                MaterialKey: enc.PlugMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "SelectedEncapsulationPlugMaterialItem"),
                ReferenceFrame: CoordinateFrame.SourceLocalMm,
                WorldTransform: plugWorld,
                WorldBoundsMm: BoundingBox3D.FromOrientedCylinder(plugWorld, srcRes.InsertRadiusMm, -0.5 * plugH, 0.5 * plugH)));
        }

        if (srcRes.BackingThicknessMm > 0.0)
        {
            double zBack = 0.5 * tBody - 0.5 * srcRes.BackingThicknessMm;
            var backWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0.0, 0.0, zBack), Mat3D.Identity));
            parts.Add(new SemanticPartDescriptor(
                PartKey: "backing",
                ParentAssemblyKey: "source",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Capsule backing",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: srcRes.InsertRadiusMm, HeightMm: srcRes.BackingThicknessMm, Summary: PartDimensionsMetadata.FormatMm(srcRes.BackingThicknessMm)),
                MaterialKey: enc.BackingMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Source, "EncapsulationBackingThicknessMm"),
                ReferenceFrame: CoordinateFrame.SourceLocalMm,
                WorldTransform: backWorld,
                WorldBoundsMm: BoundingBox3D.FromOrientedCylinder(backWorld, srcRes.InsertRadiusMm, -0.5 * srcRes.BackingThicknessMm, 0.5 * srcRes.BackingThicknessMm)));
        }

        var capMarker = new SourceEmissionMarker(
            PartKey: "active",
            RegionKind: SourceEmissionRegionKind.VolumetricCapsuleCore,
            HasPhysicalSolid: true,
            IsZeroThicknessPlane: false,
            Frame: CoordinateFrame.WorldRightHandedZUpMm,
            CenterWorldMm: capActiveWorld.TranslationMm.NormalizeZero(),
            NormalWorld: capActiveWorld.TransformDirection(Vec3D.UnitZ).Normalized(),
            RadiusMm: srcRes.ActiveRadiusMm,
            InnerRadiusMm: 0.0,
            AxialExtentMm: srcRes.ActiveThicknessMm,
            DistanceFromSourceFrontMm: srcRes.EffectiveEmissionOffsetFromFrontMm,
            IsInverted: enc.Inverted,
            SourceAssemblyWorldTransform: encWorld,
            EmissionLocalToWorldTransform: capActiveWorld);

        return (capMarker, parts.ToImmutable());
    }

    private static void AddEnvironmentParts(
        ImmutableArray<SemanticPartDescriptor>.Builder parts,
        EnvironmentGeometryInput env,
        ResolvedEnvironmentDimensions e,
        ImmutableArray<CustomObjectInspectorEntry> inspectorCustomObjects)
    {
        if (env.IsShieldEnclosure && env.Shield is { } sh)
        {
            double r = e.CavityRadiusMm;
            double zMid = 0.5 * (e.CavityZBotMm + e.CavityZTopMm);
            var cavTransform = new RigidTransform3D(new Vec3D(0.0, 0.0, zMid), Mat3D.Identity);
            string? shieldParent = e.LeadThicknessMm > 0.0 ? "shield" : null;
            parts.Add(new SemanticPartDescriptor(
                PartKey: "cavity",
                ParentAssemblyKey: shieldParent,
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: false,
                IsSensitiveVolume: false,
                DisplayName: "Shield cavity",
                ShapeKind: PartShapeKind.Cylinder,
                Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: r, HeightMm: e.CavityHeightMm, Summary: $"Ø{2.0 * r:G8} mm × {PartDimensionsMetadata.FormatMm(e.CavityHeightMm)}"),
                MaterialKey: env.AtmosphereMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Environment, "EnvironmentCavityRadiusMm"),
                ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
                WorldTransform: cavTransform,
                WorldBoundsMm: new BoundingBox3D(new Vec3D(-r, -r, e.CavityZBotMm), new Vec3D(r, r, e.CavityZTopMm))));

            double tAccum = 0.0;
            void AddShell(string key, string name, double thickness, string material, string field)
            {
                if (thickness <= 0.0) return;
                double rIn = r + tAccum;
                tAccum += thickness;
                double rOut = r + tAccum;
                double zBot = e.CavityZBotMm - tAccum;
                double zTop = e.CavityZTopMm + tAccum;
                parts.Add(new SemanticPartDescriptor(
                    PartKey: key,
                    ParentAssemblyKey: key == "shield" ? null : shieldParent,
                    ElementKind: SceneElementKind.Assembly,
                    HasPhysicalSolid: true,
                    IsSensitiveVolume: false,
                    DisplayName: name,
                    ShapeKind: PartShapeKind.HollowCylinder,
                    Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: rOut, InnerRadiusMm: rIn, HeightMm: zTop - zBot, WallThicknessMm: thickness, Summary: PartDimensionsMetadata.FormatMm(thickness)),
                    MaterialKey: material,
                    SetupTarget: new SetupFieldTarget(SetupSection.Environment, field),
                    ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
                    WorldTransform: cavTransform,
                    WorldBoundsMm: new BoundingBox3D(new Vec3D(-rOut, -rOut, zBot), new Vec3D(rOut, rOut, zTop))));
            }

            AddShell("inner", "Inner liner", e.LinerCuMm, sh.CopperLinerMaterialKey, "EnvironmentCopperThicknessMm");
            AddShell("liner", "Intermediate liner", e.LinerSnMm, sh.TinLinerMaterialKey, "EnvironmentTinThicknessMm");
            AddShell("shield", "Shield", e.LeadThicknessMm, sh.ShieldMaterialKey, "EnvironmentLeadThicknessMm");
        }

        if (env.IsCountingRoom && env.CountingRoom is { } room)
        {
            double zTableMid = 0.5 * (e.TableZBotMm + e.TableZTopMm);
            double hx = 0.5 * e.TableLengthXMm;
            double hy = 0.5 * e.TableWidthYMm;
            parts.Add(new SemanticPartDescriptor(
                PartKey: "bench",
                ParentAssemblyKey: "room",
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Bench",
                ShapeKind: PartShapeKind.Box,
                Dimensions: new PartDimensionsMetadata(true, WidthMm: e.TableLengthXMm, DepthMm: e.TableWidthYMm, HeightMm: e.TableZTopMm - e.TableZBotMm,
                    Summary: $"{e.TableLengthXMm:G8} × {e.TableWidthYMm:G8} × {room.TableThicknessMm:G8} mm"),
                MaterialKey: room.TableMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Environment, "EnvironmentTableThicknessMm"),
                ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
                WorldTransform: new RigidTransform3D(new Vec3D(e.TableCenterXMm, 0.0, zTableMid), Mat3D.Identity),
                WorldBoundsMm: new BoundingBox3D(new Vec3D(e.TableCenterXMm - hx, -hy, e.TableZBotMm), new Vec3D(e.TableCenterXMm + hx, hy, e.TableZTopMm))));

            double outerXY = e.RoomWallDistanceMm + e.RoomWallThicknessMm;
            double zBot = e.RoomFloorZMm - e.RoomWallThicknessMm;
            double zTop = e.RoomCeilingZMm + e.RoomWallThicknessMm;
            parts.Add(new SemanticPartDescriptor(
                PartKey: "room",
                ParentAssemblyKey: null,
                ElementKind: SceneElementKind.Assembly,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: "Counting room",
                ShapeKind: PartShapeKind.HollowBox,
                Dimensions: new PartDimensionsMetadata(true, WidthMm: 2.0 * outerXY, DepthMm: 2.0 * outerXY, HeightMm: zTop - zBot, WallThicknessMm: e.RoomWallThicknessMm,
                    Summary: $"Wall at ±{e.RoomWallDistanceMm / 1000.0:G8} m · {PartDimensionsMetadata.FormatMm(e.RoomWallThicknessMm)} thick"),
                MaterialKey: room.WallMaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Environment, "EnvironmentRoomDistanceM"),
                ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
                WorldTransform: new RigidTransform3D(new Vec3D(0.0, 0.0, 0.5 * (zBot + zTop)), Mat3D.Identity),
                WorldBoundsMm: new BoundingBox3D(new Vec3D(-outerXY, -outerXY, zBot), new Vec3D(outerXY, outerXY, zTop))));
        }

        foreach (var entry in inspectorCustomObjects)
        {
            var g = entry.GeometryInput;
            bool hasBounds = CustomObjectGeometry.TryComputeWorldBounds(in g, out var bounds);
            var transform = CustomObjectGeometry.BuildTransform(g);
            PartShapeKind shapeKind = g.NormalizedShape switch
            {
                EnvironmentObjectShapes.Cylinder => PartShapeKind.Cylinder,
                EnvironmentObjectShapes.Tube => PartShapeKind.HollowCylinder,
                EnvironmentObjectShapes.Cone => PartShapeKind.Cone,
                EnvironmentObjectShapes.Sphere => PartShapeKind.Sphere,
                EnvironmentObjectShapes.Box => PartShapeKind.Box,
                EnvironmentObjectShapes.HollowBox => PartShapeKind.HollowBox,
                _ => PartShapeKind.Unknown
            };
            PartDimensionsMetadata dims = g.NormalizedShape switch
            {
                EnvironmentObjectShapes.Box => new(true, WidthMm: g.SizeXMm, DepthMm: g.SizeYMm, HeightMm: g.SizeZMm,
                    Summary: $"{g.SizeXMm:G8} × {g.SizeYMm:G8} × {g.SizeZMm:G8} mm"),
                EnvironmentObjectShapes.HollowBox => new(true, WidthMm: g.OuterSizeXMm, DepthMm: g.OuterSizeYMm, HeightMm: g.OuterSizeZMm, WallThicknessMm: g.WallThicknessMm,
                    Summary: $"Outer {g.OuterSizeXMm:G8} × {g.OuterSizeYMm:G8} × {g.OuterSizeZMm:G8} mm · wall {PartDimensionsMetadata.FormatMm(g.WallThicknessMm)} ({g.NormalizedOpenEnds})"),
                EnvironmentObjectShapes.Cylinder => new(true, OuterRadiusMm: g.RadiusMm, HeightMm: g.HeightMm, StartPhiDeg: g.StartPhiDeg, DeltaPhiDeg: g.DeltaPhiDeg,
                    Summary: $"R {g.RadiusMm:G8} × H {g.HeightMm:G8} mm"),
                EnvironmentObjectShapes.Tube => new(true, InnerRadiusMm: g.InnerRadiusMm, OuterRadiusMm: g.OuterRadiusMm, HeightMm: g.HeightMm, StartPhiDeg: g.StartPhiDeg, DeltaPhiDeg: g.DeltaPhiDeg,
                    Summary: $"R {g.InnerRadiusMm:G8}/{g.OuterRadiusMm:G8} × H {g.HeightMm:G8} mm"),
                EnvironmentObjectShapes.Cone => new(true, InnerRadiusMm: Math.Min(g.InnerRadiusBottomMm, g.InnerRadiusTopMm), OuterRadiusMm: Math.Max(g.OuterRadiusBottomMm, g.OuterRadiusTopMm), HeightMm: g.HeightMm, StartPhiDeg: g.StartPhiDeg, DeltaPhiDeg: g.DeltaPhiDeg,
                    Summary: $"R {g.InnerRadiusBottomMm:G8}/{g.OuterRadiusBottomMm:G8} to {g.InnerRadiusTopMm:G8}/{g.OuterRadiusTopMm:G8} · H {PartDimensionsMetadata.FormatMm(g.HeightMm)}"),
                EnvironmentObjectShapes.Sphere => new(true, InnerRadiusMm: g.InnerRadiusMm, OuterRadiusMm: g.OuterRadiusMm, StartPhiDeg: g.StartPhiDeg, DeltaPhiDeg: g.DeltaPhiDeg,
                    Summary: $"R {g.InnerRadiusMm:G8}/{g.OuterRadiusMm:G8} mm"),
                _ => new(false, Summary: "Unknown shape")
            };

            parts.Add(new SemanticPartDescriptor(
                PartKey: "object/" + entry.ObjectId,
                ParentAssemblyKey: null,
                ElementKind: SceneElementKind.PhysicalVolume,
                HasPhysicalSolid: true,
                IsSensitiveVolume: false,
                DisplayName: entry.DisplayName,
                ShapeKind: shapeKind,
                Dimensions: dims,
                MaterialKey: entry.MaterialKey,
                SetupTarget: new SetupFieldTarget(SetupSection.Environment, "SelectedCustomObject.XMm", entry.ObjectId),
                ReferenceFrame: CoordinateFrame.WorldRightHandedZUpMm,
                WorldTransform: transform,
                WorldBoundsMm: hasBounds ? bounds : BoundingBox3D.Empty,
                IsEnabled: entry.IsEnabled,
                IsValid: entry.IsRenderable,
                CustomObjectId: entry.ObjectId));
        }
    }
}
