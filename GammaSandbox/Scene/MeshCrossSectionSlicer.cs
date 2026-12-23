using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace GammaSandbox.Scene;

/// <summary>
/// Documented double-precision tolerances used by <see cref="MeshCrossSectionSlicer"/>.
/// Kept completely independent of analytic solid slicing math.
/// </summary>
public sealed record MeshSlicerTolerances(
    double PlaneDistanceToleranceMm = 1e-7,
    double RelativePlaneTolerance = 1e-12,
    double MinSegmentLengthMm = 1e-9,
    double EndpointWeldToleranceMm = 1e-4,
    double RelativeWeldTolerance = 2e-6,
    double CollinearDotThreshold = 0.999999)
{
    public static MeshSlicerTolerances Default { get; } = new();
}

[Flags]
public enum MeshSliceFlags
{
    None = 0,
    CoplanarFaces = 1,
    TangentVerticesOrEdges = 2,
    OpenContour = 4,
    AmbiguousJunction = 8,
    DegenerateTrianglesSkipped = 16,
    DuplicateEdgesRemoved = 32,
    MissingMesh = 64,
    UnsupportedPlacement = 128,
    InvalidPlane = 256
}

public enum MeshSliceOutcome
{
    Section,
    EmptyMiss,
    Coplanar,
    Tangent,
    Unsupported,
    InvalidPlane
}

/// <summary>
/// One stitched 2D contour sliced from a native Geant4 triangle mesh in plane millimetres (U right, V up).
/// Closed outer loops are wound CCW (positive area); holes are wound CW (negative area).
/// </summary>
public sealed record MeshContour2D(
    ImmutableArray<Vec2D> PointsMm,
    bool IsClosed,
    bool IsHole,
    double SignedAreaMm2,
    Rect2D BoundsMm,
    bool FromCoplanarFaces = false)
{
    public SchematicContour2D ToSchematicContour() =>
        SchematicContour2D.Polygon(PointsMm, IsClosed, IsHole);
}

public sealed record MeshPlacementSlice(
    string PlacementId,
    string PartId,
    string PlacementName,
    string Role,
    string MaterialKey,
    bool IsSensitiveVolume,
    int? MeshId,
    int RotationSteps,
    RigidTransform3D WorldTransform,
    MeshSliceOutcome Outcome,
    MeshSliceFlags Flags,
    ImmutableArray<MeshContour2D> Contours,
    Rect2D BoundsMm,
    int TrianglesTested,
    int IntersectingTriangles,
    int CoplanarTriangles,
    int TangentVertices,
    int TangentEdges,
    int DegenerateTrianglesSkipped,
    int RawSegmentCount,
    int DeduplicatedSegmentCount,
    int DuplicateEdgesRemoved,
    int OpenContourCount,
    int HoleCount,
    int AmbiguousJunctionCount,
    double WeldToleranceUsedMm,
    string? Diagnostic = null)
{
    public bool IsMeshAvailable => MeshId.HasValue && Outcome != MeshSliceOutcome.Unsupported;
}

public sealed record MeshCrossSectionResult(
    GeometryMeshCacheKey MeshKey,
    string PhysicalDigest,
    SectionPlaneSpec PlaneSpec,
    SchematicPlaneTransform? Plane,
    MeshSlicerTolerances Tolerances,
    bool IsValid,
    bool HasWarnings,
    string? Error,
    ImmutableArray<MeshPlacementSlice> PlacementSlices,
    Rect2D CombinedBoundsMm,
    int TotalTrianglesTested,
    int TotalDuplicateEdgesRemoved,
    int TotalDegenerateTrianglesSkipped,
    int UnsupportedPlacementCount)
{
    public bool IsEmptyCut => IsValid && PlacementSlices.All(p =>
        p.Outcome is MeshSliceOutcome.EmptyMiss or MeshSliceOutcome.Tangent ||
        (p.Outcome is MeshSliceOutcome.Section or MeshSliceOutcome.Coplanar && p.Contours.IsEmpty));

    public MeshPlacementSlice? FindPlacement(string placementId) =>
        PlacementSlices.FirstOrDefault(p => string.Equals(p.PlacementId, placementId, StringComparison.Ordinal));

    public ImmutableArray<MeshPlacementSlice> FindPart(string partId) =>
        PlacementSlices.Where(p => string.Equals(p.PartId, partId, StringComparison.OrdinalIgnoreCase)).ToImmutableArray();
}

/// <summary>
/// Canonical cache key capturing scene identity, mesh detail policy and explicit section plane.
/// Pure pan/zoom/palette changes do not alter this key.
/// </summary>
public readonly record struct SectionPlaneCacheKey(
    SectionFrameMode Mode,
    double OriginX, double OriginY, double OriginZ,
    double NormalX, double NormalY, double NormalZ,
    double AxisUX, double AxisUY, double AxisUZ,
    double AxisVX, double AxisVY, double AxisVZ,
    double SignedOffsetMm)
{
    public static SectionPlaneCacheKey From(SectionPlaneSpec spec)
    {
        static double Norm(double v) => v == 0.0 ? 0.0 : v;
        return new(
            spec.Mode,
            Norm(spec.OriginMm.X), Norm(spec.OriginMm.Y), Norm(spec.OriginMm.Z),
            Norm(spec.Normal.X), Norm(spec.Normal.Y), Norm(spec.Normal.Z),
            Norm(spec.AxisU.X), Norm(spec.AxisU.Y), Norm(spec.AxisU.Z),
            Norm(spec.AxisV.X), Norm(spec.AxisV.Y), Norm(spec.AxisV.Z),
            Norm(spec.SignedOffsetMm));
    }
}

