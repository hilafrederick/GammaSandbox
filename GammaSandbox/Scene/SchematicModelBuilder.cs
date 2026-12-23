using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

/// <summary>
/// Builds a pure double-precision 2D technical schematic model and Parts index from a validated
/// GeometryRequest and optional NativeGeometryScene.
/// Native constructed solids, effective dimensions, materials and emission regions take priority;
/// the validated offline analytic path handles draft/offline states without double clamping.
/// </summary>
internal static class SchematicModelBuilder
{
    private const double TwoPi = 2.0 * Math.PI;
    private const double DegToRad = Math.PI / 180.0;

    public static SchematicModel2D Build(
        NativeGeometryScene? nativeScene,
        GeometryRequest? request,
        SectionPlaneSpec? planeSpec = null,
        string? sourceDisplayLabel = null,
        IReadOnlySet<string>? overlappingCustomObjectIds = null,
        IReadOnlySet<string>? hiddenCustomObjectIds = null)
    {
        var spec = planeSpec ?? SectionPlaneSpec.DefaultDetectorXZ;
        var overlaps = overlappingCustomObjectIds ?? ImmutableHashSet<string>.Empty;
        var hidden = hiddenCustomObjectIds ?? ImmutableHashSet<string>.Empty;

        // Invalid Setup input must never silently present stale geometry as valid.
        if (request is not null && !request.IsValid)
            return SchematicModel2D.Invalid(spec, request.ValidationIssues, request.Digest);

        if (nativeScene is null && request is null)
            return SchematicModel2D.Invalid(spec, ["No geometry request or native scene is available."]);

        var warnings = ImmutableArray.CreateBuilder<SchematicWarning>();

        // Refuse to combine a stale native scene with a different request digest.
        bool useNative = nativeScene is not null;
        if (nativeScene is not null && request is not null && nativeScene.MeshKey.RequestDigest != request.Digest)
        {
            warnings.Add(new SchematicWarning(
                "staleNativeScene",
                "Native geometry digest does not match the current request; using validated offline analytic model."));
            useNative = false;
        }

        string label = ResolveSourceLabel(sourceDisplayLabel, request);

        return useNative
            ? BuildFromNative(nativeScene!, request, spec, label, overlaps, hidden, warnings)
            : BuildOfflineAnalytic(request!, spec, label, overlaps, hidden, warnings);
    }

    private static SchematicModel2D BuildFromNative(
        NativeGeometryScene scene,
        GeometryRequest? request,
        SectionPlaneSpec spec,
        string sourceLabel,
        IReadOnlySet<string> overlaps,
        IReadOnlySet<string> hidden,
        ImmutableArray<SchematicWarning>.Builder warnings)
    {
        var detEnv = scene.Placements.FirstOrDefault(p => PlacementName(p) == "DetectorEnvelope_Phys");
        var inactiveHost = scene.Placements.FirstOrDefault(p => PlacementName(p) == "InactiveHost_Phys");
        var crystalPlacement = scene.Placements.FirstOrDefault(p => p.PartId == "crystal");
        // DetectorEnvelope_Phys is translated by zEnvMid (half the asymmetric housing/PMT span).
        // The logical detector-local origin (where Crystal_Phys or InactiveHost_Phys sits at z=0) is detOffset.
        RigidTransform3D detWorld = request?.ResolvedDimensions is { } rd
            ? rd.Detector.WorldTransform
            : inactiveHost?.WorldTransform ?? crystalPlacement?.WorldTransform ?? detEnv?.WorldTransform ?? RigidTransform3D.Identity;

        if (!TryResolvePlanes(spec, detWorld, out var activePlane, out var envPlane, out var planeError))
            return SchematicModel2D.Invalid(spec, [planeError!], request?.Digest ?? scene.MeshKey.RequestDigest);

        bool isWorldSection = spec.Mode == SectionFrameMode.WorldSection;
        bool hasOutOfPlane = false;
        string? outOfPlaneNote = null;
        if (request?.Input is { } reqInput)
        {
            bool detOut = Math.Abs(reqInput.Detector.WorldPositionMm.Y) > 1e-4 || Math.Abs(reqInput.Detector.AzimuthPhiDeg) > 1e-4;
            bool srcOut = Math.Abs(reqInput.Source.DetectorLocalOffsetMm.Y) > 1e-4 || Math.Abs(reqInput.Source.AzimuthPhiDeg) > 1e-4;
            if (!isWorldSection && (detOut || srcOut))
            {
                hasOutOfPlane = true;
                outOfPlaneNote = BuildOutOfPlaneNote(reqInput.Detector, reqInput.Source);
            }
        }

        // Propagate any exporter warnings explicitly.
        if (scene.Warnings.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in scene.Warnings.EnumerateArray())
            {
                string code = w.TryGetProperty("code", out var cp) ? cp.GetString() ?? "nativeWarning" : "nativeWarning";
                string msg = w.TryGetProperty("message", out var mp) ? mp.GetString() ?? code : code;
                string? pid = w.TryGetProperty("placementId", out var pp) ? pp.GetString() : null;
                string? partId = pid is null ? null : scene.Placements.FirstOrDefault(x => x.Id == pid)?.PartId;
                warnings.Add(new SchematicWarning(code, msg, partId, pid));
            }
        }

        // Detect composite foil inversion strictly from constructed placement order relative to detector-facing front!
        var foilEnv = scene.Placements.FirstOrDefault(p => PlacementName(p) == "FoilDisk_Envelope_Phys");
        var foilPlacements = scene.Placements
            .Where(p => p.PartId.StartsWith("foil/", StringComparison.Ordinal))
            .OrderBy(p => p.Descriptor.TryGetProperty("copyNumber", out var c) ? c.GetInt32() : 0)
            .ToArray();
        bool isFoil = foilPlacements.Length > 0 && foilEnv is not null;
        bool isFoilInverted = false;
        double foilTotalMm = foilPlacements.Sum(p => NativeShapeHeight(p));
        double foilEmissionFromFrontMm = 0.0;
        if (isFoil)
        {
            Vec3D detSrcForward = request is not null
                ? detWorld.TransformDirection(Mat3D.FromYThenZDeg(request.Input.Source.TiltThetaDeg, request.Input.Source.AzimuthPhiDeg).Transform(Vec3D.UnitZ)).Normalized()
                : detWorld.TransformDirection(Vec3D.UnitZ).Normalized();
            Vec3D envZ = foilEnv!.WorldTransform.TransformDirection(Vec3D.UnitZ).Normalized();
            isFoilInverted = envZ.Dot(detSrcForward) < 0.0;
        }
        else if (request?.Input.Source.Encapsulation is { Enabled: true, Inverted: true })
        {
            isFoilInverted = true;
        }

        var shapes = ImmutableArray.CreateBuilder<SchematicShape2D>();
        var parts = ImmutableArray.CreateBuilder<SchematicPartEntry>();
        var partById = new Dictionary<string, SchematicPartEntry>(StringComparer.OrdinalIgnoreCase);
        var legend = ImmutableArray.CreateBuilder<SchematicLegendEntry>();
        var annotations = ImmutableArray.CreateBuilder<SchematicAnnotationAnchor>();
        bool hasUnsupported = false;
        bool isPartial = scene.Status.State == SceneTrustState.Partial ||
                         scene.Identity.Coverage == GeometryCoverageStatus.Partial;

