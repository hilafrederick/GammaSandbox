using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

/// <summary>
/// Double-precision 2D point or vector in a section plane (mm).
/// Convention: X (or U) increases right; Z (or V) increases upward.
/// </summary>
public readonly record struct Vec2D(double X, double Z)
{
    public static readonly Vec2D Zero = new(0.0, 0.0);

    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Z);
    public double LengthSquared => X * X + Z * Z;
    public double Length => Math.Sqrt(LengthSquared);

    public Vec2D NormalizeZero() => new(X == 0.0 ? 0.0 : X, Z == 0.0 ? 0.0 : Z);
    public double Dot(Vec2D other) => X * other.X + Z * other.Z;
    public double Cross(Vec2D other) => X * other.Z - Z * other.X;

    public static Vec2D operator +(Vec2D a, Vec2D b) => new(a.X + b.X, a.Z + b.Z);
    public static Vec2D operator -(Vec2D a, Vec2D b) => new(a.X - b.X, a.Z - b.Z);
    public static Vec2D operator -(Vec2D a) => new(-a.X, -a.Z);
    public static Vec2D operator *(double s, Vec2D a) => new(s * a.X, s * a.Z);
    public static Vec2D operator *(Vec2D a, double s) => new(a.X * s, a.Z * s);
}

/// <summary>
/// Double-precision axis-aligned bounding rectangle in plane millimetres (X right, Z up).
/// </summary>
public readonly record struct Rect2D(double MinX, double MinZ, double MaxX, double MaxZ)
{
    public static readonly Rect2D Empty = new(
        double.PositiveInfinity, double.PositiveInfinity,
        double.NegativeInfinity, double.NegativeInfinity);

    public bool IsEmpty => MinX > MaxX || MinZ > MaxZ;
    public double Width => IsEmpty ? 0.0 : MaxX - MinX;
    public double Height => IsEmpty ? 0.0 : MaxZ - MinZ;
    public Vec2D Center => IsEmpty ? Vec2D.Zero : new(0.5 * (MinX + MaxX), 0.5 * (MinZ + MaxZ));

    public Rect2D Union(Rect2D other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return new(
            Math.Min(MinX, other.MinX),
            Math.Min(MinZ, other.MinZ),
            Math.Max(MaxX, other.MaxX),
            Math.Max(MaxZ, other.MaxZ));
    }

    public Rect2D ExpandToInclude(Vec2D pt) => IsEmpty
        ? new(pt.X, pt.Z, pt.X, pt.Z)
        : new(Math.Min(MinX, pt.X), Math.Min(MinZ, pt.Z), Math.Max(MaxX, pt.X), Math.Max(MaxZ, pt.Z));

    public bool Contains(Vec2D pt, double tolerance = 0.0) =>
        !IsEmpty &&
        pt.X >= MinX - tolerance && pt.X <= MaxX + tolerance &&
        pt.Z >= MinZ - tolerance && pt.Z <= MaxZ + tolerance;

    public static Rect2D FromCenterSize(Vec2D center, double width, double height)
    {
        double hw = 0.5 * Math.Max(0.0, width);
        double hh = 0.5 * Math.Max(0.0, height);
        return new(center.X - hw, center.Z - hh, center.X + hw, center.Z + hh);
    }

    public static Rect2D FromPoints(IEnumerable<Vec2D> points)
    {
        var rect = Empty;
        foreach (var pt in points)
            if (pt.IsFinite) rect = rect.ExpandToInclude(pt);
        return rect;
    }
}