public readonly record struct MeshSectionCacheKey(
    GeometryMeshCacheKey MeshKey,
    string PhysicalDigest,
    SectionPlaneCacheKey PlaneKey,
    double PlaneDistanceToleranceMm,
    double EndpointWeldToleranceMm);

/// <summary>
/// Bounded LRU cache storing immutable <see cref="MeshCrossSectionResult"/> slices keyed by
/// scene identity, mesh detail policy, section plane and tolerances.
/// </summary>
internal sealed class MeshCrossSectionCache
{
    private sealed record Entry(MeshSectionCacheKey Key, MeshCrossSectionResult Result);

    private readonly object _gate = new();
    private readonly int _maxEntries;
    private readonly LinkedList<Entry> _entries = new();
    private int _hits;
    private int _misses;

    public MeshCrossSectionCache(int maxEntries = 24)
    {
        _maxEntries = Math.Max(1, maxEntries);
    }

    public (int Hits, int Misses, int Count) Stats
    {
        get
        {
            lock (_gate) return (_hits, _misses, _entries.Count);
        }
    }

    public MeshCrossSectionResult GetOrSlice(
        NativeGeometryScene scene,
        SectionPlaneSpec planeSpec,
        SchematicPlaneTransform plane,
        MeshSlicerTolerances? tolerances = null,
        CancellationToken cancellation = default)
    {
        var tol = tolerances ?? MeshSlicerTolerances.Default;
        var key = new MeshSectionCacheKey(
            scene.MeshKey,
            scene.Identity.PhysicalDigest,
            SectionPlaneCacheKey.From(planeSpec),
            tol.PlaneDistanceToleranceMm,
            tol.EndpointWeldToleranceMm);

        lock (_gate)
        {
            for (var node = _entries.First; node is not null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                _entries.Remove(node);
                _entries.AddFirst(node);
                _hits++;
                return node.Value.Result;
            }
            _misses++;
        }

        var result = MeshCrossSectionSlicer.Slice(scene, planeSpec, plane, tol, cancellation);
        cancellation.ThrowIfCancellationRequested();

        lock (_gate)
        {
            for (var node = _entries.First; node is not null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                _entries.Remove(node);
                _entries.AddFirst(node);
                return node.Value.Result;
            }
            _entries.AddFirst(new Entry(key, result));
            while (_entries.Count > _maxEntries)
                _entries.RemoveLast();
        }
        return result;
    }

    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }
}

/// <summary>
/// Pure double-precision cross-section slicer operating directly on the cached native Geant4 triangle meshes.
/// Independent of analytic solid profile implementations; never reads or invokes UI, Avalonia or native workers.
/// </summary>
internal static class MeshCrossSectionSlicer
{
    private readonly record struct RawSegment2D(Vec2D A, Vec2D B, bool FromCoplanar, bool HasPreferredDirection);
    private readonly record struct EdgeKey(int U, int V)
    {
        public static EdgeKey Canonical(int a, int b) => a <= b ? new(a, b) : new(b, a);
    }

    private sealed class SegmentEdge
    {
        public required int Start { get; init; }
        public required int End { get; init; }
        public required bool FromCoplanar { get; init; }
        public required bool HasPreferredDirection { get; init; }
        public bool Used { get; set; }
    }

    /// <summary>
    /// Slices all non-envelope physical placements in <paramref name="scene"/> against an explicit world plane.
    /// </summary>
    public static MeshCrossSectionResult Slice(
        NativeGeometryScene scene,
        SectionPlaneSpec planeSpec,
        MeshSlicerTolerances? tolerances = null,
        CancellationToken cancellation = default)
    {
        var tol = tolerances ?? MeshSlicerTolerances.Default;
        if (scene is null)
            throw new ArgumentNullException(nameof(scene));
        if (!SchematicPlaneTransform.TryCreateWorldSection(planeSpec, out var plane, out var error))
        {
            return new MeshCrossSectionResult(
                scene.MeshKey,
                scene.Identity.PhysicalDigest,
                planeSpec,
                Plane: null,
                tol,
                IsValid: false,
                HasWarnings: true,
                Error: error ?? "Invalid section plane.",
                PlacementSlices: ImmutableArray<MeshPlacementSlice>.Empty,
                CombinedBoundsMm: Rect2D.Empty,
                TotalTrianglesTested: 0,
                TotalDuplicateEdgesRemoved: 0,
                TotalDegenerateTrianglesSkipped: 0,
                UnsupportedPlacementCount: 0);
        }
        return Slice(scene, planeSpec, plane!, tol, cancellation);
    }

