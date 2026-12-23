using System.Diagnostics;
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
using Vector = Avalonia.Vector;

namespace SceneContractRegression;

internal static class Phase1StartupRegression
{
    private static readonly string[] AllCases =
    [
        "delayed-gpu",
        "shader-fail",
        "provider-disabled",
        "explicit-compatibility",
        "startup-sentinel",
        "software-mode",
        "normal-gpu",
        "fresh-profile"
    ];

    internal static void RunAll(string output)
    {
        Directory.CreateDirectory(output);
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine test executable path.");
        string assembly = typeof(Phase1StartupRegression).Assembly.Location;
        var failures = new List<string>();
        foreach (var name in AllCases)
        {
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
            psi.ArgumentList.Add("--phase1-case");
            psi.ArgumentList.Add(name);
            psi.ArgumentList.Add(caseDir);

            psi.Environment["GS_PREFERENCES_PATH"] = prefsPath;
            psi.Environment["GS_SCENE_PROVIDER_2D"] = "0";
            psi.Environment["GS_SCENE_PROVIDER_3D"] = "1";
            psi.Environment.Remove("GS_3D_TEST_NO_FRAME");
            psi.Environment.Remove("GS_3D_TEST_FAIL_SHADER");
            psi.Environment.Remove("GS_3D_ADAPTER");
            psi.Environment.Remove("GS_3D_BACKEND");
            psi.Environment.Remove("GS_2D_BACKEND");

            switch (name)
            {
                case "delayed-gpu":
                    psi.Environment["GS_3D_BACKEND"] = "gpu";
                    psi.Environment["GS_3D_TEST_NO_FRAME"] = "1";
                    psi.Environment["GS_SCENE_PROVIDER_3D"] = "0";
                    break;
                case "shader-fail":
                    psi.Environment["GS_3D_BACKEND"] = "gpu";
                    psi.Environment["GS_3D_TEST_FAIL_SHADER"] = "1";
                    break;
                case "provider-disabled":
                    psi.Environment["GS_3D_BACKEND"] = "gpu";
                    psi.Environment["GS_SCENE_PROVIDER_3D"] = "0";
                    break;
                case "explicit-compatibility":
                    psi.Environment["GS_3D_BACKEND"] = "classic";
                    break;
                case "startup-sentinel":
                    psi.Environment["GS_3D_BACKEND"] = "gpu";
                    File.WriteAllText(Path.Combine(prefsDir, "gpu_startup_pending.json"),
                        """{"mode":"Gpu","adapter":"default","startedUtc":"2026-12-23T00:00:00Z"}""");
                    break;
                case "software-mode":
                    psi.Environment["GS_3D_BACKEND"] = "software";
                    break;
                case "normal-gpu":
                    psi.Environment["GS_3D_BACKEND"] = "gpu";
                    break;
                case "fresh-profile":
                    psi.Environment.Remove("GS_SCENE_PROVIDER_2D");
                    psi.Environment.Remove("GS_SCENE_PROVIDER_3D");
                    break;
            }

            Console.WriteLine($"--- Phase 1 case: {name} ---");
            using var proc = Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            File.WriteAllText(Path.Combine(caseDir, "stdout.log"), stdout);
            File.WriteAllText(Path.Combine(caseDir, "stderr.log"), stderr);
            Console.Write(stdout);
            if (!string.IsNullOrWhiteSpace(stderr)) Console.Error.Write(stderr);
            if (proc.ExitCode != 0)
                failures.Add($"{name} (exit {proc.ExitCode})");
        }

        if (failures.Count > 0)
            throw new InvalidOperationException("Phase 1 startup regression failed: " + string.Join(", ", failures));
        Console.WriteLine($"PASS all {AllCases.Length} Phase 1 startup regression cases.");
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
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();

        switch (name)
        {
            case "delayed-gpu": RunDelayedGpu(output); break;
            case "shader-fail": RunShaderFail(output); break;
            case "provider-disabled": RunProviderDisabled(output); break;
            case "explicit-compatibility": RunExplicitCompatibility(output); break;
            case "startup-sentinel": RunStartupSentinel(output); break;
            case "software-mode": RunSoftwareMode(output); break;
            case "normal-gpu": RunNormalGpu(output); break;
            case "fresh-profile": RunNormalGpu(output, freshProfile: true); break;
            default: throw new ArgumentException($"Unknown Phase 1 case '{name}'.", nameof(name));
        }
    }