/// <summary>
/// Oriented rectangle in the schematic's (X right, +Z up) plane in millimetres.
/// AngleRad follows right-handed Ry(theta): positive theta tilts +Z toward +X.
/// </summary>
public readonly record struct OrientedRegion2D(Vec2D CenterMm, double WidthMm, double HeightMm, double AngleRad = 0.0)
{
    public Vec2D TransformLocalToPlane(Vec2D localMm)
    {
        double c = Math.Cos(AngleRad);
        double s = Math.Sin(AngleRad);
        return new(
            CenterMm.X + localMm.X * c + localMm.Z * s,
            CenterMm.Z - localMm.X * s + localMm.Z * c);
    }

    public Rect2D Bounds
    {
        get
        {
            double c = Math.Abs(Math.Cos(AngleRad));
            double s = Math.Abs(Math.Sin(AngleRad));
            double w = c * WidthMm + s * HeightMm;
            double h = s * WidthMm + c * HeightMm;
            return Rect2D.FromCenterSize(CenterMm, w, h);
        }
    }

    public OrientedRegion2D Slice(double offsetZMm, double widthMm, double heightMm) =>
        new(TransformLocalToPlane(new Vec2D(0.0, offsetZMm)), widthMm, heightMm, AngleRad);

    /// <summary>
    /// Framing region for very wide thin strata (such as composite foils) without altering either physical axis.
    /// </summary>
    public Rect2D DetailBounds => HeightMm > 0.0 && WidthMm > HeightMm * 12.0
        ? (this with { WidthMm = HeightMm * 3.0 }).Bounds
        : Bounds;

    public ImmutableArray<Vec2D> Corners()
    {
        double hw = 0.5 * WidthMm;
        double hh = 0.5 * HeightMm;
        return ImmutableArray.Create(
            TransformLocalToPlane(new Vec2D(-hw, -hh)),
            TransformLocalToPlane(new Vec2D(hw, -hh)),
            TransformLocalToPlane(new Vec2D(hw, hh)),
            TransformLocalToPlane(new Vec2D(-hw, hh)));
    }
}

public enum SchematicElementClassification
{
    PhysicalSection,
    ProjectedSilhouette,
    AbstractMarker,
    Unsupported
}

public enum SchematicProvenance
{
    NativeConstructed,
    OfflineAnalytic,
    Unavailable
}

public enum SchematicLegendRole
{
    ActiveCrystal,
    DeadLayer,
    Housing,
    EntranceWindow,
    Reflector,
    OpticalWindow,
    PmtBase,
    WellLiner,
    WellCavity,
    CopperCup,
    ContactPin,
    CryostatVacuum,
    SourceContainer,
    SourceMatrix,
    SourceActiveDeposit,
    SourceCapsuleWindow,
    SourceCapsulePlug,
    SourceCapsuleBacking,
    SourceFoilLayer,
    SourceEmissionPlane,
    ShieldLead,
    ShieldTin,
    ShieldCopper,
    ShieldCavity,
    CountingTable,
    CountingRoom,
    CustomObject,
    CustomObjectOverlap,
    Atmosphere,
    Standoff,
    Unsupported
}

public enum SchematicPathSegmentKind
{
    Line,
    Arc
}

/// <summary>
/// Pure analytic 2D path segment in plane millimetres (X right, +Z up).
/// Arc angles follow standard polar coordinates in the (X, Z) plane: p(a) = center + R * (cos a, sin a).
/// </summary>
public readonly record struct SchematicPathCommand(
    SchematicPathSegmentKind Kind,
    Vec2D EndMm,
    Vec2D ArcCenterMm = default,
    double ArcRadiusMm = 0.0,
    double ArcStartRad = 0.0,
    double ArcSweepRad = 0.0)
{
    public static SchematicPathCommand LineTo(Vec2D endMm) =>
        new(SchematicPathSegmentKind.Line, endMm);

    public static SchematicPathCommand ArcTo(Vec2D centerMm, double radiusMm, double startRad, double sweepRad)
    {
        double endAngle = startRad + sweepRad;
        Vec2D end = new(centerMm.X + radiusMm * Math.Cos(endAngle), centerMm.Z + radiusMm * Math.Sin(endAngle));
        return new(SchematicPathSegmentKind.Arc, end, centerMm, radiusMm, startRad, sweepRad);
    }
}