    /// <summary>
    /// Slices all non-envelope physical placements in <paramref name="scene"/> against a validated <see cref="SchematicPlaneTransform"/>.
    /// </summary>
    public static MeshCrossSectionResult Slice(
        NativeGeometryScene scene,
        SectionPlaneSpec planeSpec,
        SchematicPlaneTransform plane,
        MeshSlicerTolerances? tolerances = null,
        CancellationToken cancellation = default)
    {
        var tol = tolerances ?? MeshSlicerTolerances.Default;
        if (scene is null) throw new ArgumentNullException(nameof(scene));
        if (plane is null) throw new ArgumentNullException(nameof(plane));

        if (!ValidatePlaneTransform(plane, out var planeError))
        {
            return new MeshCrossSectionResult(
                scene.MeshKey,
                scene.Identity.PhysicalDigest,
                planeSpec,
                Plane: null,
                tol,
                IsValid: false,
                HasWarnings: true,
                Error: planeError,
                PlacementSlices: ImmutableArray<MeshPlacementSlice>.Empty,
                CombinedBoundsMm: Rect2D.Empty,
                TotalTrianglesTested: 0,
                TotalDuplicateEdgesRemoved: 0,
                TotalDegenerateTrianglesSkipped: 0,
                UnsupportedPlacementCount: 0);
        }

        var meshById = scene.Meshes.ToDictionary(m => m.Id);
        var slices = ImmutableArray.CreateBuilder<MeshPlacementSlice>(scene.Placements.Length);
        var combinedBounds = Rect2D.Empty;
        int totalTris = 0;
        int totalDedup = 0;
        int totalDegen = 0;
        int unsupported = 0;
        bool hasWarnings = false;

        foreach (var placement in scene.Placements)
        {
            cancellation.ThrowIfCancellationRequested();
            string role = ReadString(placement.Descriptor, "role");
            if (role is "world" or "envelope" or "void")
                continue;

            string name = ReadString(placement.Descriptor, "name");
            string material = ReadMaterialName(placement.Descriptor);
            bool sensitive = placement.Descriptor.TryGetProperty("sensitive", out var sp) && sp.ValueKind == JsonValueKind.True;

            if (!placement.MeshId.HasValue || !meshById.TryGetValue(placement.MeshId.Value, out var mesh))
            {
                string reason = ReadString(placement.Descriptor, "meshReason");
                if (string.IsNullOrWhiteSpace(reason))
                    reason = "Native placement does not carry a valid triangle mesh.";
                unsupported++;
                hasWarnings = true;
                slices.Add(new MeshPlacementSlice(
                    placement.Id, placement.PartId, name, role, material, sensitive,
                    placement.MeshId, 0, placement.WorldTransform,
                    MeshSliceOutcome.Unsupported,
                    MeshSliceFlags.MissingMesh | MeshSliceFlags.UnsupportedPlacement,
                    ImmutableArray<MeshContour2D>.Empty,
                    Rect2D.Empty,
                    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                    tol.EndpointWeldToleranceMm,
                    reason));
                continue;
            }

            var sliced = SliceSinglePlacement(scene, placement, mesh, name, role, material, sensitive, plane, tol, cancellation);
            totalTris += sliced.TrianglesTested;
            totalDedup += sliced.DuplicateEdgesRemoved;
            totalDegen += sliced.DegenerateTrianglesSkipped;
            if (sliced.Outcome == MeshSliceOutcome.Unsupported) unsupported++;
            if (sliced.Flags != MeshSliceFlags.None) hasWarnings = true;
            if (!sliced.BoundsMm.IsEmpty) combinedBounds = combinedBounds.Union(sliced.BoundsMm);
            slices.Add(sliced);
        }

        return new MeshCrossSectionResult(
            scene.MeshKey,
            scene.Identity.PhysicalDigest,
            planeSpec,
            plane,
            tol,
            IsValid: true,
            HasWarnings: hasWarnings,
            Error: null,
            PlacementSlices: slices.ToImmutable(),
            CombinedBoundsMm: combinedBounds,
            TotalTrianglesTested: totalTris,
            TotalDuplicateEdgesRemoved: totalDedup,
            TotalDegenerateTrianglesSkipped: totalDegen,
            UnsupportedPlacementCount: unsupported);
    }

