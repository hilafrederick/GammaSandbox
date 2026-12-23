using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using SkiaSharp;
using Vector = Avalonia.Vector;

namespace SceneContractRegression;

internal static class Phase3SolidShadedRegression
{
    private static readonly double SpanAtUnitDistance = 2 * Math.Tan(22 * Math.PI / 180);

    private static readonly NativeGeometryStyle[] AllStyles =
    [
        NativeGeometryStyle.Lit,
        NativeGeometryStyle.Scientific,
        NativeGeometryStyle.Wireframe,
        NativeGeometryStyle.SolidShaded
    ];

    private static readonly string[] AllCases =
    [
        "gpu-nvidia",
        "gpu-intel",
        "software",
        "ui-and-recovery",
        "fallback-watchdog",
        "bench-nvidia",
        "bench-intel",
        "bench-software"
    ];

    internal static void RunAll(string output)
    {
        Directory.CreateDirectory(output);
        var failures = new List<string>();
        foreach (var name in AllCases)
        {
            try { RunCaseInSubprocess(name, output); }
            catch (Exception ex) { failures.Add($"{name}: {ex.Message}"); }
        }
        if (failures.Count > 0)
            throw new InvalidOperationException("Phase 3 verification failed:\n" + string.Join("\n", failures));
        Console.WriteLine($"PASS all {AllCases.Length} Phase 3 cases.");
    }

    private static void RunCaseInSubprocess(string name, string output)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine test executable path.");
        string assembly = typeof(Phase3SolidShadedRegression).Assembly.Location;
        string caseDir = Path.Combine(output, name);
        string prefsDir = Path.Combine(caseDir, "prefs");
        Directory.CreateDirectory(prefsDir);
        string prefsPath = Path.Combine(prefsDir, "viewport_preferences.json");

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (!Path.GetFileNameWithoutExtension(exe).Equals("SceneContractRegression", StringComparison.OrdinalIgnoreCase))
            psi.ArgumentList.Add(assembly);
        psi.ArgumentList.Add("--phase3-case");
        psi.ArgumentList.Add(name);
        psi.ArgumentList.Add(caseDir);

        psi.Environment["GS_PREFERENCES_PATH"] = prefsPath;
        psi.Environment["GS_SCENE_PROVIDER_2D"] = "0";
        psi.Environment["GS_SCENE_PROVIDER_3D"] = "1";
        psi.Environment.Remove("GS_3D_BACKEND");
        psi.Environment.Remove("GS_2D_BACKEND");
        psi.Environment.Remove("GS_3D_ADAPTER");
        psi.Environment.Remove("GS_3D_TEST_NO_FRAME");
        psi.Environment.Remove("GS_3D_TEST_FAIL_SHADER");

        switch (name)
        {
            case "gpu-nvidia":
            case "bench-nvidia":
                psi.Environment["GS_3D_BACKEND"] = "gpu";
                psi.Environment["GS_3D_ADAPTER"] = "NVIDIA";
                break;
            case "gpu-intel":
            case "bench-intel":
            case "ui-and-recovery":
                psi.Environment["GS_3D_BACKEND"] = "gpu";
                psi.Environment["GS_3D_ADAPTER"] = "Intel";
                break;
            case "software":
            case "bench-software":
                psi.Environment["GS_3D_BACKEND"] = "software";
                break;
            case "fallback-watchdog":
                psi.Environment["GS_3D_BACKEND"] = "gpu";
                psi.Environment["GS_3D_TEST_NO_FRAME"] = "1";
                break;
        }

