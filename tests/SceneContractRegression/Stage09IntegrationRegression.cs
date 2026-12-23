using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using SkiaSharp;
using Vector = Avalonia.Vector;

namespace SceneContractRegression;

internal static class Stage09IntegrationRegression
{
    public static void Run(string exporter, string worker, string output, bool qualification = false)
    {
        exporter = Path.GetFullPath(exporter);
        worker = Path.GetFullPath(worker);
        Directory.CreateDirectory(output);
        string prefsPath = Path.Combine(output, "prefs", "viewport_preferences.json");
        Environment.SetEnvironmentVariable(ViewportPreferencesService.EnvPreferencesPath, prefsPath);
        Environment.SetEnvironmentVariable("GS_GEOMETRY_EXPORTER", exporter);
        Environment.SetEnvironmentVariable("GS_3D_BACKEND", "software");
        Environment.SetEnvironmentVariable("GS_2D_BACKEND", "classic");

        // Ensure local config dir exists in test output so WindowSettingsService doesn't touch user profile.
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));

        Console.WriteLine("=== GammaSandbox Stage 09 Integration Regression ===");

        // 1. Preferences, tolerant JSON, startup-safe recovery & experiment isolation (pre-UI).
        TestPreferencesAndRecovery(prefsPath);

        // Initialize Avalonia once in Software mode for full four-host testing.
        GpuViewportPreference.InitializeFromEnvironmentAndPreferences();
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();

        // 2. Direct NativeGeometrySoftwareRenderer fidelity: 0.70 mm vial, occlusion, wireframe, DPI, print palette.
        var svc = new GeometrySceneService(new GeometryExporterProcess(exporter));
        var vialVm = CreateVialAuditVm();
        var vialScene = ExportScene(svc, vialVm);
        TestSoftwareRendererFidelity(vialVm, vialScene, output);

        // 3. Four-host integration, mixed modes, View menu routing, Diagnostics, Setup isolation, Cancel/Escape/Save,
        //    matched/wrong/legacy/mixed events, detach/reattach, compact/maximized, and 4 equivalent captures.
        TestFourHostsAndLifecycle(vialScene, exporter, worker, output, qualification);

        // 4. Full failure injection: helper unavailable + invalid draft + shader/context-loss fallback + local preview.
        TestFailureInjection(vialScene, output);

        Console.WriteLine("PASS Stage 09 integration regression completed.");
    }

    private static void TestPreferencesAndRecovery(string prefsPath)
    {
        string? dir = Path.GetDirectoryName(prefsPath)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);

        // Default values.
        var def = ViewportPreferencesService.Load();
        Require(def.ThreeDBackend == Preferred3DBackend.Auto &&
                def.TwoDBackend == Preferred2DBackend.Vector &&
                def.PreferredAdapter == "", "Unexpected default preferences");

        File.WriteAllText(prefsPath, """{ "schemaVersion": 1, "particleTrackOpacityPercent": 45 }""");
        var partial = ViewportPreferencesService.Load();
        Require(partial.ThreeDBackend == Preferred3DBackend.Auto &&
                partial.TwoDBackend == Preferred2DBackend.Vector && partial.ParticleTrackOpacityPercent == 45,
            "Missing renderer preferences must use the native defaults and preserve saved opacity");

        var compatibility = ViewportPreferencesService.CompatibilityDefaults;
        Require(ViewportPreferencesService.Save(compatibility, out _) && ViewportPreferencesService.Load() == compatibility,
            "A new launch must preserve explicit Compatibility and Classic preferences");

        // Round-trip save/load.
        var saved = new ViewportPreferences(1, Preferred3DBackend.Auto, Preferred2DBackend.Vector, "Intel");
        Require(ViewportPreferencesService.Save(saved, out var saveErr), $"Save failed: {saveErr}");
        var loaded = ViewportPreferencesService.Load();
        Require(loaded == saved && ViewportPreferencesService.LastLoadWarning is null,
            $"Preference round-trip mismatch: {loaded} warning={ViewportPreferencesService.LastLoadWarning}");

        // Tolerant reader: unknown/unavailable choices.
        File.WriteAllText(prefsPath, """
            { "schemaVersion": 9, "threeDBackend": "VulkanExperimental", "twoDBackend": "Raster3D", "preferredAdapter": 42 }
            """);
        var tolerant = ViewportPreferencesService.Load();
        Require(tolerant.ThreeDBackend == Preferred3DBackend.Compatibility &&
                tolerant.TwoDBackend == Preferred2DBackend.Classic &&
                tolerant.PreferredAdapter == "" &&
                ViewportPreferencesService.LastLoadWarning is { Length: > 0 },
            "Tolerant preference reader did not safely default unknown values");

        // Corrupt JSON.
        File.WriteAllText(prefsPath, "{ broken json");
        var corrupt = ViewportPreferencesService.Load();
        Require(corrupt.ThreeDBackend == Preferred3DBackend.Compatibility &&
                corrupt.TwoDBackend == Preferred2DBackend.Classic &&
                ViewportPreferencesService.LastLoadWarning is { Length: > 0 },
            "Corrupt preference file did not fall back safely");

        // Ensure experiment serialization never includes local viewport preferences.
        var vm = CreateVialAuditVm();
        var snapJson = JsonSerializer.Serialize(vm.CreateConfigurationSnapshot());
        Require(!snapJson.Contains("threeDBackend", StringComparison.OrdinalIgnoreCase) &&
                !snapJson.Contains("twoDBackend", StringComparison.OrdinalIgnoreCase) &&
                !snapJson.Contains("preferredAdapter", StringComparison.OrdinalIgnoreCase),
            "Experiment snapshot leaked local viewport preferences");

        // Startup-safe recovery sentinel test (without env override).
        string? prevEnv = Environment.GetEnvironmentVariable("GS_3D_BACKEND");
        try
        {
            Environment.SetEnvironmentVariable("GS_3D_BACKEND", null);
            ViewportPreferencesService.Save(new ViewportPreferences(1, Preferred3DBackend.Auto, Preferred2DBackend.Classic, "NVIDIA"), out _);
            ViewportPreferencesService.WriteGpuStartupSentinel("Auto", "NVIDIA");
            GpuViewportPreference.InitializeFromEnvironmentAndPreferences();
            Require(GpuViewportPreference.Active3DBackend == Preferred3DBackend.Software &&
                    GpuViewportPreference.StartupRecoveryMessage is { Length: > 0 } &&
                    GpuViewportPreference.SavedPreferences.ThreeDBackend == Preferred3DBackend.Auto,
                "Startup-safe recovery did not force Software while preserving saved preference");
            GpuViewportPreference.MarkStartupSucceeded();
            ViewportPreferencesService.ClearGpuStartupSentinel();
            Require(!ViewportPreferencesService.HasPendingGpuStartupSentinel(out _), "Sentinel was not cleared");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GS_3D_BACKEND", prevEnv);
            // Reset file back to clean Software/Classic for the rest of this test process.
            ViewportPreferencesService.Save(new ViewportPreferences(1, Preferred3DBackend.Software, Preferred2DBackend.Classic, ""), out _);
        }

        Console.WriteLine("[PASS] Preferences round-trip, tolerant reader, experiment isolation, and startup-safe recovery.");
    }

    private static void TestSoftwareRendererFidelity(MainViewModel vm, NativeGeometryScene scene, string output)
    {
        // Verify exact 0.70 mm vial matrix bounds in the consumed native scene.
        var matrix = scene.Placements.First(p => p.PartId == "matrix");
        double matrixHeightMm = matrix.WorldBounds.MaxMm.Z - matrix.WorldBounds.MinMm.Z;
        Require(Math.Abs(matrixHeightMm - 0.70) < 1e-4,
            $"Native vial matrix height expected 0.70 mm, got {matrixHeightMm:G8} mm");

        var crystal = scene.Placements.First(p => p.PartId == "crystal");
        var origin = crystal.WorldBounds.CenterMm;
        var worldBounds = scene.Placements.First(p => p.ParentId is null).WorldBounds;

        using var renderer = new NativeGeometrySoftwareRenderer();

        // Capture helper.
        byte[] RenderFrame(int w, int h, double scale, NativeGeometryStyle style,
            EventDisplayColorSettings palette, bool ortho, float dist, GpuTrajectoryFrame? traj,
            bool showSource = true, bool showCrystal = true, bool showHousing = true,
            Vector3 panOffset = default, float yaw = (float)(Math.PI * 0.5), float pitch = 0f,
            bool makeMatrixOpaque = false)
        {
            var target = panOffset + new Vector3(-(float)origin.X, -(float)origin.Y, (float)(40.0 - origin.Z));
            var cam = ViewportCamera.Build(yaw, pitch, target, dist, ortho, w, h, Math.Max(dist * 4f, 600f), 1f);
            var back = ViewportCamera.Basis(yaw, pitch).Back;
            var appearance = new NativeGeometryAppearance(palette, style, showCrystal, showHousing, showSource,
                Enclosure: true, Custom: true, ObjectPreview.Default,
                new Dictionary<string, EnvironmentCustomObject>(), vm.GetGeometryWarningSummary());
            var frame = new NativeGeometryGlFrame(scene, origin, cam.ViewProjection, cam.Eye, back, ortho,
                new Vector3(0, 0, (float)(crystal.WorldBounds.MinMm.Z - 25 - origin.Z)), 20f,
                palette.BackgroundColor, appearance, ShowGrid: true, traj);

            using var bmp = new SKBitmap(new SKImageInfo((int)(w * scale), (int)(h * scale), SKColorType.Bgra8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bmp);
            canvas.Scale((float)scale);
            var bg = palette.BackgroundColor;
            canvas.Clear(new SKColor(bg.R, bg.G, bg.B, 255));
            renderer.Render(canvas, in frame, w, h, scale);
            return bmp.Bytes;
        }

        var light = new EventDisplayColorSettings { Preset = DisplayThemePreset.LightPublication };
        var dark = new EventDisplayColorSettings { Preset = DisplayThemePreset.Geant4Classic };
        var mono = new EventDisplayColorSettings { Preset = DisplayThemePreset.LightLaboratory };

        // 1. Wireframe mode submits zero fill triangles and non-zero contour edges.
        var wireBytes = RenderFrame(640, 480, 1.0, NativeGeometryStyle.Wireframe, dark, ortho: true, dist: 220f, traj: null);
        Require(renderer.LastFrameInfo.Triangles == 0 && renderer.LastFrameInfo.ContourEdges > 0,
            $"Wireframe expected 0 triangles and >0 edges, got {renderer.LastFrameInfo}");
        SaveBgraPng(wireBytes, 640, 480, Path.Combine(output, "software-wireframe.png"));

        // 2. Monochrome print palette produces only grayscale pixels.
        var monoBytes = RenderFrame(480, 360, 1.0, NativeGeometryStyle.Lit, mono, ortho: false, dist: 250f, traj: null);
        for (int i = 0; i < monoBytes.Length; i += 4)
        {
            Require(Math.Abs(monoBytes[i] - monoBytes[i + 1]) <= 1 && Math.Abs(monoBytes[i + 1] - monoBytes[i + 2]) <= 1,
                $"Monochrome print palette emitted non-gray pixel BGR=({monoBytes[i]},{monoBytes[i + 1]},{monoBytes[i + 2]})");
        }
        SaveBgraPng(monoBytes, 480, 360, Path.Combine(output, "software-monochrome-print.png"));

        // 3. Light and Dark palettes produce distinct images with zero extra scene uploads.
        int uploadsBefore = renderer.UploadCount;
        var lightBytes = RenderFrame(480, 360, 1.0, NativeGeometryStyle.Lit, light, ortho: false, dist: 250f, traj: null);
        var darkBytes = RenderFrame(480, 360, 1.0, NativeGeometryStyle.Lit, dark, ortho: false, dist: 250f, traj: null);
        Require(!lightBytes.SequenceEqual(darkBytes) && renderer.UploadCount == uploadsBefore,
            "Palette switch either did not change output or triggered a scene re-upload");
        SaveBgraPng(lightBytes, 480, 360, Path.Combine(output, "software-light.png"));

        // 4. 0.70 mm vial fill close-up (orthographic side view centered on vial matrix).
        double matrixMidZ = (matrix.WorldBounds.MinMm.Z + matrix.WorldBounds.MaxMm.Z) * 0.5;
        var vialTarget = new Vector3((float)(matrix.WorldBounds.CenterMm.X - origin.X),
            (float)(matrix.WorldBounds.CenterMm.Y - origin.Y), (float)(matrixMidZ - origin.Z));
        var vialCam = ViewportCamera.Build((float)(Math.PI * 0.5), 0f, vialTarget, 30f, true, 640, 480, 400f, 1f);
        var vialBack = ViewportCamera.Basis((float)(Math.PI * 0.5), 0f).Back;
        var vialAppearance = new NativeGeometryAppearance(dark, NativeGeometryStyle.Scientific,
            Crystal: false, Housing: false, Source: true, Enclosure: false, Custom: false,
            ObjectPreview.Default, new Dictionary<string, EnvironmentCustomObject>(), vm.GetGeometryWarningSummary());
        var vialFrame = new NativeGeometryGlFrame(scene, origin, vialCam.ViewProjection, vialCam.Eye, vialBack, true,
            Vector3.Zero, 10f, dark.BackgroundColor, vialAppearance, ShowGrid: false, Trajectories: null);
        using (var bmp = new SKBitmap(new SKImageInfo(640, 480, SKColorType.Bgra8888, SKAlphaType.Premul)))
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.Black);
            renderer.Render(canvas, in vialFrame, 640, 480, 1.0);
            // Measure red-ish active matrix rows at center column x = 320.
            int activeRows = 0;
            for (int y = 0; y < 480; y++)
            {
                var px = bmp.GetPixel(320, y);
                if (px.Red > 140 && px.Red > px.Blue + 60 && px.Red > px.Green + 60) activeRows++;
            }
            double expectedRows = 0.70 * 480.0 / (2.0 * Math.Tan(22.0 * Math.PI / 180.0) * 30.0);
            Require(Math.Abs(activeRows - expectedRows) <= 2.5,
                $"Software 3D 0.70 mm vial fill expected ~{expectedRows:F1} rows, measured {activeRows}");
            SaveBgraPng(bmp.Bytes, 640, 480, Path.Combine(output, "vial-070mm-software-detail.png"));
            Console.WriteLine($"[PASS] Software 3D 0.70 mm vial fill measured {activeRows} rows (expected {expectedRows:F2} rows; 1.00 mm would be {expectedRows / 0.70:F2}).");
        }

        // 5. Opaque occlusion test + DPI scaling (100%, 150%, 200%).
        var synthBatch = BuildSyntheticOcclusionBatch(scene.Status.WorldIdentity!, matrix.WorldBounds);
        var synthSnap = EventSnapshotBuilder.FromBatches(1, [synthBatch]);
        var trajScene = new GpuTrajectoryScene(synthSnap, scene, origin);
        var trajFrame = new GpuTrajectoryFrame(trajScene, AllEvents: false, DisplayEventId: 0,
            HighlightTrackId: 1, InteractingOnly: false, VisibleParticles: 1, ShowHits: false, ShowSourcePoints: false);

        byte[] blocked = RenderFrame(480, 360, 1.0, NativeGeometryStyle.Scientific, dark, ortho: true, dist: 120f,
            trajFrame, showSource: true, showCrystal: false, showHousing: false,
            panOffset: new Vector3(0, 0, (float)(matrixMidZ - 40.0)), yaw: MathF.PI);
        byte[] unblocked = RenderFrame(480, 360, 1.0, NativeGeometryStyle.Scientific, dark, ortho: true, dist: 120f,
            trajFrame, showSource: false, showCrystal: false, showHousing: false,
            panOffset: new Vector3(0, 0, (float)(matrixMidZ - 40.0)), yaw: MathF.PI);
        SaveBgraPng(blocked, 480, 360, Path.Combine(output, "software-occlusion-blocked.png"));
        SaveBgraPng(unblocked, 480, 360, Path.Combine(output, "software-occlusion-control.png"));

        int pIdx = (180 * 480 + 240) * 4;
        int blockedG = blocked[pIdx + 1], blockedR = blocked[pIdx + 2];
        int controlG = unblocked[pIdx + 1], controlR = unblocked[pIdx + 2];
        int leftEndG = blocked[(180 * 480 + 120) * 4 + 1];
        int rightEndG = blocked[(180 * 480 + 360) * 4 + 1];
        Require(controlG > 200 && controlR < 40 && blockedR > 150 && blockedG < 100 &&
                leftEndG > 200 && rightEndG > 200,
            $"Opaque matrix failed to occlude track at center pixel while leaving ends visible " +
            $"(blockedRGB=({blockedR},{blockedG}), controlRGB=({controlR},{controlG}), endsG=({leftEndG},{rightEndG}))");

        // DPI ribbon width test: 100%, 150%, 200% scaling on a 5-logical-unit gamma track with source hidden.
        var widths = new List<int>();
        foreach (double s in new[] { 1.0, 1.5, 2.0 })
        {
            var dpiPalette = new EventDisplayColorSettings
            {
                Preset = DisplayThemePreset.Geant4Classic,
                GammaTrackThickness = 5.0
            };
            var dpiBytes = RenderFrame(320, 240, s, NativeGeometryStyle.Wireframe, dpiPalette, ortho: true,
                dist: 120f, traj: trajFrame with { HighlightTrackId = null }, showSource: false,
                showCrystal: false, showHousing: false,
                panOffset: new Vector3(0, 0, (float)(matrixMidZ - 40.0)), yaw: MathF.PI);
            int pw = (int)(320 * s), ph = (int)(240 * s);
            int rows = 0;
            for (int y = 0; y < ph; y++)
            {
                int idx = (y * pw + pw / 2) * 4;
                if (dpiBytes[idx + 1] > 180 && dpiBytes[idx] < 40 && dpiBytes[idx + 2] < 40) rows++;
            }
            widths.Add(rows);
        }
        Require(Math.Abs(widths[0] - 5) <= 2 && Math.Abs(widths[1] - 7.5) <= 2 && Math.Abs(widths[2] - 10) <= 2,
            $"Software 3D DPI ribbon widths unexpected: {string.Join(", ", widths)}");
        Console.WriteLine($"[PASS] Software 3D wireframe, monochrome, light/dark, opaque occlusion & DPI ribbon widths ({string.Join("/", widths)} px).");
    }

    private static void TestFourHostsAndLifecycle(NativeGeometryScene vialScene, string exporter, string worker,
        string output, bool qualification)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        ApplyVialAuditFixture(vm);

        try
        {
            main.Width = 1400;
            main.Height = 880;
            main.Show();
            Pump(100);

            var tabs = Find<TabControl>(main, "MainTabControl");
            var view3D = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var view2D = Find<DetectorSchematicControl>(main, "DetectorSchematic");
            var badge3D = Find<TextBlock>(main, "Scene3DText");
            var vecToggle = Find<ToggleButton>(main, "VectorSchematicToggle");
            var cmpToggle = Find<ToggleButton>(main, "CompareMesh2DToggle");

            // Tab 2: Main 3D loads Native Software 3D directly with zero GL attempts.
            tabs.SelectedIndex = 1;
            Until(() => view3D.IsNativeSoftware3DVisible, "Main Native Software 3D");
            Pump(120);
            Require(!view3D.IsNativeGpuVisible && view3D.GpuSurface is null &&
                    badge3D.Text == "Native software 3D · Geometry only",
                $"Unexpected Main 3D state: gpu={view3D.IsNativeGpuVisible}, surface={view3D.GpuSurface != null}, badge='{badge3D.Text}'");

            // Capture Main 3D Software PNG (composed with Scene3DBadge and ViewportDock3D).
            CaptureControl((Control)view3D.Parent!, Path.Combine(output, "main-3d-software.png"));

            // Provenance & Run Compatibility in Software 3D fallback!
            // 1) Matched real batch -> Matched to run & SubmittedSegments > 0.
            var realBatch = RunSmallTraceBatch(vm, seed: 731);
            Require(realBatch.Identity.WorldIdentity.CompareWith(vialScene.Status.WorldIdentity).IsMatched,
                "Worker batch did not match exporter world identity");
            vm.ApplyRecordedTrace(realBatch, append: false);
            Pump(120);
            RenderControlOffscreen(view3D);
            Require(badge3D.Text == "Native software 3D · Matched to run" &&
                    view3D.SoftwareRenderer!.LastFrameInfo.SubmittedSegments > 0,
                $"Matched batch failed in Software 3D: badge='{badge3D.Text}', segs={view3D.SoftwareRenderer?.LastFrameInfo.SubmittedSegments}");
            CaptureControl((Control)view3D.Parent!, Path.Combine(output, "main-3d-software-matched-events.png"));

            // 2) Legacy (unknown identity) batch -> Tracks excluded & 0 segments, raw events preserved!
            var legacyEvent = new EventTrajectory
            {
                EventId = 0, TotalEdepKeV = 100,
                Tracks = [new TrackTrajectory { TrackId = 1, Particle = "gamma", Steps = [new() { X = 0, Y = 50, Z = 40 }, new() { X = 0, Y = 50, Z = 80 }] }]
            };
            vm.PopulateTrajectories([legacyEvent]);
            Pump(100);
            RenderControlOffscreen(view3D);
            Require(badge3D.Text == "Native software 3D · Tracks excluded" &&
                    view3D.SoftwareRenderer!.LastFrameInfo.SubmittedSegments == 0 &&
                    vm.RawTrajectories.Count == 1,
                $"Unknown-identity batch leaked into Software 3D: badge='{badge3D.Text}', segs={view3D.SoftwareRenderer?.LastFrameInfo.SubmittedSegments}");

            // 3) Mixed overlay: 1 matched + 1 wrong digest -> 1 matched, 1 excluded.
            var badIdentity = realBatch.Identity with
            {
                BatchId = Guid.NewGuid().ToString("N"),
                SequenceNumber = 2,
                WorldIdentity = realBatch.Identity.WorldIdentity with { PhysicalDigest = new string('0', 64) }
            };
            var badBatch = realBatch with { Identity = badIdentity };
            vm.ApplyRecordedTrace(realBatch, append: false);
            vm.ApplyRecordedTrace(badBatch, append: true);
            Pump(100);
            RenderControlOffscreen(view3D);
            Require(badge3D.Text == "Native software 3D · 1 matched, 1 excluded",
                $"Mixed batch status unexpected: '{badge3D.Text}'");

            // Switching native geometry styles preserves matched overlay, raw events, camera and export count.
            var snapshotBefore = GeometrySceneService.Shared.Metrics;
            int eventCountBefore = vm.RawTrajectories.Count;
            var distBefore = view3D.CameraDistance;
            view3D.SetGeometryStyle(NativeGeometryStyle.Scientific);
            view3D.SetGeometryStyle(NativeGeometryStyle.Wireframe);
            view3D.SetGeometryStyle(NativeGeometryStyle.Lit);
            Pump(80);
            RenderControlOffscreen(view3D);
            Require(view3D.IsNativeSoftware3DVisible && view3D.ClassicDrawCount == 0 &&
                    badge3D.Text == "Native software 3D · 1 matched, 1 excluded" &&
                    vm.RawTrajectories.Count == eventCountBefore && view3D.CameraDistance == distBefore,
                $"Style switching disturbed Software 3D state: badge='{badge3D.Text}', classic={view3D.ClassicDrawCount}");
            view3D.ToggleProjection();
            view3D.SetTopView();
            view3D.ResetView();
            view3D.SetGeometryStyle(NativeGeometryStyle.Wireframe);
            view3D.SetGeometryStyle(NativeGeometryStyle.Lit);
            Pump(80);
            RenderControlOffscreen(view3D);
            var snapshotAfter = GeometrySceneService.Shared.Metrics;
            Require(snapshotAfter.Exports == snapshotBefore.Exports,
                "Camera or style change triggered an unexpected native export");

            // Hidden tab renders zero frames.
            int framesBeforeHide = view3D.SoftwareRenderer!.FrameCount;
            tabs.SelectedIndex = 0; // MCA
            Pump(120);
            vm.ColorSettings.Preset = DisplayThemePreset.LightPublication;
            Pump(100);
            Require((view3D.SoftwareRenderer is null || view3D.SoftwareRenderer.FrameCount == framesBeforeHide) &&
                    !view3D.IsNativeSoftware3DVisible,
                "Hidden 3D tab continued rendering frames");

            vm.ColorSettings.Preset = DisplayThemePreset.Geant4Classic;
            int tabCycles = qualification ? 100 : 10;
            for (int i = 0; i < tabCycles; i++)
            {
                tabs.SelectedIndex = 1;
                Pump(30);
                Until(() => view3D.IsNativeSoftware3DVisible, $"Reattach cycle {i + 1}");
                RenderControlOffscreen(view3D);
                tabs.SelectedIndex = 0;
                Pump(20);
            }
            tabs.SelectedIndex = 2; // 2D Schematic
            Pump(100);
            vecToggle.IsChecked = true;
            cmpToggle.IsChecked = true;
            Until(() => main.MeshOverlay2D.CurrentState.HasContours && !main.MeshOverlay2D.CurrentState.IsSlicing,
                "Main 2D Vector + Mesh Overlay");
            Pump(120);
            CaptureControl((Control)view2D.Parent!, Path.Combine(output, "main-2d-vector-overlay.png"));

            // Check View menu diagnostics & command routing.
            var viewMenu = Find<MenuItem>(main, "ViewMenu");
            Require(viewMenu.Items.Count > 0, "ViewMenu empty");
            string diag = main.BuildRendererDiagnostics();
            Require(diag.Contains("Main 3D host") && diag.Contains("Main 2D host") && diag.Contains("Scene cache") &&
                    diag.Contains("Geometry helper"), $"Diagnostics missing expected fields:\n{diag}");

            // Compact window size & Maximized check.
            main.Width = 1200; main.Height = 700; Pump(80);
            CaptureControl((Control)view2D.Parent!, Path.Combine(output, "main-2d-compact-1200x700.png"));
            main.WindowState = WindowState.Maximized; Pump(80);
            main.WindowState = WindowState.Normal;
            main.Width = 1400; main.Height = 880; Pump(80);

            // Open ExperimentSetupDialog with mixed renderer settings (Setup 2D Vector+Overlay vs Main, Setup 3D Software geometry-only).
            var setup = main.CreateSetupDialog(SetupSection.Detector);
            setup.Width = 1280; setup.Height = 840;
            setup.Show(main);
            Pump(120);

            var d2d = Find<DetectorSchematicControl>(setup, "DialogSchematicPreview");
            var d3d = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
            var dVec = Find<ToggleButton>(setup, "DraftVectorSchematicToggle");
            var dCmp = Find<ToggleButton>(setup, "DraftCompareMesh2DToggle");
            var dPreview2D = Find<RadioButton>(setup, "Preview2DButton");
            var dPreview3D = Find<RadioButton>(setup, "Preview3DButton");

            // Confirm mixed independent modes: flip Main 2D to Classic while Setup 2D turns Vector ON.
            vecToggle.IsChecked = false;
            dVec.IsChecked = true;
            dCmp.IsChecked = true;
            Pump(80);
            Require(!view2D.UseVectorRenderer && d2d.UseVectorRenderer,
                "Per-host Vector schematic toggles were not independent");

            // World Y=50 plane in Setup does not change Main's plane.
            Require(setup.DraftMeshOverlay2D.TrySetPlane(
                new(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0), out _),
                "Could not set Setup plane to World Y=50");
            Until(() => setup.DraftMeshOverlay2D.CurrentState.HasContours && !setup.DraftMeshOverlay2D.CurrentState.IsSlicing,
                "Setup 2D Vector + World Y=50 Overlay");
            Require(main.MeshOverlay2D.PlaneSpec.Mode == SectionFrameMode.DetectorSchematic,
                "Setup section plane mutated Main section plane");
            CaptureControl((Control)d2d.Parent!, Path.Combine(output, "setup-2d-vector-overlay.png"));

            // Rapid 2D <-> 3D switching during async draft edits!
            setup.WorkingViewModel.DetectorYMm = 80;
            for (int i = 0; i < 6; i++)
            {
                dPreview3D.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(15);
                dPreview2D.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(15);
            }
            dPreview3D.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => d3d.IsNativeSoftware3DVisible, "Setup 3D Native Software 3D");
            Pump(100);
            RenderControlOffscreen(d3d);
            Require(d3d.IsPureGeometryPreview &&
                    d3d.SoftwareRenderer!.LastFrameInfo.SubmittedSegments == 0 &&
                    d3d.SoftwareRenderer.LastFrameInfo.HitMarkers == 0 &&
                    d3d.SoftwareRenderer.LastFrameInfo.SourceMarkers == 0,
                "Setup 3D preview drew events or markers");
            CaptureControl(d3d, Path.Combine(output, "setup-3d-software.png"));

            // Object filtering test in Setup Software 3D preview (does not modify simulation config).
            setup.SelectedSection = SetupSection.Environment;
            Pump(40);
            var boxObj = new EnvironmentCustomObject
            {
                Id = "stage09-box", Name = "Filter Box", Shape = "box",
                SizeXMm = 30, SizeYMm = 30, SizeZMm = 30, XMm = 90, YMm = 0, ZMm = 40, IsEnabled = true
            };
            setup.WorkingViewModel.EnvironmentCustomObjects.Add(boxObj);
            setup.WorkingViewModel.SelectedCustomObject = boxObj;
            setup.WorkingViewModel.NotifyGeometryChanged();
            Until(() => d3d.ActiveNativeScene?.Placements.Any(p => p.PartId == "object/stage09-box") == true,
                "Setup custom object exported");
            RenderControlOffscreen(d3d);
            int trisShown = d3d.SoftwareRenderer!.LastFrameInfo.Triangles;
            Find<CheckBox>(setup, "ObjectPreviewCheckBox").IsChecked = false;
            Find<CheckBox>(setup, "ObjectPreviewCheckBox").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(60);
            RenderControlOffscreen(d3d);
            int trisHidden = d3d.SoftwareRenderer.LastFrameInfo.Triangles;
            Require(trisHidden < trisShown && boxObj.IsEnabled,
                $"Object preview filter failed in Software 3D (shown={trisShown}, hidden={trisHidden}, enabled={boxObj.IsEnabled})");

            // Cancel discards draft changes and leaves Main untouched!
            Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(120);
            Require(Math.Abs(vm.DetectorYMm - 50) < 1e-6 && vm.EnvironmentCustomObjects.Count == 0,
                "Cancel did not discard draft changes");
            if (qualification) QualifyRepeatedDraftCancel(main, vm);

            // Test Setup Save follows state-impact review when results exist, then commits cleanly without results.
            var setupImpact = main.CreateSetupDialog(SetupSection.Detector);
            setupImpact.Show(main);
            Pump(80);
            setupImpact.WorkingViewModel.DetectorYMm = 62;
            setupImpact.WorkingViewModel.NotifyGeometryChanged();
            Pump(80);
            Require(Equals(Find<Button>(setupImpact, "SaveButton").Content, "Save…"),
                "Setup Save button did not switch to 'Save…' when geometry edit would discard recorded results");
            Find<Button>(setupImpact, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(80);

            vm.ClearTrajectories();
            var setup2 = main.CreateSetupDialog(SetupSection.Detector);
            setup2.Show(main);
            Pump(80);
            setup2.WorkingViewModel.DetectorYMm = 62;
            setup2.WorkingViewModel.NotifyGeometryChanged();
            Pump(80);
            Find<Button>(setup2, "SaveButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(120);
            Require(Math.Abs(vm.DetectorYMm - 62) < 1e-6, "Setup Save did not commit valid detector Y offset");

            // Test RendererPreferencesDialog renders and displays live diagnostics.
            var prefsDialog = new RendererPreferencesDialog(main.BuildRendererDiagnostics);
            prefsDialog.Show(main);
            Pump(80);
            Require(Find<TextBox>(prefsDialog, "DiagnosticsBox").Text?.Contains("Main 3D host") == true,
                "RendererPreferencesDialog did not display live diagnostics");
            prefsDialog.Close();
            Pump(50);

            Console.WriteLine("[PASS] Four hosts, mixed modes, Software 3D provenance, detach/reattach, Setup isolation, Cancel & Save.");
        }
        finally
        {
            main.Close();
            Pump(100);
        }
    }

    private static void QualifyRepeatedDraftCancel(MainWindow main, MainViewModel vm)
    {
        var warmCache = GeometrySceneService.Shared.Metrics;
        using var process = Process.GetCurrentProcess();
        for (int cycle = 1; cycle <= 100; cycle++)
        {
            var draft = main.CreateSetupDialog(SetupSection.Detector);
            draft.Show(main);
            try
            {
                Find<RadioButton>(draft, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var preview = Find<EventDisplay3DControl>(draft, "Dialog3DPreview");
                Until(() => preview.IsNativeSoftware3DVisible, $"Draft cycle {cycle} warm native preview");
                draft.WorkingViewModel.DetectorYMm = 250;
                Find<Button>(draft, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(20);
                Require(!draft.IsVisible && preview.SoftwareRenderer is null && vm.DetectorYMm == 50,
                    $"Draft cycle {cycle} left a preview or changed committed geometry");
            }
            finally
            {
                if (draft.IsVisible) draft.Close();
            }
            if (cycle % 20 == 0)
            {
                process.Refresh();
                Console.WriteLine($"Draft cycle {cycle}: working set {process.WorkingSet64}, private bytes " +
                    $"{process.PrivateMemorySize64}, scene service {GeometrySceneService.Shared.Metrics}");
            }
        }
        var after = GeometrySceneService.Shared.Metrics;
        Require(after.Exports == warmCache.Exports && after.CachedBytes == warmCache.CachedBytes,
            "A cancelled draft exported geometry or changed the warm cache");
        Console.WriteLine("PASS 100 software Main tab cycles and 100 Setup preview/Cancels.");
    }

    private static void TestFailureInjection(NativeGeometryScene validScene, string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        ApplyVialAuditFixture(vm);
        try
        {
            main.Width = 1280; main.Height = 800;
            main.Show();
            Pump(80);
            var tabs = Find<TabControl>(main, "MainTabControl");
            var view3D = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge3D = Find<TextBlock>(main, "Scene3DText");
            var view2D = Find<DetectorSchematicControl>(main, "DetectorSchematic");
            var vecToggle = Find<ToggleButton>(main, "VectorSchematicToggle");

            tabs.SelectedIndex = 1;
            Until(() => view3D.IsNativeSoftware3DVisible, "Baseline Software 3D before failure injection");

            // 1. Simulated context loss keeps Native Software 3D active with zero drop to Classic.
            view3D.SimulateContextLoss();
            Pump(60);
            RenderControlOffscreen(view3D);
            Require(view3D.IsNativeSoftware3DVisible, "Context loss did not keep Native Software 3D active");

            // 2. Full renderer failure with NO exporter (Unavailable) -> clearly labeled local/Classic preview, never stale match.
            var missingUpdate = new GeometrySceneUpdate(
                new SceneRevisionId(SceneScopeId.ForMain("test"), 99),
                SceneSnapshotAdapter.CreateGeometryRequest(vm, SceneScopeId.ForMain("test"), new(SceneScopeId.ForMain("test"), 99)),
                null,
                new SceneAvailabilityStatus(SceneTrustState.Unavailable, SceneSourceKind.LocalPreview,
                    "Exporter missing (simulated failure).", []));
            view3D.SetGpuScene(missingUpdate);
            Pump(60);
            Require(!view3D.IsNativeGpuVisible && !view3D.IsNativeSoftware3DVisible,
                "Missing exporter still rendered a native 3D scene");
            RenderControlOffscreen(view3D);
            CaptureControl((Control)view3D.Parent!, Path.Combine(output, "missing-exporter-local-preview.png"));

            // 3. Vector 2D stays usable and explicitly labels offline local analytic preview when exporter is absent.
            tabs.SelectedIndex = 2;
            Pump(60);
            vecToggle.IsChecked = true;
            Pump(60);
            view2D.SetSchematicScene(missingUpdate);
            Require(view2D.VectorModel?.Provenance == SchematicProvenance.OfflineAnalytic,
                $"2D vector did not fall back to offline analytic preview (got {view2D.VectorModel?.Provenance})");
            CaptureControl(view2D, Path.Combine(output, "missing-exporter-2d-vector-preview.png"));

            // 4. Invalid scene update suppresses mesh overlay contours cleanly.
            main.MeshOverlay2D.SetEnabled(true);
            main.MeshOverlay2D.SetSceneUpdate(new GeometrySceneUpdate(
                new SceneRevisionId(SceneScopeId.ForMain("test"), 100),
                null, null,
                new SceneAvailabilityStatus(SceneTrustState.Invalid, SceneSourceKind.Unavailable,
                    "Invalid geometry input (simulated).", [])));
            Pump(60);
            Require(!main.MeshOverlay2D.CurrentState.HasContours, "Invalid draft left stale mesh contours visible");

            // 5. Recovery back to valid scene restores Native Software 3D cleanly.
            tabs.SelectedIndex = 1;
            view3D.SetGpuScene(new GeometrySceneUpdate(
                new SceneRevisionId(SceneScopeId.ForMain("test"), 101),
                null, validScene, validScene.Status));
            Pump(60);
            RenderControlOffscreen(view3D);
            Require(view3D.IsNativeSoftware3DVisible, "Valid scene after failure did not recover Native Software 3D");
            Console.WriteLine("[PASS] Context loss, missing exporter local preview, invalid draft suppression & recovery.");
        }
        finally
        {
            main.Close();
            Pump(80);
        }
    }

    private static MainViewModel CreateVialAuditVm()
    {
        var vm = new MainViewModel();
        ApplyVialAuditFixture(vm);
        return vm;
    }

    private static void ApplyVialAuditFixture(MainViewModel vm)
    {
        vm.SelectedDetectorPresetId = "nai-3x3";
        vm.EnvironmentPresetId = "bare";
        vm.SourceGeometry = "cylinder_vial";
        vm.ContainerWallMm = 1;
        vm.VialOuterRadiusMm = 11;
        vm.VialHeightMm = 50;
        vm.StandoffDistanceMm = 10;
        vm.VialFillVolumeMl = 0.22;
        vm.DetectorYMm = 50;
    }

    private static NativeGeometryScene ExportScene(GeometrySceneService svc, MainViewModel vm)
    {
        var scope = SceneScopeId.ForMain("stage09");
        var req = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, new(scope, 1));
        var prepared = PreparedGeometryExport.Create(req, vm.CreateSimulationConfig(), MeshDetailPolicy.Standard);
        return svc.GetAsync(prepared, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static ImmutableEventBatch BuildSyntheticOcclusionBatch(ConstructedWorldIdentity worldIdentity, BoundingBox3D matrixBounds)
    {
        double zMid = (matrixBounds.MinMm.Z + matrixBounds.MaxMm.Z) * 0.5;
        // Horizontal gamma track running across X from -35 to +35 behind the matrix at Y = matrix.MaxY + 25 mm.
        double yBehind = matrixBounds.MaxMm.Y + 25.0;
        var evt = new EventTrajectory
        {
            EventId = 0,
            TotalEdepKeV = 100.0,
            Tracks =
            [
                new TrackTrajectory
                {
                    TrackId = 1,
                    ParentId = 0,
                    Particle = "gamma",
                    InitialEnergyKeV = 661.7,
                    Steps =
                    [
                        new TrajectoryStep { X = -35, Y = yBehind, Z = zMid, EdepKeV = 0, Process = "init", Volume = "World" },
                        new TrajectoryStep { X = 35, Y = yBehind, Z = zMid, EdepKeV = 0, Process = "Transportation", Volume = "World" }
                    ]
                }
            ]
        };
        return EventSnapshotBuilder.CreateBatch([evt],
            new EventBatchIdentity("stage09-synth-occlusion", 1, 0, 1, worldIdentity, DateTimeOffset.UtcNow));
    }

    private static ImmutableEventBatch RunSmallTraceBatch(MainViewModel vm, int seed)
    {
        using var svc = new Geant4SimulationService();
        string actualWorker = svc.DiscoverEngine().WorkerExePath;
        Console.WriteLine($"Stage 09 worker: {actualWorker}");
        var config = vm.CreateSimulationConfig(seed, 32, recordTrajectories: true, maxTrajectories: 32, threads: 1);
        config.RestorePrngAfterRun = true;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var run = svc.RunSimulationWithEventsAsync(config, deadline.Token);
        while (!run.IsCompleted) Pump(25);
        var (_, batch) = run.GetAwaiter().GetResult();
        return batch ?? throw new InvalidOperationException("Worker did not return a trace batch with identity.");
    }

    private static void RenderControlOffscreen(Control control)
    {
        int w = Math.Max(40, (int)Math.Ceiling(control.Bounds.Width));
        int h = Math.Max(40, (int)Math.Ceiling(control.Bounds.Height));
        using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bmp.Render(control);
    }

    private static void CaptureControl(Control control, string path)
    {
        int w = Math.Max(40, (int)Math.Ceiling(control.Bounds.Width));
        int h = Math.Max(40, (int)Math.Ceiling(control.Bounds.Height));
        using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bmp.Render(control);
        bmp.Save(path);
    }

    private static void SaveBgraPng(byte[] bgra, int width, int height, string path)
    {
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, bmp.GetPixels(), bgra.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        root.FindControl<T>(name) ?? throw new InvalidOperationException($"Missing control '{name}'");

    private static void Until(Func<bool> condition, string label, int timeoutMs = 15000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs)
                throw new TimeoutException($"Timed out waiting for: {label}");
            Pump(25);
        }
    }

    private static void Pump(int ms)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        } while (sw.ElapsedMilliseconds < ms);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
