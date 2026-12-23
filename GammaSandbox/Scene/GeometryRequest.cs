using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

public enum GeometryRequestValidity
{
    Valid,
    Invalid
}

/// <summary>
/// Wrapper marking a physical dimension in millimetres as already resolved with native floor/ceiling rules.
/// Prevents downstream UI helpers from applying a second clamp (such as the legacy 1.0 mm vial clamp).
/// </summary>
public readonly record struct EffectiveLengthMm(double ValueMm, bool IsResolved = true)
{
    public double ConsumeExact()
    {
        if (!IsResolved)
            throw new InvalidOperationException("Length must be resolved through SceneNormalization before display consumption.");
        if (!double.IsFinite(ValueMm) || ValueMm < 0.0)
            throw new ArgumentOutOfRangeException(nameof(ValueMm), "Resolved length must be finite and non-negative.");
        return ValueMm;
    }

    public override string ToString() => $"{ValueMm:G17} mm";
}

public static class EffectiveDimensionGuard
{
    public const double NativeVialFillFloorMm = 0.5;
    public const double NativeMarinelliFillFloorMm = 1.0;

    /// <summary>
    /// Consumes a pre-resolved vial fill height verbatim without re-clamping to a legacy UI minimum.
    /// </summary>
    public static double ConsumeResolvedVialFillHeightMm(ResolvedSourceDimensions dimensions)
    {
        ArgumentNullException.ThrowIfNull(dimensions);
        return dimensions.EffectiveVialFillHeight.ConsumeExact();
    }

    /// <summary>
    /// Resolves raw vial fill height once using the native DetectorConstruction.cc rule:
    /// min(vialHeight - 2 * wall, max(0.5 mm, fillHeightMm)).
    /// </summary>
    public static EffectiveLengthMm ResolveVialFillHeightOnce(double requestedFillHeightMm, double vialHeightMm, double wallMm)
    {
        double available = Math.Max(0.0, vialHeightMm - 2.0 * wallMm);
        double resolved = Math.Min(available, Math.Max(NativeVialFillFloorMm, requestedFillHeightMm));
        return new EffectiveLengthMm(CanonicalByteWriter.NormalizeSignedZero(resolved), IsResolved: true);
    }

    /// <summary>
    /// Resolves the -1 entrance-window sentinel once using the native DetectorConstruction.cc rule:
    /// window_thickness_mm == -1 inherits max(0, casing_thickness_mm); explicit 0 stays 0 on
    /// non-coaxial detectors and clamps to 0.1 mm on coaxial cryostats.
    /// </summary>
    public static (bool UsedSentinel, double ResolvedMm, EffectiveLengthMm EffectiveMm) ResolveEntranceWindowOnce(
        double requestedWindowThicknessMm,
        double casingThicknessMm,
        bool isCoaxial)
    {
        bool usedSentinel = requestedWindowThicknessMm < 0.0 && Math.Abs(requestedWindowThicknessMm + 1.0) <= 1e-12;
        double safeCasing = Math.Max(0.0, casingThicknessMm);
        double resolved = usedSentinel ? safeCasing : Math.Max(0.0, requestedWindowThicknessMm);
        double effective = isCoaxial ? Math.Max(0.1, resolved) : resolved;
        return (
            usedSentinel,
            CanonicalByteWriter.NormalizeSignedZero(resolved),
            new EffectiveLengthMm(CanonicalByteWriter.NormalizeSignedZero(effective), IsResolved: true));
    }
}

public sealed record WellGeometryInput(
    double RadiusMm,
    double DepthMm,
    double LinerThicknessMm,
    string LinerMaterialKey);

public sealed record CoaxialGeometryInput(
    double CoreRadiusMm,
    double CoreDepthMm,
    double OuterDeadLayerMm,
    double InnerDeadLayerMm,
    double BulletRadiusMm,
    double BoreTipRadiusMm,
    double ContactPinRadiusMm,
    double ContactPinLengthMm,
    double CopperCupThicknessMm,
    double CopperCupLengthMm,
    double CopperCupBottomMm);

public sealed record ScintillatorGeometryInput(
    double OpticalWindowThicknessMm,
    string OpticalWindowMaterialKey,
    bool EnablePmtBackscatter,
    double PmtLengthMm,
    double PmtDensityGcm3);