    private static MeshPlacementSlice SliceSinglePlacement(
        NativeGeometryScene scene,
        NativeGeometryPlacement placement,
        NativeGeometryMesh mesh,
        string name,
        string role,
        string material,
        bool sensitive,
        SchematicPlaneTransform plane,
        MeshSlicerTolerances tol,
        CancellationToken cancellation)
    {
        // Transform the section plane into the placement's local coordinate frame once in double precision.
        // Because WorldTransform is a rigid orthonormal rotation + translation, this is mathematically identical
        // to transforming every triangle into world space while avoiding translation cancellation on thin features.
        var (localOrigin, localNormal, localU, localV) = plane.TransformPlaneToLocal(placement.WorldTransform);

        double localMaxCoord = ComputeLocalMaxAbsCoord(placement.LocalBounds);
        double planeTol = Math.Max(tol.PlaneDistanceToleranceMm, tol.RelativePlaneTolerance * localMaxCoord);
        double weldTol = Math.Max(tol.EndpointWeldToleranceMm, tol.RelativeWeldTolerance * localMaxCoord);
        double minSegLenSq = tol.MinSegmentLengthMm * tol.MinSegmentLengthMm;

        // Fast bounding-box reject against the transformed local bounds before scanning triangles.
        if (!placement.LocalBounds.IsEmpty && !BoundsCanReachPlane(placement.LocalBounds, localOrigin, localNormal, planeTol + weldTol))
        {
            return new MeshPlacementSlice(
                placement.Id, placement.PartId, name, role, material, sensitive,
                mesh.Id, mesh.RotationSteps, placement.WorldTransform,
                MeshSliceOutcome.EmptyMiss, MeshSliceFlags.None,
                ImmutableArray<MeshContour2D>.Empty, Rect2D.Empty,
                TrianglesTested: 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                weldTol, Diagnostic: null);
        }

        ReadOnlySpan<byte> vertsSpan = scene.Read(mesh.Vertices);
        ReadOnlySpan<byte> trisSpan = scene.Read(mesh.Triangles);
        int vertCount = mesh.Vertices.Count;
        int triCount = mesh.Triangles.Count;

        // Precompute signed plane distances for local vertices (float32 -> double).
        var distances = new double[vertCount];
        var positions = new Vec3D[vertCount];
        for (int i = 0; i < vertCount; i++)
        {
            if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            int off = i * 24;
            double x = BinaryPrimitives.ReadSingleLittleEndian(vertsSpan.Slice(off, 4));
            double y = BinaryPrimitives.ReadSingleLittleEndian(vertsSpan.Slice(off + 4, 4));
            double z = BinaryPrimitives.ReadSingleLittleEndian(vertsSpan.Slice(off + 8, 4));
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            {
                return new MeshPlacementSlice(
                    placement.Id, placement.PartId, name, role, material, sensitive,
                    mesh.Id, mesh.RotationSteps, placement.WorldTransform,
                    MeshSliceOutcome.Unsupported, MeshSliceFlags.UnsupportedPlacement,
                    ImmutableArray<MeshContour2D>.Empty, Rect2D.Empty,
                    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                    weldTol, "Mesh contains non-finite vertex coordinates.");
            }
            var p = new Vec3D(x, y, z);
            positions[i] = p;
            distances[i] = (p - localOrigin).Dot(localNormal);
        }

        var crossSegments = new List<RawSegment2D>();
        var coplanarTriEdges = new List<(Vec2D A, Vec2D B)>();
        var tangentPointKeys = new HashSet<(long, long)>();
        int intersectingTris = 0;
        int strictlyCrossingTris = 0;
        int coplanarTris = 0;
        int tangentVerts = 0;
        int tangentEdges = 0;
        int degenSkipped = 0;
        var flags = MeshSliceFlags.None;

        Vec2D ProjectToPlane(Vec3D localPt)
        {
            var d = localPt - localOrigin;
            return new Vec2D(d.Dot(localU), d.Dot(localV)).NormalizeZero();
        }

        for (int t = 0; t < triCount; t++)
        {
            if ((t & 4095) == 0) cancellation.ThrowIfCancellationRequested();
            int off = t * 12;
            uint i0 = BinaryPrimitives.ReadUInt32LittleEndian(trisSpan.Slice(off, 4));
            uint i1 = BinaryPrimitives.ReadUInt32LittleEndian(trisSpan.Slice(off + 4, 4));
            uint i2 = BinaryPrimitives.ReadUInt32LittleEndian(trisSpan.Slice(off + 8, 4));
            if (i0 >= (uint)vertCount || i1 >= (uint)vertCount || i2 >= (uint)vertCount ||
                i0 == i1 || i1 == i2 || i2 == i0)
            {
                degenSkipped++;
                flags |= MeshSliceFlags.DegenerateTrianglesSkipped;
                continue;
            }

            Vec3D p0 = positions[i0], p1 = positions[i1], p2 = positions[i2];
            Vec3D faceNormal = (p1 - p0).Cross(p2 - p0);
            if (!faceNormal.IsFinite || faceNormal.LengthSquared <= 1e-36)
            {
                degenSkipped++;
                flags |= MeshSliceFlags.DegenerateTrianglesSkipped;
                continue;
            }

            double d0 = distances[i0], d1 = distances[i1], d2 = distances[i2];
            int s0 = Math.Abs(d0) <= planeTol ? 0 : (d0 > 0.0 ? 1 : -1);
            int s1 = Math.Abs(d1) <= planeTol ? 0 : (d1 > 0.0 ? 1 : -1);
            int s2 = Math.Abs(d2) <= planeTol ? 0 : (d2 > 0.0 ? 1 : -1);

            if (s0 == 0 && s1 == 0 && s2 == 0)
            {
                coplanarTris++;
                flags |= MeshSliceFlags.CoplanarFaces;
                var a = ProjectToPlane(p0);
                var b = ProjectToPlane(p1);
                var c = ProjectToPlane(p2);
                coplanarTriEdges.Add((a, b));
                coplanarTriEdges.Add((b, c));
                coplanarTriEdges.Add((c, a));
                continue;
            }

            int posCount = (s0 > 0 ? 1 : 0) + (s1 > 0 ? 1 : 0) + (s2 > 0 ? 1 : 0);
            int negCount = (s0 < 0 ? 1 : 0) + (s1 < 0 ? 1 : 0) + (s2 < 0 ? 1 : 0);
            if (posCount == 3 || negCount == 3)
                continue;

            int zeroCount = 3 - posCount - negCount;
            if (zeroCount == 1 && (posCount == 2 || negCount == 2))
            {
                Vec3D tv = s0 == 0 ? p0 : s1 == 0 ? p1 : p2;
                var tp = ProjectToPlane(tv);
                long qx = (long)Math.Round(tp.X / Math.Max(1e-9, weldTol));
                long qz = (long)Math.Round(tp.Z / Math.Max(1e-9, weldTol));
                if (tangentPointKeys.Add((qx, qz))) tangentVerts++;
                flags |= MeshSliceFlags.TangentVerticesOrEdges;
                continue;
            }

            if (zeroCount == 2)
            {
                // Triangle edge lies right in the section plane; emit segment once.
                Vec3D va, vb;
                if (s0 != 0) { va = p1; vb = p2; }
                else if (s1 != 0) { va = p2; vb = p0; }
                else { va = p0; vb = p1; }
                var a2 = ProjectToPlane(va);
                var b2 = ProjectToPlane(vb);
                if ((b2 - a2).LengthSquared > minSegLenSq)
                {
                    tangentEdges++;
                    flags |= MeshSliceFlags.TangentVerticesOrEdges;
                    intersectingTris++;
                    crossSegments.Add(OrientSegment(a2, b2, faceNormal, localNormal, localU, localV, fromCoplanar: false));
                }
                continue;
            }

            // Crossing triangle: either (1 zero, 1 pos, 1 neg) or (2 same sign, 1 opposite sign).
            Vec2D segA, segB;
            if (zeroCount == 1)
            {
                if (s0 == 0) { segA = ProjectToPlane(p0); segB = ProjectToPlane(IntersectEdge(p1, d1, p2, d2)); }
                else if (s1 == 0) { segA = ProjectToPlane(p1); segB = ProjectToPlane(IntersectEdge(p2, d2, p0, d0)); }
                else { segA = ProjectToPlane(p2); segB = ProjectToPlane(IntersectEdge(p0, d0, p1, d1)); }
            }
            else
            {
                // Exactly one lone vertex has the minority sign.
                int minority = posCount == 1 ? 1 : -1;
                if (s0 == minority)
                {
                    segA = ProjectToPlane(IntersectEdge(p0, d0, p1, d1));
                    segB = ProjectToPlane(IntersectEdge(p0, d0, p2, d2));
                }
                else if (s1 == minority)
                {
                    segA = ProjectToPlane(IntersectEdge(p1, d1, p0, d0));
                    segB = ProjectToPlane(IntersectEdge(p1, d1, p2, d2));
                }
                else
                {
                    segA = ProjectToPlane(IntersectEdge(p2, d2, p0, d0));
                    segB = ProjectToPlane(IntersectEdge(p2, d2, p1, d1));
                }
            }

            if ((segB - segA).LengthSquared > minSegLenSq)
            {
                intersectingTris++;
                strictlyCrossingTris++;
                crossSegments.Add(OrientSegment(segA, segB, faceNormal, localNormal, localU, localV, fromCoplanar: false));
            }
        }

        // Extract outer boundary edges of coplanar triangles (edges appearing exactly once in the coplanar face set),
        // so internal triangulation diagonals on a coplanar box/cap face never leak into contours.
        var welder = new SpatialVertexWelder(weldTol);
        var coplanarBoundarySegments = new List<RawSegment2D>();
        if (coplanarTriEdges.Count > 0)
        {
            var counts = new Dictionary<EdgeKey, (int Count, int Start, int End)>();
            foreach (var (a, b) in coplanarTriEdges)
            {
                if ((b - a).LengthSquared <= minSegLenSq) continue;
                int ia = welder.GetOrAdd(a);
                int ib = welder.GetOrAdd(b);
                if (ia == ib) continue;
                var key = EdgeKey.Canonical(ia, ib);
                if (counts.TryGetValue(key, out var existing))
                    counts[key] = (existing.Count + 1, existing.Start, existing.End);
                else
                    counts[key] = (1, ia, ib);
            }
            foreach (var kv in counts)
            {
                if (kv.Value.Count == 1)
                    coplanarBoundarySegments.Add(new RawSegment2D(welder.Points[kv.Value.Start], welder.Points[kv.Value.End], FromCoplanar: true, HasPreferredDirection: false));
            }
        }

        // Combine segments: when true crossing segments exist, prefer them and add coplanar boundary edges deduplicated.
        int rawCount = crossSegments.Count + coplanarBoundarySegments.Count;
        var seenEdges = new Dictionary<EdgeKey, SegmentEdge>();
        var allEdges = new List<SegmentEdge>();
        int duplicateEdgesRemoved = 0;

        void AddSegment(RawSegment2D seg)
        {
            int ia = welder.GetOrAdd(seg.A);
            int ib = welder.GetOrAdd(seg.B);
            if (ia == ib)
            {
                duplicateEdgesRemoved++;
                return;
            }
            var key = EdgeKey.Canonical(ia, ib);
            if (seenEdges.TryGetValue(key, out var prev))
            {
                duplicateEdgesRemoved++;
                // Prefer non-coplanar oriented crossing segment metadata if upgrading from coplanar edge.
                if (prev.FromCoplanar && !seg.FromCoplanar)
                {
                    seenEdges[key] = new SegmentEdge
                    {
                        Start = ia,
                        End = ib,
                        FromCoplanar = false,
                        HasPreferredDirection = seg.HasPreferredDirection
                    };
                }
                return;
            }
            seenEdges[key] = new SegmentEdge
            {
                Start = ia,
                End = ib,
                FromCoplanar = seg.FromCoplanar,
                HasPreferredDirection = seg.HasPreferredDirection
            };
        }

        foreach (var seg in crossSegments) AddSegment(seg);
        foreach (var seg in coplanarBoundarySegments) AddSegment(seg);
        allEdges.AddRange(seenEdges.Values);

        if (duplicateEdgesRemoved > 0)
            flags |= MeshSliceFlags.DuplicateEdgesRemoved;

        // Stitch undirected/directed segments into closed loops first, then open chains.
        var (contours, openCount, ambiguousCount, holeCount) = StitchContours(welder.Points, allEdges, tol.CollinearDotThreshold);
        if (openCount > 0) flags |= MeshSliceFlags.OpenContour;
        if (ambiguousCount > 0) flags |= MeshSliceFlags.AmbiguousJunction;

        var bounds = Rect2D.Empty;
        foreach (var c in contours) bounds = bounds.Union(c.BoundsMm);

        MeshSliceOutcome outcome;
        string? diagnostic = null;
        if (contours.IsEmpty)
        {
            if (tangentVerts > 0 || tangentEdges > 0)
            {
                outcome = MeshSliceOutcome.Tangent;
                diagnostic = $"Plane touches mesh tangentially ({tangentVerts} vertices, {tangentEdges} edges) with zero cross-section area.";
            }
            else if (coplanarTris > 0)
            {
                outcome = MeshSliceOutcome.Coplanar;
                diagnostic = $"Plane is coplanar with {coplanarTris} triangle(s) but produced no boundary contour.";
            }
            else
            {
                outcome = MeshSliceOutcome.EmptyMiss;
            }
        }
        else if (coplanarTris > 0 && strictlyCrossingTris == 0)
        {
            outcome = MeshSliceOutcome.Coplanar;
            diagnostic = $"Coplanar face slice ({coplanarTris} coplanar triangles).";
        }
        else
        {
            outcome = MeshSliceOutcome.Section;
            var notes = new List<string>(4);
            if (coplanarTris > 0) notes.Add($"{coplanarTris} coplanar triangle(s)");
            if (openCount > 0) notes.Add($"{openCount} open contour(s)");
            if (ambiguousCount > 0) notes.Add($"{ambiguousCount} ambiguous junction(s)");
            if (degenSkipped > 0) notes.Add($"{degenSkipped} degenerate triangle(s) skipped");
            if (notes.Count > 0) diagnostic = string.Join("; ", notes) + ".";
        }

        return new MeshPlacementSlice(
            placement.Id, placement.PartId, name, role, material, sensitive,
            mesh.Id, mesh.RotationSteps, placement.WorldTransform,
            outcome, flags, contours, bounds,
            triCount, intersectingTris, coplanarTris, tangentVerts, tangentEdges, degenSkipped,
            rawCount, allEdges.Count, duplicateEdgesRemoved,
            openCount, holeCount, ambiguousCount, weldTol, diagnostic);
    }

