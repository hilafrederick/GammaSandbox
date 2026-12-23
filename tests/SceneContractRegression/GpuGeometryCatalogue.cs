using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static partial class GpuViewportRegression
{
    private static void RunCatalogue(string output)
    {
        var vm = new MainViewModel();
        var view = new EventDisplay3DControl { DataContext = vm, IsPureGeometryPreview = true };
        var window = new Window { Title = "GammaSandbox geometry verification", Content = view };
        var text = new TextBlock();
        using var sub = ViewportSceneSubscription.Connect(window, view, new Border { Child = text }, text,
            vm, SceneScopeId.ForMain("stage05-catalogue"), threeDimensional: true)!;
        var completed = new List<string>();
        var failures = new List<string>();
        var selectedFixture = Environment.GetEnvironmentVariable("GS_STAGE05_FIXTURE");
        Show(window, 720, 500);
        try
        {
            foreach (var preset in MainViewModel.Presets)
                Fixture(preset.Id, () => vm.SelectedDetectorPresetId = preset.Id,
                    preset.Id.Contains("well", StringComparison.Ordinal) || preset.Id.Contains("hpge", StringComparison.Ordinal));
            Fixture("user-rectangular", () => { vm.SelectedDetectorPresetId = "czt-20"; vm.WidthMm += 5; }, true);
            Fixture("in-well-vial", () =>
            {
                vm.SelectedDetectorPresetId = "nai-well-3x3";
                vm.SourceGeometry = "cylinder_vial";
                vm.SourceInWell = true;
                vm.ContainerWallMm = 1;
                vm.VialOuterRadiusMm = 8.3;
                vm.VialHeightMm = 26;
                vm.StandoffDistanceMm = 1.5;
                vm.VialFillVolumeMl = .22;
            }, true);
            Fixture("marinelli", () =>
            {
                vm.SelectedDetectorPresetId = "nai-3x3";
                vm.SourceInWell = false;
                vm.SourceGeometry = "marinelli";
                vm.StandoffDistanceMm = 2;
                vm.MarinelliOuterRadiusMm = 70;
                vm.MarinelliTotalHeightMm = 82;
                vm.MarinelliWellDepthMm = 47;
                vm.MarinelliVolumeMl = 400;
            }, true);
            Fixture("type-m", () => SetFoil(vm, inverted: false), true, CheckFoil);
            Fixture("type-m-inverted", () => SetFoil(vm, inverted: true), true, CheckFoil);
            Fixture("capsule", () =>
            {
                SetFoil(vm, inverted: false);
                vm.SelectedEncapsulationPresetIndex = 1;
            }, true);
            Fixture("shield", () =>
            {
                SetFixture(vm);
                vm.DetectorYMm = 0;
                vm.SelectedEncapsulationPresetIndex = 0;
                vm.ShieldEnclosureMode = "graded_cave";
            }, true, CheckInside);
            Fixture("room-thin-al", () =>
            {
                vm.ShieldEnclosureMode = "none";
                vm.SurroundingsMode = "counting_room";
                vm.EnvironmentCustomObjects.Add(new()
                {
                    Id = "thin-al", Name = "25.4 µm Al", Shape = "box", MaterialId = "G4_Al",
                    SizeXMm = 80, SizeYMm = 90, SizeZMm = 0.0254, ZMm = 185
                });
            }, true, (_, scene) =>
            {
                var foil = scene.Placements.Single(p => p.PartId == "object/thin-al");
                Near(foil.LocalBounds.SizeMm.Z, .0254, "aluminium foil thickness");
                Require(scene.Placements.Count(p => p.PartId == "room") == 6 && scene.Placements.Any(p => p.PartId == "bench"), "Room walls, floor, ceiling or bench missing");
            });
            Fixture("custom-shapes", () =>
            {
                vm.SurroundingsMode = "open_atmosphere";
                vm.EnvironmentCustomObjects.Clear();
                foreach (var obj in new EnvironmentCustomObject[]
                {
                    new() { Id = "cylinder", Shape = "cylinder", RadiusMm = 12, HeightMm = 30, ZMm = 140 },
                    new() { Id = "tube", Shape = "tube", InnerRadiusMm = 12, OuterRadiusMm = 21, HeightMm = 34,
                        StartPhiDeg = 30, DeltaPhiDeg = 200, XMm = 90, RotXDeg = 15 },
                    new() { Id = "cone", Shape = "cone", InnerRadiusBottomMm = 4, OuterRadiusBottomMm = 15,
                        InnerRadiusTopMm = 6, OuterRadiusTopMm = 22, HeightMm = 40, YMm = 103, RotYDeg = 20 },
                    new() { Id = "sphere", Shape = "sphere", InnerRadiusMm = 12, OuterRadiusMm = 20, YMm = -97, StartPhiDeg = 15, DeltaPhiDeg = 280 },
                    new() { Id = "box", Shape = "box", SizeXMm = 30, SizeYMm = 40, SizeZMm = 40, XMm = -110, RotZDeg = 27 },
                    new() { Id = "open", Shape = "hollow_box", OuterSizeXMm = 58, OuterSizeYMm = 48, OuterSizeZMm = 52,
                        WallThicknessMm = 4, OpenEnds = "z_ends", XMm = -94, YMm = -90 },
                    new() { Id = "closed", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 42, OuterSizeZMm = 44,
                        WallThicknessMm = 4, OpenEnds = "none", XMm = 95, YMm = -96 },
                    new() { Id = "intersect", Shape = "box", SizeXMm = 28, SizeYMm = 32, SizeZMm = 40, XMm = -120, RotZDeg = -16 }
                }) vm.EnvironmentCustomObjects.Add(obj);
            }, true, CheckCustom);
            Fixture("style-and-depth", () =>
            {
                vm.EnvironmentCustomObjects.Clear();
                SetFixture(vm);
                vm.DetectorYMm = 0;
                vm.DetectorTiltThetaDeg = vm.DetectorAzimuthPhiDeg = 0;
                vm.SourceTiltThetaDeg = vm.SourceAzimuthPhiDeg = 0;
            }, true, CheckStylesAndDepth);
        }
        finally { window.Close(); Pump(250); }
        Console.WriteLine($"Catalogue: {completed.Count} passed, {failures.Count} failed. {string.Join(", ", completed)}");
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Require(completed.Count > 0, $"Unknown catalogue fixture {selectedFixture}");

        void Fixture(string name, Action setup, bool details, Action<string, NativeGeometryScene>? verify = null)
        {
            if (selectedFixture is not null && selectedFixture != name) return;
            try
            {
                var previous = sub.Current?.Revision;
                setup();
                Until(() => sub.Current is { } update && update.Revision != previous &&
                    (update.Status.State is SceneTrustState.NativePreview or SceneTrustState.Partial or SceneTrustState.Failed or SceneTrustState.Invalid), name + " native package");
                var ready = sub.Current!;
                Require(ready.NativeScene is not null && ready.Status.State == SceneTrustState.NativePreview,
                    $"{name}: {ready.Status.Reason} / {ready.NativeScene?.Warnings}");
                var scene = ready.NativeScene!;
                Require(view.GpuFallbackReason is null, $"{name}: {view.GpuFallbackReason}");
                Until(() => view.IsNativeGpuVisible, name + " GPU frame");
                string folder = Path.Combine(output, name);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "landmarks.json"), JsonSerializer.Serialize(new
                {
                    scene.Identity, scene.EmissionRegions, scene.Warnings,
                    Placements = scene.Placements.Select(p => new { p.Id, p.PartId, p.MeshId, Display = NativeGeometryAppearance.Classify(p).ToString(), p.Descriptor })
                }, new JsonSerializerOptions { WriteIndented = true }));

                view.ResetView();
                view.IsOrthographic = false;
                view.GpuStyle = NativeGeometryStyle.Lit;
                var frame = Capture(view.GpuSurface!, folder, "lit");
                Require(frame.Info.Triangles > 0 && frame.Info.ContourEdges > 0, name + " drew no geometry or contours");
                CaptureClassic(folder, "classic-lit-camera");
                if (details)
                {
                    view.IsOrthographic = true;
                    view.SetTopView();
                    ViewScientific(folder, "top");
                    view.SetBottomView();
                    ViewScientific(folder, "bottom");
                    view.SetFrontView();
                    ViewScientific(folder, "grazing");
                    CaptureClassic(folder, "classic-grazing");
                }
                if (name.Contains("well", StringComparison.Ordinal)) CheckOpening(scene, fromTop: true);
                if (name is "hpge-bulletized" or "hpge-large-coaxial") CheckOpening(scene, fromTop: false);
                verify?.Invoke(folder, scene);
                completed.Add(name);
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
                Console.Error.WriteLine($"FAIL {name}: {ex}");
            }
        }

        void ViewScientific(string folder, string name)
        {
            view.GpuStyle = NativeGeometryStyle.Scientific;
            Capture(view.GpuSurface!, folder, name);
        }

        void CaptureClassic(string folder, string name)
        {
            var scene = sub.Current;
            view.SetGpuScene(null);
            double scale = window.RenderScaling;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(view.Bounds.Width * scale),
                (int)(view.Bounds.Height * scale)), new Vector(96 * scale, 96 * scale));
            bitmap.Render(view);
            bitmap.Save(Path.Combine(folder, name + ".png"));
            view.SetGpuScene(scene);
            Until(() => view.IsNativeGpuVisible, "restore fresh GPU frame");
        }

        void CheckFoil(string folder, NativeGeometryScene scene)
        {
            var layers = scene.Placements.Where(p => p.PartId.StartsWith("foil/")).ToArray();
            Require(layers.Length == 4 && scene.Placements.All(p => p.PartId != "active"), "Foil layer or active-solid count");
            Near(layers.Sum(p => p.LocalBounds.SizeMm.Z), 0.3698, "foil thickness");
            var marker = scene.EmissionRegions.EnumerateArray().Single();
            Near(marker.GetProperty("heightMm").GetDouble(), 0, "foil marker thickness");
            var markerCenter = marker.GetProperty("centerMm").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var env = scene.Placements.Single(p => p.Descriptor.GetProperty("name").GetString() == "FoilDisk_Envelope_Phys");
            var normal = env.WorldTransform.TransformDirection(Vec3D.UnitZ);
            var actual = new Vec3D(markerCenter[0], markerCenter[1], markerCenter[2]);
            Near((actual - env.WorldTransform.TranslationMm).Dot(normal) + .3698 / 2, .2794, "local emission-plane registration");
            var layerInk = new[] { Color.FromRgb(169, 180, 195), Color.FromRgb(223, 145, 54),
                Color.FromRgb(105, 162, 190), Color.FromRgb(89, 182, 128) };
            view.ShowCrystal = view.ShowHousing = view.ShowGridFloor = false;
            view.IsOrthographic = true;
            foreach (int side in new[] { 1, -1 })
            {
                if (side > 0) view.SetTopView(); else view.SetBottomView();
                var foil = Capture(view.GpuSurface!, folder, side > 0 ? "isolated-foil-top" : "isolated-foil-bottom");
                double ppm = foil.Info.Height / (SpanAtUnitDistance * view.CameraDistance);
                var center = env.WorldTransform.TranslationMm;
                int x = (int)Math.Round(foil.Info.Width / 2.0 + (center.X + 6) * ppm);
                int y = (int)Math.Round(foil.Info.Height / 2.0 - side * center.Y * ppm);
                var order = side * normal.Z > 0 ? layerInk.Reverse() : layerInk.AsEnumerable();
                const double alpha = 144.0 / 255;
                var expected = order.Aggregate((R: 0d, G: 0d, B: 0d), (a, b) =>
                    (a.R * (1 - alpha) + b.R * alpha, a.G * (1 - alpha) + b.G * alpha, a.B * (1 - alpha) + b.B * alpha));
                var observed = Pixel(foil, x, y);
                Require(Math.Abs(expected.R - observed.R) <= 2 && Math.Abs(expected.G - observed.G) <= 2 && Math.Abs(expected.B - observed.B) <= 2,
                    $"Foil pixel {observed} differs from ordered blend {expected} on side {side}");
                int markerX = (int)Math.Round(foil.Info.Width / 2.0 + actual.X * ppm);
                int markerY = (int)Math.Round(foil.Info.Height / 2.0 - side * actual.Y * ppm);
                var ink = vm.ColorSettings.SourceActiveColor;
                Require(Enumerable.Range(markerY - 3, 7).Any(py => Enumerable.Range(markerX - 3, 7)
                    .Any(px => IsColor(foil, px, py, ink.R, ink.G, ink.B))), $"Emission marker missed its projected center on side {side}");
                Console.WriteLine($"Foil side {side}: RGB {observed}, expected ordered blend ({expected.R:F1}, {expected.G:F1}, {expected.B:F1}).");
            }
            view.ShowCrystal = view.ShowHousing = view.ShowGridFloor = true;
            view.IsOrthographic = false;
            view.ResetView();
            int uploads = view.GpuSurface!.UploadCount;
            var metrics = GeometrySceneService.Shared.Metrics;
            for (int i = 0; i < 8; i++)
            {
                Drag(window, view, new Point(200, 200), new Point(200 + 2 * Math.PI / (8 * .012), 200), left: true);
                ViewScientific(folder, $"orbit-{i}");
            }
            Require(view.GpuSurface.UploadCount == uploads && GeometrySceneService.Shared.Metrics == metrics, "Foil orbit rebuilt geometry");
            Console.WriteLine($"PASS 4 physical foil layers and resolved zero-thickness marker at {actual}; full orbit with no export or upload.");
        }

        void CheckInside(string folder, NativeGeometryScene scene)
        {
            var shieldParts = scene.Placements.Select(NativeGeometryAppearance.Classify).ToArray();
            Require(shieldParts.Contains(NativeDisplayPart.Lead) && shieldParts.Contains(NativeDisplayPart.Tin) && shieldParts.Contains(NativeDisplayPart.Copper),
                "Missing native Pb/Sn/Cu shield layers");
            view.IsOrthographic = false;
            view.SetFrontView();
            Wheel(window, view, 30);
            Require(view.CameraDistance == 30, "Camera did not reach inside shell");
            ViewScientific(folder, "inside-detector");
            Wheel(window, view, -6);
            double cavity = scene.Placements.Single(p => p.PartId == "native/CuLiner_Barrel_Phys")
                .Descriptor.GetProperty("shape").GetProperty("innerRadiusMm").GetDouble();
            Require(view.CameraDistance > 40 && view.CameraDistance < cavity, "Camera missed the clear space between detector and copper liner");
            ViewScientific(folder, "inside-shield");
            Console.WriteLine($"PASS camera at 30 mm inside the detector and {view.CameraDistance:F2} mm between detector and liner at R={cavity:F2} mm.");
        }

        void CheckCustom(string folder, NativeGeometryScene scene)
        {
            var objects = scene.Placements.Where(p => p.PartId.StartsWith("object/")).ToArray();
            Require(objects.Length == 8 && vm.GetGeometryWarningSummary().OverlappingCustomObjects.Count == 2, "Custom object or overlap count");
            var tube = objects.Single(p => p.PartId == "object/tube");
            Near(tube.WorldTransform.TranslationMm.X, 90, "off-axis world X");
            var mesh = scene.Meshes.Single(m => m.Id == objects.Single(p => p.PartId == "object/box").MeshId);
            var edges = NativeGeometryEdges.Build(scene, mesh);
            Require(edges.Length == 12 && edges.All(edge => edge.Feature == 1), "Box contains a triangulation diagonal or missing crease");
            view.ResetView();
            var surface = view.GpuSurface!;
            var original = Capture(surface, folder, "objects-unfiltered");
            Until(() => view.LastWarningBadgeBounds.Width > 0, "custom overlap warning in GPU preview HUD");
            Require(Count(original, 211, 60, 60) > 20 || Enumerable.Range(0, original.Pixels.Length / 4).Count(i =>
                original.Pixels[i * 4] > 140 && original.Pixels[i * 4 + 1] < 90 && original.Pixels[i * 4 + 2] < 90) > 20,
                "Overlap warning red was not visible in the GL frame");
            var metrics = GeometrySceneService.Shared.Metrics;
            int uploads = surface.UploadCount;
            view.ObjectFilter = new ObjectPreview("tube", ImmutableHashSet.Create("box", "sphere"));
            var filtered = Capture(surface, folder, "objects-filtered");
            Require(filtered.Info.Triangles < original.Info.Triangles && !original.Pixels.SequenceEqual(filtered.Pixels), "Object filter did not remove meshes");
            view.ObjectFilter = ObjectPreview.Default;
            var angles = new List<byte[]>();
            for (int i = 0; i < 8; i++)
            {
                Drag(window, view, new Point(200, 200), new Point(200 + 2 * Math.PI / (8 * .012), 200), left: true);
                angles.Add(Capture(surface, folder, $"world-orbit-{i}").Pixels);
            }
            Require(!angles[0].SequenceEqual(angles[4]), "Custom objects did not render from opposite orbit angles");
            Require(surface.UploadCount == uploads && GeometrySceneService.Shared.Metrics == metrics, "Object filters or orbit uploaded or exported geometry");
            view.GpuStyle = NativeGeometryStyle.Wireframe;
            var wire = Capture(surface, folder, "wireframe");
            Require(wire.Info.Triangles == 0 && wire.Info.ContourEdges > 0, "Wireframe contains a filled surface or no edges");
            Console.WriteLine("PASS eight custom placements, rotated partial sectors, overlapping objects, object filters and 12 welded box edges.");
        }

        void CheckStylesAndDepth(string folder, NativeGeometryScene scene)
        {
            var surface = view.GpuSurface!;
            var metrics = GeometrySceneService.Shared.Metrics;
            int uploads = surface.UploadCount;
            view.ResetView();
            view.GpuStyle = NativeGeometryStyle.Lit;
            var lit = Capture(surface, folder, "same-camera-lit");
            view.GpuStyle = NativeGeometryStyle.Scientific;
            var scientific = Capture(surface, folder, "same-camera-scientific");
            view.GpuStyle = NativeGeometryStyle.Wireframe;
            var wire = Capture(surface, folder, "same-camera-wireframe");
            Require(!lit.Pixels.SequenceEqual(scientific.Pixels) && wire.Info.Triangles == 0 && wire.Info.ContourEdges > 0,
                "Appearance modes did not change the rendering");
            view.GpuStyle = NativeGeometryStyle.Scientific;
            foreach (var theme in Enum.GetValues<DisplayThemePreset>().Where(p => p != DisplayThemePreset.Custom))
            {
                vm.ColorSettings.ApplyPreset(theme);
                var themed = Capture(surface, folder, $"theme-{theme}");
                var bg = vm.ColorSettings.RenderGeometryColor(vm.ColorSettings.BackgroundColor);
                Require(IsColor(themed, 0, 0, bg.R, bg.G, bg.B), $"Background mismatch for {theme}");
            }
            var original = vm.ColorSettings.Clone();
            var before = Capture(surface, folder, "palette-before");
            vm.ColorSettings.CrystalColor = Colors.Magenta;
            var custom = Capture(surface, folder, "palette-custom-preview");
            vm.ColorSettings = original;
            var restored = Capture(surface, folder, "palette-restored");
            Require(!custom.Pixels.SequenceEqual(before.Pixels) && restored.Pixels.SequenceEqual(before.Pixels), "Palette preview/restore changed the wrong state");
            Require(surface.UploadCount == uploads && GeometrySceneService.Shared.Metrics == metrics, "Style or palette change uploaded or exported geometry");

            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            view.IsOrthographic = true;
            view.SetFrontView();
            view.ShowGridFloor = false;
            var z = scene.Placements.Single(p => p.PartId == "matrix").WorldBounds.CenterMm.Z;
            NativeGeometryVerificationPath[] paths =
            [
                new(new(-70, 0, 0), new(70, 0, 0), Colors.White),
                new(new(-30, 0, z), new(30, 0, z), Colors.Yellow)
            ];
            var depth = Capture(surface, folder, "synthetic-paths", paths);
            Require(Count(depth, 255, 255, 255) > 20 && Count(depth, 255, 255, 0) > 20, "Synthetic path endpoints disappeared");
            double ppm = depth.Info.Height / (SpanAtUnitDistance * view.CameraDistance);
            int centerX = depth.Info.Width / 2;
            int matrixY = (int)(depth.Info.Height / 2 - (z - 24.7) * ppm);
            Require(!Enumerable.Range(matrixY - 2, 5).Any(y => IsColor(depth, centerX, y, 255, 255, 0)), "Opaque matrix failed to occlude synthetic path");
            int crystalY = (int)(depth.Info.Height / 2 + 24.7 * ppm);
            Require(!Enumerable.Range(crystalY - 2, 5).Any(y => IsColor(depth, centerX, y, 255, 255, 255)), "Translucent front surface failed to tint synthetic path");
            view.ShowGridFloor = true;

            var ready = sub.Current!;
            var index = scene.Placements.IndexOf(scene.Placements.First(p => p.PartId == "crystal"));
            var unsupported = scene with { Placements = scene.Placements.SetItem(index, scene.Placements[index] with { PartId = "native/Stage05NegativeControl" }) };
            view.SetGpuScene(ready with { NativeScene = unsupported });
            Require(!view.IsNativeGpuVisible &&
                view.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable &&
                view.GpuFallbackReason?.Contains("Stage05NegativeControl") == true &&
                text.Text!.Contains("unavailable", StringComparison.OrdinalIgnoreCase), "Unsupported part was silently dropped");
            view.SetGpuScene(ready);
            Until(() => view.IsNativeGpuVisible, "valid scene after unsupported part");
            Console.WriteLine("PASS matched appearance modes, all themes, palette restore without upload, synthetic depth ordering and unsupported-ID fallback.");
        }
    }

    private static void CheckOpening(NativeGeometryScene scene, bool fromTop)
    {
        var crystal = scene.Placements.Single(p => p.PartId == "crystal");
        var mesh = scene.Meshes.Single(m => m.Id == crystal.MeshId);
        var positions = MemoryMarshal.Cast<byte, float>(scene.Read(mesh.Vertices));
        var indices = MemoryMarshal.Cast<byte, uint>(scene.Read(mesh.Triangles));
        double axisHit = AxialHit(positions, indices, .23, .19, fromTop);
        double rimHit = AxialHit(positions, indices, crystal.LocalBounds.MaxMm.X * .72, .19, fromTop);
        double cap = fromTop ? crystal.LocalBounds.MaxMm.Z : crystal.LocalBounds.MinMm.Z;
        Require(Math.Abs(rimHit - cap) < .01 && double.IsFinite(axisHit) && Math.Abs(rimHit - axisHit) > 2,
            $"Missing true {(fromTop ? "well" : "rear bore")} in {crystal.Id}: cap {cap:F3}, axis {axisHit:F3}, rim {rimHit:F3}");
        Console.WriteLine($"PASS {(fromTop ? "well" : "rear bore")} mesh opening: axis Z={axisHit:F4} mm, annulus Z={rimHit:F4} mm.");
    }

    private static double AxialHit(ReadOnlySpan<float> vertices, ReadOnlySpan<uint> triangles, double x, double y, bool fromTop)
    {
        double hit = fromTop ? double.NegativeInfinity : double.PositiveInfinity;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = 6 * (int)triangles[i], b = 6 * (int)triangles[i + 1], c = 6 * (int)triangles[i + 2];
            double bx = vertices[b] - vertices[a], by = vertices[b + 1] - vertices[a + 1];
            double cx = vertices[c] - vertices[a], cy = vertices[c + 1] - vertices[a + 1];
            double det = bx * cy - by * cx;
            if (Math.Abs(det) < 1e-10) continue;
            double dx = x - vertices[a], dy = y - vertices[a + 1];
            double u = (dx * cy - dy * cx) / det, v = (bx * dy - by * dx) / det;
            if (u < 0 || v < 0 || u + v > 1) continue;
            double z = vertices[a + 2] + u * (vertices[b + 2] - vertices[a + 2]) + v * (vertices[c + 2] - vertices[a + 2]);
            hit = fromTop ? Math.Max(z, hit) : Math.Min(z, hit);
        }
        return hit;
    }

    private static void SetFoil(MainViewModel vm, bool inverted)
    {
        vm.SelectedDetectorPresetId = "nai-3x3";
        vm.SourceInWell = false;
        vm.SourceGeometry = "point_disk";
        vm.SelectedEncapsulationPresetIndex = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        vm.EncapsulationInverted = inverted;
        vm.DetectorTiltThetaDeg = 19;
        vm.DetectorAzimuthPhiDeg = 29;
        vm.SourceTiltThetaDeg = 11;
        vm.SourceAzimuthPhiDeg = -13;
        vm.StandoffDistanceMm = 14.66;
    }
}
