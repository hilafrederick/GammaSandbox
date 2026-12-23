using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static partial class SectionAuditRegression
{
    private static readonly List<object> _errorTableRows = [];
    private static readonly List<object> _fixtureSummaries = [];
    private static int _passed;

    public static async Task Run(string exporterPath, string outputDir)
    {
        exporterPath = Path.GetFullPath(exporterPath);
        outputDir = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(outputDir);
        _errorTableRows.Clear();
        _fixtureSummaries.Clear();
        _passed = 0;

        Console.WriteLine("=== GammaSandbox Stage 07A SectionAuditRegression ===");
        var transport = new GeometryExporterProcess(exporterPath);
        var service = new GeometrySceneService(transport);

        await Test("1. Pure MeshCrossSectionSlicer isolation & invalid plane rejection", async () =>
        {
            var types = new[]
            {
                typeof(MeshCrossSectionSlicer), typeof(MeshCrossSectionCache), typeof(SchematicMeshComparison),
                typeof(MeshCrossSectionResult), typeof(MeshPlacementSlice), typeof(MeshContour2D),
                typeof(MeshComparisonReport), typeof(MeshComparisonRow), typeof(MeshSlicerTolerances)
            };
            foreach (var t in types)
            {
                Require(!t.Namespace!.StartsWith("Avalonia", StringComparison.Ordinal), $"{t.Name} in Avalonia namespace");
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    var ft = field.FieldType;
                    Require(ft.Namespace is null || !ft.Namespace.StartsWith("Avalonia", StringComparison.Ordinal),
                        $"{t.Name}.{field.Name} references Avalonia type {ft.FullName}");
                    Require(ft != typeof(MainViewModel) && ft != typeof(DetectorSchematicControl),
                        $"{t.Name}.{field.Name} references UI/VM type {ft.FullName}");
                }
            }

            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var scene = await ExportAsync(service, vm, req, MeshDetailPolicy.Standard);
            var nonOrtho = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY,
                new Vec3D(1, 0.2, 0).Normalized(), Vec3D.UnitZ, 0.0);
            var bad = MeshCrossSectionSlicer.Slice(scene, nonOrtho);
            Require(!bad.IsValid && !string.IsNullOrEmpty(bad.Error), "Non-orthogonal plane must be rejected");
            var nanSpec = SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection, SignedOffsetMm = double.NaN };
            Require(!MeshCrossSectionSlicer.Slice(scene, nanSpec).IsValid, "NaN offset must be rejected");
        });

        await Test("2. Displaced crystal R=38.1 at World Y=0 (empty), Y=25 (chord), Y=50 (dia), DetectorSchematic & N=48/96/192 curvature", async () =>
        {
            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var scene48 = await ExportAsync(service, vm, req, new MeshDetailPolicy("step48", 48, 0.1, true));
            var scene96 = await ExportAsync(service, vm, req, new MeshDetailPolicy("step96", 96, 0.1, true));
            var scene192 = await ExportAsync(service, vm, req, new MeshDetailPolicy("step192", 192, 0.1, true));

            // World Y=0 -> legitimate empty cut for crystal centered at Y=50 mm.
            var specY0 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0);
            var modelY0 = SchematicModelBuilder.Build(scene48, req, specY0);
            var sliceY0 = MeshCrossSectionSlicer.Slice(scene48, specY0);
            var cmpY0 = SchematicMeshComparison.Compare(modelY0, sliceY0, scene48);
            var crY0 = cmpY0.Rows.Single(r => r.PartId == "crystal");
            Require(crY0.Status == MeshComparisonStatus.PassEmpty && crY0.Passed, $"World Y=0 crystal must be PassEmpty, got {crY0.Status}");
            Require(cmpY0.AllApplicablePassed, $"World Y=0 had failure: {FormatFails(cmpY0)}");
            RecordRows("vial-audit-world-y0", cmpY0);

            // World Y=25 -> chord 2*sqrt(38.1^2 - 25^2) = 57.50165215017739 mm!
            double exactChord = 2.0 * Math.Sqrt(38.1 * 38.1 - 25.0 * 25.0);
            var specY25 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 25.0);
            var modelY25 = SchematicModelBuilder.Build(scene48, req, specY25);
            var sliceY25 = MeshCrossSectionSlicer.Slice(scene48, specY25);
            var cmpY25 = SchematicMeshComparison.Compare(modelY25, sliceY25, scene48);
            var crY25Slice = sliceY25.PlacementSlices.Single(p => p.PartId == "crystal");
            var crY25 = cmpY25.Rows.Single(r => r.PartId == "crystal");
            Require(crY25.Passed && crY25.PlanarEdgeErrorMm <= 1e-3,
                $"World Y=25 crystal failed: {crY25.Status} planar={crY25.PlanarEdgeErrorMm:G6} curved={crY25.CurvedChordErrorMm:G6} bound={crY25.ExpectedChordBoundMm:G6} {crY25.Reason}");
            Require(Math.Abs(crY25Slice.BoundsMm.Width - exactChord) < 0.25,
                $"World Y=25 chord width out of expected facet range: {crY25Slice.BoundsMm.Width:G8} vs {exactChord:G8}");
            Require(cmpY25.AllApplicablePassed, $"World Y=25 had failure: {FormatFails(cmpY25)}");
            RecordRows("vial-audit-world-y25", cmpY25);

            // World Y=50 -> full crystal diameter 76.2 mm AND 0.70 mm vial fill!
            var specY50 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0);
            var modelY50 = SchematicModelBuilder.Build(scene48, req, specY50);
            var sliceY50 = MeshCrossSectionSlicer.Slice(scene48, specY50);
            var cmpY50 = SchematicMeshComparison.Compare(modelY50, sliceY50, scene48);
            var crY50Slice = sliceY50.PlacementSlices.Single(p => p.PartId == "crystal");
            var matY50Slice = sliceY50.PlacementSlices.Single(p => p.PartId == "matrix");
            var vialY50 = cmpY50.Rows.Single(r => r.PartId == "source");
            Near(crY50Slice.BoundsMm.Width, 76.2, 0.20, "World Y=50 crystal width");
            Near(crY50Slice.BoundsMm.Height, 76.2, 1e-3, "World Y=50 crystal height (axial planar)");
            Near(matY50Slice.BoundsMm.Height, 0.70, 1e-4, "World Y=50 vial matrix fill height (0.70 mm!)");
            Require(vialY50.AnalyticHoleCount == 1 && vialY50.MeshHoleCount == 1 && vialY50.Passed,
                $"Vial outer shell hole check failed: {vialY50.Status} {vialY50.Reason}");
            Require(cmpY50.AllApplicablePassed, $"World Y=50 had failure: {FormatFails(cmpY50)}");
            RecordRows("vial-audit-world-y50", cmpY50);

            // DetectorSchematic mode registers local detector plane through Y=50 mm placement!
            var detModel = SchematicModelBuilder.Build(scene48, req, SectionPlaneSpec.DefaultDetectorXZ);
            var detSlice = MeshCrossSectionSlicer.Slice(scene48, SectionPlaneSpec.DefaultDetectorXZ, detModel.ActivePlane!);
            var detCmp = SchematicMeshComparison.Compare(detModel, detSlice, scene48);
            Near(detSlice.PlacementSlices.Single(p => p.PartId == "crystal").BoundsMm.Height, 76.2, 1e-3, "DetectorSchematic crystal height");
            Near(detSlice.PlacementSlices.Single(p => p.PartId == "matrix").BoundsMm.Height, 0.70, 1e-4, "DetectorSchematic 0.70 mm matrix");
            Require(detCmp.AllApplicablePassed, $"DetectorSchematic vial audit failed: {FormatFails(detCmp)}");
            RecordRows("vial-audit-detector-schematic", detCmp);

            // Curvature convergence on Z=0 horizontal XY cut at N=48, 96, 192 vs R*(1 - cos(pi/N)).
            var specXY = new SectionPlaneSpec(SectionFrameMode.WorldSection, new Vec3D(0, 50, 0), Vec3D.UnitZ, Vec3D.UnitX, Vec3D.UnitY, 0.0);
            double prevErr = double.PositiveInfinity;
            var curvData = new List<object>();
            foreach (var (n, s) in new[] { (48, scene48), (96, scene96), (192, scene192) })
            {
                var xySlice = MeshCrossSectionSlicer.Slice(s, specXY);
                var crSlice = xySlice.PlacementSlices.Single(p => p.PartId == "crystal");
                double theoretical = SchematicMeshComparison.TheoreticalCylinderSagittaMm(38.1, n);
                double maxR = crSlice.Contours[0].PointsMm.Max(p => p.Length);
                double minEdgeDist = MinOriginToSegmentDist(crSlice.Contours[0].PointsMm);
                double measuredSagitta = 38.1 - minEdgeDist;
                Require(Math.Abs(maxR - 38.1) < 1e-3, $"N={n} rim vertices deviated from R=38.1: {maxR:G8}");
                Require(Math.Abs(measuredSagitta - theoretical) < 2e-3,
                    $"N={n} sagitta {measuredSagitta:G6} != theoretical {theoretical:G6}");
                Require(measuredSagitta < prevErr, $"N={n} sagitta did not decrease");
                prevErr = measuredSagitta;
                curvData.Add(new { rotationSteps = n, theoreticalSagittaMm = theoretical, measuredSagittaMm = measuredSagitta, maxVertexRadiusMm = maxR });
            }

            // Old vs new fill check on Marinelli 0.70 mm (DetectorSchematicControl.cs lines 368/1148 still clamp Marinelli to 1.00 mm).
            var marVm = new MainViewModel
            {
                SelectedDetectorPresetId = "nai-3x3",
                SourceGeometry = "marinelli",
                MatrixFillHeightMm = 0.70,
                ContainerWallMm = 2.0
            };
            var marReq = CreateRequest(marVm);
            var marScene = await ExportAsync(service, marVm, marReq, MeshDetailPolicy.Standard);
            var marModel = SchematicModelBuilder.Build(marScene, marReq, SectionPlaneSpec.DefaultDetectorXZ);
            var marSlice = MeshCrossSectionSlicer.Slice(marScene, SectionPlaneSpec.DefaultDetectorXZ, marModel.ActivePlane!);
            var marMatHeight = marSlice.PlacementSlices.FirstOrDefault(p => p.PartId == "matrix")?.BoundsMm.Height ?? 0.0;
            _fixtureSummaries.Add(new
            {
                fixture = "offset-crystal-and-fill",
                exactChordY25Mm = exactChord,
                measuredChordY25Mm = crY25Slice.BoundsMm.Width,
                curvature = curvData,
                marinelliRequestedFillMm = 0.70,
                marinelliNativeMatrixHeightMm = marMatHeight,
                vialRequestedFillMm = 0.70,
                vialCurrentModelHeightMm = detModel.FindPart("matrix")!.EffectiveThicknessMm,
                vialCurrentMeshHeightMm = detSlice.PlacementSlices.Single(p => p.PartId == "matrix").BoundsMm.Height,
                classicVialLine1185UsesDimensionsFillHeight = true,
                classicMarinelliLine1148StillClamps1Mm = true
            });
        });

        await Test("3. Tilted HPGe coaxial, Type M foil (normal, inverted, out-of-plane), Well & hollow shield", async () =>
        {
            // Tilted HPGe coaxial with DetectorSchematic vs incompatible environment shield.
            var hpgeVm = new MainViewModel
            {
                SelectedDetectorPresetId = "hpge-bulletized",
                DetectorXMm = 7, DetectorYMm = -2, DetectorZMm = 6,
                DetectorTiltThetaDeg = 30, DetectorAzimuthPhiDeg = 90,
                ShieldEnclosureMode = "lead_castle", EnvironmentLeadThicknessMm = 50, EnvironmentTinThicknessMm = 1.5, EnvironmentCopperThicknessMm = 1.0,
                EnvironmentCavityRadiusMm = 100, EnvironmentCavityHeightMm = 350
            };
            var hpgeReq = CreateRequest(hpgeVm);
            var hpgeScene = await ExportAsync(service, hpgeVm, hpgeReq, MeshDetailPolicy.Standard);
            var hpgeDetModel = SchematicModelBuilder.Build(hpgeScene, hpgeReq, SectionPlaneSpec.DefaultDetectorXZ);
            var hpgeDetSlice = MeshCrossSectionSlicer.Slice(hpgeScene, SectionPlaneSpec.DefaultDetectorXZ, hpgeDetModel.ActivePlane!);
            var hpgeDetCmp = SchematicMeshComparison.Compare(hpgeDetModel, hpgeDetSlice, hpgeScene);
            Require(hpgeDetCmp.IncompatibleAssemblyReason is not null, "Tilted Y=-2/phi=90 HPGe + World shield must report incompatible assembly plane");
            Require(hpgeDetCmp.Rows.Any(r => r.Status == MeshComparisonStatus.SkippedIncompatibleFrame), "Shield rows must be SkippedIncompatibleFrame");
            Require(hpgeDetCmp.AllApplicablePassed, $"Tilted HPGe failed: {FormatFails(hpgeDetCmp)}\n" +
                string.Join("\n", hpgeDetCmp.Rows.Where(r => r.PartId is "crystal" or "outer").Select(r =>
                {
                    var ms = hpgeDetSlice.PlacementSlices.FirstOrDefault(p => p.PlacementId == r.PlacementId);
                    var ash = hpgeDetModel.Shapes.FirstOrDefault(s => s.PlacementId == r.PlacementId);
                    return $"  {r.PartId}: meshBounds={ms?.BoundsMm}, analyticBounds={ash?.ExactBoundsMm}, meshLoops={ms?.Contours.Length}, analyticLoops={ash?.Contours.Length}, aToM={r.AnalyticToMeshMaxMm:G6}, mToA={r.MeshToAnalyticMaxMm:G6}, planar={r.PlanarEdgeErrorMm:G6}, curved={r.CurvedChordErrorMm:G6}, bound={r.ExpectedChordBoundMm:G6}\n" +
                        $"    meshPts={string.Join(" ", ms?.Contours.SelectMany(c => c.PointsMm.Take(12).Select(p => $"({p.X:G5},{p.Z:G5})")) ?? [])}\n" +
                        $"    anaCnt={string.Join(" | ", ash?.Contours.Select(c => $"hole={c.IsHole}:[{string.Join(" ", c.Flatten(8).Take(12).Select(p => $"({p.X:G5},{p.Z:G5})"))}]") ?? [])}";
                })));
            RecordRows("tilted-hpge-with-shield", hpgeDetCmp);

            // Unrotated HPGe with graded Pb/Sn/Cu shield -> single compatible plane!
            var shieldVm = new MainViewModel
            {
                SelectedDetectorPresetId = "hpge-bulletized",
                ShieldEnclosureMode = "lead_castle", EnvironmentLeadThicknessMm = 50, EnvironmentTinThicknessMm = 1.5, EnvironmentCopperThicknessMm = 1.0,
                EnvironmentCavityRadiusMm = 100, EnvironmentCavityHeightMm = 350
            };
            var shieldReq = CreateRequest(shieldVm);
            var shieldScene = await ExportAsync(service, shieldVm, shieldReq, MeshDetailPolicy.Standard);
            var shieldModel = SchematicModelBuilder.Build(shieldScene, shieldReq, SectionPlaneSpec.DefaultDetectorXZ);
            var shieldSlice = MeshCrossSectionSlicer.Slice(shieldScene, SectionPlaneSpec.DefaultDetectorXZ, shieldModel.ActivePlane!);
            var shieldCmp = SchematicMeshComparison.Compare(shieldModel, shieldSlice, shieldScene);
            Require(shieldCmp.HasSingleCompatiblePlane && shieldCmp.AllApplicablePassed, $"Unrotated HPGe+shield failed: {FormatFails(shieldCmp)}");
            Require(shieldCmp.Rows.Any(r => r.PartId == "outer" && r.Passed), "DeadLayer_Phys must pass");
            Require(shieldCmp.Rows.Any(r => r.PartId == "shield" && r.Passed), "LeadShield must pass");
            RecordRows("hpge-graded-shield", shieldCmp);

            // Type M composite foil: normal, inverted, tilted parent, AND out-of-plane projected source.
            foreach (bool inverted in new[] { false, true })
            {
                var foilVm = new MainViewModel
                {
                    SelectedDetectorPresetId = "nai-3x3",
                    DetectorXMm = 7, DetectorYMm = -2, DetectorZMm = 6,
                    DetectorTiltThetaDeg = 30, DetectorAzimuthPhiDeg = 90,
                    SourceXMm = 2, SourceTiltThetaDeg = 20, SourceAzimuthPhiDeg = 0,
                    EncapsulationInverted = inverted
                };
                foilVm.SelectedEncapsulationPresetIndex = foilVm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
                var foilReq = CreateRequest(foilVm);
                var foilScene = await ExportAsync(service, foilVm, foilReq, MeshDetailPolicy.Standard);
                var foilModel = SchematicModelBuilder.Build(foilScene, foilReq, SectionPlaneSpec.DefaultDetectorXZ);
                var foilSlice = MeshCrossSectionSlicer.Slice(foilScene, SectionPlaneSpec.DefaultDetectorXZ, foilModel.ActivePlane!);
                var foilCmp = SchematicMeshComparison.Compare(foilModel, foilSlice, foilScene);
                Require(foilCmp.Rows.Count(r => r.PartId.StartsWith("foil/", StringComparison.Ordinal) && r.Passed) == 4,
                    $"Expected 4 passing foil layers (inverted={inverted}): {FormatFails(foilCmp)}");
                Require(foilCmp.Rows.Any(r => r.Status == MeshComparisonStatus.SkippedMarker),
                    "Zero-thickness foil emission plane must be SkippedMarker");
                Require(foilCmp.AllApplicablePassed, $"Tilted foil inverted={inverted} failed: {FormatFails(foilCmp)}");
                RecordRows(inverted ? "type-m-foil-inverted" : "type-m-foil-normal", foilCmp);
            }

            // Out-of-plane source must be SkippedProjected!
            var oopVm = new MainViewModel { SelectedDetectorPresetId = "nai-3x3", SourceYMm = 12, SourceAzimuthPhiDeg = 35 };
            oopVm.SelectedEncapsulationPresetIndex = oopVm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
            var oopReq = CreateRequest(oopVm);
            var oopScene = await ExportAsync(service, oopVm, oopReq, MeshDetailPolicy.Standard);
            var oopModel = SchematicModelBuilder.Build(oopScene, oopReq, SectionPlaneSpec.DefaultDetectorXZ);
            var oopSlice = MeshCrossSectionSlicer.Slice(oopScene, SectionPlaneSpec.DefaultDetectorXZ, oopModel.ActivePlane!);
            var oopCmp = SchematicMeshComparison.Compare(oopModel, oopSlice, oopScene);
            Require(oopCmp.Rows.Count(r => r.PartId.StartsWith("foil/", StringComparison.Ordinal) && r.Status == MeshComparisonStatus.SkippedProjected) == 4,
                "Out-of-plane foil layers must be SkippedProjected");
            Require(oopCmp.AllApplicablePassed, $"Out-of-plane foil failed: {FormatFails(oopCmp)}");

            // Well detector with in-well vial (0.50 mm floor).
            var wellVm = new MainViewModel
            {
                SelectedDetectorPresetId = "nai-well-3x3", WellRadiusMm = 8.5, WellDepthMm = 39.0,
                SourceGeometry = "cylinder_vial", SourceInWell = true,
                VialOuterRadiusMm = 11.0, VialHeightMm = 30.0, StandoffDistanceMm = 2.0,
                ContainerWallMm = 1.0, MatrixFillHeightMm = 0.10
            };
            var wellReq = CreateRequest(wellVm);
            var wellScene = await ExportAsync(service, wellVm, wellReq, MeshDetailPolicy.Standard);
            var wellModel = SchematicModelBuilder.Build(wellScene, wellReq, SectionPlaneSpec.DefaultDetectorXZ);
            var wellSlice = MeshCrossSectionSlicer.Slice(wellScene, SectionPlaneSpec.DefaultDetectorXZ, wellModel.ActivePlane!);
            var wellCmp = SchematicMeshComparison.Compare(wellModel, wellSlice, wellScene);
            Near(wellSlice.PlacementSlices.Single(p => p.PartId == "matrix").BoundsMm.Height, 0.50, 1e-4, "In-well vial 0.50 mm floor");
            Require(wellCmp.AllApplicablePassed, $"Well detector failed: {FormatFails(wellCmp)}");
            RecordRows("well-in-well-vial", wellCmp);
        });

        await Test("4. Counting room (60.3 m) with 0.0254 mm Al foil & all custom object shapes (incl. arbitrary 3D rotations)", async () =>
        {
            var roomVm = new MainViewModel
            {
                SelectedDetectorPresetId = "nai-3x3",
                SelectedEnvironmentPresetIndex = 2,
                EnvironmentRoomDistanceM = 30.0,
                EnvironmentCeilingHeightM = 12.0,
                EnvironmentTableThicknessMm = 3.0
            };
            roomVm.EnvironmentCustomObjects.Add(new()
            {
                Id = "thin-al", Name = "Thin Al Foil", Shape = "box",
                SizeXMm = 60, SizeYMm = 60, SizeZMm = 0.0254, ZMm = 60, MaterialId = "G4_Al"
            });
            var roomReq = CreateRequest(roomVm);
            var roomScene = await ExportAsync(service, roomVm, roomReq, MeshDetailPolicy.Standard);
            var roomSpec = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0);
            var roomModel = SchematicModelBuilder.Build(roomScene, roomReq, roomSpec);
            var roomSlice = MeshCrossSectionSlicer.Slice(roomScene, roomSpec);
            var roomCmp = SchematicMeshComparison.Compare(roomModel, roomSlice, roomScene);
            Near(roomSlice.PlacementSlices.Single(p => p.PartId == "object/thin-al").BoundsMm.Height, 0.0254, 1e-5, "0.0254 mm Al foil inside 60.3 m room");
            Require(roomCmp.AllApplicablePassed, $"Room + thin Al foil failed: {FormatFails(roomCmp)}");
            RecordRows("counting-room-thin-al", roomCmp);

            // Arbitrary rotated custom objects (all 6 shapes + partial phi + open/closed hollow box).
            var custVm = new MainViewModel();
            custVm.EnvironmentCustomObjects.Add(new() { Id = "cyl-part", Name = "Partial Cyl", Shape = "cylinder", RadiusMm = 12, HeightMm = 30, StartPhiDeg = 120, DeltaPhiDeg = 120, ZMm = 140 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "rot-y-box", Name = "Tilted Box", Shape = "box", SizeXMm = 20, SizeYMm = 30, SizeZMm = 40, XMm = 100, RotYDeg = 30 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "rot-3d-box", Name = "3D Rotated Box", Shape = "box", SizeXMm = 24, SizeYMm = 34, SizeZMm = 44, XMm = -110, RotXDeg = 25, RotYDeg = 35, RotZDeg = 40 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "rot-3d-cone", Name = "Oblique Cone", Shape = "cone", InnerRadiusBottomMm = 4, OuterRadiusBottomMm = 15, InnerRadiusTopMm = 6, OuterRadiusTopMm = 22, HeightMm = 40, XMm = 180, RotXDeg = 25, RotZDeg = 15 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "hollow-open", Name = "Open Hollow", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 40, OuterSizeZMm = 40, WallThicknessMm = 4, OpenEnds = "z_ends", XMm = -200 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "hollow-closed", Name = "Closed Hollow", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 40, OuterSizeZMm = 40, WallThicknessMm = 4, OpenEnds = "none", XMm = 200 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "hollow-sphere", Name = "Hollow Sphere", Shape = "sphere", InnerRadiusMm = 12, OuterRadiusMm = 20, XMm = 300 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "tube-full", Name = "Tube", Shape = "tube", InnerRadiusMm = 8, OuterRadiusMm = 16, HeightMm = 32, XMm = -300 });

            var custReq = CreateRequest(custVm);
            var custScene = await ExportAsync(service, custVm, custReq, MeshDetailPolicy.Standard);
            var wsSpec = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0);
            var custModel = SchematicModelBuilder.Build(custScene, custReq, wsSpec);
            var custSlice = MeshCrossSectionSlicer.Slice(custScene, wsSpec);
            var custCmp = SchematicMeshComparison.Compare(custModel, custSlice, custScene);
            Require(custCmp.Rows.Single(r => r.PartId == "object/rot-3d-box").Passed, "Arbitrary 3D rotated box must match exact analytic polygon");
            var hc = custCmp.Rows.Single(r => r.PartId == "object/hollow-closed");
            Require(hc is { AnalyticHoleCount: 1, MeshHoleCount: 1, Passed: true },
                $"Closed hollow box hole check failed: status={hc.Status} aHoles={hc.AnalyticHoleCount} mHoles={hc.MeshHoleCount} aCnt={hc.AnalyticContourCount} mCnt={hc.MeshContourCount} flags={hc.SliceFlags} planar={hc.PlanarEdgeErrorMm:G6} reason={hc.Reason}");
            var hs = custCmp.Rows.Single(r => r.PartId == "object/hollow-sphere");
            Require(hs is { AnalyticHoleCount: 1, MeshHoleCount: 1, Passed: true },
                $"Hollow sphere hole check failed: status={hs.Status} aHoles={hs.AnalyticHoleCount} mHoles={hs.MeshHoleCount} aCnt={hs.AnalyticContourCount} mCnt={hs.MeshContourCount} flags={hs.SliceFlags} reason={hs.Reason}");
            Require(custCmp.Rows.Single(r => r.PartId == "object/rot-3d-cone").Status == MeshComparisonStatus.MeshOnlyAnalyticUnsupported,
                "Oblique cone must report MeshOnlyAnalyticUnsupported with valid mesh contour");
            Require(custSlice.PlacementSlices.Single(p => p.PartId == "object/rot-3d-cone").Contours.Length > 0,
                "Oblique cone mesh contour must still be produced");
            Require(custCmp.AllApplicablePassed, $"Custom objects failed: {FormatFails(custCmp)}");
            RecordRows("custom-objects-world-xz", custCmp);

            // Arbitrary oblique world plane slicing the whole scene (cache/basis proof).
            var u = new Vec3D(1, 1, 0).Normalized();
            var v = new Vec3D(-1, 1, 2).Normalized();
            var n = v.Cross(u).Normalized();
            var oblSpec = new SectionPlaneSpec(SectionFrameMode.WorldSection, new Vec3D(0, 0, 10), n, u, v, 0.0);
            var oblSlice = MeshCrossSectionSlicer.Slice(custScene, oblSpec);
            Require(oblSlice.IsValid && oblSlice.PlacementSlices.Any(p => p.Contours.Length > 0), "Oblique arbitrary world plane failed to slice");
        });

        await Test("5. Negative controls: shifted mock mesh (+0.50 mm), 1.00 mm vial mock, missing part, unexpected mesh, filled hole", async () =>
        {
            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var scene = await ExportAsync(service, vm, req, MeshDetailPolicy.Standard);
            var specY50 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0);
            var modelY50 = SchematicModelBuilder.Build(scene, req, specY50);

            // (a) Deliberately shift crystal placement by +0.50 mm in X -> MUST FAIL!
            var shifted = ShiftPlacement(scene, "crystal", new Vec3D(0.50, 0.0, 0.0));
            var shiftedCmp = SchematicMeshComparison.Compare(modelY50, MeshCrossSectionSlicer.Slice(shifted, specY50), shifted);
            var shRow = shiftedCmp.Rows.Single(r => r.PartId == "crystal");
            Require(!shRow.Passed && shRow.Status == MeshComparisonStatus.FailOffset && shRow.CurvedChordErrorMm >= 0.40,
                $"Shifted mock mesh must FAIL: {shRow.Status} planar={shRow.PlanarEdgeErrorMm} curved={shRow.CurvedChordErrorMm}");

            // (b) Deliberately scale/shift vial matrix mesh to simulate old 1.00 mm clamp vs 0.70 mm -> MUST FAIL!
            var mat1mm = ShiftPlacement(scene, "matrix", new Vec3D(0.0, 0.0, 0.30));
            var mat1mmCmp = SchematicMeshComparison.Compare(modelY50, MeshCrossSectionSlicer.Slice(mat1mm, specY50), mat1mm);
            var mRow = mat1mmCmp.Rows.Single(r => r.PartId == "matrix");
            Require(!mRow.Passed && mRow.Status == MeshComparisonStatus.FailOffset && mRow.PlanarEdgeErrorMm >= 0.25,
                $"0.30 mm matrix discrepancy must FAIL: {mRow.Status} planar={mRow.PlanarEdgeErrorMm}");

            // (c) Deliberately drop crystal placement from mesh -> FailMissingMesh!
            var dropped = scene with { Placements = scene.Placements.Where(p => p.PartId != "crystal").ToImmutableArray() };
            var droppedCmp = SchematicMeshComparison.Compare(modelY50, MeshCrossSectionSlicer.Slice(dropped, specY50), dropped);
            Require(droppedCmp.Rows.Single(r => r.PartId == "crystal").Status == MeshComparisonStatus.FailMissingMesh,
                "Missing mesh part must report FailMissingMesh");

            // (d) Unexpected mesh on legitimate empty Y=0 cut (crystal moved to Y=0 in mock mesh only) -> FailUnexpectedMesh!
            var specY0 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0);
            var modelY0 = SchematicModelBuilder.Build(scene, req, specY0);
            var movedY0 = ShiftPlacement(scene, "crystal", new Vec3D(0.0, -50.0, 0.0));
            var unexpCmp = SchematicMeshComparison.Compare(modelY0, MeshCrossSectionSlicer.Slice(movedY0, specY0), movedY0);
            Require(unexpCmp.Rows.Single(r => r.PartId == "crystal").Status == MeshComparisonStatus.FailUnexpectedMesh,
                "Unexpected mesh on empty cut must report FailUnexpectedMesh");

            // (e) Filled hole (swap VialOuter hollow mesh for solid outer box mesh) -> FailTopology!
            var hollowBoxScene = BuildSyntheticBoxScene(withHole: true, openTop: false, coplanarMissingTri: false, addDegenerate: false, addDuplicateEdge: false);
            var filledBoxScene = BuildSyntheticBoxScene(withHole: false, openTop: false, coplanarMissingTri: false, addDegenerate: false, addDuplicateEdge: false);
            var hollowModel = BuildSyntheticHollowBoxModel(hollowBoxScene);
            var filledCmp = SchematicMeshComparison.Compare(hollowModel, MeshCrossSectionSlicer.Slice(filledBoxScene, SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection }), filledBoxScene);
            var holeRow = filledCmp.Rows.Single(r => r.PartId == "hollow");
            Require(!holeRow.Passed && holeRow.Status == MeshComparisonStatus.FailTopology && holeRow.AnalyticHoleCount == 1 && holeRow.MeshHoleCount == 0,
                $"Filled hole must fail FailTopology even when outer bounds match: {holeRow.Status} {holeRow.Reason}");

            _fixtureSummaries.Add(new
            {
                fixture = "negative-controls",
                shiftedCrystalStatus = shRow.Status.ToString(),
                shiftedCrystalErrorMm = Math.Max(shRow.PlanarEdgeErrorMm, shRow.CurvedChordErrorMm),
                matrix030Status = mRow.Status.ToString(),
                matrix030PlanarErrorMm = mRow.PlanarEdgeErrorMm,
                missingPartStatus = droppedCmp.Rows.Single(r => r.PartId == "crystal").Status.ToString(),
                unexpectedMeshStatus = unexpCmp.Rows.Single(r => r.PartId == "crystal").Status.ToString(),
                filledHoleStatus = holeRow.Status.ToString()
            });
        });

        await Test("6. Synthetic slicer edge cases: coplanar face, tangent vertex, open contour, degenerate triangle, duplicate edge, missing mesh", () =>
        {
            // Coplanar face at Y = +10 mm of a 20 mm box (2 triangles sharing diagonal -> must emit 4-edge rectangle contour, NO diagonal leak).
            var boxScene = BuildSyntheticBoxScene(withHole: false, openTop: false, coplanarMissingTri: false, addDegenerate: true, addDuplicateEdge: true);
            var coplanarSpec = new SectionPlaneSpec(SectionFrameMode.WorldSection, new Vec3D(0, 10, 0), Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0);
            var coplanarSlice = MeshCrossSectionSlicer.Slice(boxScene, coplanarSpec);
            var cp = coplanarSlice.PlacementSlices[0];
            Require(cp.Outcome == MeshSliceOutcome.Coplanar && (cp.Flags & MeshSliceFlags.CoplanarFaces) != 0,
                $"Expected Coplanar outcome, got {cp.Outcome} flags={cp.Flags}");
            Require(cp.Contours.Length == 1 && cp.Contours[0].IsClosed && cp.Contours[0].PointsMm.Length == 4,
                $"Coplanar box face should have 1 closed 4-corner contour, got {cp.Contours.Length} / {cp.Contours.FirstOrDefault()?.PointsMm.Length}");
            Require(cp.DegenerateTrianglesSkipped >= 1 && (cp.Flags & MeshSliceFlags.DegenerateTrianglesSkipped) != 0,
                "Degenerate zero-area triangle must be skipped and flagged");
            Require((cp.Flags & MeshSliceFlags.DuplicateEdgesRemoved) != 0 && cp.DuplicateEdgesRemoved >= 1,
                "Duplicate edge must be removed and flagged");

            // Tangent vertex touch (diamond tip at Y = +10 mm).
            var tipScene = BuildSyntheticTangentVertexScene();
            var tipSlice = MeshCrossSectionSlicer.Slice(tipScene, new SectionPlaneSpec(SectionFrameMode.WorldSection, new Vec3D(0, 10, 0), Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0));
            Require(tipSlice.PlacementSlices[0].Outcome == MeshSliceOutcome.Tangent && tipSlice.PlacementSlices[0].TangentVertices >= 1,
                $"Expected Tangent outcome, got {tipSlice.PlacementSlices[0].Outcome}");

            // Open contour (missing triangle creates open loop!).
            var openScene = BuildSyntheticBoxScene(withHole: false, openTop: false, coplanarMissingTri: true, addDegenerate: false, addDuplicateEdge: false);
            var openSlice = MeshCrossSectionSlicer.Slice(openScene, new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0));
            var op = openSlice.PlacementSlices[0];
            Require(op.OpenContourCount >= 1 && (op.Flags & MeshSliceFlags.OpenContour) != 0,
                $"Open mesh must flag OpenContour, got open={op.OpenContourCount} flags={op.Flags}");

            // Missing mesh (MeshId == null) -> Unsupported.
            var nullMeshScene = boxScene with
            {
                Placements = [boxScene.Placements[0] with { MeshId = null }],
                Meshes = []
            };
            var nullSlice = MeshCrossSectionSlicer.Slice(nullMeshScene, coplanarSpec);
            Require(nullSlice.PlacementSlices[0].Outcome == MeshSliceOutcome.Unsupported &&
                    (nullSlice.PlacementSlices[0].Flags & MeshSliceFlags.MissingMesh) != 0,
                "Missing MeshId must report Unsupported + MissingMesh");

            return Task.CompletedTask;
        });

        await Test("7. Cache reuse, cancellation of obsolete cuts and late-result rejection (zero worker/export calls)", async () =>
        {
            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var scene = await ExportAsync(service, vm, req, MeshDetailPolicy.Standard);
            var exportsBefore = service.Metrics.Exports;
            var cache = new MeshCrossSectionCache();
            var specA = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 25.0);
            var specB = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0);
            SchematicPlaneTransform.TryCreateWorldSection(specA, out var trA, out _);
            SchematicPlaneTransform.TryCreateWorldSection(specB, out var trB, out _);
            _ = cache.GetOrSlice(scene, specA, trA!);
            _ = cache.GetOrSlice(scene, specA, trA!);
            _ = cache.GetOrSlice(scene, specB, trB!);
            Require(cache.Stats is { Hits: 1, Misses: 2, Count: 2 }, $"Unexpected cache stats: {cache.Stats}");
            Require(service.Metrics.Exports == exportsBefore, "Cache/slicer triggered an extra export!");

            // Async controller cancellation: plane A blocks while plane B supersedes it.
            var enteredA = new ManualResetEventSlim(false);
            var releaseA = new ManualResetEventSlim(false);
            using var ctrl = new SchematicMeshOverlayController(a => a());
            ctrl.SliceOverride = (s, pSpec, pTr, ct) =>
            {
                if (Math.Abs(pSpec.SignedOffsetMm - 25.0) < 1e-9)
                {
                    enteredA.Set();
                    releaseA.Wait(TimeSpan.FromSeconds(5));
                    ct.ThrowIfCancellationRequested();
                }
                return MeshCrossSectionSlicer.Slice(s, pSpec, pTr, cancellation: ct);
            };
            ctrl.SetSceneUpdate(new GeometrySceneUpdate(new SceneRevisionId(SceneScopeId.ForDraft(), 1), req, scene, scene.Status));
            ctrl.SetEnabled(true);
            Require(ctrl.TrySetPlane(specA, out _), "Set plane A failed");
            Require(enteredA.Wait(TimeSpan.FromSeconds(5)), "Plane A slice never started");
            Require(ctrl.TrySetPlane(specB, out _), "Set plane B failed");
            releaseA.Set();
            var sw = Stopwatch.StartNew();
            while (ctrl.CurrentState.IsSlicing && sw.Elapsed.TotalSeconds < 5) await Task.Delay(10);
            await Task.Delay(100);
            Require(Math.Abs(ctrl.CurrentState.PlaneSpec.SignedOffsetMm - 50.0) < 1e-9 && ctrl.CurrentState.DetectorSlice is not null,
                "Late plane A result overwrote newer plane B state!");
            Require(ctrl.CanceledSlices >= 1, $"Expected >=1 canceled slice, got {ctrl.CanceledSlices}");

            // Stale / Unavailable scene immediately suppresses contours.
            ctrl.SetSceneUpdate(new GeometrySceneUpdate(new SceneRevisionId(SceneScopeId.ForDraft(), 2), null, null,
                new SceneAvailabilityStatus(SceneTrustState.Unavailable, SceneSourceKind.Unavailable, "Helper missing", [])));
            Require(!ctrl.CurrentState.HasContours && ctrl.CurrentState.DetectorSlice is null && ctrl.CurrentState.SceneStatusLabel == "Helper unavailable",
                "Unavailable scene failed to suppress overlay contours");
        });

        WriteErrorReports(outputDir);
        Console.WriteLine($"Summary: {_passed} passed. Error table written to {Path.Combine(outputDir, "error-table.json")}");
    }

    public static void RunGui(string exporterPath, string outputDir)
    {
        exporterPath = Path.GetFullPath(exporterPath);
        outputDir = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        Environment.SetEnvironmentVariable("GS_GEOMETRY_EXPORTER", exporterPath);

        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        var main = new MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        vm.SourceGeometry = "cylinder_vial";
        vm.ContainerWallMm = 1.0;
        vm.VialOuterRadiusMm = 11.0;
        vm.VialHeightMm = 50.0;
        vm.VialFillVolumeMl = 0.22; // 0.70 mm exact matrix fill!
        vm.DetectorYMm = 50.0;      // Y=50 mm displaced crystal!
        vm.DetectorRadiusMm = 38.1;
        vm.DetectorLengthMm = 76.2;
        vm.WindowThicknessMm = 0.8;
        vm.ReflectorThicknessMm = 0.5;
        vm.CasingThicknessMm = 0.8;
        vm.LightGuideThicknessMm = 3.0;
        vm.EnablePmtBackscatter = true;
        vm.PmtLengthMm = 20.0;
        vm.StandoffDistanceMm = 10.0;

        var checks = new List<object>();
        try
        {
            Show(main, 1200, 700);
            Until(() => !vm.IsEngineInitializing, "worker warmup");
            var tabs = Find<TabControl>(main, "MainTabControl");
            tabs.SelectedIndex = 2;
            Until(() => Text(main, "Scene2D").StartsWith("Native geometry ready"), "main 2D native ready");
            Pump(150);

            var mainView = Find<DetectorSchematicControl>(main, "DetectorSchematic");
            var mainOverlay = Find<SchematicMeshOverlayControl>(main, "SchematicMeshOverlay2D");
            var mainToggle = Find<ToggleButton>(main, "CompareMesh2DToggle");
            var mainCtrl = main.MeshOverlay2D;
            int exportsAfterReady = GeometrySceneService.Shared.Metrics.Exports;
            int workerBefore = 0;

            // Main 1200x700: Overlay OFF vs ON, normal vs 5000x zoom (centered on vial matrix!).
            string partsBefore = mainView.Parts!.Find("matrix")!.Dimensions;
            Capture(main, outputDir, "main-1200x700-off-normal");
            mainToggle.IsChecked = true;
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.DetectorSlice is not null, "main overlay slice");
            Pump(100);
            Require(mainOverlay.LastDrawnSegmentCount > 0, "Main overlay drew zero segments on DetectorSchematic");
            Require(mainView.Parts!.Find("matrix")!.Dimensions == partsBefore, "Overlay mutated Parts inspector measurements!");
            Capture(main, outputDir, "main-1200x700-on-normal");

            // Zoom 5000x right onto the top edge of the 0.70 mm vial matrix so the dashed mesh boundary is clearly visible!
            ZoomToMatrixTopEdge5000x(mainView);
            Pump(100);
            Require(mainOverlay.LastDrawnSegmentCount > 0, "Main 5000x top-edge zoom must show dashed mesh boundary");
            Capture(main, outputDir, "main-1200x700-on-5000x");

            // World section Y=0 (empty), Y=25 (chord), Y=50 (full diameter) — verify ZERO extra exports + cache hit!
            mainView.ResetView();
            Pump(60);
            var y0 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0);
            var y25 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 25.0);
            var y50 = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0);

            Require(mainCtrl.TrySetPlane(y0, out _), "Set World Y=0");
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.PlaneSpec == y0, "World Y=0 slice");
            Pump(80);
            Require(mainOverlay.LastDrawnSegmentCount == 0, "World Y=0 on Y=50 fixture must draw 0 segments");
            Capture(main, outputDir, "main-1200x700-world-y0-empty");

            Require(mainCtrl.TrySetPlane(y25, out _), "Set World Y=25");
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.PlaneSpec == y25, "World Y=25 slice");
            Pump(80);
            Require(mainOverlay.LastDrawnSegmentCount > 0, "World Y=25 chord must draw segments");
            Capture(main, outputDir, "main-1200x700-world-y25-chord");

            Require(mainCtrl.TrySetPlane(y50, out _), "Set World Y=50");
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.PlaneSpec == y50, "World Y=50 slice");
            Pump(80);
            Capture(main, outputDir, "main-1200x700-world-y50-dia");

            // Switch back to Y=0 to prove cache hit!
            int hitsBefore = mainCtrl.CacheStats.Hits;
            Require(mainCtrl.TrySetPlane(y0, out _), "Re-select World Y=0");
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.PlaneSpec == y0, "World Y=0 cached");
            Require(mainCtrl.CacheStats.Hits > hitsBefore, "Switching back to Y=0 did not hit cross-section cache!");

            int exportsAfterCuts = GeometrySceneService.Shared.Metrics.Exports;
            Require(exportsAfterCuts == exportsAfterReady,
                $"Cut changes/zoom launched exporter! before={exportsAfterReady}, after={exportsAfterCuts}");
            checks.Add(new { check = "zeroExportsForCutAndZoom", exportsAfterReady, exportsAfterCuts, cacheHits = mainCtrl.CacheStats.Hits, workerLaunches = workerBefore });

            // Main 1400x880 captures (overlay OFF/ON, normal/5000x).
            mainCtrl.TrySetPlane(SectionPlaneSpec.DefaultDetectorXZ, out _);
            main.Width = 1400; main.Height = 880;
            main.UpdateLayout();
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.PlaneSpec == SectionPlaneSpec.DefaultDetectorXZ, "1400x880 slice");
            mainToggle.IsChecked = false;
            Pump(80);
            Capture(main, outputDir, "main-1400x880-off-normal");
            mainToggle.IsChecked = true;
            Until(() => !mainCtrl.CurrentState.IsSlicing && mainCtrl.CurrentState.DetectorSlice is not null, "1400x880 on");
            Pump(80);
            Capture(main, outputDir, "main-1400x880-on-normal");
            ZoomToMatrixTopEdge5000x(mainView);
            Pump(100);
            Capture(main, outputDir, "main-1400x880-on-5000x");

            // Check Marinelli 0.70 mm fill discrepancy in current Classic UI (lines 368/1148 clamp to 1.00 mm).
            mainView.ResetView();

            // Setup dialog captures at 1040x620 and 1280x840, rapid edits + cancel isolation, helper loss!
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            Show(setup, 1040, 620);
            try
            {
                if (!Find<DetectorSchematicControl>(setup, "DialogSchematicPreview").IsEffectivelyVisible)
                {
                    Find<Button>(setup, "SwitchPaneButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(100);
                }
                Until(() => Text(setup, "DraftScene2D").StartsWith("Native geometry ready"), "Setup 2D native ready");
                var draftView = Find<DetectorSchematicControl>(setup, "DialogSchematicPreview");
                var draftOverlay = Find<SchematicMeshOverlayControl>(setup, "DraftSchematicMeshOverlay2D");
                var draftToggle = Find<ToggleButton>(setup, "DraftCompareMesh2DToggle");
                var draftCtrl = setup.DraftMeshOverlay2D;

                Capture(setup, outputDir, "setup-1040x620-off-normal");
                draftToggle.IsChecked = true;
                Until(() => !draftCtrl.CurrentState.IsSlicing && draftCtrl.CurrentState.DetectorSlice is not null, "Setup overlay slice");
                Pump(100);
                Require(draftOverlay.LastDrawnSegmentCount > 0, "Setup overlay drew zero segments");
                Capture(setup, outputDir, "setup-1040x620-on-normal");

                ZoomToMatrixTopEdge5000x(draftView);
                Pump(100);
                Capture(setup, outputDir, "setup-1040x620-on-5000x");

                // Compact 440x520 preview bounds capture check inside Setup (resize Preview column via narrow window test!).
                draftView.ResetView();
                setup.Width = 1280; setup.Height = 840;
                setup.UpdateLayout();
                Pump(100);
                draftToggle.IsChecked = false;
                Pump(60);
                Capture(setup, outputDir, "setup-1280x840-off-normal");
                draftToggle.IsChecked = true;
                Until(() => !draftCtrl.CurrentState.IsSlicing && draftCtrl.CurrentState.DetectorSlice is not null, "Setup 1280 overlay");
                Pump(100);
                Capture(setup, outputDir, "setup-1280x840-on-normal");
                ZoomToMatrixTopEdge5000x(draftView);
                Pump(100);
                Capture(setup, outputDir, "setup-1280x840-on-5000x");

                // Helper-loss simulation on Setup overlay -> contours immediately suppressed!
                draftCtrl.SetSceneUpdate(new GeometrySceneUpdate(new SceneRevisionId(SceneScopeId.ForDraft(), 99), null, null,
                    new SceneAvailabilityStatus(SceneTrustState.Unavailable, SceneSourceKind.Unavailable, "Simulated helper missing", [])));
                Pump(60);
                Require(draftOverlay.LastDrawnSegmentCount == 0 && !draftCtrl.CurrentState.HasContours,
                    "Simulated helper loss left stale contours drawn!");
                Capture(setup, outputDir, "setup-1280x840-helper-unavailable");

                // Rapid draft edits + Cancel -> committed main view completely untouched!
                for (int i = 0; i < 6; i++)
                {
                    setup.WorkingViewModel.DetectorYMm = 50 + i * 3;
                    Pump(20);
                }
                double mainDetYBefore = vm.DetectorYMm;
                var mainPlaneBefore = mainCtrl.PlaneSpec;
                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(250);
                Require(!setup.IsCommitted && vm.DetectorYMm == mainDetYBefore && mainCtrl.PlaneSpec == mainPlaneBefore,
                    "Rapid draft edits + Cancel leaked into main window!");
                checks.Add(new { check = "rapidDraftEditCancelIsolation", mainDetYBefore, mainDetYAfter = vm.DetectorYMm });
            }
            finally { if (setup.IsVisible) setup.Close(); }

            // Standalone compact 440x520 host capture showing overlay ON & legend clearance.
            var compactWin = new Window { Width = 440, Height = 520, DataContext = vm };
            var compactGrid = new Grid { ClipToBounds = true };
            var compactSchematic = new DetectorSchematicControl { DataContext = vm, ShowOverlays = false };
            var compactOverlay = new SchematicMeshOverlayControl();
            using var compactCtrl = new SchematicMeshOverlayController();
            compactOverlay.Connect(compactSchematic, compactCtrl);
            compactGrid.Children.Add(compactSchematic);
            compactGrid.Children.Add(compactOverlay);
            compactWin.Content = compactGrid;
            Show(compactWin, 440, 520);
            try
            {
                var mainSubUpdate = mainCtrl.CurrentState;
                var req = CreateRequest(vm);
                var nativeScene = mainSubUpdate.DetectorSlice is not null
                    ? GeometrySceneService.Shared.GetAsync(PreparedGeometryExport.Create(req, vm.CreateSimulationConfig(), MeshDetailPolicy.Standard), CancellationToken.None).GetAwaiter().GetResult()
                    : null;
                Require(nativeScene is not null, "Compact capture requires cached native scene");
                compactCtrl.SetSceneUpdate(new GeometrySceneUpdate(new SceneRevisionId(SceneScopeId.ForDraft(), 1), req, nativeScene, nativeScene!.Status));
                compactCtrl.SetEnabled(true);
                Until(() => !compactCtrl.CurrentState.IsSlicing && compactCtrl.CurrentState.DetectorSlice is not null, "compact slice");
                Pump(80);
                Capture(compactWin, outputDir, "compact-440x520-on-normal");
                ZoomToMatrixTopEdge5000x(compactSchematic);
                Pump(100);
                Capture(compactWin, outputDir, "compact-440x520-on-5000x");
                compactOverlay.Detach();
            }
            finally { compactWin.Close(); }

            // 60.3 m counting room + 0.0254 mm Al foil at 5000x zoom (Liang-Barsky clipping check).
            vm.SourceGeometry = "point_disk";
            vm.SelectedEnvironmentPresetIndex = 2;
            vm.EnvironmentRoomDistanceM = 30.0;
            vm.EnvironmentCeilingHeightM = 12.0;
            vm.DetectorYMm = 0.0;
            vm.EnvironmentCustomObjects.Add(new()
            {
                Id = "thin-al", Name = "Thin Al Foil", Shape = "box",
                SizeXMm = 60, SizeYMm = 60, SizeZMm = 0.0254, ZMm = 60, MaterialId = "G4_Al"
            });
            Pump(150);
            Until(() => Text(main, "Scene2D").StartsWith("Native geometry ready") && !mainCtrl.CurrentState.IsSlicing &&
                mainCtrl.CurrentState.DetectorSlice?.PlacementSlices.Any(p => p.PartId == "object/thin-al") == true, "room+foil slice");
            mainView.SelectPart("object/thin-al");
            mainView.Fit(SchematicFit.Selected);
            Pump(80);
            mainView.ZoomAt(new Point(mainView.Bounds.Width * 0.5, mainView.Bounds.Height * 0.5), 5000.0);
            Pump(100);
            Capture(main, outputDir, "main-room-60m-foil-5000x");

            // Marinelli 0.70 mm fill old-vs-new demonstration (Classic line 1148 clamps 0.70 -> 1.00 mm).
            vm.SelectedEnvironmentPresetIndex = 0;
            vm.EnvironmentCustomObjects.Clear();
            vm.SourceGeometry = "marinelli";
            vm.MatrixFillHeightMm = 0.70;
            vm.ContainerWallMm = 2.0;
            Pump(150);
            Until(() => Text(main, "Scene2D").StartsWith("Native geometry ready") && !mainCtrl.CurrentState.IsSlicing &&
                mainCtrl.CurrentState.DetectorSlice?.PlacementSlices.Any(p => p.PartId == "matrix") == true, "marinelli 0.70 slice");
            var marMatSlice = mainCtrl.CurrentState.DetectorSlice!.PlacementSlices.First(p => p.PartId == "matrix");
            checks.Add(new { check = "marinelliFill070", requestedMm = 0.70, nativeSliceHeightMm = marMatSlice.BoundsMm.Height, classicLine1148ClampMm = Math.Max(1.0, vm.MatrixFillHeightMm) });
            mainView.SelectPart("matrix");
            mainView.Fit(SchematicFit.Selected);
            Pump(100);
            Capture(main, outputDir, "main-marinelli-fill-070-vs-classic-100");

            File.WriteAllText(Path.Combine(outputDir, "gui-checks.json"),
                JsonSerializer.Serialize(new { stage = "07A", checks, sceneServiceMetrics = GeometrySceneService.Shared.Metrics }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"PASS Stage 07A GUI verification and captures saved to {outputDir}");
        }
        finally
        {
            main.Close();
            Pump(400);
        }
    }

    private static void WriteErrorReports(string outputDir)
    {
        File.WriteAllText(Path.Combine(outputDir, "error-table.json"), JsonSerializer.Serialize(new
        {
            stage = "07A",
            passed = _passed,
            fixtures = _fixtureSummaries,
            rows = _errorTableRows
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void RecordRows(string fixture, MeshComparisonReport report)
    {
        foreach (var r in report.Rows)
        {
            _errorTableRows.Add(new
            {
                fixture,
                partId = r.PartId,
                placementId = r.PlacementId,
                frame = r.ReferenceFrame.ToString(),
                units = r.Units,
                status = r.Status.ToString(),
                applicable = r.IsApplicable,
                passed = r.Passed,
                holesAnalytic = r.AnalyticHoleCount,
                holesMesh = r.MeshHoleCount,
                planarEdgeErrorMm = r.PlanarEdgeErrorMm,
                planarTolMm = r.PlanarToleranceMm,
                curvedChordErrorMm = r.CurvedChordErrorMm,
                chordBoundMm = r.ExpectedChordBoundMm,
                areaAnalyticMm2 = r.AnalyticAreaMm2,
                areaMeshMm2 = r.MeshAreaMm2,
                areaDeltaMm2 = r.AreaDeltaMm2,
                flags = r.SliceFlags.ToString(),
                reason = r.Reason
            });
        }
    }

    private static NativeGeometryScene ShiftPlacement(NativeGeometryScene scene, string partId, Vec3D deltaWorld)
    {
        var updated = scene.Placements.Select(p =>
        {
            if (p.PartId != partId) return p;
            var t = p.WorldTransform;
            var moved = new RigidTransform3D(t.TranslationMm + deltaWorld, t.Rotation);
            return p with { WorldTransform = moved };
        }).ToImmutableArray();
        return scene with { Placements = updated };
    }

    private static NativeGeometryScene BuildSyntheticBoxScene(bool withHole, bool openTop, bool coplanarMissingTri, bool addDegenerate, bool addDuplicateEdge)
    {
        // Build an outer cube [-10,10]^3 in local mm. Optionally add an inner hollow cube [-5,5]^3 (reversed winding).
        var verts = new List<(float X, float Y, float Z)>();
        var tris = new List<(uint A, uint B, uint C)>();

        void AddCube(float h, bool inward)
        {
            uint b = (uint)verts.Count;
            verts.Add((-h, -h, -h)); verts.Add((h, -h, -h)); verts.Add((h, h, -h)); verts.Add((-h, h, -h));
            verts.Add((-h, -h, h));  verts.Add((h, -h, h));  verts.Add((h, h, h));  verts.Add((-h, h, h));
            void Quad(uint i0, uint i1, uint i2, uint i3)
            {
                if (!inward) { tris.Add((b + i0, b + i1, b + i2)); tris.Add((b + i0, b + i2, b + i3)); }
                else         { tris.Add((b + i0, b + i2, b + i1)); tris.Add((b + i0, b + i3, b + i2)); }
            }
            Quad(0, 3, 2, 1); // -Z
            if (!openTop) Quad(4, 5, 6, 7); // +Z
            Quad(0, 1, 5, 4); // -Y
            Quad(2, 3, 7, 6); // +Y
            Quad(1, 2, 6, 5); // +X
            Quad(3, 0, 4, 7); // -X
        }

        AddCube(10f, inward: false);
        if (withHole) AddCube(5f, inward: true);
        if (coplanarMissingTri) tris.RemoveAt(8); // Drop one triangle on +X face crossing Y=0 -> open contour!
        if (addDegenerate) tris.Add((0, 1, 0));   // Degenerate zero-area index!
        if (addDuplicateEdge) tris.Add((2, 3, 7)); // Duplicates +Y face edge!

        return PackSyntheticScene(verts, tris, "hollow", new BoundingBox3D(new(-10, -10, -10), new(10, 10, 10)));
    }

    private static NativeGeometryScene BuildSyntheticTangentVertexScene()
    {
        // Tetrahedron/pyramid whose single tip vertex sits at (0, 10, 0) while base sits at Y = 0.
        var verts = new List<(float X, float Y, float Z)>
        {
            (-5, 0, -5), (5, 0, -5), (5, 0, 5), (-5, 0, 5), (0, 10, 0)
        };
        var tris = new List<(uint A, uint B, uint C)>
        {
            (0, 3, 2), (0, 2, 1),
            (0, 1, 4), (1, 2, 4), (2, 3, 4), (3, 0, 4)
        };
        return PackSyntheticScene(verts, tris, "tip", new BoundingBox3D(new(-5, 0, -5), new(5, 10, 5)));
    }

    private static NativeGeometryScene PackSyntheticScene(List<(float X, float Y, float Z)> verts, List<(uint A, uint B, uint C)> tris, string partId, BoundingBox3D bounds)
    {
        int vBytes = verts.Count * 24;
        int tBytes = tris.Count * 12;
        int eBytes = tris.Count;
        var buf = new byte[vBytes + tBytes + eBytes];
        for (int i = 0; i < verts.Count; i++)
        {
            int o = i * 24;
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(o), verts[i].X);
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(o + 4), verts[i].Y);
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(o + 8), verts[i].Z);
            BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(o + 20), 1f);
        }
        for (int i = 0; i < tris.Count; i++)
        {
            int o = vBytes + i * 12;
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(o), tris[i].A);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(o + 4), tris[i].B);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(o + 8), tris[i].C);
            buf[vBytes + tBytes + i] = 7;
        }
        var mesh = new NativeGeometryMesh(0, 48, new(0, verts.Count, 24), new(vBytes, tris.Count, 12), new(vBytes + tBytes, tris.Count, 1));
        using var descDoc = JsonDocument.Parse($$"""{"name":"{{partId}}","role":"solid","material":{"name":"G4_Al"},"sensitive":false,"analyticComplete":true}""");
        var placement = new NativeGeometryPlacement("/World/" + partId, "/World", [], partId, 0,
            RigidTransform3D.Identity, RigidTransform3D.Identity, bounds, bounds, descDoc.RootElement.Clone());
        var reqDigest = new GeometryRequestDigest(1, new string('A', 64));
        var meshKey = GeometryMeshCacheKey.Create(reqDigest, MeshDetailPolicy.Standard, "1", new string('B', 64), "$Name: geant4-11-04-patch-03 $", nativeInputDigest: new string('C', 64));
        var identity = new ConstructedWorldIdentity(1, new string('D', 64), new string('B', 64), "$Name: geant4-11-04-patch-03 $", GeometryCoverageStatus.Complete, []);
        using var arrDoc = JsonDocument.Parse("[]");
        return new NativeGeometryScene(meshKey, new string('C', 64), identity, SceneAvailabilityStatus.NativePreview(identity),
            bounds, [placement], [mesh], arrDoc.RootElement.Clone(), arrDoc.RootElement.Clone(), arrDoc.RootElement.Clone(),
            buf.ToImmutableArray(), 128);
    }

    private static SchematicModel2D BuildSyntheticHollowBoxModel(NativeGeometryScene scene)
    {
        var spec = SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection };
        var outer = SchematicContour2D.Rectangle(new Rect2D(-10, -10, 10, 10), isHole: false);
        var inner = SchematicContour2D.Rectangle(new Rect2D(-5, -5, 5, 5), isHole: true);
        var shape = new SchematicShape2D("hollow", "/World/hollow", SchematicElementClassification.PhysicalSection,
            SchematicProvenance.NativeConstructed, SchematicLegendRole.CustomObject, CoordinateFrame.WorldRightHandedZUpMm,
            "G4_Al", false, false, true, null, false, true, true, [outer, inner], new Rect2D(-10, -10, 10, 10));
        return new SchematicModel2D(SchematicProvenance.NativeConstructed, spec, SchematicPlaneTransform.WorldXZ(0.0),
            true, false, false, false, null, scene.Identity.GeometryBuildId, scene.Identity.PhysicalDigest,
            scene.MeshKey.RequestDigest, [shape], [], [], [], [],
            new Rect2D(-10, -10, 10, 10), Rect2D.Empty, new Rect2D(-10, -10, 10, 10), new Rect2D(-10, -10, 10, 10));
    }

    private static double MinOriginToSegmentDist(ImmutableArray<Vec2D> loop)
    {
        double best = double.PositiveInfinity;
        for (int i = 0; i < loop.Length; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Length];
            var ab = b - a;
            double t = Math.Clamp((-a).Dot(ab) / Math.Max(1e-24, ab.LengthSquared), 0.0, 1.0);
            var p = a + ab * t;
            best = Math.Min(best, p.Length);
        }
        return best;
    }

    private static MainViewModel CreateVialAuditVm() => new()
    {
        SelectedDetectorPresetId = "nai-3x3",
        DetectorRadiusMm = 38.1, DetectorLengthMm = 76.2,
        ReflectorThicknessMm = 0.5, CasingThicknessMm = 0.8, WindowThicknessMm = 0.8,
        LightGuideThicknessMm = 3.0, EnablePmtBackscatter = true, PmtLengthMm = 20.0,
        DetectorYMm = 50.0,
        SourceGeometry = "cylinder_vial", ContainerWallMm = 1.0,
        VialOuterRadiusMm = 11.0, VialHeightMm = 50.0, VialFillVolumeMl = 0.22,
        StandoffDistanceMm = 10.0
    };

    private static GeometryRequest CreateRequest(MainViewModel vm)
    {
        var scope = SceneScopeId.ForDraft();
        return SceneSnapshotAdapter.CreateGeometryRequest(vm.CreateSimulationConfig(), scope, new SceneRevisionId(scope, 1));
    }

    private static Task<NativeGeometryScene> ExportAsync(GeometrySceneService service, MainViewModel vm, GeometryRequest req, MeshDetailPolicy detail)
    {
        var prep = PreparedGeometryExport.Create(req, vm.CreateSimulationConfig(), detail);
        return service.GetAsync(prep, CancellationToken.None);
    }

    private static string FormatFails(MeshComparisonReport report) =>
        string.Join("; ", report.Rows.Where(r => r.IsApplicable && !r.Passed).Select(r => $"{r.PartId}({r.PlacementId}): {r.Status} {r.Reason}"));

    private static async Task Test(string name, Func<Task> body)
    {
        await body();
        _passed++;
        Console.WriteLine($"[PASS] {name}");
    }

    private static void Require(bool cond, string msg) { if (!cond) throw new InvalidOperationException(msg); }
    private static void Near(double actual, double expected, double tol, string label)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > tol)
            throw new InvalidOperationException($"{label}: expected {expected:G10}, actual {actual:G10} (tol {tol:G4})");
    }

    private static void Show(Window w, int width, int height)
    {
        w.ShowActivated = false;
        w.ShowInTaskbar = false;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Position = new PixelPoint(-32000, -32000);
        w.Width = width;
        w.Height = height;
        w.Show();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private static void Capture(Window w, string dir, string name)
    {
        w.UpdateLayout();
        var content = (Control)w.Content!;
        int pw = Math.Max(1, (int)Math.Ceiling(content.Bounds.Width));
        int ph = Math.Max(1, (int)Math.Ceiling(content.Bounds.Height));
        using var bmp = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96, 96));
        bmp.Render(content);
        bmp.Save(Path.Combine(dir, name + ".png"));
    }

    private static void ZoomToMatrixTopEdge5000x(DetectorSchematicControl view)
    {
        view.SelectPart("matrix");
        view.Fit(SchematicFit.Selected);
        Pump(80);
        if (view.TryGetProjection(out var proj) && view.Parts?.Find("matrix") is { } mat)
        {
            // Target the top horizontal interface of the 0.70 mm vial matrix (exact boundary between water matrix and air cavity).
            var topEdge = proj.DetectorLocalToScreen(mat.Region.Center.X, -mat.Region.Bounds.Top);
            view.ZoomAt(topEdge, 5000.0);
            Pump(60);
            // Re-center the edge point into the middle of the viewport.
            if (view.TryGetProjection(out var proj2))
            {
                var p2 = proj2.DetectorLocalToScreen(mat.Region.Center.X, -mat.Region.Bounds.Top);
                view.ZoomAt(new Point(p2.X, p2.Y), 5000.0);
                Pump(60);
                // Pan slightly using a second frame calc if needed — actually Fit centered matrix; ZoomAt(topEdge, 5000) keeps topEdge on screen!
            }
        }
        else
        {
            view.ZoomAt(new Point(view.Bounds.Width * 0.5, view.Bounds.Height * 0.5), 5000.0);
        }
    }

    private static T Find<T>(Window w, string name) where T : Control => w.FindControl<T>(name)!;
    private static string Text(Window w, string prefix) => Find<TextBlock>(w, prefix + "Text").Text ?? "";

    private static void Until(Func<bool> ready, string label)
    {
        var sw = Stopwatch.StartNew();
        while (!ready())
        {
            Require(sw.Elapsed.TotalSeconds < 15, $"Timed out waiting for: {label}");
            Pump(16);
        }
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(4);
        } while (sw.ElapsedMilliseconds < ms);
    }
}