    private static RawSegment2D OrientSegment(
        Vec2D a, Vec2D b, Vec3D faceNormal, Vec3D localNormal, Vec3D localU, Vec3D localV, bool fromCoplanar)
    {
        // Outward face normal cross plane normal gives CCW boundary tangent around filled solid (CW around hole).
        // Note: AxisU x AxisV = -Normal for X-Z plane (U=+X, V=+Z, N=+Y => V x U = +Y).
        Vec3D tangent3 = faceNormal.Cross(localNormal);
        Vec2D tangent2 = new(tangent3.Dot(localU), tangent3.Dot(localV));
        if (tangent2.LengthSquared <= 1e-24)
            return new RawSegment2D(a, b, fromCoplanar, HasPreferredDirection: false);
        double align = (b - a).Dot(tangent2);
        return align >= 0.0
            ? new RawSegment2D(a, b, fromCoplanar, HasPreferredDirection: true)
            : new RawSegment2D(b, a, fromCoplanar, HasPreferredDirection: true);
    }

    private static Vec3D IntersectEdge(Vec3D a, double da, Vec3D b, double db)
    {
        double denom = da - db;
        double t = Math.Abs(denom) <= 1e-30 ? 0.5 : Math.Clamp(da / denom, 0.0, 1.0);
        return new Vec3D(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t);
    }

