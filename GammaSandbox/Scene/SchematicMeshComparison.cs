using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

namespace GammaSandbox.Scene;

public enum MeshComparisonStatus
{
    Pass,
    PassEmpty,
    FailOffset,
    FailMissingMesh,
    FailUnexpectedMesh,
    FailTopology,
    FailIncompleteMesh,
    SkippedProjected,
    SkippedMarker,
    SkippedUnsupportedAnalytic,
    SkippedIncompatibleFrame,
    MeshOnlyAnalyticUnsupported
}

public sealed record MeshComparisonTolerances(
    double PlanarToleranceMm = 2e-3,
    double RelativePlanarTolerance = 2e-6,
    double ChordSafetyMultiplier = 1.25,
    double ChordAbsoluteFloorMm = 2e-3,
    int AnalyticArcSamplesPerQuarter = 32,
    double AnalyticLineSampleStepMm = 2.0)
{
    public static MeshComparisonTolerances Default { get; } = new();
}

/// <summary>
/// Per-part / per-placement comparison between the analytic <see cref="SchematicModel2D"/>
/// and the independently sliced native Geant4 triangle mesh on the exact same plane.
/// Separates planar edge errors from faceted curvature chord errors.
/// </summary>
public sealed record MeshComparisonRow(
    string PartId,
    string? PlacementId,
    CoordinateFrame ReferenceFrame,
    string Units,
    MeshComparisonStatus Status,
    bool IsApplicable,
    bool Passed,
    bool HasCurvedAnalytic,
    int AnalyticContourCount,
    int MeshContourCount,
    int AnalyticHoleCount,
    int MeshHoleCount,
    double AnalyticToMeshMaxMm,
    double MeshToAnalyticMaxMm,
    double PlanarEdgeErrorMm,
    double PlanarToleranceMm,
    double CurvedChordErrorMm,
    double ExpectedChordBoundMm,
    double AnalyticAreaMm2,
    double MeshAreaMm2,
    double AreaDeltaMm2,
    MeshSliceFlags SliceFlags,
    string? Reason);

public sealed record MeshComparisonReport(
    SectionPlaneSpec PlaneSpec,
    SchematicPlaneTransform? ActiveDetectorPlane,
    bool HasSingleCompatiblePlane,
    string? IncompatibleAssemblyReason,
    string? GeometryBuildId,
    string? PhysicalDigest,
    MeshComparisonTolerances Tolerances,
    ImmutableArray<MeshComparisonRow> Rows,
    ImmutableArray<string> NonComparableNotes)
{
    public int ApplicableCount => Rows.Count(r => r.IsApplicable);
    public int PassedCount => Rows.Count(r => r.IsApplicable && r.Passed);
    public int FailedCount => Rows.Count(r => r.IsApplicable && !r.Passed);
    public int SkippedCount => Rows.Count(r => !r.IsApplicable);
    public bool AllApplicablePassed => FailedCount == 0;
}

/// <summary>
/// Compares <see cref="SchematicModel2D"/> shapes against <see cref="MeshCrossSectionResult"/> contours
/// on the same registered plane, strictly without using the mesh to derive inspector measurements
/// or claiming equivalence for projected silhouettes, zero-thickness markers or unsupported parts.
/// </summary>
internal static class SchematicMeshComparison
{
    public static bool ArePlanesCoplanar(SchematicPlaneTransform a, SchematicPlaneTransform b, double tolMm = 1e-4, double normalDotTol = 1e-6)
    {
        double dot = Math.Abs(a.NormalWorld.Dot(b.NormalWorld));
        if (dot < 1.0 - normalDotTol) return false;
        double dist = Math.Abs((b.EffectiveOriginWorldMm - a.EffectiveOriginWorldMm).Dot(a.NormalWorld));
        return dist <= tolMm;
    }

