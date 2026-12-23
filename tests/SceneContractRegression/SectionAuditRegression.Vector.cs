using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using SkiaSharp;

namespace SceneContractRegression;

internal static partial class SectionAuditRegression
{
    public static void RunVectorGui(string exporter, string output)
    {
        exporter = Path.GetFullPath(exporter);
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        Environment.SetEnvironmentVariable("GS_GEOMETRY_EXPORTER", exporter);
        Environment.SetEnvironmentVariable("GS_3D_BACKEND", "software");
        Environment.SetEnvironmentVariable("GS_SCENE_PROVIDER_3D", "0");
        GpuViewportPreference.Configure(AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()).SetupWithoutStarting();

        var svc = new GeometrySceneService(new GeometryExporterProcess(exporter));
        var comparisons = new List<object>();

        var vial = CreateVialAuditVm();
        var well = new MainViewModel
        {
            SelectedDetectorPresetId = "nai-well-3x3", SourceGeometry = "cylinder_vial", SourceInWell = true,
            VialOuterRadiusMm = 8, VialHeightMm = 30, MatrixFillHeightMm = .10, StandoffDistanceMm = 2
        };
        var coaxial = new MainViewModel { SelectedDetectorPresetId = "hpge-bulletized", SelectedEnvironmentPresetIndex = 1 };
        var rectangular = new MainViewModel { SelectedDetectorPresetId = "czt-15" };
        Require(rectangular.IsRectangular, "Rectangular fixture did not select a rectangular detector");
        var foil = new MainViewModel { SelectedDetectorPresetId = "nai-3x3", EncapsulationInverted = true };
        foil.SelectedEncapsulationPresetIndex = foil.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        foil.EncapsulationInverted = true;
        var marinelli = new MainViewModel { SourceGeometry = "marinelli", MatrixFillHeightMm = .70, ContainerWallMm = 2 };
        var room = new MainViewModel { SelectedEnvironmentPresetIndex = 2, EnvironmentRoomDistanceM = 30, EnvironmentCeilingHeightM = 12 };
        room.EnvironmentCustomObjects.Add(new()
        {
            Id = "thin-al", Name = "Thin Al foil", Shape = "box", SizeXMm = 60, SizeYMm = 60, SizeZMm = .0254,
            ZMm = 140, MaterialId = "G4_Al"
        });
        room.EnvironmentCustomObjects.Add(new()
        {
            Id = "hollow", Name = "Hollow box", Shape = "hollow_box",
            OuterSizeXMm = 40, OuterSizeYMm = 40, OuterSizeZMm = 40, WallThicknessMm = 4, OpenEnds = "none", XMm = 140, ZMm = 140
        });
        room.EnvironmentCustomObjects.Add(new()
        {
            Id = "projected", Name = "Offset sphere", Shape = "sphere",
            OuterRadiusMm = 20, InnerRadiusMm = 10, XMm = -140, YMm = 60, ZMm = 140
        });
        var roomWithoutOverlap = new MainViewModel { SurroundingsMode = "counting_room" };

        var dimensions = new Size(780, 580);
        foreach (var (name, vm, partId, plane) in new[]
        {
            ("nai-vial", vial, "matrix", SectionPlaneSpec.DefaultDetectorXZ),
            ("well-in-well", well, "well", SectionPlaneSpec.DefaultDetectorXZ),
            ("hpge-shield", coaxial, "crystal", SectionPlaneSpec.DefaultDetectorXZ),
            ("rectangular", rectangular, "crystal", SectionPlaneSpec.DefaultDetectorXZ),
            ("type-m-inverted", foil, "foil/G4_Al", SectionPlaneSpec.DefaultDetectorXZ),
            ("marinelli", marinelli, "matrix", SectionPlaneSpec.DefaultDetectorXZ),
            ("room-custom", room, "object/hollow", SectionPlaneSpec.DefaultDetectorXZ)
        })
        {
            vm.ColorSettings.Preset = DisplayThemePreset.LightPublication;
            var request = CreateRequest(vm);
            var scene = ExportAsync(svc, vm, request, MeshDetailPolicy.Standard).GetAwaiter().GetResult();
            var update = new GeometrySceneUpdate(request.Revision, request, scene, scene.Status);
            var view = new DetectorSchematicControl { DataContext = vm, Interactive = true };
            var overlay = new SchematicMeshOverlayControl { IsHitTestVisible = false };
            using var comparison = new SchematicMeshOverlayController();
            overlay.Connect(view, comparison);
            var root = new Panel { Children = { view, overlay } };
            view.SetVectorRenderer(false);
            view.SelectPart(partId);
            var classic = view.Parts!.Find(partId);
            if (name == "room-custom") view.Fit(SchematicFit.All);
            CaptureVector(root, dimensions);
            Require(view.TryGetProjection(out var camera), name + " Classic camera");
            CaptureVector(root, dimensions, Path.Combine(output, name + "-classic.png"));

            view.SetVectorRenderer(true);
            view.SetSchematicScene(update);
            view.SetVectorPlane(plane);
            MatchCamera(view, root, dimensions, camera);
            CaptureVector(root, dimensions, Path.Combine(output, name + "-vector.png"));
            Require(view.TryGetProjection(out var shared), name + " vector camera");
            Near(shared.Scale, camera.Scale, 1e-9, name + " scale");
            Near(shared.Cx, camera.Cx, 1e-7, name + " horizontal registration");
            Near(shared.Cy, camera.Cy, 1e-7, name + " vertical registration");
            var model = view.VectorModel!;
            Require(model.Provenance == SchematicProvenance.NativeConstructed &&
                model.FindPart(partId) is not null, name + " missing constructed Parts");
            var selected = view.Parts!.Find(partId)!;
            if (name == "nai-vial") Near(selected.Region.Height, .70, 1e-6, "rendered vial section");
            if (name == "type-m-inverted") Near(model.FindPart("active")!.DistanceFromSourceFrontMm!.Value, .0904, 1e-6, "inverted emission");
            if (name == "room-custom") Require(model.FindPart("object/projected")?.ProjectionTag is not null,
                "offset object was not labelled as a projection");

            comparison.SetSceneUpdate(update);
            comparison.SetEnabled(true);
            Until(() => !comparison.CurrentState.IsSlicing && comparison.CurrentState.Comparison is not null, name + " overlay");
            var report = comparison.CurrentState.Comparison!;
            Require(report.ApplicableCount > 0 && report.AllApplicablePassed, name + " " + FormatFails(report));
            CaptureVector(root, dimensions, Path.Combine(output, name + "-mesh.png"));
            Require(overlay.LastDrawnSegmentCount > 0, name + " did not draw native contours");
            overlay.Detach();
            comparisons.Add(new
            {
                name, classicDimensions = classic?.Dimensions, vectorDimensions = selected.Dimensions,
                scale = shared.Scale, scene.Identity.PhysicalDigest, report.ApplicableCount, report.PassedCount, report.SkippedCount,
                meshRows = report.Rows.Select(r => new { r.PartId, r.Status, r.PlanarEdgeErrorMm, r.CurvedChordErrorMm })
            });
            Console.WriteLine($"[PASS] {name}, matched camera and {report.PassedCount}/{report.ApplicableCount} native rows");
        }

        // A fill and its outline should preserve the physical hole even when
        // model-space clipping removes most of the parent from the viewport.
        var hollowRequest = CreateRequest(room);
        var hollowModel = SchematicModelBuilder.Build(null, hollowRequest);
        var hollow = hollowModel.Shapes.Single(s => s.PartId == "object/hollow");
        var hollowCamera = new DetectorSchematicControl.SchematicProjectionSnapshot(
            -140 * 20 + 220, 140 * 20 + 260, 20, 1, 0, 0, 0, new Size(440, 520));
        Point centre = hollowCamera.WorldToScreen(140, 140);
        var cutout = SchematicVectorGeometry.Build(hollow, hollowCamera);
        Require(cutout?.Fill is not null && !cutout.Fill.FillContains(centre), "Hollow box cavity was filled");
        var plugged = hollow with { Contours = [.. hollow.Contours.Where(c => !c.IsHole)] };
        Require(SchematicVectorGeometry.Build(plugged, hollowCamera)?.Fill?.FillContains(centre) == true,
            "The image-space hollow box probe did not detect a substituted solid");

        var main = new MainWindow();
        var live = (MainViewModel)main.DataContext!;
        live.SourceGeometry = vial.SourceGeometry;
        live.VialOuterRadiusMm = vial.VialOuterRadiusMm;
        live.VialHeightMm = vial.VialHeightMm;
        live.ContainerWallMm = vial.ContainerWallMm;
        live.VialFillVolumeMl = vial.VialFillVolumeMl;
        live.DetectorYMm = 50;
        try
        {
            Show(main, 1400, 880);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 2;
            var view = Find<DetectorSchematicControl>(main, "DetectorSchematic");
            Find<ToggleButton>(main, "VectorSchematicToggle").IsChecked = true;
            var ctrl = main.MeshOverlay2D;
            Find<ToggleButton>(main, "CompareMesh2DToggle").IsChecked = true;
            Until(() => view.VectorModel?.Provenance == SchematicProvenance.NativeConstructed &&
                ctrl.CurrentState is { IsSlicing: false, Comparison: not null }, "main native vector and mesh");
            int exports = GeometrySceneService.Shared.Metrics.Exports;
            Capture(main, output, "main-vial-normal");
            CheckVectorPointer(main, view);
            view.ResetView();
            live.ColorSettings.CrystalColorHex = "#3D8AC7";
            view.SelectPart("matrix");
            view.Fit(SchematicFit.Selected);
            Capture(main, output, "main-vial-fit");
            CheckVectorBurst(view, () => Capture(main, output, "main-vial-5000x"), "matrix");
            var cut = new SectionPlaneSpec(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0);
            Require(ctrl.TrySetPlane(cut, out _), "Failed to request World Y=0");
            Until(() => ctrl.CurrentState.DetectorSlice?.IsEmptyCut == true && !ctrl.CurrentState.IsSlicing, "empty native cut");
            Capture(main, output, "main-world-y0-empty");
            Require(!view.VectorCanDrawPart("crystal") &&
                view.VectorModel?.FindPart("crystal")?.Dimensions.OuterRadiusMm == 38.1,
                "World Y=0 should miss the crystal without changing physical Parts");
            foreach (double y in new[] { 25.0, 50.0 })
            {
                Require(ctrl.TrySetPlane(cut with { SignedOffsetMm = y }, out _), "Failed to request registered cut");
                Until(() => ctrl.CurrentState is { IsSlicing: false, Comparison: not null }, "registered native cut");
                double expected = 2 * Math.Sqrt(38.1 * 38.1 - (50 - y) * (50 - y));
                Near(view.VectorModel!.Shapes.First(s => s.PartId == "crystal").ExactBoundsMm.Width, expected, 1e-6, "crystal chord");
                Capture(main, output, $"main-world-y{y:G}");
            }

            Require(GeometrySceneService.Shared.Metrics.Exports == exports, "Camera/plane changes started an export");
            ctrl.TrySetPlane(SectionPlaneSpec.DefaultDetectorXZ, out _);
            var draft = new ExperimentSetupDialog(live, SetupSection.Source);
            try
            {
                Show(draft, 1040, 620);
                var preview = Find<DetectorSchematicControl>(draft, "DialogSchematicPreview");
                if (!preview.IsEffectivelyVisible)
                {
                    Find<Button>(draft, "SwitchPaneButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(100);
                }
                Find<ToggleButton>(draft, "DraftVectorSchematicToggle").IsChecked = true;
                Find<ToggleButton>(draft, "DraftCompareMesh2DToggle").IsChecked = true;
                Until(() => preview.VectorModel?.Provenance == SchematicProvenance.NativeConstructed &&
                    draft.DraftMeshOverlay2D.CurrentState.Comparison is not null, "Setup native vector and mesh");
                Capture(draft, output, "setup-vial-normal");
                preview.SelectPart("matrix");
                preview.Fit(SchematicFit.Selected);
                Capture(draft, output, "setup-vial-fit");
                CheckVectorBurst(preview, () => Capture(draft, output, "setup-vial-5000x"), "matrix");
                Require(view.ZoomFactor != preview.ZoomFactor, "Setup unexpectedly shared the workspace camera");

                // Exercise real helper discovery failure without renaming the installed helper.
                var draftRequest = CreateRequest(draft.WorkingViewModel);
                var missingService = new GeometrySceneService(
                    new GeometryExporterProcess(Path.Combine(output, "missing-helper", "g4_geometry_export.exe")));
                GeometrySceneUpdate unavailable;
                try
                {
                    ExportAsync(missingService, draft.WorkingViewModel, draftRequest, MeshDetailPolicy.Standard)
                        .GetAwaiter().GetResult();
                    throw new InvalidOperationException("Missing helper unexpectedly exported geometry");
                }
                catch (GeometryExporterUnavailableException ex)
                {
                    unavailable = new(draftRequest.Revision, draftRequest, null,
                        new(SceneTrustState.Unavailable, SceneSourceKind.LocalPreview, ex.Message, []));
                }
                preview.SetSchematicScene(unavailable);
                draft.DraftMeshOverlay2D.SetSceneUpdate(unavailable);
                Capture(draft, output, "setup-offline-vial-5000x");
                Require(preview.VectorModel?.Provenance == SchematicProvenance.OfflineAnalytic &&
                    draft.DraftMeshOverlay2D.CurrentState.DetectorSlice is null, "Offline vector or stale contour handling failed");
                Near(preview.Parts!.Find("matrix")!.Region.Height, .70, 1e-6, "offline vial height");
                draft.WorkingViewModel.DetectorYMm = 24;
                Find<Button>(draft, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(live.DetectorYMm == 50 && !draft.IsCommitted, "Cancel committed draft geometry");
            }
            finally { draft.Close(); }

            Find<ToggleButton>(main, "VectorSchematicToggle").IsChecked = false;
            Require(!view.UseVectorRenderer && ctrl.IsEnabled && view.SelectedPart?.Id == "matrix", "Classic recovery changed layer or selection");
        }
        finally { main.Close(); Pump(80); }

        // A window full of a room wall at 5000x exercises bounded clipping and hatches.
        roomWithoutOverlap.EnvironmentRoomDistanceM = 30;
        roomWithoutOverlap.SelectedEncapsulationPresetIndex =
            roomWithoutOverlap.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        var micro = new DetectorSchematicControl { DataContext = roomWithoutOverlap };
        micro.SetVectorRenderer(true);
        var compact = new Size(440, 520);
        micro.Fit(SchematicFit.All);
        CaptureVector(micro, compact, Path.Combine(output, "compact-room-fit.png"));
        Require(micro.TryGetProjection(out var roomFit) && micro.ZoomFactor < .04, "Adaptive room fit reached the fixed minimum");
        var floor = micro.VectorModel!.Shapes.Where(s => s.PartId == "room").MinBy(s => s.ExactBoundsMm.Height)!;
        var floorCenter = floor.ExactBoundsMm.Center;
        micro.ZoomAt(roomFit.WorldToScreen(floorCenter.X, floorCenter.Z), 5000);
        CaptureVector(micro, compact, Path.Combine(output, "compact-room-5000x.png"));
        Require(micro.LastVectorHatchCount > 0 && micro.LastVectorHatchCount < 160, "Room hatching disappeared or was unbounded");
        int hatchCount = micro.LastVectorHatchCount;
        micro.SelectPart("foil/G4_Al");
        micro.Fit(SchematicFit.Selected);
        CaptureVector(micro, compact, Path.Combine(output, "compact-foil-fit.png"));
        CheckVectorBurst(micro, () => CaptureVector(micro, compact, Path.Combine(output, "compact-foil-5000x.png")),
            "foil/G4_Al");
        Require(micro.LastFoilCardBounds.Width > 0, "Micro-zoom removed the fixed-size foil readout");
        roomWithoutOverlap.ColorSettings.Preset = DisplayThemePreset.LightLaboratory;
        Require(roomWithoutOverlap.ColorSettings.IsMonochrome, "Expected the monochrome print palette");
        string monochromeFile = Path.Combine(output, "compact-foil-monochrome-5000x.png");
        CaptureVector(micro, compact, monochromeFile);
        using (var bitmap = SKBitmap.Decode(monochromeFile))
            Require(bitmap.Pixels.All(p => p.Red == p.Green && p.Green == p.Blue),
                "Monochrome schematic contains colored pixels");

        File.WriteAllText(Path.Combine(output, "family-comparison.json"),
            JsonSerializer.Serialize(comparisons, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("[PASS] Main and Setup vector and overlay, fractional bursts to 5000x, empty/registered cuts, offline, Cancel and Classic rollback");
        Console.WriteLine($"[PASS] Compact room-to-foil framing at 5000x, {hatchCount} visible room hatch lines");
        Console.WriteLine("[PASS] Monochrome foil frame contains only grayscale pixels");
    }

    private static void CheckVectorBurst(DetectorSchematicControl view, Action capture, string partId)
    {
        Require(view.TryGetProjection(out var initial), "Missing vector camera");
        var part = view.Parts!.Find(partId)!;
        Point anchor = initial.WorldToScreen(part.Region.Center.X, -part.Region.Bounds.Top);
        foreach (double multiplier in new[] { 1.15, 1.073, 2.44, .9, 1.25 })
            view.ZoomAt(anchor, view.ZoomFactor * multiplier);
        view.ZoomAt(anchor, 5000);
        capture();
        Require(view.TryGetProjection(out var last) && view.ZoomFactor == 5000, "Failed to reach 5000x");
        var after = last.WorldToScreen(part.Region.Center.X, -part.Region.Bounds.Top);
        Near(after.X, anchor.X, 1e-6, "burst anchor X");
        Near(after.Y, anchor.Y, 1e-6, "burst anchor Y");
    }

    private static void CheckVectorPointer(Window window, DetectorSchematicControl view)
    {
        Require(view.TryGetProjection(out var initial), "Pointer fixture lacks an initial projection");
        Point world = new(4, 16);
        Point anchor = initial.WorldToScreen(world.X, world.Y);
        Point RootPoint(Point p) => view.TranslatePoint(p, window)!.Value;
        using var pointer = new Avalonia.Input.Pointer(42, PointerType.Mouse, true);
        double zoom = view.ZoomFactor;
        foreach (double delta in new[] { .25, .5, -.125 })
            view.RaiseEvent(new PointerWheelEventArgs(view, pointer, window, RootPoint(anchor), 0,
                new PointerPointProperties(), KeyModifiers.None, new Vector(0, delta)));
        Near(view.ZoomFactor, zoom * Math.Pow(1.15, .625), 1e-12, "fractional wheel");
        Require(view.TryGetProjection(out var zoomed), "Fractional wheel lost projection");
        Near((zoomed.WorldToScreen(world.X, world.Y) - anchor).X, 0, 1e-6, "wheel anchor X");
        Near((zoomed.WorldToScreen(world.X, world.Y) - anchor).Y, 0, 1e-6, "wheel anchor Y");

        var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        var moving = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other);
        view.RaiseEvent(new PointerPressedEventArgs(view, pointer, window, RootPoint(anchor), 0,
            pressed, KeyModifiers.None, 1));
        Require(ReferenceEquals(pointer.Captured, view), "Schematic did not capture the pointer while panning");
        view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, window,
            RootPoint(anchor + new Point(21, -13)), 0, moving, KeyModifiers.None));
        Require(view.TryGetProjection(out var panned), "Panning lost projection");
        Near(panned.Cx - zoomed.Cx, 21, 1e-6, "pan X");
        Near(panned.Cy - zoomed.Cy, -13, 1e-6, "pan Y");
        pointer.Capture(null);
        view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, window,
            RootPoint(anchor + new Point(64, 19)), 0, moving, KeyModifiers.None));
        Require(view.TryGetProjection(out var released) && released == panned, "Capture loss left panning active");
    }

    private static void MatchCamera(DetectorSchematicControl view, Control root, Size size,
        DetectorSchematicControl.SchematicProjectionSnapshot target)
    {
        CaptureVector(root, size);
        Require(view.TryGetProjection(out var current), "No vector projection after layout");
        view.ZoomAt(new Point(size.Width / 2, size.Height / 2), target.Scale / current.BaseScale);
        CaptureVector(root, size);
        Require(view.TryGetProjection(out current), "No vector projection after zoom");
        // Match the physical origin for the reference images without changing the production camera API.
        var field = typeof(DetectorSchematicControl).GetField("_panOffset", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pan = (Point)field.GetValue(view)!;
        field.SetValue(view, new Point(pan.X + target.Cx - current.Cx, pan.Y + target.Cy - current.Cy));
    }

    private static void CaptureVector(Control view, Size size, string? file = null)
    {
        view.Measure(size);
        view.Arrange(new Rect(size));
        using var image = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        image.Render(view);
        if (file is not null) image.Save(file);
    }
}
