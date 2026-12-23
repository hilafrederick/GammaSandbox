using System.Diagnostics;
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

internal static class Phase4OpacityRegression
{
    private static readonly string[] AllCases =
    [
        "preferences",
        "gpu-nvidia",
        "gpu-intel",
        "software",
        "ui-themes-and-prefs",
        "compat-ui",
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
            throw new InvalidOperationException("Phase 4 opacity verification failed:\n" + string.Join("\n", failures));
        Console.WriteLine($"PASS all {AllCases.Length} Phase 4 cases.");
    }

    private static void RunCaseInSubprocess(string name, string output)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine test executable path.");
        string assembly = typeof(Phase4OpacityRegression).Assembly.Location;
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
        psi.ArgumentList.Add("--phase4-case");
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
            case "ui-themes-and-prefs":
                psi.Environment["GS_3D_BACKEND"] = "gpu";
                psi.Environment["GS_3D_ADAPTER"] = "Intel";
                break;
            case "software":
            case "bench-software":
                psi.Environment["GS_3D_BACKEND"] = "software";
                break;
            case "compat-ui":
                psi.Environment["GS_3D_BACKEND"] = "classic";
                break;
        }

        Console.WriteLine($"--- Phase 4 case: {name} ---");
        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        File.WriteAllText(Path.Combine(caseDir, "stdout.log"), stdout);
        File.WriteAllText(Path.Combine(caseDir, "stderr.log"), stderr);
        Console.Write(stdout);
        if (!string.IsNullOrWhiteSpace(stderr)) Console.Error.Write(stderr);
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"{name} exited with code {proc.ExitCode}");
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
        GpuViewportPreference.InitializeFromEnvironmentAndPreferences();

        if (name == "preferences")
        {
            RunPreferencesUnitChecks(output);
            return;
        }

        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();
        switch (name)
        {
            case "gpu-nvidia": RunVisualMatrix(output, gpu: true, adapterTag: "NVIDIA"); break;
            case "gpu-intel": RunVisualMatrix(output, gpu: true, adapterTag: "Intel"); break;
            case "software": RunVisualMatrix(output, gpu: false, adapterTag: "Software"); break;
            case "ui-themes-and-prefs": RunUiThemesAndPrefs(output); break;
            case "compat-ui": RunCompatibilityUi(output); break;
            case "bench-nvidia": RunBench(output, gpu: true, adapterTag: "NVIDIA"); break;
            case "bench-intel": RunBench(output, gpu: true, adapterTag: "Intel"); break;
            case "bench-software": RunBench(output, gpu: false, adapterTag: "Software"); break;
            default: throw new ArgumentException($"Unknown Phase 4 case '{name}'.", nameof(name));
        }
    }

    private sealed record CapturedFrame(int Width, int Height, double Scale, int Triangles, int ContourEdges,
        int SubmittedSegments, int HighlightSegments, int HitMarkers, int SourceMarkers, string Renderer, byte[] Rgba);

    // ------------------------------------------------------------------
    // 1. Preferences, legacy migration, clamping, isolation & sentinel
    // ------------------------------------------------------------------
    private static void RunPreferencesUnitChecks(string output)
    {
        string prefsPath = ViewportPreferencesService.GetPreferencesFilePath();
        string prefsDir = Path.GetDirectoryName(prefsPath)!;
        Directory.CreateDirectory(prefsDir);

        var defaultFill = new SurfaceFillOpacities(30, 30, 100);
        Require(ViewportPreferencesService.Load() is { ParticleTrackOpacityPercent: 75 } fresh &&
                fresh.SurfaceFillByStyle == defaultFill,
            "A fresh profile must start at 75% track opacity and 30/30/100% fill by style");

        // Old schema v1 files without opacity fields get the current defaults.
        File.WriteAllText(prefsPath, """
            {
              "schemaVersion": 1,
              "threeDBackend": "Auto",
              "twoDBackend": "Vector",
              "preferredAdapter": "Intel"
            }
            """);
        var legacy = ViewportPreferencesService.Load();
        Require(legacy.ThreeDBackend == Preferred3DBackend.Auto &&
                legacy.TwoDBackend == Preferred2DBackend.Vector &&
                legacy.PreferredAdapter == "Intel" &&
                legacy.ParticleTrackOpacityPercent == 75 &&
                legacy.SurfaceFillByStyle == defaultFill &&
                ViewportPreferencesService.LastLoadWarning is null,
            $"Legacy preferences migration failed: {legacy}, warning={ViewportPreferencesService.LastLoadWarning}");

        File.WriteAllText(prefsPath, """{"surfaceFillOpacityPercent": 100}""");
        Require(ViewportPreferencesService.Load().SurfaceFillByStyle == defaultFill,
            "Alpha.8's default shared opacity must give way to the new style defaults");
        File.WriteAllText(prefsPath, """{"surfaceFillOpacityPercent": 52}""");
        Require(ViewportPreferencesService.Load().SurfaceFillByStyle == new SurfaceFillOpacities(52, 30, 100),
            "A custom shared opacity must carry forward to Lit");

        // Round-trip save/load.
        var roundTrip = new ViewportPreferences(1, Preferred3DBackend.Gpu, Preferred2DBackend.Vector, "NVIDIA", 37)
        {
            SurfaceFillByStyle = new(64, 51, 90)
        };
        Require(ViewportPreferencesService.Save(roundTrip, out var err), $"Save failed: {err}");
        var loaded = ViewportPreferencesService.Load();
        Require(loaded == roundTrip && ViewportPreferencesService.LastLoadWarning is null,
            $"Round-trip mismatch: {loaded}, warning={ViewportPreferencesService.LastLoadWarning}");
        string rawSaved = File.ReadAllText(prefsPath);
        Require(rawSaved.Contains("\"particleTrackOpacityPercent\": 37", StringComparison.Ordinal) &&
                rawSaved.Contains("\"surfaceFillOpacityByStyle\"", StringComparison.Ordinal) &&
                rawSaved.Contains("\"lit\": 64", StringComparison.Ordinal) &&
                rawSaved.Contains("\"scientific\": 51", StringComparison.Ordinal) &&
                rawSaved.Contains("\"solidShaded\": 90", StringComparison.Ordinal),
            $"Serialized JSON missing expected opacity keys: {rawSaved}");

        var fullOpacity = roundTrip with { ParticleTrackOpacityPercent = 100, SurfaceFillByStyle = new(100, 100, 100) };
        Require(ViewportPreferencesService.Save(fullOpacity, out err) && ViewportPreferencesService.Load() == fullOpacity,
            "An explicitly saved 100% must survive the default change");

        // Boundary 0/0 round-trip.
        var zero = roundTrip with { ParticleTrackOpacityPercent = 0, SurfaceFillByStyle = new(0, 0, 0) };
        Require(ViewportPreferencesService.Save(zero, out err), $"Save zero failed: {err}");
        Require(ViewportPreferencesService.Load() == zero && ViewportPreferencesService.LastLoadWarning is null,
            "Zero opacity round-trip failed");

        // Out-of-range clamps with warning.
        File.WriteAllText(prefsPath, """
            {
              "schemaVersion": 1,
              "threeDBackend": "Gpu",
              "twoDBackend": "Classic",
              "preferredAdapter": "",
              "particleTrackOpacityPercent": -15,
              "surfaceFillOpacityByStyle": { "scientific": 142, "solidShaded": -4 }
            }
            """);
        var clamped = ViewportPreferencesService.Load();
        Require(clamped.ParticleTrackOpacityPercent == 0 &&
                clamped.SurfaceFillByStyle == new SurfaceFillOpacities(30, 100, 0) &&
                ViewportPreferencesService.LastLoadWarning is { Length: > 0 },
            $"Out-of-range clamping failed: {clamped}, warning={ViewportPreferencesService.LastLoadWarning}");

        // Non-numeric values use the current defaults and warn.
        File.WriteAllText(prefsPath, """
            {
              "schemaVersion": 1,
              "threeDBackend": "Compatibility",
              "twoDBackend": "Classic",
              "preferredAdapter": "",
              "particleTrackOpacityPercent": "half",
              "surfaceFillOpacityPercent": 42,
              "surfaceFillOpacityByStyle": { "lit": true, "scientific": 60 }
            }
            """);
        var invalid = ViewportPreferencesService.Load();
        Require(invalid.ParticleTrackOpacityPercent == 75 &&
                invalid.SurfaceFillByStyle == new SurfaceFillOpacities(30, 60, 100) &&
                ViewportPreferencesService.LastLoadWarning is { Length: > 0 },
            $"Invalid opacity fallback failed: {invalid}, warning={ViewportPreferencesService.LastLoadWarning}");

        // TrySaveOpacityPreferences must NOT overwrite saved backend with session env override and must NOT clear sentinel.
        ViewportPreferencesService.Save(
            new ViewportPreferences(1, Preferred3DBackend.Compatibility, Preferred2DBackend.Classic, "", 100), out _);
        ViewportPreferencesService.WriteGpuStartupSentinel("Auto", "Intel");
        Environment.SetEnvironmentVariable("GS_3D_BACKEND", "gpu");
        Environment.SetEnvironmentVariable("GS_3D_ADAPTER", "NVIDIA");
        GpuViewportPreference.InitializeFromEnvironmentAndPreferences();
        var savedFill = new SurfaceFillOpacities(50, 78, 90);
        Require(GpuViewportPreference.TrySaveOpacityPreferences(42, savedFill, out err), $"TrySaveOpacityPreferences failed: {err}");
        var afterOpacitySave = ViewportPreferencesService.Load();
        Require(afterOpacitySave.ThreeDBackend == Preferred3DBackend.Compatibility &&
                afterOpacitySave.TwoDBackend == Preferred2DBackend.Classic &&
                afterOpacitySave.PreferredAdapter == "" &&
                afterOpacitySave.ParticleTrackOpacityPercent == 42 &&
                afterOpacitySave.SurfaceFillByStyle == savedFill &&
                ViewportPreferencesService.HasPendingGpuStartupSentinel(out _),
            $"TrySaveOpacityPreferences leaked env override or cleared sentinel: {afterOpacitySave}");
        ViewportPreferencesService.ClearGpuStartupSentinel();
        Environment.SetEnvironmentVariable("GS_3D_BACKEND", null);
        Environment.SetEnvironmentVariable("GS_3D_ADAPTER", null);

        // Shared paint math verification (opaque, translucent transition 99%, 50%, 0%, Wireframe edge preservation).
        var palette = new EventDisplayColorSettings();
        palette.ApplyPreset(DisplayThemePreset.Geant4Classic);
        var vm = new MainViewModel();
        SetNaiVialFixture(vm);
        var emptyWarnings = vm.GetGeometryWarningSummary();
        var emptyObjects = new Dictionary<string, EnvironmentCustomObject>();
        var solid100 = new NativeGeometryAppearance(palette, NativeGeometryStyle.SolidShaded, true, true, true, true, true,
            ObjectPreview.Default, emptyObjects, emptyWarnings, SurfaceFillOpacity: 1.0);
        var solid99 = solid100 with { SurfaceFillOpacity = 0.99 };
        var solid50 = solid100 with { SurfaceFillOpacity = 0.50 };
        var solid0 = solid100 with { SurfaceFillOpacity = 0.0 };
        var emptyBox = new BoundingBox3D(Vec3D.Zero, Vec3D.Zero);
        var dummyCrystal = new NativeGeometryPlacement("crystal", null, [], "crystal", null,
            RigidTransform3D.Identity, RigidTransform3D.Identity, emptyBox, emptyBox,
            JsonDocument.Parse("{\"role\":\"sensitive\"}").RootElement);
        var dummyFoil = new NativeGeometryPlacement("foil/g4_al", null, [], "foil/g4_al", null,
            RigidTransform3D.Identity, RigidTransform3D.Identity, emptyBox, emptyBox,
            JsonDocument.Parse("{\"role\":\"solid\"}").RootElement);
        var p100 = solid100.Paint(dummyCrystal, NativeDisplayPart.Crystal)!.Value;
        var p99 = solid99.Paint(dummyCrystal, NativeDisplayPart.Crystal)!.Value;
        var p50 = solid50.Paint(dummyCrystal, NativeDisplayPart.Crystal)!.Value;
        var p0 = solid0.Paint(dummyCrystal, NativeDisplayPart.Crystal)!.Value;
        var crystalTranslucentAlpha = Math.Min(palette.CrystalFillOpacity, (byte)128);
        Require(p100.Fill.A == 255 && p99.Fill.A == (byte)Math.Round(crystalTranslucentAlpha * 0.99) &&
                p50.Fill.A == (byte)Math.Round(crystalTranslucentAlpha * 0.50) && p0.Fill.A == 0,
            $"Unexpected SolidShaded crystal fill alphas: 100={p100.Fill.A}, 99={p99.Fill.A}, 50={p50.Fill.A}, 0={p0.Fill.A}");
        Require(p0.Edge == p100.Edge && p0.Edge.A == 225,
            $"Surface fill opacity altered contour edge: 100={p100.Edge}, 0={p0.Edge}");
        var f100 = solid100.Paint(dummyFoil, NativeDisplayPart.Foil)!.Value;
        var f50 = solid50.Paint(dummyFoil, NativeDisplayPart.Foil)!.Value;
        var f0 = solid0.Paint(dummyFoil, NativeDisplayPart.Foil)!.Value;
        Require(f100.Fill.A == 144 && f50.Fill.A == 72 && f0.Fill.A == 0 && f0.Edge == f100.Edge,
            $"Unexpected foil fill alphas: 100={f100.Fill.A}, 50={f50.Fill.A}, 0={f0.Fill.A}");

        // Experiment configuration snapshot & template must not include opacity preferences.
        var snapJson = JsonSerializer.Serialize(vm.CreateConfigurationSnapshot());
        Require(!snapJson.Contains("particleTrackOpacity", StringComparison.OrdinalIgnoreCase) &&
                !snapJson.Contains("surfaceFillOpacity", StringComparison.OrdinalIgnoreCase) &&
                !snapJson.Contains("surfaceFillByStyle", StringComparison.OrdinalIgnoreCase) &&
                !snapJson.Contains("trackOpacity", StringComparison.OrdinalIgnoreCase),
            "Configuration snapshot leaked opacity preferences");

        // Preset switching & ColorSettings.ResetToDefaults do not store or affect opacity.
        var beforePreset = vm.ColorSettings.Preset;
        vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
        Require(vm.ColorSettings.Preset == DisplayThemePreset.LightPublication, "Preset switch failed");
        vm.ColorSettings.ResetToDefaults();
        Require(vm.ColorSettings.Preset == EventDisplayColorSettings.DefaultPreset && beforePreset == EventDisplayColorSettings.DefaultPreset,
            "ResetToDefaults did not restore default preset");

        File.WriteAllText(Path.Combine(output, "summary.txt"), "PASS preferences, migration, clamping, sentinel, paint math, and snapshot isolation.\n");
        Console.WriteLine("PASS preferences, migration, clamping, sentinel, paint math, and snapshot isolation.");
    }

    // ------------------------------------------------------------------
    // 2. Visual & numerical verification on ANGLE (NVIDIA/Intel) & SW
    // ------------------------------------------------------------------
    private static void RunVisualMatrix(string output, bool gpu, string adapterTag)
    {
        var vm = new MainViewModel();
        var view = new EventDisplay3DControl { DataContext = vm };
        var window = new Window { Title = $"Phase 4 visual ({adapterTag})", Content = new Grid { Children = { view } } };
        var badge = new TextBlock();
        using var sub = ViewportSceneSubscription.Connect(window, view, new Border { Child = badge }, badge,
            vm, SceneScopeId.ForMain($"phase4-{adapterTag}"), threeDimensional: true)!;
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
                    var initFrame = InvokeGetGpuFrame(view);
                    if (initFrame is { } f)
                    {
                        double s = window.RenderScaling;
                        int pw = Math.Max(1, (int)Math.Ceiling(view.Bounds.Width * s));
                        int ph = Math.Max(1, (int)Math.Ceiling(view.Bounds.Height * s));
                        if (view.SoftwareRenderer is null)
                        {
                            using var rtb = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96 * s, 96 * s));
                            rtb.Render(view);
                        }
                        else
                        {
                            using var bmp = new SKBitmap(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul));
                            using var canvas = new SKCanvas(bmp);
                            canvas.Scale((float)s);
                            canvas.Clear(new SKColor(f.Background.R, f.Background.G, f.Background.B, 255));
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

            void AssertNoReexportsOrUploads(string label, GeometrySceneMetrics metricsBefore, int gpuUploads, int gpuTrajUploads, int swUploads, int trajBuilds)
            {
                Require(GeometrySceneService.Shared.Metrics.Exports == metricsBefore.Exports,
                    $"{label}: triggered geometry export");
                Require(view.TrajectoryBuildCount == trajBuilds,
                    $"{label}: triggered trajectory rebuild");
                if (gpu)
                {
                    Require(view.GpuSurface!.UploadCount == gpuUploads &&
                            view.GpuSurface.TrajectoryUploadCount == gpuTrajUploads,
                        $"{label}: triggered GPU buffer upload");
                }
                else
                {
                    Require((view.SoftwareRenderer?.UploadCount ?? 0) == swUploads,
                        $"{label}: triggered software mesh upload");
                }
            }

            // ------------------------------------------------------------------
            // 1. Real verified Co-60 trace: Particle track opacity (0/50/100%)
            //    with selected track, independent hits & source markers,
            //    and unchanged Event details / totals.
            // ------------------------------------------------------------------
            var prev = sub.Current?.Revision;
            SetNaiVialFixture(vm);
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            WaitScene(prev, "co60-nai-vial");
            var vialScene = sub.Current!.NativeScene!;

            var (co60Spectrum, co60Batch) = RecordCo60TraceRaw(vm);
            Require(co60Batch.Identity.WorldIdentity.CompareWith(vialScene.Status.WorldIdentity).IsMatched,
                "Real Co-60 trace did not match NaI vial scene identity");
            vm.ApplyRecordedTrace(co60Batch, append: false);
            var rawJsonBefore = JsonSerializer.Serialize(vm.RawTrajectories);
            var eventTotalsBefore = vm.RawTrajectories.Select(e => (e.EventId, e.TotalEdepKeV)).ToArray();
            var snapRef = vm.RecordedEvents;

            // Pick an event that has a multi-step classified track AND a hit marker (plus source marker).
            var pickedEvent = vm.RawTrajectories.FirstOrDefault(e =>
                e.TotalEdepKeV > 0 &&
                e.Tracks.Any(t => t.Steps.Count > 1 && TrajectoryParticles.Classify(t.Particle) != null))
                ?? vm.RawTrajectories.First(e => e.Tracks.Any(t => t.Steps.Count > 1 && TrajectoryParticles.Classify(t.Particle) != null));
            var pickedTrack = pickedEvent.Tracks.First(t => t.Steps.Count > 1 && TrajectoryParticles.Classify(t.Particle) != null);

            string co60Dir = Path.Combine(output, "co60-track-opacity");
            view.ResetView();
            view.SetGeometryStyle(NativeGeometryStyle.Lit);
            view.SetSurfaceFillOpacityPercent(100);
            vm.ShowAllTrajectories = false;
            vm.SelectedTrajectoryEvent = pickedEvent;
            vm.SelectedTrack = pickedTrack;
            vm.ShowHits = true;
            vm.ShowSourcePoints = true;
            Pump(60);

            var m0 = GeometrySceneService.Shared.Metrics;
            int gu0 = view.GpuSurface?.UploadCount ?? 0;
            int gtu0 = view.GpuSurface?.TrajectoryUploadCount ?? 0;
            int su0 = view.SoftwareRenderer?.UploadCount ?? 0;
            int tb0 = view.TrajectoryBuildCount;

            view.SetParticleTrackOpacityPercent(100);
            var t100 = CaptureFrame(co60Dir, "event-selected-track-100", alsoCheckSoftwareParity: gpu);
            view.SetParticleTrackOpacityPercent(50);
            var t50 = CaptureFrame(co60Dir, "event-selected-track-50", alsoCheckSoftwareParity: gpu);
            view.SetParticleTrackOpacityPercent(0);
            var t0 = CaptureFrame(co60Dir, "event-selected-track-0");

            Require(t100.SubmittedSegments > 0 && t100.HighlightSegments > 0 && t100.HitMarkers > 0 && t100.SourceMarkers > 0,
                $"Co-60 event 100% missing elements: seg={t100.SubmittedSegments}, hi={t100.HighlightSegments}, hits={t100.HitMarkers}, src={t100.SourceMarkers}");
            Require(t50.SubmittedSegments == t100.SubmittedSegments && t50.HighlightSegments == t100.HighlightSegments &&
                    t50.HitMarkers == t100.HitMarkers && t50.SourceMarkers == t100.SourceMarkers,
                "Track opacity 50% altered draw counts");
            Require(t0.SubmittedSegments == 0 && t0.HighlightSegments == 0 &&
                    t0.HitMarkers == t100.HitMarkers && t0.SourceMarkers == t100.SourceMarkers,
                $"Track opacity 0% must skip tracks/highlight while preserving markers: seg={t0.SubmittedSegments}, hi={t0.HighlightSegments}, hits={t0.HitMarkers}, src={t0.SourceMarkers}");
            Require(!t100.Rgba.SequenceEqual(t50.Rgba) && !t50.Rgba.SequenceEqual(t0.Rgba) && !t100.Rgba.SequenceEqual(t0.Rgba),
                "Co-60 track opacity 0/50/100 frames were not distinct");
            double diff100_0 = MeanAbsDiff(t100.Rgba, t0.Rgba);
            double diff50_0 = MeanAbsDiff(t50.Rgba, t0.Rgba);
            Require(diff50_0 > 0 && diff50_0 < diff100_0,
                $"Track opacity 50% diff ({diff50_0:F4}) was not strictly between 0% and 100% ({diff100_0:F4})");

            // At 0% track opacity, hiding hits and source points hides markers cleanly too.
            vm.ShowHits = false;
            vm.ShowSourcePoints = false;
            var t0NoMarkers = CaptureFrame(co60Dir, "event-selected-track-0-no-markers");
            Require(t0NoMarkers.HitMarkers == 0 && t0NoMarkers.SourceMarkers == 0 && !t0NoMarkers.Rgba.SequenceEqual(t0.Rgba),
                "Disabling hits/source points did not remove markers when track opacity is 0%");
            vm.ShowHits = true;
            vm.ShowSourcePoints = true;

            // Verify raw Event details, totals, selection, and snapshot unchanged.
            Require(ReferenceEquals(vm.RecordedEvents, snapRef) &&
                    vm.SelectedTrajectoryEvent == pickedEvent &&
                    vm.SelectedTrack == pickedTrack &&
                    JsonSerializer.Serialize(vm.RawTrajectories) == rawJsonBefore &&
                    vm.RawTrajectories.Select(e => (e.EventId, e.TotalEdepKeV)).SequenceEqual(eventTotalsBefore),
                "Particle track opacity altered recorded events, selection, or totals");
            AssertNoReexportsOrUploads("co60-track-opacity", m0, gu0, gtu0, su0, tb0);

            // Also capture All Events (Overlaid) at 0/50/100% in Solid shaded AND Lit.
            vm.ShowAllTrajectories = true;
            view.SetParticleTrackOpacityPercent(100);
            var all100 = CaptureFrame(co60Dir, "all-events-lit-100");
            view.SetParticleTrackOpacityPercent(50);
            var all50 = CaptureFrame(co60Dir, "all-events-lit-50");
            view.SetParticleTrackOpacityPercent(0);
            var all0 = CaptureFrame(co60Dir, "all-events-lit-0");
            Require(all0.SubmittedSegments == 0 && all0.HitMarkers == all100.HitMarkers && all0.SourceMarkers == all100.SourceMarkers &&
                    !all100.Rgba.SequenceEqual(all50.Rgba) && !all50.Rgba.SequenceEqual(all0.Rgba),
                "All-events track opacity sweep failed");

            // ------------------------------------------------------------------
            // 2. Surface fill opacity (0/50/99/100%) + opaque->translucent transition
            //    + track occlusion through opaque surfaces in Solid shaded
            // ------------------------------------------------------------------
            string surfDir = Path.Combine(output, "co60-surface-opacity");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            view.SetParticleTrackOpacityPercent(100);
            vm.ShowAllTrajectories = true;
            var s100 = CaptureFrame(surfDir, "solid-all-fill-100");
            view.SetSurfaceFillOpacityPercent(99);
            var s99 = CaptureFrame(surfDir, "solid-all-fill-99");
            view.SetSurfaceFillOpacityPercent(50);
            var s50 = CaptureFrame(surfDir, "solid-all-fill-50", alsoCheckSoftwareParity: gpu);
            view.SetSurfaceFillOpacityPercent(0);
            var s0 = CaptureFrame(surfDir, "solid-all-fill-0");
            Require(s100.Triangles > 0 && s99.Triangles > 0 && s50.Triangles > 0 && s0.Triangles == 0 && s0.ContourEdges > 0,
                $"Unexpected triangle/edge counts: 100={s100.Triangles}, 99={s99.Triangles}, 50={s50.Triangles}, 0={s0.Triangles}/{s0.ContourEdges}");
            Require(!s100.Rgba.SequenceEqual(s99.Rgba) && !s99.Rgba.SequenceEqual(s50.Rgba) && !s50.Rgba.SequenceEqual(s0.Rgba),
                "Solid shaded surface fill opacity 100/99/50/0 frames were not distinct");

            // Also capture Light theme (Technical Manuscript) at 0/50/100%.
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
            view.SetSurfaceFillOpacityPercent(100);
            CaptureFrame(surfDir, "light-solid-fill-100");
            view.SetSurfaceFillOpacityPercent(50);
            CaptureFrame(surfDir, "light-solid-fill-50");
            view.SetSurfaceFillOpacityPercent(0);
            CaptureFrame(surfDir, "light-solid-fill-0");
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);

            // Check an interior track through the crystal and its surrounding parts, starting at the first step below 100%.
            var crystalPlacement = vialScene.Placements.Single(p => p.PartId == "crystal");
            var origin = crystalPlacement.WorldBounds.CenterMm;
            var frontSeg = new Vec3D(origin.X + 120, origin.Y, origin.Z);
            var frontSegEnd = new Vec3D(origin.X + 120, origin.Y + 40, origin.Z);
            var behindStart = new Vec3D(origin.X - 18, origin.Y - 12, origin.Z);
            var behindEnd = new Vec3D(origin.X + 18, origin.Y + 12, origin.Z);
            var diagBatch = CreateDiagnosticDepthBatch(vialScene.Identity, origin, behindStart, behindEnd, frontSeg, frontSegEnd);
            vm.ApplyRecordedTrace(diagBatch, append: false);
            vm.ShowAllTrajectories = true;
            vm.ShowHits = false;
            vm.ShowSourcePoints = false;
            view.SetFrontView();
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            view.SetParticleTrackOpacityPercent(ViewportPreferencesService.DefaultParticleTrackOpacityPercent);
            view.SetSurfaceFillOpacityPercent(100);
            var occ100 = CaptureFrame(surfDir, "occlusion-solid-fill-100");
            view.SetSurfaceFillOpacityPercent(99);
            var occ99 = CaptureFrame(surfDir, "occlusion-solid-fill-99");
            view.SetSurfaceFillOpacityPercent(50);
            var occ50 = CaptureFrame(surfDir, "occlusion-solid-fill-50");
            view.SetSurfaceFillOpacityPercent(25);
            var occ25 = CaptureFrame(surfDir, "occlusion-solid-fill-25");
            view.SetSurfaceFillOpacityPercent(0);
            var occ0 = CaptureFrame(surfDir, "occlusion-solid-fill-0");
            view.SetParticleTrackOpacityPercent(0);
            view.SetSurfaceFillOpacityPercent(100);
            var base100 = CaptureFrame(surfDir, "occlusion-base-fill-100");
            view.SetSurfaceFillOpacityPercent(99);
            var base99 = CaptureFrame(surfDir, "occlusion-base-fill-99");
            view.SetSurfaceFillOpacityPercent(50);
            var base50 = CaptureFrame(surfDir, "occlusion-base-fill-50");
            view.SetSurfaceFillOpacityPercent(25);
            var base25 = CaptureFrame(surfDir, "occlusion-base-fill-25");
            view.SetSurfaceFillOpacityPercent(0);
            var base0 = CaptureFrame(surfDir, "occlusion-base-fill-0");

            // Measure transmittance specifically on the interior track mask inside the center region.
            var mask = BuildInteriorTrackMask(occ0, base0);
            Require(mask.Count > 20, $"Expected interior track mask pixels > 20, got {mask.Count}");
            double maskedDiff100 = MeanAbsDiffOnMask(occ100, base100, mask);
            double maskedDiff99 = MeanAbsDiffOnMask(occ99, base99, mask);
            double maskedDiff50 = MeanAbsDiffOnMask(occ50, base50, mask);
            double maskedDiff25 = MeanAbsDiffOnMask(occ25, base25, mask);
            double maskedDiff0 = MeanAbsDiffOnMask(occ0, base0, mask);
            Require(maskedDiff100 < 0.5, $"Opaque Solid shaded (100%) leaked occluded interior track (mask diff={maskedDiff100:F2})");
            Require(maskedDiff99 > 8.0 && maskedDiff50 > maskedDiff99 && maskedDiff25 > maskedDiff50 && maskedDiff0 > maskedDiff25,
                $"Reducing fill opacity failed to progressively expose occluded track (100%={maskedDiff100:F2}, 99%={maskedDiff99:F2}, 50%={maskedDiff50:F2}, 25%={maskedDiff25:F2}, 0%={maskedDiff0:F2})");

            // Also confirm the single-wall 100% -> 99% opaque-to-translucent transition directly (one crystal front wall, no housing).
            view.ShowHousing = false;
            view.SetParticleTrackOpacityPercent(100);
            view.SetSurfaceFillOpacityPercent(100);
            var singleOcc100 = CaptureFrame(surfDir, "occlusion-single-wall-100");
            view.SetSurfaceFillOpacityPercent(99);
            var singleOcc99 = CaptureFrame(surfDir, "occlusion-single-wall-99");
            view.SetParticleTrackOpacityPercent(0);
            view.SetSurfaceFillOpacityPercent(100);
            var singleBase100 = CaptureFrame(surfDir, "occlusion-single-wall-base-100");
            view.SetSurfaceFillOpacityPercent(99);
            var singleBase99 = CaptureFrame(surfDir, "occlusion-single-wall-base-99");
            double single100 = MeanAbsDiffOnMask(singleOcc100, singleBase100, mask);
            double single99 = MeanAbsDiffOnMask(singleOcc99, singleBase99, mask);
            Require(single100 < 0.5 && single99 > 0.5,
                $"Single-wall 100%->99% transition did not switch from opaque to translucent (100%={single100:F2}, 99%={single99:F2})");
            view.ShowHousing = true;
            Console.WriteLine($"  [occlusion] mask px={mask.Count}; multi-wall 100/99/50/25/0={maskedDiff100:F2}/{maskedDiff99:F2}/{maskedDiff50:F2}/{maskedDiff25:F2}/{maskedDiff0:F2}; single-wall 100/99={single100:F2}/{single99:F2}");

            // Restore real Co-60 batch for mismatched-batch test.
            // ------------------------------------------------------------------
            // 3. Mismatched geometry batch stays suppressed at every opacity value
            // ------------------------------------------------------------------
            var wrongWorld = vialScene.Identity with { PhysicalDigest = new string('0', 64) };
            var mismatchedBatch = EventSnapshotBuilder.CreateBatch(
                co60Batch.Events.Select(e => new EventTrajectory
                {
                    EventId = e.DisplayEventId,
                    TotalEdepKeV = e.TotalEdepKeV,
                    Tracks = e.Tracks.Select(t => new TrackTrajectory
                    {
                        TrackId = t.TrackId,
                        ParentId = t.ParentId,
                        Particle = t.Particle,
                        InitialEnergyKeV = t.InitialEnergyKeV,
                        Steps = t.Steps.Select(s => new TrajectoryStep
                        {
                            X = s.XMm, Y = s.YMm, Z = s.ZMm, EdepKeV = s.EdepKeV, Process = s.Process, Volume = s.Volume
                        }).ToList()
                    }).ToList()
                }).ToList(),
                co60Batch.Identity with { BatchId = Guid.NewGuid().ToString("N"), WorldIdentity = wrongWorld });
            vm.ApplyRecordedTrace(mismatchedBatch, append: false);
            vm.ShowHits = true;
            vm.ShowSourcePoints = true;
            Pump(40);
            Require(!vm.EventViewportOverlay.CanRenderAnyEvents, "Mismatched batch must be excluded by trust gate");
            foreach (int fillPct in new[] { 100, 50, 0 })
            foreach (int trackPct in new[] { 100, 50, 0 })
            {
                view.SetSurfaceFillOpacityPercent(fillPct);
                view.SetParticleTrackOpacityPercent(trackPct);
                var mm = CaptureFrame(Path.Combine(output, "mismatched-batch"),
                    fillPct == 50 && trackPct == 100 ? "mismatched-fill50-track100" : $"mm-f{fillPct}-t{trackPct}");
                Require(mm.SubmittedSegments == 0 && mm.HighlightSegments == 0 && mm.HitMarkers == 0 && mm.SourceMarkers == 0,
                    $"Mismatched batch rendered at fill={fillPct}%, track={trackPct}%");
            }
            // Also clean up mismatched files except representative frame.
            foreach (var f in Directory.GetFiles(Path.Combine(output, "mismatched-batch"), "mm-*.png"))
                File.Delete(f);
            Console.WriteLine("  [mismatched-batch] Suppressed across all 9 fill×track opacity combinations.");

            // Confirm zero geometry exports and zero static mesh uploads across the entire Co-60 + occlusion + mismatch sequence.
            Require(GeometrySceneService.Shared.Metrics.Exports == m0.Exports,
                "co60-full-sequence: triggered geometry export");
            if (gpu)
                Require(view.GpuSurface!.UploadCount == gu0, "co60-full-sequence: triggered GPU static mesh upload");
            else
                Require((view.SoftwareRenderer?.UploadCount ?? 0) == su0, "co60-full-sequence: triggered software static mesh upload");

            // Clear events for geometry-only checks.
            vm.ClearTrajectories();
            view.SetParticleTrackOpacityPercent(100);
            view.SetSurfaceFillOpacityPercent(100);

            // ------------------------------------------------------------------
            // 4. Touching foils (inverted Type M) at 0/50/100%
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            SetTypeMInverted(vm);
            WaitScene(prev, "type-m-inverted");
            string foilDir = Path.Combine(output, "type-m-inverted");
            view.ResetView();
            foreach (var style in new[] { NativeGeometryStyle.Lit, NativeGeometryStyle.SolidShaded })
            {
                view.SetGeometryStyle(style);
                foreach (int pct in new[] { 100, 50, 0 })
                {
                    view.SetSurfaceFillOpacityPercent(pct);
                    var frame = CaptureFrame(foilDir, $"{StyleSlug(style)}-fill-{pct}");
                    if (pct == 0)
                        Require(frame.Triangles == 0 && frame.ContourEdges > 0, $"Foil {style} 0% must draw edges only");
                }
            }
            Console.WriteLine("  [type-m-inverted] 0/50/100% captured in Lit and Solid shaded.");

            // ------------------------------------------------------------------
            // 5. HPGe bulletized: reveal DeadLayer_Phys through translucent cryostat
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            vm.SelectedDetectorPresetId = "hpge-bulletized";
            vm.EnvironmentPresetId = "bare";
            vm.SurroundingsMode = "open_atmosphere";
            vm.ShieldEnclosureMode = "none";
            vm.EnvironmentCustomObjects.Clear();
            vm.SelectedEncapsulationPresetIndex = 0;
            vm.SourceGeometry = "point_disk";
            vm.DetectorTiltThetaDeg = vm.DetectorAzimuthPhiDeg = 0;
            vm.SourceTiltThetaDeg = vm.SourceAzimuthPhiDeg = 0;
            vm.StandoffDistanceMm = 15;
            WaitScene(prev, "hpge-bulletized");
            string hpgeDir = Path.Combine(output, "hpge-bulletized");
            view.ResetView();
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            foreach (int pct in new[] { 100, 50, 0 })
            {
                view.SetSurfaceFillOpacityPercent(pct);
                CaptureFrame(hpgeDir, $"solid-fill-{pct}");
            }
            Console.WriteLine("  [hpge-bulletized] 0/50/100% captured in Solid shaded.");

            // ------------------------------------------------------------------
            // 6. Custom overlap warning & selection cues legible at 0/50/100%
            // ------------------------------------------------------------------
            prev = sub.Current?.Revision;
            SetNaiVialFixture(vm);
            foreach (var obj in new EnvironmentCustomObject[]
            {
                new() { Id = "box", Shape = "box", SizeXMm = 32, SizeYMm = 42, SizeZMm = 42, XMm = -110, RotZDeg = 27 },
                new() { Id = "tube", Shape = "tube", InnerRadiusMm = 12, OuterRadiusMm = 21, HeightMm = 34,
                    StartPhiDeg = 30, DeltaPhiDeg = 200, XMm = 90, RotXDeg = 15 },
                new() { Id = "intersect", Shape = "box", SizeXMm = 28, SizeYMm = 32, SizeZMm = 40, XMm = -120, RotZDeg = -16 }
            }) vm.EnvironmentCustomObjects.Add(obj);
            view.ObjectFilter = new ObjectPreview("tube", System.Collections.Immutable.ImmutableHashSet<string>.Empty);
            WaitScene(prev, "custom-shapes");
            string customDir = Path.Combine(output, "custom-shapes");
            view.ResetView();
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            view.SetSurfaceFillOpacityPercent(100);
            var c100 = CaptureFrame(customDir, "fill-100");
            view.SetSurfaceFillOpacityPercent(50);
            var c50 = CaptureFrame(customDir, "fill-50");
            view.SetSurfaceFillOpacityPercent(0);
            var c0 = CaptureFrame(customDir, "fill-0");
            int red0 = CountColor(c0.Rgba, (r, g, b) => r > 180 && g < 110 && b < 110);
            int cyan0 = CountColor(c0.Rgba, (r, g, b) => r < 90 && g > 170 && b > 170);
            Require(c0.Triangles == 0 && red0 > 20 && cyan0 > 20,
                $"Custom warning/selection cues not legible at 0% fill: tris={c0.Triangles}, red={red0}, cyan={cyan0}");
            Require(!c100.Rgba.SequenceEqual(c50.Rgba) && !c50.Rgba.SequenceEqual(c0.Rgba),
                "Custom overlap 100/50/0 frames not distinct");
            Console.WriteLine($"  [custom-shapes] At 0% fill: tris=0, red warning px={red0}, cyan selected px={cyan0}.");

            prev = sub.Current?.Revision;
            vm.EnvironmentCustomObjects.Clear();
            view.ObjectFilter = ObjectPreview.Default;
            vm.SourceGeometry = "marinelli";
            vm.StandoffDistanceMm = 2;
            vm.MarinelliOuterRadiusMm = 70;
            vm.MarinelliTotalHeightMm = 82;
            vm.MarinelliWellDepthMm = 47;
            vm.MarinelliVolumeMl = 400;
            WaitScene(prev, "marinelli");
            var (_, marinelliBatch) = RecordCo60TraceRaw(vm);
            Require(marinelliBatch.Identity.WorldIdentity.CompareWith(sub.Current!.NativeScene!.Identity).IsMatched,
                "Marinelli source points must come from a trace matched to the displayed geometry");
            vm.ApplyRecordedTrace(marinelliBatch, append: false);
            view.ResetView();
            view.InitializeOpacityFromPreferences(new ViewportPreferences());
            view.SetParticleTrackOpacityPercent(0);
            vm.ShowHits = false;
            vm.ShowAllTrajectories = true;
            string marinelliDir = Path.Combine(output, "marinelli-source-points");
            foreach (var style in new[] { NativeGeometryStyle.Lit, NativeGeometryStyle.Scientific })
            {
                view.SetGeometryStyle(style);
                Require(view.SurfaceFillOpacityPercent == 30, $"Marinelli {style} must start at 30% opacity");
                var slug = StyleSlug(style);
                vm.ShowSourcePoints = true;
                var low = CaptureFrame(marinelliDir, $"{slug}-30");
                vm.ShowSourcePoints = false;
                var lowWithoutMarkers = CaptureFrame(marinelliDir, $"{slug}-30-no-markers");
                view.SetSurfaceFillOpacityPercent(100);
                var highWithoutMarkers = CaptureFrame(marinelliDir, $"{slug}-100-no-markers");
                vm.ShowSourcePoints = true;
                var high = CaptureFrame(marinelliDir, $"{slug}-100");
                double lowContrast = MeanAbsDiff(low.Rgba, lowWithoutMarkers.Rgba);
                double highContrast = MeanAbsDiff(high.Rgba, highWithoutMarkers.Rgba);
                Require(low.SourceMarkers > 0 && low.SourceMarkers == high.SourceMarkers && lowContrast > highContrast * 1.25,
                    $"Marinelli {style} did not improve source-point contrast: 30%={lowContrast:F4}, 100%={highContrast:F4}");
                Console.WriteLine($"  [marinelli] {style}: {low.SourceMarkers} matched markers, contrast 30/100%={lowContrast:F4}/{highContrast:F4}.");
            }

            File.WriteAllText(Path.Combine(output, "summary.txt"),
                $"PASS visual matrix ({adapterTag}), Co-60 events={co60Batch.Events.Length}, digest={co60Batch.Identity.WorldIdentity.PhysicalDigest}, red0={red0}, cyan0={cyan0}.\n");
        }
        finally
        {
            window.Close();
        }
    }

    // ------------------------------------------------------------------
    // 3. UI controls, keyboard, readouts, themes, Wireframe disabled,
    //    picker sync, Setup isolation & Cancel, idle behavior, persistence
    // ------------------------------------------------------------------
    private static void RunUiThemesAndPrefs(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetNaiVialFixture(vm);
        vm.Threads = 1;

        try
        {
            Show(main, 1360, 860, activated: true);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var dock = Find<ViewportHudDock>(main, "ViewportDock3D");
            var themeBtn = dock.FindControl<Button>("BtnThemeColors")!;
            var themeFlyout = (Flyout)themeBtn.Flyout!;
            var picker = (ColorThemePickerControl)themeFlyout.Content!;
            var tabs = FindDescendant<TabControl>(picker)!;
            var fillRow = picker.FindControl<StackPanel>("SurfaceFillOpacityRow")!;
            var fillSlider = picker.FindControl<Slider>("SurfaceFillOpacitySlider")!;
            var fillValue = picker.FindControl<TextBlock>("SurfaceFillOpacityValue")!;
            var fillReset = picker.FindControl<Button>("SurfaceFillOpacityResetButton")!;
            var fillHint = picker.FindControl<TextBlock>("SurfaceFillOpacityHint")!;
            var trackRow = picker.FindControl<StackPanel>("ParticleTrackOpacityRow")!;
            var trackSlider = picker.FindControl<Slider>("ParticleTrackOpacitySlider")!;
            var trackValue = picker.FindControl<TextBlock>("ParticleTrackOpacityValue")!;
            var trackReset = picker.FindControl<Button>("ParticleTrackOpacityResetButton")!;
            var styleCombo = picker.FindControl<ComboBox>("GeometryStyleSelector")!;

            Until(() => view.IsNativeGpuVisible, "UI test GPU ready");
            Pump(100);
            Require(view.ParticleTrackOpacityPercent == 75, "Main viewport did not load the fresh-profile track opacity");
            Require(view.GeometryStyle == NativeGeometryStyle.Lit && view.SurfaceFillOpacityPercent == 30,
                "Main viewport must open in Lit at 30% fill opacity");

            // Capture in Dark and Light application themes + verify contrast / visibility.
            foreach (var (appMode, preset, slug) in new[]
            {
                (AppAppearanceMode.Dark, DisplayThemePreset.Geant4Classic, "dark"),
                (AppAppearanceMode.Light, DisplayThemePreset.LightPublication, "light")
            })
            {
                vm.AppearanceMode = appMode;
                vm.ColorSettings.ApplyPreset(preset);
                view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
                view.SetSurfaceFillOpacityPercent(100);
                view.SetParticleTrackOpacityPercent(75);
                themeFlyout.ShowAt(themeBtn);
                tabs.SelectedIndex = 0; // Geometry
                Pump(120);
                Require(fillRow.IsVisible && fillSlider.IsEnabled && !fillReset.IsEnabled && fillValue.Text == "100%",
                    $"{slug}: Geometry tab surface fill initial state wrong");
                CapturePopup(picker, output, $"main-{slug}-geometry-solid-100.png");

                // Switch to Wireframe and verify disabled state & explanation.
                styleCombo.SelectedItem = styleCombo.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle.Wireframe);
                Pump(80);
                Require(!fillSlider.IsEnabled && !fillReset.IsEnabled &&
                        fillHint.Text!.Contains("no fill", StringComparison.OrdinalIgnoreCase) &&
                        ToolTip.GetShowOnDisabled(fillSlider) &&
                        (ToolTip.GetTip(fillSlider)?.ToString()?.Contains("no fill", StringComparison.OrdinalIgnoreCase) == true),
                    $"{slug}: Wireframe must disable surface fill slider & reset with explanation");
                CapturePopup(picker, output, $"main-{slug}-geometry-wireframe-disabled.png");
                styleCombo.SelectedItem = styleCombo.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle.SolidShaded);
                Pump(80);

                // Particles tab capture.
                tabs.SelectedIndex = 1; // Particles
                Pump(100);
                Require(trackRow.IsVisible && trackSlider.IsEnabled && !trackReset.IsEnabled && trackValue.Text == "75%",
                    $"{slug}: Particles tab track opacity initial state wrong");
                CapturePopup(picker, output, $"main-{slug}-particles-75.png");
                themeFlyout.Hide();
                Pump(60);
            }

            // Keyboard operation + numeric readouts + focus + reset.
            vm.AppearanceMode = AppAppearanceMode.Dark;
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.Geant4Classic);
            themeFlyout.ShowAt(themeBtn);
            tabs.SelectedIndex = 1;
            Pump(80);
            var metricsBefore = GeometrySceneService.Shared.Metrics;
            int glUploads = view.GpuSurface!.UploadCount;
            int glTrajUploads = view.GpuSurface.TrajectoryUploadCount;
            int trajBuilds = view.TrajectoryBuildCount;

            trackSlider.Focus();
            Pump(40);
            Require(trackSlider.IsFocused, "Track opacity slider could not receive keyboard focus");
            SendKey(trackSlider, Key.Home);
            Pump(50);
            Require(view.ParticleTrackOpacityPercent == 0 && trackValue.Text == "0%" && trackReset.IsEnabled,
                $"Home key failed on track slider: pct={view.ParticleTrackOpacityPercent}, text={trackValue.Text}");
            SendKey(trackSlider, Key.PageUp);
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 10 && trackValue.Text == "10%",
                $"PageUp key failed on track slider: pct={view.ParticleTrackOpacityPercent}");
            SendKey(trackSlider, Key.Right);
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 11 && trackValue.Text == "11%",
                $"Right key failed on track slider: pct={view.ParticleTrackOpacityPercent}");
            SendKey(trackSlider, Key.Left);
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 10 && trackValue.Text == "10%",
                $"Left key failed on track slider: pct={view.ParticleTrackOpacityPercent}");
            SendKey(trackSlider, Key.End);
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 100 && trackValue.Text == "100%" && trackReset.IsEnabled,
                $"End key failed on track slider: pct={view.ParticleTrackOpacityPercent}");
            trackReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 75 && trackValue.Text == "75%" && !trackReset.IsEnabled,
                "Reset did not restore the default 75% track opacity");

            // Set to 42%, switch to Geometry tab, set fill to 58%, verify Preset unchanged & idle behavior.
            trackSlider.Value = 42;
            tabs.SelectedIndex = 0;
            Pump(60);
            fillSlider.Focus();
            Pump(30);
            fillSlider.Value = 58;
            Pump(80);
            Require(view.ParticleTrackOpacityPercent == 42 && view.SurfaceFillOpacityPercent == 58 &&
                    fillValue.Text == "58%" && fillReset.IsEnabled &&
                    vm.ColorSettings.Preset == DisplayThemePreset.Geant4Classic,
                "Opacity edits altered preset or failed to update readouts");

            // Wireframe has no fill, and switching out restores the previous style's fill.
            view.SetGeometryStyle(NativeGeometryStyle.Wireframe);
            Pump(50);
            Require(!fillSlider.IsEnabled && !fillReset.IsEnabled && fillValue.Text == "—" &&
                    view.SurfaceFillByStyle.SolidShaded == 58,
                "Wireframe did not preserve the shaded style's fill opacity");
            view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
            Pump(50);
            Require(fillSlider.IsEnabled && fillReset.IsEnabled && fillValue.Text == "58%",
                "Leaving Wireframe did not re-enable fill slider with preserved value");

            void SelectStyle(NativeGeometryStyle style)
            {
                styleCombo.SelectedItem = styleCombo.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, style));
                Pump(40);
            }

            SelectStyle(NativeGeometryStyle.Lit);
            Require(fillSlider.Value == 30 && !fillReset.IsEnabled, "Lit did not start at 30%");
            fillSlider.Value = 50;
            SelectStyle(NativeGeometryStyle.Scientific);
            Require(fillSlider.Value == 30 && !fillReset.IsEnabled, "Scientific did not start at 30%");
            fillSlider.Value = 45;
            SelectStyle(NativeGeometryStyle.SolidShaded);
            Require(fillSlider.Value == 58, "Solid shaded lost its separate value");
            fillSlider.Value = 90;
            SelectStyle(NativeGeometryStyle.Lit);
            Require(fillSlider.Value == 50, "Lit did not restore 50% after changing Solid shaded");
            fillReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(fillSlider.Value == 30 && !fillReset.IsEnabled, "Lit reset did not restore 30%");
            fillSlider.Value = 50;
            SelectStyle(NativeGeometryStyle.Scientific);
            Require(fillSlider.Value == 45, "Scientific did not restore its independent 45% value");
            fillReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(fillSlider.Value == 30 && !fillReset.IsEnabled, "Scientific reset did not restore 30%");
            fillSlider.Value = 45;
            SelectStyle(NativeGeometryStyle.SolidShaded);
            Require(fillSlider.Value == 90 && view.SurfaceFillByStyle == new SurfaceFillOpacities(50, 45, 90),
                "Resetting Lit or Scientific changed a different style");
            fillSlider.Value = 58;

            // Changing theme preset and clicking palette Reset must preserve opacity.
            vm.ColorSettings.ApplyPreset(DisplayThemePreset.CyberSlate);
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 42 && view.SurfaceFillOpacityPercent == 58,
                "Theme preset change clobbered opacity preferences");
            vm.ColorSettings.ResetToDefaults();
            Pump(40);
            Require(view.ParticleTrackOpacityPercent == 42 && view.SurfaceFillOpacityPercent == 58,
                "ColorSettings.ResetToDefaults clobbered opacity preferences");

            // Zero exports / uploads / rebuilds.
            Require(GeometrySceneService.Shared.Metrics.Exports == metricsBefore.Exports &&
                    view.GpuSurface.UploadCount == glUploads &&
                    view.GpuSurface.TrajectoryUploadCount == glTrajUploads &&
                    view.TrajectoryBuildCount == trajBuilds,
                "Slider edits triggered geometry export or buffer upload");

            // Idle check: after settling, no continuous spurious frames fire.
            Pump(250);
            int idleFramesBefore = view.GpuSurface.FrameCount;
            Pump(450);
            Require(view.GpuSurface.FrameCount == idleFramesBefore,
                $"Viewport failed to go idle after slider edit: {idleFramesBefore} -> {view.GpuSurface.FrameCount}");

            // Check sync with View -> Appearance -> Geometry colors flyout picker.
            themeFlyout.Hide();
            var showPalette = typeof(GammaSandbox.MainWindow).GetMethod("ShowPalette", BindingFlags.Instance | BindingFlags.NonPublic)!;
            showPalette.Invoke(main, [false]);
            Pump(100);
            var menuPicker = (ColorThemePickerControl)((Flyout)typeof(GammaSandbox.MainWindow)
                .GetField("_palette", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!).Content!;
            Require(menuPicker.FindControl<Slider>("SurfaceFillOpacitySlider")!.Value == 58 &&
                    menuPicker.FindControl<Slider>("ParticleTrackOpacitySlider")!.Value == 42,
                "Geometry colors flyout did not sync opacity from Main viewport");
            menuPicker.FindControl<Button>("SurfaceFillOpacityResetButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(50);
            Require(view.SurfaceFillOpacityPercent == 100 &&
                    menuPicker.FindControl<Slider>("SurfaceFillOpacitySlider")!.Value == 100,
                "Reset button in Geometry colors flyout did not reset viewport and active picker");
            ((Flyout)typeof(GammaSandbox.MainWindow)
                .GetField("_palette", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!).Hide();
            // Reopening dock flyout must re-attach and sync to the reset value (100%).
            themeFlyout.ShowAt(themeBtn);
            Pump(60);
            Require(fillSlider.Value == 100 && fillValue.Text == "100%" && !fillReset.IsEnabled,
                $"Reopened dock flyout did not sync reset opacity: value={fillSlider.Value}, text={fillValue.Text}");
            themeFlyout.Hide();

            // Verify that all three style values are saved together after editing Solid shaded.
            view.SetSurfaceFillOpacityPercent(67);
            Pump(350);
            var persisted = ViewportPreferencesService.Load();
            var persistedFill = new SurfaceFillOpacities(50, 45, 67);
            Require(persisted.ParticleTrackOpacityPercent == 42 && persisted.SurfaceFillByStyle == persistedFill,
                $"Main opacity did not persist: {persisted}");

            // Main 2D Theme & colors must hide BOTH 3D opacity rows.
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 2;
            Pump(80);
            var dock2D = Find<ViewportHudDock>(main, "ViewportDock2D");
            var picker2D = (ColorThemePickerControl)((Flyout)dock2D.FindControl<Button>("BtnThemeColors")!.Flyout!).Content!;
            ((Flyout)dock2D.FindControl<Button>("BtnThemeColors")!.Flyout!).ShowAt(dock2D.FindControl<Button>("BtnThemeColors")!);
            Pump(80);
            Require(!picker2D.FindControl<StackPanel>("SurfaceFillOpacityRow")!.IsVisible &&
                    !picker2D.FindControl<StackPanel>("ParticleTrackOpacityRow")!.IsVisible,
                "2D Theme & colors must hide 3D opacity controls");
            ((Flyout)dock2D.FindControl<Button>("BtnThemeColors")!.Flyout!).Hide();

            // Setup 2D & 3D preview isolation + Cancel discard.
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 820, activated: false);
                var previewPicker = setup.FindControl<ColorThemePickerControl>("PreviewAppearancePicker")!;
                var previewBtn = setup.FindControl<Button>("PreviewColors")!;
                var previewFlyout = (Flyout)previewBtn.Flyout!;
                var preview3D = setup.FindControl<EventDisplay3DControl>("Dialog3DPreview")!;

                // 2D mode hides both rows.
                previewFlyout.ShowAt(previewBtn);
                Pump(60);
                Require(!previewPicker.FindControl<StackPanel>("SurfaceFillOpacityRow")!.IsVisible &&
                        !previewPicker.FindControl<StackPanel>("ParticleTrackOpacityRow")!.IsVisible,
                    "Setup 2D preview must hide both 3D opacity controls");
                previewFlyout.Hide();

                // Switch Setup to 3D preview.
                setup.FindControl<RadioButton>("Preview3DButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => preview3D.IsNativeGpuVisible, "Setup 3D preview GPU ready");
                Pump(100);
                Require(preview3D.SurfaceFillOpacityPercent == 30 && preview3D.SurfaceFillByStyle == new SurfaceFillOpacities(30, 30, 100),
                    "Setup 3D preview must start with style defaults independently of Main");
                previewFlyout.ShowAt(previewBtn);
                Pump(100);
                Require(previewPicker.FindControl<StackPanel>("SurfaceFillOpacityRow")!.IsVisible &&
                        !previewPicker.FindControl<StackPanel>("ParticleTrackOpacityRow")!.IsVisible,
                    "Setup 3D preview must show Surface fill opacity and hide Particle track opacity");
                CapturePopup(previewPicker, output, "setup-3d-appearance-geometry.png");

                var previewTabs = FindDescendant<TabControl>(previewPicker)!;
                previewTabs.SelectedIndex = 1; // Particles
                Pump(80);
                Require(!previewPicker.FindControl<StackPanel>("ParticleTrackOpacityRow")!.IsVisible,
                    "Setup 3D Particles tab must leave Particle track opacity hidden");
                CapturePopup(previewPicker, output, "setup-3d-appearance-particles-no-track-opacity.png");

                previewTabs.SelectedIndex = 0;
                var setupFillSlider = previewPicker.FindControl<Slider>("SurfaceFillOpacitySlider")!;
                setupFillSlider.Value = 25;
                Pump(120);
                Require(preview3D.SurfaceFillOpacityPercent == 25 &&
                        view.SurfaceFillOpacityPercent == 67 &&
                        ViewportPreferencesService.Load().SurfaceFillByStyle == persistedFill,
                    "Setup preview surface fill edit leaked to Main or persisted preferences");
                preview3D.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
                Require(setupFillSlider.Value == 100, "Setup Solid shaded must keep its own default");
                setupFillSlider.Value = 90;
                preview3D.SetGeometryStyle(NativeGeometryStyle.Lit);
                Require(setupFillSlider.Value == 25, "Setup Lit must restore its own preview value");
                previewFlyout.Hide();
                setup.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(100);
            }
            finally { if (setup.IsVisible) setup.Close(); }

            Require(view.SurfaceFillOpacityPercent == 67 &&
                    view.ParticleTrackOpacityPercent == 42 &&
                    ViewportPreferencesService.Load().SurfaceFillByStyle == persistedFill,
                "Setup Cancel altered Main opacity or persisted preferences");

            // Close and reopen Main to confirm preference round-trip into new window instance.
            main.Close();
            Pump(100);
            var reopened = new GammaSandbox.MainWindow();
            try
            {
                Show(reopened, 1280, 800, activated: false);
                var reopenedView = Find<EventDisplay3DControl>(reopened, "EventDisplay3D");
                Require(reopenedView.ParticleTrackOpacityPercent == 42 &&
                        reopenedView.SurfaceFillOpacityPercent == 50 && reopenedView.SurfaceFillByStyle == persistedFill,
                    $"Reopened Main did not restore opacity prefs: track={reopenedView.ParticleTrackOpacityPercent}, fill={reopenedView.SurfaceFillOpacityPercent}");
                Console.WriteLine("PASS UI themes, keyboard, readouts, Wireframe disabled, sync, Setup isolation/Cancel, idle, and reopen persistence.");
            }
            finally { reopened.Close(); }
        }
        finally { if (main.IsVisible) main.Close(); }
    }

    private static void RunCompatibilityUi(string output)
    {
        var main = new GammaSandbox.MainWindow();
        try
        {
            Show(main, 1280, 800, activated: false);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            Pump(100);
            var dock = Find<ViewportHudDock>(main, "ViewportDock3D");
            var flyout = (Flyout)dock.FindControl<Button>("BtnThemeColors")!.Flyout!;
            var picker = (ColorThemePickerControl)flyout.Content!;
            flyout.ShowAt(dock.FindControl<Button>("BtnThemeColors")!);
            Pump(80);
            Require(!picker.FindControl<StackPanel>("SurfaceFillOpacityRow")!.IsVisible &&
                    !picker.FindControl<StackPanel>("ParticleTrackOpacityRow")!.IsVisible,
                "Compatibility mode must keep native 3D opacity rows hidden");
            flyout.Hide();
            Console.WriteLine("PASS Compatibility mode hides native opacity rows.");
        }
        finally { main.Close(); }
    }

    // ------------------------------------------------------------------
    // 4. Orbit cost (standard 1k & dense 10k) + slider responsiveness
    // ------------------------------------------------------------------
    private static void RunBench(string output, bool gpu, string adapterTag)
    {
        var vm = new MainViewModel();
        SetNaiVialFixture(vm);
        var view = new EventDisplay3DControl { DataContext = vm };
        var window = new Window { Title = $"Phase 4 bench ({adapterTag})", SystemDecorations = SystemDecorations.None,
            Content = new Grid { Children = { view } } };
        var label = new TextBlock();
        using var sub = ViewportSceneSubscription.Connect(window, view, new Border { Child = label }, label,
            vm, SceneScopeId.ForMain($"p4-bench-{adapterTag}"), threeDimensional: true)!;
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

            int warmMs = gpu ? 2000 : 800;
            int sampleMs = gpu ? 6000 : 3000;
            var results = new List<object>();

            foreach (int steps in gpu ? new[] { 1000, 10000 } : new[] { 1000 })
            {
                var batch = CreateSyntheticBatch(steps, scene.Identity);
                vm.ApplyRecordedTrace(batch, append: false);
                view.ResetView();
                Pump(150);

                var configs = new (NativeGeometryStyle Style, int TrackPct, int FillPct, string Tag)[]
                {
                    (NativeGeometryStyle.SolidShaded, 100, 100, "solid-t100-f100"),
                    (NativeGeometryStyle.SolidShaded, 50, 50, "solid-t50-f50"),
                    (NativeGeometryStyle.SolidShaded, 0, 100, "solid-t0-f100"),
                    (NativeGeometryStyle.Lit, 100, 100, "lit-t100-f100")
                };
                foreach (var cfg in configs)
                {
                    view.SetGeometryStyle(cfg.Style);
                    view.SetParticleTrackOpacityPercent(cfg.TrackPct);
                    view.SetSurfaceFillOpacityPercent(cfg.FillPct);
                    view.ResetView();
                    Pump(120);
                    var metricsBefore = GeometrySceneService.Shared.Metrics;
                    int staticUploads = view.GpuSurface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0;
                    int trackUploads = view.GpuSurface?.TrajectoryUploadCount ?? 0;
                    int builds = view.TrajectoryBuildCount;
                    var summary = RunOrbitBenchTrial(window, view, gpu ? view.GpuSurface : null, warmMs, sampleMs);
                    Require(GeometrySceneService.Shared.Metrics == metricsBefore &&
                            (view.GpuSurface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0) == staticUploads &&
                            (view.GpuSurface?.TrajectoryUploadCount ?? 0) == trackUploads &&
                            view.TrajectoryBuildCount == builds,
                        $"Bench ({adapterTag}/{steps}/{cfg.Tag}) triggered exports or uploads");
                    results.Add(new { adapter = adapterTag, steps, tag = cfg.Tag,
                        style = NativeGeometryStyles.GetLabel(cfg.Style), trackOpacity = cfg.TrackPct, fillOpacity = cfg.FillPct,
                        summary.Samples, summary.AnimP50, summary.AnimP95, summary.AnimP99,
                        summary.InnerLabel, summary.InnerP50, summary.InnerP95, summary.InnerP99 });
                    Console.WriteLine($"  BENCH {adapterTag} | {steps,5} | {cfg.Tag,-15} | n={summary.Samples,4} | " +
                        $"anim p50/p95/p99={summary.AnimP50:F2}/{summary.AnimP95:F2}/{summary.AnimP99:F2} ms | " +
                        $"{summary.InnerLabel} p50/p95/p99={summary.InnerP50:F3}/{summary.InnerP95:F3}/{summary.InnerP99:F3} ms");
                }
            }

            // Slider-sweep responsiveness check (zero exports, zero uploads, zero rebuilds).
            {
                var metricsBefore = GeometrySceneService.Shared.Metrics;
                int staticUploads = view.GpuSurface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0;
                int trackUploads = view.GpuSurface?.TrajectoryUploadCount ?? 0;
                int builds = view.TrajectoryBuildCount;
                view.SetGeometryStyle(NativeGeometryStyle.SolidShaded);
                var sweepTimes = new List<double>();
                for (int i = 0; i <= 40; i++)
                {
                    int pct = i <= 20 ? 100 - i * 5 : (i - 20) * 5;
                    var sw = Stopwatch.StartNew();
                    view.SetSurfaceFillOpacityPercent(pct);
                    view.SetParticleTrackOpacityPercent(100 - pct);
                    if (gpu)
                    {
                        int target = view.GpuSurface!.FrameCount + 1;
                        Until(() => view.GpuSurface.FrameCount >= target, $"slider sweep frame {i}");
                    }
                    else
                    {
                        Pump(16);
                        var f = InvokeGetGpuFrame(view)!.Value;
                        int pw = Math.Max(1, (int)Math.Ceiling(view.Bounds.Width * window.RenderScaling));
                        int ph = Math.Max(1, (int)Math.Ceiling(view.Bounds.Height * window.RenderScaling));
                        using var bmp = new SKBitmap(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul));
                        using var canvas = new SKCanvas(bmp);
                        canvas.Scale((float)window.RenderScaling);
                        canvas.Clear(new SKColor(f.Background.R, f.Background.G, f.Background.B, 255));
                        view.SoftwareRenderer!.Render(canvas, in f, view.Bounds.Width, view.Bounds.Height, window.RenderScaling);
                    }
                    sweepTimes.Add(sw.Elapsed.TotalMilliseconds);
                }
                Require(GeometrySceneService.Shared.Metrics == metricsBefore &&
                        (view.GpuSurface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0) == staticUploads &&
                        (view.GpuSurface?.TrajectoryUploadCount ?? 0) == trackUploads &&
                        view.TrajectoryBuildCount == builds,
                    "Slider sweep triggered geometry export, mesh upload, or trajectory rebuild");
                var ordered = sweepTimes.Order().ToArray();
                double p50 = ordered[(int)Math.Round((ordered.Length - 1) * 0.5)];
                double p95 = ordered[(int)Math.Round((ordered.Length - 1) * 0.95)];
                results.Add(new { adapter = adapterTag, sliderSweep = true, steps = ordered.Length, p50Ms = p50, p95Ms = p95 });
                Console.WriteLine($"  SLIDER SWEEP {adapterTag} | n={ordered.Length} | p50={p50:F2} ms | p95={p95:F2} ms | 0 exports, 0 uploads");
            }

            File.WriteAllText(Path.Combine(output, "bench.json"),
                JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
        finally { window.Close(); SetThreadExecutionState(continuous); Pump(200); }
    }

    private static void CheckParityWithSoftware(NativeGeometrySoftwareRenderer sw, EventDisplay3DControl view,
        int width, int height, double scale, byte[] glRgba, string folder, string fileName)
    {
        var frame = InvokeGetGpuFrame(view) ?? throw new InvalidOperationException($"{fileName}: null frame for parity");
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Scale((float)scale);
        canvas.Clear(new SKColor(frame.Background.R, frame.Background.G, frame.Background.B, 255));
        sw.Render(canvas, in frame, view.Bounds.Width, view.Bounds.Height, scale);
        var swRgba = BgraToRgba(bmp.Bytes, width, height);
        SaveRgbaPng(swRgba, width, height, Path.Combine(folder, fileName + "-software-parity.png"));

        var diff = new byte[glRgba.Length];
        double sum = 0;
        int over25 = 0;
        int pxCount = width * height;
        for (int i = 0; i < glRgba.Length; i += 4)
        {
            int dr = Math.Abs(glRgba[i] - swRgba[i]);
            int dg = Math.Abs(glRgba[i + 1] - swRgba[i + 1]);
            int db = Math.Abs(glRgba[i + 2] - swRgba[i + 2]);
            sum += (dr + dg + db) / 3.0;
            if (Math.Max(dr, Math.Max(dg, db)) > 25) over25++;
            diff[i] = (byte)Math.Min(255, dr * 4);
            diff[i + 1] = (byte)Math.Min(255, dg * 4);
            diff[i + 2] = (byte)Math.Min(255, db * 4);
            diff[i + 3] = 255;
        }
        SaveRgbaPng(diff, width, height, Path.Combine(folder, fileName + "-gl-sw-diff4x.png"));
        double mad = sum / pxCount;
        double overPct = 100.0 * over25 / pxCount;
        Console.WriteLine($"  [parity:{fileName}] GL↔SW MAD={mad:F2}/255 ({overPct:F2}% px >25)");
        Require(mad < 8.0, $"GL↔SW parity MAD too high for {fileName}: {mad:F2}/255");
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

    private static ImmutableEventBatch CreateDiagnosticDepthBatch(
        ConstructedWorldIdentity world, Vec3D origin, Vec3D behindA, Vec3D behindB, Vec3D frontA, Vec3D frontB)
    {
        var events = new List<EventTrajectory>
        {
            new()
            {
                EventId = 0,
                TotalEdepKeV = 100,
                Tracks =
                [
                    new TrackTrajectory
                    {
                        TrackId = 1, Particle = "e-", InitialEnergyKeV = 500,
                        Steps =
                        [
                            new TrajectoryStep { X = behindA.X, Y = behindA.Y, Z = behindA.Z, EdepKeV = 0, Process = "init", Volume = "Crystal_Phys" },
                            new TrajectoryStep { X = behindB.X, Y = behindB.Y, Z = behindB.Z, EdepKeV = 100, Process = "eIoni", Volume = "Crystal_Phys" }
                        ]
                    },
                    new TrackTrajectory
                    {
                        TrackId = 2, Particle = "gamma", InitialEnergyKeV = 662,
                        Steps =
                        [
                            new TrajectoryStep { X = frontA.X, Y = frontA.Y, Z = frontA.Z, EdepKeV = 0, Process = "init", Volume = "World_Phys" },
                            new TrajectoryStep { X = frontB.X, Y = frontB.Y, Z = frontB.Z, EdepKeV = 0, Process = "compt", Volume = "World_Phys" }
                        ]
                    }
                ]
            }
        };
        return EventSnapshotBuilder.CreateBatch(events,
            EventBatchIdentity.CreateUnknown(1, 1, "phase4-depth-diagnostic") with { WorldIdentity = world });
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
                track.Steps.Add(new TrajectoryStep
                {
                    X = initial.x + 16 * Math.Sin(i + t * 5),
                    Y = initial.y + 45 * t,
                    Z = initial.z + 32 * t,
                    EdepKeV = j % 6 == 0 && j > 0 ? j / 4d : 0,
                    Process = "synthetic",
                    Volume = "synthetic"
                });
            }
            events.Add(new() { EventId = i, Tracks = [track], TotalEdepKeV = i % 3 == 0 ? 0 : 100 });
        }
        return EventSnapshotBuilder.CreateBatch(events,
            EventBatchIdentity.CreateUnknown(1, events.Count, $"synthetic-{steps}") with { WorldIdentity = world });
    }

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

    private static double MeanAbsDiff(byte[] a, byte[] b)
    {
        double sum = 0;
        int count = a.Length / 4;
        for (int i = 0; i < a.Length; i += 4)
            sum += (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2])) / 3.0;
        return sum / count;
    }

    private static List<int> BuildInteriorTrackMask(CapturedFrame withTrack, CapturedFrame withoutTrack)
    {
        int x0 = withTrack.Width / 3, x1 = (withTrack.Width * 2) / 3;
        int y0 = withTrack.Height / 3, y1 = (withTrack.Height * 2) / 3;
        var mask = new List<int>();
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int o = 4 * (y * withTrack.Width + x);
            int maxDiff = Math.Max(Math.Abs(withTrack.Rgba[o] - withoutTrack.Rgba[o]),
                Math.Max(Math.Abs(withTrack.Rgba[o + 1] - withoutTrack.Rgba[o + 1]),
                    Math.Abs(withTrack.Rgba[o + 2] - withoutTrack.Rgba[o + 2])));
            if (maxDiff > 120) mask.Add(o);
        }
        return mask;
    }

    private static double MeanAbsDiffOnMask(CapturedFrame a, CapturedFrame b, List<int> mask)
    {
        double sum = 0;
        foreach (int o in mask)
            sum += (Math.Abs(a.Rgba[o] - b.Rgba[o]) + Math.Abs(a.Rgba[o + 1] - b.Rgba[o + 1]) + Math.Abs(a.Rgba[o + 2] - b.Rgba[o + 2])) / 3.0;
        return sum / Math.Max(1, mask.Count);
    }

    private static int CountColor(byte[] rgba, Func<byte, byte, byte, bool> predicate)
    {
        int count = 0;
        for (int i = 0; i < rgba.Length; i += 4)
            if (predicate(rgba[i], rgba[i + 1], rgba[i + 2])) count++;
        return count;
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

    private static void CaptureControl(Control control, string path)
    {
        control.UpdateLayout();
        int w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width));
        int h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bitmap.Render(control);
        bitmap.Save(path);
    }

    private static T? FindDescendant<T>(Avalonia.LogicalTree.ILogical root) where T : class
    {
        foreach (var child in root.LogicalChildren)
        {
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }
        return null;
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

    private static void SendKey(InputElement target, Key key)
    {
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, Source = target });
    }

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static void Require(bool condition, string message) => SceneProviderRegression.Require(condition, message);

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
