using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace GammaSandbox.Scene;

/// <summary>
/// Pure double-precision parser and analytic cross-section slicer for the native Geant4 solid AST
/// emitted in GeometryPackage v1 manifests. Never slices graphics triangles.
/// </summary>
internal abstract record NativeSolidShape
{
    public abstract BoundingBox3D ComputeLocalBounds();
}

internal sealed record NativeBoxShape(double HalfX, double HalfY, double HalfZ) : NativeSolidShape
{
    public override BoundingBox3D ComputeLocalBounds() =>
        new(new(-HalfX, -HalfY, -HalfZ), new(HalfX, HalfY, HalfZ));
}

internal sealed record NativeTubeShape(
    double InnerRadiusMm,
    double OuterRadiusMm,
    double HeightMm,
    double StartPhiRad,
    double DeltaPhiRad) : NativeSolidShape
{
    public bool IsFullPhi => DeltaPhiRad >= 2.0 * Math.PI - 1e-6;

    public override BoundingBox3D ComputeLocalBounds()
    {
        double hz = 0.5 * HeightMm;
        if (IsFullPhi) return new(new(-OuterRadiusMm, -OuterRadiusMm, -hz), new(OuterRadiusMm, OuterRadiusMm, hz));
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        void Add(double x, double y) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
        foreach (double r in new[] { InnerRadiusMm, OuterRadiusMm })
        {
            Add(r * Math.Cos(StartPhiRad), r * Math.Sin(StartPhiRad));
            Add(r * Math.Cos(StartPhiRad + DeltaPhiRad), r * Math.Sin(StartPhiRad + DeltaPhiRad));
            foreach (double c in new[] { 0.0, 0.5 * Math.PI, Math.PI, 1.5 * Math.PI })
                if (NativeSolidSlicer.AngleInPhiInterval(c, StartPhiRad, DeltaPhiRad))
                    Add(r * Math.Cos(c), r * Math.Sin(c));
        }
        return new(new(minX, minY, -hz), new(maxX, maxY, hz));
    }
}

internal sealed record NativeConeShape(
    double InnerRadiusBottomMm,
    double OuterRadiusBottomMm,
    double InnerRadiusTopMm,
    double OuterRadiusTopMm,
    double HeightMm,
    double StartPhiRad,
    double DeltaPhiRad) : NativeSolidShape
{
    public bool IsFullPhi => DeltaPhiRad >= 2.0 * Math.PI - 1e-6;

    public override BoundingBox3D ComputeLocalBounds()
    {
        double rMax = Math.Max(OuterRadiusBottomMm, OuterRadiusTopMm);
        double hz = 0.5 * HeightMm;
        if (IsFullPhi) return new(new(-rMax, -rMax, -hz), new(rMax, rMax, hz));
        var b = new NativeTubeShape(Math.Min(InnerRadiusBottomMm, InnerRadiusTopMm), rMax, HeightMm, StartPhiRad, DeltaPhiRad)
            .ComputeLocalBounds();
        return b;
    }
}

internal sealed record NativeSphereShape(
    double InnerRadiusMm,
    double OuterRadiusMm,
    double StartPhiRad,
    double DeltaPhiRad,
    double StartThetaRad,
    double DeltaThetaRad) : NativeSolidShape
{
    public bool IsFullPhi => DeltaPhiRad >= 2.0 * Math.PI - 1e-6;
    public bool IsFullTheta => StartThetaRad <= 1e-6 && DeltaThetaRad >= Math.PI - 1e-6;

    public override BoundingBox3D ComputeLocalBounds()
    {
        double r = OuterRadiusMm;
        return new(new(-r, -r, -r), new(r, r, r));
    }
}

internal readonly record struct PolyconePlane(double ZMm, double InnerRadiusMm, double OuterRadiusMm);

internal sealed record NativePolyconeShape(
    ImmutableArray<PolyconePlane> Planes,
    double StartPhiRad,
    double DeltaPhiRad) : NativeSolidShape
{
    public bool IsFullPhi => DeltaPhiRad >= 2.0 * Math.PI - 1e-6;

    public override BoundingBox3D ComputeLocalBounds()
    {
        double zMin = Planes.Min(p => p.ZMm);
        double zMax = Planes.Max(p => p.ZMm);
        double rMax = Planes.Max(p => p.OuterRadiusMm);
        return new(new(-rMax, -rMax, zMin), new(rMax, rMax, zMax));
    }
}

internal sealed record NativeBooleanShape(
    string OperationKind,
    NativeSolidShape Left,
    NativeSolidShape Right) : NativeSolidShape
{
    public override BoundingBox3D ComputeLocalBounds() => OperationKind == "G4UnionSolid"
        ? Left.ComputeLocalBounds().Union(Right.ComputeLocalBounds())
        : Left.ComputeLocalBounds();
}

internal sealed record NativeTransformedShape(
    RigidTransform3D Transform,
    NativeSolidShape Operand) : NativeSolidShape
{
    public override BoundingBox3D ComputeLocalBounds()
    {
        var b = Operand.ComputeLocalBounds();
        if (b.IsEmpty) return b;
        var outBox = BoundingBox3D.Empty;
        for (int i = 0; i < 8; i++)
        {
            var pt = new Vec3D(
                (i & 1) == 0 ? b.MinMm.X : b.MaxMm.X,
                (i & 2) == 0 ? b.MinMm.Y : b.MaxMm.Y,
                (i & 4) == 0 ? b.MinMm.Z : b.MaxMm.Z);
            outBox = outBox.Union(new BoundingBox3D(Transform.TransformPoint(pt), Transform.TransformPoint(pt)));
        }
        return outBox;
    }
}

internal sealed record NativeUnsupportedShape(string NativeType) : NativeSolidShape
{
    public override BoundingBox3D ComputeLocalBounds() => BoundingBox3D.Empty;
}

internal static class NativeSolidParser
{
    public static NativeSolidShape Parse(JsonElement element, int depth = 0)
    {
        if (depth >= 64) return new NativeUnsupportedShape("MaxDepthExceeded");
        if (!element.TryGetProperty("kind", out var kindProp) || kindProp.ValueKind != JsonValueKind.String)
            return new NativeUnsupportedShape("MissingKind");

        string kind = kindProp.GetString() ?? string.Empty;
        switch (kind)
        {
            case "box":
            {
                var h = element.GetProperty("halfLengthsMm");
                return new NativeBoxShape(h[0].GetDouble(), h[1].GetDouble(), h[2].GetDouble());
            }
            case "tube":
                return new NativeTubeShape(
                    element.GetProperty("innerRadiusMm").GetDouble(),
                    element.GetProperty("outerRadiusMm").GetDouble(),
                    element.GetProperty("heightMm").GetDouble(),
                    element.GetProperty("startPhiRad").GetDouble(),
                    element.GetProperty("deltaPhiRad").GetDouble());
            case "cone":
                return new NativeConeShape(
                    element.GetProperty("innerRadiusBottomMm").GetDouble(),
                    element.GetProperty("outerRadiusBottomMm").GetDouble(),
                    element.GetProperty("innerRadiusTopMm").GetDouble(),
                    element.GetProperty("outerRadiusTopMm").GetDouble(),
                    element.GetProperty("heightMm").GetDouble(),
                    element.GetProperty("startPhiRad").GetDouble(),
                    element.GetProperty("deltaPhiRad").GetDouble());
            case "sphere":
                return new NativeSphereShape(
                    element.GetProperty("innerRadiusMm").GetDouble(),
                    element.GetProperty("outerRadiusMm").GetDouble(),
                    element.GetProperty("startPhiRad").GetDouble(),
                    element.GetProperty("deltaPhiRad").GetDouble(),
                    element.GetProperty("startThetaRad").GetDouble(),
                    element.GetProperty("deltaThetaRad").GetDouble());
            case "polycone":
            {
                var planesJson = element.GetProperty("profileZInnerOuterMm");
                var planes = ImmutableArray.CreateBuilder<PolyconePlane>(planesJson.GetArrayLength());
                foreach (var p in planesJson.EnumerateArray())
                    planes.Add(new PolyconePlane(p[0].GetDouble(), p[1].GetDouble(), p[2].GetDouble()));
                return new NativePolyconeShape(
                    planes.MoveToImmutable(),
                    element.GetProperty("startPhiRad").GetDouble(),
                    element.GetProperty("deltaPhiRad").GetDouble());
            }
            case "G4SubtractionSolid":
            case "G4UnionSolid":
            case "G4IntersectionSolid":
                return new NativeBooleanShape(
                    kind,
                    Parse(element.GetProperty("left"), depth + 1),
                    Parse(element.GetProperty("right"), depth + 1));
            case "transformed":
                return new NativeTransformedShape(
                    ParseTransform(element.GetProperty("transform")),
                    Parse(element.GetProperty("operand"), depth + 1));
            case "unsupported":
                return new NativeUnsupportedShape(
                    element.TryGetProperty("nativeType", out var nt) ? nt.GetString() ?? "unknown" : "unknown");
            default:
                return new NativeUnsupportedShape(kind);
        }
    }