    /// <summary>
    /// Compares a <see cref="SchematicModel2D"/> against the independently sliced mesh contours.
    /// Notice: caller passes the mesh result already sliced on the model's registered detector/world plane.
    /// </summary>
    public static MeshComparisonReport Compare(
        SchematicModel2D model,
        MeshCrossSectionResult meshSlice,
        NativeGeometryScene? nativeScene = null,
        MeshComparisonTolerances? tolerances = null,
        MeshCrossSectionResult? environmentMeshSlice = null)
    {
        var tol = tolerances ?? MeshComparisonTolerances.Default;
        var rows = ImmutableArray.CreateBuilder<MeshComparisonRow>();
        var notes = ImmutableArray.CreateBuilder<string>();

        if (!model.IsValid || model.ActivePlane is null || !meshSlice.IsValid || meshSlice.Plane is null)
        {
            string reason = !model.IsValid
                ? "Analytic schematic model is invalid or unavailable."
                : meshSlice.Error ?? "Mesh cross-section plane is invalid.";
            notes.Add(reason);
            return new MeshComparisonReport(
                model.ActivePlaneSpec, model.ActivePlane, HasSingleCompatiblePlane: false,
                IncompatibleAssemblyReason: reason, model.GeometryBuildId, model.PhysicalDigest,
                tol, rows.ToImmutable(), notes.ToImmutable());
        }

        // Verify plane registration matches before claiming any boundary agreement.
        if (!ArePlanesCoplanar(model.ActivePlane, meshSlice.Plane))
        {
            string mismatch = "Analytic model and mesh cross-section planes are not coplanar; comparison refused.";
            notes.Add(mismatch);
            return new MeshComparisonReport(
                model.ActivePlaneSpec, model.ActivePlane, HasSingleCompatiblePlane: false,
                IncompatibleAssemblyReason: mismatch, model.GeometryBuildId, model.PhysicalDigest,
                tol, rows.ToImmutable(), notes.ToImmutable());
        }

        bool isWorld = model.ActivePlaneSpec.Mode == SectionFrameMode.WorldSection;
        var worldXZ = SchematicPlaneTransform.WorldXZ(0.0);
        bool envCompatibleWithActive = isWorld || ArePlanesCoplanar(model.ActivePlane, worldXZ);
        bool hasAnyEnvPlacement = meshSlice.PlacementSlices.Any(p => IsEnvironmentPlacement(p.PartId, p.PlacementName));
        string? incompatibleAssemblyReason = (envCompatibleWithActive || !hasAnyEnvPlacement)
            ? null
            : "Assembly has no single compatible section plane: detector uses detector-local X–Z through its placement while environment outlines use World X–Z.";
        if (incompatibleAssemblyReason is not null)
            notes.Add(incompatibleAssemblyReason);

        var shapesByPlacement = new Dictionary<string, List<SchematicShape2D>>(StringComparer.Ordinal);
        var shapesWithoutPlacement = new List<SchematicShape2D>();
        foreach (var s in model.Shapes)
        {
            if (!string.IsNullOrEmpty(s.PlacementId))
            {
                if (!shapesByPlacement.TryGetValue(s.PlacementId, out var list))
                    shapesByPlacement[s.PlacementId] = list = [];
                list.Add(s);
            }
            else
            {
                shapesWithoutPlacement.Add(s);
            }
        }

        // Emit explicit skip rows for abstract markers (zero-thickness source emission planes / standoffs).
        foreach (var marker in shapesWithoutPlacement)
        {
            if (marker.Classification == SchematicElementClassification.AbstractMarker || marker.IsZeroThickness)
            {
                rows.Add(SkippedRow(marker.PartId, null, marker.ReferenceFrame,
                    MeshComparisonStatus.SkippedMarker,
                    marker.ExclusionReason ?? "Zero-thickness marker or abstract symbol has no solid mesh."));
            }
            else if (marker.Classification == SchematicElementClassification.ProjectedSilhouette)
            {
                rows.Add(SkippedRow(marker.PartId, null, marker.ReferenceFrame,
                    MeshComparisonStatus.SkippedProjected,
                    marker.ExclusionReason ?? "Projected silhouette is not a physical cross-section."));
            }
            else
            {
                rows.Add(SkippedRow(marker.PartId, null, marker.ReferenceFrame,
                    MeshComparisonStatus.SkippedUnsupportedAnalytic,
                    marker.ExclusionReason ?? "Analytic shape has no placement identity for mesh pairing."));
            }
        }

        // Also explicitly report zero-thickness emission regions from native descriptor (they have no physical solid).
        if (nativeScene is not null && nativeScene.EmissionRegions.ValueKind == JsonValueKind.Array &&
            !rows.Any(r => r.Status == MeshComparisonStatus.SkippedMarker))
        {
            foreach (var region in nativeScene.EmissionRegions.EnumerateArray())
            {
                string kind = region.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
                double height = region.TryGetProperty("heightMm", out var h) ? h.GetDouble() : 0.0;
                if (kind is "disk" or "point" || height <= 0.0)
                {
                    string pid = region.TryGetProperty("semanticPartId", out var sp) ? sp.GetString() ?? "source" : "source";
                    rows.Add(SkippedRow(pid, null,
                        isWorld ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                        MeshComparisonStatus.SkippedMarker,
                        $"Emission region ({kind}, zero thickness) is generator metadata with no physical solid to slice."));
                }
            }
        }

        var placementRadiusHint = BuildRadiusHintByPlacement(nativeScene);
        var envSliceLookup = environmentMeshSlice?.IsValid == true
            ? environmentMeshSlice.PlacementSlices.ToDictionary(p => p.PlacementId, StringComparer.Ordinal)
            : null;
        var detSliceLookup = meshSlice.PlacementSlices.ToDictionary(p => p.PlacementId, StringComparer.Ordinal);
        var nativePlacementLookup = nativeScene?.Placements.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var handledPlacements = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rawMeshPlacement in meshSlice.PlacementSlices)
        {
            handledPlacements.Add(rawMeshPlacement.PlacementId);
            shapesByPlacement.TryGetValue(rawMeshPlacement.PlacementId, out var matchedShapes);
            var primaryShape = matchedShapes?.FirstOrDefault();
            bool isEnvPlacement = IsEnvironmentPlacement(rawMeshPlacement.PartId, rawMeshPlacement.PlacementName);
            var meshPlacement = (!isWorld && isEnvPlacement && envSliceLookup is not null &&
                                 envSliceLookup.TryGetValue(rawMeshPlacement.PlacementId, out var mappedEnv))
                ? mappedEnv
                : rawMeshPlacement;
            var frame = isWorld
                ? CoordinateFrame.WorldRightHandedZUpMm
                : (isEnvPlacement ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm);
            var comparePlane = (!isWorld && isEnvPlacement && envCompatibleWithActive && environmentMeshSlice?.Plane is not null)
                ? environmentMeshSlice.Plane
                : model.ActivePlane;

            if (!isWorld && isEnvPlacement && !envCompatibleWithActive)
            {
                rows.Add(SkippedRow(meshPlacement.PartId, meshPlacement.PlacementId, frame,
                    MeshComparisonStatus.SkippedIncompatibleFrame,
                    "Environment solid sits on World X–Z; detector schematic plane is offset or rotated out of World X–Z."));
                continue;
            }

            if (primaryShape is not null)
            {
                if (primaryShape.Classification == SchematicElementClassification.ProjectedSilhouette)
                {
                    rows.Add(SkippedRow(primaryShape.PartId, meshPlacement.PlacementId, frame,
                        MeshComparisonStatus.SkippedProjected,
                        primaryShape.ExclusionReason ?? "Projected silhouette is not a physical cut; excluded from comparison."));
                    continue;
                }
                if (primaryShape.Classification == SchematicElementClassification.AbstractMarker || primaryShape.IsZeroThickness)
                {
                    rows.Add(SkippedRow(primaryShape.PartId, meshPlacement.PlacementId, frame,
                        MeshComparisonStatus.SkippedMarker,
                        primaryShape.ExclusionReason ?? "Abstract zero-thickness marker; excluded from comparison."));
                    continue;
                }
                if (primaryShape.Classification == SchematicElementClassification.Unsupported)
                {
                    if (!meshPlacement.IsMeshAvailable)
                    {
                        rows.Add(SkippedRow(primaryShape.PartId, meshPlacement.PlacementId, frame,
                            MeshComparisonStatus.SkippedUnsupportedAnalytic,
                            $"{primaryShape.ExclusionReason ?? "Unsupported analytic solid."} Mesh also unavailable: {meshPlacement.Diagnostic}"));
                    }
                    else
                    {
                        rows.Add(new MeshComparisonRow(
                            primaryShape.PartId, meshPlacement.PlacementId, frame, "mm",
                            MeshComparisonStatus.MeshOnlyAnalyticUnsupported,
                            IsApplicable: false, Passed: true, HasCurvedAnalytic: false,
                            AnalyticContourCount: 0, MeshContourCount: meshPlacement.Contours.Length,
                            AnalyticHoleCount: 0, MeshHoleCount: meshPlacement.HoleCount,
                            0, 0, 0, 0, 0, 0, 0, SumSignedArea(meshPlacement.Contours), 0,
                            meshPlacement.Flags,
                            $"Analytic cut unavailable ({primaryShape.ExclusionReason ?? "unsupported"}); showing native mesh contour for reference only."));
                    }
                    continue;
                }
            }

            if (!meshPlacement.IsMeshAvailable)
            {
                rows.Add(new MeshComparisonRow(
                    primaryShape?.PartId ?? meshPlacement.PartId, meshPlacement.PlacementId, frame, "mm",
                    MeshComparisonStatus.FailIncompleteMesh,
                    IsApplicable: true, Passed: false, HasCurvedAnalytic: false,
                    AnalyticContourCount: primaryShape?.Contours.Length ?? 0, MeshContourCount: 0,
                    AnalyticHoleCount: primaryShape?.Contours.Count(c => c.IsHole) ?? 0, MeshHoleCount: 0,
                    0, 0, 0, 0, 0, 0,
                    primaryShape is null ? 0 : SumAnalyticArea(primaryShape.Contours), 0, 0,
                    meshPlacement.Flags,
                    meshPlacement.Diagnostic ?? "Native mesh missing for physical placement."));
                continue;
            }

            // Collect comparable analytic contours (empty if legitimately missed by the plane).
            var analyticContours = primaryShape is { IsCrossSectionComparable: true }
                ? primaryShape.Contours
                : ImmutableArray<SchematicContour2D>.Empty;
            // Match SchematicModelBuilder's EvenOdd material exclusion (e.g. VialOuter \ VialMatrix, DeadLayer \ Crystal):
            // MeshCrossSectionSlicer stays purely per-solid, while material-section comparison excludes placed daughters'
            // sliced mesh contours when the native placement has physical daughters with solid slices.
            var meshContoursBuilder = ImmutableArray.CreateBuilder<MeshContour2D>();
            meshContoursBuilder.AddRange(meshPlacement.Contours.Where(c => c.IsClosed));
            if (nativePlacementLookup is not null &&
                nativePlacementLookup.TryGetValue(meshPlacement.PlacementId, out var nativePl) &&
                nativePl.DaughterIds.Length > 0)
            {
                var lookup = (!isWorld && isEnvPlacement && envSliceLookup is not null) ? envSliceLookup : detSliceLookup;
                foreach (string childId in nativePl.DaughterIds)
                {
                    if (!lookup.TryGetValue(childId, out var childSlice) || !childSlice.IsMeshAvailable) continue;
                    // Only subtract real solid daughters that exist in the analytic model as comparable solids (matches SchematicModelBuilder line 725).
                    if (!shapesByPlacement.TryGetValue(childId, out var childShapes) || !childShapes.Any(cs => cs.IsCrossSectionComparable)) continue;
                    foreach (var cc in childSlice.Contours)
                        if (cc.IsClosed)
                            meshContoursBuilder.Add(cc with { IsHole = !cc.IsHole });
                }
            }
            var meshContours = meshContoursBuilder.ToImmutable();
            var meshOpenContours = meshPlacement.Contours.Where(c => !c.IsClosed).ToImmutableArray();

            if (analyticContours.IsEmpty && meshContours.IsEmpty && meshOpenContours.IsEmpty)
            {
                // Legitimate empty cut on both sides (e.g., World Y=0 on a crystal at Y=50 mm, or tangent miss).
                string note = meshPlacement.Outcome == MeshSliceOutcome.Tangent
                    ? "Tangent contact with zero cross-section area on both analytic and mesh."
                    : "Both analytic solid and native mesh miss this section plane (legitimate empty cut).";
                rows.Add(new MeshComparisonRow(
                    primaryShape?.PartId ?? meshPlacement.PartId, meshPlacement.PlacementId, frame, "mm",
                    MeshComparisonStatus.PassEmpty,
                    IsApplicable: true, Passed: true, HasCurvedAnalytic: false,
                    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                    meshPlacement.Flags, note));
                continue;
            }

            if (analyticContours.IsEmpty && (!meshContours.IsEmpty || !meshOpenContours.IsEmpty))
            {
                rows.Add(new MeshComparisonRow(
                    meshPlacement.PartId, meshPlacement.PlacementId, frame, "mm",
                    MeshComparisonStatus.FailUnexpectedMesh,
                    IsApplicable: true, Passed: false, HasCurvedAnalytic: false,
                    0, meshPlacement.Contours.Length, 0, meshPlacement.HoleCount,
                    0, 0, 0, 0, 0, 0, 0, SumSignedArea(meshPlacement.Contours), SumSignedArea(meshPlacement.Contours),
                    meshPlacement.Flags,
                    "Native mesh produced contours where the analytic model predicted an empty miss."));
                continue;
            }

            if (!analyticContours.IsEmpty && meshContours.IsEmpty && meshOpenContours.IsEmpty)
            {
                rows.Add(new MeshComparisonRow(
                    primaryShape!.PartId, meshPlacement.PlacementId, frame, "mm",
                    MeshComparisonStatus.FailMissingMesh,
                    IsApplicable: true, Passed: false, HasCurvedAnalytic: HasCurvedEdges(analyticContours),
                    analyticContours.Length, 0, analyticContours.Count(c => c.IsHole), 0,
                    0, 0, 0, 0, 0, 0, SumAnalyticArea(analyticContours), 0, -SumAnalyticArea(analyticContours),
                    meshPlacement.Flags,
                    "Analytic model produced a physical section contour but the native mesh yielded none."));
                continue;
            }

            // Full bidirectional boundary distance comparison separating planar error from curved chord error!
            int analyticHoles = analyticContours.Count(c => c.IsHole);
            int meshHoles = meshContours.Count(c => c.IsHole);

            var meshSegsRaw = ExtractMeshSegments(meshContours.Concat(meshOpenContours));
            var rawAnalyticSegs = ExtractAnalyticSegments(analyticContours, tol.AnalyticArcSamplesPerQuarter);

            // Distinguish true enclosed holes (e.g. hollow_box, hollow_sphere, VialOuter\VialMatrix)
            // from boundary-breaking EvenOdd boolean cutouts (e.g. open-bottom HPGe coaxial bore or Well bore,
            // where Geant4's boolean mesh forms 1 connected U/∩ loop rather than 2 nested loops).
            bool hasBoundaryBreakingCutout = HasBoundaryBreakingCutout(analyticContours, rawAnalyticSegs);
            bool topologyOk;
            string? topologyFailReason = null;
            if (!meshOpenContours.IsEmpty)
            {
                topologyOk = false;
                topologyFailReason = $"Mesh produced {meshOpenContours.Length} open contour(s).";
            }
            else if (!hasBoundaryBreakingCutout)
            {
                topologyOk = analyticHoles == meshHoles && analyticContours.Length == meshContours.Length;
                if (!topologyOk)
                    topologyFailReason = $"Topology mismatch: analytic {analyticContours.Length} contours ({analyticHoles} holes) vs mesh {meshContours.Length} closed ({meshHoles} holes), {meshOpenContours.Length} open.";
            }
            else
            {
                // For open boolean cutouts, verify EvenOdd membership parity at interior/cutout probes!
                topologyOk = CheckEvenOddMembershipParity(analyticContours, meshContours, out topologyFailReason);
            }

            var analyticSegs = hasBoundaryBreakingCutout
                ? FilterToEvenOddBoundarySegments(rawAnalyticSegs, analyticContours)
                : rawAnalyticSegs;
            var meshSegs = hasBoundaryBreakingCutout
                ? FilterMeshToEvenOddBoundarySegments(meshSegsRaw, meshContours)
                : meshSegsRaw;

            // Detect curved boundary semantics: either the analytic contour contains arcs (e.g. axial cylinder/sphere cut)
            // OR the cut passes through the curved lateral wall of a cylindrical/conical/spherical solid (e.g. chord at Y=25).
            double? curvedRadiusMm = placementRadiusHint.TryGetValue(meshPlacement.PlacementId, out var rHint) ? rHint : null;
            bool cutHitsCurvedWall = curvedRadiusMm.HasValue && meshPlacement.RotationSteps > 0;
            bool hasArcs = HasCurvedEdges(analyticContours);
            double expectedChordMm = cutHitsCurvedWall
                ? curvedRadiusMm!.Value * (1.0 - Math.Cos(Math.PI / meshPlacement.RotationSteps))
                : 0.0;
            // Chord tolerance applies strictly to curved lateral edges (vertical edges of cylinder cut at Y != 0,
            // or circular arcs); planar axial end-caps and boxes use strict planar tolerance!
            double maxCoordMm = ComputeMaxCoord(analyticContours, meshPlacement.BoundsMm);
            double planarTolMm = Math.Max(tol.PlanarToleranceMm, tol.RelativePlanarTolerance * maxCoordMm);
            double chordBoundMm = cutHitsCurvedWall
                ? Math.Max(tol.ChordAbsoluteFloorMm, expectedChordMm * tol.ChordSafetyMultiplier + planarTolMm)
                : planarTolMm;

            double aToMMax = 0.0, planarMax = 0.0, curvedMax = 0.0;
            // For !hasArcs && cutHitsCurvedWall (e.g. cylinder cut parallel to its axis at Y=25 or Y=50),
            // horizontal end-cap segments meet the faceted lateral wall at their endpoints.
            // A corner overhang along the cap tangent (with zero perpendicular Z error) is a chord error,
            // whereas any perpendicular cap shift (e.g. 0.70->1.00 mm fill defect) is a strict planar error.
            var curvedAnalyticSegs = cutHitsCurvedWall && !hasArcs
                ? analyticSegs.Where(s => IsVerticalOrCurvedEdge(s.A, s.B, meshPlacement, comparePlane)).ToList()
                : null;
            var planarAnalyticSegs = cutHitsCurvedWall && !hasArcs
                ? analyticSegs.Where(s => !IsVerticalOrCurvedEdge(s.A, s.B, meshPlacement, comparePlane)).ToList()
                : null;

            var analyticPolysForMouth = hasBoundaryBreakingCutout
                ? analyticContours.Where(c => c.IsClosed).Select(c => c.Flatten(24)).ToList()
                : null;
            bool IsRealBoundaryPoint(Vec2D p, Vec2D segA, Vec2D segB)
            {
                if (analyticPolysForMouth is null) return true;
                var dir = segB - segA;
                double len = dir.Length;
                if (len <= 1e-12) return false;
                var nrm = new Vec2D(-dir.Z / len, dir.X / len);
                const double eps = 2e-4;
                bool p1 = false, p2 = false;
                var q1 = p + eps * nrm;
                var q2 = p - eps * nrm;
                foreach (var poly in analyticPolysForMouth)
                {
                    if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(poly, q1)) p1 = !p1;
                    if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(poly, q2)) p2 = !p2;
                }
                return p1 != p2;
            }

            foreach (var seg in analyticSegs)
            {
                bool isCurvedSeg = hasArcs
                    ? seg.IsCurved
                    : (cutHitsCurvedWall && IsVerticalOrCurvedEdge(seg.A, seg.B, meshPlacement, comparePlane));
                int steps = seg.IsCurved ? 1 : Math.Max(1, (int)Math.Ceiling((seg.B - seg.A).Length / tol.AnalyticLineSampleStepMm));
                for (int i = 0; i <= steps; i++)
                {
                    double t = (double)i / steps;
                    var p = new Vec2D(seg.A.X + (seg.B.X - seg.A.X) * t, seg.A.Z + (seg.B.Z - seg.A.Z) * t);
                    if (hasBoundaryBreakingCutout && i > 0 && i < steps && !IsRealBoundaryPoint(p, seg.A, seg.B))
                        continue;
                    if (hasBoundaryBreakingCutout && (i == 0 || i == steps))
                    {
                        var dir = seg.B - seg.A;
                        double len = dir.Length;
                        if (len > 1e-4)
                        {
                            var inset = i == 0 ? p + (Math.Min(1e-3, len * 0.05) / len) * dir : p - (Math.Min(1e-3, len * 0.05) / len) * dir;
                            if (!IsRealBoundaryPoint(inset, seg.A, seg.B)) continue;
                        }
                    }
                    double d = MinDistanceToSegments(p, meshSegs);
                    if (d > aToMMax) aToMMax = d;
                    if (isCurvedSeg)
                    {
                        if (d > curvedMax) curvedMax = d;
                    }
                    else if (cutHitsCurvedWall && !hasArcs && (i == 0 || i == steps) && curvedAnalyticSegs is { Count: > 0 })
                    {
                        // Endpoint shared with a curved side wall: perpendicular distance to matching mesh cap line is planar;
                        // tangential overhang belongs to curved chord error.
                        double perp = Math.Min(d, MinPerpendicularDistanceToParallelLine(p, seg.A, seg.B, meshSegs));
                        if (perp > planarMax) planarMax = perp;
                        if (d > curvedMax) curvedMax = d;
                    }
                    else if (cutHitsCurvedWall && !hasArcs && d > planarTolMm)
                    {
                        // Even interior cap sample near a shrunk inscribed chord can miss the shorter mesh cap segment;
                        // separate its true perpendicular cap offset (planar) from tangential inset (chord).
                        double perp = Math.Min(d, MinPerpendicularDistanceToParallelLine(p, seg.A, seg.B, meshSegs));
                        if (perp <= planarTolMm)
                        {
                            if (perp > planarMax) planarMax = perp;
                            if (d > curvedMax) curvedMax = d;
                        }
                        else if (d > planarMax) planarMax = d;
                    }
                    else
                    {
                        if (d > planarMax) planarMax = d;
                    }
                }
            }

            var meshPolysForMouth = hasBoundaryBreakingCutout
                ? meshContours.Where(c => c.IsClosed).Select(c => c.PointsMm).ToList()
                : null;
            bool IsRealMeshBoundaryPoint(Vec2D p, Vec2D segA, Vec2D segB)
            {
                if (meshPolysForMouth is null) return true;
                var dir = segB - segA;
                double len = dir.Length;
                if (len <= 1e-12) return false;
                var nrm = new Vec2D(-dir.Z / len, dir.X / len);
                const double eps = 2e-4;
                bool p1 = false, p2 = false;
                var q1 = p + eps * nrm;
                var q2 = p - eps * nrm;
                foreach (var poly in meshPolysForMouth)
                {
                    if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(poly, q1)) p1 = !p1;
                    if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(poly, q2)) p2 = !p2;
                }
                return p1 != p2;
            }

            double mToAMax = 0.0;
            foreach (var seg in meshSegs)
            {
                foreach (var p in new[] { seg.A, seg.B, 0.5 * (seg.A + seg.B) })
                {
                    if (hasBoundaryBreakingCutout)
                    {
                        var dir = seg.B - seg.A;
                        double len = dir.Length;
                        if (len > 1e-4)
                        {
                            var probe = (p == seg.A) ? p + (Math.Min(1e-3, len * 0.05) / len) * dir
                                      : (p == seg.B) ? p - (Math.Min(1e-3, len * 0.05) / len) * dir
                                      : p;
                            if (!IsRealMeshBoundaryPoint(probe, seg.A, seg.B)) continue;
                        }
                    }
                    var (d, nearestIsCurved) = MinDistanceToAnalytic(p, analyticSegs, hasArcs, cutHitsCurvedWall, meshPlacement, comparePlane);
                    if (d > mToAMax) mToAMax = d;
                    if (nearestIsCurved)
                    {
                        if (d > curvedMax) curvedMax = d;
                    }
                    else if (cutHitsCurvedWall && !hasArcs && planarAnalyticSegs is { Count: > 0 } && d > planarTolMm)
                    {
                        // Mesh cap vertex inset radially from analytic cap corner: check perpendicular error to analytic cap line.
                        double perp = Math.Min(d, MinDistanceToInfiniteLines(p, planarAnalyticSegs));
                        if (perp <= planarTolMm)
                        {
                            if (perp > planarMax) planarMax = perp;
                            if (d > curvedMax) curvedMax = d;
                        }
                        else if (d > planarMax) planarMax = d;
                    }
                    else
                    {
                        if (d > planarMax) planarMax = d;
                    }
                }
            }

            // Guard: when a cylinder is cut at a non-zero Y offset (chord), the two lateral facets intersect at
            // x_facet = ±R * cos(pi/N)/... which can exceed the radial sagitta R*(1-cos(pi/N)) near grazing chords!
            // Compute the exact grazing chord bound when the solid is rotated/offset parallel to the plane normal.
            if (!hasArcs && cutHitsCurvedWall)
            {
                double localDist = Math.Abs(comparePlane.SignedDistanceToPlane(meshPlacement.WorldTransform.TranslationMm));
                if (localDist > 1e-6 && localDist < curvedRadiusMm!.Value - 1e-4)
                {
                    double exactHalfChord = Math.Sqrt(curvedRadiusMm.Value * curvedRadiusMm.Value - localDist * localDist);
                    double inscribedR = curvedRadiusMm.Value * Math.Cos(Math.PI / meshPlacement.RotationSteps);
                    double minHalfChord = Math.Sqrt(Math.Max(0.0, inscribedR * inscribedR - localDist * localDist));
                    double secantChordDelta = Math.Abs(exactHalfChord - minHalfChord);
                    chordBoundMm = Math.Max(chordBoundMm, secantChordDelta * tol.ChordSafetyMultiplier + planarTolMm);
                }
            }

            double aArea = SumAnalyticArea(analyticContours);
            double mArea = SumSignedArea(meshContours);
            double areaDelta = Math.Abs(mArea) - Math.Abs(aArea);

            bool planarOk = planarMax <= planarTolMm;
            bool curvedOk = !cutHitsCurvedWall || curvedMax <= chordBoundMm;
            bool passed = topologyOk && planarOk && curvedOk;

            MeshComparisonStatus status;
            string? reason = null;
            if (!topologyOk)
            {
                status = MeshComparisonStatus.FailTopology;
                reason = topologyFailReason ?? $"Topology mismatch: analytic {analyticContours.Length} contours ({analyticHoles} holes) vs mesh {meshContours.Length} closed ({meshHoles} holes), {meshOpenContours.Length} open.";
            }
            else if (!planarOk || !curvedOk)
            {
                status = MeshComparisonStatus.FailOffset;
                reason = !planarOk
                    ? $"Planar edge error {planarMax:G5} mm exceeds tolerance {planarTolMm:G5} mm."
                    : $"Curved chord error {curvedMax:G5} mm exceeds bound {chordBoundMm:G5} mm (N={meshPlacement.RotationSteps}).";
            }
            else
            {
                status = MeshComparisonStatus.Pass;
            }

            rows.Add(new MeshComparisonRow(
                primaryShape!.PartId, meshPlacement.PlacementId, frame, "mm",
                status, IsApplicable: true, Passed: passed,
                HasCurvedAnalytic: hasArcs || cutHitsCurvedWall,
                AnalyticContourCount: analyticContours.Length,
                MeshContourCount: meshContours.Length + meshOpenContours.Length,
                AnalyticHoleCount: analyticHoles,
                MeshHoleCount: meshHoles,
                AnalyticToMeshMaxMm: aToMMax,
                MeshToAnalyticMaxMm: mToAMax,
                PlanarEdgeErrorMm: planarMax,
                PlanarToleranceMm: planarTolMm,
                CurvedChordErrorMm: curvedMax,
                ExpectedChordBoundMm: cutHitsCurvedWall ? chordBoundMm : 0.0,
                AnalyticAreaMm2: Math.Abs(aArea),
                MeshAreaMm2: Math.Abs(mArea),
                AreaDeltaMm2: areaDelta,
                SliceFlags: meshPlacement.Flags,
                Reason: reason));
        }

        // Catch any comparable analytic shape whose placement was completely absent from the mesh slice!
        foreach (var kv in shapesByPlacement)
        {
            if (handledPlacements.Contains(kv.Key)) continue;
            foreach (var shape in kv.Value)
            {
                if (!shape.IsCrossSectionComparable) continue;
                rows.Add(new MeshComparisonRow(
                    shape.PartId, shape.PlacementId, shape.ReferenceFrame, "mm",
                    MeshComparisonStatus.FailMissingMesh,
                    IsApplicable: true, Passed: false, HasCurvedAnalytic: HasCurvedEdges(shape.Contours),
                    shape.Contours.Length, 0, shape.Contours.Count(c => c.IsHole), 0,
                    0, 0, 0, 0, 0, 0, SumAnalyticArea(shape.Contours), 0, -SumAnalyticArea(shape.Contours),
                    MeshSliceFlags.MissingMesh,
                    "Placement present in analytic model is missing from the native mesh slice."));
            }
        }

        return new MeshComparisonReport(
            model.ActivePlaneSpec, model.ActivePlane,
            HasSingleCompatiblePlane: envCompatibleWithActive,
            IncompatibleAssemblyReason: incompatibleAssemblyReason,
            model.GeometryBuildId, model.PhysicalDigest,
            tol, rows.ToImmutable(), notes.ToImmutable());
    }

    /// <summary>
    /// Computes the exact analytic chord sagitta formula R * (1 - cos(pi / N)) for curvature tests.
    /// </summary>
    public static double TheoreticalCylinderSagittaMm(double radiusMm, int rotationSteps) =>
        rotationSteps > 0 ? radiusMm * (1.0 - Math.Cos(Math.PI / rotationSteps)) : 0.0;

    private readonly record struct Seg2D(Vec2D A, Vec2D B, bool IsCurved);

    private static List<Seg2D> ExtractMeshSegments(IEnumerable<MeshContour2D> contours)
    {
        var segs = new List<Seg2D>();
        foreach (var c in contours)
        {
            int n = c.PointsMm.Length;
            int limit = c.IsClosed ? n : n - 1;
            for (int i = 0; i < limit; i++)
                segs.Add(new Seg2D(c.PointsMm[i], c.PointsMm[(i + 1) % n], IsCurved: false));
        }
        return segs;
    }

    private static List<Seg2D> ExtractAnalyticSegments(ImmutableArray<SchematicContour2D> contours, int arcStepsPerQuarter)
    {
        var segs = new List<Seg2D>();
        foreach (var c in contours)
        {
            Vec2D prev = c.StartMm;
            foreach (var cmd in c.Commands)
            {
                if (cmd.Kind == SchematicPathSegmentKind.Line || cmd.ArcRadiusMm <= 0.0 || Math.Abs(cmd.ArcSweepRad) <= 1e-12)
                {
                    if ((cmd.EndMm - prev).LengthSquared > 1e-20)
                        segs.Add(new Seg2D(prev, cmd.EndMm, IsCurved: false));
                    prev = cmd.EndMm;
                    continue;
                }
                int steps = Math.Max(4, (int)Math.Ceiling(Math.Abs(cmd.ArcSweepRad) / (0.5 * Math.PI) * arcStepsPerQuarter));
                Vec2D arcPrev = prev;
                for (int i = 1; i <= steps; i++)
                {
                    double a = cmd.ArcStartRad + cmd.ArcSweepRad * ((double)i / steps);
                    var next = new Vec2D(cmd.ArcCenterMm.X + cmd.ArcRadiusMm * Math.Cos(a),
                                         cmd.ArcCenterMm.Z + cmd.ArcRadiusMm * Math.Sin(a));
                    if ((next - arcPrev).LengthSquared > 1e-20)
                        segs.Add(new Seg2D(arcPrev, next, IsCurved: true));
                    arcPrev = next;
                }
                prev = cmd.EndMm;
            }
            if (c.IsClosed && (c.StartMm - prev).LengthSquared > 1e-20)
                segs.Add(new Seg2D(prev, c.StartMm, IsCurved: false));
        }
        return segs;
    }

    private static bool IsVerticalOrCurvedEdge(Vec2D a, Vec2D b, MeshPlacementSlice placement, SchematicPlaneTransform plane)
    {
        var dir = b - a;
        double len = dir.Length;
        if (len <= 1e-12) return false;
        dir = dir * (1.0 / len);
        // Project the solid's local Z (cylinder/cone symmetry axis) into the active section plane.
        var axisZWorld = placement.WorldTransform.TransformDirection(Vec3D.UnitZ);
        var axisZPlane = new Vec2D(axisZWorld.Dot(plane.AxisUWorld), axisZWorld.Dot(plane.AxisVWorld));
        double zLen = axisZPlane.Length;
        if (zLen <= 1e-6) return true; // Plane is perpendicular to solid axis -> entire cut is a circle/curved rim!
        axisZPlane = axisZPlane * (1.0 / zLen);
        // Lateral wall edges and rounded bullet/dome chords are non-perpendicular to the symmetry axis;
        // flat radial end-cap faces sit strictly perpendicular (|dot| ~ 0) and remain under strict planar tolerance.
        return Math.Abs(dir.Dot(axisZPlane)) > 0.01;
    }

    private static double MinDistanceToSegments(Vec2D p, List<Seg2D> segs)
    {
        double bestSq = double.PositiveInfinity;
        foreach (var s in segs)
        {
            double dSq = PointToSegmentDistSq(p, s.A, s.B);
            if (dSq < bestSq) bestSq = dSq;
        }
        return double.IsFinite(bestSq) ? Math.Sqrt(bestSq) : double.PositiveInfinity;
    }

    private static (double Dist, bool IsCurved) MinDistanceToAnalytic(
        Vec2D p, List<Seg2D> segs, bool hasArcs, bool cutHitsCurvedWall, MeshPlacementSlice placement, SchematicPlaneTransform plane)
    {
        double bestSq = double.PositiveInfinity;
        bool bestCurved = false;
        foreach (var s in segs)
        {
            double dSq = PointToSegmentDistSq(p, s.A, s.B);
            if (dSq < bestSq)
            {
                bestSq = dSq;
                bestCurved = hasArcs ? s.IsCurved : (cutHitsCurvedWall && IsVerticalOrCurvedEdge(s.A, s.B, placement, plane));
            }
        }
        return (double.IsFinite(bestSq) ? Math.Sqrt(bestSq) : double.PositiveInfinity, bestCurved);
    }

    private static double PointToSegmentDistSq(Vec2D p, Vec2D a, Vec2D b)
    {
        Vec2D ab = b - a;
        double lenSq = ab.LengthSquared;
        if (lenSq <= 1e-24) return (p - a).LengthSquared;
        double t = Math.Clamp((p - a).Dot(ab) / lenSq, 0.0, 1.0);
        Vec2D proj = new(a.X + ab.X * t, a.Z + ab.Z * t);
        return (p - proj).LengthSquared;
    }

    private static double MinPerpendicularDistanceToParallelLine(Vec2D p, Vec2D refA, Vec2D refB, List<Seg2D> segs)
    {
        Vec2D rDir = refB - refA;
        double rLen = rDir.Length;
        if (rLen <= 1e-12) return double.PositiveInfinity;
        rDir = rDir * (1.0 / rLen);
        double best = double.PositiveInfinity;
        foreach (var s in segs)
        {
            Vec2D sd = s.B - s.A;
            double sLen = sd.Length;
            if (sLen <= 1e-12) continue;
            sd = sd * (1.0 / sLen);
            if (Math.Abs(sd.Dot(rDir)) < 0.999) continue;
            // Perpendicular distance from point p to the infinite line of parallel segment s.
            double perp = Math.Abs((p - s.A).Cross(sd));
            if (perp < best) best = perp;
        }
        return best;
    }

    private static double MinDistanceToInfiniteLines(Vec2D p, List<Seg2D> segs)
    {
        double best = double.PositiveInfinity;
        foreach (var s in segs)
        {
            Vec2D sd = s.B - s.A;
            double sLen = sd.Length;
            if (sLen <= 1e-12) continue;
            sd = sd * (1.0 / sLen);
            double perp = Math.Abs((p - s.A).Cross(sd));
            if (perp < best) best = perp;
        }
        return best;
    }

    private static bool HasCurvedEdges(ImmutableArray<SchematicContour2D> contours) =>
        contours.Any(c => c.Commands.Any(cmd => cmd.Kind == SchematicPathSegmentKind.Arc));

    private static double SumSignedArea(ImmutableArray<MeshContour2D> contours)
    {
        double sum = 0.0;
        foreach (var c in contours)
            if (c.IsClosed) sum += c.IsHole ? -Math.Abs(c.SignedAreaMm2) : Math.Abs(c.SignedAreaMm2);
        return sum;
    }

    private static double SumAnalyticArea(ImmutableArray<SchematicContour2D> contours)
    {
        double sum = 0.0;
        foreach (var c in contours)
            if (c.IsClosed) sum += c.IsHole ? -Math.Abs(c.ComputeSignedAreaMm2(32)) : Math.Abs(c.ComputeSignedAreaMm2(32));
        return sum;
    }

    private static bool HasBoundaryBreakingCutout(ImmutableArray<SchematicContour2D> contours, List<Seg2D> _)
    {
        var holes = contours.Where(c => c.IsClosed && c.IsHole).ToList();
        if (holes.Count == 0) return false;
        var outers = contours.Where(c => c.IsClosed && !c.IsHole).ToList();
        if (outers.Count == 0) return false;

        foreach (var h in holes)
        {
            var hPts = h.Flatten(12);
            foreach (var p in hPts)
            {
                // A strict enclosed hole sits strictly inside an outer loop with every vertex away from outer edges.
                bool touchesOuterBoundary = false;
                bool insideAnyOuter = false;
                foreach (var o in outers)
                {
                    var oPts = o.Flatten(12);
                    if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(oPts, p))
                        insideAnyOuter = true;
                    for (int i = 0; i < oPts.Length; i++)
                    {
                        if (Math.Sqrt(PointToSegmentDistSq(p, oPts[i], oPts[(i + 1) % oPts.Length])) <= 1e-3)
                        {
                            touchesOuterBoundary = true;
                            break;
                        }
                    }
                    if (touchesOuterBoundary) break;
                }
                if (touchesOuterBoundary || !insideAnyOuter)
                    return true;
            }
        }
        return false;
    }

    private static List<Seg2D> FilterToEvenOddBoundarySegments(List<Seg2D> segs, ImmutableArray<SchematicContour2D> contours)
    {
        var polys = contours.Where(c => c.IsClosed).Select(c => c.Flatten(24)).ToList();
        bool InEvenOdd(Vec2D p)
        {
            bool inside = false;
            foreach (var poly in polys)
                if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(poly, p))
                    inside = !inside;
            return inside;
        }

        // First split or sample: drop any segment whose midpoint has identical EvenOdd state on both sides ±eps
        // (i.e. canceled overlapping seam across an open boolean cutout mouth!).
        var kept = new List<Seg2D>(segs.Count);
        foreach (var s in segs)
        {
            Vec2D d = s.B - s.A;
            double len = d.Length;
            if (len <= 1e-12) continue;
            Vec2D n = new(-d.Z / len, d.X / len);
            Vec2D mid = 0.5 * (s.A + s.B);
            double eps = Math.Min(1e-3, Math.Max(1e-5, len * 0.05));
            // Sample 3 interior points in case one endpoint/midpoint coincides with a crossing.
            int boundaryVotes = 0;
            foreach (double t in new[] { 0.25, 0.5, 0.75 })
            {
                Vec2D pt = new(s.A.X + d.X * t, s.A.Z + d.Z * t);
                if (InEvenOdd(pt + eps * n) != InEvenOdd(pt - eps * n))
                    boundaryVotes++;
            }
            if (boundaryVotes > 0)
                kept.Add(s);
        }
        return kept;
    }

    private static List<Seg2D> FilterMeshToEvenOddBoundarySegments(List<Seg2D> segs, ImmutableArray<MeshContour2D> contours)
    {
        var polys = contours.Where(c => c.IsClosed).Select(c => c.PointsMm).ToList();
        bool InEvenOdd(Vec2D p)
        {
            bool inside = false;
            foreach (var poly in polys)
                if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(poly, p))
                    inside = !inside;
            return inside;
        }
        var kept = new List<Seg2D>(segs.Count);
        foreach (var s in segs)
        {
            Vec2D d = s.B - s.A;
            double len = d.Length;
            if (len <= 1e-12) continue;
            Vec2D n = new(-d.Z / len, d.X / len);
            double eps = Math.Min(1e-3, Math.Max(1e-5, len * 0.05));
            int boundaryVotes = 0;
            foreach (double t in new[] { 0.25, 0.5, 0.75 })
            {
                Vec2D pt = new(s.A.X + d.X * t, s.A.Z + d.Z * t);
                if (InEvenOdd(pt + eps * n) != InEvenOdd(pt - eps * n))
                    boundaryVotes++;
            }
            if (boundaryVotes > 0)
                kept.Add(s);
        }
        return kept;
    }

    private static bool CheckEvenOddMembershipParity(
        ImmutableArray<SchematicContour2D> analyticContours,
        ImmutableArray<MeshContour2D> meshContours,
        out string? failReason)
    {
        failReason = null;
        var aPolys = analyticContours.Where(c => c.IsClosed).Select(c => c.Flatten(24)).ToList();
        var mPolys = meshContours.Where(c => c.IsClosed).Select(c => c.PointsMm).ToList();

        bool InList(List<ImmutableArray<Vec2D>> list, Vec2D pt)
        {
            bool inside = false;
            foreach (var p in list)
                if (MeshCrossSectionSlicer.PointInPolygonEvenOdd(p, pt))
                    inside = !inside;
            return inside;
        }

        // Probe the centroid/bbox interior of every cutout contour plus a sparse interior grid
        // well away from the curved faceted rim so a filled bore or missing cavity fails immediately!
        var bounds = Rect2D.Empty;
        foreach (var c in analyticContours) bounds = bounds.Union(c.ExactBoundsMm);
        if (bounds.IsEmpty) return true;

        var probes = new List<Vec2D>();
        foreach (var h in analyticContours.Where(c => c.IsClosed && c.IsHole))
        {
            var hb = h.ExactBoundsMm;
            probes.Add(hb.Center);
            probes.Add(new Vec2D(hb.Center.X, hb.MinZ + 0.25 * hb.Height));
            probes.Add(new Vec2D(hb.Center.X, hb.MinZ + 0.75 * hb.Height));
        }

        foreach (var probe in probes)
        {
            bool inA = InList(aPolys, probe);
            bool inM = InList(mPolys, probe);
            if (inA != inM)
            {
                failReason = $"Boolean cutout parity mismatch at ({probe.X:G5}, {probe.Z:G5}) mm: analytic inside={inA}, mesh inside={inM}.";
                return false;
            }
        }
        return true;
    }

    private static double ComputeMaxCoord(ImmutableArray<SchematicContour2D> contours, Rect2D meshBounds)
    {
        var r = meshBounds;
        foreach (var c in contours) r = r.Union(c.ExactBoundsMm);
        if (r.IsEmpty) return 1.0;
        return Math.Max(1.0, Math.Max(Math.Max(Math.Abs(r.MinX), Math.Abs(r.MaxX)), Math.Max(Math.Abs(r.MinZ), Math.Abs(r.MaxZ))));
    }

    private static Dictionary<string, double> BuildRadiusHintByPlacement(NativeGeometryScene? scene)
    {
        var map = new Dictionary<string, double>(StringComparer.Ordinal);
        if (scene is null) return map;
        foreach (var p in scene.Placements)
        {
            if (!p.Descriptor.TryGetProperty("shape", out var shape)) continue;
            double? r = ExtractMaxCurvedRadius(shape);
            if (r.HasValue && r.Value > 0.0) map[p.Id] = r.Value;
        }
        return map;
    }

    private static double? ExtractMaxCurvedRadius(JsonElement shape, int depth = 0)
    {
        if (depth >= 16 || !shape.TryGetProperty("kind", out var k)) return null;
        return k.GetString() switch
        {
            "tube" => shape.GetProperty("outerRadiusMm").GetDouble(),
            "cone" => Math.Max(shape.GetProperty("outerRadiusBottomMm").GetDouble(), shape.GetProperty("outerRadiusTopMm").GetDouble()),
            "sphere" => shape.GetProperty("outerRadiusMm").GetDouble(),
            "polycone" => shape.GetProperty("profileZInnerOuterMm").EnumerateArray().Max(row => row[2].GetDouble()),
            "G4SubtractionSolid" or "G4UnionSolid" or "G4IntersectionSolid" => MaxNullable(
                ExtractMaxCurvedRadius(shape.GetProperty("left"), depth + 1),
                ExtractMaxCurvedRadius(shape.GetProperty("right"), depth + 1)),
            "transformed" => ExtractMaxCurvedRadius(shape.GetProperty("operand"), depth + 1),
            _ => null
        };
    }

    private static double? MaxNullable(double? a, double? b) =>
        a.HasValue && b.HasValue ? Math.Max(a.Value, b.Value) : (a ?? b);

    private static bool IsEnvironmentPlacement(string partId, string name) =>
        partId is "room" or "bench" or "shield" or "liner" or "inner" ||
        partId.StartsWith("object/", StringComparison.Ordinal) ||
        name.StartsWith("LeadShield_", StringComparison.Ordinal) ||
        name.StartsWith("SnLiner_", StringComparison.Ordinal) ||
        name.StartsWith("CuLiner_", StringComparison.Ordinal);

    private static MeshComparisonRow SkippedRow(
        string partId, string? placementId, CoordinateFrame frame, MeshComparisonStatus status, string reason) => new(
        partId, placementId, frame, "mm", status, IsApplicable: false, Passed: true, HasCurvedAnalytic: false,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, MeshSliceFlags.None, reason);
}