/// <summary>
/// Pure double-precision contour preserving analytic circular arcs, closure and hole semantics.
/// </summary>
public sealed record SchematicContour2D(
    Vec2D StartMm,
    ImmutableArray<SchematicPathCommand> Commands,
    bool IsClosed,
    bool IsHole = false)
{
    public static SchematicContour2D Polygon(IReadOnlyList<Vec2D> vertices, bool isClosed = true, bool isHole = false)
    {
        if (vertices.Count == 0)
            return new(Vec2D.Zero, ImmutableArray<SchematicPathCommand>.Empty, false, isHole);

        var commands = ImmutableArray.CreateBuilder<SchematicPathCommand>(Math.Max(0, vertices.Count - 1));
        Vec2D prev = vertices[0];
        for (int i = 1; i < vertices.Count; i++)
        {
            var next = vertices[i];
            if ((next - prev).LengthSquared > 1e-20)
            {
                commands.Add(SchematicPathCommand.LineTo(next));
                prev = next;
            }
        }
        return new(vertices[0], commands.ToImmutable(), isClosed, isHole);
    }

    public static SchematicContour2D Rectangle(Rect2D rect, bool isHole = false) => Polygon(
    [
        new Vec2D(rect.MinX, rect.MinZ),
        new Vec2D(rect.MaxX, rect.MinZ),
        new Vec2D(rect.MaxX, rect.MaxZ),
        new Vec2D(rect.MinX, rect.MaxZ)
    ], isClosed: true, isHole: isHole);

    public static SchematicContour2D OrientedRect(OrientedRegion2D region, bool isHole = false) =>
        Polygon(region.Corners(), isClosed: true, isHole: isHole);

    public static SchematicContour2D Circle(Vec2D centerMm, double radiusMm, bool isHole = false)
    {
        if (!double.IsFinite(radiusMm) || radiusMm <= 0.0)
            return new(centerMm, ImmutableArray<SchematicPathCommand>.Empty, false, isHole);

        var start = new Vec2D(centerMm.X + radiusMm, centerMm.Z);
        return new(
            start,
            ImmutableArray.Create(
                SchematicPathCommand.ArcTo(centerMm, radiusMm, 0.0, Math.PI),
                SchematicPathCommand.ArcTo(centerMm, radiusMm, Math.PI, Math.PI)),
            IsClosed: true,
            IsHole: isHole);
    }

    public static SchematicContour2D LineSegment(Vec2D a, Vec2D b) =>
        new(a, ImmutableArray.Create(SchematicPathCommand.LineTo(b)), IsClosed: false, IsHole: false);

    /// <summary>
    /// Samples the analytic contour to a polyline without altering analytic metadata.
    /// </summary>
    public ImmutableArray<Vec2D> Flatten(int arcStepsPerQuarter = 16)
    {
        int quarter = Math.Max(4, arcStepsPerQuarter);
        var pts = ImmutableArray.CreateBuilder<Vec2D>();
        pts.Add(StartMm);
        foreach (var cmd in Commands)
        {
            if (cmd.Kind == SchematicPathSegmentKind.Line || cmd.ArcRadiusMm <= 0.0 || Math.Abs(cmd.ArcSweepRad) <= 1e-12)
            {
                if ((cmd.EndMm - pts[^1]).LengthSquared > 1e-20)
                    pts.Add(cmd.EndMm);
                continue;
            }
            int steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(cmd.ArcSweepRad) / (0.5 * Math.PI) * quarter));
            for (int i = 1; i <= steps; i++)
            {
                double a = cmd.ArcStartRad + cmd.ArcSweepRad * ((double)i / steps);
                var p = new Vec2D(cmd.ArcCenterMm.X + cmd.ArcRadiusMm * Math.Cos(a),
                                  cmd.ArcCenterMm.Z + cmd.ArcRadiusMm * Math.Sin(a));
                if ((p - pts[^1]).LengthSquared > 1e-20)
                    pts.Add(p);
            }
        }
        return pts.ToImmutable();
    }

    public Rect2D ExactBoundsMm
    {
        get
        {
            var bounds = Rect2D.Empty;
            if (!StartMm.IsFinite) return bounds;
            bounds = bounds.ExpandToInclude(StartMm);
            Vec2D current = StartMm;
            foreach (var cmd in Commands)
            {
                if (!cmd.EndMm.IsFinite) continue;
                bounds = bounds.ExpandToInclude(cmd.EndMm);
                if (cmd.Kind == SchematicPathSegmentKind.Arc && cmd.ArcRadiusMm > 0.0 && Math.Abs(cmd.ArcSweepRad) > 1e-12)
                {
                    foreach (double cardinal in new[] { 0.0, 0.5 * Math.PI, Math.PI, 1.5 * Math.PI })
                    {
                        if (AngleInSweep(cardinal, cmd.ArcStartRad, cmd.ArcSweepRad))
                        {
                            bounds = bounds.ExpandToInclude(new Vec2D(
                                cmd.ArcCenterMm.X + cmd.ArcRadiusMm * Math.Cos(cardinal),
                                cmd.ArcCenterMm.Z + cmd.ArcRadiusMm * Math.Sin(cardinal)));
                        }
                    }
                }
                current = cmd.EndMm;
            }
            return bounds;
        }
    }

    /// <summary>
    /// Signed area using the shoelace formula on flattened segments (higher steps improve arc precision).
    /// Positive for CCW contours in (X right, Z up).
    /// </summary>
    public double ComputeSignedAreaMm2(int arcStepsPerQuarter = 32)
    {
        if (!IsClosed) return 0.0;
        var pts = Flatten(arcStepsPerQuarter);
        if (pts.Length < 3) return 0.0;
        double sum = 0.0;
        for (int i = 0; i < pts.Length; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Length];
            sum += a.X * b.Z - b.X * a.Z;
        }
        return 0.5 * sum;
    }

    private static bool AngleInSweep(double angle, double start, double sweep)
    {
        const double twoPi = 2.0 * Math.PI;
        if (Math.Abs(sweep) >= twoPi - 1e-12) return true;
        if (sweep > 0.0)
        {
            double delta = ((angle - start) % twoPi + twoPi) % twoPi;
            return delta <= sweep + 1e-12;
        }
        else
        {
            double delta = ((start - angle) % twoPi + twoPi) % twoPi;
            return delta <= -sweep + 1e-12;
        }
    }
}