    private static void SetFixture(MainViewModel vm)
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

    private static NativeGeometryScene ExportScene(MainViewModel vm, SceneScopeId scope, long gen)
    {
        var req = SceneSnapshotAdapter.CreateGeometryRequest(vm, scope, new SceneRevisionId(scope, gen));
        var prepared = PreparedGeometryExport.Create(req, vm.CreateSimulationConfig(), MeshDetailPolicy.Standard);
        return GeometrySceneService.Shared.GetAsync(prepared, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static EventBatchIdentity MakeMatchedBatch(NativeGeometryScene scene, string batchId = "p1-matched") =>
        new(batchId, 1, 0, 1, scene.Status.WorldIdentity!, DateTimeOffset.UtcNow);

    private static EventTrajectory MakeSimpleEvent(int id = 0) => new()
    {
        EventId = id,
        TotalEdepKeV = 661.7,
        Tracks =
        [
            new TrackTrajectory
            {
                TrackId = 1, ParentId = 0, Particle = "gamma", InitialEnergyKeV = 661.7,
                Steps =
                [
                    new TrajectoryStep { X = 0, Y = 50, Z = 50.7, EdepKeV = 0, Process = "init", Volume = "Matrix_Phys" },
                    new TrajectoryStep { X = 0, Y = 50, Z = 20, EdepKeV = 661.7, Process = "phot", Volume = "Crystal_Phys" }
                ]
            }
        ]
    };

    private static void RunDelayedGpu(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        var scope = SceneScopeId.ForMain("phase1-delayed-gpu");
        var validScene = ExportScene(vm, scope, 1);
        var batch = EventSnapshotBuilder.FromSingleBatch(1, [MakeSimpleEvent()], MakeMatchedBatch(validScene)).Batches[0];
        vm.ApplyRecordedTrace(batch, append: false);

        try
        {
            Show(main, 1280, 850);
            var tabs = Find<TabControl>(main, "MainTabControl");
            tabs.SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            Pump(80);

            // GS_SCENE_PROVIDER_3D=0 initially put it in Unavailable. Drive deterministic sequence from Pending.
            Require(view.ClassicDrawCount == 0, $"Unexpected Classic draw before pending sequence: {view.ClassicDrawCount}");

            // 1. Waiting for native geometry (dark theme)
            var pending = new GeometrySceneUpdate(new SceneRevisionId(scope, 1), null, null,
                SceneAvailabilityStatus.Pending(SceneSourceKind.ClassicReference, "Exporting native geometry."));
            view.SetGpuScene(pending);
            Pump(60);
            Capture(view, output, "01-waiting-geometry-dark.png");
            Require(view.PresentationState == Viewport3DPresentationState.WaitingForNativeGeometry &&
                view.LastRenderedState == Viewport3DPresentationState.WaitingForNativeGeometry &&
                view.ClassicDrawCount == 0 && view.PlaceholderDrawCount > 0 &&
                !vm.EventViewportOverlay.CanRenderAnyEvents &&
                view.Active3DBackendLabel == "Waiting for native geometry",
                $"WaitingForNativeGeometry invariant failed: state={view.PresentationState}, last={view.LastRenderedState}, classic={view.ClassicDrawCount}, placeholder={view.PlaceholderDrawCount}, overlay={vm.EventViewportOverlay.CanRenderAnyEvents}");

            var pendingStatus = view.GetPresentationStatus(true, vm.HasTrajectories, vm.IsSingleEvent,
                vm.EventViewportSelectionEligible, vm.EventViewportOverlay, pending.Status);
            Require(pendingStatus.Label == "Waiting for native geometry…", $"Unexpected pending label: '{pendingStatus.Label}'");

            // Clicking where the hidden particle legend card sits must NOT toggle filters on the placeholder.
            bool origGammas = vm.ShowGammas;
            Click(main, view, new Point(view.Bounds.Width - 130, 60));
            Require(vm.ShowGammas == origGammas, "Hidden legend on waiting placeholder toggled particle filter");

            // Light theme waiting placeholder check
            var origPreset = vm.ColorSettings.Preset;
            vm.ColorSettings.Preset = DisplayThemePreset.LightPublication;
            Pump(40);
            Capture(view, output, "01b-waiting-geometry-light.png");
            vm.ColorSettings.Preset = origPreset;

            // 2. Native scene arrives, first OpenGL frame delayed (GS_3D_TEST_NO_FRAME=1 -> 0 GL frames).
            var ready = new GeometrySceneUpdate(new SceneRevisionId(scope, 2), null, validScene, validScene.Status);
            view.SetGpuScene(ready);
            Pump(80);
            Capture(view, output, "02-waiting-gpu-frame.png");
            Require(view.PresentationState == Viewport3DPresentationState.WaitingForGpuFrame &&
                view.LastRenderedState == Viewport3DPresentationState.WaitingForGpuFrame &&
                view.ClassicDrawCount == 0 && view.GpuSurface is { FrameCount: 0, Opacity: 0 } &&
                !view.IsNativeGpuVisible && !view.IsNativeSoftware3DVisible &&
                !vm.EventViewportOverlay.CanRenderAnyEvents &&
                view.Active3DBackendLabel == "Waiting for first GPU frame",
                $"WaitingForGpuFrame invariant failed: state={view.PresentationState}, classic={view.ClassicDrawCount}, glFrames={view.GpuSurface?.FrameCount}, overlay={vm.EventViewportOverlay.CanRenderAnyEvents}");

            var waitGpuStatus = view.GetPresentationStatus(true, vm.HasTrajectories, vm.IsSingleEvent,
                vm.EventViewportSelectionEligible, vm.EventViewportOverlay, ready.Status);
            Require(waitGpuStatus.Label == "Waiting for first GPU frame · Tracks pending",
                $"Unexpected waiting-GPU label with tracks: '{waitGpuStatus.Label}'");

            // 3. Stale first-frame tokens and strictly older SceneRevisionId must be rejected.
            long sceneGen = view.SceneGeneration;
            long hostGen = view.HostGeneration;
            view.ShowGpuFrame(new(validScene, sceneGen - 1, hostGen));
            view.ShowGpuFrame(new(validScene, sceneGen, hostGen - 1));
            var clonedScene = validScene with { };
            view.ShowGpuFrame(new(clonedScene, sceneGen, hostGen));
            Require(view.PresentationState == Viewport3DPresentationState.WaitingForGpuFrame && !view.IsNativeGpuVisible,
                "Stale ShowGpuFrame token prematurely revealed GPU surface");

            var staleRevision = new GeometrySceneUpdate(new SceneRevisionId(scope, 1), null, null,
                new SceneAvailabilityStatus(SceneTrustState.Unavailable, SceneSourceKind.Unavailable, "Older revision.", []));
            view.SetGpuScene(staleRevision);
            Require(view.PresentationState == Viewport3DPresentationState.WaitingForGpuFrame &&
                ReferenceEquals(view.ActiveNativeScene, validScene),
                "Strictly older SceneRevisionId overwrote newer scene");

            // 4. Geometry edit invalidation (Stale status) clears scene & overlay eligibility promptly.
            var staleEdit = new GeometrySceneUpdate(new SceneRevisionId(scope, 3), null, null,
                SceneAvailabilityStatus.Stale(SceneSourceKind.ClassicReference, "Geometry inputs changed."));
            view.SetGpuScene(staleEdit);
            Pump(60);
            Capture(view, output, "03-updating-geometry.png");
            Require(view.PresentationState == Viewport3DPresentationState.WaitingForNativeGeometry &&
                view.ClassicDrawCount == 0 && !vm.EventViewportOverlay.CanRenderAnyEvents,
                "Stale geometry edit did not stay on waiting placeholder with suppressed overlay");
            view.ShowGpuFrame(new(validScene, sceneGen, hostGen));
            Require(!view.IsNativeGpuVisible && view.PresentationState == Viewport3DPresentationState.WaitingForNativeGeometry,
                "Late first-frame callback after geometry edit leaked into WaitingForNativeGeometry");

            // 5. Deliver updated scene, verify resize keeps placeholder & zero Classic draws, then let 3s watchdog fire.
            var updated = new GeometrySceneUpdate(new SceneRevisionId(scope, 4), null, validScene, validScene.Status);
            view.SetGpuScene(updated);
            main.Width = 1160;
            Pump(80);
            Capture(view, output, "02b-waiting-gpu-frame-resized.png");
            Require(view.PresentationState == Viewport3DPresentationState.WaitingForGpuFrame &&
                view.ClassicDrawCount == 0 && view.GpuSurface!.FrameCount == 0,
                "Resize during WaitingForGpuFrame drew Classic or altered state");

            Until(() => view.GpuFallbackReason is not null, "no-frame watchdog expiry", timeoutSeconds: 8);
            Pump(80);
            Capture(view, output, "04-watchdog-software-fallback.png");
            Require(view.PresentationState == Viewport3DPresentationState.NativeSoftwareReady &&
                view.IsNativeSoftware3DVisible && !view.IsNativeGpuVisible &&
                view.NativeSoftwareDrawCount > 0 && view.ClassicDrawCount == 0 &&
                vm.EventViewportOverlay.CanRenderAnyEvents &&
                view.Active3DBackendLabel == "Native software 3D (fallback)",
                $"Watchdog fallback failed: state={view.PresentationState}, swDraws={view.NativeSoftwareDrawCount}, classic={view.ClassicDrawCount}, overlay={vm.EventViewportOverlay.CanRenderAnyEvents}");

            // 6. Missing exporter & unsupported native part show NativeGeometryUnavailable with zero Classic draws.
            var missing = new GeometrySceneUpdate(new SceneRevisionId(scope, 5), null, null,
                new SceneAvailabilityStatus(SceneTrustState.Unavailable, SceneSourceKind.LocalPreview,
                    "g4_geometry_export.exe was not found next to the application.", []));
            view.SetGpuScene(missing);
            Pump(60);
            Capture(view, output, "05-native-unavailable.png");
            Require(view.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable &&
                view.ClassicDrawCount == 0 && !view.IsNativeSoftware3DVisible &&
                !vm.EventViewportOverlay.CanRenderAnyEvents,
                $"Missing exporter did not enter NativeGeometryUnavailable cleanly: state={view.PresentationState}, classic={view.ClassicDrawCount}");
            var unavailStatus = view.GetPresentationStatus(true, vm.HasTrajectories, vm.IsSingleEvent,
                vm.EventViewportSelectionEligible, vm.EventViewportOverlay, missing.Status);
            Require(unavailStatus.Label == "Native geometry unavailable · Compatibility available" &&
                unavailStatus.TooltipExtra?.Contains("Renderer preferences") == true,
                $"Unavailable status missing recovery guidance: label='{unavailStatus.Label}', tip='{unavailStatus.TooltipExtra}'");

            var idx = validScene.Placements.IndexOf(validScene.Placements.First(p => p.PartId == "crystal"));
            var unsupported = validScene with
            {
                Placements = validScene.Placements.SetItem(idx, validScene.Placements[idx] with { PartId = "native/UnsupportedPartTest" })
            };
            view.SetGpuScene(new GeometrySceneUpdate(new SceneRevisionId(scope, 6), null, unsupported, validScene.Status));
            Pump(60);
            Require(view.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable &&
                view.ClassicDrawCount == 0 &&
                view.GpuFallbackReason?.Contains("UnsupportedPartTest") == true,
                $"Unsupported native part did not show NativeGeometryUnavailable: state={view.PresentationState}, reason='{view.GpuFallbackReason}'");

            // 7. Mismatched NativePreview status without scene payload also shows NativeGeometryUnavailable (never stuck pending).
            view.SetGpuScene(new GeometrySceneUpdate(new SceneRevisionId(scope, 7), null, null, validScene.Status));
            Pump(60);
            Require(view.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable && view.ClassicDrawCount == 0,
                "NativePreview status with null payload got stuck waiting");

            // 8. Setup 3D preview (pure geometry preview) waits cleanly with zero Classic draws and rejects stale token on Cancel.
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 850);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                draft.ResetGpuFailure();
                var draftScope = SceneScopeId.ForDraft("phase1-draft");
                draft.SetGpuScene(new GeometrySceneUpdate(new SceneRevisionId(draftScope, 1), null, null,
                    SceneAvailabilityStatus.Pending(SceneSourceKind.ClassicReference)));
                Pump(60);
                Require(draft.IsPureGeometryPreview &&
                    draft.PresentationState == Viewport3DPresentationState.WaitingForNativeGeometry &&
                    draft.ClassicDrawCount == 0,
                    "Setup waiting for native geometry drew Classic");
                draft.SetGpuScene(new GeometrySceneUpdate(new SceneRevisionId(draftScope, 2), null, validScene, validScene.Status));
                Pump(60);
                Capture(draft, output, "06-setup-waiting-gpu-frame.png");
                var draftToken = new NativeGeometryFrameToken(validScene, draft.SceneGeneration, draft.HostGeneration);
                Require(draft.PresentationState == Viewport3DPresentationState.WaitingForGpuFrame &&
                    draft.ClassicDrawCount == 0,
                    "Setup waiting for first GPU frame drew Classic");
                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(60);
                draft.ShowGpuFrame(draftToken);
                Require(!draft.IsNativeGpuVisible && draft.ClassicDrawCount == 0,
                    "Late Setup frame callback revealed closed preview");
            }
            finally { if (setup.IsVisible) setup.Close(); }

            Console.WriteLine($"PASS delayed-gpu: 0 Classic draws across pending, waiting-GPU, stale-token, edit, watchdog fallback, unavailable, unsupported, and Setup Cancel (placeholders={view.PlaceholderDrawCount}, swDraws={view.NativeSoftwareDrawCount}).");
        }
        finally { main.Close(); Pump(150); }
    }