        Console.WriteLine($"--- Phase 3 case: {name} ---");
        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        File.WriteAllText(Path.Combine(caseDir, "stdout.log"), stdout);
        File.WriteAllText(Path.Combine(caseDir, "stderr.log"), stderr);
        Console.Write(stdout);
        if (!string.IsNullOrWhiteSpace(stderr)) Console.Error.Write(stderr);
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"Exit code {proc.ExitCode}");
    }

    internal static void RunCase(string name, string output)
    {
        Directory.CreateDirectory(output);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GS_PREFERENCES_PATH")))
        {
            string prefs = Path.Combine(output, "prefs", "viewport_preferences.json");
            Directory.CreateDirectory(Path.GetDirectoryName(prefs)!);
            Environment.SetEnvironmentVariable("GS_PREFERENCES_PATH", prefs);
        }
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        GpuViewportPreference.InitializeFromEnvironmentAndPreferences();
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();

        switch (name)
        {
            case "gpu-nvidia": RunVisualMatrix(output, gpu: true, adapterTag: "NVIDIA"); break;
            case "gpu-intel": RunVisualMatrix(output, gpu: true, adapterTag: "Intel"); break;
            case "software": RunVisualMatrix(output, gpu: false, adapterTag: "Software"); break;
            case "ui-and-recovery": RunUiAndRecovery(output); break;
            case "fallback-watchdog": RunWatchdogFallback(output); break;
            case "bench-nvidia": RunBench(output, gpu: true, adapterTag: "NVIDIA"); break;
            case "bench-intel": RunBench(output, gpu: true, adapterTag: "Intel"); break;
            case "bench-software": RunBench(output, gpu: false, adapterTag: "Software"); break;
            default: throw new ArgumentException($"Unknown Phase 3 case '{name}'.", nameof(name));
        }
    }

    private sealed record CapturedFrame(int Width, int Height, double Scale, int Triangles, int ContourEdges,
        int SubmittedSegments, int HighlightSegments, int HitMarkers, int SourceMarkers, string Renderer, byte[] Rgba);

    private static void RunVisualMatrix(string output, bool gpu, string adapterTag)
    {
        var vm = new MainViewModel();
        var view = new EventDisplay3DControl { DataContext = vm };
        var window = new Window { Title = $"Phase 3 visual ({adapterTag})", Content = new Grid { Children = { view } } };
        var badge = new TextBlock();
        using var sub = ViewportSceneSubscription.Connect(window, view, new Border { Child = badge }, badge,
            vm, SceneScopeId.ForMain($"phase3-{adapterTag}"), threeDimensional: true)!;
        using var softwareParity = new NativeGeometrySoftwareRenderer();

        Show(window, 720, 500);
        try
        {
            void WaitScene(SceneRevisionId? prev, string label)
            {
                Until(() => sub.Current is { } update && update.Revision != prev &&
                    update.Status.State is SceneTrustState.NativePreview or SceneTrustState.Partial or SceneTrustState.Failed or SceneTrustState.Invalid,
                    $"{label} native package");
                var ready = sub.Current!;
                Require(ready.NativeScene is not null && ready.Status.State == SceneTrustState.NativePreview,
                    $"{label}: {ready.Status.Reason}");
                if (gpu)
                {
                    Require(view.GpuFallbackReason is null, $"{label} GPU fallback: {view.GpuFallbackReason}");
                    Until(() => view.IsNativeGpuVisible, $"{label} GPU ready");
                }
                else
                {
                    Until(() => view.IsNativeSoftware3DVisible, $"{label} software ready");
                    // Ensure SoftwareRenderer is initialized and cached the new scene before upload-invariance checks.
                    var initFrame = InvokeGetGpuFrame(view);
                    if (initFrame is { } f)
                    {
                        double s = window.RenderScaling;
                        int pw = Math.Max(1, (int)Math.Ceiling(view.Bounds.Width * s));
                        int ph = Math.Max(1, (int)Math.Ceiling(view.Bounds.Height * s));
                        using var bmp = new SKBitmap(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul));
                        using var canvas = new SKCanvas(bmp);
                        canvas.Scale((float)s);
                        canvas.Clear(new SKColor(f.Background.R, f.Background.G, f.Background.B, 255));
                        // Create the control's software renderer via a real RenderTargetBitmap pass on first frame.
                        if (view.SoftwareRenderer is null)
                        {
                            using var rtb = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96 * s, 96 * s));
                            rtb.Render(view);
                        }
                        else
                        {
                            view.SoftwareRenderer.Render(canvas, in f, view.Bounds.Width, view.Bounds.Height, s);
                        }
                    }
                }
                Require(view.ClassicDrawCount == 0, $"{label} drew Classic");
            }

            CapturedFrame CaptureFrame(string folder, string fileName, bool alsoCheckSoftwareParity = false,
                NativeGeometryVerificationPath[]? paths = null)
            {
                Directory.CreateDirectory(folder);
                if (gpu)
                {
                    var surface = view.GpuSurface!;
                    NativeGeometryGlFrameInfo info = default;
                    byte[]? bottomUp = null;
                    surface.CaptureNextFrame((fi, bytes) => { info = fi; bottomUp = bytes; }, paths);
                    Until(() => bottomUp is not null, $"{fileName} GL readback");
                    Require(info.Renderer.Contains(adapterTag, StringComparison.OrdinalIgnoreCase),
                        $"{fileName}: expected adapter {adapterTag}, got {info.Renderer}");
                    // Flip bottom-up GL RGBA to top-down RGBA.
                    int stride = info.Width * 4;
                    var rgba = new byte[bottomUp!.Length];
                    for (int y = 0; y < info.Height; y++)
                        Buffer.BlockCopy(bottomUp, (info.Height - 1 - y) * stride, rgba, y * stride, stride);
                    SaveRgbaPng(rgba, info.Width, info.Height, Path.Combine(folder, fileName + ".png"));
                    if (alsoCheckSoftwareParity)
                        CheckParityWithSoftware(softwareParity, view, info.Width, info.Height, info.Scale, rgba, folder, fileName);
                    return new(info.Width, info.Height, info.Scale, info.Triangles, info.ContourEdges,
                        info.SubmittedSegments, info.HighlightSegments, info.HitMarkers, info.SourceMarkers, info.Renderer, rgba);
                }
                else
                {
                    double scale = window.RenderScaling;
                    int w = Math.Max(1, (int)Math.Ceiling(view.Bounds.Width * scale));
                    int h = Math.Max(1, (int)Math.Ceiling(view.Bounds.Height * scale));
                    var frame = InvokeGetGpuFrame(view) ?? throw new InvalidOperationException($"{fileName}: null frame");
                    var bg = frame.Background;
                    using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
                    using var canvas = new SKCanvas(bmp);
                    canvas.Scale((float)scale);
                    canvas.Clear(new SKColor(bg.R, bg.G, bg.B, 255));
                    view.SoftwareRenderer!.Render(canvas, in frame, view.Bounds.Width, view.Bounds.Height, scale);
                    var info = view.SoftwareRenderer.LastFrameInfo;
                    var rgba = BgraToRgba(bmp.Bytes, w, h);
                    SaveRgbaPng(rgba, w, h, Path.Combine(folder, fileName + ".png"));
                    return new(w, h, scale, info.Triangles, info.ContourEdges,
                        info.SubmittedSegments, info.HighlightSegments, info.HitMarkers, info.SourceMarkers, "Native software 3D", rgba);
                }
            }

            void CaptureFourStyles(string folder, string prefix = "same-camera", bool parityOnSolid = false)
            {
                var metricsBefore = GeometrySceneService.Shared.Metrics;
                int gpuUploads = view.GpuSurface?.UploadCount ?? 0;
                int gpuTrajUploads = view.GpuSurface?.TrajectoryUploadCount ?? 0;
                int swUploads = view.SoftwareRenderer?.UploadCount ?? 0;
                var sceneBefore = sub.Current!.NativeScene!;
                var shots = new Dictionary<NativeGeometryStyle, CapturedFrame>();

                foreach (var style in AllStyles)
                {
                    view.SetGeometryStyle(style);
                    Pump(30);
                    shots[style] = CaptureFrame(folder, $"{prefix}-{StyleSlug(style)}",
                        alsoCheckSoftwareParity: parityOnSolid && style == NativeGeometryStyle.SolidShaded);
                }

                Require(ReferenceEquals(sub.Current!.NativeScene, sceneBefore), $"{prefix}: scene reference changed on style switch");
                Require(GeometrySceneService.Shared.Metrics.Exports == metricsBefore.Exports, $"{prefix}: style switch exported geometry");
                if (gpu)
                {
                    Require(view.GpuSurface!.UploadCount == gpuUploads && view.GpuSurface.TrajectoryUploadCount == gpuTrajUploads,
                        $"{prefix}: style switch reuploaded GPU buffers");
                }
                else
                {
                    Require((view.SoftwareRenderer?.UploadCount ?? 0) == swUploads,
                        $"{prefix}: style switch reuploaded software buffers");
                }
                Require(!shots[NativeGeometryStyle.SolidShaded].Rgba.SequenceEqual(shots[NativeGeometryStyle.Lit].Rgba),
                    $"{prefix}: Solid shaded matched Lit");
                Require(!shots[NativeGeometryStyle.SolidShaded].Rgba.SequenceEqual(shots[NativeGeometryStyle.Scientific].Rgba),
                    $"{prefix}: Solid shaded matched Scientific");
                Require(!shots[NativeGeometryStyle.SolidShaded].Rgba.SequenceEqual(shots[NativeGeometryStyle.Wireframe].Rgba),
                    $"{prefix}: Solid shaded matched Wireframe");
                Require(shots[NativeGeometryStyle.Wireframe].Triangles == 0 && shots[NativeGeometryStyle.Wireframe].ContourEdges > 0,
                    $"{prefix}: Wireframe must draw 0 triangles and >0 edges");
                Require(shots[NativeGeometryStyle.SolidShaded].Triangles > 0 && shots[NativeGeometryStyle.SolidShaded].ContourEdges > 0,
                    $"{prefix}: Solid shaded must draw triangles and contours");
                Console.WriteLine($"  [{prefix}] 4 styles distinct, 0 exports, 0 uploads; Solid tris={shots[NativeGeometryStyle.SolidShaded].Triangles}, edges={shots[NativeGeometryStyle.SolidShaded].ContourEdges}");
            }

            // ------------------------------------------------------------------
            // 1. NaI vial with 0.70 mm fill fixture (dark, light, mono, ortho)
            // ------------------------------------------------------------------
            var prev = sub.Current?.Revision;
            SetNaiVialFixture(vm);
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            WaitScene(prev, "nai-vial");
            var vialScene = sub.Current!.NativeScene!;
            var matrixPlacement = vialScene.Placements.Single(p => p.PartId == "matrix");
            Near(matrixPlacement.WorldBounds.MaxMm.Z - matrixPlacement.WorldBounds.MinMm.Z, 0.70, "vial matrix height");
            Near(matrixPlacement.WorldBounds.MinMm.Z, 50.4, "vial matrix min Z");
            Near(matrixPlacement.WorldBounds.MaxMm.Z, 51.1, "vial matrix max Z");
            string vialDir = Path.Combine(output, "nai-vial");
            view.ShowCrystal = view.ShowHousing = view.ShowSource = view.ShowShieldEnclosure = view.ShowGridFloor = true;
            view.IsOrthographic = false;
            view.ResetView();
            CaptureFourStyles(vialDir, "dark", parityOnSolid: gpu);

            // Light palette (Technical Manuscript)
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
            CaptureFourStyles(vialDir, "light");

            // Monochrome Print palette in Solid shaded: every pixel must be grayscale.
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightLaboratory);
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var mono = CaptureFrame(vialDir, "monochrome-solid-shaded");
            for (int i = 0; i < mono.Rgba.Length; i += 4)
            {
                Require(Math.Abs(mono.Rgba[i] - mono.Rgba[i + 1]) <= 1 && Math.Abs(mono.Rgba[i + 1] - mono.Rgba[i + 2]) <= 1,
                    $"Monochrome Solid shaded emitted non-gray RGB=({mono.Rgba[i]},{mono.Rgba[i + 1]},{mono.Rgba[i + 2]})");
            }
            Console.WriteLine("  [nai-vial] Monochrome Print Solid shaded verified pure grayscale.");

            // Hide housing reveals solid opaque crystal in Solid shaded.
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            view.ResetView();
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var withHousing = CaptureFrame(vialDir, "housing-shown-solid");
            view.ShowHousing = false;
            var noHousing = CaptureFrame(vialDir, "housing-hidden-solid");
            Require(!withHousing.Rgba.SequenceEqual(noHousing.Rgba), "Hiding housing did not reveal solid crystal");
            view.ShowHousing = true;

            // Front orthographic 0.70 mm vial fill close-up (Lit vs Solid shaded).
            view.IsOrthographic = true;
            view.ShowGridFloor = false;
            view.SetFrontView();
            Wheel(window, view, 30);
            double dy = (50.75 - 24.7) * view.Bounds.Height / (SpanAtUnitDistance * view.CameraDistance);
            Drag(window, view, new Point(300, 250), new Point(300, 250 + dy), left: false);
            view.SetGeometryStyle(NativeGeometryStyle.Lit);
            CaptureFrame(vialDir, "vial-ortho-lit");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var vialSolid = CaptureFrame(vialDir, "vial-ortho-solid-shaded");
            int redRows = Enumerable.Range(0, vialSolid.Height).Count(y =>
            {
                var (r, g, b) = Pixel(vialSolid, vialSolid.Width / 2, y);
                return r > 120 && r > g + 45 && r > b + 45;
            });
            double expectedRows = 0.70 * vialSolid.Height / (SpanAtUnitDistance * view.CameraDistance);
            Require(Math.Abs(redRows - expectedRows) <= 2.5,
                $"Solid shaded 0.70 mm vial fill visible rows={redRows}, expected ~{expectedRows:F2}");
            Console.WriteLine($"  [nai-vial] 0.70 mm matrix visible through translucent container in Solid shaded: {redRows} rows (expected {expectedRows:F2}).");

            // ------------------------------------------------------------------
            // 2. Real matched Co-60 trace with tracks in front of and behind opaque object
            // ------------------------------------------------------------------
            string traceDir = Path.Combine(output, "matched-co60-trace");
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.CyberSlate);
            view.ShowCrystal = view.ShowHousing = view.ShowSource = view.ShowShieldEnclosure = view.ShowGridFloor = true;
            view.IsOrthographic = false;
            view.ResetView();
            vm.Threads = 1;
            Require(vm.SelectedNuclide.Id.Contains("Co", StringComparison.OrdinalIgnoreCase),
                $"Expected default Co-60 nuclide, got {vm.SelectedNuclide.Id}");
            var traceBatch = RecordCo60Trace(vm);
            vm.ApplyRecordedTrace(traceBatch, append: false);
            var rawJsonBefore = JsonSerializer.Serialize(vm.RawTrajectories);
            var worldIdBefore = vm.RecordedEvents.Batches[0].Identity.WorldIdentity;
            Require(worldIdBefore.CompareWith(vialScene.Status.WorldIdentity).IsMatched,
                "Real Co-60 trace did not match native scene world identity");
            vm.SelectNextTrajectory();
            var evt0 = vm.SelectedTrajectoryEvent!;
            var track0 = evt0.Tracks.First(t => t.Steps.Count > 1 && TrajectoryParticles.Classify(t.Particle) != null);
            vm.SelectedTrack = track0;
            vm.ShowAllTrajectories = true;
            // Prime one frame so initial trajectory buffer upload happens before style-switch invariance checks.
            CaptureFrame(traceDir, "co60-prime");
            CaptureFourStyles(traceDir, "co60-all");
            vm.ShowAllTrajectories = false;
            vm.SelectedTrajectoryEvent = evt0;
            vm.SelectedTrack = track0;
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var solidEvt0 = CaptureFrame(traceDir, "co60-event0-solid-shaded");
            Require(solidEvt0.SubmittedSegments > 0 && solidEvt0.HighlightSegments > 0,
                "Co-60 event #0 selected track missing in Solid shaded");
            Require(rawJsonBefore == JsonSerializer.Serialize(vm.RawTrajectories) &&
                    vm.EventHeading == "Event #0" &&
                    vm.EventDeposit == $"{evt0.TotalEdepKeV:G} keV in detector" &&
                    badge.Text!.Contains("Matched to run"),
                $"Co-60 trace metadata/trust changed in Solid shaded: heading='{vm.EventHeading}', badge='{badge.Text}'");
            Console.WriteLine($"  [matched-co60-trace] Nuclide={vm.SelectedNuclide.Id}, events={vm.RawTrajectories.Count}, digest={worldIdBefore.PhysicalDigest}, badge='{badge.Text}'");

            // Depth occlusion test: track spanning in front of AND behind opaque detector housing in Solid shaded vs Lit.
            vm.ShowHits = true;
            vm.ShowSourcePoints = true;
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            vm.ColorSettings.GammaTrackColor = Colors.Lime;
            vm.ColorSettings.GammaTrackThickness = 4.0;
            view.ShowGridFloor = false;
            view.IsOrthographic = true;
            view.SetFrontView(); // yaw = PI -> Back=(0,-1,0), Right=(+1,0,0): camera at -Y looking toward +Y (in front: Y < -40; behind: Y > +40)
            var synthEvents = new List<EventTrajectory>
            {
                new()
                {
                    EventId = 0, TotalEdepKeV = 100,
                    Tracks =
                    [
                        // Behind opaque detector housing (Y = +55, spans X across center Z = 0) with hit behind housing at X = +20
                        new() { TrackId = 1, Particle = "gamma", Steps = [Step(-70, 55, 0), Step(20, 55, 0, 20), Step(70, 55, 0)] },
                        // In front of opaque detector housing (Y = -55, spans X across center Z = +18 mm) with hit in front at X = +20
                        new() { TrackId = 2, Particle = "gamma", Steps = [Step(-70, -55, 18), Step(20, -55, 18, 20), Step(70, -55, 18)] },
                        // Passing behind housing with Z = -18 (electron red)
                        new() { TrackId = 3, Particle = "e-", Steps = [Step(-70, 55, -18), Step(70, 55, -18)] }
                    ]
                }
            };
            vm.ApplyRecordedTrace(EventSnapshotBuilder.CreateBatch(synthEvents,
                EventBatchIdentity.CreateUnknown(1, 1, "depth-front-back") with { WorldIdentity = vialScene.Status.WorldIdentity! }), append: false);
            vm.ShowAllTrajectories = true;
            view.ShowHousing = true;
            view.ShowCrystal = true;
            view.ShowSource = true;
            view.SetGeometryStyle(NativeGeometryStyle.Lit);
            var depthLit = CaptureFrame(traceDir, "depth-front-back-lit");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var depthSolid = CaptureFrame(traceDir, "depth-front-back-solid-shaded");
            view.ShowHousing = false;
            view.ShowCrystal = false;
            var depthExposed = CaptureFrame(traceDir, "depth-front-back-exposed");

            double ppm = depthSolid.Height / (SpanAtUnitDistance * view.CameraDistance);
            int cx = depthSolid.Width / 2;
            int yBehind = (int)Math.Round(depthSolid.Height / 2.0 + 24.7 * ppm);
            int yFront = (int)Math.Round(depthSolid.Height / 2.0 + (24.7 - 18.0) * ppm);
            bool HasLime(CapturedFrame f, int y) => Enumerable.Range(y - 4, 9).Any(py =>
            {
                if (py < 0 || py >= f.Height) return false;
                var (r, g, b) = Pixel(f, cx, py);
                return g > 170 && r < 80 && b < 80;
            });
            Require(HasLime(depthSolid, yFront), "Track in front of opaque detector disappeared in Solid shaded");
            Require(!HasLime(depthSolid, yBehind), "Track behind opaque detector leaked through in Solid shaded");
            Require(HasLime(depthExposed, yBehind), "Control track behind detector was not visible with detector hidden");
            // Outside detector width (Y = -60 mm), even the behind track should be visible in Solid shaded!
            int xOutside = cx - (int)Math.Round(60 * ppm);
            Require(Enumerable.Range(yBehind - 4, 9).Any(py =>
            {
                var (r, g, b) = Pixel(depthSolid, xOutside, py);
                return g > 170 && r < 80 && b < 80;
            }), "Behind track segment extending past detector silhouette disappeared in Solid shaded");
            // Hit markers at X = +20 mm: front marker visible, behind marker occluded by opaque detector.
            int xHit = cx + (int)Math.Round(20 * ppm);
            bool HasYellow(CapturedFrame f, int y) => Enumerable.Range(y - 5, 11).Any(py =>
                Enumerable.Range(xHit - 5, 11).Any(px =>
                {
                    if (px < 0 || py < 0 || px >= f.Width || py >= f.Height) return false;
                    var (r, g, b) = Pixel(f, px, py);
                    return r > 180 && g > 180 && b < 80;
                }));
            Require(HasYellow(depthSolid, yFront), "Hit marker in front of opaque detector disappeared in Solid shaded");
            Require(!HasYellow(depthSolid, yBehind), "Hit marker behind opaque detector leaked through in Solid shaded");
            Require(HasYellow(depthExposed, yBehind), "Control hit marker behind detector was not visible with detector hidden");
            // In Lit mode, translucent housing still lets behind track tint through (higher green than pure housing or different from Solid).
            Require(!depthLit.Rgba.SequenceEqual(depthSolid.Rgba), "Lit and Solid shaded depth test frames matched unexpectedly");
            Console.WriteLine("  [matched-co60-trace] Front track & hit marker visible, behind track & hit marker occluded by opaque detector and visible past silhouette.");

            // Clear trace before next fixtures.
            vm.ClearTrajectories();
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            view.ShowCrystal = view.ShowHousing = view.ShowSource = view.ShowShieldEnclosure = view.ShowGridFloor = true;
            view.IsOrthographic = false;

            // ------------------------------------------------------------------
            // 3. HPGe active and dead regions
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            vm.SelectedDetectorPresetId = "hpge-bulletized";
            vm.SourceGeometry = "point_disk";
            vm.SelectedEncapsulationPresetIndex = 0;
            vm.DetectorYMm = 0;
            vm.StandoffDistanceMm = 10;
            WaitScene(prev, "hpge-bulletized");
            string hpgeDir = Path.Combine(output, "hpge-bulletized");
            view.ResetView();
            CaptureFourStyles(hpgeDir, "default");

            // Hide housing reveals solid active crystal.
            view.ShowHousing = false;
            view.SetGeometryStyle(NativeGeometryStyle.Lit);
            CaptureFrame(hpgeDir, "active-crystal-lit");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var hpgeActive = CaptureFrame(hpgeDir, "active-crystal-solid-shaded");
            Require(hpgeActive.Triangles > 0, "HPGe active crystal missing with housing hidden");
            view.ShowHousing = true;

            // Direct interior look at DeadLayer_Phys inside CryoVacuum_Phys (above Cu cup at Z = 24.6, below CryoFront at Z = 31.1).
            var hpgeScene = sub.Current!.NativeScene!;
            CaptureHpgeDeadLayerDirect(softwareParity, view, hpgeScene, vm, hpgeDir, gpu, adapterTag);

            // ------------------------------------------------------------------
            // 4. Inverted Type M foil
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            SetTypeMInverted(vm);
            WaitScene(prev, "type-m-inverted");
            var foilScene = sub.Current!.NativeScene!;
            string foilDir = Path.Combine(output, "type-m-inverted");
            view.ResetView();
            CaptureFourStyles(foilDir, "default");

            view.ShowCrystal = view.ShowHousing = view.ShowGridFloor = false;
            view.IsOrthographic = true;
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var env = foilScene.Placements.Single(p => p.Descriptor.GetProperty("name").GetString() == "FoilDisk_Envelope_Phys");
            var marker = foilScene.EmissionRegions.EnumerateArray().Single();
            var mCenter = marker.GetProperty("centerMm").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            var actualMarker = new Vec3D(mCenter[0], mCenter[1], mCenter[2]);
            var ink = vm.ColorSettings.SourceActiveColor;
            foreach (int side in new[] { 1, -1 })
            {
                if (side > 0) view.SetTopView(); else view.SetBottomView();
                var f = CaptureFrame(foilDir, side > 0 ? "isolated-solid-top" : "isolated-solid-bottom");
                double fPpm = f.Height / (SpanAtUnitDistance * view.CameraDistance);
                int mx = (int)Math.Round(f.Width / 2.0 + actualMarker.X * fPpm);
                int my = (int)Math.Round(f.Height / 2.0 - side * actualMarker.Y * fPpm);
                bool foundMarker = Enumerable.Range(my - 4, 9).Any(py => Enumerable.Range(mx - 4, 9).Any(px =>
                {
                    if (px < 0 || py < 0 || px >= f.Width || py >= f.Height) return false;
                    var (r, g, b) = Pixel(f, px, py);
                    return r > 150 && r > g + 40 && r > b + 40;
                }));
                Require(foundMarker, $"Type M inverted emission marker obscured in Solid shaded (side={side}, ink={ink})");
            }
            Console.WriteLine("  [type-m-inverted] 4 thin translucent layers and interior zero-thickness emission marker legible from both sides in Solid shaded.");

            // ------------------------------------------------------------------
            // 5. Counting Room on Table (+ thin 25.4 um Al foil)
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            view.ShowCrystal = view.ShowHousing = view.ShowSource = view.ShowShieldEnclosure = view.ShowGridFloor = true;
            view.IsOrthographic = false;
            vm.SelectedDetectorPresetId = "nai-3x3";
            vm.SelectedEncapsulationPresetIndex = 0;
            vm.DetectorTiltThetaDeg = vm.DetectorAzimuthPhiDeg = 0;
            vm.SourceTiltThetaDeg = vm.SourceAzimuthPhiDeg = 0;
            vm.DetectorYMm = 0;
            vm.SourceGeometry = "cylinder_vial";
            vm.VialOuterRadiusMm = 11;
            vm.VialHeightMm = 50;
            vm.ContainerWallMm = 1;
            vm.MatrixFillHeightMm = 0.70;
            vm.StandoffDistanceMm = 10;
            vm.ShieldEnclosureMode = "none";
            vm.SurroundingsMode = "counting_room";
            vm.EnvironmentCustomObjects.Clear();
            vm.EnvironmentCustomObjects.Add(new()
            {
                Id = "thin-al", Name = "25.4 µm Al", Shape = "box", MaterialId = "G4_Al",
                SizeXMm = 80, SizeYMm = 90, SizeZMm = 0.0254, ZMm = 185
            });
            WaitScene(prev, "counting-room");
            var roomScene = sub.Current!.NativeScene!;
            Require(roomScene.Placements.Count(p => p.PartId == "room") == 6 &&
                    roomScene.Placements.Any(p => p.PartId == "bench"),
                "Counting Room missing native room walls or tabletop");
            string roomDir = Path.Combine(output, "counting-room");
            view.ResetView();
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            CaptureFourStyles(roomDir, "dark", parityOnSolid: gpu);
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
            CaptureFourStyles(roomDir, "light");

            // Closer tabletop shot so the opaque Bench creases and detector resting on the tabletop are unmistakably clear.
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            Wheel(window, view, 14);
            view.SetGeometryStyle(NativeGeometryStyle.Lit);
            CaptureFrame(roomDir, "tabletop-closeup-lit");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            CaptureFrame(roomDir, "tabletop-closeup-solid-shaded");
            // Verify ShowShieldEnclosure hides Room & Bench in Solid shaded too.
            view.ShowShieldEnclosure = false;
            var roomHidden = CaptureFrame(roomDir, "enclosure-hidden-solid-shaded");
            Require(roomHidden.Triangles < withHousing.Triangles * 4 && roomHidden.Triangles > 0, "Unexpected triangle count hiding room");
            view.ShowShieldEnclosure = true;

            // ------------------------------------------------------------------
            // 6. Custom shapes, cyan selection cue, overlap warning in Solid shaded
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            vm.SurroundingsMode = "open_atmosphere";
            vm.EnvironmentCustomObjects.Clear();
            foreach (var obj in new EnvironmentCustomObject[]
            {
                new() { Id = "box", Shape = "box", SizeXMm = 32, SizeYMm = 42, SizeZMm = 42, XMm = -110, RotZDeg = 27 },
                new() { Id = "tube", Shape = "tube", InnerRadiusMm = 12, OuterRadiusMm = 21, HeightMm = 34,
                    StartPhiDeg = 30, DeltaPhiDeg = 200, XMm = 90, RotXDeg = 15 },
                new() { Id = "intersect", Shape = "box", SizeXMm = 28, SizeYMm = 32, SizeZMm = 40, XMm = -120, RotZDeg = -16 }
            }) vm.EnvironmentCustomObjects.Add(obj);
            WaitScene(prev, "custom-shapes");
            string customDir = Path.Combine(output, "custom-shapes");
            view.ResetView();
            view.ObjectFilter = new ObjectPreview("tube", System.Collections.Immutable.ImmutableHashSet<string>.Empty);
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            var customSolid = CaptureFrame(customDir, "solid-shaded-selected-overlap");
            int redWarnPixels = Enumerable.Range(0, customSolid.Rgba.Length / 4)
                .Count(i => customSolid.Rgba[i * 4] > 140 && customSolid.Rgba[i * 4 + 1] < 90 && customSolid.Rgba[i * 4 + 2] < 90);
            int cyanSelPixels = Enumerable.Range(0, customSolid.Rgba.Length / 4)
                .Count(i => customSolid.Rgba[i * 4] < 90 && customSolid.Rgba[i * 4 + 1] > 180 && customSolid.Rgba[i * 4 + 2] > 180);
            Require(redWarnPixels > 20, $"Expected overlap warning red pixels in Solid shaded, got {redWarnPixels}");
            Require(cyanSelPixels > 10, $"Expected cyan selection outline pixels in Solid shaded, got {cyanSelPixels}");
            Console.WriteLine($"  [custom-shapes] Overlap red={redWarnPixels}, selection cyan={cyanSelPixels}.");

            Console.WriteLine($"PASS Phase 3 visual matrix ({adapterTag}).");
        }
        finally { window.Close(); Pump(250); }
    }

    private static void CaptureHpgeDeadLayerDirect(
        NativeGeometrySoftwareRenderer sw, EventDisplay3DControl view, NativeGeometryScene scene,
        MainViewModel vm, string folder, bool gpu, string adapterTag)
    {
        // Render directly from inside CryoVacuum_Phys (between DeadLayer top Z=24.6 and CryoFront bottom Z=31.1).
        var crystal = scene.Placements.Single(p => p.PartId == "crystal");
        var origin = crystal.WorldBounds.CenterMm;
        var eye = new Vector3(24f, 18f, 29.5f) - new Vector3((float)origin.X, (float)origin.Y, (float)origin.Z);
        var target = new Vector3(0f, 0f, 20f) - new Vector3((float)origin.X, (float)origin.Y, (float)origin.Z);
        var cam = LookAtClip(eye, target, Vector3.UnitZ, 640, 480, 1f, 200f);
        var back = Vector3.Normalize(eye - target);
        var palette = vm.ColorSettings;
        var objects = new Dictionary<string, EnvironmentCustomObject>();
        var warnings = vm.GetGeometryWarningSummary();

        // Compare DeadLayer directly with Housing=true (Dead visible from inside vacuum) in SolidShaded vs Lit.
        foreach (var style in new[] { NativeGeometryStyle.Lit, NativeGeometryStyle.SolidShaded })
        {
            var appearance = new NativeGeometryAppearance(palette, style, Crystal: true, Housing: true, Source: false,
                Enclosure: false, Custom: false, ObjectPreview.Default, objects, warnings);
            var frame = new NativeGeometryGlFrame(scene, origin, cam.ViewProjection, eye, back, false,
                Vector3.Zero, 10f, palette.BackgroundColor, appearance, ShowGrid: false, Trajectories: null);
            using var bmp = new SKBitmap(new SKImageInfo(640, 480, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(bmp);
            canvas.Clear(new SKColor(palette.BackgroundColor.R, palette.BackgroundColor.G, palette.BackgroundColor.B, 255));
            sw.Render(canvas, in frame, 640, 480, 1.0);
            var rgba = BgraToRgba(bmp.Bytes, 640, 480);
            SaveRgbaPng(rgba, 640, 480, Path.Combine(folder, $"dead-interior-{StyleSlug(style)}.png"));
            if (style == NativeGeometryStyle.SolidShaded)
            {
                // Center pixel should hit the opaque dimmed DeadLayer_Phys cap (blue-ish hue from default crystal #0284C7).
                int off = (240 * 640 + 320) * 4;
                Require(rgba[off + 2] > rgba[off] + 15,
                    $"Interior HPGe dead layer center pixel unexpected RGB=({rgba[off]},{rgba[off + 1]},{rgba[off + 2]})");
                Console.WriteLine($"  [hpge-bulletized] Interior DeadLayer_Phys center RGB=({rgba[off]},{rgba[off + 1]},{rgba[off + 2]}) in Solid shaded.");
            }
        }
    }

    private static void CheckParityWithSoftware(
        NativeGeometrySoftwareRenderer sw, EventDisplay3DControl view,
        int width, int height, double scale, byte[] glRgba, string folder, string name)
    {
        var frame = InvokeGetGpuFrame(view);
        if (frame is not { } f) return;
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Scale((float)scale);
        canvas.Clear(new SKColor(f.Background.R, f.Background.G, f.Background.B, 255));
        sw.Render(canvas, in f, view.Bounds.Width, view.Bounds.Height, scale);
        var swRgba = BgraToRgba(bmp.Bytes, width, height);
        SaveRgbaPng(swRgba, width, height, Path.Combine(folder, $"{name}-software-parity.png"));

        long sumDiff = 0;
        int over25 = 0;
        int pixels = width * height;
        var diff = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++)
        {
            int o = i * 4;
            int dr = Math.Abs(glRgba[o] - swRgba[o]);
            int dg = Math.Abs(glRgba[o + 1] - swRgba[o + 1]);
            int db = Math.Abs(glRgba[o + 2] - swRgba[o + 2]);
            sumDiff += dr + dg + db;
            int max = Math.Max(dr, Math.Max(dg, db));
            if (max > 25) over25++;
            diff[o] = (byte)Math.Min(255, dr * 4);
            diff[o + 1] = (byte)Math.Min(255, dg * 4);
            diff[o + 2] = (byte)Math.Min(255, db * 4);
            diff[o + 3] = 255;
        }
        SaveRgbaPng(diff, width, height, Path.Combine(folder, $"{name}-gl-sw-diff4x.png"));
        double mad = sumDiff / (double)(pixels * 3);
        double pctOver25 = 100.0 * over25 / pixels;
        Console.WriteLine($"  [parity {name}] GL vs Software MAD={mad:F2}/255, pixels>25={pctOver25:F2}%");
        Require(mad < 8.0, $"GL vs Software parity diverged on {name}: MAD={mad:F2}");
    }

    private static void RunUiAndRecovery(string output)
    {
        string[] expectedLabels = ["Lit", "Scientific", "Wireframe", "Solid shaded"];
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetNaiVialFixture(vm);
        try
        {
            Show(main, 1360, 860);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var dock = Find<ViewportHudDock>(main, "ViewportDock3D");
            var themeBtn = dock.FindControl<Button>("BtnThemeColors")!;
            var themeFlyout = (Flyout)themeBtn.Flyout!;
            var dockPicker = (ColorThemePickerControl)themeFlyout.Content!;
            var dockCombo = dockPicker.FindControl<ComboBox>("GeometryStyleSelector")!;
            var viewMenu = Find<MenuItem>(main, "ViewMenu");
            var threeDMenu = Child(viewMenu, "3D");
            var styleMenu = Child(threeDMenu, "Geometry style");

            Until(() => view.IsNativeGpuVisible, "Main GPU ready");
            Require(view.GeometryStyle == NativeGeometryStyle.Lit, "Default style must remain Lit");
            Require(NativeGeometryStyles.Supported.Select(o => o.Label).SequenceEqual(expectedLabels),
                "Expected 4 native styles including Solid shaded");

            // Main Theme & colors pop-out shows all 4 styles.
            themeFlyout.ShowAt(themeBtn);
            Pump(100);
            var comboLabels = dockCombo.Items.OfType<ComboBoxItem>().Select(i => i.Content?.ToString()).ToArray();
            Require(comboLabels.SequenceEqual(expectedLabels), $"Theme & colors labels mismatch: [{string.Join(", ", comboLabels)}]");
            dockCombo.SelectedItem = dockCombo.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle s && s == NativeGeometryStyle.SolidShaded);
            Pump(100);
            Require(view.GeometryStyle == NativeGeometryStyle.SolidShaded, "Main did not switch to Solid shaded");
            CapturePopup(dockCombo, output, "main-theme-colors-solid-shaded.png");
            themeFlyout.Hide();

            // View → 3D → Geometry style synced to Solid shaded.
            viewMenu.Open(); Pump(40);
            threeDMenu.Open(); Pump(40);
            styleMenu.Open(); Pump(80);
            var menuItems = Items(styleMenu);
            Require(menuItems.Select(i => i.Header?.ToString()).SequenceEqual(expectedLabels) &&
                    menuItems.Single(i => i.Header?.ToString() == "Solid shaded").IsChecked &&
                    menuItems.Count(i => i.IsChecked) == 1,
                "View menu did not reflect Solid shaded");
            CaptureMenuPopup(styleMenu, output, "main-view-3d-style-menu-solid-shaded.png");
            styleMenu.Close(); threeDMenu.Close(); viewMenu.Close();
            Find<Menu>(main, "MainMenuBar").Close();

            // Backend recovery within host preserves Solid shaded!
            int uploadsBefore = view.GpuSurface!.UploadCount;
            view.SimulateContextLoss();
            Require(view.IsNativeSoftware3DVisible && view.GeometryStyle == NativeGeometryStyle.SolidShaded,
                $"Context loss lost Solid shaded style: sw={view.IsNativeSoftware3DVisible}, style={view.GeometryStyle}");
            Until(() => view.IsNativeGpuVisible && !view.IsNativeSoftware3DVisible, "GPU recovery after context loss");
            Require(view.GeometryStyle == NativeGeometryStyle.SolidShaded && view.ClassicDrawCount == 0,
                $"GPU recovery lost Solid shaded style or drew Classic: style={view.GeometryStyle}, classic={view.ClassicDrawCount}");
            Console.WriteLine("PASS backend recovery (context loss -> Native software 3D -> GPU) preserved Solid shaded with 0 Classic draws.");

            // Setup independence.
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 840);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Until(() => draft.IsNativeGpuVisible, "Setup GPU ready");
                Require(draft.GeometryStyle == NativeGeometryStyle.Lit && view.GeometryStyle == NativeGeometryStyle.SolidShaded,
                    "Setup did not default independently to Lit");
                var previewBtn = Find<Button>(setup, "PreviewColors");
                var previewFlyout = (Flyout)previewBtn.Flyout!;
                var setupCombo = ((ColorThemePickerControl)previewFlyout.Content!).FindControl<ComboBox>("GeometryStyleSelector")!;
                previewFlyout.ShowAt(previewBtn);
                Pump(100);
                Require(setupCombo.Items.OfType<ComboBoxItem>().Select(i => i.Content?.ToString()).SequenceEqual(expectedLabels),
                    "Setup Appearance missing Solid shaded");
                setupCombo.SelectedItem = setupCombo.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle s && s == NativeGeometryStyle.SolidShaded);
                Pump(80);
                CapturePopup(setupCombo, output, "setup-appearance-solid-shaded.png");
                previewFlyout.Hide();
                view.SetGeometryStyle(NativeGeometryStyle.Wireframe);
                Pump(60);
                Require(draft.GeometryStyle == NativeGeometryStyle.SolidShaded && view.GeometryStyle == NativeGeometryStyle.Wireframe,
                    "Main and Setup did not stay independent with Solid shaded");
                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { if (setup.IsVisible) setup.Close(); }
            Console.WriteLine("PASS Main and Setup UI controls, default Lit, sync, and independence for Solid shaded.");
        }
        finally { main.Close(); Pump(200); }
    }

    private static void RunWatchdogFallback(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetNaiVialFixture(vm);
        try
        {
            Show(main, 1280, 820);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            Until(() => view.ActiveNativeScene is not null, "native scene loaded before watchdog");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            Until(() => view.GpuFallbackReason is not null && view.IsNativeSoftware3DVisible, "no-frame watchdog into Software 3D");
            Require(view.GeometryStyle == NativeGeometryStyle.SolidShaded && view.ClassicDrawCount == 0,
                $"Watchdog fallback lost Solid shaded or drew Classic: style={view.GeometryStyle}, classic={view.ClassicDrawCount}");
            Console.WriteLine("PASS no-frame watchdog fallback preserved Solid shaded in Native software 3D with 0 Classic draws.");
        }
        finally { main.Close(); Pump(200); }
    }

    private static void RunBench(string output, bool gpu, string adapterTag)
    {
        var vm = new MainViewModel();
        SetNaiVialFixture(vm);
        var view = new EventDisplay3DControl { DataContext = vm };
        var window = new Window { Title = $"Phase 3 bench ({adapterTag})", SystemDecorations = SystemDecorations.None,
            Content = new Grid { Children = { view } } };
        var label = new TextBlock();
        using var sub = ViewportSceneSubscription.Connect(window, view, new Border { Child = label }, label,
            vm, SceneScopeId.ForMain($"p3-bench-{adapterTag}"), threeDimensional: true)!;
        const uint continuous = 0x80000000, displayRequired = 2;
        SetThreadExecutionState(continuous | displayRequired);
        try
        {
            Show(window, 1280, 720, activated: true);
            if (window.RenderScaling != 1.5)
            {
                window.Width = 1920 / window.RenderScaling;
                window.Height = 1080 / window.RenderScaling;
                window.UpdateLayout();
            }
            Until(() => gpu ? view.IsNativeGpuVisible : view.IsNativeSoftware3DVisible, "bench first frame");
            var scene = sub.Current!.NativeScene!;
            var batch = CreateSyntheticBatch(1000, scene.Identity);
            vm.ApplyRecordedTrace(batch, append: false);
            view.ResetView();
            Pump(150);

            int warmMs = gpu ? 3000 : 1000;
            int sampleMs = gpu ? 10000 : 5000;
            var results = new List<object>();

            foreach (var style in new[] { NativeGeometryStyle.Lit, NativeGeometryStyle.SolidShaded })
            {
                view.SetGeometryStyle(style);
                view.ResetView();
                Pump(150);
                var metricsBefore = GeometrySceneService.Shared.Metrics;
                int staticUploads = view.GpuSurface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0;
                int trackUploads = view.GpuSurface?.TrajectoryUploadCount ?? 0;
                int builds = view.TrajectoryBuildCount;
                var summary = RunOrbitBenchTrial(window, view, gpu ? view.GpuSurface : null, warmMs, sampleMs);
                Require(GeometrySceneService.Shared.Metrics == metricsBefore &&
                        (view.GpuSurface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0) == staticUploads &&
                        (view.GpuSurface?.TrajectoryUploadCount ?? 0) == trackUploads &&
                        view.TrajectoryBuildCount == builds,
                    $"Bench orbit ({adapterTag}/{style}) triggered exports or uploads");
                results.Add(new { adapter = adapterTag, style = NativeGeometryStyles.GetLabel(style), summary.Samples,
                    summary.AnimP50, summary.AnimP95, summary.AnimP99,
                    summary.InnerLabel, summary.InnerP50, summary.InnerP95, summary.InnerP99 });
                Console.WriteLine($"  BENCH {adapterTag} | {NativeGeometryStyles.GetLabel(style),-12} | n={summary.Samples,4} | " +
                    $"anim p50/p95/p99={summary.AnimP50:F2}/{summary.AnimP95:F2}/{summary.AnimP99:F2} ms | " +
                    $"{summary.InnerLabel} p50/p95/p99={summary.InnerP50:F3}/{summary.InnerP95:F3}/{summary.InnerP99:F3} ms");
            }
            File.WriteAllText(Path.Combine(output, "bench.json"),
                JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally { window.Close(); SetThreadExecutionState(continuous); Pump(200); }
    }

    private static (int Samples, double AnimP50, double AnimP95, double AnimP99,
        string InnerLabel, double InnerP50, double InnerP95, double InnerP99) RunOrbitBenchTrial(
        Window window, EventDisplay3DControl view, NativeGeometryGlSurface? surface, int warmMs, int sampleMs)
    {
        var watch = new Stopwatch();
        var animTimes = new List<double>();
        var innerMs = new List<double>();
        int observedSwFrame = view.SoftwareRenderer?.FrameCount ?? 0;
        void OnGl(NativeGeometryGlFrameInfo info)
        {
            if (watch.Elapsed.TotalMilliseconds is var t && t >= warmMs && t <= warmMs + sampleMs)
                innerMs.Add(info.CpuRenderMs);
        }
        if (surface is not null) surface.FrameRendered += OnGl;
        var center = new Point(600, 330);
        using var pointer = new Avalonia.Input.Pointer(88, PointerType.Mouse, true);
        var loop = new DispatcherFrame();
        Press(window, view, pointer, center, left: true);
        try
        {
            using var timeout = DispatcherTimer.RunOnce(() => loop.Continue = false, TimeSpan.FromMilliseconds(warmMs + sampleMs + 5000));
            watch.Start();
            void Animate(TimeSpan _)
            {
                if (!loop.Continue) return;
                double elapsed = watch.Elapsed.TotalMilliseconds;
                if (elapsed >= warmMs && elapsed <= warmMs + sampleMs) animTimes.Add(elapsed);
                if (surface is null && view.SoftwareRenderer is { } sw && sw.FrameCount > observedSwFrame)
                {
                    observedSwFrame = sw.FrameCount;
                    if (elapsed >= warmMs && elapsed <= warmMs + sampleMs) innerMs.Add(sw.LastFrameInfo.CpuRenderMs);
                }
                Move(window, view, pointer,
                    center + new Vector(82 * Math.Sin(elapsed / 680), 24 * Math.Sin(elapsed / 1300)), left: true);
                if (elapsed < warmMs + sampleMs) window.RequestAnimationFrame(Animate);
                else loop.Continue = false;
            }
            window.RequestAnimationFrame(Animate);
            Dispatcher.UIThread.PushFrame(loop);
        }
        finally
        {
            if (surface is not null) surface.FrameRendered -= OnGl;
            Release(window, view, pointer, center, left: true);
        }
        var intervals = animTimes.Skip(1).Select((t, i) => t - animTimes[i]).Order().ToArray();
        var inner = innerMs.Order().ToArray();
        static double Pct(double[] s, double p) => s.Length == 0 ? 0 : s[(int)Math.Round((s.Length - 1) * p)];
        return (intervals.Length, Pct(intervals, 0.5), Pct(intervals, 0.95), Pct(intervals, 0.99),
            surface is not null ? "cpu_submit_ms" : "cpu_raster_ms",
            Pct(inner, 0.5), Pct(inner, 0.95), Pct(inner, 0.99));
    }

    private static (McaSpectrum Spectrum, ImmutableEventBatch Batch) RecordCo60TraceRaw(MainViewModel vm)
    {
        using var service = new Geant4SimulationService();
        var config = vm.CreateSimulationConfig(731, 48, recordTrajectories: true, maxTrajectories: 48, threads: 1);
        config.RestorePrngAfterRun = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var task = service.RunSimulationWithEventsAsync(config, cts.Token);
        while (!task.IsCompleted) Pump(25);
        var res = task.GetAwaiter().GetResult();
        return (res.Spectrum, res.TraceBatch ?? throw new InvalidOperationException("Missing trace batch identity"));
    }

    private static ImmutableEventBatch RecordCo60Trace(MainViewModel vm) => RecordCo60TraceRaw(vm).Batch;

    private static ImmutableEventBatch CreateSyntheticBatch(int steps, ConstructedWorldIdentity world)
    {
        string[] kinds = ["gamma", "e-", "e+", "alpha"];
        var random = new Random(606);
        var events = new List<EventTrajectory>();
        for (int i = 0; i < steps / 100; i++)
        {
            var track = new TrackTrajectory { TrackId = 1, Particle = kinds[i % kinds.Length], InitialEnergyKeV = 511 };
            double x = random.NextDouble() * 60 - 30, y = 20 + random.NextDouble() * 60, z = random.NextDouble() * 70 - 35;
            var initial = (x, y, z);
            for (int j = 0; j < 100; j++)
            {
                double t = j / 99d;
                track.Steps.Add(Step(initial.x + 16 * Math.Sin(i + t * 5), initial.y + 45 * t,
                    initial.z + 32 * t, j % 6 == 0 && j > 0 ? j / 4d : 0));
            }
            events.Add(new() { EventId = i, Tracks = [track], TotalEdepKeV = i % 3 == 0 ? 0 : 100 });
        }
        return EventSnapshotBuilder.CreateBatch(events,
            EventBatchIdentity.CreateUnknown(1, events.Count, $"synthetic-{steps}") with { WorldIdentity = world });
    }

    private static TrajectoryStep Step(double x, double y, double z, double deposit = 0) =>
        new() { X = x, Y = y, Z = z, EdepKeV = deposit, Process = "synthetic", Volume = "synthetic" };

    private static void SetNaiVialFixture(MainViewModel vm)
    {
        vm.SelectedDetectorPresetId = "nai-3x3";
        vm.EnvironmentPresetId = "bare";
        vm.SurroundingsMode = "open_atmosphere";
        vm.ShieldEnclosureMode = "none";
        vm.EnvironmentCustomObjects.Clear();
        vm.SourceInWell = false;
        vm.SelectedEncapsulationPresetIndex = 0;
        vm.DetectorTiltThetaDeg = vm.DetectorAzimuthPhiDeg = 0;
        vm.SourceTiltThetaDeg = vm.SourceAzimuthPhiDeg = 0;
        vm.SourceGeometry = "cylinder_vial";
        vm.ContainerWallMm = 1;
        vm.VialOuterRadiusMm = 11;
        vm.VialHeightMm = 50;
        vm.StandoffDistanceMm = 10;
        vm.MatrixFillHeightMm = 0.70;
        vm.DetectorYMm = 0;
    }

    private static void SetTypeMInverted(MainViewModel vm)
    {
        vm.SelectedDetectorPresetId = "nai-3x3";
        vm.EnvironmentPresetId = "bare";
        vm.SurroundingsMode = "open_atmosphere";
        vm.ShieldEnclosureMode = "none";
        vm.EnvironmentCustomObjects.Clear();
        vm.SourceInWell = false;
        vm.SourceGeometry = "point_disk";
        vm.SelectedEncapsulationPresetIndex = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        vm.EncapsulationInverted = true;
        vm.DetectorYMm = 0;
        vm.DetectorTiltThetaDeg = 19;
        vm.DetectorAzimuthPhiDeg = 29;
        vm.SourceTiltThetaDeg = 11;
        vm.SourceAzimuthPhiDeg = -13;
        vm.StandoffDistanceMm = 14.66;
    }

    private static (Matrix4x4 ViewProjection, Vector3 Eye) LookAtClip(
        Vector3 eye, Vector3 target, Vector3 upHint, double w, double h, float near, float far)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, upHint);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView((float)(44 * Math.PI / 180), (float)(w / h), near, far);
        return (view * proj, eye);
    }

    private static NativeGeometryGlFrame? InvokeGetGpuFrame(EventDisplay3DControl view) =>
        (NativeGeometryGlFrame?)typeof(EventDisplay3DControl)
            .GetMethod("GetGpuFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, null);

    private static string StyleSlug(NativeGeometryStyle style) => style switch
    {
        NativeGeometryStyle.Lit => "lit",
        NativeGeometryStyle.Scientific => "scientific",
        NativeGeometryStyle.Wireframe => "wireframe",
        NativeGeometryStyle.SolidShaded => "solid-shaded",
        _ => style.ToString().ToLowerInvariant()
    };

    private static (byte R, byte G, byte B) Pixel(CapturedFrame f, int x, int y)
    {
        int o = 4 * (y * f.Width + x);
        return (f.Rgba[o], f.Rgba[o + 1], f.Rgba[o + 2]);
    }

    private static byte[] BgraToRgba(byte[] bgra, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i];
            rgba[i + 3] = 255;
        }
        return rgba;
    }

    private static void SaveRgbaPng(byte[] rgba, int width, int height, string path)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        Marshal.Copy(rgba, 0, bmp.GetPixels(), rgba.Length);
        using var img = bmp.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        img.SaveTo(stream);
    }

    private static void CapturePopup(Control controlInsidePopup, string output, string fileName)
    {
        Pump(40);
        var top = TopLevel.GetTopLevel(controlInsidePopup);
        if (top is { Content: Control content } && content.Bounds.Width > 0 && content.Bounds.Height > 0)
            CaptureControl(content, Path.Combine(output, fileName));
        else
            CaptureControl(controlInsidePopup, Path.Combine(output, fileName));
    }

    private static void CaptureMenuPopup(MenuItem menu, string output, string fileName)
    {
        Pump(40);
        var first = Items(menu).First();
        var top = TopLevel.GetTopLevel(first);
        if (top is { Content: Control content } && content.Bounds.Width > 0 && content.Bounds.Height > 0)
            CaptureControl(content, Path.Combine(output, fileName));
    }

    private static void CaptureControl(Control control, string path)
    {
        control.UpdateLayout();
        int w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width));
        int h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bitmap.Render(control);
        bitmap.Save(path);
    }

    private static MenuItem[] Items(MenuItem parent) => parent.Items.OfType<MenuItem>().ToArray();
    private static MenuItem Child(MenuItem parent, string header) => Items(parent).Single(m => m.Header?.ToString() == header);
    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static void Require(bool condition, string message) => SceneProviderRegression.Require(condition, message);
    private static void Near(double actual, double expected, string label) =>
        Require(Math.Abs(actual - expected) < 1e-4, $"{label}: expected {expected:R}, got {actual:R}");

    private static void Wheel(Window root, Control view, double steps) =>
        view.RaiseEvent(new PointerWheelEventArgs(view, new Avalonia.Input.Pointer(28, PointerType.Mouse, true), root,
            Position(root, view, new Point(320, 280)), 0, new PointerPointProperties(), KeyModifiers.None, new Vector(0, steps)));

    private static void Drag(Window root, Control view, Point start, Point end, bool left)
    {
        var pointer = new Avalonia.Input.Pointer(30, PointerType.Mouse, true);
        Press(root, view, pointer, start, left);
        Move(root, view, pointer, end, left);
        Release(root, view, pointer, end, left);
    }

    private static void Press(Window root, Control view, Avalonia.Input.Pointer pointer, Point local, bool left) =>
        view.RaiseEvent(new PointerPressedEventArgs(view, pointer, root, Position(root, view, local), 0,
            new PointerPointProperties(left ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton,
                left ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.RightButtonPressed), KeyModifiers.None, 1));

    private static void Move(Window root, Control view, Avalonia.Input.Pointer pointer, Point local, bool left) =>
        view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, root, Position(root, view, local), 0,
            new PointerPointProperties(left ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton,
                PointerUpdateKind.Other), KeyModifiers.None));

    private static void Release(Window root, Control view, Avalonia.Input.Pointer pointer, Point local, bool left) =>
        view.RaiseEvent(new PointerReleasedEventArgs(view, pointer, root, Position(root, view, local), 0,
            new PointerPointProperties(RawInputModifiers.None, left ? PointerUpdateKind.LeftButtonReleased : PointerUpdateKind.RightButtonReleased),
            KeyModifiers.None, left ? MouseButton.Left : MouseButton.Right));

    private static Point Position(Window root, Control view, Point local) => view.TranslatePoint(local, root)!.Value;

    private static void Show(Window window, int width, int height, bool activated = false)
    {
        window.ShowActivated = activated;
        window.ShowInTaskbar = activated;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(32, 32);
        window.Width = width;
        window.Height = height;
        window.Show();
        Pump(100);
        window.UpdateLayout();
    }

    private static void Until(Func<bool> condition, string label, int timeoutSeconds = 12)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Require(watch.Elapsed.TotalSeconds < timeoutSeconds, $"Timed out: {label}. {GeometrySceneService.Shared.Metrics}");
            Pump(20);
        }
    }

    private static void Pump(int durationMs)
    {
        var frame = new DispatcherFrame();
        using var stop = DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(durationMs));
        Dispatcher.UIThread.PushFrame(frame);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