    private static (ImmutableArray<MeshContour2D> Contours, int OpenCount, int AmbiguousCount, int HoleCount) StitchContours(
        List<Vec2D> points, List<SegmentEdge> edges, double collinearDotThreshold)
    {
        if (edges.Count == 0)
            return (ImmutableArray<MeshContour2D>.Empty, 0, 0, 0);

        var adjacency = new Dictionary<int, List<SegmentEdge>>();
        void Attach(int v, SegmentEdge e)
        {
            if (!adjacency.TryGetValue(v, out var list))
                adjacency[v] = list = [];
            list.Add(e);
        }
        foreach (var e in edges)
        {
            Attach(e.Start, e);
            Attach(e.End, e);
        }

        int ambiguousCount = adjacency.Values.Count(list => list.Count > 2);
        var built = new List<(List<Vec2D> Pts, bool Closed, bool FromCoplanar)>();

        SegmentEdge? PickNext(int current, Vec2D incomingDir, bool preferDirected)
        {
            if (!adjacency.TryGetValue(current, out var incident)) return null;
            SegmentEdge? best = null;
            double bestScore = double.NegativeInfinity;
            foreach (var e in incident)
            {
                if (e.Used) continue;
                int next = e.Start == current ? e.End : e.Start;
                var dir = points[next] - points[current];
                double len = dir.Length;
                if (len <= 0.0) continue;
                dir = dir * (1.0 / len);
                double dot = incomingDir.LengthSquared > 0.0 ? incomingDir.Dot(dir) : 0.0;
                double dirBonus = preferDirected && e.HasPreferredDirection && e.Start == current ? 0.25 : 0.0;
                double score = dot + dirBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = e;
                }
            }
            return best;
        }

        // First trace open chains starting from odd-degree (degree 1) vertices so true open paths don't get broken mid-way.
        foreach (var kv in adjacency.OrderBy(k => k.Key))
        {
            if (kv.Value.Count != 1) continue;
            var first = kv.Value[0];
            if (first.Used) continue;
            TraceFrom(first, kv.Key, points, PickNext, built);
        }