/// <summary>
/// One rendered/analytical 2D shape in the active section plane, tagged with physical classification,
/// provenance, material, sensitivity and 07A cross-section comparability.
/// </summary>
public sealed record SchematicShape2D(
    string PartId,
    string? PlacementId,
    SchematicElementClassification Classification,
    SchematicProvenance Provenance,
    SchematicLegendRole LegendRole,
    CoordinateFrame ReferenceFrame,
    string MaterialKey,
    bool IsSensitiveVolume,
    bool IsZeroThickness,
    bool HasPhysicalSolid,
    string? ExclusionReason,
    bool IsHatched,
    bool CoverLeftHalf,
    bool CoverRightHalf,
    ImmutableArray<SchematicContour2D> Contours,
    Rect2D ExactBoundsMm,
    string? CustomObjectId = null,
    string? ProjectionTag = null,
    double? DistanceFromSourceFrontMm = null,
    bool IsInverted = false)
{
    public bool IsCrossSectionComparable =>
        Classification == SchematicElementClassification.PhysicalSection &&
        HasPhysicalSolid &&
        !IsZeroThickness &&
        ExclusionReason is null &&
        Contours.Length > 0;
}

public sealed record SchematicPartEntry(
    string Id,
    string Name,
    string DimensionsText,
    PartDimensionsMetadata Dimensions,
    string MaterialKey,
    SetupFieldTarget SetupTarget,
    OrientedRegion2D Region,
    SchematicElementClassification Classification,
    SchematicProvenance Provenance,
    CoordinateFrame ReferenceFrame,
    string CoordinatesText,
    string? ProjectionTag,
    bool IsSensitiveVolume,
    bool IsZeroThickness,
    bool HasPhysicalSolid,
    bool IsEnabled,
    bool IsValid,
    string? ExclusionReason,
    ImmutableArray<string> PlacementIds,
    string? ObjectId = null,
    double? EffectiveThicknessMm = null,
    double? DistanceFromSourceFrontMm = null,
    bool IsInverted = false,
    bool HasOutOfPlaneOffset = false,
    bool HasNonZeroAzimuth = false)
{
    public bool IsCrossSectionComparable =>
        Classification == SchematicElementClassification.PhysicalSection &&
        HasPhysicalSolid &&
        !IsZeroThickness &&
        ExclusionReason is null;

    public override string ToString() => Name;
}