public sealed record DetectorGeometryInput(
    string Topology,
    string CrystalShape,
    bool UseIndependentGeometry,
    bool UseMaterialDensityOverride,
    bool UseExpandedCoaxial,
    string MaterialKey,
    double DensityGcm3,
    double RadiusMm,
    double LengthMm,
    double WidthMm,
    double HeightMm,
    double ThicknessMm,
    double FrontDeadLayerMm,
    double SideDeadLayerMm,
    double RearDeadLayerMm,
    double ReflectorThicknessMm,
    double CasingThicknessMm,
    double RequestedWindowThicknessMm,
    bool UsedWindowSentinel,
    double EffectiveWindowThicknessMm,
    string WindowMaterialKey,
    double LightGuideThicknessMm,
    Vec3D WorldPositionMm,
    double TiltThetaDeg,
    double AzimuthPhiDeg,
    WellGeometryInput? Well,
    CoaxialGeometryInput? Coaxial,
    ScintillatorGeometryInput? Scintillator);

public sealed record FoilLayerInput(
    string Name,
    string MaterialKey,
    double ThicknessMm,
    double DensityGcm3);

public sealed record EncapsulationGeometryInput(
    bool Enabled,
    string PresetId,
    bool Inverted,
    bool IsCompositeFoil,
    string BodyMaterialKey,
    double BodyDiameterMm,
    double BodyThicknessMm,
    double WellDiameterMm,
    double WindowThicknessMm,
    string WindowMaterialKey,
    string PlugMaterialKey,
    double ActiveDiameterMm,
    double ActiveThicknessMm,
    string BackingMaterialKey,
    double BackingThicknessMm,
    ImmutableArray<FoilLayerInput> FoilLayers,
    double ActivePlaneFromFrontMm);

public sealed record VialGeometryInput(
    double OuterRadiusMm,
    double HeightMm,
    double FillHeightMm,
    double ContainerWallMm,
    string ContainerWallMaterialKey,
    string MatrixMaterialKey,
    double MatrixDensityGcm3);

public sealed record MarinelliGeometryInput(
    double OuterRadiusMm,
    double TotalHeightMm,
    double WellDepthMm,
    double AnnularGapMm,
    double FillHeightMm,
    double ContainerWallMm,
    string ContainerWallMaterialKey,
    string MatrixMaterialKey,
    double MatrixDensityGcm3);

public sealed record SourceGeometryInput(
    string Geometry,
    bool InWell,
    double StandoffDistanceMm,
    double DiskRadiusMm,
    Vec3D DetectorLocalOffsetMm,
    double TiltThetaDeg,
    double AzimuthPhiDeg,
    VialGeometryInput? Vial,
    MarinelliGeometryInput? Marinelli,
    EncapsulationGeometryInput? Encapsulation);

public sealed record ShieldGeometryInput(
    string ShieldMaterialKey,
    string TinLinerMaterialKey,
    string CopperLinerMaterialKey,
    double LeadThicknessMm,
    double TinThicknessMm,
    double CopperThicknessMm,
    double CavityRadiusMm,
    double CavityHeightMm);

public sealed record CountingRoomGeometryInput(
    string TableMaterialKey,
    string WallMaterialKey,
    double TableThicknessMm,
    double TableWidthMm,
    double TableHeightMm,
    double RoomDistanceM,
    double CeilingHeightM,
    double WallThicknessMm);

/// <summary>
/// Physical definition of one enabled custom environment object.
/// Cosmetic fields (DisplayName, ColorHex) are excluded from physical hashing.
/// </summary>
public sealed record CustomObjectGeometryInput(
    string ObjectId,
    bool IsAccessoryObject,
    string NormalizedShape,
    string MaterialKey,
    double RadiusMm,
    double InnerRadiusMm,
    double OuterRadiusMm,
    double HeightMm,
    double StartPhiDeg,
    double DeltaPhiDeg,
    double InnerRadiusBottomMm,
    double OuterRadiusBottomMm,
    double InnerRadiusTopMm,
    double OuterRadiusTopMm,
    double SizeXMm,
    double SizeYMm,
    double SizeZMm,
    double OuterSizeXMm,
    double OuterSizeYMm,
    double OuterSizeZMm,
    double WallThicknessMm,
    string NormalizedOpenEnds,
    Vec3D WorldPositionMm,
    double RotXDeg,
    double RotYDeg,
    double RotZDeg);