    private static RigidTransform3D ParseTransform(JsonElement value)
    {
        var r = value.GetProperty("rotation");
        var t = value.GetProperty("translationMm");
        var m = new Mat3D(
            r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble(),
            r[3].GetDouble(), r[4].GetDouble(), r[5].GetDouble(),
            r[6].GetDouble(), r[7].GetDouble(), r[8].GetDouble());
        return new RigidTransform3D(new Vec3D(t[0].GetDouble(), t[1].GetDouble(), t[2].GetDouble()), m);
    }
}

internal enum NativeSliceOutcome
{
    Section,
    EmptyMiss,
    Projected,
    Unsupported
}

internal sealed record NativeSliceResult(
    NativeSliceOutcome Outcome,
    ImmutableArray<SchematicContour2D> Contours,
    bool CoverLeftHalf = true,
    bool CoverRightHalf = true,
    string? Reason = null,
    string? ProjectionTag = null);

/// <summary>
/// Analytic double-precision cross-section slicer for Geant4 primitive and composite solids.
/// Guards all collinear, degenerate and tangent cases defensively.
/// </summary>
internal static class NativeSolidSlicer
{
    private const double Eps = 1e-6;
    private const double AreaEps = 1e-12;
    private const double TwoPi = 2.0 * Math.PI;

    public static bool AngleInPhiInterval(double angleRad, double startPhiRad, double deltaPhiRad)
    {
        if (deltaPhiRad >= TwoPi - 1e-6) return true;
        double diff = ((angleRad - startPhiRad) % TwoPi + TwoPi) % TwoPi;
        return diff <= deltaPhiRad + 1e-6 || Math.Abs(diff - TwoPi) <= 1e-6;
    }