        // Then trace all remaining edges into closed cycles (or open chains if branched).
        foreach (var e in edges)
        {
            if (e.Used) continue;
            TraceFrom(e, e.Start, points, PickNext, built);
        }

        // Simplify strictly collinear redundant intermediate vertices (keeping corners intact).
        var contours = ImmutableArray.CreateBuilder<MeshContour2D>(built.Count);
        var rawClosed = new List<(ImmutableArray<Vec2D> Pts, double Area, Rect2D Bounds, bool FromCoplanar)>();
        int openCount = 0;

        foreach (var (pts, closed, fromCoplanar) in built)
        {
            var simplified = SimplifyCollinear(pts, closed, collinearDotThreshold);
            if (simplified.Length < (closed ? 3 : 2)) continue;
            var bounds = Rect2D.FromPoints(simplified);
            if (closed)
            {
                double area = ComputeSignedArea(simplified);
                rawClosed.Add((simplified, area, bounds, fromCoplanar));
            }
            else
            {
                openCount++;
                contours.Add(new MeshContour2D(simplified, IsClosed: false, IsHole: false, SignedAreaMm2: 0.0, bounds, fromCoplanar));
            }
        }

        // Determine hole status using BOTH orientation and even-odd containment depth so coplanar/open-wound loops
        // still classify nested holes accurately.
        int holeCount = 0;
        for (int i = 0; i < rawClosed.Count; i++)
        {
            var loop = rawClosed[i];
            int nestingDepth = 0;
            var probe = PickInteriorOrVertexProbe(loop.Pts);
            for (int j = 0; j < rawClosed.Count; j++)
            {
                if (i == j) continue;
                var other = rawClosed[j];
                if (Math.Abs(other.Area) <= Math.Abs(loop.Area)) continue;
                if (!other.Bounds.Contains(probe, 1e-6)) continue;
                if (PointInPolygonEvenOdd(other.Pts, probe)) nestingDepth++;
            }
            bool isHole = (nestingDepth % 2 == 1) || (loop.Area < 0.0 && rawClosed.Any(o => o != loop && Math.Abs(o.Area) > Math.Abs(loop.Area) && o.Bounds.Contains(probe, 1e-6) && PointInPolygonEvenOdd(o.Pts, probe)));
            if (isHole) holeCount++;
            contours.Add(new MeshContour2D(loop.Pts, IsClosed: true, IsHole: isHole, loop.Area, loop.Bounds, loop.FromCoplanar));
        }

        // Sort deterministic: outer loops largest first, then holes, then open chains.
        var ordered = contours
            .OrderByDescending(c => c.IsClosed)
            .ThenBy(c => c.IsHole)
            .ThenByDescending(c => Math.Abs(c.SignedAreaMm2))
            .ThenBy(c => c.BoundsMm.MinX)
            .ThenBy(c => c.BoundsMm.MinZ)
            .ToImmutableArray();