/// <summary>
/// Non-physical inspector metadata for custom objects (including disabled/invalid entries and cosmetic names).
/// Excluded from GeometryRequestDigest.
/// </summary>
public sealed record CustomObjectInspectorEntry(
    string ObjectId,
    string DisplayName,
    bool IsEnabled,
    bool IsRenderable,
    bool IsPresetObject,
    bool IsAccessoryObject,
    string NormalizedShape,
    string MaterialKey,
    CustomObjectGeometryInput GeometryInput);

public sealed record MaterialElementInput(
    string Symbol,
    double NormalizedMassFraction);

public sealed record CustomMaterialInput(
    string Id,
    string Name,
    double DensityGcm3,
    ImmutableArray<MaterialElementInput> Elements);

public sealed record EnvironmentGeometryInput(
    string CanonicalAtmosphere,
    string AtmosphereMaterialKey,
    bool IsShieldEnclosure,
    bool IsCountingRoom,
    ShieldGeometryInput? Shield,
    CountingRoomGeometryInput? CountingRoom,
    ImmutableArray<CustomObjectGeometryInput> EnabledCustomObjects);

/// <summary>
/// Complete canonical physical geometry input. Deterministic SHA-256 hashing of this record
/// produces GeometryRequestDigest.
/// </summary>
public sealed record CanonicalGeometryInput(
    DetectorGeometryInput Detector,
    SourceGeometryInput Source,
    EnvironmentGeometryInput Environment,
    ImmutableArray<CustomMaterialInput> CustomMaterials)
{
    public GeometryRequestDigest ComputeDigest()
    {
        using var w = new CanonicalByteWriter("GEOMETRY_REQUEST", SceneContractVersions.CanonicalGeometrySchemaVersion);
        WriteDetector(w, Detector);
        WriteSource(w, Source);
        WriteEnvironment(w, Environment);
        WriteCustomMaterials(w, CustomMaterials);
        return new GeometryRequestDigest(SceneContractVersions.CanonicalGeometrySchemaVersion, w.ComputeSha256Hex());
    }

    private static void WriteDetector(CanonicalByteWriter w, DetectorGeometryInput d)
    {
        w.WriteString(d.Topology);
        w.WriteString(d.CrystalShape);
        w.WriteBool(d.UseIndependentGeometry);
        w.WriteBool(d.UseMaterialDensityOverride);
        w.WriteBool(d.UseExpandedCoaxial);
        w.WriteString(d.MaterialKey);
        w.WriteDouble(d.DensityGcm3, nameof(d.DensityGcm3));
        w.WriteDouble(d.RadiusMm, nameof(d.RadiusMm));
        w.WriteDouble(d.LengthMm, nameof(d.LengthMm));
        w.WriteDouble(d.WidthMm, nameof(d.WidthMm));
        w.WriteDouble(d.HeightMm, nameof(d.HeightMm));
        w.WriteDouble(d.ThicknessMm, nameof(d.ThicknessMm));
        w.WriteDouble(d.FrontDeadLayerMm, nameof(d.FrontDeadLayerMm));
        w.WriteDouble(d.SideDeadLayerMm, nameof(d.SideDeadLayerMm));
        w.WriteDouble(d.RearDeadLayerMm, nameof(d.RearDeadLayerMm));
        w.WriteDouble(d.ReflectorThicknessMm, nameof(d.ReflectorThicknessMm));
        w.WriteDouble(d.CasingThicknessMm, nameof(d.CasingThicknessMm));
        // Hash the resolved effective window thickness so -1 with casing 0.8 matches explicit 0.8,
        // while explicit 0.0 remains distinct from -1 / 0.8.
        w.WriteDouble(d.EffectiveWindowThicknessMm, nameof(d.EffectiveWindowThicknessMm));
        w.WriteString(d.WindowMaterialKey);
        w.WriteDouble(d.LightGuideThicknessMm, nameof(d.LightGuideThicknessMm));
        w.WriteVec3D(d.WorldPositionMm, nameof(d.WorldPositionMm));
        w.WriteDouble(d.TiltThetaDeg, nameof(d.TiltThetaDeg));
        w.WriteDouble(d.AzimuthPhiDeg, nameof(d.AzimuthPhiDeg));

        w.WriteBool(d.Well is not null);
        if (d.Well is { } well)
        {
            w.WriteDouble(well.RadiusMm, nameof(well.RadiusMm));
            w.WriteDouble(well.DepthMm, nameof(well.DepthMm));
            w.WriteDouble(well.LinerThicknessMm, nameof(well.LinerThicknessMm));
            w.WriteString(well.LinerMaterialKey);
        }

        w.WriteBool(d.Coaxial is not null);
        if (d.Coaxial is { } coax)
        {
            w.WriteDouble(coax.CoreRadiusMm, nameof(coax.CoreRadiusMm));
            w.WriteDouble(coax.CoreDepthMm, nameof(coax.CoreDepthMm));
            w.WriteDouble(coax.OuterDeadLayerMm, nameof(coax.OuterDeadLayerMm));
            w.WriteDouble(coax.InnerDeadLayerMm, nameof(coax.InnerDeadLayerMm));
            w.WriteDouble(coax.BulletRadiusMm, nameof(coax.BulletRadiusMm));
            w.WriteDouble(coax.BoreTipRadiusMm, nameof(coax.BoreTipRadiusMm));
            w.WriteDouble(coax.ContactPinRadiusMm, nameof(coax.ContactPinRadiusMm));
            w.WriteDouble(coax.ContactPinLengthMm, nameof(coax.ContactPinLengthMm));
            w.WriteDouble(coax.CopperCupThicknessMm, nameof(coax.CopperCupThicknessMm));
            w.WriteDouble(coax.CopperCupLengthMm, nameof(coax.CopperCupLengthMm));
            w.WriteDouble(coax.CopperCupBottomMm, nameof(coax.CopperCupBottomMm));
        }

        w.WriteBool(d.Scintillator is not null);
        if (d.Scintillator is { } scint)
        {
            w.WriteDouble(scint.OpticalWindowThicknessMm, nameof(scint.OpticalWindowThicknessMm));
            w.WriteString(scint.OpticalWindowMaterialKey);
            w.WriteBool(scint.EnablePmtBackscatter);
            w.WriteDouble(scint.PmtLengthMm, nameof(scint.PmtLengthMm));
            w.WriteDouble(scint.PmtDensityGcm3, nameof(scint.PmtDensityGcm3));
        }
    }

    private static void WriteSource(CanonicalByteWriter w, SourceGeometryInput s)
    {
        w.WriteString(s.Geometry);
        w.WriteBool(s.InWell);
        w.WriteDouble(s.StandoffDistanceMm, nameof(s.StandoffDistanceMm));
        w.WriteDouble(s.DiskRadiusMm, nameof(s.DiskRadiusMm));
        w.WriteVec3D(s.DetectorLocalOffsetMm, nameof(s.DetectorLocalOffsetMm));
        w.WriteDouble(s.TiltThetaDeg, nameof(s.TiltThetaDeg));
        w.WriteDouble(s.AzimuthPhiDeg, nameof(s.AzimuthPhiDeg));

        w.WriteBool(s.Vial is not null);
        if (s.Vial is { } vial)
        {
            w.WriteDouble(vial.OuterRadiusMm, nameof(vial.OuterRadiusMm));
            w.WriteDouble(vial.HeightMm, nameof(vial.HeightMm));
            w.WriteDouble(vial.FillHeightMm, nameof(vial.FillHeightMm));
            w.WriteDouble(vial.ContainerWallMm, nameof(vial.ContainerWallMm));
            w.WriteString(vial.ContainerWallMaterialKey);
            w.WriteString(vial.MatrixMaterialKey);
            w.WriteDouble(vial.MatrixDensityGcm3, nameof(vial.MatrixDensityGcm3));
        }

        w.WriteBool(s.Marinelli is not null);
        if (s.Marinelli is { } mar)
        {
            w.WriteDouble(mar.OuterRadiusMm, nameof(mar.OuterRadiusMm));
            w.WriteDouble(mar.TotalHeightMm, nameof(mar.TotalHeightMm));
            w.WriteDouble(mar.WellDepthMm, nameof(mar.WellDepthMm));
            w.WriteDouble(mar.AnnularGapMm, nameof(mar.AnnularGapMm));
            w.WriteDouble(mar.FillHeightMm, nameof(mar.FillHeightMm));
            w.WriteDouble(mar.ContainerWallMm, nameof(mar.ContainerWallMm));
            w.WriteString(mar.ContainerWallMaterialKey);
            w.WriteString(mar.MatrixMaterialKey);
            w.WriteDouble(mar.MatrixDensityGcm3, nameof(mar.MatrixDensityGcm3));
        }

        w.WriteBool(s.Encapsulation is not null);
        if (s.Encapsulation is { } enc)
        {
            w.WriteBool(enc.Enabled);
            w.WriteString(enc.PresetId);
            w.WriteBool(enc.Inverted);
            w.WriteBool(enc.IsCompositeFoil);
            w.WriteString(enc.BodyMaterialKey);
            w.WriteDouble(enc.BodyDiameterMm, nameof(enc.BodyDiameterMm));
            w.WriteDouble(enc.BodyThicknessMm, nameof(enc.BodyThicknessMm));
            w.WriteDouble(enc.WellDiameterMm, nameof(enc.WellDiameterMm));
            w.WriteDouble(enc.WindowThicknessMm, nameof(enc.WindowThicknessMm));
            w.WriteString(enc.WindowMaterialKey);
            w.WriteString(enc.PlugMaterialKey);
            w.WriteDouble(enc.ActiveDiameterMm, nameof(enc.ActiveDiameterMm));
            w.WriteDouble(enc.ActiveThicknessMm, nameof(enc.ActiveThicknessMm));
            w.WriteString(enc.BackingMaterialKey);
            w.WriteDouble(enc.BackingThicknessMm, nameof(enc.BackingThicknessMm));
            w.WriteInt32(enc.FoilLayers.Length);
            foreach (var layer in enc.FoilLayers)
            {
                w.WriteString(layer.MaterialKey);
                w.WriteDouble(layer.ThicknessMm, nameof(layer.ThicknessMm));
                w.WriteDouble(layer.DensityGcm3, nameof(layer.DensityGcm3));
            }
            w.WriteDouble(enc.ActivePlaneFromFrontMm, nameof(enc.ActivePlaneFromFrontMm));
        }
    }

    private static void WriteEnvironment(CanonicalByteWriter w, EnvironmentGeometryInput env)
    {
        w.WriteString(env.CanonicalAtmosphere);
        w.WriteString(env.AtmosphereMaterialKey);
        w.WriteBool(env.IsShieldEnclosure);
        w.WriteBool(env.IsCountingRoom);

        w.WriteBool(env.Shield is not null);
        if (env.Shield is { } sh)
        {
            w.WriteString(sh.ShieldMaterialKey);
            w.WriteString(sh.TinLinerMaterialKey);
            w.WriteString(sh.CopperLinerMaterialKey);
            w.WriteDouble(sh.LeadThicknessMm, nameof(sh.LeadThicknessMm));
            w.WriteDouble(sh.TinThicknessMm, nameof(sh.TinThicknessMm));
            w.WriteDouble(sh.CopperThicknessMm, nameof(sh.CopperThicknessMm));
            w.WriteDouble(sh.CavityRadiusMm, nameof(sh.CavityRadiusMm));
            w.WriteDouble(sh.CavityHeightMm, nameof(sh.CavityHeightMm));
        }

        w.WriteBool(env.CountingRoom is not null);
        if (env.CountingRoom is { } room)
        {
            w.WriteString(room.TableMaterialKey);
            w.WriteString(room.WallMaterialKey);
            w.WriteDouble(room.TableThicknessMm, nameof(room.TableThicknessMm));
            w.WriteDouble(room.TableWidthMm, nameof(room.TableWidthMm));
            w.WriteDouble(room.TableHeightMm, nameof(room.TableHeightMm));
            w.WriteDouble(room.RoomDistanceM, nameof(room.RoomDistanceM));
            w.WriteDouble(room.CeilingHeightM, nameof(room.CeilingHeightM));
            w.WriteDouble(room.WallThicknessMm, nameof(room.WallThicknessMm));
        }

        w.WriteInt32(env.EnabledCustomObjects.Length);
        foreach (var o in env.EnabledCustomObjects)
        {
            w.WriteString(o.ObjectId);
            w.WriteBool(o.IsAccessoryObject);
            w.WriteString(o.NormalizedShape);
            w.WriteString(o.MaterialKey);
            w.WriteDouble(o.RadiusMm, nameof(o.RadiusMm));
            w.WriteDouble(o.InnerRadiusMm, nameof(o.InnerRadiusMm));
            w.WriteDouble(o.OuterRadiusMm, nameof(o.OuterRadiusMm));
            w.WriteDouble(o.HeightMm, nameof(o.HeightMm));
            w.WriteDouble(o.StartPhiDeg, nameof(o.StartPhiDeg));
            w.WriteDouble(o.DeltaPhiDeg, nameof(o.DeltaPhiDeg));
            w.WriteDouble(o.InnerRadiusBottomMm, nameof(o.InnerRadiusBottomMm));
            w.WriteDouble(o.OuterRadiusBottomMm, nameof(o.OuterRadiusBottomMm));
            w.WriteDouble(o.InnerRadiusTopMm, nameof(o.InnerRadiusTopMm));
            w.WriteDouble(o.OuterRadiusTopMm, nameof(o.OuterRadiusTopMm));
            w.WriteDouble(o.SizeXMm, nameof(o.SizeXMm));
            w.WriteDouble(o.SizeYMm, nameof(o.SizeYMm));
            w.WriteDouble(o.SizeZMm, nameof(o.SizeZMm));
            w.WriteDouble(o.OuterSizeXMm, nameof(o.OuterSizeXMm));
            w.WriteDouble(o.OuterSizeYMm, nameof(o.OuterSizeYMm));
            w.WriteDouble(o.OuterSizeZMm, nameof(o.OuterSizeZMm));
            w.WriteDouble(o.WallThicknessMm, nameof(o.WallThicknessMm));
            w.WriteString(o.NormalizedOpenEnds);
            w.WriteVec3D(o.WorldPositionMm, nameof(o.WorldPositionMm));
            w.WriteDouble(o.RotXDeg, nameof(o.RotXDeg));
            w.WriteDouble(o.RotYDeg, nameof(o.RotYDeg));
            w.WriteDouble(o.RotZDeg, nameof(o.RotZDeg));
        }
    }

    private static void WriteCustomMaterials(CanonicalByteWriter w, ImmutableArray<CustomMaterialInput> materials)
    {
        w.WriteInt32(materials.Length);
        foreach (var m in materials)
        {
            w.WriteString(m.Id);
            w.WriteString(m.Name);
            w.WriteDouble(m.DensityGcm3, nameof(m.DensityGcm3));
            w.WriteInt32(m.Elements.Length);
            foreach (var el in m.Elements)
            {
                w.WriteString(el.Symbol);
                w.WriteDouble(el.NormalizedMassFraction, nameof(el.NormalizedMassFraction));
            }
        }
    }
}