    public static NativeSliceResult Slice(
        NativeSolidShape shape,
        in RigidTransform3D worldTransform,
        SchematicPlaneTransform plane,
        bool isCustomWorldObject = false,
        string? customObjectName = null,
        string? customOpenEnds = null)
    {
        var (localOrigin, localNormal, localU, localV) = plane.TransformPlaneToLocal(worldTransform);

        return shape switch
        {
            NativeUnsupportedShape u => new(
                NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
                Reason: $"Unsupported native solid: {u.NativeType}"),
            NativeBoxShape box => SliceBox(box, localOrigin, localNormal, localU, localV),
            NativeTubeShape tube => SliceTube(tube, worldTransform, plane, localOrigin, localNormal, localU, localV, isCustomWorldObject, customObjectName),
            NativeConeShape cone => SliceCone(cone, worldTransform, plane, localOrigin, localNormal, localU, localV, isCustomWorldObject, customObjectName),
            NativeSphereShape sphere => SliceSphere(sphere, worldTransform, plane, localOrigin, localNormal, localU, localV, isCustomWorldObject, customObjectName),
            NativePolyconeShape poly => SlicePolycone(poly, worldTransform, plane, localOrigin, localNormal, localU, localV),
            NativeBooleanShape boolean => SliceBoolean(boolean, worldTransform, plane, localOrigin, localNormal, localU, localV, isCustomWorldObject, customObjectName, customOpenEnds),
            NativeTransformedShape disp => Slice(disp.Operand, RigidTransform3D.Compose(worldTransform, disp.Transform), plane, isCustomWorldObject, customObjectName, customOpenEnds),
            _ => new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty, Reason: "Unknown solid AST node.")
        };
    }

    public static ImmutableArray<Vec2D> ComputeConvexHull2D(IReadOnlyList<Vec2D> points)
    {
        if (points.Count == 0) return ImmutableArray<Vec2D>.Empty;
        var sorted = new List<Vec2D>(points.Count);
        for (int i = 0; i < points.Count; i++)
            if (points[i].IsFinite) sorted.Add(points[i]);
        if (sorted.Count == 0) return ImmutableArray<Vec2D>.Empty;

        sorted.Sort(static (a, b) =>
        {
            int cmp = a.X.CompareTo(b.X);
            return cmp != 0 ? cmp : a.Z.CompareTo(b.Z);
        });

        var unique = new List<Vec2D>(sorted.Count);
        foreach (var p in sorted)
        {
            if (unique.Count == 0 ||
                Math.Abs(unique[^1].X - p.X) > 1e-9 ||
                Math.Abs(unique[^1].Z - p.Z) > 1e-9)
            {
                unique.Add(p);
            }
        }
        if (unique.Count <= 2) return unique.ToImmutableArray();

        static double Cross(Vec2D o, Vec2D a, Vec2D b) => (a.X - o.X) * (b.Z - o.Z) - (a.Z - o.Z) * (b.X - o.X);

        var lower = new List<Vec2D>(unique.Count);
        foreach (var p in unique)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 1e-12)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }
        var upper = new List<Vec2D>(unique.Count);
        for (int i = unique.Count - 1; i >= 0; i--)
        {
            var p = unique[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 1e-12)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower.Count >= 3 ? lower.ToImmutableArray() : ImmutableArray<Vec2D>.Empty;
    }

    public static NativeSliceResult BuildProjectedHull(
        NativeSolidShape shape,
        in RigidTransform3D worldTransform,
        SchematicPlaneTransform plane,
        string projectionTag)
    {
        var outer = new List<Vec2D>(64);
        var inner = new List<Vec2D>(48);
        CollectProjectionSamples(shape, worldTransform, plane, outer, inner);
        var contours = ImmutableArray.CreateBuilder<SchematicContour2D>();
        var outerHull = ComputeConvexHull2D(outer);
        if (outerHull.Length >= 3)
            contours.Add(SchematicContour2D.Polygon(outerHull, isClosed: true, isHole: false));
        var innerHull = ComputeConvexHull2D(inner);
        if (innerHull.Length >= 3)
            contours.Add(SchematicContour2D.Polygon(innerHull, isClosed: true, isHole: true));

        return new(NativeSliceOutcome.Projected, contours.ToImmutable(),
            CoverLeftHalf: false, CoverRightHalf: false,
            Reason: "Projected 3D silhouette (off-plane or out-of-plane rotation).",
            ProjectionTag: projectionTag);
    }

    public static bool IsSolidAlignedInPlane(
        NativeSolidShape shape,
        in RigidTransform3D worldTransform,
        SchematicPlaneTransform plane,
        out bool coverRightHalf,
        out bool coverLeftHalf)
    {
        coverRightHalf = true;
        coverLeftHalf = true;
        var (localOrigin, localNormal, _, _) = plane.TransformPlaneToLocal(worldTransform);

        switch (shape)
        {
            case NativeTransformedShape t:
                return IsSolidAlignedInPlane(t.Operand, RigidTransform3D.Compose(worldTransform, t.Transform), plane, out coverRightHalf, out coverLeftHalf);
            case NativeBoxShape:
                // Boxes are aligned only when plane normal aligns with local Y (no out-of-plane offset or X/Z tilt).
                return Math.Abs(localOrigin.Y) <= 1e-4 &&
                       Math.Abs(localNormal.X) <= 1e-4 &&
                       Math.Abs(localNormal.Z) <= 1e-4;
            case NativeBooleanShape b when b.Left is NativeBoxShape:
                return Math.Abs(localOrigin.Y) <= 1e-4 &&
                       Math.Abs(localNormal.X) <= 1e-4 &&
                       Math.Abs(localNormal.Z) <= 1e-4;
            case NativeTubeShape tube:
                return CheckAxiSymAlignment(localOrigin, localNormal, tube.StartPhiRad, tube.DeltaPhiRad, out coverRightHalf, out coverLeftHalf);
            case NativeConeShape cone:
                return CheckAxiSymAlignment(localOrigin, localNormal, cone.StartPhiRad, cone.DeltaPhiRad, out coverRightHalf, out coverLeftHalf);
            case NativeSphereShape sphere:
                return CheckAxiSymAlignment(localOrigin, localNormal, sphere.StartPhiRad, sphere.DeltaPhiRad, out coverRightHalf, out coverLeftHalf);
            case NativePolyconeShape poly:
                return CheckAxiSymAlignment(localOrigin, localNormal, poly.StartPhiRad, poly.DeltaPhiRad, out coverRightHalf, out coverLeftHalf);
            default:
                return false;
        }
    }

    private static bool CheckAxiSymAlignment(
        Vec3D localOrigin, Vec3D localNormal, double startPhiRad, double deltaPhiRad,
        out bool coverRightHalf, out bool coverLeftHalf)
    {
        coverRightHalf = true;
        coverLeftHalf = true;
        // Plane must contain the local Z axis (|localNormal.Z| == 0 and |localOrigin · localNormal| == 0).
        double distFromAxis = Math.Abs(localOrigin.X * localNormal.X + localOrigin.Y * localNormal.Y);
        if (distFromAxis > 1e-4 || Math.Abs(localNormal.Z) > 1e-4) return false;
        bool full = deltaPhiRad >= TwoPi - 1e-6;
        if (!full)
        {
            // Plane normal must be local ±Y so phi=0 (+X) and phi=pi (-X) lie in the cut plane.
            if (Math.Abs(localNormal.X) > 1e-4) return false;
            coverRightHalf = AngleInPhiInterval(0.0, startPhiRad, deltaPhiRad);
            coverLeftHalf = AngleInPhiInterval(Math.PI, startPhiRad, deltaPhiRad);
            return coverRightHalf || coverLeftHalf;
        }
        return true;
    }

    private static NativeSliceResult SliceBox(
        NativeBoxShape box, Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV)
    {
        if (box.HalfX <= 0.0 || box.HalfY <= 0.0 || box.HalfZ <= 0.0)
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);

        var corners = new Vec3D[8];
        for (int i = 0; i < 8; i++)
            corners[i] = new Vec3D(
                (i & 1) == 0 ? -box.HalfX : box.HalfX,
                (i & 2) == 0 ? -box.HalfY : box.HalfY,
                (i & 4) == 0 ? -box.HalfZ : box.HalfZ);

        var dists = new double[8];
        double minD = double.PositiveInfinity, maxD = double.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            double d = (corners[i] - localOrigin).Dot(localNormal);
            dists[i] = d;
            if (d < minD) minD = d;
            if (d > maxD) maxD = d;
        }

        // Complete miss or tangent point/edge/face with no interior cut volume.
        if (minD > Eps || maxD < -Eps)
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
        if (maxD <= Eps || minD >= -Eps)
        {
            // Tangent / coplanar face: return EmptyMiss rather than inventing thickness or misreporting interior cut.
            // If exact coplanar face belongs to a wall, note it via Reason.
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                Reason: "Plane is tangent or coplanar to box boundary.");
        }

        ReadOnlySpan<(int A, int B)> edges =
        [
            (0, 1), (2, 3), (4, 5), (6, 7),
            (0, 2), (1, 3), (4, 6), (5, 7),
            (0, 4), (1, 5), (2, 6), (3, 7)
        ];

        var pts2D = new List<Vec2D>(12);
        foreach (var (a, b) in edges)
        {
            double da = dists[a];
            double db = dists[b];
            if (Math.Abs(da) <= 1e-9) AddUnique2D(pts2D, ProjectLocal(corners[a], localOrigin, localU, localV));
            if (Math.Abs(db) <= 1e-9) AddUnique2D(pts2D, ProjectLocal(corners[b], localOrigin, localU, localV));
            if ((da < -1e-9 && db > 1e-9) || (da > 1e-9 && db < -1e-9))
            {
                double t = da / (da - db);
                var p = corners[a] + t * (corners[b] - corners[a]);
                AddUnique2D(pts2D, ProjectLocal(p, localOrigin, localU, localV));
            }
        }

        var poly = OrderConvexPolygon(pts2D);
        if (poly.Length < 3 || Math.Abs(polyArea(poly)) <= AreaEps)
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                Reason: "Degenerate collinear or tangent box intersection.");

        return new(NativeSliceOutcome.Section, ImmutableArray.Create(SchematicContour2D.Polygon(poly, true, false)));
    }

    private static NativeSliceResult SliceTube(
        NativeTubeShape tube, in RigidTransform3D worldTransform, SchematicPlaneTransform plane,
        Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV,
        bool isCustomWorldObject, string? customObjectName)
    {
        if (tube.HeightMm <= 0.0 || tube.OuterRadiusMm <= 0.0)
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);

        double hz = 0.5 * tube.HeightMm;

        // Case 1: Plane parallel to cylinder axis (|localNormal.Z| == 0) — exact rectangular chord(s)!
        if (Math.Abs(localNormal.Z) <= Eps)
        {
            // Plane in local XY is the line: p_xy · n_xy = d, where d = localOrigin · localNormal.
            double nLen = Math.Sqrt(localNormal.X * localNormal.X + localNormal.Y * localNormal.Y);
            if (nLen <= 1e-12) return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            double nx = localNormal.X / nLen;
            double ny = localNormal.Y / nLen;
            double d = (localOrigin.X * nx + localOrigin.Y * ny);
            double absD = Math.Abs(d);

            if (absD > tube.OuterRadiusMm - Eps)
            {
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: Math.Abs(absD - tube.OuterRadiusMm) <= Eps
                        ? "Plane is tangent to cylinder surface."
                        : "Plane misses cylinder.");
            }

            // Orthonormal direction t_xy in local XY along the cut line (so (nx, ny) is perpendicular).
            double tx = -ny, ty = nx;
            double cOut = Math.Sqrt(Math.Max(0.0, tube.OuterRadiusMm * tube.OuterRadiusMm - d * d));
            double cIn = (tube.InnerRadiusMm > absD + 1e-12)
                ? Math.Sqrt(Math.Max(0.0, tube.InnerRadiusMm * tube.InnerRadiusMm - d * d))
                : 0.0;

            // Partial-phi clipping: collect valid s intervals along p(s) = d * n_xy + s * t_xy in [-cOut, cOut].
            var intervals = new List<(double S0, double S1)>(2);
            if (cIn > 1e-12)
            {
                intervals.Add((-cOut, -cIn));
                intervals.Add((cIn, cOut));
            }
            else
            {
                intervals.Add((-cOut, cOut));
            }

            bool coverLeft = true, coverRight = true;
            if (!tube.IsFullPhi)
            {
                intervals = ClipIntervalsToPhi(intervals, d, nx, ny, tx, ty, tube.StartPhiRad, tube.DeltaPhiRad,
                    out coverLeft, out coverRight);
                if (intervals.Count == 0)
                    return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                        CoverLeftHalf: false, CoverRightHalf: false,
                        Reason: "Section plane misses the partial-phi sector.");
            }

            var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(intervals.Count);
            foreach (var (s0, s1) in intervals)
            {
                if (s1 - s0 <= 1e-9) continue;
                var q0 = new Vec3D(d * nx + s0 * tx, d * ny + s0 * ty, -hz);
                var q1 = new Vec3D(d * nx + s1 * tx, d * ny + s1 * ty, -hz);
                var q2 = new Vec3D(d * nx + s1 * tx, d * ny + s1 * ty, hz);
                var q3 = new Vec3D(d * nx + s0 * tx, d * ny + s0 * ty, hz);
                var poly = ImmutableArray.Create(
                    ProjectLocal(q0, localOrigin, localU, localV),
                    ProjectLocal(q1, localOrigin, localU, localV),
                    ProjectLocal(q2, localOrigin, localU, localV),
                    ProjectLocal(q3, localOrigin, localU, localV));
                contours.Add(SchematicContour2D.Polygon(poly, true, false));
            }

            return contours.Count > 0
                ? new(NativeSliceOutcome.Section, contours.MoveToImmutable(), coverLeft, coverRight)
                : new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
        }

        // Case 2: Plane perpendicular to cylinder axis (|localNormal.Z| == 1) — exact circular/annular ring!
        if (Math.Abs(Math.Abs(localNormal.Z) - 1.0) <= Eps)
        {
            double zCut = localOrigin.Z;
            if (Math.Abs(zCut) > hz + Eps)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Plane misses cylinder Z extent.");
            if (Math.Abs(Math.Abs(zCut) - hz) <= Eps)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Plane is coplanar to cylinder endcap.");

            var center2D = ProjectLocal(new Vec3D(0.0, 0.0, zCut), localOrigin, localU, localV);
            var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
            if (tube.IsFullPhi)
            {
                contours.Add(SchematicContour2D.Circle(center2D, tube.OuterRadiusMm, isHole: false));
                if (tube.InnerRadiusMm > 1e-9)
                    contours.Add(SchematicContour2D.Circle(center2D, tube.InnerRadiusMm, isHole: true));
            }
            else
            {
                contours.Add(BuildPhiSectorContour(center2D, tube.InnerRadiusMm, tube.OuterRadiusMm,
                    zCut, tube.StartPhiRad, tube.DeltaPhiRad, localOrigin, localU, localV));
            }
            return new(NativeSliceOutcome.Section, contours.ToImmutable());
        }

        // Oblique plane through cylinder/tube: defer exact mesh contour to 07A rather than fabricating an inaccurate polygon.
        return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
            Reason: "Oblique plane cut of a cylinder/tube is reserved for native mesh comparison.");
    }

    private static NativeSliceResult SliceCone(
        NativeConeShape cone, in RigidTransform3D worldTransform, SchematicPlaneTransform plane,
        Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV,
        bool isCustomWorldObject, string? customObjectName)
    {
        if (cone.HeightMm <= 0.0) return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
        double hz = 0.5 * cone.HeightMm;

        // Meridional plane passing through the cone axis (|localNormal.Z| == 0 and plane contains axis).
        if (Math.Abs(localNormal.Z) <= Eps)
        {
            double nLen = Math.Sqrt(localNormal.X * localNormal.X + localNormal.Y * localNormal.Y);
            if (nLen <= 1e-12) return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            double nx = localNormal.X / nLen, ny = localNormal.Y / nLen;
            double d = localOrigin.X * nx + localOrigin.Y * ny;
            if (Math.Abs(d) <= Eps)
            {
                double tx = -ny, ty = nx;
                bool hasHollow = cone.InnerRadiusBottomMm > 1e-9 || cone.InnerRadiusTopMm > 1e-9;
                double phiPos = Math.Atan2(ty, tx);
                double phiNeg = Math.Atan2(-ty, -tx);
                bool coverPos = AngleInPhiInterval(phiPos, cone.StartPhiRad, cone.DeltaPhiRad);
                bool coverNeg = AngleInPhiInterval(phiNeg, cone.StartPhiRad, cone.DeltaPhiRad);
                if (!coverPos && !coverNeg)
                    return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty, false, false,
                        "Section plane misses partial-phi cone sector.");

                var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
                if (!hasHollow && coverPos && coverNeg)
                {
                    var poly = ImmutableArray.Create(
                        ProjectLocal(new Vec3D(-cone.OuterRadiusBottomMm * tx, -cone.OuterRadiusBottomMm * ty, -hz), localOrigin, localU, localV),
                        ProjectLocal(new Vec3D(cone.OuterRadiusBottomMm * tx, cone.OuterRadiusBottomMm * ty, -hz), localOrigin, localU, localV),
                        ProjectLocal(new Vec3D(cone.OuterRadiusTopMm * tx, cone.OuterRadiusTopMm * ty, hz), localOrigin, localU, localV),
                        ProjectLocal(new Vec3D(-cone.OuterRadiusTopMm * tx, -cone.OuterRadiusTopMm * ty, hz), localOrigin, localU, localV));
                    if (Math.Abs(polyArea(poly)) > AreaEps)
                        contours.Add(SchematicContour2D.Polygon(poly, true, false));
                }
                else
                {
                    void AddHalf(double sign)
                    {
                        var poly = ImmutableArray.Create(
                            ProjectLocal(new Vec3D(sign * cone.InnerRadiusBottomMm * tx, sign * cone.InnerRadiusBottomMm * ty, -hz), localOrigin, localU, localV),
                            ProjectLocal(new Vec3D(sign * cone.OuterRadiusBottomMm * tx, sign * cone.OuterRadiusBottomMm * ty, -hz), localOrigin, localU, localV),
                            ProjectLocal(new Vec3D(sign * cone.OuterRadiusTopMm * tx, sign * cone.OuterRadiusTopMm * ty, hz), localOrigin, localU, localV),
                            ProjectLocal(new Vec3D(sign * cone.InnerRadiusTopMm * tx, sign * cone.InnerRadiusTopMm * ty, hz), localOrigin, localU, localV));
                        if (Math.Abs(polyArea(poly)) > AreaEps)
                            contours.Add(SchematicContour2D.Polygon(poly, true, false));
                    }
                    if (coverNeg) AddHalf(-1.0);
                    if (coverPos) AddHalf(+1.0);
                }
                bool coverRight = tx >= 0 ? coverPos : coverNeg;
                bool coverLeft = tx >= 0 ? coverNeg : coverPos;
                return contours.Count > 0
                    ? new(NativeSliceOutcome.Section, contours.ToImmutable(), coverLeft, coverRight)
                    : new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            }
            double rMax = Math.Max(cone.OuterRadiusBottomMm, cone.OuterRadiusTopMm);
            if (Math.Abs(d) >= rMax - Eps)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Plane misses or is tangent to cone.");
            return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
                Reason: "Off-axis cone section is reserved for native mesh comparison.");
        }

        // Perpendicular cut (|localNormal.Z| == 1) — exact circle/annulus at linearly interpolated radii!
        if (Math.Abs(Math.Abs(localNormal.Z) - 1.0) <= Eps)
        {
            double zCut = localOrigin.Z;
            if (Math.Abs(zCut) > hz - Eps)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Plane misses or is coplanar to cone endcap.");
            double t = (zCut + hz) / cone.HeightMm;
            double rIn = cone.InnerRadiusBottomMm + t * (cone.InnerRadiusTopMm - cone.InnerRadiusBottomMm);
            double rOut = cone.OuterRadiusBottomMm + t * (cone.OuterRadiusTopMm - cone.OuterRadiusBottomMm);
            if (rOut <= 1e-9) return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            var center = ProjectLocal(new Vec3D(0.0, 0.0, zCut), localOrigin, localU, localV);
            var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
            if (cone.IsFullPhi)
            {
                contours.Add(SchematicContour2D.Circle(center, rOut, false));
                if (rIn > 1e-9) contours.Add(SchematicContour2D.Circle(center, rIn, true));
            }
            else
            {
                contours.Add(BuildPhiSectorContour(center, rIn, rOut, zCut, cone.StartPhiRad, cone.DeltaPhiRad, localOrigin, localU, localV));
            }
            return new(NativeSliceOutcome.Section, contours.ToImmutable());
        }

        return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
            Reason: "Oblique plane cut of a cone is reserved for native mesh comparison.");
    }

    private static NativeSliceResult SliceSphere(
        NativeSphereShape sphere, in RigidTransform3D worldTransform, SchematicPlaneTransform plane,
        Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV,
        bool isCustomWorldObject, string? customObjectName)
    {
        double d = -localOrigin.Dot(localNormal);
        double absD = Math.Abs(d);
        if (absD >= sphere.OuterRadiusMm - Eps)
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                Reason: Math.Abs(absD - sphere.OuterRadiusMm) <= Eps
                    ? "Plane is tangent to sphere surface."
                    : "Plane misses sphere.");

        double rOut = Math.Sqrt(Math.Max(0.0, sphere.OuterRadiusMm * sphere.OuterRadiusMm - d * d));
        double rIn = sphere.InnerRadiusMm > absD + 1e-12
            ? Math.Sqrt(Math.Max(0.0, sphere.InnerRadiusMm * sphere.InnerRadiusMm - d * d))
            : 0.0;

        // If full sphere (full phi and full theta), ANY cutting plane gives exact concentric circles!
        if (sphere.IsFullPhi && sphere.IsFullTheta)
        {
            var center2D = ProjectLocal(d * localNormal, localOrigin, localU, localV);
            var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
            contours.Add(SchematicContour2D.Circle(center2D, rOut, isHole: false));
            if (rIn > 1e-9)
                contours.Add(SchematicContour2D.Circle(center2D, rIn, isHole: true));
            return new(NativeSliceOutcome.Section, contours.ToImmutable());
        }

        // Meridional cut through local Z axis for partial-phi / partial-theta spheres (e.g. bore cap!).
        if (Math.Abs(localNormal.Z) <= Eps && Math.Abs(d) <= Eps)
        {
            double tx = -localNormal.Y, ty = localNormal.X;
            double tLen = Math.Sqrt(tx * tx + ty * ty);
            if (tLen <= 1e-12) return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            tx /= tLen; ty /= tLen;
            double phiPos = Math.Atan2(ty, tx);
            double phiNeg = Math.Atan2(-ty, -tx);
            bool coverPos = AngleInPhiInterval(phiPos, sphere.StartPhiRad, sphere.DeltaPhiRad);
            bool coverNeg = AngleInPhiInterval(phiNeg, sphere.StartPhiRad, sphere.DeltaPhiRad);
            if (!coverPos && !coverNeg)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty, false, false,
                    "Section plane misses partial-phi sphere sector.");

            var center2D = ProjectLocal(Vec3D.Zero, localOrigin, localU, localV);
            var uDir = new Vec2D(new Vec3D(tx, ty, 0.0).Dot(localU), new Vec3D(tx, ty, 0.0).Dot(localV));
            var vDir = new Vec2D(Vec3D.UnitZ.Dot(localU), Vec3D.UnitZ.Dot(localV));
            double baseAngle = Math.Atan2(uDir.Z, uDir.X);
            double th0 = sphere.StartThetaRad;
            double th1 = sphere.StartThetaRad + sphere.DeltaThetaRad;
            var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(2);

            void AddSemi(double sign)
            {
                var pts = new List<Vec2D>(64);
                const int segs = 32;
                for (int i = 0; i <= segs; i++)
                {
                    double th = th0 + (th1 - th0) * ((double)i / segs);
                    pts.Add(ProjectLocal(new Vec3D(sign * sphere.OuterRadiusMm * Math.Sin(th) * tx,
                                                   sign * sphere.OuterRadiusMm * Math.Sin(th) * ty,
                                                   sphere.OuterRadiusMm * Math.Cos(th)), localOrigin, localU, localV));
                }
                if (sphere.InnerRadiusMm > 1e-9)
                {
                    for (int i = segs; i >= 0; i--)
                    {
                        double th = th0 + (th1 - th0) * ((double)i / segs);
                        pts.Add(ProjectLocal(new Vec3D(sign * sphere.InnerRadiusMm * Math.Sin(th) * tx,
                                                       sign * sphere.InnerRadiusMm * Math.Sin(th) * ty,
                                                       sphere.InnerRadiusMm * Math.Cos(th)), localOrigin, localU, localV));
                    }
                }
                if (pts.Count >= 3)
                    contours.Add(SchematicContour2D.Polygon(pts, true, false));
            }

            if (coverPos) AddSemi(+1.0);
            if (coverNeg) AddSemi(-1.0);
            _ = center2D; _ = baseAngle; _ = vDir;
            bool coverRight = tx >= 0 ? coverPos : coverNeg;
            bool coverLeft = tx >= 0 ? coverNeg : coverPos;
            return contours.Count > 0
                ? new(NativeSliceOutcome.Section, contours.ToImmutable(), coverLeft, coverRight)
                : new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
        }

        return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
            Reason: "Non-meridional cut of a partial sphere is reserved for native mesh comparison.");
    }

    private static NativeSliceResult SlicePolycone(
        NativePolyconeShape poly, in RigidTransform3D worldTransform, SchematicPlaneTransform plane,
        Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV)
    {
        if (poly.Planes.Length < 2)
            return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);

        // Parallel to Z axis (exact meridional/chord slice for bulletized HPGe!).
        if (Math.Abs(localNormal.Z) <= Eps)
        {
            double nLen = Math.Sqrt(localNormal.X * localNormal.X + localNormal.Y * localNormal.Y);
            if (nLen <= 1e-12) return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            double nx = localNormal.X / nLen, ny = localNormal.Y / nLen;
            double d = localOrigin.X * nx + localOrigin.Y * ny;
            double absD = Math.Abs(d);
            double rMax = poly.Planes.Max(p => p.OuterRadiusMm);
            if (absD >= rMax - Eps)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Plane misses or is tangent to polycone.");
            if (!poly.IsFullPhi)
                return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Partial-phi polycone cut is reserved for native mesh comparison.");
            if (absD > Eps)
                return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
                    Reason: "Off-axis polycone cut is reserved for native mesh comparison.");

            double tx = -ny, ty = nx;
            var pts = new List<Vec2D>(poly.Planes.Length * 2);
            // Right edge bottom-to-top
            for (int i = 0; i < poly.Planes.Length; i++)
            {
                var p = poly.Planes[i];
                pts.Add(ProjectLocal(new Vec3D(p.OuterRadiusMm * tx, p.OuterRadiusMm * ty, p.ZMm), localOrigin, localU, localV));
            }
            // Left edge top-to-bottom
            for (int i = poly.Planes.Length - 1; i >= 0; i--)
            {
                var p = poly.Planes[i];
                pts.Add(ProjectLocal(new Vec3D(-p.OuterRadiusMm * tx, -p.OuterRadiusMm * ty, p.ZMm), localOrigin, localU, localV));
            }
            return new(NativeSliceOutcome.Section, ImmutableArray.Create(SchematicContour2D.Polygon(pts, true, false)));
        }

        // Perpendicular to Z axis: interpolate exact Z plane.
        if (Math.Abs(Math.Abs(localNormal.Z) - 1.0) <= Eps)
        {
            double zCut = localOrigin.Z;
            double zMin = poly.Planes.Min(p => p.ZMm);
            double zMax = poly.Planes.Max(p => p.ZMm);
            if (zCut < zMin - Eps || zCut > zMax + Eps)
                return new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty);
            for (int i = 0; i < poly.Planes.Length - 1; i++)
            {
                var a = poly.Planes[i];
                var b = poly.Planes[i + 1];
                if (Math.Abs(b.ZMm - a.ZMm) < 1e-12) continue;
                if (zCut >= Math.Min(a.ZMm, b.ZMm) - 1e-9 && zCut <= Math.Max(a.ZMm, b.ZMm) + 1e-9)
                {
                    double t = Math.Clamp((zCut - a.ZMm) / (b.ZMm - a.ZMm), 0.0, 1.0);
                    double rIn = a.InnerRadiusMm + t * (b.InnerRadiusMm - a.InnerRadiusMm);
                    double rOut = a.OuterRadiusMm + t * (b.OuterRadiusMm - a.OuterRadiusMm);
                    var center = ProjectLocal(new Vec3D(0.0, 0.0, zCut), localOrigin, localU, localV);
                    var list = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
                    list.Add(SchematicContour2D.Circle(center, rOut, false));
                    if (rIn > 1e-9) list.Add(SchematicContour2D.Circle(center, rIn, true));
                    return new(NativeSliceOutcome.Section, list.ToImmutable());
                }
            }
        }

        return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
            Reason: "Oblique polycone cut is reserved for native mesh comparison.");
    }

    private static NativeSliceResult SliceBoolean(
        NativeBooleanShape boolean, in RigidTransform3D worldTransform, SchematicPlaneTransform plane,
        Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV,
        bool isCustomWorldObject, string? customObjectName, string? customOpenEnds)
    {
        if (boolean.OperationKind == "G4SubtractionSolid")
        {
            var leftRes = Slice(boolean.Left, worldTransform, plane, isCustomWorldObject, customObjectName, customOpenEnds);
            if (leftRes.Outcome != NativeSliceOutcome.Section) return leftRes;

            // Special clean case: hollow box (Box minus Box) aligned with its X-Z plane!
            if (boolean.Left is NativeBoxShape outerBox && boolean.Right is NativeBoxShape innerBox &&
                Math.Abs(localNormal.Y) >= 1.0 - Eps && Math.Abs(localOrigin.Y) < innerBox.HalfY - Eps)
            {
                if (innerBox.HalfZ >= outerBox.HalfZ - Eps)
                {
                    // Open-ended Z hollow box: left and right wall strips cleanly separated.
                    var list = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
                    list.Add(MakeLocalRect(-outerBox.HalfX, -innerBox.HalfX, -outerBox.HalfZ, outerBox.HalfZ, localOrigin, localU, localV));
                    list.Add(MakeLocalRect(innerBox.HalfX, outerBox.HalfX, -outerBox.HalfZ, outerBox.HalfZ, localOrigin, localU, localV));
                    return new(NativeSliceOutcome.Section, list.MoveToImmutable());
                }
                else
                {
                    // Closed hollow box: outer rectangle + exact inner cavity hole.
                    var list = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
                    list.Add(MakeLocalRect(-outerBox.HalfX, outerBox.HalfX, -outerBox.HalfZ, outerBox.HalfZ, localOrigin, localU, localV));
                    list.Add(MakeLocalRect(-innerBox.HalfX, innerBox.HalfX, -innerBox.HalfZ, innerBox.HalfZ, localOrigin, localU, localV) with { IsHole = true });
                    return new(NativeSliceOutcome.Section, list.MoveToImmutable());
                }
            }

            // Special clean case: coaxial/well cylinder subtraction (Tube or Polycone minus axially shifted Tube/Union-bore).
            // Clamps the +/-1 mm Geant4 boolean overshoot delta strictly to the outer solid's axial span.
            if (Math.Abs(localNormal.Z) <= Eps)
            {
                var clippedSub = TryClipAxialSubtraction(boolean.Left, boolean.Right, localOrigin, localNormal, localU, localV);
                if (clippedSub is not null) return clippedSub;
            }

            // General subtraction: emit outer contour(s) plus hole contour(s) from the subtracted operand!
            var rightRes = Slice(boolean.Right, worldTransform, plane, isCustomWorldObject, customObjectName, customOpenEnds);
            var contours = ImmutableArray.CreateBuilder<SchematicContour2D>(leftRes.Contours.Length + rightRes.Contours.Length);
            contours.AddRange(leftRes.Contours);
            if (rightRes.Outcome == NativeSliceOutcome.Section)
            {
                foreach (var hole in rightRes.Contours)
                    contours.Add(hole with { IsHole = true });
            }
            return new(NativeSliceOutcome.Section, contours.ToImmutable(), leftRes.CoverLeftHalf, leftRes.CoverRightHalf);
        }

        if (boolean.OperationKind == "G4UnionSolid")
        {
            // Used by HPGe bore composite (cylinder + spherical tip cap). Extract union boundary for meridional cuts.
            if (boolean.Left is NativeTubeShape cyl && boolean.Right is NativeTransformedShape dispCap &&
                dispCap.Operand is NativeSphereShape cap && Math.Abs(localNormal.Z) <= Eps)
            {
                double nLen = Math.Sqrt(localNormal.X * localNormal.X + localNormal.Y * localNormal.Y);
                if (nLen > 1e-12 && Math.Abs((localOrigin.X * localNormal.X + localOrigin.Y * localNormal.Y) / nLen) <= Eps)
                {
                    double tx = -localNormal.Y / nLen, ty = localNormal.X / nLen;
                    double rBore = cyl.OuterRadiusMm;
                    double zCylBot = -0.5 * cyl.HeightMm;
                    double zCylTop = 0.5 * cyl.HeightMm;
                    double zCapCenter = dispCap.Transform.TranslationMm.Z;
                    double rCap = cap.OuterRadiusMm;
                    double thetaMax = cap.StartThetaRad + cap.DeltaThetaRad;

                    var pts = new List<Vec2D>(40);
                    pts.Add(ProjectLocal(new Vec3D(-rBore * tx, -rBore * ty, zCylBot), localOrigin, localU, localV));
                    pts.Add(ProjectLocal(new Vec3D(-rBore * tx, -rBore * ty, zCylTop), localOrigin, localU, localV));
                    const int segs = 32;
                    for (int i = 1; i < segs; i++)
                    {
                        double th = thetaMax - (2.0 * thetaMax * i) / segs;
                        double rr = rCap * Math.Sin(Math.Abs(th));
                        double sx = th >= 0 ? -1.0 : 1.0;
                        double z = zCapCenter + rCap * Math.Cos(Math.Abs(th));
                        pts.Add(ProjectLocal(new Vec3D(sx * rr * tx, sx * rr * ty, z), localOrigin, localU, localV));
                    }
                    pts.Add(ProjectLocal(new Vec3D(rBore * tx, rBore * ty, zCylTop), localOrigin, localU, localV));
                    pts.Add(ProjectLocal(new Vec3D(rBore * tx, rBore * ty, zCylBot), localOrigin, localU, localV));
                    return new(NativeSliceOutcome.Section, ImmutableArray.Create(SchematicContour2D.Polygon(pts, true, false)));
                }
            }

            var l = Slice(boolean.Left, worldTransform, plane, isCustomWorldObject, customObjectName, customOpenEnds);
            var r = Slice(boolean.Right, worldTransform, plane, isCustomWorldObject, customObjectName, customOpenEnds);
            var merged = ImmutableArray.CreateBuilder<SchematicContour2D>();
            if (l.Outcome == NativeSliceOutcome.Section) merged.AddRange(l.Contours);
            if (r.Outcome == NativeSliceOutcome.Section) merged.AddRange(r.Contours);
            return merged.Count > 0
                ? new(NativeSliceOutcome.Section, merged.ToImmutable())
                : (l.Outcome == NativeSliceOutcome.Unsupported || r.Outcome == NativeSliceOutcome.Unsupported
                    ? new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty, Reason: l.Reason ?? r.Reason)
                    : new(NativeSliceOutcome.EmptyMiss, ImmutableArray<SchematicContour2D>.Empty));
        }

        return new(NativeSliceOutcome.Unsupported, ImmutableArray<SchematicContour2D>.Empty,
            Reason: $"Boolean operation {boolean.OperationKind} analytic slice is reserved for native mesh comparison.");
    }

    private static List<(double S0, double S1)> ClipIntervalsToPhi(
        List<(double S0, double S1)> intervals,
        double d, double nx, double ny, double tx, double ty,
        double startPhiRad, double deltaPhiRad,
        out bool coverLeft, out bool coverRight)
    {
        var output = new List<(double S0, double S1)>(4);
        coverLeft = false;
        coverRight = false;
        foreach (var (s0, s1) in intervals)
        {
            var cuts = new List<double> { s0, s1 };
            // Where does the line p(s) = d*n + s*t cross the origin or either sector boundary ray?
            if (Math.Abs(d) <= Eps) cuts.Add(0.0);
            foreach (double rayPhi in new[] { startPhiRad, startPhiRad + deltaPhiRad })
            {
                double rx = Math.Cos(rayPhi), ry = Math.Sin(rayPhi);
                double denom = tx * ry - ty * rx;
                if (Math.Abs(denom) <= 1e-12) continue;
                double sHit = -(d * (nx * ry - ny * rx)) / denom;
                double along = (d * nx + sHit * tx) * rx + (d * ny + sHit * ty) * ry;
                if (along >= -1e-9 && sHit > s0 + 1e-9 && sHit < s1 - 1e-9)
                    cuts.Add(sHit);
            }
            cuts.Sort();
            for (int i = 0; i < cuts.Count - 1; i++)
            {
                double a = cuts[i], b = cuts[i + 1];
                if (b - a <= 1e-9) continue;
                double mid = 0.5 * (a + b);
                double px = d * nx + mid * tx;
                double py = d * ny + mid * ty;
                double phi = Math.Atan2(py, px);
                if (AngleInPhiInterval(phi, startPhiRad, deltaPhiRad))
                {
                    output.Add((a, b));
                    if (px >= 0.0) coverRight = true;
                    if (px <= 0.0) coverLeft = true;
                }
            }
        }
        return output;
    }

    private static SchematicContour2D BuildPhiSectorContour(
        Vec2D center2D, double rIn, double rOut, double zLocal,
        double startPhiRad, double deltaPhiRad,
        Vec3D localOrigin, Vec3D localU, Vec3D localV)
    {
        const int segs = 32;
        var pts = new List<Vec2D>(segs * 2 + 4);
        for (int i = 0; i <= segs; i++)
        {
            double phi = startPhiRad + (deltaPhiRad * i) / segs;
            pts.Add(ProjectLocal(new Vec3D(rOut * Math.Cos(phi), rOut * Math.Sin(phi), zLocal), localOrigin, localU, localV));
        }
        if (rIn > 1e-9)
        {
            for (int i = segs; i >= 0; i--)
            {
                double phi = startPhiRad + (deltaPhiRad * i) / segs;
                pts.Add(ProjectLocal(new Vec3D(rIn * Math.Cos(phi), rIn * Math.Sin(phi), zLocal), localOrigin, localU, localV));
            }
        }
        else
        {
            pts.Add(center2D);
        }
        return SchematicContour2D.Polygon(pts, true, false);
    }

    private static void CollectProjectionSamples(
        NativeSolidShape shape, in RigidTransform3D worldTransform, SchematicPlaneTransform plane,
        List<Vec2D> outer, List<Vec2D> inner)
    {
        var wt = worldTransform;
        Vec2D Proj(double lx, double ly, double lz) => plane.WorldToPlane(wt.TransformPoint(new Vec3D(lx, ly, lz)));
        void AddRing(List<Vec2D> dst, double r, double z, double sPhi, double dPhi, int steps = 32)
        {
            bool full = dPhi >= TwoPi - 1e-6;
            double s = full ? 0.0 : sPhi;
            double d = full ? TwoPi : dPhi;
            for (int i = 0; i <= steps; i++)
            {
                double p = s + d * i / steps;
                dst.Add(Proj(r * Math.Cos(p), r * Math.Sin(p), z));
            }
            if (!full) dst.Add(Proj(0.0, 0.0, z));
        }

        switch (shape)
        {
            case NativeTransformedShape t:
                CollectProjectionSamples(t.Operand, RigidTransform3D.Compose(worldTransform, t.Transform), plane, outer, inner);
                break;
            case NativeBoxShape box:
                foreach (double sx in new[] { -box.HalfX, box.HalfX })
                foreach (double sy in new[] { -box.HalfY, box.HalfY })
                foreach (double sz in new[] { -box.HalfZ, box.HalfZ })
                    outer.Add(Proj(sx, sy, sz));
                break;
            case NativeBooleanShape b when b.OperationKind == "G4SubtractionSolid":
                CollectProjectionSamples(b.Left, worldTransform, plane, outer, inner);
                if (b.Right is NativeBoxShape innerBox)
                {
                    double iz = b.Left is NativeBoxShape ob ? Math.Min(ob.HalfZ, innerBox.HalfZ) : innerBox.HalfZ;
                    foreach (double sx in new[] { -innerBox.HalfX, innerBox.HalfX })
                    foreach (double sy in new[] { -innerBox.HalfY, innerBox.HalfY })
                    foreach (double sz in new[] { -iz, iz })
                        inner.Add(Proj(sx, sy, sz));
                }
                else CollectProjectionSamples(b.Right, worldTransform, plane, inner, inner);
                break;
            case NativeTubeShape tube:
                AddRing(outer, tube.OuterRadiusMm, -0.5 * tube.HeightMm, tube.StartPhiRad, tube.DeltaPhiRad);
                AddRing(outer, tube.OuterRadiusMm, +0.5 * tube.HeightMm, tube.StartPhiRad, tube.DeltaPhiRad);
                if (tube.InnerRadiusMm > 1e-4)
                {
                    AddRing(inner, tube.InnerRadiusMm, -0.5 * tube.HeightMm, tube.StartPhiRad, tube.DeltaPhiRad, 24);
                    AddRing(inner, tube.InnerRadiusMm, +0.5 * tube.HeightMm, tube.StartPhiRad, tube.DeltaPhiRad, 24);
                }
                break;
            case NativeConeShape cone:
                AddRing(outer, cone.OuterRadiusBottomMm, -0.5 * cone.HeightMm, cone.StartPhiRad, cone.DeltaPhiRad);
                AddRing(outer, cone.OuterRadiusTopMm, +0.5 * cone.HeightMm, cone.StartPhiRad, cone.DeltaPhiRad);
                if (cone.InnerRadiusBottomMm > 1e-4 || cone.InnerRadiusTopMm > 1e-4)
                {
                    AddRing(inner, cone.InnerRadiusBottomMm, -0.5 * cone.HeightMm, cone.StartPhiRad, cone.DeltaPhiRad, 24);
                    AddRing(inner, cone.InnerRadiusTopMm, +0.5 * cone.HeightMm, cone.StartPhiRad, cone.DeltaPhiRad, 24);
                }
                break;
            case NativeSphereShape sphere:
            {
                bool full = sphere.IsFullPhi;
                double sPhi = full ? 0.0 : sphere.StartPhiRad;
                double dPhi = full ? TwoPi : sphere.DeltaPhiRad;
                for (int it = 0; it <= 12; it++)
                {
                    double th = sphere.StartThetaRad + sphere.DeltaThetaRad * it / 12.0;
                    double sinT = Math.Sin(th), cosT = Math.Cos(th);
                    for (int ip = 0; ip <= 18; ip++)
                    {
                        double ph = sPhi + dPhi * ip / 18.0;
                        outer.Add(Proj(sphere.OuterRadiusMm * sinT * Math.Cos(ph), sphere.OuterRadiusMm * sinT * Math.Sin(ph), sphere.OuterRadiusMm * cosT));
                        if (sphere.InnerRadiusMm > 1e-4)
                            inner.Add(Proj(sphere.InnerRadiusMm * sinT * Math.Cos(ph), sphere.InnerRadiusMm * sinT * Math.Sin(ph), sphere.InnerRadiusMm * cosT));
                    }
                }
                if (!full)
                {
                    outer.Add(Proj(0, 0, -sphere.OuterRadiusMm));
                    outer.Add(Proj(0, 0, +sphere.OuterRadiusMm));
                }
                break;
            }
            case NativePolyconeShape poly:
                foreach (var p in poly.Planes)
                    AddRing(outer, p.OuterRadiusMm, p.ZMm, poly.StartPhiRad, poly.DeltaPhiRad, 24);
                break;
            case NativeBooleanShape u:
                CollectProjectionSamples(u.Left, worldTransform, plane, outer, inner);
                CollectProjectionSamples(u.Right, worldTransform, plane, outer, inner);
                break;
        }
    }

    private static NativeSliceResult? TryClipAxialSubtraction(
        NativeSolidShape left, NativeSolidShape right,
        Vec3D localOrigin, Vec3D localNormal, Vec3D localU, Vec3D localV)
    {
        double zMin, zMax;
        ImmutableArray<SchematicContour2D> outerContours;
        double nLen = Math.Sqrt(localNormal.X * localNormal.X + localNormal.Y * localNormal.Y);
        if (nLen <= 1e-12) return null;
        double nx = localNormal.X / nLen, ny = localNormal.Y / nLen;
        double d = localOrigin.X * nx + localOrigin.Y * ny;
        double tx = -ny, ty = nx;

        if (left is NativeTubeShape outerTube)
        {
            if (Math.Abs(d) > outerTube.OuterRadiusMm - Eps || !outerTube.IsFullPhi) return null;
            zMin = -0.5 * outerTube.HeightMm;
            zMax = 0.5 * outerTube.HeightMm;
            double cOut = Math.Sqrt(Math.Max(0.0, outerTube.OuterRadiusMm * outerTube.OuterRadiusMm - d * d));
            double cIn = outerTube.InnerRadiusMm > Math.Abs(d) + 1e-12
                ? Math.Sqrt(Math.Max(0.0, outerTube.InnerRadiusMm * outerTube.InnerRadiusMm - d * d))
                : 0.0;
            var ob = ImmutableArray.CreateBuilder<SchematicContour2D>(2);
            if (cIn > 1e-12)
            {
                ob.Add(MakeAxialChordRect(-cOut, -cIn, zMin, zMax, d, nx, ny, tx, ty, localOrigin, localU, localV));
                ob.Add(MakeAxialChordRect(cIn, cOut, zMin, zMax, d, nx, ny, tx, ty, localOrigin, localU, localV));
            }
            else
                ob.Add(MakeAxialChordRect(-cOut, cOut, zMin, zMax, d, nx, ny, tx, ty, localOrigin, localU, localV));
            outerContours = ob.ToImmutable();
        }
        else if (left is NativePolyconeShape poly)
        {
            if (Math.Abs(d) > Eps || !poly.IsFullPhi || poly.Planes.Length < 2) return null;
            zMin = poly.Planes.Min(p => p.ZMm);
            zMax = poly.Planes.Max(p => p.ZMm);
            var pts = new List<Vec2D>(poly.Planes.Length * 2);
            for (int i = 0; i < poly.Planes.Length; i++)
                pts.Add(ProjectLocal(new Vec3D(poly.Planes[i].OuterRadiusMm * tx, poly.Planes[i].OuterRadiusMm * ty, poly.Planes[i].ZMm), localOrigin, localU, localV));
            for (int i = poly.Planes.Length - 1; i >= 0; i--)
                pts.Add(ProjectLocal(new Vec3D(-poly.Planes[i].OuterRadiusMm * tx, -poly.Planes[i].OuterRadiusMm * ty, poly.Planes[i].ZMm), localOrigin, localU, localV));
            outerContours = ImmutableArray.Create(SchematicContour2D.Polygon(pts, true, false));
        }
        else if (left is NativeBoxShape outerBox && Math.Abs(localNormal.Y) >= 1.0 - Eps)
        {
            if (Math.Abs(localOrigin.Y) > outerBox.HalfY - Eps) return null;
            zMin = -outerBox.HalfZ;
            zMax = outerBox.HalfZ;
            outerContours = ImmutableArray.Create(MakeLocalRect(-outerBox.HalfX, outerBox.HalfX, zMin, zMax, localOrigin, localU, localV));
        }
        else return null;

        double holeShiftZ = 0.0;
        NativeSolidShape holeShape = right;
        if (right is NativeTransformedShape disp)
        {
            if (Math.Abs(disp.Transform.TranslationMm.X) > 1e-6 || Math.Abs(disp.Transform.TranslationMm.Y) > 1e-6) return null;
            holeShiftZ = disp.Transform.TranslationMm.Z;
            holeShape = disp.Operand;
        }

        if (holeShape is NativeTubeShape holeTube && holeTube.IsFullPhi)
        {
            if (Math.Abs(d) >= holeTube.OuterRadiusMm - Eps)
                return new(NativeSliceOutcome.Section, outerContours);
            double hz0 = Math.Max(zMin, holeShiftZ - 0.5 * holeTube.HeightMm);
            double hz1 = Math.Min(zMax, holeShiftZ + 0.5 * holeTube.HeightMm);
            if (hz1 - hz0 <= 1e-9) return new(NativeSliceOutcome.Section, outerContours);
            double cHole = Math.Sqrt(Math.Max(0.0, holeTube.OuterRadiusMm * holeTube.OuterRadiusMm - d * d));
            var list = ImmutableArray.CreateBuilder<SchematicContour2D>(outerContours.Length + 1);
            list.AddRange(outerContours);
            list.Add(MakeAxialChordRect(-cHole, cHole, hz0, hz1, d, nx, ny, tx, ty, localOrigin, localU, localV) with { IsHole = true });
            return new(NativeSliceOutcome.Section, list.ToImmutable());
        }

        if (holeShape is NativeBooleanShape { OperationKind: "G4UnionSolid", Left: NativeTubeShape boreCyl, Right: NativeTransformedShape dispCap } &&
            dispCap.Operand is NativeSphereShape boreCap && Math.Abs(d) <= Eps)
        {
            double rBore = boreCyl.OuterRadiusMm;
            double zCylBot = Math.Max(zMin, holeShiftZ - 0.5 * boreCyl.HeightMm);
            double zCylTop = Math.Min(zMax, holeShiftZ + 0.5 * boreCyl.HeightMm);
            double zCapCenter = holeShiftZ + dispCap.Transform.TranslationMm.Z;
            double rCap = boreCap.OuterRadiusMm;
            double thetaMax = boreCap.StartThetaRad + boreCap.DeltaThetaRad;
            var pts = new List<Vec2D>(40);
            pts.Add(ProjectLocal(new Vec3D(-rBore * tx, -rBore * ty, zCylBot), localOrigin, localU, localV));
            pts.Add(ProjectLocal(new Vec3D(-rBore * tx, -rBore * ty, zCylTop), localOrigin, localU, localV));
            const int segs = 32;
            for (int i = 1; i < segs; i++)
            {
                double th = thetaMax - (2.0 * thetaMax * i) / segs;
                double rr = rCap * Math.Sin(Math.Abs(th));
                double sx = th >= 0 ? -1.0 : 1.0;
                double z = Math.Clamp(zCapCenter + rCap * Math.Cos(Math.Abs(th)), zMin, zMax);
                pts.Add(ProjectLocal(new Vec3D(sx * rr * tx, sx * rr * ty, z), localOrigin, localU, localV));
            }
            pts.Add(ProjectLocal(new Vec3D(rBore * tx, rBore * ty, zCylTop), localOrigin, localU, localV));
            pts.Add(ProjectLocal(new Vec3D(rBore * tx, rBore * ty, zCylBot), localOrigin, localU, localV));
            var list = ImmutableArray.CreateBuilder<SchematicContour2D>(outerContours.Length + 1);
            list.AddRange(outerContours);
            list.Add(SchematicContour2D.Polygon(pts, true, isHole: true));
            return new(NativeSliceOutcome.Section, list.ToImmutable());
        }

        return null;
    }

    private static SchematicContour2D MakeAxialChordRect(
        double s0, double s1, double z0, double z1,
        double d, double nx, double ny, double tx, double ty,
        Vec3D localOrigin, Vec3D localU, Vec3D localV) => SchematicContour2D.Polygon(
    [
        ProjectLocal(new Vec3D(d * nx + s0 * tx, d * ny + s0 * ty, z0), localOrigin, localU, localV),
        ProjectLocal(new Vec3D(d * nx + s1 * tx, d * ny + s1 * ty, z0), localOrigin, localU, localV),
        ProjectLocal(new Vec3D(d * nx + s1 * tx, d * ny + s1 * ty, z1), localOrigin, localU, localV),
        ProjectLocal(new Vec3D(d * nx + s0 * tx, d * ny + s0 * ty, z1), localOrigin, localU, localV)
    ], isClosed: true, isHole: false);

    private static SchematicContour2D MakeLocalRect(
        double x0, double x1, double z0, double z1,
        Vec3D localOrigin, Vec3D localU, Vec3D localV) => SchematicContour2D.Polygon(
    [
        ProjectLocal(new Vec3D(x0, 0.0, z0), localOrigin, localU, localV),
        ProjectLocal(new Vec3D(x1, 0.0, z0), localOrigin, localU, localV),
        ProjectLocal(new Vec3D(x1, 0.0, z1), localOrigin, localU, localV),
        ProjectLocal(new Vec3D(x0, 0.0, z1), localOrigin, localU, localV)
    ], isClosed: true, isHole: false);

    private static Vec2D ProjectLocal(Vec3D pt, Vec3D localOrigin, Vec3D localU, Vec3D localV)
    {
        var d = pt - localOrigin;
        return new(d.Dot(localU), d.Dot(localV));
    }

    private static void AddUnique2D(List<Vec2D> dst, Vec2D p)
    {
        foreach (var existing in dst)
            if ((existing - p).LengthSquared <= 1e-16) return;
        dst.Add(p);
    }

    private static ImmutableArray<Vec2D> OrderConvexPolygon(List<Vec2D> pts)
    {
        if (pts.Count < 3) return ImmutableArray<Vec2D>.Empty;
        double cx = 0.0, cz = 0.0;
        foreach (var p in pts) { cx += p.X; cz += p.Z; }
        cx /= pts.Count; cz /= pts.Count;
        pts.Sort((a, b) => Math.Atan2(a.Z - cz, a.X - cx).CompareTo(Math.Atan2(b.Z - cz, b.X - cx)));
        return pts.ToImmutableArray();
    }

    private static double polyArea(IReadOnlyList<Vec2D> pts)
    {
        double sum = 0.0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            sum += a.X * b.Z - b.X * a.Z;
        }
        return 0.5 * sum;
    }
}