        return (ordered, openCount, ambiguousCount, holeCount);
    }

    private static void TraceFrom(
        SegmentEdge first,
        int startVertex,
        List<Vec2D> points,
        Func<int, Vec2D, bool, SegmentEdge?> pickNext,
        List<(List<Vec2D> Pts, bool Closed, bool FromCoplanar)> output)
    {
        var pts = new List<Vec2D>();
        first.Used = true;
        int current = first.Start == startVertex ? first.End : first.Start;
        bool fromCoplanar = first.FromCoplanar;
        pts.Add(points[startVertex]);
        pts.Add(points[current]);
        Vec2D incomingDir = (points[current] - points[startVertex]);
        double len = incomingDir.Length;
        incomingDir = len > 0.0 ? incomingDir * (1.0 / len) : Vec2D.Zero;

        bool closed = false;
        while (true)
        {
            if (current == startVertex)
            {
                closed = true;
                pts.RemoveAt(pts.Count - 1);
                break;
            }
            var nextEdge = pickNext(current, incomingDir, true);
            if (nextEdge is null) break;
            nextEdge.Used = true;
            fromCoplanar &= nextEdge.FromCoplanar;
            int nextVertex = nextEdge.Start == current ? nextEdge.End : nextEdge.Start;
            var step = points[nextVertex] - points[current];
            double stepLen = step.Length;
            incomingDir = stepLen > 0.0 ? step * (1.0 / stepLen) : Vec2D.Zero;
            current = nextVertex;
            if (current == startVertex)
            {
                closed = true;
                break;
            }
            pts.Add(points[current]);
        }

        output.Add((pts, closed, fromCoplanar));
    }

    private static ImmutableArray<Vec2D> SimplifyCollinear(List<Vec2D> pts, bool closed, double dotThreshold)
    {
        if (pts.Count < 3) return pts.ToImmutableArray();
        var current = new List<Vec2D>(pts);
        bool changed = true;
        while (changed && current.Count >= (closed ? 4 : 3))
        {
            changed = false;
            int n = current.Count;
            var keep = new List<Vec2D>(n);
            for (int i = 0; i < n; i++)
            {
                if (!closed && (i == 0 || i == n - 1))
                {
                    keep.Add(current[i]);
                    continue;
                }
                Vec2D prev = current[(i - 1 + n) % n];
                Vec2D curr = current[i];
                Vec2D next = current[(i + 1) % n];
                Vec2D d1 = curr - prev;
                Vec2D d2 = next - curr;
                double l1 = d1.Length, l2 = d2.Length;
                if (l1 <= 1e-12 || l2 <= 1e-12)
                {
                    changed = true;
                    continue;
                }
                double dot = (d1.Dot(d2)) / (l1 * l2);
                if (dot >= dotThreshold)
                {
                    changed = true;
                    continue;
                }
                keep.Add(curr);
            }
            current = keep;
        }
        return current.ToImmutableArray();
    }

    private static Vec2D PickInteriorOrVertexProbe(ImmutableArray<Vec2D> pts) => pts[0];

    public static bool PointInPolygonEvenOdd(ImmutableArray<Vec2D> poly, Vec2D pt)
    {
        bool inside = false;
        int n = poly.Length;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            var a = poly[i];
            var b = poly[j];
            bool straddles = (a.Z > pt.Z) != (b.Z > pt.Z);
            if (!straddles) continue;
            double xInt = (b.X - a.X) * (pt.Z - a.Z) / (b.Z - a.Z) + a.X;
            if (pt.X < xInt) inside = !inside;
        }
        return inside;
    }

    public static double ComputeSignedArea(ImmutableArray<Vec2D> pts)
    {
        int n = pts.Length;
        if (n < 3) return 0.0;
        double sum = 0.0;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % n];
            sum += a.X * b.Z - b.X * a.Z;
        }
        return 0.5 * sum;
    }

    private static bool ValidatePlaneTransform(SchematicPlaneTransform p, out string? error)
    {
        error = null;
        if (!p.OriginWorldMm.IsFinite || !p.NormalWorld.IsFinite || !p.AxisUWorld.IsFinite || !p.AxisVWorld.IsFinite ||
            !double.IsFinite(p.SignedOffsetMm))
        {
            error = "Section plane contains non-finite coordinates.";
            return false;
        }
        if (Math.Abs(p.NormalWorld.Length - 1.0) > 1e-6 ||
            Math.Abs(p.AxisUWorld.Length - 1.0) > 1e-6 ||
            Math.Abs(p.AxisVWorld.Length - 1.0) > 1e-6)
        {
            error = "Section plane basis vectors must be unit length.";
            return false;
        }
        if (Math.Abs(p.NormalWorld.Dot(p.AxisUWorld)) > 1e-6 ||
            Math.Abs(p.NormalWorld.Dot(p.AxisVWorld)) > 1e-6 ||
            Math.Abs(p.AxisUWorld.Dot(p.AxisVWorld)) > 1e-6)
        {
            error = "Section plane basis vectors must be mutually orthogonal.";
            return false;
        }
        return true;
    }

    private static double ComputeLocalMaxAbsCoord(BoundingBox3D b)
    {
        if (b.IsEmpty) return 1.0;
        double m = 1.0;
        m = Math.Max(m, Math.Abs(b.MinMm.X)); m = Math.Max(m, Math.Abs(b.MaxMm.X));
        m = Math.Max(m, Math.Abs(b.MinMm.Y)); m = Math.Max(m, Math.Abs(b.MaxMm.Y));
        m = Math.Max(m, Math.Abs(b.MinMm.Z)); m = Math.Max(m, Math.Abs(b.MaxMm.Z));
        return m;
    }

    private static bool BoundsCanReachPlane(BoundingBox3D b, Vec3D localOrigin, Vec3D localNormal, double tol)
    {
        double minD = double.PositiveInfinity;
        double maxD = double.NegativeInfinity;
        for (int i = 0; i < 8; i++)
        {
            var pt = new Vec3D(
                (i & 1) == 0 ? b.MinMm.X : b.MaxMm.X,
                (i & 2) == 0 ? b.MinMm.Y : b.MaxMm.Y,
                (i & 4) == 0 ? b.MinMm.Z : b.MaxMm.Z);
            double d = (pt - localOrigin).Dot(localNormal);
            if (d < minD) minD = d;
            if (d > maxD) maxD = d;
        }
        return minD <= tol && maxD >= -tol;
    }

    private static string ReadString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static string ReadMaterialName(JsonElement el) =>
        el.TryGetProperty("material", out var m) && m.ValueKind == JsonValueKind.Object ? ReadString(m, "name") : string.Empty;

    /// <summary>
    /// Simple O(1) spatial hash welder snapping 2D cut endpoints within <paramref name="weldTol"/> mm
    /// while preserving the exact double-precision coordinates of the first representative point.
    /// </summary>
    private sealed class SpatialVertexWelder
    {
        private readonly double _tol;
        private readonly double _tolSq;
        private readonly double _invCell;
        private readonly Dictionary<(long X, long Z), List<int>> _grid = new();

        public List<Vec2D> Points { get; } = new();

        public SpatialVertexWelder(double weldTol)
        {
            _tol = Math.Max(1e-12, weldTol);
            _tolSq = _tol * _tol;
            _invCell = 1.0 / _tol;
        }

        public int GetOrAdd(Vec2D p)
        {
            long cx = (long)Math.Floor(p.X * _invCell);
            long cz = (long)Math.Floor(p.Z * _invCell);
            for (long dx = -1; dx <= 1; dx++)
            {
                for (long dz = -1; dz <= 1; dz++)
                {
                    if (!_grid.TryGetValue((cx + dx, cz + dz), out var bucket)) continue;
                    foreach (int idx in bucket)
                    {
                        if ((Points[idx] - p).LengthSquared <= _tolSq)
                            return idx;
                    }
                }
            }
            int newIdx = Points.Count;
            Points.Add(p);
            var cell = (cx, cz);
            if (!_grid.TryGetValue(cell, out var list))
                _grid[cell] = list = [];
            list.Add(newIdx);
            return newIdx;
        }
    }
}