public sealed record ResolvedCoaxialDimensions(
    double OuterRadiusMm,
    double OuterCrystalTopMm,
    double CopperThicknessMm,
    double CupLengthMm,
    double CupBottomMm,
    double CupRadiusMm,
    double CupBottomZMm,
    double HookBottomZMm,
    double VacuumRadiusMm,
    double VacuumTopMm,
    double VacuumBottomMm,
    double SideThicknessMm,
    EffectiveLengthMm EffectiveWindowThickness,
    double CryostatRadiusMm,
    double FrontWindowZMm,
    double CryostatBottomMm);

public sealed record ResolvedDetectorDimensions(
    bool IsRectangular,
    bool IsCoaxial,
    bool IsWellType,
    bool UsesIndependentGeometry,
    double CrystalBoundingRadiusMm,
    double CrystalAxialLengthMm,
    double CrystalWidthMm,
    double CrystalHeightMm,
    double OuterRadiusMm,
    double FrontWindowZMm,
    double RearBottomZMm,
    EffectiveLengthMm EffectiveWindowThickness,
    double ReflectorThicknessMm,
    double CasingThicknessMm,
    double OpticalWindowThicknessMm,
    double PmtLengthMm,
    double EffectiveWellRadiusMm,
    double EffectiveWellDepthMm,
    ResolvedCoaxialDimensions? Coaxial,
    RigidTransform3D WorldTransform,
    BoundingBox3D CrystalWorldBoundsMm,
    BoundingBox3D AssemblyWorldBoundsMm);