    private static void RunShaderFail(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1280, 850);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<TextBlock>(main, "Scene3DText");
            Until(() => view.GpuFallbackReason is not null && view.IsNativeSoftware3DVisible, "shader failure fallback");
            Pump(100);
            Capture(view, output, "shader-fail-software.png");
            Require(view.ClassicDrawCount == 0 &&
                view.GpuSurface is { InitCount: > 0, FrameCount: 0 } &&
                view.GpuFallbackReason!.Contains("GS_3D_TEST_FAIL_SHADER", StringComparison.Ordinal) &&
                badge.Text!.Contains("Native software 3D (fallback)"),
                $"Shader fail unexpected state: classic={view.ClassicDrawCount}, init={view.GpuSurface?.InitCount}, glFrames={view.GpuSurface?.FrameCount}, badge='{badge.Text}', reason='{view.GpuFallbackReason}'");
            Console.WriteLine($"PASS shader-fail: 0 Classic draws, GL init={view.GpuSurface!.InitCount}, GL frames=0, badge='{badge.Text}'.");
        }
        finally { main.Close(); Pump(150); }
    }

    private static void RunProviderDisabled(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1280, 850);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<Border>(main, "Scene3DBadge");
            var badgeText = Find<TextBlock>(main, "Scene3DText");
            Pump(120);
            Capture((Control)view.Parent!, output, "provider-disabled-main.png");
            Require(view.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable &&
                view.ClassicDrawCount == 0 && badge.IsVisible &&
                badgeText.Text == "Native geometry unavailable · Compatibility available" &&
                (ToolTip.GetTip(badge)?.ToString() ?? "").Contains("Scene provider disabled"),
                $"Provider disabled Main failed: state={view.PresentationState}, classic={view.ClassicDrawCount}, badgeVisible={badge.IsVisible}, text='{badgeText.Text}'");

            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 850);
                Pump(80);
                var draftBadge = Find<Border>(setup, "DraftScene3DBadge");
                Require(!draftBadge.IsVisible, "Hidden Setup 3D badge leaked over 2D preview when provider disabled");
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(80);
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Capture(draft, output, "provider-disabled-setup.png");
                Require(draft.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable &&
                    draft.ClassicDrawCount == 0 && draftBadge.IsVisible,
                    $"Provider disabled Setup 3D failed: state={draft.PresentationState}, classic={draft.ClassicDrawCount}, badgeVisible={draftBadge.IsVisible}");
            }
            finally { if (setup.IsVisible) setup.Close(); }
            Console.WriteLine("PASS provider-disabled: 0 Classic draws on Main and Setup, sibling badge visibility accurate.");
        }
        finally { main.Close(); Pump(150); }
    }

    private static void RunExplicitCompatibility(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1280, 850);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<TextBlock>(main, "Scene3DText");
            Until(() => view.ClassicDrawCount > 0 && badge.Text?.StartsWith("Native geometry ready") == true,
                "explicit Compatibility render and native badge");
            Pump(80);
            Capture((Control)view.Parent!, output, "explicit-compatibility-main.png");
            Require(view.PresentationState == Viewport3DPresentationState.Compatibility &&
                view.ClassicDrawCount > 0 && view.PlaceholderDrawCount == 0 &&
                !vm.EventViewportOverlay.CanRenderAnyEvents &&
                view.Active3DBackendLabel == "Classic reference (Compatibility)",
                $"Explicit Compatibility failed: state={view.PresentationState}, classic={view.ClassicDrawCount}, placeholder={view.PlaceholderDrawCount}, label='{view.Active3DBackendLabel}'");
            Console.WriteLine($"PASS explicit-compatibility: ClassicDrawCount={view.ClassicDrawCount}, PlaceholderDrawCount=0, badge='{badge.Text}'.");
        }
        finally { main.Close(); Pump(150); }
    }

    private static void RunStartupSentinel(string output)
    {
        Require(GpuViewportPreference.Active3DBackend == Preferred3DBackend.Software &&
            GpuViewportPreference.StartupRecoveryMessage is not null,
            $"Startup sentinel did not trigger Software recovery: backend={GpuViewportPreference.Active3DBackend}");
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1280, 850);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<TextBlock>(main, "Scene3DText");
            Until(() => view.IsNativeSoftware3DVisible, "sentinel Software 3D ready");
            Pump(100);
            Capture((Control)view.Parent!, output, "startup-sentinel-software.png");
            Require(view.ClassicDrawCount == 0 && view.GpuSurface is null &&
                badge.Text == "Native software 3D · Geometry only",
                $"Startup sentinel unexpected state: classic={view.ClassicDrawCount}, surface={view.GpuSurface != null}, badge='{badge.Text}'");
            Console.WriteLine($"PASS startup-sentinel: forced Software 3D, 0 GL init, 0 Classic draws, badge='{badge.Text}'.");
        }
        finally { main.Close(); Pump(150); }
    }

    private static void RunSoftwareMode(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1280, 850);
            var tabs = Find<TabControl>(main, "MainTabControl");
            tabs.SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<TextBlock>(main, "Scene3DText");
            Until(() => view.IsNativeSoftware3DVisible, "software mode ready");
            Pump(100);
            Capture((Control)view.Parent!, output, "software-mode-main.png");
            Require(view.ClassicDrawCount == 0 && view.NativeSoftwareDrawCount > 0 &&
                view.GpuSurface is null && badge.Text == "Native software 3D · Geometry only",
                $"Software mode failed: classic={view.ClassicDrawCount}, sw={view.NativeSoftwareDrawCount}, badge='{badge.Text}'");

            // Warm tab return stays free of Classic draws.
            tabs.SelectedIndex = 0;
            Pump(80);
            tabs.SelectedIndex = 1;
            Until(() => view.IsNativeSoftware3DVisible, "software mode warm tab return");
            Require(view.ClassicDrawCount == 0, "Warm tab return in Software mode drew Classic");
            Console.WriteLine($"PASS software-mode: 0 Classic draws (cold + warm), swDraws={view.NativeSoftwareDrawCount}, badge='{badge.Text}'.");
        }
        finally { main.Close(); Pump(150); }
    }

    private static void RunNormalGpu(string output, bool freshProfile = false)
    {
        if (freshProfile)
        {
            Require(!File.Exists(ViewportPreferencesService.GetPreferencesFilePath()) &&
                    GpuViewportPreference.Active3DBackend == Preferred3DBackend.Auto &&
                    GpuViewportPreference.Active3DSource == "default" &&
                    GpuViewportPreference.Active2DBackend == Preferred2DBackend.Vector &&
                    GpuViewportPreference.Active2DSource == "default",
                "A fresh profile must select Auto 3D and Vector 2D without renderer overrides");
        }
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1280, 850);
            var tabs = Find<TabControl>(main, "MainTabControl");
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<TextBlock>(main, "Scene3DText");

            double? firstSceneMs = null;
            double? firstGlFrameMs = null;
            double? firstVisibleMs = null;
            string? firstVisibleBackend = null;
            bool hookedSurface = false;
            var watch = Stopwatch.StartNew();

            void HookStatus()
            {
                if (firstSceneMs is null && view.ActiveNativeScene is not null)
                    firstSceneMs = watch.Elapsed.TotalMilliseconds;
                if (!hookedSurface && view.GpuSurface is { } s)
                {
                    hookedSurface = true;
                    s.FrameRendered += _ =>
                    {
                        firstGlFrameMs ??= watch.Elapsed.TotalMilliseconds;
                    };
                }
                if (firstVisibleMs is null && view.IsNativeSceneVisible)
                {
                    firstVisibleMs = watch.Elapsed.TotalMilliseconds;
                    firstVisibleBackend = view.Active3DBackendLabel;
                }
            }

            view.GpuStatusChanged += HookStatus;
            watch.Restart();
            tabs.SelectedIndex = 1;
            Until(() => view.IsNativeGpuVisible, "normal GPU ready", timeoutSeconds: 15);
            HookStatus();
            Pump(100);
            var surface = view.GpuSurface!;
            Require(view.ClassicDrawCount == 0, $"Cold normal GPU startup drew Classic {view.ClassicDrawCount} times");
            Console.WriteLine($"Cold callback observations (not display scanout): " +
                $"firstNativeScene={firstSceneMs:F1} ms, firstCompletedGlFrame={firstGlFrameMs:F1} ms, " +
                $"firstVisibleRenderer={firstVisibleBackend} at {firstVisibleMs:F1} ms, " +
                $"ClassicDraws={view.ClassicDrawCount}, Placeholders={view.PlaceholderDrawCount}, badge='{badge.Text}'.");
            Capture((Control)view.Parent!, output, "normal-gpu-main-ui.png");

            // Idle check (3 seconds, zero draws).
            Pump(150);
            int idleBase = surface.FrameCount;
            Pump(3000);
            Require(surface.FrameCount == idleBase && view.ClassicDrawCount == 0,
                $"Idle GPU rendered extra frames: {idleBase} -> {surface.FrameCount}, classic={view.ClassicDrawCount}");

            // Simulated context loss falls back to Native software 3D (0 Classic draws) and recovers to GPU.
            view.SimulateContextLoss();
            Require(view.PresentationState == Viewport3DPresentationState.NativeSoftwareReady &&
                view.ClassicDrawCount == 0 && badge.Text!.Contains("recovering GPU"),
                $"Context loss state unexpected: state={view.PresentationState}, classic={view.ClassicDrawCount}, badge='{badge.Text}'");
            Capture((Control)view.Parent!, output, "normal-gpu-context-loss.png");
            surface.RequestNextFrameRendering();
            Until(() => view.IsNativeGpuVisible && view.ClassicDrawCount == 0, "GPU recovery after context loss");

            // Warm tab switch away and back with zero Classic draws.
            tabs.SelectedIndex = 0;
            Pump(120);
            var warmWatch = Stopwatch.StartNew();
            double? warmSceneMs = null, warmVisibleMs = null;
            void WarmHook()
            {
                if (warmSceneMs is null && view.ActiveNativeScene is not null) warmSceneMs = warmWatch.Elapsed.TotalMilliseconds;
                if (warmVisibleMs is null && view.IsNativeGpuVisible) warmVisibleMs = warmWatch.Elapsed.TotalMilliseconds;
            }
            view.GpuStatusChanged += WarmHook;
            tabs.SelectedIndex = 1;
            Until(() => view.IsNativeGpuVisible, "warm tab return GPU ready");
            view.GpuStatusChanged -= WarmHook;
            Require(view.ClassicDrawCount == 0, $"Warm tab return drew Classic {view.ClassicDrawCount} times");
            Console.WriteLine($"Warm tab callback observations (not display scanout): " +
                $"firstNativeScene={warmSceneMs:F1} ms, firstVisibleGpu={warmVisibleMs:F1} ms, ClassicDraws={view.ClassicDrawCount}.");

            // Switching native geometry styles preserves GPU visibility and keeps ClassicDrawCount at zero.
            var initialDist = view.CameraDistance;
            foreach (var style in new[] { NativeGeometryStyle.Scientific, NativeGeometryStyle.Wireframe, NativeGeometryStyle.Lit })
            {
                view.SetGeometryStyle(style);
                Pump(40);
                Require(view.PresentationState == Viewport3DPresentationState.GpuReady &&
                    view.GeometryStyle == style && view.CameraDistance == initialDist &&
                    view.ClassicDrawCount == 0,
                    $"Style switch to {style} altered presentation state, camera, or drew Classic");
            }
            long classicAfterToggle = view.ClassicDrawCount;

            // Setup preview cold & Cancel isolation with zero Classic draws.
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 850);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Until(() => draft.IsNativeGpuVisible, "Setup GPU ready");
                Require(draft.ClassicDrawCount == 0 && draft.IsPureGeometryPreview,
                    $"Setup GPU drew Classic ({draft.ClassicDrawCount})");
                Capture(draft, output, "normal-gpu-setup-ui.png");
                setup.WorkingViewModel.DetectorYMm = 55;
                Pump(40);
                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(80);
                Require(vm.DetectorYMm == 50 && draft.ClassicDrawCount == 0 && view.ClassicDrawCount == classicAfterToggle,
                    "Setup edit/Cancel mutated Main or drew Classic");
            }
            finally { if (setup.IsVisible) setup.Close(); }

            Console.WriteLine($"PASS normal-gpu: 0 Classic draws during native startup, idle, context loss/recovery, warm tab, return from Classic, and Setup preview.");
            if (freshProfile)
            {
                tabs.SelectedIndex = 2;
                var schematic = Find<DetectorSchematicControl>(main, "DetectorSchematic");
                Until(() => schematic.VectorModel?.Provenance == SchematicProvenance.NativeConstructed,
                    "fresh profile native Vector schematic ready");
                Require(schematic.UseVectorRenderer, "A fresh profile opened the Classic schematic");
                Console.WriteLine("PASS fresh profile: default Auto GPU startup and native Vector schematic.");
            }
        }
        finally { main.Close(); Pump(200); }
    }

    private static void Click(Window root, Control view, Point local)
    {
        var point = view.TranslatePoint(local, root)!.Value;
        using var pointer = new Avalonia.Input.Pointer(81, PointerType.Mouse, true);
        view.RaiseEvent(new PointerPressedEventArgs(view, pointer, root, point, 0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
            KeyModifiers.None, 1));
        view.RaiseEvent(new PointerReleasedEventArgs(view, pointer, root, point, 0,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
            KeyModifiers.None, MouseButton.Left));
    }

    private static void Capture(Control control, string output, string fileName)
    {
        control.UpdateLayout();
        int w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width));
        int h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        bitmap.Render(control);
        bitmap.Save(Path.Combine(output, fileName));
    }

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static void Require(bool condition, string message) => SceneProviderRegression.Require(condition, message);

    private static void Show(Window window, int width, int height)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(32, 32);
        window.Width = width;
        window.Height = height;
        window.Show();
        Pump(100);
        window.UpdateLayout();
    }

    private static void Until(Func<bool> condition, string label, int timeoutSeconds = 10)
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
}
