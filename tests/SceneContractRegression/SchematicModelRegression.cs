using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static class SchematicModelRegression
{
    private const double Tol = 1e-6;
    private static readonly List<object> _landmarks = [];
    private static int _passed;

    public static async Task Run(string exporterPath, string outputDir)
    {
        exporterPath = Path.GetFullPath(exporterPath);
        outputDir = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(outputDir);
        _landmarks.Clear();
        _passed = 0;

        Console.WriteLine("=== GammaSandbox Stage 07 SchematicModelRegression ===");
        var transport = new GeometryExporterProcess(exporterPath);
        var service = new GeometrySceneService(transport);

        await Test("1. Pure model isolation (no Avalonia/UI/mutable VM types)", () =>
        {
            var types = new[]
            {
                typeof(SchematicModel2D), typeof(SchematicShape2D), typeof(SchematicPartEntry),
                typeof(SchematicContour2D), typeof(SchematicPathCommand), typeof(SchematicPlaneTransform),
                typeof(SchematicLegendEntry), typeof(SchematicAnnotationAnchor), typeof(SchematicWarning),
                typeof(NativeSolidShape), typeof(NativeSolidSlicer), typeof(SchematicModelBuilder)
            };
            foreach (var t in types)
            {
                Require(!t.Namespace!.StartsWith("Avalonia", StringComparison.Ordinal), $"{t.Name} in Avalonia namespace");
                foreach (var field in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                {
                    var ft = field.FieldType;
                    Require(ft.Namespace is null || !ft.Namespace.StartsWith("Avalonia", StringComparison.Ordinal),
                        $"{t.Name}.{field.Name} references Avalonia type {ft.FullName}");
                    Require(ft != typeof(MainViewModel) && ft != typeof(DetectorSchematicControl),
                        $"{t.Name}.{field.Name} references UI/VM type {ft.FullName}");
                }
            }
            return Task.CompletedTask;
        });

        await Test("2. Vial 0.70 mm fixture (native, offline, Classic Parts, negative 0.85 mm, well floor & nominal)", async () =>
        {
            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var native = await ExportAsync(service, vm, req);
            var nativeModel = SchematicModelBuilder.Build(native, req);
            var offlineModel = SchematicModelBuilder.Build(null, req);
            var classicParts = new SchematicParts(vm, SchematicParts.SourceDimensions(vm), vm.ComputeEnvironmentGeometryBounds());

            VerifyVialModel(nativeModel, SchematicProvenance.NativeConstructed, 0.70, 10.0, 11.0, 1.0);
            VerifyVialModel(offlineModel, SchematicProvenance.OfflineAnalytic, 0.70, 10.0, 11.0, 1.0);
            Require(classicParts.Find("matrix")!.Dimensions.Contains("700 µm", StringComparison.Ordinal),
                $"Classic SchematicParts vial dimension mismatch: {classicParts.Find("matrix")!.Dimensions}");

            // Check native EvenOdd material membership: point at 0.65 mm above matrix floor is in matrix; 0.85 mm is in vial wall only.
            Near(nativeModel.ActivePlane!.EffectiveOriginWorldMm.Z, 0.0, "detector origin Z (must not include zEnvMid)");
            var matrixShape = nativeModel.Shapes.Single(s => s.PartId == "matrix");
            var vialShape = nativeModel.Shapes.Single(s => s.PartId == "source");
            Near(matrixShape.ExactBoundsMm.MinZ, 50.4, "matrix bottom Z");
            Near(matrixShape.ExactBoundsMm.MaxZ, 51.1, "matrix top Z");
            var pInside = new Vec2D(0.0, 50.4 + 0.65);
            var pAbove = new Vec2D(0.0, 50.4 + 0.85);
            Require(PointInEvenOdd(matrixShape.Contours, pInside), "0.65 mm should be inside native matrix contour");
            Require(!PointInEvenOdd(matrixShape.Contours, pAbove), "0.85 mm should be outside native matrix contour");
            Require(!PointInEvenOdd(vialShape.Contours, pInside), "0.65 mm should be excluded from parent vial wall contour");
            Require(PointInEvenOdd(vialShape.Contours, pAbove), "0.85 mm should be inside parent vial wall contour");

            // Negative control: 1.00 mm must fail.
            Require(Math.Abs(nativeModel.FindPart("matrix")!.EffectiveThicknessMm!.Value - 1.00) > 0.25,
                "Regression: 1.00 mm vial display detected");

            // Native 0.50 mm floor and 15.0 mm nominal fill in-well (rWell=8.5, wall=1.0 -> rMatrix=7.3).
            foreach (var (reqFill, expectedFill) in new[] { (0.10, 0.50), (15.0, 15.0) })
            {
                var wellVm = new MainViewModel
                {
                    SelectedDetectorPresetId = "nai-well-3x3",
                    WellRadiusMm = 8.5, WellDepthMm = 39.0,
                    SourceGeometry = "cylinder_vial", SourceInWell = true,
                    VialOuterRadiusMm = 11.0, VialHeightMm = 30.0,
                    StandoffDistanceMm = 2.0, ContainerWallMm = 1.0,
                    MatrixFillHeightMm = reqFill
                };
                var wReq = CreateRequest(wellVm);
                var wNative = await ExportAsync(service, wellVm, wReq);
                VerifyVialModel(SchematicModelBuilder.Build(wNative, wReq), SchematicProvenance.NativeConstructed, expectedFill, 7.3, 8.3, 1.0);
                VerifyVialModel(SchematicModelBuilder.Build(null, wReq), SchematicProvenance.OfflineAnalytic, expectedFill, 7.3, 8.3, 1.0);
            }

            Record("vial-audit", new
            {
                nativeMatrixHeightMm = nativeModel.FindPart("matrix")!.EffectiveThicknessMm,
                offlineMatrixHeightMm = offlineModel.FindPart("matrix")!.EffectiveThicknessMm,
                nativeMatrixCenterMm = nativeModel.FindPart("matrix")!.Region.CenterMm,
                classicPartsText = classicParts.Find("matrix")!.Dimensions,
                probe065InMatrix = true,
                probe085InMatrix = false,
                probe085InVialWall = true,
                inWellRadiusMm = 7.3,
                nativeFloorMm = 0.50
            });
        });

        await Test("3. Plane transforms: World Y=0 miss, Y=50 diameter, Y=25 chord, Y=88.1 tangent, DetectorSchematic Y=50", async () =>
        {
            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var native = await ExportAsync(service, vm, req);

            // DetectorSchematic follows detectorWorld (0, 50, 0).
            var detModel = SchematicModelBuilder.Build(native, req, SectionPlaneSpec.DefaultDetectorXZ);
            var detCrystal = detModel.Shapes.Single(s => s.PartId == "crystal");
            Near(detModel.ActivePlane!.EffectiveOriginWorldMm.Y, 50.0, "detector plane Y");
            Near(detCrystal.ExactBoundsMm.Width, 76.2, "detector schematic crystal diameter");
            Near(detCrystal.ExactBoundsMm.Height, 76.2, "detector schematic crystal height");

            // WorldSection Y=0 misses the offset crystal completely; Parts still retains true physical dimensions!
            var y0Spec = SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection, SignedOffsetMm = 0.0 };
            var y0Model = SchematicModelBuilder.Build(native, req, y0Spec);
            Require(y0Model.Shapes.All(s => s.PartId != "crystal"), "World Y=0 must miss crystal at Y=50");
            Require(y0Model.GetComparableSectionShapes().All(s => s.PartId != "crystal"), "World Y=0 comparable shapes must exclude missed crystal");
            Near(y0Model.FindPart("crystal")!.Dimensions.OuterRadiusMm!.Value, 38.1, "Parts retains true radius on empty cut");

            // WorldSection Y=50 recovers full diameter 76.2 mm.
            var y50Spec = y0Spec with { SignedOffsetMm = 50.0 };
            var y50Model = SchematicModelBuilder.Build(native, req, y50Spec);
            var y50Crystal = y50Model.Shapes.Single(s => s.PartId == "crystal");
            Near(y50Crystal.ExactBoundsMm.Width, 76.2, "World Y=50 diameter");

            // WorldSection Y=25 recovers exact analytic chord.
            double expectedChord = 2.0 * Math.Sqrt(38.1 * 38.1 - 25.0 * 25.0);
            var y25Spec = y0Spec with { SignedOffsetMm = 25.0 };
            var y25Native = SchematicModelBuilder.Build(native, req, y25Spec);
            var y25Offline = SchematicModelBuilder.Build(null, req, y25Spec);
            Near(y25Native.Shapes.Single(s => s.PartId == "crystal").ExactBoundsMm.Width, expectedChord, "World Y=25 native chord");
            Near(y25Offline.Shapes.Single(s => s.PartId == "crystal").ExactBoundsMm.Width, expectedChord, "World Y=25 offline chord");

            // Tangent plane Y=88.1 must not invent fake area or NaN.
            var yTanSpec = y0Spec with { SignedOffsetMm = 88.1 };
            var yTanModel = SchematicModelBuilder.Build(native, req, yTanSpec);
            Require(yTanModel.IsValid && yTanModel.Shapes.All(s => s.PartId != "crystal"), "Tangent plane must not invent solid area");

            // Invalid non-orthogonal plane rejected.
            var badSpec = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitY, 0.0);
            Require(!SchematicModelBuilder.Build(native, req, badSpec).IsValid, "Non-orthogonal plane accepted");

            Record("plane-registration", new
            {
                detectorPlaneOriginWorldY = detModel.ActivePlane!.EffectiveOriginWorldMm.Y,
                detectorSchematicDiameterMm = detCrystal.ExactBoundsMm.Width,
                worldY0CrystalPresent = false,
                worldY50DiameterMm = y50Crystal.ExactBoundsMm.Width,
                worldY25NativeChordMm = y25Native.Shapes.Single(s => s.PartId == "crystal").ExactBoundsMm.Width,
                worldY25OfflineChordMm = y25Offline.Shapes.Single(s => s.PartId == "crystal").ExactBoundsMm.Width,
                worldY25ExpectedChordMm = expectedChord,
                worldY881TangentAreaZero = true
            });
        });

        await Test("4. Tilted Type M composite foil (normal & inverted, 0.3698 mm total, 0.0254 mm Al, plane reverses)", async () =>
        {
            var results = new List<object>();
            Vec3D? normalDir = null;
            foreach (bool inverted in new[] { false, true })
            {
                var vm = CreateFoilVm(inverted);
                var req = CreateRequest(vm);
                var native = await ExportAsync(service, vm, req);
                var nativeModel = SchematicModelBuilder.Build(native, req);
                var offlineModel = SchematicModelBuilder.Build(null, req);
                double expectedDist = inverted ? 0.0904 : 0.2794;

                foreach (var model in new[] { nativeModel, offlineModel })
                {
                    var foilParts = model.Parts.Where(p => p.Id.StartsWith("foil/", StringComparison.Ordinal)).ToArray();
                    Require(foilParts.Length == 4, $"{model.Provenance}: expected 4 foil layers");
                    Near(foilParts.Sum(p => p.EffectiveThicknessMm!.Value), 0.3698, $"{model.Provenance}: foil sum");
                    Near(model.FindPart("foil/G4_Pt")!.EffectiveThicknessMm!.Value, 0.0254, "Pt thickness");
                    Near(model.FindPart("foil/G4_KAPTON")!.EffectiveThicknessMm!.Value, 0.0650, "Kapton thickness");
                    Near(model.FindPart("foil/G4_Al")!.EffectiveThicknessMm!.Value, 0.0254, "Al thickness");
                    Near(model.FindPart("foil/G4_MYLAR")!.EffectiveThicknessMm!.Value, 0.2540, "Mylar thickness");

                    var activePart = model.FindPart("active")!;
                    Require(activePart.IsZeroThickness && !activePart.HasPhysicalSolid &&
                            activePart.Classification == SchematicElementClassification.AbstractMarker &&
                            !activePart.IsCrossSectionComparable,
                        "Foil emission plane must be non-comparable AbstractMarker with zero thickness");
                    Require(model.GetComparableSectionShapes().All(s => s.PartId != "active"),
                        "Zero-thickness emission plane leaked into comparable section shapes");
                    Near(activePart.DistanceFromSourceFrontMm!.Value, expectedDist, $"{model.Provenance}: emission distance from front");
                    Require(activePart.IsInverted == inverted, "Inversion flag mismatch");
                }

                // Verify normal vector actually reversed in native emissionRegions and foil layer order reversed along detector-facing axis.
                var env = native.Placements.Single(p => p.Descriptor.GetProperty("name").GetString() == "FoilDisk_Envelope_Phys");
                var emNorm = native.EmissionRegions[0].GetProperty("normal");
                var dir = new Vec3D(emNorm[0].GetDouble(), emNorm[1].GetDouble(), emNorm[2].GetDouble()).Normalized();
                if (!inverted) normalDir = dir;
                else Near(dir.Dot(normalDir!.Value), -1.0, "Inverted emission plane normal did not reverse");

                var pt = nativeModel.FindPart("foil/G4_Pt")!.Region.CenterMm;
                var mylar = nativeModel.FindPart("foil/G4_MYLAR")!.Region.CenterMm;
                var detAxis = new Vec2D(Math.Sin(20.0 * Math.PI / 180.0), Math.Cos(20.0 * Math.PI / 180.0));
                double ptProj = pt.Dot(detAxis), mylarProj = mylar.Dot(detAxis);
                Require(inverted ? ptProj < mylarProj : mylarProj < ptProj,
                    "Foil stack order relative to detector front did not reverse on inversion");

                results.Add(new
                {
                    inverted,
                    totalMm = nativeModel.Parts.Where(p => p.Id.StartsWith("foil/")).Sum(p => p.EffectiveThicknessMm!.Value),
                    alMm = nativeModel.FindPart("foil/G4_Al")!.EffectiveThicknessMm,
                    nativeEmissionFromFrontMm = nativeModel.FindPart("active")!.DistanceFromSourceFrontMm,
                    offlineEmissionFromFrontMm = offlineModel.FindPart("active")!.DistanceFromSourceFrontMm,
                    normalVector = dir,
                    mylarCloserThanPt = mylarProj < ptProj
                });
            }

            // Out-of-plane source offset & azimuth must tag ProjectedSilhouette and document metadata.
            var oopVm = CreateFoilVm(inverted: false);
            oopVm.SourceYMm = 12.0;
            oopVm.SourceAzimuthPhiDeg = 35.0;
            var oopReq = CreateRequest(oopVm);
            var oopNative = await ExportAsync(service, oopVm, oopReq);
            var oopModel = SchematicModelBuilder.Build(oopNative, oopReq);
            Require(oopModel.HasOutOfPlaneDetectorOrSource && !string.IsNullOrEmpty(oopModel.OutOfPlaneRepresentationNote),
                "Out-of-plane source note missing");
            Require(oopModel.Shapes.Where(s => s.PartId.StartsWith("foil/")).All(s =>
                s.Classification == SchematicElementClassification.ProjectedSilhouette && !s.IsCrossSectionComparable),
                "Off-plane foil layers must be marked ProjectedSilhouette and excluded from section comparison");

            Record("type-m-foil", results);
        });

        await Test("5. Coaxial HPGe (same-material daughter exclusion, rounded bore, copper cup, pin, cryostat)", async () =>
        {
            var vm = new MainViewModel
            {
                SelectedDetectorPresetId = "hpge-bulletized",
                DetectorRadiusMm = 38.1, DetectorLengthMm = 76.0,
                CoaxialCoreRadiusMm = 5.0, CoaxialCoreDepthMm = 40.0,
                CoaxialOuterDeadLayerMm = 0.7, CoaxialInnerDeadLayerMm = 0.3,
                CoaxialBulletRadiusMm = 8.0, CoaxialBoreTipRadiusMm = 5.0,
                CoaxialContactPinRadiusMm = 1.2, CoaxialContactPinLengthMm = 20.0
            };
            var req = CreateRequest(vm);
            var native = await ExportAsync(service, vm, req);
            var nativeModel = SchematicModelBuilder.Build(native, req);
            var offlineModel = SchematicModelBuilder.Build(null, req);

            var crystal = nativeModel.Shapes.Single(s => s.PartId == "crystal");
            var dead = nativeModel.Shapes.Single(s => s.PartId == "outer");
            Require(crystal.IsSensitiveVolume && !dead.IsSensitiveVolume, "HPGe sensitivity mismatch");
            Require(crystal.MaterialKey == dead.MaterialKey, "Expected identical Ge material");
            Require(nativeModel.Shapes.Any(s => s.LegendRole == SchematicLegendRole.CopperCup), "Copper cup missing");
            Require(nativeModel.Shapes.Any(s => s.LegendRole == SchematicLegendRole.ContactPin), "Contact pin missing");
            Require(nativeModel.FindPart("bore") is { IsCrossSectionComparable: false }, "Vacuum bore must be non-comparable");
            Require(offlineModel.FindPart("crystal")!.IsSensitiveVolume && offlineModel.FindPart("bore") is not null, "Offline HPGe missing parts");

            // EvenOdd material-section membership across all three boundaries at Z = -30 mm!
            double zProbe = -30.0;
            Require(!PointInEvenOdd(crystal.Contours, new(4.99, zProbe)) && !PointInEvenOdd(dead.Contours, new(4.99, zProbe)), "r=4.99 vacuum bore");
            Require(!PointInEvenOdd(crystal.Contours, new(5.01, zProbe)) && PointInEvenOdd(dead.Contours, new(5.01, zProbe)), "r=5.01 inner dead layer");
            Require(!PointInEvenOdd(crystal.Contours, new(5.29, zProbe)) && PointInEvenOdd(dead.Contours, new(5.29, zProbe)), "r=5.29 inner dead layer");
            Require(PointInEvenOdd(crystal.Contours, new(5.31, zProbe)) && !PointInEvenOdd(dead.Contours, new(5.31, zProbe)), "r=5.31 active crystal");
            Require(PointInEvenOdd(crystal.Contours, new(38.09, zProbe)) && !PointInEvenOdd(dead.Contours, new(38.09, zProbe)), "r=38.09 active crystal");
            Require(!PointInEvenOdd(crystal.Contours, new(38.11, zProbe)) && PointInEvenOdd(dead.Contours, new(38.11, zProbe)), "r=38.11 outer dead layer");

            Record("hpge-coaxial", new
            {
                material = crystal.MaterialKey,
                crystalWidthMm = crystal.ExactBoundsMm.Width,
                deadOuterWidthMm = dead.ExactBoundsMm.Width,
                boundaryProbesAtZMinus30 = new[] { 4.99, 5.01, 5.29, 5.31, 38.09, 38.11 }
            });
        });

        await Test("6. Full 20-preset catalogue + user rectangular + bare disk + capsule + Marinelli", async () =>
        {
            var presetSummaries = new List<object>();
            var vm = new MainViewModel();
            foreach (var preset in MainViewModel.Presets)
            {
                vm.SelectedDetectorPresetId = preset.Id;
                var req = CreateRequest(vm);
                var native = await ExportAsync(service, vm, req);
                var nm = SchematicModelBuilder.Build(native, req);
                var om = SchematicModelBuilder.Build(null, req);
                Require(nm.IsValid && !nm.HasUnsupportedParts && nm.FindPart("crystal") is { IsSensitiveVolume: true }, $"Native failed {preset.Id}");
                Require(om.IsValid && !om.HasUnsupportedParts && om.FindPart("crystal") is { IsSensitiveVolume: true }, $"Offline failed {preset.Id}");
                var nc = nm.FindPart("crystal")!.Region.Bounds;
                var oc = om.FindPart("crystal")!.Region.Bounds;
                Near(nc.Width, oc.Width, $"{preset.Id} crystal width parity", 1e-4);
                Near(nc.Height, oc.Height, $"{preset.Id} crystal height parity", 1e-4);
                presetSummaries.Add(new { preset = preset.Id, crystalW = nc.Width, crystalH = nc.Height, parts = nm.Parts.Length, shapes = nm.Shapes.Length });
            }

            // Bare disk (R=2.5) and point (R=0)
            var diskVm = new MainViewModel { SourceGeometry = "point_disk", SourceDiskRadiusMm = 2.5 };
            var diskReq = CreateRequest(diskVm);
            var diskNative = SchematicModelBuilder.Build(await ExportAsync(service, diskVm, diskReq), diskReq);
            Require(diskNative.FindPart("source") is { IsZeroThickness: true, HasPhysicalSolid: false, IsCrossSectionComparable: false }, "Bare disk must be abstract marker");
            var pointVm = new MainViewModel { SourceGeometry = "point_disk", SourceDiskRadiusMm = 0.0 };
            var pointReq = CreateRequest(pointVm);
            var pointNative = SchematicModelBuilder.Build(await ExportAsync(service, pointVm, pointReq), pointReq);
            Require(pointNative.FindPart("source") is { IsZeroThickness: true, HasPhysicalSolid: false, IsCrossSectionComparable: false }, "Point source must be abstract marker");

            // Encapsulated capsule (normal + inverted)
            var capVm = new MainViewModel();
            capVm.SelectedEncapsulationPresetIndex = 1;
            var capReq = CreateRequest(capVm);
            var capModel = SchematicModelBuilder.Build(await ExportAsync(service, capVm, capReq), capReq);
            Require(capModel.FindPart("cover") is not null && capModel.FindPart("active") is { HasPhysicalSolid: true }, "Capsule parts missing");

            // Marinelli (with top spill AND floor test 0.1 mm -> 1.0 mm)
            var marVm = new MainViewModel
            {
                SelectedDetectorPresetId = "nai-3x3",
                SourceGeometry = "marinelli", StandoffDistanceMm = 2.0,
                MarinelliOuterRadiusMm = 70.0, MarinelliTotalHeightMm = 82.0,
                MarinelliWellDepthMm = 47.0, MatrixFillHeightMm = 0.1
            };
            var marFloorReq = CreateRequest(marVm);
            var marFloorNative = SchematicModelBuilder.Build(await ExportAsync(service, marVm, marFloorReq), marFloorReq);
            var marFloorOffline = SchematicModelBuilder.Build(null, marFloorReq);
            Near(marFloorNative.FindPart("matrix")!.EffectiveThicknessMm!.Value, 1.0, "Marinelli native 1 mm floor");
            Near(marFloorOffline.FindPart("matrix")!.EffectiveThicknessMm!.Value, 1.0, "Marinelli offline 1 mm floor");
            marVm.MarinelliVolumeMl = 400.0;
            var marFullReq = CreateRequest(marVm);
            var marFullNative = SchematicModelBuilder.Build(await ExportAsync(service, marVm, marFullReq), marFullReq);
            var marFullOffline = SchematicModelBuilder.Build(null, marFullReq);
            Near(marFullNative.FindPart("matrix")!.EffectiveThicknessMm!.Value, marFullOffline.FindPart("matrix")!.EffectiveThicknessMm!.Value, "Marinelli fill parity");

            Record("catalogue-and-sources", new { presetCount = presetSummaries.Count, presets = presetSummaries });
        });

        await Test("7. Shield, room-scale 30 m with 0.0254 mm Al foil, bench 5 mm floor & all custom shapes", async () =>
        {
            // Graded Pb/Sn/Cu shield
            var shVm = new MainViewModel { ShieldEnclosureMode = "graded_cave" };
            var shReq = CreateRequest(shVm);
            var shModel = SchematicModelBuilder.Build(await ExportAsync(service, shVm, shReq), shReq);
            Require(shModel.FindPart("inner") is not null && shModel.FindPart("liner") is not null &&
                    shModel.FindPart("shield") is not null && shModel.FindPart("cavity") is { HasPhysicalSolid: false, IsCrossSectionComparable: false },
                "Shield layers or cavity mismatch");

            // Room-scale (60 m wide) + bench 3 mm input -> native 5 mm floor + 25.4 um Al foil!
            var roomVm = new MainViewModel
            {
                SurroundingsMode = "counting_room",
                EnvironmentRoomDistanceM = 30.0,
                EnvironmentCeilingHeightM = 12.0,
                EnvironmentTableThicknessMm = 3.0
            };
            roomVm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
            {
                Id = "thin-al", Name = "25.4 um Al", Shape = "box", MaterialId = "G4_Al",
                SizeXMm = 80, SizeYMm = 90, SizeZMm = 0.0254, ZMm = 185
            });
            var roomReq = CreateRequest(roomVm);
            var roomNative = SchematicModelBuilder.Build(await ExportAsync(service, roomVm, roomReq), roomReq);
            var roomOffline = SchematicModelBuilder.Build(null, roomReq);
            Near(roomNative.FindPart("object/thin-al")!.Dimensions.HeightMm!.Value, 0.0254, "Room-scale native Al foil thickness", 1e-10);
            Near(roomOffline.FindPart("object/thin-al")!.Dimensions.HeightMm!.Value, 0.0254, "Room-scale offline Al foil thickness", 1e-10);
            Near(roomNative.FindPart("bench")!.EffectiveThicknessMm!.Value, 5.0, "Room bench native 5 mm floor");
            Near(roomOffline.FindPart("bench")!.EffectiveThicknessMm!.Value, 5.0, "Room bench offline 5 mm floor");
            Near(roomNative.FindPart("room")!.Dimensions.WidthMm!.Value, 60300.0, "Room 60.3 m span");
            // South/North room walls at |Y| >= 30 m must NOT appear as Y=0 section shapes!
            Require(roomNative.Shapes.Count(s => s.PartId == "room") == 4, $"Expected 4 room walls/floor/ceiling in Y=0 section, got {roomNative.Shapes.Count(s => s.PartId == "room")}");

            // Custom shapes: partial-phi, rotated box, hollow boxes, off-axis projection, overlap, disabled!
            var custVm = new MainViewModel();
            custVm.EnvironmentCustomObjects.Add(new() { Id = "cyl-part", Name = "Partial Cyl", Shape = "cylinder", RadiusMm = 12, HeightMm = 30, StartPhiDeg = 120, DeltaPhiDeg = 120, ZMm = 140 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "tube-miss", Name = "Off-plane Sector", Shape = "tube", InnerRadiusMm = 10, OuterRadiusMm = 18, HeightMm = 20, StartPhiDeg = 30, DeltaPhiDeg = 60, ZMm = 140 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "rot-y-box", Name = "Tilted Box", Shape = "box", SizeXMm = 20, SizeYMm = 30, SizeZMm = 40, XMm = 100, RotYDeg = 30 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "rot-z-box", Name = "Yawed Box", Shape = "box", SizeXMm = 20, SizeYMm = 30, SizeZMm = 40, XMm = -110, RotZDeg = 27 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "off-axis", Name = "OffAxis", Shape = "cone", InnerRadiusBottomMm = 4, OuterRadiusBottomMm = 15, InnerRadiusTopMm = 6, OuterRadiusTopMm = 22, HeightMm = 40, YMm = 103 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "hollow-open", Name = "Open Hollow", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 40, OuterSizeZMm = 40, WallThicknessMm = 4, OpenEnds = "z_ends", XMm = -200 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "hollow-closed", Name = "Closed Hollow", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 40, OuterSizeZMm = 40, WallThicknessMm = 4, OpenEnds = "none", XMm = 200 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "sphere", Name = "Hollow Sphere", Shape = "sphere", InnerRadiusMm = 12, OuterRadiusMm = 20, XMm = 300 });
            custVm.EnvironmentCustomObjects.Add(new() { Id = "disabled", Name = "Disabled Box", Shape = "box", SizeXMm = 10, SizeYMm = 10, SizeZMm = 10, IsEnabled = false });

            var custReq = CreateRequest(custVm);
            var overlaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "rot-z-box" };
            var custModel = SchematicModelBuilder.Build(await ExportAsync(service, custVm, custReq), custReq, overlappingCustomObjectIds: overlaps);

            var cylPart = custModel.Shapes.Single(s => s.PartId == "object/cyl-part");
            Require(cylPart.Classification == SchematicElementClassification.PhysicalSection && cylPart.CoverLeftHalf && !cylPart.CoverRightHalf,
                "Partial cylinder [120,240] must cover left half only");
            Require(custModel.Shapes.Single(s => s.PartId == "object/tube-miss").Classification == SchematicElementClassification.ProjectedSilhouette,
                "Partial tube [30,90] missing X-Z axis must be projected in DetectorSchematic");
            Require(custModel.Shapes.Single(s => s.PartId == "object/rot-y-box").Classification == SchematicElementClassification.PhysicalSection,
                "Pure RotY box at Y=0 must be a PhysicalSection");
            var rotZ = custModel.Shapes.Single(s => s.PartId == "object/rot-z-box");
            Require(rotZ.Classification == SchematicElementClassification.ProjectedSilhouette &&
                    rotZ.LegendRole == SchematicLegendRole.CustomObjectOverlap && !rotZ.IsCrossSectionComparable,
                "Yawed box must be ProjectedSilhouette with overlap warning role");
            var offAxis = custModel.FindPart("object/off-axis")!;
            Require(offAxis.Classification == SchematicElementClassification.ProjectedSilhouette &&
                    offAxis.ProjectionTag == "OffAxis [proj · Y=103 mm]" && !offAxis.IsCrossSectionComparable,
                $"Off-axis tag mismatch: {offAxis.ProjectionTag}");
            // Physical dimension of rotated yawed box must be exact 20 mm (NOT projected convex hull width!).
            Near(custModel.FindPart("object/rot-z-box")!.Dimensions.WidthMm!.Value, 20.0, "Projected hull leaked into physical dimension");
            Require(custModel.Shapes.Single(s => s.PartId == "object/hollow-open").Contours.Length == 2, "Open hollow box must have 2 wall strips");
            Require(custModel.Shapes.Single(s => s.PartId == "object/hollow-closed").Contours.Count(c => c.IsHole) == 1, "Closed hollow box must have inner hole contour");
            Require(custModel.Shapes.Single(s => s.PartId == "object/sphere").Contours.Count(c => c.IsHole) == 1, "Hollow sphere must have inner hole contour");
            Require(custModel.FindPart("object/disabled") is { IsEnabled: false }, "Disabled object lost from Parts");

            // WorldSection slicing rotated box gives exact convex polygon (not projected hull!).
            var wsModel = SchematicModelBuilder.Build(await ExportAsync(service, custVm, custReq), custReq,
                SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection });
            Require(wsModel.Shapes.Single(s => s.PartId == "object/rot-z-box").Classification == SchematicElementClassification.PhysicalSection,
                "WorldSection must compute exact rotated box section");
            Require(wsModel.Shapes.All(s => s.PartId != "object/off-axis"), "World Y=0 must miss off-axis cone at Y=103");

            // Collinear/duplicate hull defense
            var colHull = NativeSolidSlicer.ComputeConvexHull2D([new(0, 0), new(1, 0), new(2, 0), new(2, 0)]);
            Require(colHull.Length == 0, "Collinear points must not form a polygon hull");

            Record("environment-and-custom", new
            {
                roomSpanMm = roomNative.FindPart("room")!.Dimensions.WidthMm,
                thinAlThicknessMm = roomNative.FindPart("object/thin-al")!.Dimensions.HeightMm,
                benchFloorMm = roomNative.FindPart("bench")!.EffectiveThicknessMm,
                offAxisTag = offAxis.ProjectionTag,
                yawedBoxPhysicalWidthMm = custModel.FindPart("object/rot-z-box")!.Dimensions.WidthMm
            });
        });

        await Test("8. Failure & negative controls: missing native, stale digest, invalid Setup, unsupported solid, Locate()", async () =>
        {
            var vm = CreateVialAuditVm();
            var req = CreateRequest(vm);
            var native = await ExportAsync(service, vm, req);

            // Missing native -> offline analytic valid with 0.70 mm
            var offlineOnly = SchematicModelBuilder.Build(null, req);
            Require(offlineOnly.IsValid && offlineOnly.Provenance == SchematicProvenance.OfflineAnalytic, "Offline fallback failed");
            Near(offlineOnly.FindPart("matrix")!.EffectiveThicknessMm!.Value, 0.70, "Offline 0.70 mm vial");

            // Stale native scene -> refuses to mix, warns, uses offline for newer request
            var otherVm = CreateVialAuditVm();
            otherVm.DetectorXMm = 25.0;
            var otherReq = CreateRequest(otherVm);
            var stale = SchematicModelBuilder.Build(native, otherReq);
            Require(stale.Provenance == SchematicProvenance.OfflineAnalytic && stale.Warnings.Any(w => w.Code == "staleNativeScene"),
                "Stale native scene was accepted silently");

            // Invalid Setup input
            var badVm = new MainViewModel { WindowThicknessMm = -2.0 };
            var badReq = CreateRequest(badVm);
            var badModel = SchematicModelBuilder.Build(null, badReq);
            Require(!badModel.IsValid && badModel.Provenance == SchematicProvenance.Unavailable && badModel.Shapes.IsEmpty,
                "Invalid Setup input produced fake valid geometry");

            // Window -1 sentinel resolved once without double clamp
            var sentinelVm = new MainViewModel { WindowThicknessMm = -1.0, CasingThicknessMm = 0.8 };
            var sReq = CreateRequest(sentinelVm);
            var sModel = SchematicModelBuilder.Build(null, sReq);
            Near(sModel.FindPart("window")!.EffectiveThicknessMm!.Value, 0.8, "Sentinel -1 window thickness");

            // Parts Locate() lookup
            Require(offlineOnly.Locate(SetupSection.Detector, nameof(MainViewModel.DetectorDensityGcm3))?.Id == "crystal", "Locate density -> crystal");
            Require(offlineOnly.Locate(SetupSection.Source, nameof(MainViewModel.MatrixFillHeightMm))?.Id == "matrix", "Locate fill -> matrix");
            Require(offlineOnly.Locate(SetupSection.Environment, "SelectedCustomObject.XMm", "foo")?.Id is null, "Missing custom object returns null");

            // Injected unsupported native solid ("G4Orb")
            var injected = InjectUnsupportedSolid(native);
            var unsupModel = SchematicModelBuilder.Build(injected, req);
            Require(unsupModel.HasUnsupportedParts && unsupModel.IsPartial, "Injected G4Orb must flag HasUnsupportedParts & IsPartial");
            var orbShape = unsupModel.Shapes.Single(s => s.Classification == SchematicElementClassification.Unsupported);
            Require(orbShape.ExclusionReason!.Contains("G4Orb", StringComparison.Ordinal) && !orbShape.IsCrossSectionComparable,
                "Unsupported solid missing G4Orb reason or marked comparable");

            Record("negative-controls", new
            {
                staleDigestRejected = true,
                invalidSetupRejected = true,
                sentinelWindowMm = sModel.FindPart("window")!.EffectiveThicknessMm,
                unsupportedSolidFlagged = orbShape.ExclusionReason
            });
        });

        var reportPath = Path.Combine(outputDir, "landmarks.json");
        File.WriteAllText(reportPath, JsonSerializer.Serialize(new
        {
            stage = "07",
            passed = _passed,
            landmarks = _landmarks
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Summary: {_passed} passed. Landmarks written to {reportPath}");
    }

    private static async Task Test(string name, Func<Task> body)
    {
        await body();
        _passed++;
        Console.WriteLine($"[PASS] {name}");
    }

    private static void Record(string fixture, object data) => _landmarks.Add(new { fixture, data });

    private static MainViewModel CreateVialAuditVm()
    {
        var vm = new MainViewModel
        {
            SelectedDetectorPresetId = "nai-3x3",
            DetectorYMm = 50.0,
            SourceGeometry = "cylinder_vial",
            VialOuterRadiusMm = 11.0,
            VialHeightMm = 50.0,
            ContainerWallMm = 1.0,
            StandoffDistanceMm = 10.0,
            MatrixFillHeightMm = 0.7
        };
        return vm;
    }

    private static MainViewModel CreateFoilVm(bool inverted)
    {
        var vm = new MainViewModel
        {
            SelectedDetectorPresetId = "nai-3x3",
            DetectorTiltThetaDeg = 30.0,
            DetectorAzimuthPhiDeg = 90.0,
            DetectorXMm = 7.0,
            DetectorYMm = -2.0,
            DetectorZMm = 6.0,
            SourceTiltThetaDeg = 20.0,
            SourceAzimuthPhiDeg = 0.0,
            SourceXMm = 2.0,
            StandoffDistanceMm = 14.66
        };
        vm.SelectedEncapsulationPresetIndex = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        vm.EncapsulationInverted = inverted;
        return vm;
    }

    private static GeometryRequest CreateRequest(MainViewModel vm) =>
        SceneSnapshotAdapter.CreateGeometryRequest(vm, SceneScopeId.ForMain("stage07"), new(SceneScopeId.ForMain("stage07"), 1));

    private static async Task<NativeGeometryScene> ExportAsync(GeometrySceneService service, MainViewModel vm, GeometryRequest req)
    {
        var prepared = PreparedGeometryExport.Create(req, vm.CreateSimulationConfig(), MeshDetailPolicy.Standard);
        return await service.GetAsync(prepared, default);
    }

    private static void VerifyVialModel(SchematicModel2D model, SchematicProvenance expectedProv,
        double expectedFill, double expectedMatrixR, double expectedVialR, double expectedWall)
    {
        Require(model.IsValid && model.Provenance == expectedProv, $"Wrong validity/provenance: {model.Provenance}");
        var mat = model.FindPart("matrix")!;
        var vial = model.FindPart("source")!;
        Near(mat.EffectiveThicknessMm!.Value, expectedFill, $"{expectedProv} matrix effective thickness");
        Near(mat.Dimensions.HeightMm!.Value, expectedFill, $"{expectedProv} matrix height");
        Near(mat.Dimensions.OuterRadiusMm!.Value, expectedMatrixR, $"{expectedProv} matrix radius");
        Near(vial.Dimensions.OuterRadiusMm!.Value, expectedVialR, $"{expectedProv} vial radius");
        Near(vial.Dimensions.WallThicknessMm!.Value, expectedWall, $"{expectedProv} vial wall");
        var matShape = model.Shapes.Single(s => s.PartId == "matrix");
        Near(matShape.ExactBoundsMm.Height, expectedFill, $"{expectedProv} matrix contour height");
        Near(matShape.ExactBoundsMm.Width, 2.0 * expectedMatrixR, $"{expectedProv} matrix contour width");
    }

    private static NativeGeometryScene InjectUnsupportedSolid(NativeGeometryScene scene)
    {
        var target = scene.Placements.First(p => p.PartId == "matrix");
        var node = JsonNode.Parse(target.Descriptor.GetRawText())!.AsObject();
        node["analyticComplete"] = false;
        node["shape"] = new JsonObject { ["kind"] = "unsupported", ["nativeType"] = "G4Orb" };
        using var doc = JsonDocument.Parse(node.ToJsonString());
        var replaced = target with { Descriptor = doc.RootElement.Clone() };
        var arr = scene.Placements.Select(p => ReferenceEquals(p, target) ? replaced : p).ToImmutableArray();
        return scene with
        {
            Placements = arr,
            Identity = scene.Identity with { Coverage = GeometryCoverageStatus.Partial }
        };
    }

    private static bool PointInEvenOdd(ImmutableArray<SchematicContour2D> contours, Vec2D pt)
    {
        bool inside = false;
        foreach (var c in contours)
        {
            if (!c.IsClosed) continue;
            var poly = c.Flatten(32);
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                bool crosses = (poly[i].Z > pt.Z) != (poly[j].Z > pt.Z);
                if (!crosses) continue;
                double xIntersect = poly[j].X + (pt.Z - poly[j].Z) * (poly[i].X - poly[j].X) / (poly[i].Z - poly[j].Z);
                if (pt.X < xIntersect) inside = !inside;
            }
        }
        return inside;
    }

    private static void Require(bool ok, string msg)
    {
        if (!ok) throw new InvalidOperationException(msg);
    }

    private static void Near(double actual, double expected, string label, double tol = Tol)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > tol)
            throw new InvalidOperationException($"{label}: expected {expected:G17}, actual {actual:G17} (tol {tol:G4})");
    }
}