public sealed record ResolvedSourceDimensions(
    string Geometry,
    bool InWell,
    double FrontWindowZMm,
    double SourceBaseZLocalMm,
    double DiskRadiusMm,
    double WallMm,
    double VialRadiusMm,
    double VialHeightMm,
    double VialMatrixRadiusMm,
    EffectiveLengthMm EffectiveVialFillHeight,
    double MarinelliCavityRadiusMm,
    double MarinelliOuterRadiusMm,
    double MarinelliWellDepthMm,
    double MarinelliTotalHeightMm,
    EffectiveLengthMm EffectiveMarinelliFillHeight,
    double MarinelliAnnularFillHeightMm,
    double MarinelliTopFillHeightMm,
    bool EncapsulationEnabled,
    bool IsCompositeFoil,
    bool IsInverted,
    double BodyRadiusMm,
    double BodyThicknessMm,
    double InsertRadiusMm,
    double ActiveRadiusMm,
    double ActiveThicknessMm,
    double WindowThicknessMm,
    double BackingThicknessMm,
    double ActivePlaneFromFrontMm,
    double EffectiveEmissionOffsetFromFrontMm);

public sealed record ResolvedEnvironmentDimensions(
    double CavityCenterZMm,
    double CavityRadiusMm,
    double CavityHeightMm,
    double CavityZBotMm,
    double CavityZTopMm,
    double LinerCuMm,
    double LinerSnMm,
    double LeadThicknessMm,
    double ShieldOuterRadiusMm,
    double ShieldZBotMm,
    double ShieldZTopMm,
    double TableCenterXMm,
    double TableLengthXMm,
    double TableWidthYMm,
    double TableZBotMm,
    double TableZTopMm,
    double RoomFloorZMm,
    double RoomCeilingZMm,
    double RoomWallDistanceMm,
    double RoomWallThicknessMm);