        var customMetaById = request?.InspectorCustomObjects
            .ToDictionary(e => e.ObjectId, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, CustomObjectInspectorEntry>(StringComparer.OrdinalIgnoreCase);

        var envPlacementSet = new HashSet<string>(StringComparer.Ordinal);
        var shieldPlacements = new Dictionary<string, List<NativeGeometryPlacement>>(StringComparer.Ordinal);
        var roomPlacements = new List<NativeGeometryPlacement>();
        NativeGeometryPlacement? benchPlacement = null;
        NativeGeometryPlacement? boreParentDead = null;
        NativeSolidShape? boreCutSolid = null;
        var wellCrystalPlacement = (NativeGeometryPlacement?)null;
        NativeSolidShape? wellCutSolid = null;
        var shapeIndexByPlacement = new Dictionary<string, int>(StringComparer.Ordinal);
        var slicedContoursByPlacement = new Dictionary<string, ImmutableArray<SchematicContour2D>>(StringComparer.Ordinal);

        // Track detector-local bounds and source-local bounds strictly from real physical dimensions (never hulls).
        var detBounds = Rect2D.Empty;
        var srcBounds = Rect2D.Empty;
        var contentBounds = Rect2D.Empty;
        var worldBounds = Rect2D.Empty;

        foreach (var placement in scene.Placements)
        {
            string name = PlacementName(placement);
            string role = PlacementRole(placement);
            string matName = PlacementMaterialName(placement);
            bool sensitive = placement.Descriptor.TryGetProperty("sensitive", out var sp) && sp.GetBoolean();
            bool analyticComplete = !placement.Descriptor.TryGetProperty("analyticComplete", out var ac) || ac.GetBoolean();
            string objectId = placement.Descriptor.TryGetProperty("objectId", out var op) ? op.GetString() ?? "" : "";

            // Skip pure container/envelope/world voids from solid section shapes.
            if (role is "world" or "envelope" or "void")
            {
                continue;
            }

            bool isEnvPart = placement.PartId is "room" or "bench" ||
                             placement.PartId.StartsWith("object/", StringComparison.Ordinal) ||
                             name.StartsWith("CuLiner_", StringComparison.Ordinal) ||
                             name.StartsWith("SnLiner_", StringComparison.Ordinal) ||
                             name.StartsWith("LeadShield_", StringComparison.Ordinal);
            if (isEnvPart) envPlacementSet.Add(placement.Id);

            if (!isWorldSection && !string.IsNullOrEmpty(objectId) && hidden.Contains(objectId))
                continue;

            var targetPlane = isWorldSection ? activePlane! : (isEnvPart ? envPlane! : activePlane!);
            var refFrame = isWorldSection
                ? CoordinateFrame.WorldRightHandedZUpMm
                : (isEnvPart ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm);

            var solid = NativeSolidParser.Parse(placement.Descriptor.GetProperty("shape"));
            if (solid is NativeUnsupportedShape unsup || !analyticComplete)
            {
                hasUnsupported = true;
                isPartial = true;
                string reason = solid is NativeUnsupportedShape u
                    ? $"Unsupported native solid: {u.NativeType}"
                    : $"Incomplete analytic descriptor for {placement.PartId} ({name}).";
                var approxBounds = ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane);
                shapes.Add(new SchematicShape2D(
                    PartId: placement.PartId,
                    PlacementId: placement.Id,
                    Classification: SchematicElementClassification.Unsupported,
                    Provenance: SchematicProvenance.NativeConstructed,
                    LegendRole: SchematicLegendRole.Unsupported,
                    ReferenceFrame: refFrame,
                    MaterialKey: matName,
                    IsSensitiveVolume: sensitive,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    ExclusionReason: reason,
                    IsHatched: false,
                    CoverLeftHalf: false,
                    CoverRightHalf: false,
                    Contours: ImmutableArray<SchematicContour2D>.Empty,
                    ExactBoundsMm: approxBounds,
                    CustomObjectId: string.IsNullOrEmpty(objectId) ? null : objectId));
                if (!partById.ContainsKey(placement.PartId))
                {
                    var entry = new SchematicPartEntry(
                        Id: placement.PartId,
                        Name: string.IsNullOrEmpty(objectId) ? name : objectId,
                        DimensionsText: "Unsupported shape",
                        Dimensions: new PartDimensionsMetadata(false, Summary: "Unsupported shape"),
                        MaterialKey: matName,
                        SetupTarget: new SetupFieldTarget(isEnvPart ? SetupSection.Environment : SetupSection.Detector,
                            isEnvPart ? "SelectedCustomObject.XMm" : "DetectorRadiusMm",
                            string.IsNullOrEmpty(objectId) ? null : objectId),
                        Region: RegionFromRect(approxBounds),
                        Classification: SchematicElementClassification.Unsupported,
                        Provenance: SchematicProvenance.NativeConstructed,
                        ReferenceFrame: refFrame,
                        CoordinatesText: FormatWorldCoords(placement.WorldTransform.TranslationMm),
                        ProjectionTag: null,
                        IsSensitiveVolume: sensitive,
                        IsZeroThickness: false,
                        HasPhysicalSolid: true,
                        IsEnabled: true,
                        IsValid: false,
                        ExclusionReason: reason,
                        PlacementIds: ImmutableArray.Create(placement.Id),
                        ObjectId: string.IsNullOrEmpty(objectId) ? null : objectId);
                    partById[entry.Id] = entry;
                    parts.Add(entry);
                }
                continue;
            }

            // Capture HPGe bore and Well cut metadata directly from native boolean solids.
            if (name == "DeadLayer_Phys" && solid is NativeBooleanShape { OperationKind: "G4SubtractionSolid" } dlSub)
            {
                boreParentDead = placement;
                boreCutSolid = dlSub.Right;
            }
            if (name == "Crystal_Phys" && solid is NativeBooleanShape { OperationKind: "G4SubtractionSolid" } crSub &&
                request?.Input.Detector.Topology == "well_type")
            {
                wellCrystalPlacement = placement;
                wellCutSolid = crSub.Right;
            }

            // Track aggregated shield / room / bench placements for Parts index.
            if (name.StartsWith("CuLiner_", StringComparison.Ordinal)) AddGrouped(shieldPlacements, "inner", placement);
            else if (name.StartsWith("SnLiner_", StringComparison.Ordinal)) AddGrouped(shieldPlacements, "liner", placement);
            else if (name.StartsWith("LeadShield_", StringComparison.Ordinal)) AddGrouped(shieldPlacements, "shield", placement);
            else if (placement.PartId == "room") roomPlacements.Add(placement);
            else if (placement.PartId == "bench") benchPlacement = placement;

            bool isCustom = !string.IsNullOrEmpty(objectId);
            bool isOverlap = isCustom && overlaps.Contains(objectId);
            bool isSourcePart = placement.PartId is "source" or "matrix" or "active" or "cover" or "plug" or "backing" ||
                                placement.PartId.StartsWith("foil/", StringComparison.Ordinal);

            // Check whether a custom object is aligned to the section plane or must be rendered as a projected silhouette.
            SchematicElementClassification classification;
            NativeSliceResult slice;
            string? projectionTag = null;
            string? exclusionReason = null;

            if (isCustom)
            {
                string title = customMetaById.TryGetValue(objectId, out var meta) ? meta.DisplayName : objectId;
                bool aligned = NativeSolidSlicer.IsSolidAlignedInPlane(solid, placement.WorldTransform, targetPlane, out bool cRight, out bool cLeft);
                if (aligned)
                {
                    slice = NativeSolidSlicer.Slice(solid, placement.WorldTransform, targetPlane, true, title);
                    if (slice.Outcome == NativeSliceOutcome.Section)
                    {
                        classification = SchematicElementClassification.PhysicalSection;
                    }
                    else if (slice.Outcome == NativeSliceOutcome.EmptyMiss)
                    {
                        classification = SchematicElementClassification.PhysicalSection;
                        exclusionReason = slice.Reason ?? "Section plane does not intersect this solid.";
                    }
                    else
                    {
                        classification = SchematicElementClassification.Unsupported;
                        exclusionReason = slice.Reason;
                        hasUnsupported = true;
                        isPartial = true;
                    }
                }
                else if (isWorldSection)
                {
                    // In explicit WorldSection mode, try an exact analytic cut first (e.g. rotated box or sphere)!
                    slice = NativeSolidSlicer.Slice(solid, placement.WorldTransform, targetPlane, true, title);
                    if (slice.Outcome == NativeSliceOutcome.Section)
                    {
                        classification = SchematicElementClassification.PhysicalSection;
                    }
                    else if (slice.Outcome == NativeSliceOutcome.EmptyMiss)
                    {
                        classification = SchematicElementClassification.PhysicalSection;
                        exclusionReason = slice.Reason ?? "Section plane does not intersect this solid.";
                    }
                    else
                    {
                        // Analytic oblique cut unsupported (e.g., oblique cone/partial-phi cylinder):
                        // never fabricate a section; emit explicit unsupported cut reserved for 07A mesh overlay.
                        classification = SchematicElementClassification.Unsupported;
                        exclusionReason = slice.Reason ?? "Oblique analytic cut unavailable; compare with native mesh.";
                        hasUnsupported = true;
                        isPartial = true;
                    }
                }
                else
                {
                    // DetectorSchematic mode: off-axis (|Y|>1e-4) or out-of-plane rotated custom object -> projected silhouette.
                    double objY = placement.WorldTransform.TranslationMm.Y;
                    projectionTag = BuildProjectionTag(title, objY);
                    slice = NativeSolidSlicer.BuildProjectedHull(solid, placement.WorldTransform, targetPlane, projectionTag);
                    classification = SchematicElementClassification.ProjectedSilhouette;
                    exclusionReason = slice.Reason;
                }
            }
            else
            {
                // Non-custom physical solid: slice analytically in targetPlane.
                // Check if a source placement has out-of-plane offset/azimuth in DetectorSchematic mode.
                bool sourceOffPlane = false;
                double srcDist = targetPlane.SignedDistanceToPlane(placement.WorldTransform.TranslationMm);
                if (!isWorldSection && isSourcePart && request?.Input.Source is { } si)
                {
                    sourceOffPlane = Math.Abs(srcDist) > 1e-4 || Math.Abs(si.AzimuthPhiDeg) > 1e-4;
                }

                if (sourceOffPlane)
                {
                    // In DetectorSchematic convention, keep projected source visually aligned to the detector axial plane
                    // via its detector-local (X, Z) and source tilt, while explicitly tagging it as ProjectedSilhouette!
                    var srcTilt = request!.Input.Source.TiltThetaDeg;
                    var detLocal = detWorld.InverseTransformPoint(placement.WorldTransform.TranslationMm);
                    var projectedLocalPos = new Vec3D(detLocal.X, 0.0, detLocal.Z);
                    var projectedRot = Mat3D.Multiply(detWorld.Rotation, Mat3D.RotateY(srcTilt * DegToRad));
                    if (isFoilInverted) projectedRot = Mat3D.Multiply(projectedRot, Mat3D.RotateY(Math.PI));
                    var projectedWorld = new RigidTransform3D(detWorld.TransformPoint(projectedLocalPos), projectedRot);
                    slice = NativeSolidSlicer.Slice(solid, projectedWorld, targetPlane);
                    classification = SchematicElementClassification.ProjectedSilhouette;
                    projectionTag = Math.Abs(srcDist) > 1e-4
                        ? string.Create(CultureInfo.InvariantCulture, $"[proj · Y={request.Input.Source.DetectorLocalOffsetMm.Y:G3} mm]")
                        : string.Create(CultureInfo.InvariantCulture, $"[proj · φ={request.Input.Source.AzimuthPhiDeg:G3}°]");
                    exclusionReason = "Source is offset or rotated out of the detector schematic plane.";
                }
                else
                {
                    slice = NativeSolidSlicer.Slice(solid, placement.WorldTransform, targetPlane);
                    if (slice.Outcome == NativeSliceOutcome.Section)
                        classification = SchematicElementClassification.PhysicalSection;
                    else if (slice.Outcome == NativeSliceOutcome.EmptyMiss)
                    {
                        classification = SchematicElementClassification.PhysicalSection;
                        exclusionReason = slice.Reason ?? "Section plane does not intersect this solid.";
                    }
                    else
                    {
                        classification = SchematicElementClassification.Unsupported;
                        exclusionReason = slice.Reason;
                        hasUnsupported = true;
                        isPartial = true;
                    }
                }
            }

            var shapeBounds = ComputeContoursBounds(slice.Contours);
            var legendRole = MapNativeLegendRole(placement, name, sensitive, isOverlap);
            bool hatched = legendRole is SchematicLegendRole.ShieldLead or SchematicLegendRole.CountingRoom or
                           SchematicLegendRole.CountingTable || (isCustom && classification == SchematicElementClassification.PhysicalSection);

            if (slice.Contours.Length > 0 || classification == SchematicElementClassification.Unsupported)
            {
                if (classification == SchematicElementClassification.PhysicalSection && slice.Contours.Length > 0)
                {
                    shapeIndexByPlacement[placement.Id] = shapes.Count;
                    slicedContoursByPlacement[placement.Id] = slice.Contours;
                }
                shapes.Add(new SchematicShape2D(
                    PartId: NormalizePartId(placement, name),
                    PlacementId: placement.Id,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    LegendRole: legendRole,
                    ReferenceFrame: refFrame,
                    MaterialKey: matName,
                    IsSensitiveVolume: sensitive,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    ExclusionReason: exclusionReason,
                    IsHatched: hatched,
                    CoverLeftHalf: slice.CoverLeftHalf,
                    CoverRightHalf: slice.CoverRightHalf,
                    Contours: slice.Contours,
                    ExactBoundsMm: shapeBounds,
                    CustomObjectId: isCustom ? objectId : null,
                    ProjectionTag: projectionTag,
                    IsInverted: isSourcePart && isFoilInverted));
            }

            // Accumulate physical bounds (skipping empty misses / projections for physical dimensions).
            if (classification == SchematicElementClassification.PhysicalSection && !shapeBounds.IsEmpty)
            {
                worldBounds = worldBounds.Union(shapeBounds);
                if (isSourcePart) srcBounds = srcBounds.Union(shapeBounds);
                else if (!isEnvPart) detBounds = detBounds.Union(shapeBounds);
                if (!isEnvPart) contentBounds = contentBounds.Union(shapeBounds);
            }
            else if (!shapeBounds.IsEmpty)
            {
                worldBounds = worldBounds.Union(shapeBounds);
            }

            // Register direct single-placement Parts entries (custom objects, crystal, vial/matrix, foil layers, capsule layers, window, optical, pmt, dead/outer).
            if (isCustom)
            {
                var meta = customMetaById.TryGetValue(objectId, out var m) ? m : null;
                var dims = BuildExactDimensionsFromNativeSolid(solid, meta?.NormalizedShape);
                string dispName = meta?.DisplayName ?? objectId;
                var partRegion = RegionFromRect(!shapeBounds.IsEmpty ? shapeBounds : ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                string coords = string.Create(CultureInfo.InvariantCulture,
                    $"World XYZ ({placement.WorldTransform.TranslationMm.X:G8}, {placement.WorldTransform.TranslationMm.Y:G8}, {placement.WorldTransform.TranslationMm.Z:G8}) mm · {(classification == SchematicElementClassification.ProjectedSilhouette ? "projection" : "section")}\n{objectId}");
                var entry = new SchematicPartEntry(
                    Id: "object/" + objectId,
                    Name: dispName,
                    DimensionsText: dims.Summary,
                    Dimensions: dims,
                    MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Environment, "SelectedCustomObject.XMm", objectId),
                    Region: partRegion,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame,
                    CoordinatesText: coords,
                    ProjectionTag: projectionTag,
                    IsSensitiveVolume: false,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    IsEnabled: true,
                    IsValid: classification != SchematicElementClassification.Unsupported,
                    ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id),
                    ObjectId: objectId,
                    HasOutOfPlaneOffset: Math.Abs(placement.WorldTransform.TranslationMm.Y) > 1e-4);
                partById[entry.Id] = entry;
                parts.Add(entry);
                annotations.Add(new SchematicAnnotationAnchor(
                    entry.Id, partRegion.CenterMm, partRegion.Bounds, classification,
                    dispName, dims.Summary, matName, projectionTag, isOverlap, isOverlap ? 10 : 50));
            }
            else if (name.StartsWith("FoilDisk_Layer_", StringComparison.Ordinal) && solid is NativeTubeShape foilTube)
            {
                double t = foilTube.HeightMm;
                var partRegion = ComputeOrientedRegion(solid, placement.WorldTransform, targetPlane);
                string layerName = GetFoilLayerDisplayName(request, placement, name);
                int layerCopy = placement.Descriptor.TryGetProperty("copyNumber", out var lc) ? lc.GetInt32() : 0;
                var dims = new PartDimensionsMetadata(true, OuterRadiusMm: foilTube.OuterRadiusMm, HeightMm: t,
                    Summary: $"{PartDimensionsMetadata.FormatMm(t)} thick · Ø{2.0 * foilTube.OuterRadiusMm:G8} mm");
                var entry = new SchematicPartEntry(
                    Id: placement.PartId,
                    Name: layerName,
                    DimensionsText: dims.Summary,
                    Dimensions: dims,
                    MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Source, "SelectedEncapsulationPresetIndex"),
                    Region: partRegion,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame,
                    CoordinatesText: FormatSourceFrameText(request, isFoilInverted, null),
                    ProjectionTag: projectionTag,
                    IsSensitiveVolume: false,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    IsEnabled: true,
                    IsValid: true,
                    ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id),
                    EffectiveThicknessMm: t,
                    IsInverted: isFoilInverted);
                partById[entry.Id] = entry;
                parts.Add(entry);
                legend.Add(new SchematicLegendEntry(SchematicLegendRole.SourceFoilLayer,
                    $"{layerName} ({PartDimensionsMetadata.FormatMm(t)})", matName, entry.Id, t, 200 + layerCopy));
            }
            else if (name == "VialMatrix_Phys" && solid is NativeTubeShape matTube)
            {
                var partRegion = ComputeOrientedRegion(solid, placement.WorldTransform, targetPlane);
                var dims = new PartDimensionsMetadata(true, OuterRadiusMm: matTube.OuterRadiusMm, HeightMm: matTube.HeightMm,
                    Summary: $"Fill {PartDimensionsMetadata.FormatMm(matTube.HeightMm)}");
                var entry = new SchematicPartEntry(
                    Id: "matrix",
                    Name: $"{sourceLabel} · sample",
                    DimensionsText: dims.Summary,
                    Dimensions: dims,
                    MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Source, "VialFillVolumeMl"),
                    Region: partRegion,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame,
                    CoordinatesText: FormatSourceFrameText(request, false, null),
                    ProjectionTag: projectionTag,
                    IsSensitiveVolume: false,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    IsEnabled: true,
                    IsValid: true,
                    ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id),
                    EffectiveThicknessMm: matTube.HeightMm);
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
            else if (name == "Crystal_Phys")
            {
                var dims = BuildExactDimensionsFromNativeSolid(solid, null);
                var partRegion = ComputeOrientedRegion(solid, placement.WorldTransform, targetPlane);
                string field = solid is NativeBoxShape or NativeBooleanShape { Left: NativeBoxShape } ? "WidthMm" : "DetectorRadiusMm";
                var entry = new SchematicPartEntry(
                    Id: "crystal",
                    Name: "Crystal",
                    DimensionsText: dims.Summary,
                    Dimensions: dims,
                    MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Detector, field),
                    Region: partRegion,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame,
                    CoordinatesText: FormatWorldCoords(placement.WorldTransform.TranslationMm),
                    ProjectionTag: projectionTag,
                    IsSensitiveVolume: true,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    IsEnabled: true,
                    IsValid: true,
                    ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id),
                    EffectiveThicknessMm: dims.HeightMm);
                partById[entry.Id] = entry;
                parts.Add(entry);
                annotations.Add(new SchematicAnnotationAnchor(
                    "crystal", partRegion.CenterMm, partRegion.Bounds, classification,
                    "Crystal", dims.Summary, matName, projectionTag, false, 1));
            }
            else if (name is "DeadLayer_Phys" or "InactiveHost_Phys")
            {
                string pid = name == "DeadLayer_Phys" ? "outer" : "dead";
                var dims = BuildExactDimensionsFromNativeSolid(solid, null);
                string field = pid == "outer" ? "CoaxialOuterDeadLayerMm" : "FrontDeadLayerMm";
                var partRegion = !shapeBounds.IsEmpty ? RegionFromRect(shapeBounds) : RegionFromRect(ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                var entry = new SchematicPartEntry(
                    Id: pid,
                    Name: pid == "outer" ? "Outer dead layer" : "Inactive host / dead layer",
                    DimensionsText: dims.Summary,
                    Dimensions: dims,
                    MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Detector, field),
                    Region: partRegion,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame,
                    CoordinatesText: FormatWorldCoords(placement.WorldTransform.TranslationMm),
                    ProjectionTag: projectionTag,
                    IsSensitiveVolume: false,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    IsEnabled: true,
                    IsValid: true,
                    ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id));
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
            else if (name == "VialOuter_Phys" && solid is NativeTubeShape vialTube)
            {
                double wall = request?.Input.Source.Vial?.ContainerWallMm ??
                    (scene.Placements.FirstOrDefault(p => PlacementName(p) == "VialMatrix_Phys") is { } mp &&
                     NativeSolidParser.Parse(mp.Descriptor.GetProperty("shape")) is NativeTubeShape mt
                        ? vialTube.OuterRadiusMm - mt.OuterRadiusMm : 0.0);
                var dims = new PartDimensionsMetadata(true, OuterRadiusMm: vialTube.OuterRadiusMm,
                    InnerRadiusMm: Math.Max(0.0, vialTube.OuterRadiusMm - wall), HeightMm: vialTube.HeightMm, WallThicknessMm: wall,
                    Summary: $"Ø{2.0 * vialTube.OuterRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(vialTube.HeightMm)} · wall {PartDimensionsMetadata.FormatMm(wall)}");
                var partRegion = !shapeBounds.IsEmpty ? RegionFromRect(shapeBounds) : RegionFromRect(ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                var entry = new SchematicPartEntry(
                    Id: "source",
                    Name: "Vial",
                    DimensionsText: dims.Summary,
                    Dimensions: dims,
                    MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Source, "VialDiameterMm"),
                    Region: partRegion,
                    Classification: classification,
                    Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame,
                    CoordinatesText: FormatSourceFrameText(request, false, null),
                    ProjectionTag: projectionTag,
                    IsSensitiveVolume: false,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    IsEnabled: true,
                    IsValid: true,
                    ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id),
                    EffectiveThicknessMm: vialTube.HeightMm);
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
            else if (name is "EntranceWindow_Phys" or "CryoFront_Phys")
            {
                var dims = BuildExactDimensionsFromNativeSolid(solid, null);
                var partRegion = !shapeBounds.IsEmpty ? RegionFromRect(shapeBounds) : RegionFromRect(ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                var entry = new SchematicPartEntry(
                    Id: "window", Name: "Entrance window", DimensionsText: PartDimensionsMetadata.FormatMm(dims.HeightMm ?? 0.0),
                    Dimensions: dims, MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Detector, "WindowThicknessMm"),
                    Region: partRegion, Classification: classification, Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame, CoordinatesText: FormatWorldCoords(placement.WorldTransform.TranslationMm),
                    ProjectionTag: projectionTag, IsSensitiveVolume: false, IsZeroThickness: false, HasPhysicalSolid: true,
                    IsEnabled: true, IsValid: true, ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id), EffectiveThicknessMm: dims.HeightMm);
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
            else if (name == "LightGuide_Phys")
            {
                var dims = BuildExactDimensionsFromNativeSolid(solid, null);
                var partRegion = !shapeBounds.IsEmpty ? RegionFromRect(shapeBounds) : RegionFromRect(ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                var entry = new SchematicPartEntry(
                    Id: "optical", Name: "Optical window", DimensionsText: PartDimensionsMetadata.FormatMm(dims.HeightMm ?? 0.0),
                    Dimensions: dims, MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Detector, "OpticalWindowThicknessMm"),
                    Region: partRegion, Classification: classification, Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame, CoordinatesText: FormatWorldCoords(placement.WorldTransform.TranslationMm),
                    ProjectionTag: projectionTag, IsSensitiveVolume: false, IsZeroThickness: false, HasPhysicalSolid: true,
                    IsEnabled: true, IsValid: true, ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id), EffectiveThicknessMm: dims.HeightMm);
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
            else if (name == "PMTDynode_Phys")
            {
                var dims = BuildExactDimensionsFromNativeSolid(solid, null);
                var partRegion = !shapeBounds.IsEmpty ? RegionFromRect(shapeBounds) : RegionFromRect(ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                var entry = new SchematicPartEntry(
                    Id: "pmt", Name: "PMT base", DimensionsText: $"Length {PartDimensionsMetadata.FormatMm(dims.HeightMm ?? 0.0)}",
                    Dimensions: dims, MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Detector, "PmtLengthMm"),
                    Region: partRegion, Classification: classification, Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame, CoordinatesText: FormatWorldCoords(placement.WorldTransform.TranslationMm),
                    ProjectionTag: projectionTag, IsSensitiveVolume: false, IsZeroThickness: false, HasPhysicalSolid: true,
                    IsEnabled: true, IsValid: true, ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id), EffectiveThicknessMm: dims.HeightMm);
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
            else if (name is "Enc_Window_Phys" or "Enc_ActiveCore_Phys" or "Enc_WellPlug_Phys" or "Enc_Backing_Phys")
            {
                string pid = name switch
                {
                    "Enc_Window_Phys" => "cover",
                    "Enc_ActiveCore_Phys" => "active",
                    "Enc_WellPlug_Phys" => "plug",
                    _ => "backing"
                };
                string pname = name switch
                {
                    "Enc_Window_Phys" => "Capsule window",
                    "Enc_ActiveCore_Phys" => "Active deposit",
                    "Enc_WellPlug_Phys" => "Capsule plug",
                    _ => "Capsule backing"
                };
                string field = name switch
                {
                    "Enc_Window_Phys" => "EncapsulationWindowThicknessMm",
                    "Enc_ActiveCore_Phys" => "EncapsulationActiveThicknessMm",
                    "Enc_WellPlug_Phys" => "SelectedEncapsulationPlugMaterialItem",
                    _ => "EncapsulationBackingThicknessMm"
                };
                var dims = BuildExactDimensionsFromNativeSolid(solid, null);
                var partRegion = !shapeBounds.IsEmpty ? RegionFromRect(shapeBounds) : RegionFromRect(ProjectWorldBoundsToPlane(placement.WorldBounds, targetPlane));
                var entry = new SchematicPartEntry(
                    Id: pid, Name: pname, DimensionsText: dims.Summary,
                    Dimensions: dims, MaterialKey: matName,
                    SetupTarget: new SetupFieldTarget(SetupSection.Source, field),
                    Region: partRegion, Classification: classification, Provenance: SchematicProvenance.NativeConstructed,
                    ReferenceFrame: refFrame, CoordinatesText: FormatSourceFrameText(request, isFoilInverted, null),
                    ProjectionTag: projectionTag, IsSensitiveVolume: false, IsZeroThickness: false, HasPhysicalSolid: true,
                    IsEnabled: true, IsValid: true, ExclusionReason: exclusionReason,
                    PlacementIds: ImmutableArray.Create(placement.Id), EffectiveThicknessMm: dims.HeightMm, IsInverted: isFoilInverted);
                partById[entry.Id] = entry;
                parts.Add(entry);
            }
        }

        // Exclude physical daughter regions from their solid/container/inactive parent sections
        // (symmetric difference under EvenOdd fill: VialOuter \ VialMatrix, DeadLayer \ Crystal, InactiveHost \ Crystal).
        foreach (var parent in scene.Placements)
        {
            if (!shapeIndexByPlacement.TryGetValue(parent.Id, out int shapeIdx)) continue;
            if (parent.DaughterIds.Length == 0) continue;
            var parentShape = shapes[shapeIdx];
            var extra = ImmutableArray.CreateBuilder<SchematicContour2D>();
            foreach (var childId in parent.DaughterIds)
            {
                if (!slicedContoursByPlacement.TryGetValue(childId, out var childContours)) continue;
                foreach (var cc in childContours)
                    extra.Add(cc with { IsHole = !cc.IsHole });
            }
            if (extra.Count > 0)
            {
                var combined = parentShape.Contours.AddRange(extra);
                shapes[shapeIdx] = parentShape with { Contours = combined };
            }
        }

        // Synthesize aggregated assembly/derived Parts entries from real native placements (housing, bore, well, source for foil/marinelli/capsule, shield, liner, inner, cavity, room, bench).
        AddNativeAggregates(scene, request, sourceLabel, isWorldSection, activePlane!, envPlane!, detWorld,
            isFoil, isFoilInverted, foilEnv, foilPlacements, foilTotalMm,
            shieldPlacements, roomPlacements, benchPlacement,
            boreParentDead, boreCutSolid, wellCrystalPlacement, wellCutSolid,
            customMetaById, partById, parts, shapes, annotations,
            ref detBounds, ref srcBounds, ref worldBounds, ref foilEmissionFromFrontMm);

        // Process native emission regions (zero-thickness foil plane and bare point/disk source markers!).
        if (scene.EmissionRegions.ValueKind == JsonValueKind.Array)
        {
            foreach (var region in scene.EmissionRegions.EnumerateArray())
            {
                string kind = region.GetProperty("kind").GetString() ?? "";
                string partId = region.GetProperty("semanticPartId").GetString() ?? "active";
                var centerArr = region.GetProperty("centerMm");
                var normArr = region.GetProperty("normal");
                var centerW = new Vec3D(centerArr[0].GetDouble(), centerArr[1].GetDouble(), centerArr[2].GetDouble());
                var normW = new Vec3D(normArr[0].GetDouble(), normArr[1].GetDouble(), normArr[2].GetDouble()).Normalized();
                double radiusMm = region.GetProperty("radiusMm").GetDouble();
                double heightMm = region.GetProperty("heightMm").GetDouble();

                if (kind is "disk" or "point" && heightMm == 0.0)
                {
                    if (!isFoil && partId == "active" && !partById.ContainsKey("source"))
                        partId = "source";
                    var planeCenter = activePlane!.WorldToPlane(centerW);
                    // Build zero-thickness line segment along the emission plane's tangent in the 2D section plane.
                    Vec3D tangentW = activePlane.NormalWorld.Cross(normW);
                    if (tangentW.LengthSquared <= 1e-12) tangentW = activePlane.AxisUWorld;
                    else tangentW = tangentW.Normalized();
                    var p0 = activePlane.WorldToPlane(centerW - radiusMm * tangentW);
                    var p1 = activePlane.WorldToPlane(centerW + radiusMm * tangentW);
                    var markerContour = radiusMm > 0.0
                        ? SchematicContour2D.LineSegment(p0, p1)
                        : SchematicContour2D.LineSegment(planeCenter, planeCenter);
                    var markerBounds = markerContour.ExactBoundsMm;

                    double distFromFront = 0.0;
                    if (isFoil && foilEnv is not null)
                    {
                        Vec3D detSrcForward = request is not null
                            ? detWorld.TransformDirection(Mat3D.FromYThenZDeg(request.Input.Source.TiltThetaDeg, request.Input.Source.AzimuthPhiDeg).Transform(Vec3D.UnitZ)).Normalized()
                            : detWorld.TransformDirection(Vec3D.UnitZ).Normalized();
                        double halfT = 0.5 * foilTotalMm;
                        Vec3D detectorFacingFront = foilEnv.WorldTransform.TranslationMm - halfT * detSrcForward;
                        distFromFront = (centerW - detectorFacingFront).Dot(detSrcForward);
                        foilEmissionFromFrontMm = distFromFront;
                    }

                    bool isOffPlane = Math.Abs(activePlane.SignedDistanceToPlane(centerW)) > 1e-4;
                    shapes.Add(new SchematicShape2D(
                        PartId: partId,
                        PlacementId: null,
                        Classification: SchematicElementClassification.AbstractMarker,
                        Provenance: SchematicProvenance.NativeConstructed,
                        LegendRole: SchematicLegendRole.SourceEmissionPlane,
                        ReferenceFrame: isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                        MaterialKey: string.Empty,
                        IsSensitiveVolume: false,
                        IsZeroThickness: true,
                        HasPhysicalSolid: false,
                        ExclusionReason: "Zero-thickness emission plane has no physical solid.",
                        IsHatched: false,
                        CoverLeftHalf: true,
                        CoverRightHalf: true,
                        Contours: ImmutableArray.Create(markerContour),
                        ExactBoundsMm: markerBounds,
                        ProjectionTag: isOffPlane ? "[marker · off-plane]" : null,
                        DistanceFromSourceFrontMm: distFromFront,
                        IsInverted: isFoilInverted));

                    if (!partById.ContainsKey(partId))
                    {
                        string title = isFoil ? "Emission plane" : $"{sourceLabel} · emission disc";
                        string summary = radiusMm > 0.0
                            ? $"Ø{2.0 * radiusMm:G8} mm · zero thickness"
                            : "Point · zero thickness";
                        string coords = isFoil
                            ? FormatSourceFrameText(request, isFoilInverted, distFromFront)
                            : FormatSourceFrameText(request, false, null);
                        var entry = new SchematicPartEntry(
                            Id: partId,
                            Name: title,
                            DimensionsText: summary,
                            Dimensions: new PartDimensionsMetadata(true, OuterRadiusMm: radiusMm, HeightMm: 0.0, Summary: summary),
                            MaterialKey: string.Empty,
                            SetupTarget: new SetupFieldTarget(SetupSection.Source, isFoil ? "SelectedEncapsulationPresetIndex" : "SourceDiskRadiusMm"),
                            Region: RegionFromRect(markerBounds),
                            Classification: SchematicElementClassification.AbstractMarker,
                            Provenance: SchematicProvenance.NativeConstructed,
                            ReferenceFrame: isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                            CoordinatesText: coords,
                            ProjectionTag: isOffPlane ? "[marker · off-plane]" : null,
                            IsSensitiveVolume: false,
                            IsZeroThickness: true,
                            HasPhysicalSolid: false,
                            IsEnabled: true,
                            IsValid: true,
                            ExclusionReason: "Zero-thickness emission plane has no physical solid.",
                            PlacementIds: ImmutableArray<string>.Empty,
                            EffectiveThicknessMm: 0.0,
                            DistanceFromSourceFrontMm: isFoil ? distFromFront : null,
                            IsInverted: isFoilInverted,
                            HasOutOfPlaneOffset: isOffPlane);
                        partById[entry.Id] = entry;
                        parts.Add(entry);
                    }
                    srcBounds = srcBounds.Union(markerBounds);
                    contentBounds = contentBounds.Union(markerBounds);
                    worldBounds = worldBounds.Union(markerBounds);
                }
            }
        }

        // Add standoff abstract annotation if request is available.
        if (request is not null)
            AddStandoffMarker(request, detWorld, activePlane!, isWorldSection, SchematicProvenance.NativeConstructed, shapes, parts, partById, annotations);

        // Add disabled/invalid custom objects from request inspector metadata.
        AddNonActiveCustomObjects(customMetaById, partById, parts, envPlane!);

        // Build legend cleanly from visible shapes and material order.
        BuildLegend(shapes, parts, request, legend);

        return new SchematicModel2D(
            Provenance: SchematicProvenance.NativeConstructed,
            ActivePlaneSpec: spec,
            ActivePlane: activePlane,
            IsValid: true,
            IsPartial: isPartial,
            HasUnsupportedParts: hasUnsupported,
            HasOutOfPlaneDetectorOrSource: hasOutOfPlane,
            OutOfPlaneRepresentationNote: outOfPlaneNote,
            GeometryBuildId: scene.Identity.GeometryBuildId,
            PhysicalDigest: scene.Identity.PhysicalDigest,
            RequestDigest: request?.Digest ?? scene.MeshKey.RequestDigest,
            Shapes: shapes.ToImmutable(),
            Parts: parts.ToImmutable(),
            Annotations: annotations.ToImmutable(),
            Legend: legend.ToImmutable(),
            Warnings: warnings.ToImmutable(),
            DetectorBoundsMm: detBounds,
            SourceBoundsMm: srcBounds,
            ContentBoundsMm: contentBounds,
            WorldBoundsMm: worldBounds);
    }

    private static SchematicModel2D BuildOfflineAnalytic(
        GeometryRequest request,
        SectionPlaneSpec spec,
        string sourceLabel,
        IReadOnlySet<string> overlaps,
        IReadOnlySet<string> hidden,
        ImmutableArray<SchematicWarning>.Builder warnings)
    {
        var resolved = request.ResolvedDimensions;
        if (resolved is null)
            return SchematicModel2D.Invalid(spec, ["Offline request is missing resolved dimensions."], request.Digest);

        var det = request.Input.Detector;
        var detRes = resolved.Detector;
        var src = request.Input.Source;
        var srcRes = resolved.Source;
        var env = request.Input.Environment;
        var envRes = resolved.Environment;
        var detWorld = detRes.WorldTransform;

        if (!TryResolvePlanes(spec, detWorld, out var activePlane, out var envPlane, out var planeError))
            return SchematicModel2D.Invalid(spec, [planeError!], request.Digest);

        bool isWorldSection = spec.Mode == SectionFrameMode.WorldSection;
        bool detOut = Math.Abs(det.WorldPositionMm.Y) > 1e-4 || Math.Abs(det.AzimuthPhiDeg) > 1e-4;
        bool srcOut = Math.Abs(src.DetectorLocalOffsetMm.Y) > 1e-4 || Math.Abs(src.AzimuthPhiDeg) > 1e-4;
        bool hasOutOfPlane = !isWorldSection && (detOut || srcOut);
        string? outOfPlaneNote = hasOutOfPlane ? BuildOutOfPlaneNote(det, src) : null;

        var shapes = ImmutableArray.CreateBuilder<SchematicShape2D>();
        var parts = ImmutableArray.CreateBuilder<SchematicPartEntry>();
        var partById = new Dictionary<string, SchematicPartEntry>(StringComparer.OrdinalIgnoreCase);
        var legend = ImmutableArray.CreateBuilder<SchematicLegendEntry>();
        var annotations = ImmutableArray.CreateBuilder<SchematicAnnotationAnchor>();
        var detBounds = Rect2D.Empty;
        var srcBounds = Rect2D.Empty;
        var contentBounds = Rect2D.Empty;
        var worldBounds = Rect2D.Empty;
        bool hasUnsupported = false;

        void EmitSolid(
            string partId, string name, NativeSolidShape solid, RigidTransform3D worldTransform,
            SchematicLegendRole role, string matKey, bool sensitive, bool isEnv, bool isSrc,
            SetupFieldTarget target, PartDimensionsMetadata dims, bool hatched = false,
            string? objectId = null, bool isOverlap = false, double? effThickness = null, bool isInverted = false,
            string? customCoords = null, bool addPart = true)
        {
            var targetPlane = isWorldSection ? activePlane! : (isEnv ? envPlane! : activePlane!);
            var refFrame = isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : (isEnv ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm);
            SchematicElementClassification cls;
            NativeSliceResult slice;
            string? projTag = null;
            string? excl = null;
            bool isCustom = objectId is not null;

            if (isCustom && !isWorldSection && hidden.Contains(objectId!)) return;

            if (isCustom)
            {
                bool aligned = NativeSolidSlicer.IsSolidAlignedInPlane(solid, worldTransform, targetPlane, out _, out _);
                if (aligned || isWorldSection)
                {
                    slice = NativeSolidSlicer.Slice(solid, worldTransform, targetPlane, true, name);
                    cls = slice.Outcome == NativeSliceOutcome.Unsupported
                        ? SchematicElementClassification.Unsupported
                        : SchematicElementClassification.PhysicalSection;
                    if (slice.Outcome != NativeSliceOutcome.Section) excl = slice.Reason ?? "Section plane does not intersect this solid.";
                    if (cls == SchematicElementClassification.Unsupported) hasUnsupported = true;
                }
                else
                {
                    projTag = BuildProjectionTag(name, worldTransform.TranslationMm.Y);
                    slice = NativeSolidSlicer.BuildProjectedHull(solid, worldTransform, targetPlane, projTag);
                    cls = SchematicElementClassification.ProjectedSilhouette;
                    excl = slice.Reason;
                }
            }
            else if (!isWorldSection && isSrc &&
                     (Math.Abs(targetPlane.SignedDistanceToPlane(worldTransform.TranslationMm)) > 1e-4 || Math.Abs(src.AzimuthPhiDeg) > 1e-4))
            {
                double dist = targetPlane.SignedDistanceToPlane(worldTransform.TranslationMm);
                var detLocal = detWorld.InverseTransformPoint(worldTransform.TranslationMm);
                var projRot = Mat3D.Multiply(detWorld.Rotation, Mat3D.RotateY(src.TiltThetaDeg * DegToRad));
                if (isInverted) projRot = Mat3D.Multiply(projRot, Mat3D.RotateY(Math.PI));
                var projWorld = new RigidTransform3D(detWorld.TransformPoint(new Vec3D(detLocal.X, 0.0, detLocal.Z)), projRot);
                slice = NativeSolidSlicer.Slice(solid, projWorld, targetPlane);
                cls = SchematicElementClassification.ProjectedSilhouette;
                projTag = Math.Abs(dist) > 1e-4
                    ? string.Create(CultureInfo.InvariantCulture, $"[proj · Y={src.DetectorLocalOffsetMm.Y:G3} mm]")
                    : string.Create(CultureInfo.InvariantCulture, $"[proj · φ={src.AzimuthPhiDeg:G3}°]");
                excl = "Source is offset or rotated out of the detector schematic plane.";
            }
            else
            {
                slice = NativeSolidSlicer.Slice(solid, worldTransform, targetPlane);
                cls = slice.Outcome == NativeSliceOutcome.Unsupported
                    ? SchematicElementClassification.Unsupported
                    : SchematicElementClassification.PhysicalSection;
                if (slice.Outcome != NativeSliceOutcome.Section) excl = slice.Reason ?? "Section plane does not intersect this solid.";
                if (cls == SchematicElementClassification.Unsupported) hasUnsupported = true;
            }

            var b = ComputeContoursBounds(slice.Contours);
            if (slice.Contours.Length > 0 || cls == SchematicElementClassification.Unsupported)
            {
                shapes.Add(new SchematicShape2D(
                    PartId: partId,
                    PlacementId: null,
                    Classification: cls,
                    Provenance: SchematicProvenance.OfflineAnalytic,
                    LegendRole: isOverlap ? SchematicLegendRole.CustomObjectOverlap : role,
                    ReferenceFrame: refFrame,
                    MaterialKey: matKey,
                    IsSensitiveVolume: sensitive,
                    IsZeroThickness: false,
                    HasPhysicalSolid: true,
                    ExclusionReason: excl,
                    IsHatched: hatched,
                    CoverLeftHalf: slice.CoverLeftHalf,
                    CoverRightHalf: slice.CoverRightHalf,
                    Contours: slice.Contours,
                    ExactBoundsMm: b,
                    CustomObjectId: objectId,
                    ProjectionTag: projTag,
                    IsInverted: isInverted));
            }
            if (!b.IsEmpty)
            {
                worldBounds = worldBounds.Union(b);
                if (cls == SchematicElementClassification.PhysicalSection)
                {
                    if (isSrc) srcBounds = srcBounds.Union(b);
                    else if (!isEnv) detBounds = detBounds.Union(b);
                    if (!isEnv) contentBounds = contentBounds.Union(b);
                }
            }
            if (addPart && !partById.ContainsKey(partId))
            {
                var rgn = RegionFromRect(!b.IsEmpty ? b : ProjectWorldBoundsToPlane(
                    TransformBounds(solid.ComputeLocalBounds(), worldTransform), targetPlane));
                var entry = new SchematicPartEntry(
                    Id: partId, Name: name, DimensionsText: dims.Summary, Dimensions: dims,
                    MaterialKey: matKey, SetupTarget: target, Region: rgn, Classification: cls,
                    Provenance: SchematicProvenance.OfflineAnalytic, ReferenceFrame: refFrame,
                    CoordinatesText: customCoords ?? FormatWorldCoords(worldTransform.TranslationMm),
                    ProjectionTag: projTag, IsSensitiveVolume: sensitive, IsZeroThickness: false,
                    HasPhysicalSolid: true, IsEnabled: true, IsValid: cls != SchematicElementClassification.Unsupported,
                    ExclusionReason: excl, PlacementIds: ImmutableArray<string>.Empty,
                    ObjectId: objectId, EffectiveThicknessMm: effThickness ?? dims.HeightMm,
                    IsInverted: isInverted,
                    HasOutOfPlaneOffset: isSrc ? Math.Abs(src.DetectorLocalOffsetMm.Y) > 1e-4 : Math.Abs(worldTransform.TranslationMm.Y) > 1e-4,
                    HasNonZeroAzimuth: isSrc ? Math.Abs(src.AzimuthPhiDeg) > 1e-4 : Math.Abs(det.AzimuthPhiDeg) > 1e-4);
                partById[entry.Id] = entry;
                parts.Add(entry);
                if (partId is "crystal" or "source" or "shield" or "bench" or "room" || isCustom)
                {
                    annotations.Add(new SchematicAnnotationAnchor(
                        entry.Id, rgn.CenterMm, rgn.Bounds, cls, name, dims.Summary, matKey, projTag, isOverlap,
                        isOverlap ? 10 : partId == "crystal" ? 1 : 50));
                }
            }
        }

        // 1. Detector assembly — exact native rules with zero double clamping.
        double hCryst = detRes.CrystalAxialLengthMm;
        double effWin = detRes.EffectiveWindowThickness.ConsumeExact();
        double casing = detRes.CasingThicknessMm;
        double reflector = detRes.ReflectorThicknessMm;
        double optT = detRes.OpticalWindowThicknessMm;
        double pmtLen = detRes.PmtLengthMm;
        RigidTransform3D DetLocal(double z) => RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(0, 0, z), Mat3D.Identity));

        if (detRes.IsCoaxial && det.Coaxial is { } coax && detRes.Coaxial is { } coaxRes)
        {
            double rCryst = det.RadiusMm;
            double rCore = Math.Max(1.0, coax.CoreRadiusMm);
            double dCore = Math.Min(hCryst - 4.0, Math.Max(2.0, coax.CoreDepthMm));
            double tOdl = Math.Max(0.0, coax.OuterDeadLayerMm);
            double tIdl = Math.Max(0.0, coax.InnerDeadLayerMm);
            double rBullet = Math.Clamp(coax.BulletRadiusMm, 0.0, Math.Min(rCryst - rCore - 2.0, hCryst / 3.0));
            double rRound = Math.Max(rCore, coax.BoreTipRadiusMm);
            double rPin = Math.Clamp(coax.ContactPinRadiusMm, 0.1, Math.Max(0.2, rCore - 0.1));
            double lPinMax = (dCore - rRound) + Math.Sqrt(Math.Max(0.0, rRound * rRound - rPin * rPin));
            double lPin = Math.Clamp(coax.ContactPinLengthMm, 0.5, Math.Max(0.5, lPinMax - 0.01));

            double zRear = -0.5 * hCryst, zFront = 0.5 * hCryst;
            double rArcC = rCryst - rBullet, zArcC = zFront - rBullet;

            var activeBase = MakeBulletPolycone(rCryst, zRear, zFront, rBullet, rArcC, zArcC);
            var activeBore = MakeCompositeBore(rCore + tIdl, dCore + tIdl, rRound + tIdl, zRear, out double zBoreAct);
            var activeSolid = new NativeBooleanShape("G4SubtractionSolid", activeBase,
                new NativeTransformedShape(new RigidTransform3D(new Vec3D(0, 0, zBoreAct), Mat3D.Identity), activeBore));

            if (tOdl > 0.001 || tIdl > 0.001)
            {
                var outerBase = MakeBulletPolycone(coaxRes.OuterRadiusMm, zRear, coaxRes.OuterCrystalTopMm, rBullet + tOdl, rArcC, zArcC);
                var outerBore = MakeCompositeBore(rCore, dCore, rRound, zRear, out double zBoreOut);
                var outerSolid = new NativeBooleanShape("G4SubtractionSolid", outerBase,
                    new NativeTransformedShape(new RigidTransform3D(new Vec3D(0, 0, zBoreOut), Mat3D.Identity), outerBore));
                EmitSolid("outer", "Outer dead layer", outerSolid, detWorld, SchematicLegendRole.DeadLayer, det.MaterialKey,
                    false, false, false, new(SetupSection.Detector, "CoaxialOuterDeadLayerMm"),
                    new(true, OuterRadiusMm: coaxRes.OuterRadiusMm, WallThicknessMm: tOdl, Summary: PartDimensionsMetadata.FormatMm(tOdl)));
            }

            EmitSolid("crystal", "Crystal", activeSolid, detWorld, SchematicLegendRole.ActiveCrystal, det.MaterialKey,
                true, false, false, new(SetupSection.Detector, "DetectorRadiusMm"),
                new(true, OuterRadiusMm: rCryst, HeightMm: hCryst, Summary: $"Ø{2.0 * rCryst:G8} mm × {PartDimensionsMetadata.FormatMm(hCryst)}"));

            // Rear bore metadata entry
            var boreRegion = activePlane is not null
                ? RegionFromRect(ProjectWorldBoundsToPlane(BoundingBox3D.FromOrientedCylinder(detWorld, rCore, zRear, zRear + dCore), activePlane))
                : new OrientedRegion2D(Vec2D.Zero, 2.0 * rCore, dCore);
            parts.Add(new SchematicPartEntry("bore", "Rear bore",
                $"Ø{2.0 * rCore:G8} mm · depth {PartDimensionsMetadata.FormatMm(dCore)}",
                new(true, OuterRadiusMm: rCore, HeightMm: dCore, Summary: $"Ø{2.0 * rCore:G8} mm · depth {PartDimensionsMetadata.FormatMm(dCore)}"),
                "G4_Galactic", new(SetupSection.Detector, "CoaxialCoreRadiusMm"), boreRegion,
                SchematicElementClassification.AbstractMarker, SchematicProvenance.OfflineAnalytic,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatWorldCoords(detWorld.TranslationMm), null, false, false, false, true, true,
                "Vacuum cavity (void region).", ImmutableArray<string>.Empty, EffectiveThicknessMm: dCore));
            partById["bore"] = parts[^1];

            // Copper cup & contact pin
            if (coaxRes.CopperThicknessMm > 0.001)
            {
                EmitSolid("cup-mantle", "Copper cup",
                    new NativeTubeShape(coaxRes.OuterRadiusMm, coaxRes.CupRadiusMm, coaxRes.CupLengthMm, 0, TwoPi),
                    DetLocal(0.5 * (coaxRes.OuterCrystalTopMm + coaxRes.CupBottomZMm)),
                    SchematicLegendRole.CopperCup, "G4_Cu", false, false, false,
                    new(SetupSection.Detector, "CoaxialCopperCupThicknessMm"), new(true), addPart: false);
                if (coaxRes.CupBottomMm > 0.001)
                    EmitSolid("cup-hook", "Copper cup hook",
                        new NativeTubeShape(rCore, coaxRes.CupRadiusMm, coaxRes.CupBottomMm, 0, TwoPi),
                        DetLocal(coaxRes.CupBottomZMm - 0.5 * coaxRes.CupBottomMm),
                        SchematicLegendRole.CopperCup, "G4_Cu", false, false, false,
                        new(SetupSection.Detector, "CoaxialCopperCupBottomMm"), new(true), addPart: false);
            }
            if (rPin > 0.1 && lPin > 0.5)
                EmitSolid("contact-pin", "Contact pin",
                    new NativeTubeShape(0, rPin, lPin, 0, TwoPi), DetLocal(zRear + 0.5 * lPin),
                    SchematicLegendRole.ContactPin, "G4_Cu", false, false, false,
                    new(SetupSection.Detector, "CoaxialContactPinLengthMm"), new(true), addPart: false);

            // Cryostat mantle, rear, window
            double hVac = coaxRes.VacuumTopMm - coaxRes.VacuumBottomMm;
            double zVacMid = 0.5 * (coaxRes.VacuumTopMm + coaxRes.VacuumBottomMm);
            EmitSolid("housing", "Cryostat",
                new NativeTubeShape(coaxRes.VacuumRadiusMm, coaxRes.CryostatRadiusMm, hVac, 0, TwoPi),
                DetLocal(zVacMid), SchematicLegendRole.Housing, "G4_Al", false, false, false,
                new(SetupSection.Detector, "CasingThicknessMm"),
                new(true, OuterRadiusMm: coaxRes.CryostatRadiusMm, WallThicknessMm: coaxRes.SideThicknessMm,
                    HeightMm: coaxRes.FrontWindowZMm - coaxRes.CryostatBottomMm,
                    Summary: $"Side wall {PartDimensionsMetadata.FormatMm(coaxRes.SideThicknessMm)}"));
            EmitSolid("housing-rear", "Cryostat rear",
                new NativeTubeShape(0, coaxRes.CryostatRadiusMm, coaxRes.SideThicknessMm, 0, TwoPi),
                DetLocal(coaxRes.VacuumBottomMm - 0.5 * coaxRes.SideThicknessMm),
                SchematicLegendRole.Housing, "G4_Al", false, false, false,
                new(SetupSection.Detector, "CasingThicknessMm"), new(true), addPart: false);
            if (effWin > 0.0)
                EmitSolid("window", "Entrance window",
                    new NativeTubeShape(0, coaxRes.CryostatRadiusMm, effWin, 0, TwoPi),
                    DetLocal(coaxRes.VacuumTopMm + 0.5 * effWin), SchematicLegendRole.EntranceWindow,
                    det.WindowMaterialKey, false, false, false,
                    new(SetupSection.Detector, "WindowThicknessMm"),
                    new(true, OuterRadiusMm: coaxRes.CryostatRadiusMm, HeightMm: effWin, Summary: PartDimensionsMetadata.FormatMm(effWin)));
        }
        else if (detRes.UsesIndependentGeometry)
        {
            bool isRect = detRes.IsRectangular;
            double hx = isRect ? 0.5 * det.WidthMm : det.RadiusMm;
            double hy = isRect ? 0.5 * det.HeightMm : det.RadiusMm;
            double side = det.SideDeadLayerMm, front = det.FrontDeadLayerMm, rear = det.RearDeadLayerMm;
            NativeSolidShape MakeSolid(double rx, double ry, double len) => isRect
                ? new NativeBoxShape(rx, ry, 0.5 * len)
                : new NativeTubeShape(0, rx, len, 0, TwoPi);
            NativeSolidShape CutWell(NativeSolidShape baseS, double rw, double bottom, double top) =>
                new NativeBooleanShape("G4SubtractionSolid", baseS,
                    new NativeTransformedShape(new RigidTransform3D(new Vec3D(0, 0, 0.5 * (top + bottom + 1.0)), Mat3D.Identity),
                        new NativeTubeShape(0, rw, top - bottom + 1.0, 0, TwoPi)));
            double zBotWell = 0.5 * hCryst - detRes.EffectiveWellDepthMm;
            double liner = det.Well?.LinerThicknessMm ?? 0.0;
            var host = MakeSolid(hx, hy, hCryst);
            var active = MakeSolid(hx - side, hy - side, hCryst - front - rear);
            if (detRes.IsWellType)
            {
                host = CutWell(host, detRes.EffectiveWellRadiusMm + liner, zBotWell - liner, 0.5 * hCryst);
                active = CutWell(active, detRes.EffectiveWellRadiusMm + liner + front, zBotWell - liner - front, 0.5 * hCryst);
            }
            EmitSolid("dead", "Inactive host / dead layer", host, detWorld, SchematicLegendRole.DeadLayer, det.MaterialKey,
                false, false, false, new(SetupSection.Detector, "FrontDeadLayerMm"),
                new(true, WallThicknessMm: front, HeightMm: front, Summary: PartDimensionsMetadata.FormatMm(front)));
            double activeMid = 0.5 * (rear - front);
            var crystalDims = isRect
                ? new PartDimensionsMetadata(true, WidthMm: det.WidthMm, DepthMm: det.HeightMm, HeightMm: hCryst,
                    Summary: $"W × H × T {det.WidthMm:G8} × {det.HeightMm:G8} × {hCryst:G8} mm")
                : new PartDimensionsMetadata(true, OuterRadiusMm: det.RadiusMm, HeightMm: hCryst,
                    Summary: $"Ø{2.0 * det.RadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(hCryst)}");
            EmitSolid("crystal", "Crystal", active, DetLocal(activeMid), SchematicLegendRole.ActiveCrystal, det.MaterialKey,
                true, false, false, new(SetupSection.Detector, isRect ? "WidthMm" : "DetectorRadiusMm"), crystalDims);
            if (casing > 0.0)
            {
                EmitSolid("housing", "Housing",
                    new NativeBooleanShape("G4SubtractionSolid", MakeSolid(hx + casing, hy + casing, hCryst), MakeSolid(hx, hy, hCryst + 1.0)),
                    detWorld, SchematicLegendRole.Housing, "G4_Al", false, false, false,
                    new(SetupSection.Detector, "CasingThicknessMm"),
                    new(true, WallThicknessMm: casing, Summary: $"Side wall {PartDimensionsMetadata.FormatMm(casing)}"));
                EmitSolid("housing-back", "Backplate", MakeSolid(hx + casing, hy + casing, casing),
                    DetLocal(-0.5 * hCryst - 0.5 * casing), SchematicLegendRole.Housing, "G4_Al", false, false, false,
                    new(SetupSection.Detector, "CasingThicknessMm"), new(true), addPart: false);
            }
            if (effWin > 0.0)
            {
                var win = MakeSolid(hx + casing, hy + casing, effWin);
                if (detRes.IsWellType) win = CutWell(win, detRes.EffectiveWellRadiusMm + liner, -0.5 * effWin, 0.5 * effWin);
                EmitSolid("window", "Entrance window", win, DetLocal(0.5 * hCryst + 0.5 * effWin),
                    SchematicLegendRole.EntranceWindow, det.WindowMaterialKey, false, false, false,
                    new(SetupSection.Detector, "WindowThicknessMm"),
                    new(true, HeightMm: effWin, Summary: PartDimensionsMetadata.FormatMm(effWin)));
            }
            if (detRes.IsWellType && liner > 0.0)
            {
                double rw = detRes.EffectiveWellRadiusMm;
                EmitSolid("well", "Sample well",
                    new NativeTubeShape(rw, rw + liner, detRes.EffectiveWellDepthMm + effWin, 0, TwoPi),
                    DetLocal(0.5 * (zBotWell + 0.5 * hCryst + effWin)), SchematicLegendRole.WellLiner,
                    det.Well?.LinerMaterialKey ?? "G4_Al", false, false, false,
                    new(SetupSection.Detector, "WellRadiusMm"),
                    new(true, InnerRadiusMm: rw, OuterRadiusMm: rw + liner, HeightMm: detRes.EffectiveWellDepthMm, WallThicknessMm: liner,
                        Summary: $"Ø{2.0 * rw:G8} mm · depth {PartDimensionsMetadata.FormatMm(detRes.EffectiveWellDepthMm)}"));
            }
        }
        else
        {
            // Scintillator solid_cylinder or well_type
            double rCryst = det.RadiusMm;
            double zRearInner = -0.5 * hCryst - optT - pmtLen;
            NativeSolidShape crystalSolid = new NativeTubeShape(0, rCryst, hCryst, 0, TwoPi);
            if (detRes.IsWellType && det.Well is { } well)
            {
                double rWell = detRes.EffectiveWellRadiusMm;
                double dWell = detRes.EffectiveWellDepthMm;
                double tLiner = well.LinerThicknessMm;
                double rCut = Math.Min(rCryst - 1.0, rWell + tLiner + reflector);
                double dCut = Math.Min(hCryst - 2.0, dWell + tLiner + reflector);
                double cutCenterZ = 0.5 * hCryst - 0.5 * dCut + 0.5;
                crystalSolid = new NativeBooleanShape("G4SubtractionSolid", crystalSolid,
                    new NativeTransformedShape(new RigidTransform3D(new Vec3D(0, 0, cutCenterZ), Mat3D.Identity),
                        new NativeTubeShape(0, rCut, dCut + 1.0, 0, TwoPi)));
                if (tLiner > 0.001)
                {
                    double wellBotZ = 0.5 * hCryst - dWell;
                    EmitSolid("well", "Sample well",
                        new NativeTubeShape(rWell, rWell + tLiner, dWell + reflector + effWin, 0, TwoPi),
                        DetLocal(wellBotZ + 0.5 * (dWell + reflector + effWin)),
                        SchematicLegendRole.WellLiner, well.LinerMaterialKey, false, false, false,
                        new(SetupSection.Detector, "WellRadiusMm"),
                        new(true, InnerRadiusMm: rWell, OuterRadiusMm: rWell + tLiner, HeightMm: dWell, WallThicknessMm: tLiner,
                            Summary: $"Ø{2.0 * rWell:G8} mm · depth {PartDimensionsMetadata.FormatMm(dWell)}"));
                    EmitSolid("well-bot", "Well bottom liner",
                        new NativeTubeShape(0, rWell + tLiner, tLiner, 0, TwoPi),
                        DetLocal(wellBotZ - 0.5 * tLiner), SchematicLegendRole.WellLiner, well.LinerMaterialKey,
                        false, false, false, new(SetupSection.Detector, "WellLinerThicknessMm"), new(true), addPart: false);
                }
            }
            EmitSolid("crystal", "Crystal", crystalSolid, detWorld, SchematicLegendRole.ActiveCrystal, det.MaterialKey,
                true, false, false, new(SetupSection.Detector, "DetectorRadiusMm"),
                new(true, OuterRadiusMm: rCryst, HeightMm: hCryst, Summary: $"Ø{2.0 * rCryst:G8} mm × {PartDimensionsMetadata.FormatMm(hCryst)}"));

            if (reflector > 0.001)
            {
                EmitSolid("reflector", "Front reflector",
                    new NativeTubeShape(rCryst, rCryst + reflector, hCryst, 0, TwoPi),
                    detWorld, SchematicLegendRole.Reflector, "MgO_Reflector", false, false, false,
                    new(SetupSection.Detector, "ReflectorThicknessMm"),
                    new(true, WallThicknessMm: reflector, Summary: PartDimensionsMetadata.FormatMm(reflector)));
                double rTopIn = detRes.IsWellType && det.Well is { } ww ? Math.Min(rCryst - 1.0, detRes.EffectiveWellRadiusMm + ww.LinerThicknessMm + reflector) : 0.0;
                EmitSolid("reflector-front", "Front reflector",
                    new NativeTubeShape(rTopIn, rCryst + reflector, reflector, 0, TwoPi),
                    DetLocal(0.5 * hCryst + 0.5 * reflector), SchematicLegendRole.Reflector, "MgO_Reflector",
                    false, false, false, new(SetupSection.Detector, "ReflectorThicknessMm"), new(true), addPart: false);
            }
            if (optT > 0.001)
                EmitSolid("optical", "Optical window",
                    new NativeTubeShape(0, rCryst + reflector, optT, 0, TwoPi),
                    DetLocal(-0.5 * hCryst - 0.5 * optT), SchematicLegendRole.OpticalWindow,
                    det.Scintillator?.OpticalWindowMaterialKey ?? "G4_SILICON_DIOXIDE", false, false, false,
                    new(SetupSection.Detector, "OpticalWindowThicknessMm"),
                    new(true, OuterRadiusMm: rCryst + reflector, HeightMm: optT, Summary: PartDimensionsMetadata.FormatMm(optT)));
            if (pmtLen > 0.001)
                EmitSolid("pmt", "PMT base",
                    new NativeTubeShape(0, rCryst + reflector, pmtLen, 0, TwoPi),
                    DetLocal(-0.5 * hCryst - optT - 0.5 * pmtLen), SchematicLegendRole.PmtBase,
                    "PMT_Dynode_Mat", false, false, false,
                    new(SetupSection.Detector, "PmtLengthMm"),
                    new(true, OuterRadiusMm: rCryst + reflector, HeightMm: pmtLen, Summary: $"Length {PartDimensionsMetadata.FormatMm(pmtLen)}"));
            if (casing > 0.001)
            {
                double rAlIn = rCryst + reflector;
                double hAlMantle = (0.5 * hCryst + reflector) - zRearInner;
                EmitSolid("housing", "Housing",
                    new NativeTubeShape(rAlIn, rAlIn + casing, hAlMantle, 0, TwoPi),
                    DetLocal(0.5 * (zRearInner + 0.5 * hCryst + reflector)), SchematicLegendRole.Housing, "G4_Al",
                    false, false, false, new(SetupSection.Detector, "CasingThicknessMm"),
                    new(true, OuterRadiusMm: rAlIn + casing, HeightMm: hAlMantle, WallThicknessMm: casing,
                        Summary: $"Side wall {PartDimensionsMetadata.FormatMm(casing)}"));
                EmitSolid("housing-back", "Backplate",
                    new NativeTubeShape(0, rAlIn + casing, casing, 0, TwoPi),
                    DetLocal(zRearInner - 0.5 * casing), SchematicLegendRole.Housing, "G4_Al",
                    false, false, false, new(SetupSection.Detector, "CasingThicknessMm"), new(true), addPart: false);
            }
            if (effWin > 0.001)
            {
                double rWinIn = detRes.IsWellType && det.Well is { } w2 ? detRes.EffectiveWellRadiusMm + w2.LinerThicknessMm : 0.0;
                EmitSolid("window", "Entrance window",
                    new NativeTubeShape(rWinIn, detRes.OuterRadiusMm, effWin, 0, TwoPi),
                    DetLocal(0.5 * hCryst + reflector + 0.5 * effWin), SchematicLegendRole.EntranceWindow,
                    det.WindowMaterialKey, false, false, false, new(SetupSection.Detector, "WindowThicknessMm"),
                    new(true, OuterRadiusMm: detRes.OuterRadiusMm, HeightMm: effWin, Summary: PartDimensionsMetadata.FormatMm(effWin)));
            }
        }

        // 2. Source assembly — zero double clamping!
        var srcLocalRot = Mat3D.FromYThenZDeg(src.TiltThetaDeg, src.AzimuthPhiDeg);
        if (srcRes.Geometry == "cylinder_vial" && src.Vial is { } vial)
        {
            double fillH = EffectiveDimensionGuard.ConsumeResolvedVialFillHeightMm(srcRes);
            double rVial = srcRes.VialRadiusMm, hVial = srcRes.VialHeightMm, wall = srcRes.WallMm, rMatrix = srcRes.VialMatrixRadiusMm;
            double zCenter = srcRes.SourceBaseZLocalMm + 0.5 * hVial;
            var vialWorld = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, zCenter), srcLocalRot));
            var matrixWorld = RigidTransform3D.Compose(vialWorld, new RigidTransform3D(new Vec3D(0, 0, -0.5 * hVial + wall + 0.5 * fillH), Mat3D.Identity));
            // Vial container excludes its matrix daughter cavity in material cross-sections.
            var vialWallSolid = new NativeBooleanShape("G4SubtractionSolid",
                new NativeTubeShape(0, rVial, hVial, 0, TwoPi),
                new NativeTransformedShape(new RigidTransform3D(new Vec3D(0, 0, -0.5 * hVial + wall + 0.5 * fillH), Mat3D.Identity),
                    new NativeTubeShape(0, rMatrix, fillH, 0, TwoPi)));
            EmitSolid("source", "Vial", vialWallSolid, vialWorld, SchematicLegendRole.SourceContainer,
                vial.ContainerWallMaterialKey, false, false, true, new(SetupSection.Source, "VialDiameterMm"),
                new(true, OuterRadiusMm: rVial, InnerRadiusMm: rMatrix, HeightMm: hVial, WallThicknessMm: wall,
                    Summary: $"Ø{2.0 * rVial:G8} mm × {PartDimensionsMetadata.FormatMm(hVial)} · wall {PartDimensionsMetadata.FormatMm(wall)}"),
                customCoords: FormatSourceFrameText(request, false, null));
            EmitSolid("matrix", $"{sourceLabel} · sample", new NativeTubeShape(0, rMatrix, fillH, 0, TwoPi),
                matrixWorld, SchematicLegendRole.SourceMatrix, vial.MatrixMaterialKey, false, false, true,
                new(SetupSection.Source, "VialFillVolumeMl"),
                new(true, OuterRadiusMm: rMatrix, HeightMm: fillH, Summary: $"Fill {PartDimensionsMetadata.FormatMm(fillH)}"),
                effThickness: fillH, customCoords: FormatSourceFrameText(request, false, null));
        }
        else if (srcRes.Geometry == "marinelli" && src.Marinelli is { } mar)
        {
            double wall = srcRes.WallMm;
            double rCav = srcRes.MarinelliCavityRadiusMm, rOut = srcRes.MarinelliOuterRadiusMm;
            double dWell = srcRes.MarinelliWellDepthMm, hTot = srcRes.MarinelliTotalHeightMm;
            double zCeil = detRes.FrontWindowZMm + src.StandoffDistanceMm + src.DetectorLocalOffsetMm.Z;
            double zBot = zCeil - dWell, zTop = zBot + hTot, zMid = 0.5 * (zBot + zTop);
            var marWorld = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, zMid), srcLocalRot));
            RigidTransform3D MarAt(double z) => RigidTransform3D.Compose(marWorld, new RigidTransform3D(new Vec3D(0, 0, z - zMid), Mat3D.Identity));
            double lenIn = zCeil - (zBot + wall);
            if (lenIn > 0.0)
                EmitSolid("source", "Marinelli", new NativeTubeShape(rCav, rCav + wall, lenIn, 0, TwoPi),
                    MarAt(0.5 * (zBot + wall + zCeil)), SchematicLegendRole.SourceContainer, mar.ContainerWallMaterialKey,
                    false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"),
                    new(true, OuterRadiusMm: rOut, InnerRadiusMm: rCav, HeightMm: hTot, WallThicknessMm: wall,
                        Summary: $"Ø{2.0 * rOut:G8} mm × {PartDimensionsMetadata.FormatMm(hTot)} · wall {PartDimensionsMetadata.FormatMm(wall)}"),
                    customCoords: FormatSourceFrameText(request, false, null));
            EmitSolid("source-ceil", "Marinelli ceiling", new NativeTubeShape(0, rCav + wall, wall, 0, TwoPi),
                MarAt(zCeil + 0.5 * wall), SchematicLegendRole.SourceContainer, mar.ContainerWallMaterialKey,
                false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"), new(true), addPart: false);
            EmitSolid("source-bot", "Marinelli bottom", new NativeTubeShape(rCav, rOut, wall, 0, TwoPi),
                MarAt(zBot + 0.5 * wall), SchematicLegendRole.SourceContainer, mar.ContainerWallMaterialKey,
                false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"), new(true), addPart: false);
            double lenOut = (zTop - wall) - (zBot + wall);
            if (lenOut > 0.0)
                EmitSolid("source-outer", "Marinelli outer wall", new NativeTubeShape(rOut - wall, rOut, lenOut, 0, TwoPi),
                    MarAt(0.5 * (zBot + zTop)), SchematicLegendRole.SourceContainer, mar.ContainerWallMaterialKey,
                    false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"), new(true), addPart: false);
            EmitSolid("source-lid", "Marinelli top lid", new NativeTubeShape(0, rOut, wall, 0, TwoPi),
                MarAt(zTop - 0.5 * wall), SchematicLegendRole.SourceContainer, mar.ContainerWallMaterialKey,
                false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"), new(true), addPart: false);

            double rAnnIn = rCav + wall, rAnnOut = rOut - wall;
            double hFill = srcRes.EffectiveMarinelliFillHeight.ConsumeExact();
            if (srcRes.MarinelliAnnularFillHeightMm > 0.0)
                EmitSolid("matrix", $"{sourceLabel} · sample", new NativeTubeShape(rAnnIn, rAnnOut, srcRes.MarinelliAnnularFillHeightMm, 0, TwoPi),
                    MarAt(zBot + wall + 0.5 * srcRes.MarinelliAnnularFillHeightMm), SchematicLegendRole.SourceMatrix, mar.MatrixMaterialKey,
                    false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"),
                    new(true, OuterRadiusMm: rAnnOut, InnerRadiusMm: rAnnIn, HeightMm: hFill, Summary: $"Fill {PartDimensionsMetadata.FormatMm(hFill)}"),
                    effThickness: hFill, customCoords: FormatSourceFrameText(request, false, null));
            if (srcRes.MarinelliTopFillHeightMm > 0.0)
                EmitSolid("matrix-top", $"{sourceLabel} · sample", new NativeTubeShape(0, rAnnOut, srcRes.MarinelliTopFillHeightMm, 0, TwoPi),
                    MarAt(zCeil + wall + 0.5 * srcRes.MarinelliTopFillHeightMm), SchematicLegendRole.SourceMatrix, mar.MatrixMaterialKey,
                    false, false, true, new(SetupSection.Source, "MarinelliVolumeMl"), new(true), addPart: false);
        }
        else if (srcRes.EncapsulationEnabled && src.Encapsulation is { Enabled: true } enc)
        {
            var encRot = enc.Inverted ? Mat3D.Multiply(srcLocalRot, Mat3D.RotateY(Math.PI)) : srcLocalRot;
            double zCenter = srcRes.SourceBaseZLocalMm + 0.5 * srcRes.BodyThicknessMm;
            var encWorld = RigidTransform3D.Compose(detWorld, new RigidTransform3D(new Vec3D(src.DetectorLocalOffsetMm.X, src.DetectorLocalOffsetMm.Y, zCenter), encRot));
            if (enc.IsCompositeFoil)
            {
                double upperZ = 0.5 * srcRes.BodyThicknessMm;
                foreach (var layer in enc.FoilLayers)
                {
                    double midZ = upperZ - 0.5 * layer.ThicknessMm;
                    var layerWorld = RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0, 0, midZ), Mat3D.Identity));
                    EmitSolid("foil/" + layer.MaterialKey, layer.Name,
                        new NativeTubeShape(0, srcRes.BodyRadiusMm, layer.ThicknessMm, 0, TwoPi),
                        layerWorld, SchematicLegendRole.SourceFoilLayer, layer.MaterialKey, false, false, true,
                        new(SetupSection.Source, "SelectedEncapsulationPresetIndex"),
                        new(true, OuterRadiusMm: srcRes.BodyRadiusMm, HeightMm: layer.ThicknessMm,
                            Summary: $"{PartDimensionsMetadata.FormatMm(layer.ThicknessMm)} thick · Ø{2.0 * srcRes.BodyRadiusMm:G8} mm"),
                        effThickness: layer.ThicknessMm, isInverted: enc.Inverted,
                        customCoords: FormatSourceFrameText(request, enc.Inverted, null));
                    upperZ -= layer.ThicknessMm;
                }
                var envRect = ProjectWorldBoundsToPlane(BoundingBox3D.FromOrientedCylinder(encWorld, srcRes.BodyRadiusMm, -0.5 * srcRes.BodyThicknessMm, 0.5 * srcRes.BodyThicknessMm), activePlane!);
                parts.Add(new SchematicPartEntry("source", $"{sourceLabel} · foil disc",
                    $"Ø{2.0 * srcRes.BodyRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(srcRes.BodyThicknessMm)}",
                    new(true, OuterRadiusMm: srcRes.BodyRadiusMm, HeightMm: srcRes.BodyThicknessMm,
                        Summary: $"Ø{2.0 * srcRes.BodyRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(srcRes.BodyThicknessMm)}"),
                    "Composite foil", new(SetupSection.Source, "SelectedEncapsulationPresetIndex"), RegionFromRect(envRect),
                    SchematicElementClassification.AbstractMarker, SchematicProvenance.OfflineAnalytic,
                    isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                    FormatSourceFrameText(request, enc.Inverted, null), null, false, false, true, true, true,
                    "Composite foil envelope.", ImmutableArray<string>.Empty, EffectiveThicknessMm: srcRes.BodyThicknessMm, IsInverted: enc.Inverted));
                partById["source"] = parts[^1];

                // Zero-thickness emission plane marker!
                if (resolved is not null && request.SourceMarker is { } marker)
                {
                    var pCenter = activePlane!.WorldToPlane(marker.CenterWorldMm);
                    var tangentW = activePlane.NormalWorld.Cross(marker.NormalWorld);
                    if (tangentW.LengthSquared <= 1e-12) tangentW = activePlane.AxisUWorld;
                    else tangentW = tangentW.Normalized();
                    var seg = SchematicContour2D.LineSegment(
                        activePlane.WorldToPlane(marker.CenterWorldMm - marker.RadiusMm * tangentW),
                        activePlane.WorldToPlane(marker.CenterWorldMm + marker.RadiusMm * tangentW));
                    var mb = seg.ExactBoundsMm;
                    bool offP = Math.Abs(activePlane.SignedDistanceToPlane(marker.CenterWorldMm)) > 1e-4;
                    shapes.Add(new SchematicShape2D("active", null, SchematicElementClassification.AbstractMarker,
                        SchematicProvenance.OfflineAnalytic, SchematicLegendRole.SourceEmissionPlane,
                        isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                        string.Empty, false, true, false, "Zero-thickness emission plane has no physical solid.",
                        false, true, true, ImmutableArray.Create(seg), mb,
                        ProjectionTag: offP ? "[marker · off-plane]" : null,
                        DistanceFromSourceFrontMm: marker.DistanceFromSourceFrontMm, IsInverted: enc.Inverted));
                    parts.Add(new SchematicPartEntry("active", "Emission plane",
                        $"Ø{2.0 * marker.RadiusMm:G8} mm · zero thickness",
                        new(true, OuterRadiusMm: marker.RadiusMm, HeightMm: 0.0, Summary: $"Ø{2.0 * marker.RadiusMm:G8} mm · zero thickness"),
                        string.Empty, new(SetupSection.Source, "SelectedEncapsulationPresetIndex"), RegionFromRect(mb),
                        SchematicElementClassification.AbstractMarker, SchematicProvenance.OfflineAnalytic,
                        isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                        FormatSourceFrameText(request, enc.Inverted, marker.DistanceFromSourceFrontMm),
                        offP ? "[marker · off-plane]" : null, false, true, false, true, true,
                        "Zero-thickness emission plane has no physical solid.", ImmutableArray<string>.Empty,
                        EffectiveThicknessMm: 0.0, DistanceFromSourceFrontMm: marker.DistanceFromSourceFrontMm, IsInverted: enc.Inverted));
                    partById["active"] = parts[^1];
                    _ = pCenter;
                }
            }
            else
            {
                double tBody = srcRes.BodyThicknessMm;
                EmitSolid("source", $"{sourceLabel} · capsule",
                    new NativeTubeShape(srcRes.InsertRadiusMm, srcRes.BodyRadiusMm, tBody, 0, TwoPi),
                    encWorld, SchematicLegendRole.SourceContainer, enc.BodyMaterialKey, false, false, true,
                    new(SetupSection.Source, "EncapsulationBodyDiameterMm"),
                    new(true, OuterRadiusMm: srcRes.BodyRadiusMm, InnerRadiusMm: srcRes.InsertRadiusMm, HeightMm: tBody,
                        Summary: $"Ø{2.0 * srcRes.BodyRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(tBody)}"),
                    isInverted: enc.Inverted, customCoords: FormatSourceFrameText(request, enc.Inverted, null));
                if (srcRes.WindowThicknessMm > 0.0005)
                    EmitSolid("cover", "Capsule window",
                        new NativeTubeShape(0, srcRes.InsertRadiusMm, srcRes.WindowThicknessMm, 0, TwoPi),
                        RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0, 0, -0.5 * tBody + 0.5 * srcRes.WindowThicknessMm), Mat3D.Identity)),
                        SchematicLegendRole.SourceCapsuleWindow, enc.WindowMaterialKey, false, false, true,
                        new(SetupSection.Source, "EncapsulationWindowThicknessMm"),
                        new(true, OuterRadiusMm: srcRes.InsertRadiusMm, HeightMm: srcRes.WindowThicknessMm, Summary: PartDimensionsMetadata.FormatMm(srcRes.WindowThicknessMm)),
                        isInverted: enc.Inverted);
                EmitSolid("active", "Active deposit",
                    new NativeTubeShape(0, srcRes.ActiveRadiusMm, srcRes.ActiveThicknessMm, 0, TwoPi),
                    RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0, 0, -0.5 * tBody + srcRes.WindowThicknessMm + 0.5 * srcRes.ActiveThicknessMm), Mat3D.Identity)),
                    SchematicLegendRole.SourceActiveDeposit, enc.PlugMaterialKey, false, false, true,
                    new(SetupSection.Source, "EncapsulationActiveThicknessMm"),
                    new(true, OuterRadiusMm: srcRes.ActiveRadiusMm, HeightMm: srcRes.ActiveThicknessMm,
                        Summary: $"Ø{2.0 * srcRes.ActiveRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(srcRes.ActiveThicknessMm)}"),
                    isInverted: enc.Inverted);
                double tPlug = (tBody - srcRes.BackingThicknessMm) - (srcRes.WindowThicknessMm + srcRes.ActiveThicknessMm);
                if (tPlug > 0.001)
                    EmitSolid("plug", "Capsule plug",
                        new NativeTubeShape(0, srcRes.InsertRadiusMm, tPlug, 0, TwoPi),
                        RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0, 0, -0.5 * tBody + srcRes.WindowThicknessMm + srcRes.ActiveThicknessMm + 0.5 * tPlug), Mat3D.Identity)),
                        SchematicLegendRole.SourceCapsulePlug, enc.PlugMaterialKey, false, false, true,
                        new(SetupSection.Source, "SelectedEncapsulationPlugMaterialItem"),
                        new(true, OuterRadiusMm: srcRes.InsertRadiusMm, HeightMm: tPlug, Summary: PartDimensionsMetadata.FormatMm(tPlug)),
                        isInverted: enc.Inverted);
                if (srcRes.BackingThicknessMm > 0.0005)
                    EmitSolid("backing", "Capsule backing",
                        new NativeTubeShape(0, srcRes.InsertRadiusMm, srcRes.BackingThicknessMm, 0, TwoPi),
                        RigidTransform3D.Compose(encWorld, new RigidTransform3D(new Vec3D(0, 0, 0.5 * tBody - 0.5 * srcRes.BackingThicknessMm), Mat3D.Identity)),
                        SchematicLegendRole.SourceCapsuleBacking, enc.BackingMaterialKey, false, false, true,
                        new(SetupSection.Source, "EncapsulationBackingThicknessMm"),
                        new(true, OuterRadiusMm: srcRes.InsertRadiusMm, HeightMm: srcRes.BackingThicknessMm, Summary: PartDimensionsMetadata.FormatMm(srcRes.BackingThicknessMm)),
                        isInverted: enc.Inverted);
            }
        }
        else if (request.SourceMarker is { } diskMarker)
        {
            var tangentW = activePlane!.NormalWorld.Cross(diskMarker.NormalWorld);
            if (tangentW.LengthSquared <= 1e-12) tangentW = activePlane.AxisUWorld;
            else tangentW = tangentW.Normalized();
            var seg = SchematicContour2D.LineSegment(
                activePlane.WorldToPlane(diskMarker.CenterWorldMm - diskMarker.RadiusMm * tangentW),
                activePlane.WorldToPlane(diskMarker.CenterWorldMm + diskMarker.RadiusMm * tangentW));
            var mb = seg.ExactBoundsMm;
            shapes.Add(new SchematicShape2D("source", null, SchematicElementClassification.AbstractMarker,
                SchematicProvenance.OfflineAnalytic, SchematicLegendRole.SourceEmissionPlane,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                string.Empty, false, true, false, "Zero-thickness emission plane has no physical solid.",
                false, true, true, ImmutableArray.Create(seg), mb));
            string sum = diskMarker.RadiusMm > 0.0 ? $"Ø{2.0 * diskMarker.RadiusMm:G8} mm · zero thickness" : "Point · zero thickness";
            parts.Add(new SchematicPartEntry("source", $"{sourceLabel} · emission disc", sum,
                new(true, OuterRadiusMm: diskMarker.RadiusMm, HeightMm: 0.0, Summary: sum), string.Empty,
                new(SetupSection.Source, "SourceDiskRadiusMm"), RegionFromRect(mb),
                SchematicElementClassification.AbstractMarker, SchematicProvenance.OfflineAnalytic,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatSourceFrameText(request, false, null), null, false, true, false, true, true,
                "Zero-thickness emission plane has no physical solid.", ImmutableArray<string>.Empty, EffectiveThicknessMm: 0.0));
            partById["source"] = parts[^1];
            srcBounds = srcBounds.Union(mb);
            contentBounds = contentBounds.Union(mb);
            worldBounds = worldBounds.Union(mb);
        }

        // 3. Standoff marker
        AddStandoffMarker(request, detWorld, activePlane!, isWorldSection, SchematicProvenance.OfflineAnalytic, shapes, parts, partById, annotations);

        // 4. Environment (shield, counting room with native 5 mm bench floor, custom objects)
        if (env.IsShieldEnclosure && env.Shield is { } sh)
        {
            double curR = envRes.CavityRadiusMm, curBot = envRes.CavityZBotMm, curTop = envRes.CavityZTopMm;
            var cavRect = ProjectWorldBoundsToPlane(new BoundingBox3D(new(-curR, -curR, curBot), new(curR, curR, curTop)), envPlane!);
            parts.Add(new SchematicPartEntry("cavity", "Shield cavity",
                $"Ø{2.0 * curR:G8} mm × {PartDimensionsMetadata.FormatMm(envRes.CavityHeightMm)}",
                new(true, OuterRadiusMm: curR, HeightMm: envRes.CavityHeightMm), env.AtmosphereMaterialKey,
                new(SetupSection.Environment, "EnvironmentCavityRadiusMm"), RegionFromRect(cavRect),
                SchematicElementClassification.AbstractMarker, SchematicProvenance.OfflineAnalytic,
                CoordinateFrame.WorldRightHandedZUpMm, FormatWorldCoords(new Vec3D(0, 0, 0.5 * (curBot + curTop))),
                null, false, false, false, true, true, "Shield interior cavity (void).", ImmutableArray<string>.Empty));
            partById["cavity"] = parts[^1];

            void EmitShell(string id, string name, double t, string mat, string field, SchematicLegendRole role)
            {
                if (t <= 0.001) return;
                double midZ = 0.5 * (curBot + curTop);
                double h = curTop - curBot;
                EmitSolid(id, name, new NativeTubeShape(curR, curR + t, h, 0, TwoPi),
                    new RigidTransform3D(new Vec3D(0, 0, midZ), Mat3D.Identity), role, mat, false, true, false,
                    new(SetupSection.Environment, field),
                    new(true, OuterRadiusMm: curR + t, InnerRadiusMm: curR, HeightMm: h + 2 * t, WallThicknessMm: t, Summary: PartDimensionsMetadata.FormatMm(t)),
                    hatched: role == SchematicLegendRole.ShieldLead);
                EmitSolid(id + "-bot", name, new NativeTubeShape(0, curR + t, t, 0, TwoPi),
                    new RigidTransform3D(new Vec3D(0, 0, curBot - 0.5 * t), Mat3D.Identity), role, mat, false, true, false,
                    new(SetupSection.Environment, field), new(true), hatched: role == SchematicLegendRole.ShieldLead, addPart: false);
                EmitSolid(id + "-top", name, new NativeTubeShape(0, curR + t, t, 0, TwoPi),
                    new RigidTransform3D(new Vec3D(0, 0, curTop + 0.5 * t), Mat3D.Identity), role, mat, false, true, false,
                    new(SetupSection.Environment, field), new(true), hatched: role == SchematicLegendRole.ShieldLead, addPart: false);
                curR += t; curBot -= t; curTop += t;
            }
            EmitShell("inner", "Inner liner", envRes.LinerCuMm, sh.CopperLinerMaterialKey, "EnvironmentCopperThicknessMm", SchematicLegendRole.ShieldCopper);
            EmitShell("liner", "Intermediate liner", envRes.LinerSnMm, sh.TinLinerMaterialKey, "EnvironmentTinThicknessMm", SchematicLegendRole.ShieldTin);
            EmitShell("shield", "Shield", envRes.LeadThicknessMm, sh.ShieldMaterialKey, "EnvironmentLeadThicknessMm", SchematicLegendRole.ShieldLead);
        }

        if (env.IsCountingRoom && env.CountingRoom is { } room)
        {
            // Native DetectorConstruction.cc:1711 enforces min 5.0 mm table thickness.
            double tTable = Math.Max(5.0, room.TableThicknessMm);
            double zTableCenter = envRes.TableZTopMm - 0.5 * tTable;
            EmitSolid("bench", "Bench",
                new NativeBoxShape(0.5 * envRes.TableLengthXMm, 0.5 * envRes.TableWidthYMm, 0.5 * tTable),
                new RigidTransform3D(new Vec3D(envRes.TableCenterXMm, 0, zTableCenter), Mat3D.Identity),
                SchematicLegendRole.CountingTable, room.TableMaterialKey, false, true, false,
                new(SetupSection.Environment, "EnvironmentTableThicknessMm"),
                new(true, WidthMm: envRes.TableLengthXMm, DepthMm: envRes.TableWidthYMm, HeightMm: tTable,
                    Summary: $"{envRes.TableLengthXMm:G8} × {envRes.TableWidthYMm:G8} × {tTable:G8} mm"),
                hatched: true, effThickness: tTable);

            double dRoom = envRes.RoomWallDistanceMm, tWall = envRes.RoomWallThicknessMm;
            double zFloor = envRes.RoomFloorZMm, zCeil = envRes.RoomCeilingZMm;
            double hRoom = zCeil - zFloor, zMid = 0.5 * (zFloor + zCeil);
            var roomDims = new PartDimensionsMetadata(true, WidthMm: 2 * (dRoom + tWall), DepthMm: 2 * (dRoom + tWall),
                HeightMm: hRoom + 2 * tWall, WallThicknessMm: tWall,
                Summary: $"Wall at ±{dRoom / 1000.0:G8} m · {PartDimensionsMetadata.FormatMm(tWall)} thick");
            EmitSolid("room", "Counting room", new NativeBoxShape(dRoom + tWall, dRoom + tWall, 0.5 * tWall),
                new RigidTransform3D(new Vec3D(0, 0, zFloor - 0.5 * tWall), Mat3D.Identity),
                SchematicLegendRole.CountingRoom, room.WallMaterialKey, false, true, false,
                new(SetupSection.Environment, "EnvironmentRoomDistanceM"), roomDims, hatched: true);
            EmitSolid("room", "Counting room", new NativeBoxShape(dRoom + tWall, dRoom + tWall, 0.5 * tWall),
                new RigidTransform3D(new Vec3D(0, 0, zCeil + 0.5 * tWall), Mat3D.Identity),
                SchematicLegendRole.CountingRoom, room.WallMaterialKey, false, true, false,
                new(SetupSection.Environment, "EnvironmentRoomDistanceM"), roomDims, hatched: true, addPart: false);
            EmitSolid("room", "Counting room", new NativeBoxShape(0.5 * tWall, dRoom, 0.5 * hRoom),
                new RigidTransform3D(new Vec3D(-dRoom - 0.5 * tWall, 0, zMid), Mat3D.Identity),
                SchematicLegendRole.CountingRoom, room.WallMaterialKey, false, true, false,
                new(SetupSection.Environment, "EnvironmentRoomDistanceM"), roomDims, hatched: true, addPart: false);
            EmitSolid("room", "Counting room", new NativeBoxShape(0.5 * tWall, dRoom, 0.5 * hRoom),
                new RigidTransform3D(new Vec3D(dRoom + 0.5 * tWall, 0, zMid), Mat3D.Identity),
                SchematicLegendRole.CountingRoom, room.WallMaterialKey, false, true, false,
                new(SetupSection.Environment, "EnvironmentRoomDistanceM"), roomDims, hatched: true, addPart: false);
        }

        var customMetaById = request.InspectorCustomObjects.ToDictionary(e => e.ObjectId, StringComparer.OrdinalIgnoreCase);
        foreach (var obj in env.EnabledCustomObjects)
        {
            var solid = BuildCustomSolidShape(obj);
            var transform = CustomObjectGeometry.BuildTransform(in obj);
            string dispName = customMetaById.TryGetValue(obj.ObjectId, out var meta) ? meta.DisplayName : obj.ObjectId;
            var dims = BuildExactDimensionsFromNativeSolid(solid, obj.NormalizedShape);
            EmitSolid("object/" + obj.ObjectId, dispName, solid, transform, SchematicLegendRole.CustomObject,
                obj.MaterialKey, false, true, false,
                new(SetupSection.Environment, "SelectedCustomObject.XMm", obj.ObjectId), dims,
                hatched: true, objectId: obj.ObjectId, isOverlap: overlaps.Contains(obj.ObjectId));
        }

        AddNonActiveCustomObjects(customMetaById, partById, parts, envPlane!);
        BuildLegend(shapes, parts, request, legend);

        return new SchematicModel2D(
            Provenance: SchematicProvenance.OfflineAnalytic,
            ActivePlaneSpec: spec,
            ActivePlane: activePlane,
            IsValid: true,
            IsPartial: hasUnsupported,
            HasUnsupportedParts: hasUnsupported,
            HasOutOfPlaneDetectorOrSource: hasOutOfPlane,
            OutOfPlaneRepresentationNote: outOfPlaneNote,
            GeometryBuildId: null,
            PhysicalDigest: null,
            RequestDigest: request.Digest,
            Shapes: shapes.ToImmutable(),
            Parts: parts.ToImmutable(),
            Annotations: annotations.ToImmutable(),
            Legend: legend.ToImmutable(),
            Warnings: warnings.ToImmutable(),
            DetectorBoundsMm: detBounds,
            SourceBoundsMm: srcBounds,
            ContentBoundsMm: contentBounds,
            WorldBoundsMm: worldBounds);
    }

    private static void AddNativeAggregates(
        NativeGeometryScene scene, GeometryRequest? request, string sourceLabel, bool isWorldSection,
        SchematicPlaneTransform activePlane, SchematicPlaneTransform envPlane, RigidTransform3D detWorld,
        bool isFoil, bool isFoilInverted, NativeGeometryPlacement? foilEnv, NativeGeometryPlacement[] foilPlacements, double foilTotalMm,
        Dictionary<string, List<NativeGeometryPlacement>> shieldPlacements, List<NativeGeometryPlacement> roomPlacements,
        NativeGeometryPlacement? benchPlacement, NativeGeometryPlacement? boreParentDead, NativeSolidShape? boreCutSolid,
        NativeGeometryPlacement? wellCrystalPlacement, NativeSolidShape? wellCutSolid,
        Dictionary<string, CustomObjectInspectorEntry> customMetaById,
        Dictionary<string, SchematicPartEntry> partById, ImmutableArray<SchematicPartEntry>.Builder parts,
        ImmutableArray<SchematicShape2D>.Builder shapes, ImmutableArray<SchematicAnnotationAnchor>.Builder annotations,
        ref Rect2D detBounds, ref Rect2D srcBounds, ref Rect2D worldBounds, ref double foilEmissionFromFrontMm)
    {
        _ = customMetaById; _ = detBounds; _ = foilEmissionFromFrontMm;
        // Housing / Cryostat aggregate
        var housingGroup = scene.Placements.Where(p => p.PartId == "housing").ToArray();
        if (housingGroup.Length > 0 && !partById.ContainsKey("housing"))
        {
            var b = Rect2D.Empty;
            foreach (var p in housingGroup) b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, activePlane));
            bool isCoax = housingGroup.Any(p => PlacementName(p).StartsWith("Cryo", StringComparison.Ordinal));
            var first = housingGroup[0];
            var firstSolid = NativeSolidParser.Parse(first.Descriptor.GetProperty("shape"));
            double wallT = firstSolid switch
            {
                NativeTubeShape t when t.InnerRadiusMm > 0 => t.OuterRadiusMm - t.InnerRadiusMm,
                NativeBooleanShape { Left: NativeBoxShape ob, Right: NativeBoxShape ib } => ob.HalfX - ib.HalfX,
                _ => request?.Input.Detector.CasingThicknessMm ?? 0.0
            };
            parts.Add(new SchematicPartEntry(
                "housing", isCoax ? "Cryostat" : "Housing", $"Side wall {PartDimensionsMetadata.FormatMm(wallT)}",
                new(true, WallThicknessMm: wallT, Summary: $"Side wall {PartDimensionsMetadata.FormatMm(wallT)}"),
                PlacementMaterialName(first), new(SetupSection.Detector, "CasingThicknessMm"), RegionFromRect(b),
                SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatWorldCoords(detWorld.TranslationMm), null, false, false, true, true, true,
                null, housingGroup.Select(p => p.Id).ToImmutableArray(), EffectiveThicknessMm: wallT));
            partById["housing"] = parts[^1];
        }

        // Reflector aggregate
        var refGroup = scene.Placements.Where(p => p.PartId == "reflector").ToArray();
        if (refGroup.Length > 0 && !partById.ContainsKey("reflector"))
        {
            var b = Rect2D.Empty;
            foreach (var p in refGroup) b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, activePlane));
            var first = refGroup[0];
            var s = NativeSolidParser.Parse(first.Descriptor.GetProperty("shape"));
            double wallT = s is NativeTubeShape t ? (t.InnerRadiusMm > 0 ? t.OuterRadiusMm - t.InnerRadiusMm : t.HeightMm) : (request?.Input.Detector.ReflectorThicknessMm ?? 0.0);
            parts.Add(new SchematicPartEntry(
                "reflector", "Front reflector", PartDimensionsMetadata.FormatMm(wallT),
                new(true, WallThicknessMm: wallT, Summary: PartDimensionsMetadata.FormatMm(wallT)),
                PlacementMaterialName(first), new(SetupSection.Detector, "ReflectorThicknessMm"), RegionFromRect(b),
                SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatWorldCoords(detWorld.TranslationMm), null, false, false, true, true, true,
                null, refGroup.Select(p => p.Id).ToImmutableArray(), EffectiveThicknessMm: wallT));
            partById["reflector"] = parts[^1];
        }

        // Coaxial bore entry from actual subtracted solid inside DeadLayer_Phys
        if (boreParentDead is not null && boreCutSolid is not null && !partById.ContainsKey("bore"))
        {
            double rCore = 0.0, dCore = 0.0;
            var boreNode = boreCutSolid is NativeTransformedShape td ? td.Operand : boreCutSolid;
            if (boreNode is NativeBooleanShape { Left: NativeTubeShape cyl })
            {
                rCore = cyl.OuterRadiusMm;
                dCore = request?.Input.Detector.Coaxial is { } cx
                    ? Math.Min(NativeSolidSlicerLength(boreParentDead) - 4.0, Math.Max(2.0, cx.CoreDepthMm))
                    : cyl.HeightMm - 1.0;
            }
            var b = ProjectWorldBoundsToPlane(boreParentDead.WorldBounds, activePlane);
            parts.Add(new SchematicPartEntry("bore", "Rear bore",
                $"Ø{2.0 * rCore:G8} mm · depth {PartDimensionsMetadata.FormatMm(dCore)}",
                new(true, OuterRadiusMm: rCore, HeightMm: dCore, Summary: $"Ø{2.0 * rCore:G8} mm · depth {PartDimensionsMetadata.FormatMm(dCore)}"),
                "G4_Galactic", new(SetupSection.Detector, "CoaxialCoreRadiusMm"), RegionFromRect(b),
                SchematicElementClassification.AbstractMarker, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatWorldCoords(detWorld.TranslationMm), null, false, false, false, true, true,
                "Vacuum cavity (void region).", ImmutableArray<string>.Empty, EffectiveThicknessMm: dCore));
            partById["bore"] = parts[^1];
        }

        // Well-type sample well entry from native liner placements / cut solid
        var wellGroup = scene.Placements.Where(p => p.PartId == "well").ToArray();
        if ((wellGroup.Length > 0 || wellCutSolid is not null) && !partById.ContainsKey("well"))
        {
            var tube = wellGroup.Select(p => NativeSolidParser.Parse(p.Descriptor.GetProperty("shape"))).OfType<NativeTubeShape>().FirstOrDefault(t => t.InnerRadiusMm > 0);
            double rWell = tube?.InnerRadiusMm ?? request?.ResolvedDimensions?.Detector.EffectiveWellRadiusMm ?? 0.0;
            double tLiner = tube is not null ? tube.OuterRadiusMm - tube.InnerRadiusMm : 0.0;
            double dWell = request?.ResolvedDimensions?.Detector.EffectiveWellDepthMm ?? 0.0;
            var b = Rect2D.Empty;
            foreach (var p in wellGroup) b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, activePlane));
            if (b.IsEmpty && wellCrystalPlacement is not null) b = ProjectWorldBoundsToPlane(wellCrystalPlacement.WorldBounds, activePlane);
            parts.Add(new SchematicPartEntry("well", "Sample well",
                $"Ø{2.0 * rWell:G8} mm · depth {PartDimensionsMetadata.FormatMm(dWell)}",
                new(true, InnerRadiusMm: rWell, OuterRadiusMm: rWell + tLiner, HeightMm: dWell, WallThicknessMm: tLiner,
                    Summary: $"Ø{2.0 * rWell:G8} mm · depth {PartDimensionsMetadata.FormatMm(dWell)}"),
                wellGroup.Length > 0 ? PlacementMaterialName(wellGroup[0]) : "G4_Al",
                new(SetupSection.Detector, "WellRadiusMm"), RegionFromRect(b),
                wellGroup.Length > 0 ? SchematicElementClassification.PhysicalSection : SchematicElementClassification.AbstractMarker,
                SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatWorldCoords(detWorld.TranslationMm), null, false, false, wellGroup.Length > 0, true, true,
                wellGroup.Length > 0 ? null : "Unlined well cavity.", wellGroup.Select(p => p.Id).ToImmutableArray()));
            partById["well"] = parts[^1];
        }

        // Composite foil envelope summary entry
        if (isFoil && foilEnv is not null && !partById.ContainsKey("source"))
        {
            double r = foilPlacements.Select(p => NativeSolidParser.Parse(p.Descriptor.GetProperty("shape"))).OfType<NativeTubeShape>().First().OuterRadiusMm;
            var b = ProjectWorldBoundsToPlane(foilEnv.WorldBounds, activePlane);
            string sum = $"Ø{2.0 * r:G8} mm × {PartDimensionsMetadata.FormatMm(foilTotalMm)}";
            parts.Add(new SchematicPartEntry("source", $"{sourceLabel} · foil disc", sum,
                new(true, OuterRadiusMm: r, HeightMm: foilTotalMm, Summary: sum), "Composite foil",
                new(SetupSection.Source, "SelectedEncapsulationPresetIndex"), RegionFromRect(b),
                SchematicElementClassification.AbstractMarker, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatSourceFrameText(request, isFoilInverted, null), null, false, false, true, true, true,
                "Composite foil envelope.", ImmutableArray.Create(foilEnv.Id), EffectiveThicknessMm: foilTotalMm, IsInverted: isFoilInverted));
            partById["source"] = parts[^1];
            srcBounds = srcBounds.Union(b);
            worldBounds = worldBounds.Union(b);
        }

        // Marinelli aggregated source & matrix entries
        var marWalls = scene.Placements.Where(p => PlacementName(p).StartsWith("Mar", StringComparison.Ordinal) && p.PartId == "source").ToArray();
        if (marWalls.Length > 0 && !partById.ContainsKey("source"))
        {
            var b = Rect2D.Empty;
            foreach (var p in marWalls) b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, activePlane));
            var lid = marWalls.Select(p => NativeSolidParser.Parse(p.Descriptor.GetProperty("shape"))).OfType<NativeTubeShape>().FirstOrDefault(t => t.InnerRadiusMm == 0);
            double wallT = lid?.HeightMm ?? 0.0;
            double rOut = lid?.OuterRadiusMm ?? 0.0;
            string sum = $"Ø{2.0 * rOut:G8} mm · wall {PartDimensionsMetadata.FormatMm(wallT)}";
            parts.Add(new SchematicPartEntry("source", "Marinelli", sum,
                new(true, OuterRadiusMm: rOut, WallThicknessMm: wallT, Summary: sum),
                PlacementMaterialName(marWalls[0]), new(SetupSection.Source, "MarinelliVolumeMl"), RegionFromRect(b),
                SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatSourceFrameText(request, false, null), null, false, false, true, true, true,
                null, marWalls.Select(p => p.Id).ToImmutableArray()));
            partById["source"] = parts[^1];
        }
        var marMat = scene.Placements.Where(p => PlacementName(p).StartsWith("Mar", StringComparison.Ordinal) && p.PartId == "matrix").ToArray();
        if (marMat.Length > 0 && !partById.ContainsKey("matrix"))
        {
            var b = Rect2D.Empty;
            double fillSum = 0.0;
            foreach (var p in marMat)
            {
                b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, activePlane));
                fillSum += NativeShapeHeight(p);
            }
            parts.Add(new SchematicPartEntry("matrix", $"{sourceLabel} · sample", $"Fill {PartDimensionsMetadata.FormatMm(fillSum)}",
                new(true, HeightMm: fillSum, Summary: $"Fill {PartDimensionsMetadata.FormatMm(fillSum)}"),
                PlacementMaterialName(marMat[0]), new(SetupSection.Source, "MarinelliVolumeMl"), RegionFromRect(b),
                SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatSourceFrameText(request, false, null), null, false, false, true, true, true,
                null, marMat.Select(p => p.Id).ToImmutableArray(), EffectiveThicknessMm: fillSum));
            partById["matrix"] = parts[^1];
        }

        // Capsule rim aggregate
        var encRim = scene.Placements.FirstOrDefault(p => PlacementName(p) == "Enc_BodyRim_Phys");
        if (encRim is not null && !partById.ContainsKey("source"))
        {
            var s = BuildExactDimensionsFromNativeSolid(NativeSolidParser.Parse(encRim.Descriptor.GetProperty("shape")), null);
            var b = ProjectWorldBoundsToPlane(encRim.WorldBounds, activePlane);
            parts.Add(new SchematicPartEntry("source", $"{sourceLabel} · capsule", s.Summary, s,
                PlacementMaterialName(encRim), new(SetupSection.Source, "EncapsulationBodyDiameterMm"), RegionFromRect(b),
                SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
                FormatSourceFrameText(request, isFoilInverted, null), null, false, false, true, true, true,
                null, ImmutableArray.Create(encRim.Id), EffectiveThicknessMm: s.HeightMm, IsInverted: isFoilInverted));
            partById["source"] = parts[^1];
        }

        // Shield layers + cavity
        foreach (var (key, label, field) in new[]
        {
            ("inner", "Inner liner", "EnvironmentCopperThicknessMm"),
            ("liner", "Intermediate liner", "EnvironmentTinThicknessMm"),
            ("shield", "Shield", "EnvironmentLeadThicknessMm")
        })
        {
            if (!shieldPlacements.TryGetValue(key, out var group) || group.Count == 0 || partById.ContainsKey(key)) continue;
            var barrel = group.Select(p => NativeSolidParser.Parse(p.Descriptor.GetProperty("shape"))).OfType<NativeTubeShape>().FirstOrDefault(t => t.InnerRadiusMm > 0);
            double t = barrel is not null ? barrel.OuterRadiusMm - barrel.InnerRadiusMm : 0.0;
            var b = Rect2D.Empty;
            foreach (var p in group) b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, envPlane));
            parts.Add(new SchematicPartEntry(key, label, PartDimensionsMetadata.FormatMm(t),
                new(true, OuterRadiusMm: barrel?.OuterRadiusMm, InnerRadiusMm: barrel?.InnerRadiusMm, WallThicknessMm: t, Summary: PartDimensionsMetadata.FormatMm(t)),
                PlacementMaterialName(group[0]), new(SetupSection.Environment, field), RegionFromRect(b),
                SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                CoordinateFrame.WorldRightHandedZUpMm, FormatWorldCoords(group[0].WorldTransform.TranslationMm),
                null, false, false, true, true, true, null, group.Select(p => p.Id).ToImmutableArray(), EffectiveThicknessMm: t));
            partById[key] = parts[^1];
            if (key == "shield")
                annotations.Add(new SchematicAnnotationAnchor("shield", b.Center, b, SchematicElementClassification.PhysicalSection,
                    label, PartDimensionsMetadata.FormatMm(t), PlacementMaterialName(group[0]), null, false, 30));
        }
        if (shieldPlacements.TryGetValue("inner", out var innerGrp) || shieldPlacements.TryGetValue("shield", out innerGrp))
        {
            var barrel = innerGrp!.Select(p => NativeSolidParser.Parse(p.Descriptor.GetProperty("shape"))).OfType<NativeTubeShape>().FirstOrDefault(t => t.InnerRadiusMm > 0);
            if (barrel is not null && !partById.ContainsKey("cavity"))
            {
                double rCav = barrel.InnerRadiusMm, hCav = barrel.HeightMm;
                var b = ProjectWorldBoundsToPlane(innerGrp[0].WorldBounds, envPlane);
                parts.Add(new SchematicPartEntry("cavity", "Shield cavity",
                    $"Ø{2.0 * rCav:G8} mm × {PartDimensionsMetadata.FormatMm(hCav)}",
                    new(true, OuterRadiusMm: rCav, HeightMm: hCav),
                    request?.Input.Environment.AtmosphereMaterialKey ?? "G4_AIR",
                    new(SetupSection.Environment, "EnvironmentCavityRadiusMm"), RegionFromRect(b),
                    SchematicElementClassification.AbstractMarker, SchematicProvenance.NativeConstructed,
                    CoordinateFrame.WorldRightHandedZUpMm, FormatWorldCoords(innerGrp[0].WorldTransform.TranslationMm),
                    null, false, false, false, true, true, "Shield interior cavity (void).", ImmutableArray<string>.Empty));
                partById["cavity"] = parts[^1];
            }
        }

        // Bench & Counting Room
        if (benchPlacement is not null && !partById.ContainsKey("bench"))
        {
            var dims = BuildExactDimensionsFromNativeSolid(NativeSolidParser.Parse(benchPlacement.Descriptor.GetProperty("shape")), null);
            var b = ProjectWorldBoundsToPlane(benchPlacement.WorldBounds, envPlane);
            parts.Add(new SchematicPartEntry("bench", "Bench", dims.Summary, dims,
                PlacementMaterialName(benchPlacement), new(SetupSection.Environment, "EnvironmentTableThicknessMm"),
                RegionFromRect(b), SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                CoordinateFrame.WorldRightHandedZUpMm, FormatWorldCoords(benchPlacement.WorldTransform.TranslationMm),
                null, false, false, true, true, true, null, ImmutableArray.Create(benchPlacement.Id), EffectiveThicknessMm: dims.HeightMm));
            partById["bench"] = parts[^1];
            annotations.Add(new SchematicAnnotationAnchor("bench", b.Center, b, SchematicElementClassification.PhysicalSection,
                "Bench", dims.Summary, PlacementMaterialName(benchPlacement), null, false, 40));
        }
        if (roomPlacements.Count > 0 && !partById.ContainsKey("room"))
        {
            var b = Rect2D.Empty;
            double wallT = 0.0;
            foreach (var p in roomPlacements)
            {
                b = b.Union(ProjectWorldBoundsToPlane(p.WorldBounds, envPlane));
                if (PlacementName(p) == "RoomFloor_Phys" && NativeSolidParser.Parse(p.Descriptor.GetProperty("shape")) is NativeBoxShape fb)
                    wallT = 2.0 * fb.HalfZ;
            }
            double dist = Math.Max(0.0, 0.5 * b.Width - wallT);
            string sum = $"Wall at ±{dist / 1000.0:G8} m · {PartDimensionsMetadata.FormatMm(wallT)} thick";
            parts.Add(new SchematicPartEntry("room", "Counting room", sum,
                new(true, WidthMm: b.Width, HeightMm: b.Height, WallThicknessMm: wallT, Summary: sum),
                PlacementMaterialName(roomPlacements[0]), new(SetupSection.Environment, "EnvironmentRoomDistanceM"),
                RegionFromRect(b), SchematicElementClassification.PhysicalSection, SchematicProvenance.NativeConstructed,
                CoordinateFrame.WorldRightHandedZUpMm, FormatWorldCoords(Vec3D.Zero),
                null, false, false, true, true, true, null, roomPlacements.Select(p => p.Id).ToImmutableArray(), EffectiveThicknessMm: wallT));
            partById["room"] = parts[^1];
            annotations.Add(new SchematicAnnotationAnchor("room", b.Center, b, SchematicElementClassification.PhysicalSection,
                "Counting room", sum, PlacementMaterialName(roomPlacements[0]), null, false, 60));
        }

        _ = shapes;
    }

    private static void AddStandoffMarker(
        GeometryRequest request, RigidTransform3D detWorld, SchematicPlaneTransform activePlane,
        bool isWorldSection, SchematicProvenance provenance,
        ImmutableArray<SchematicShape2D>.Builder shapes, ImmutableArray<SchematicPartEntry>.Builder parts,
        Dictionary<string, SchematicPartEntry> partById, ImmutableArray<SchematicAnnotationAnchor>.Builder annotations)
    {
        if (request.ResolvedDimensions is not { } rd || partById.ContainsKey("standoff")) return;
        double standoff = request.Input.Source.StandoffDistanceMm;
        double faceZ = rd.Source.InWell
            ? 0.5 * rd.Detector.CrystalAxialLengthMm - rd.Detector.EffectiveWellDepthMm
            : rd.Detector.FrontWindowZMm;
        var p0 = activePlane.WorldToPlane(detWorld.TransformPoint(new Vec3D(0, 0, faceZ)));
        var p1 = activePlane.WorldToPlane(detWorld.TransformPoint(new Vec3D(0, 0, faceZ + standoff)));
        var seg = SchematicContour2D.LineSegment(p0, p1);
        var mb = seg.ExactBoundsMm;
        shapes.Add(new SchematicShape2D("standoff", null, SchematicElementClassification.AbstractMarker,
            provenance, SchematicLegendRole.Standoff,
            isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
            string.Empty, false, true, false, "Symbolic standoff distance annotation.",
            false, true, true, ImmutableArray.Create(seg), mb));
        string sum = PartDimensionsMetadata.FormatMm(standoff);
        var entry = new SchematicPartEntry("standoff", "Standoff", sum,
            new(true, HeightMm: standoff, Summary: sum), string.Empty,
            new(SetupSection.Source, "StandoffDistanceMm"), RegionFromRect(mb),
            SchematicElementClassification.AbstractMarker, provenance,
            isWorldSection ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm,
            $"Detector +Z from {(rd.Source.InWell ? "well floor" : "front window")}, before source offsets",
            null, false, true, false, true, true, "Symbolic standoff distance annotation.",
            ImmutableArray<string>.Empty, EffectiveThicknessMm: standoff);
        partById["standoff"] = entry;
        parts.Add(entry);
        annotations.Add(new SchematicAnnotationAnchor("standoff", mb.Center, mb,
            SchematicElementClassification.AbstractMarker, "Standoff", sum, string.Empty, null, false, 20));
    }

    private static void AddNonActiveCustomObjects(
        Dictionary<string, CustomObjectInspectorEntry> metaById,
        Dictionary<string, SchematicPartEntry> partById,
        ImmutableArray<SchematicPartEntry>.Builder parts,
        SchematicPlaneTransform envPlane)
    {
        foreach (var entry in metaById.Values)
        {
            string key = "object/" + entry.ObjectId;
            if (partById.ContainsKey(key)) continue;
            var g = entry.GeometryInput;
            var solid = BuildCustomSolidShape(g);
            var dims = BuildExactDimensionsFromNativeSolid(solid, g.NormalizedShape);
            var tr = CustomObjectGeometry.BuildTransform(in g);
            var b = ProjectWorldBoundsToPlane(TransformBounds(solid.ComputeLocalBounds(), tr), envPlane);
            string state = !entry.IsEnabled ? " · disabled" : !entry.IsRenderable ? " · invalid" : "";
            var part = new SchematicPartEntry(
                key, entry.DisplayName + state, dims.Summary, dims, entry.MaterialKey,
                new(SetupSection.Environment, "SelectedCustomObject.XMm", entry.ObjectId),
                RegionFromRect(b),
                entry.IsRenderable ? SchematicElementClassification.ProjectedSilhouette : SchematicElementClassification.Unsupported,
                SchematicProvenance.OfflineAnalytic, CoordinateFrame.WorldRightHandedZUpMm,
                FormatWorldCoords(g.WorldPositionMm), null, false, false, true,
                entry.IsEnabled, entry.IsRenderable,
                !entry.IsEnabled ? "Disabled custom object." : "Invalid custom object parameters.",
                ImmutableArray<string>.Empty, ObjectId: entry.ObjectId);
            partById[key] = part;
            parts.Add(part);
        }
    }

    private static void BuildLegend(
        ImmutableArray<SchematicShape2D>.Builder shapes,
        ImmutableArray<SchematicPartEntry>.Builder parts,
        GeometryRequest? request,
        ImmutableArray<SchematicLegendEntry>.Builder legend)
    {
        var seen = new HashSet<(SchematicLegendRole, string)>();
        int order = 0;
        foreach (var shape in shapes)
        {
            if (shape.LegendRole is SchematicLegendRole.Standoff or SchematicLegendRole.SourceFoilLayer) continue;
            if (!seen.Add((shape.LegendRole, shape.MaterialKey))) continue;
            string lbl = shape.LegendRole switch
            {
                SchematicLegendRole.ActiveCrystal => $"Active crystal ({shape.MaterialKey})",
                SchematicLegendRole.DeadLayer => $"Dead / inactive layer ({shape.MaterialKey})",
                SchematicLegendRole.Housing => $"Housing / cryostat ({shape.MaterialKey})",
                SchematicLegendRole.EntranceWindow => $"Entrance window ({shape.MaterialKey})",
                SchematicLegendRole.Reflector => "Reflector (MgO)",
                SchematicLegendRole.OpticalWindow => $"Optical window ({shape.MaterialKey})",
                SchematicLegendRole.PmtBase => "PMT base",
                SchematicLegendRole.WellLiner => $"Well liner ({shape.MaterialKey})",
                SchematicLegendRole.CopperCup => "Copper mounting cup",
                SchematicLegendRole.ContactPin => "Copper contact pin",
                SchematicLegendRole.SourceContainer => $"Source container ({shape.MaterialKey})",
                SchematicLegendRole.SourceMatrix => $"Sample matrix ({shape.MaterialKey})",
                SchematicLegendRole.SourceActiveDeposit => "Active deposit",
                SchematicLegendRole.SourceCapsuleWindow => $"Capsule window ({shape.MaterialKey})",
                SchematicLegendRole.SourceCapsulePlug => $"Capsule plug ({shape.MaterialKey})",
                SchematicLegendRole.SourceCapsuleBacking => $"Capsule backing ({shape.MaterialKey})",
                SchematicLegendRole.SourceEmissionPlane => "Zero-thickness emission plane",
                SchematicLegendRole.ShieldLead => $"Lead shield ({shape.MaterialKey})",
                SchematicLegendRole.ShieldTin => $"Tin liner ({shape.MaterialKey})",
                SchematicLegendRole.ShieldCopper => $"Copper liner ({shape.MaterialKey})",
                SchematicLegendRole.CountingTable => $"Counting bench ({shape.MaterialKey})",
                SchematicLegendRole.CountingRoom => $"Counting room ({shape.MaterialKey})",
                SchematicLegendRole.CustomObject => $"Custom object ({shape.MaterialKey})",
                SchematicLegendRole.CustomObjectOverlap => $"Overlapping object ({shape.MaterialKey})",
                SchematicLegendRole.Unsupported => $"Unsupported ({shape.PartId})",
                _ => shape.PartId
            };
            legend.Add(new SchematicLegendEntry(shape.LegendRole, lbl, shape.MaterialKey, shape.PartId, null, order++));
        }
        // Atmosphere entry matches existing legend policy.
        string atm = request?.Input.Environment.AtmosphereMaterialKey ?? "G4_AIR";
        legend.Add(new SchematicLegendEntry(SchematicLegendRole.Atmosphere,
            atm == "G4_Galactic" ? "Atmosphere (Vacuum)" : "Atmosphere (Air)", atm, null, null, 999));
        _ = parts;
    }

    private static NativeSolidShape MakeBulletPolycone(double rMax, double zBot, double zTop, double rBul, double rArcC, double zArcC)
    {
        if (rBul <= 0.05) return new NativeTubeShape(0, rMax, zTop - zBot, 0, TwoPi);
        const int nArc = 16;
        var planes = ImmutableArray.CreateBuilder<PolyconePlane>(2 + nArc);
        planes.Add(new PolyconePlane(zBot, 0, rMax));
        planes.Add(new PolyconePlane(zArcC, 0, rMax));
        for (int i = 1; i <= nArc; i++)
        {
            double a = (0.5 * Math.PI) * ((double)i / nArc);
            planes.Add(new PolyconePlane(zArcC + rBul * Math.Sin(a), 0, rArcC + rBul * Math.Cos(a)));
        }
        return new NativePolyconeShape(planes.MoveToImmutable(), 0, TwoPi);
    }

    private static NativeSolidShape MakeCompositeBore(double rHole, double dHole, double rTipRound, double zRear, out double outCylCenterZ)
    {
        double rR = Math.Max(rHole, rTipRound);
        double d = Math.Sqrt(Math.Max(0.0, rR * rR - rHole * rHole));
        double h = rR - d;
        double zBoreTop = zRear + dHole;
        double zChord = zBoreTop - h;
        double zSphereCenter = zChord - d;
        double zCylBot = zRear - 1.0;
        double cylLen = zChord - zCylBot;
        outCylCenterZ = 0.5 * (zCylBot + zChord);
        double thetaCut = (rR > rHole + 1e-4) ? Math.Acos(Math.Clamp(d / rR, 0.0, 1.0)) : 0.5 * Math.PI;
        return new NativeBooleanShape("G4UnionSolid",
            new NativeTubeShape(0, rHole, cylLen, 0, TwoPi),
            new NativeTransformedShape(new RigidTransform3D(new Vec3D(0, 0, zSphereCenter - outCylCenterZ), Mat3D.Identity),
                new NativeSphereShape(0, rR, 0, TwoPi, 0, thetaCut)));
    }

    private static NativeSolidShape BuildCustomSolidShape(CustomObjectGeometryInput obj)
    {
        double sPhi = obj.StartPhiDeg * DegToRad;
        double dPhi = obj.DeltaPhiDeg >= 360.0 - 1e-9 ? TwoPi : obj.DeltaPhiDeg * DegToRad;
        return obj.NormalizedShape switch
        {
            EnvironmentObjectShapes.Box => new NativeBoxShape(0.5 * obj.SizeXMm, 0.5 * obj.SizeYMm, 0.5 * obj.SizeZMm),
            EnvironmentObjectShapes.HollowBox => new NativeBooleanShape("G4SubtractionSolid",
                new NativeBoxShape(0.5 * obj.OuterSizeXMm, 0.5 * obj.OuterSizeYMm, 0.5 * obj.OuterSizeZMm),
                new NativeBoxShape(0.5 * obj.OuterSizeXMm - obj.WallThicknessMm, 0.5 * obj.OuterSizeYMm - obj.WallThicknessMm,
                    obj.NormalizedOpenEnds == EnvironmentObjectOpenEnds.ZEnds ? 0.5 * obj.OuterSizeZMm + 1.0 : 0.5 * obj.OuterSizeZMm - obj.WallThicknessMm)),
            EnvironmentObjectShapes.Cylinder => new NativeTubeShape(0, obj.RadiusMm, obj.HeightMm, sPhi, dPhi),
            EnvironmentObjectShapes.Tube => new NativeTubeShape(obj.InnerRadiusMm, obj.OuterRadiusMm, obj.HeightMm, sPhi, dPhi),
            EnvironmentObjectShapes.Cone => new NativeConeShape(obj.InnerRadiusBottomMm, obj.OuterRadiusBottomMm,
                obj.InnerRadiusTopMm, obj.OuterRadiusTopMm, obj.HeightMm, sPhi, dPhi),
            EnvironmentObjectShapes.Sphere => new NativeSphereShape(obj.InnerRadiusMm, obj.OuterRadiusMm, sPhi, dPhi, 0, Math.PI),
            _ => new NativeUnsupportedShape(obj.NormalizedShape)
        };
    }

    private static bool TryResolvePlanes(
        SectionPlaneSpec spec, in RigidTransform3D detWorld,
        out SchematicPlaneTransform? activePlane, out SchematicPlaneTransform? envPlane, out string? error)
    {
        envPlane = null;
        if (spec.Mode == SectionFrameMode.DetectorSchematic)
        {
            activePlane = SchematicPlaneTransform.ForDetectorSchematic(detWorld, spec.SignedOffsetMm);
            envPlane = SchematicPlaneTransform.WorldXZ(0.0);
            error = null;
            return true;
        }
        if (!SchematicPlaneTransform.TryCreateWorldSection(spec, out activePlane, out error))
            return false;
        envPlane = activePlane;
        return true;
    }

    private static PartDimensionsMetadata BuildExactDimensionsFromNativeSolid(NativeSolidShape solid, string? customShapeHint)
    {
        switch (solid)
        {
            case NativeBoxShape b:
                return new(true, WidthMm: 2 * b.HalfX, DepthMm: 2 * b.HalfY, HeightMm: 2 * b.HalfZ,
                    Summary: $"{2 * b.HalfX:G8} × {2 * b.HalfY:G8} × {2 * b.HalfZ:G8} mm");
            case NativeBooleanShape { OperationKind: "G4SubtractionSolid", Left: NativeBoxShape ob, Right: NativeBoxShape ib }:
            {
                double wall = ob.HalfX - ib.HalfX;
                return new(true, WidthMm: 2 * ob.HalfX, DepthMm: 2 * ob.HalfY, HeightMm: 2 * ob.HalfZ, WallThicknessMm: wall,
                    Summary: $"Outer {2 * ob.HalfX:G8} × {2 * ob.HalfY:G8} × {2 * ob.HalfZ:G8} mm · wall {PartDimensionsMetadata.FormatMm(wall)}");
            }
            case NativeTubeShape t when t.InnerRadiusMm <= 1e-9:
                return new(true, OuterRadiusMm: t.OuterRadiusMm, HeightMm: t.HeightMm,
                    StartPhiDeg: t.StartPhiRad / DegToRad, DeltaPhiDeg: t.DeltaPhiRad / DegToRad,
                    Summary: customShapeHint == EnvironmentObjectShapes.Cylinder
                        ? $"R {t.OuterRadiusMm:G8} × H {t.HeightMm:G8} mm"
                        : $"Ø{2 * t.OuterRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(t.HeightMm)}");
            case NativeTubeShape t:
                return new(true, InnerRadiusMm: t.InnerRadiusMm, OuterRadiusMm: t.OuterRadiusMm, HeightMm: t.HeightMm,
                    WallThicknessMm: t.OuterRadiusMm - t.InnerRadiusMm, StartPhiDeg: t.StartPhiRad / DegToRad, DeltaPhiDeg: t.DeltaPhiRad / DegToRad,
                    Summary: $"R {t.InnerRadiusMm:G8}/{t.OuterRadiusMm:G8} × H {t.HeightMm:G8} mm");
            case NativeConeShape c:
                return new(true, InnerRadiusMm: Math.Min(c.InnerRadiusBottomMm, c.InnerRadiusTopMm),
                    OuterRadiusMm: Math.Max(c.OuterRadiusBottomMm, c.OuterRadiusTopMm), HeightMm: c.HeightMm,
                    StartPhiDeg: c.StartPhiRad / DegToRad, DeltaPhiDeg: c.DeltaPhiRad / DegToRad,
                    Summary: $"R {c.InnerRadiusBottomMm:G8}/{c.OuterRadiusBottomMm:G8} to {c.InnerRadiusTopMm:G8}/{c.OuterRadiusTopMm:G8} · H {PartDimensionsMetadata.FormatMm(c.HeightMm)}");
            case NativeSphereShape s:
                return new(true, InnerRadiusMm: s.InnerRadiusMm, OuterRadiusMm: s.OuterRadiusMm,
                    StartPhiDeg: s.StartPhiRad / DegToRad, DeltaPhiDeg: s.DeltaPhiRad / DegToRad,
                    Summary: $"R {s.InnerRadiusMm:G8}/{s.OuterRadiusMm:G8} mm");
            case NativeBooleanShape { OperationKind: "G4SubtractionSolid", Left: NativePolyconeShape poly }:
            {
                double rMax = poly.Planes.Max(p => p.OuterRadiusMm);
                double h = poly.Planes.Max(p => p.ZMm) - poly.Planes.Min(p => p.ZMm);
                return new(true, OuterRadiusMm: rMax, HeightMm: h, Summary: $"Ø{2 * rMax:G8} mm × {PartDimensionsMetadata.FormatMm(h)}");
            }
            case NativeBooleanShape { OperationKind: "G4SubtractionSolid", Left: NativeTubeShape lt }:
                return new(true, OuterRadiusMm: lt.OuterRadiusMm, HeightMm: lt.HeightMm,
                    Summary: $"Ø{2 * lt.OuterRadiusMm:G8} mm × {PartDimensionsMetadata.FormatMm(lt.HeightMm)}");
            default:
                return new(false, Summary: "Unsupported shape");
        }
    }

    private static SchematicLegendRole MapNativeLegendRole(NativeGeometryPlacement p, string name, bool sensitive, bool isOverlap)
    {
        if (isOverlap) return SchematicLegendRole.CustomObjectOverlap;
        if (sensitive) return SchematicLegendRole.ActiveCrystal;
        if (p.PartId.StartsWith("foil/", StringComparison.Ordinal)) return SchematicLegendRole.SourceFoilLayer;
        if (p.PartId.StartsWith("object/", StringComparison.Ordinal)) return SchematicLegendRole.CustomObject;
        if (name.StartsWith("LeadShield_", StringComparison.Ordinal)) return SchematicLegendRole.ShieldLead;
        if (name.StartsWith("SnLiner_", StringComparison.Ordinal)) return SchematicLegendRole.ShieldTin;
        if (name.StartsWith("CuLiner_", StringComparison.Ordinal)) return SchematicLegendRole.ShieldCopper;
        if (name.StartsWith("HPGe_CuCup_", StringComparison.Ordinal)) return SchematicLegendRole.CopperCup;
        if (name == "ContactPin_Phys") return SchematicLegendRole.ContactPin;
        if (name is "DeadLayer_Phys" or "InactiveHost_Phys") return SchematicLegendRole.DeadLayer;
        if (name is "LinerTube_Phys" or "LinerBot_Phys") return SchematicLegendRole.WellLiner;
        return p.PartId switch
        {
            "housing" => SchematicLegendRole.Housing,
            "window" => SchematicLegendRole.EntranceWindow,
            "reflector" => SchematicLegendRole.Reflector,
            "optical" => SchematicLegendRole.OpticalWindow,
            "pmt" => SchematicLegendRole.PmtBase,
            "matrix" => SchematicLegendRole.SourceMatrix,
            "source" => SchematicLegendRole.SourceContainer,
            "cover" => SchematicLegendRole.SourceCapsuleWindow,
            "active" => SchematicLegendRole.SourceActiveDeposit,
            "plug" => SchematicLegendRole.SourceCapsulePlug,
            "backing" => SchematicLegendRole.SourceCapsuleBacking,
            "bench" => SchematicLegendRole.CountingTable,
            "room" => SchematicLegendRole.CountingRoom,
            _ => SchematicLegendRole.Unsupported
        };
    }

    private static string NormalizePartId(NativeGeometryPlacement p, string name)
    {
        if (name == "DeadLayer_Phys") return "outer";
        if (name == "InactiveHost_Phys") return "dead";
        if (name.StartsWith("LeadShield_", StringComparison.Ordinal)) return "shield";
        if (name.StartsWith("SnLiner_", StringComparison.Ordinal)) return "liner";
        if (name.StartsWith("CuLiner_", StringComparison.Ordinal)) return "inner";
        return p.PartId;
    }

    private static string BuildProjectionTag(string title, double objYMm)
    {
        string prefix = string.IsNullOrWhiteSpace(title) ? string.Empty : title.Trim() + " ";
        return Math.Abs(objYMm) > 1e-4
            ? $"{prefix}[proj · Y={objYMm.ToString("G3", CultureInfo.InvariantCulture)} mm]"
            : $"{prefix}[3D proj]";
    }

    private static string BuildOutOfPlaneNote(DetectorGeometryInput det, SourceGeometryInput src)
    {
        var items = new List<string>(4);
        if (Math.Abs(det.WorldPositionMm.Y) > 1e-4) items.Add(string.Create(CultureInfo.InvariantCulture, $"detector Y = {det.WorldPositionMm.Y:G6} mm"));
        if (Math.Abs(det.AzimuthPhiDeg) > 1e-4) items.Add(string.Create(CultureInfo.InvariantCulture, $"detector azimuth φ = {det.AzimuthPhiDeg:G6}°"));
        if (Math.Abs(src.DetectorLocalOffsetMm.Y) > 1e-4) items.Add(string.Create(CultureInfo.InvariantCulture, $"source Y = {src.DetectorLocalOffsetMm.Y:G6} mm"));
        if (Math.Abs(src.AzimuthPhiDeg) > 1e-4) items.Add(string.Create(CultureInfo.InvariantCulture, $"source azimuth φ = {src.AzimuthPhiDeg:G6}°"));
        return "Detector schematic draws the detector-local X–Z axial plane; out-of-plane values retained in metadata: " + string.Join(", ", items) + ".";
    }

    private static string FormatWorldCoords(Vec3D w) =>
        string.Create(CultureInfo.InvariantCulture, $"World XYZ ({w.X:G8}, {w.Y:G8}, {w.Z:G8}) mm");

    private static string FormatSourceFrameText(GeometryRequest? request, bool inverted, double? distFromFrontMm)
    {
        if (request?.Input.Source is not { } s) return inverted ? "Inverted stack" : "Source local frame";
        string text = string.Create(CultureInfo.InvariantCulture,
            $"Detector-relative XYZ offsets ({s.DetectorLocalOffsetMm.X:G8}, {s.DetectorLocalOffsetMm.Y:G8}, {s.DetectorLocalOffsetMm.Z:G8}) mm · tilt {s.TiltThetaDeg:G6}° · azimuth {s.AzimuthPhiDeg:G6}°\nStandoff {PartDimensionsMetadata.FormatMm(s.StandoffDistanceMm)} from {(s.InWell ? "well floor" : "front window")}");
        if (inverted) text += "\nInverted stack";
        if (distFromFrontMm.HasValue)
            text += $"\n{PartDimensionsMetadata.FormatMm(distFromFrontMm.Value)} from the detector-facing foil front";
        return text;
    }

    private static string GetFoilLayerDisplayName(GeometryRequest? request, NativeGeometryPlacement p, string name)
    {
        int copy = p.Descriptor.TryGetProperty("copyNumber", out var c) ? c.GetInt32() : -1;
        if (request?.Input.Source.Encapsulation?.FoilLayers is { Length: > 0 } layers && copy >= 0 && copy < layers.Length)
            return layers[copy].Name;
        return name;
    }

    private static string ResolveSourceLabel(string? explicitLabel, GeometryRequest? request)
    {
        if (!string.IsNullOrWhiteSpace(explicitLabel)) return explicitLabel.Trim();
        var src = request?.SemanticParts.FirstOrDefault(p => p.PartKey == "source");
        if (src is not null)
        {
            int idx = src.DisplayName.IndexOf(" · ", StringComparison.Ordinal);
            if (idx > 0) return src.DisplayName[..idx];
        }
        return "Source";
    }

    private static string PlacementName(NativeGeometryPlacement p) =>
        p.Descriptor.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
    private static string PlacementRole(NativeGeometryPlacement p) =>
        p.Descriptor.TryGetProperty("role", out var r) ? r.GetString() ?? "" : "";
    private static string PlacementMaterialName(NativeGeometryPlacement p) =>
        p.Descriptor.TryGetProperty("material", out var m) && m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
    private static double NativeShapeHeight(NativeGeometryPlacement p) =>
        p.Descriptor.TryGetProperty("shape", out var s) && s.TryGetProperty("heightMm", out var h) ? h.GetDouble() : 0.0;
    private static double NativeSolidSlicerLength(NativeGeometryPlacement p) =>
        p.LocalBounds.SizeMm.Z;

    private static void AddGrouped(Dictionary<string, List<NativeGeometryPlacement>> map, string key, NativeGeometryPlacement p)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(p);
    }

    private static Rect2D ComputeContoursBounds(ImmutableArray<SchematicContour2D> contours)
    {
        var r = Rect2D.Empty;
        foreach (var c in contours) r = r.Union(c.ExactBoundsMm);
        return r;
    }

    private static Rect2D ProjectWorldBoundsToPlane(BoundingBox3D bounds, SchematicPlaneTransform plane)
    {
        if (bounds.IsEmpty) return Rect2D.Empty;
        var rect = Rect2D.Empty;
        for (int i = 0; i < 8; i++)
        {
            var pt = new Vec3D(
                (i & 1) == 0 ? bounds.MinMm.X : bounds.MaxMm.X,
                (i & 2) == 0 ? bounds.MinMm.Y : bounds.MaxMm.Y,
                (i & 4) == 0 ? bounds.MinMm.Z : bounds.MaxMm.Z);
            rect = rect.ExpandToInclude(plane.WorldToPlane(pt));
        }
        return rect;
    }

    private static BoundingBox3D TransformBounds(BoundingBox3D local, in RigidTransform3D tr)
    {
        if (local.IsEmpty) return local;
        var outBox = BoundingBox3D.Empty;
        for (int i = 0; i < 8; i++)
        {
            var pt = new Vec3D(
                (i & 1) == 0 ? local.MinMm.X : local.MaxMm.X,
                (i & 2) == 0 ? local.MinMm.Y : local.MaxMm.Y,
                (i & 4) == 0 ? local.MinMm.Z : local.MaxMm.Z);
            var wp = tr.TransformPoint(pt);
            outBox = outBox.Union(new BoundingBox3D(wp, wp));
        }
        return outBox;
    }

    private static OrientedRegion2D RegionFromRect(Rect2D r) =>
        r.IsEmpty ? new(Vec2D.Zero, 0.0, 0.0) : new(r.Center, r.Width, r.Height);

    private static OrientedRegion2D ComputeOrientedRegion(
        NativeSolidShape solid, in RigidTransform3D worldTransform, SchematicPlaneTransform plane)
    {
        var local = solid.ComputeLocalBounds();
        if (local.IsEmpty) return new(plane.WorldToPlane(worldTransform.TranslationMm), 0.0, 0.0);
        var center = plane.WorldToPlane(worldTransform.TransformPoint(local.CenterMm));
        var axisZWorld = worldTransform.TransformDirection(Vec3D.UnitZ);
        var axisZPlane = new Vec2D(axisZWorld.Dot(plane.AxisUWorld), axisZWorld.Dot(plane.AxisVWorld));
        double angle = axisZPlane.LengthSquared > 1e-12 ? Math.Atan2(axisZPlane.X, axisZPlane.Z) : 0.0;
        var size = local.SizeMm;
        return new OrientedRegion2D(center, size.X, size.Z, angle);
    }
}