public sealed record SchematicAnnotationAnchor(
    string PartId,
    Vec2D AnchorMm,
    Rect2D RegionBoundsMm,
    SchematicElementClassification Classification,
    string Label,
    string DimensionText,
    string MaterialText,
    string? ProjectionTag,
    bool IsOverlapWarning,
    int Priority);

public sealed record SchematicLegendEntry(
    SchematicLegendRole Role,
    string Label,
    string MaterialKey,
    string? PartId,
    double? ThicknessMm,
    int Order);

public sealed record SchematicWarning(
    string Code,
    string Message,
    string? PartId = null,
    string? PlacementId = null);

/// <summary>
/// Orthonormal section plane transform connecting the 2D (U right, V up) plane to world XYZ (mm)
/// and any placed Geant4 solid's local frame. Shared with Stage 07A MeshCrossSectionSlicer.
/// Right-handed convention: AxisU x AxisV = -Normal (so for World X-Z: U=+X, V=+Z, Normal=+Y).
/// </summary>
public sealed record SchematicPlaneTransform(
    SectionFrameMode Mode,
    Vec3D OriginWorldMm,
    Vec3D NormalWorld,
    Vec3D AxisUWorld,
    Vec3D AxisVWorld,
    double SignedOffsetMm,
    RigidTransform3D? DetectorWorldTransform = null)
{
    public Vec3D EffectiveOriginWorldMm => OriginWorldMm + SignedOffsetMm * NormalWorld;

    public Vec3D PlaneToWorld(Vec2D planeMm) =>
        EffectiveOriginWorldMm + planeMm.X * AxisUWorld + planeMm.Z * AxisVWorld;

    public Vec3D PlaneDirectionToWorld(Vec2D planeDir) =>
        planeDir.X * AxisUWorld + planeDir.Z * AxisVWorld;

    public Vec2D WorldToPlane(Vec3D worldMm)
    {
        var delta = worldMm - EffectiveOriginWorldMm;
        return new(delta.Dot(AxisUWorld), delta.Dot(AxisVWorld));
    }

    public double SignedDistanceToPlane(Vec3D worldMm) =>
        (worldMm - EffectiveOriginWorldMm).Dot(NormalWorld);

    public (Vec3D LocalOriginMm, Vec3D LocalNormal, Vec3D LocalAxisU, Vec3D LocalAxisV) TransformPlaneToLocal(
        in RigidTransform3D placementWorld) => (
            placementWorld.InverseTransformPoint(EffectiveOriginWorldMm),
            placementWorld.Rotation.TransformTranspose(NormalWorld).Normalized(),
            placementWorld.Rotation.TransformTranspose(AxisUWorld).Normalized(),
            placementWorld.Rotation.TransformTranspose(AxisVWorld).Normalized());

    public static SchematicPlaneTransform ForDetectorSchematic(
        in RigidTransform3D detectorWorld,
        double localOffsetYMm = 0.0)
    {
        if (!double.IsFinite(localOffsetYMm))
            throw new ArgumentException("Detector schematic offset must be finite.", nameof(localOffsetYMm));

        var origin = detectorWorld.TranslationMm.NormalizeZero();
        var axisU = detectorWorld.TransformDirection(Vec3D.UnitX).Normalized();
        var axisV = detectorWorld.TransformDirection(Vec3D.UnitZ).Normalized();
        var normal = detectorWorld.TransformDirection(Vec3D.UnitY).Normalized();
        return new SchematicPlaneTransform(
            SectionFrameMode.DetectorSchematic,
            origin,
            normal,
            axisU,
            axisV,
            CanonicalByteWriter.NormalizeSignedZero(localOffsetYMm),
            detectorWorld);
    }

    public static bool TryCreateWorldSection(
        SectionPlaneSpec spec,
        out SchematicPlaneTransform? transform,
        out string? error)
    {
        transform = null;
        error = null;
        if (spec is null)
        {
            error = "Section plane specification is null.";
            return false;
        }
        if (!spec.OriginMm.IsFinite || !spec.Normal.IsFinite || !spec.AxisU.IsFinite || !spec.AxisV.IsFinite ||
            !double.IsFinite(spec.SignedOffsetMm))
        {
            error = "Section plane contains non-finite coordinates or offset.";
            return false;
        }
        double nLen = spec.Normal.Length;
        double uLen = spec.AxisU.Length;
        double vLen = spec.AxisV.Length;
        if (nLen <= 1e-12 || uLen <= 1e-12 || vLen <= 1e-12)
        {
            error = "Section plane basis vectors must be non-zero.";
            return false;
        }
        var n = spec.Normal * (1.0 / nLen);
        var u = spec.AxisU * (1.0 / uLen);
        var v = spec.AxisV * (1.0 / vLen);
        if (Math.Abs(n.Dot(u)) > 1e-6 || Math.Abs(n.Dot(v)) > 1e-6 || Math.Abs(u.Dot(v)) > 1e-6)
        {
            error = "Section plane axes U, V and normal must be mutually orthogonal.";
            return false;
        }
        // Keep exact handedness for X-Z plane (U=+X, V=+Z, N=+Y => V x U = +Y).
        if (Math.Abs(Math.Abs(u.Cross(v).Dot(n)) - 1.0) > 1e-6)
        {
            error = "Section plane axes must form a unit orthonormal basis.";
            return false;
        }
        transform = new SchematicPlaneTransform(
            spec.Mode,
            spec.OriginMm.NormalizeZero(),
            n.NormalizeZero(),
            u.NormalizeZero(),
            v.NormalizeZero(),
            CanonicalByteWriter.NormalizeSignedZero(spec.SignedOffsetMm),
            DetectorWorldTransform: null);
        return true;
    }

    public static SchematicPlaneTransform WorldXZ(double offsetYMm = 0.0) => new(
        SectionFrameMode.WorldSection,
        Vec3D.Zero,
        Vec3D.UnitY,
        Vec3D.UnitX,
        Vec3D.UnitZ,
        CanonicalByteWriter.NormalizeSignedZero(offsetYMm),
        DetectorWorldTransform: null);
}