public sealed record ResolvedSceneDimensions(
    ResolvedDetectorDimensions Detector,
    ResolvedSourceDimensions Source,
    ResolvedEnvironmentDimensions Environment);

/// <summary>
/// Immutable geometry request shared by the 3D viewer, 2D schematic, Parts index and Stage 02/03 scene service.
/// Contains explicit units, coordinate conventions, semantic part keys, resolved physical dimensions,
/// source emission markers, scope and revision identity, with zero mutable view-model references.
/// </summary>
public sealed record GeometryRequest(
    int SchemaVersion,
    SceneScopeId Scope,
    SceneRevisionId Revision,
    SceneCoordinateConvention Convention,
    GeometryRequestValidity Validity,
    GeometryRequestDigest Digest,
    CanonicalGeometryInput Input,
    ResolvedSceneDimensions? ResolvedDimensions,
    ImmutableArray<SemanticPartDescriptor> SemanticParts,
    SourceEmissionMarker? SourceMarker,
    ImmutableArray<CustomObjectInspectorEntry> InspectorCustomObjects,
    ImmutableArray<string> ValidationIssues)
{
    public bool IsValid => Validity == GeometryRequestValidity.Valid && Digest.IsValid;

    public GeometryMeshCacheKey CreateMeshCacheKey(
        MeshDetailPolicy meshDetail,
        string exporterVersion,
        string geometryBuildId,
        string toolkitVersion) =>
        GeometryMeshCacheKey.Create(Digest, meshDetail, exporterVersion, geometryBuildId, toolkitVersion, SchemaVersion);

    public SemanticPartDescriptor? FindPart(string? partKey)
    {
        if (string.IsNullOrWhiteSpace(partKey) || SemanticParts.IsDefaultOrEmpty) return null;
        return SemanticParts.FirstOrDefault(p => string.Equals(p.PartKey, partKey, StringComparison.OrdinalIgnoreCase));
    }
}