/// <summary>
/// Pure immutable double-precision 2D technical schematic model and Parts index.
/// Contains zero Avalonia or mutable UI types. Both axes always share the same physical scale.
/// </summary>
public sealed record SchematicModel2D(
    SchematicProvenance Provenance,
    SectionPlaneSpec ActivePlaneSpec,
    SchematicPlaneTransform? ActivePlane,
    bool IsValid,
    bool IsPartial,
    bool HasUnsupportedParts,
    bool HasOutOfPlaneDetectorOrSource,
    string? OutOfPlaneRepresentationNote,
    string? GeometryBuildId,
    string? PhysicalDigest,
    GeometryRequestDigest RequestDigest,
    ImmutableArray<SchematicShape2D> Shapes,
    ImmutableArray<SchematicPartEntry> Parts,
    ImmutableArray<SchematicAnnotationAnchor> Annotations,
    ImmutableArray<SchematicLegendEntry> Legend,
    ImmutableArray<SchematicWarning> Warnings,
    Rect2D DetectorBoundsMm,
    Rect2D SourceBoundsMm,
    Rect2D ContentBoundsMm,
    Rect2D WorldBoundsMm)
{
    public bool IsEqualPhysicalScale => true;

    public SchematicPartEntry? FindPart(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : Parts.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Preserves Parts lookup mapping for configuration issues, setup fields and custom object IDs.
    /// </summary>
    public SchematicPartEntry? Locate(SetupSection section, string propertyName, string? customObjectId = null)
    {
        if (customObjectId is { } id) return FindPart("object/" + id);
        return Parts.FirstOrDefault(p => p.SetupTarget.Section == section &&
                                         string.Equals(p.SetupTarget.PropertyName, propertyName, StringComparison.Ordinal)) ??
               FindPart(propertyName switch
               {
                   "EnvironmentCavityHeightMm" => "cavity",
                   "EnvironmentTableHeightMm" or "EnvironmentTableWidthMm" => "bench",
                   "EnvironmentCeilingHeightM" => "room",
                   "HeightMm" or "ThicknessMm" or "DetectorLengthMm" or "DetectorDensityGcm3" => "crystal",
                   "WellDepthMm" => "well",
                   "CoaxialCoreDepthMm" or "CoaxialBoreTipRadiusMm" => "bore",
                   "MatrixFillHeightMm" or "MarinelliWellDepthMm" => "matrix",
                   "EncapsulationBodyDiameterMm" => "source",
                   _ => null
               });
    }

    /// <summary>
    /// Returns only true physical cross-sections eligible for Stage 07A Geant4 mesh overlay comparison.
    /// Excludes projected silhouettes, zero-thickness planes, symbolic annotations and unsupported solids.
    /// </summary>
    public ImmutableArray<SchematicShape2D> GetComparableSectionShapes() =>
        Shapes.Where(s => s.IsCrossSectionComparable).ToImmutableArray();

    /// <summary>
    /// Computes an equal-axis physical scale (logical units per mm) fitting the target bounds inside the viewport.
    /// </summary>
    public static double ComputeFitScale(
        double viewportWidth,
        double viewportHeight,
        Rect2D targetBoundsMm,
        double marginX = 48.0,
        double marginTop = 44.0,
        double marginBottom = 92.0)
    {
        if (targetBoundsMm.IsEmpty) return double.NaN;
        double availW = Math.Max(40.0, viewportWidth - 2.0 * marginX);
        double availH = Math.Max(40.0, viewportHeight - marginTop - marginBottom);
        double w = Math.Max(0.001, targetBoundsMm.Width);
        double h = Math.Max(0.001, targetBoundsMm.Height);
        return Math.Min(availW / w, availH / h);
    }

    public static SchematicModel2D Invalid(
        SectionPlaneSpec planeSpec,
        IEnumerable<string> issues,
        GeometryRequestDigest requestDigest = default)
    {
        var warnings = issues
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => new SchematicWarning("invalidInput", m))
            .ToImmutableArray();
        return new SchematicModel2D(
            Provenance: SchematicProvenance.Unavailable,
            ActivePlaneSpec: planeSpec,
            ActivePlane: null,
            IsValid: false,
            IsPartial: true,
            HasUnsupportedParts: false,
            HasOutOfPlaneDetectorOrSource: false,
            OutOfPlaneRepresentationNote: null,
            GeometryBuildId: null,
            PhysicalDigest: null,
            RequestDigest: requestDigest,
            Shapes: ImmutableArray<SchematicShape2D>.Empty,
            Parts: ImmutableArray<SchematicPartEntry>.Empty,
            Annotations: ImmutableArray<SchematicAnnotationAnchor>.Empty,
            Legend: ImmutableArray<SchematicLegendEntry>.Empty,
            Warnings: warnings,
            DetectorBoundsMm: Rect2D.Empty,
            SourceBoundsMm: Rect2D.Empty,
            ContentBoundsMm: Rect2D.Empty,
            WorldBoundsMm: Rect2D.Empty);
    }
}
