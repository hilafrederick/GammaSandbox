using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using Vector = Avalonia.Vector;

namespace SceneContractRegression;

internal static class Phase2StyleBackendRegression
{
    private static readonly string[] AllCases =
    [
        "software",
        "gpu",
        "compat-legacy-prefs",
        "compat-session-override"
    ];

    internal static void RunAll(string output)
    {
        Directory.CreateDirectory(output);
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine test executable path.");
        string assembly = typeof(Phase2StyleBackendRegression).Assembly.Location;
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
            psi.ArgumentList.Add("--phase2-case");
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
                case "software":
                    psi.Environment["GS_3D_BACKEND"] = "software";
                    break;
                case "gpu":
                    psi.Environment["GS_3D_BACKEND"] = "gpu";
                    break;
                case "compat-legacy-prefs":
                    // Older preferences file lacking style fields and preferredAdapter.
                    File.WriteAllText(prefsPath, """
                        {
                          "schemaVersion": 1,
                          "threeDBackend": "Compatibility",
                          "twoDBackend": "Classic"
                        }
                        """);
                    break;
                case "compat-session-override":
                    File.WriteAllText(prefsPath, """
                        {
                          "schemaVersion": 1,
                          "threeDBackend": "Gpu",
                          "twoDBackend": "Vector",
                          "preferredAdapter": "NVIDIA"
                        }
                        """);
                    psi.Environment["GS_3D_BACKEND"] = "classic";
                    break;
            }

            Console.WriteLine($"--- Phase 2 case: {name} ---");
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
            throw new InvalidOperationException("Phase 2 style/backend regression failed: " + string.Join(", ", failures));
        Console.WriteLine($"PASS all {AllCases.Length} Phase 2 style/backend regression cases.");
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
            case "software": RunNativeCase(output, gpu: false); break;
            case "gpu": RunNativeCase(output, gpu: true); break;
            case "compat-legacy-prefs": RunCompatibilityCase(output, sessionOverride: false); break;
            case "compat-session-override": RunCompatibilityCase(output, sessionOverride: true); break;
            default: throw new ArgumentException($"Unknown Phase 2 case '{name}'.", nameof(name));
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

    private static void RunNativeCase(string output, bool gpu)
    {
        string[] expectedLabels = ["Lit", "Scientific", "Wireframe", "Solid shaded"];
        Require(NativeGeometryStyles.Supported.Select(o => o.Label).SequenceEqual(expectedLabels),
            "NativeGeometryStyles.Supported must contain exactly Lit, Scientific, Wireframe, Solid shaded");
        Require(typeof(EventDisplay3DControl).GetProperty("StyleSelectionIndex") is null &&
                typeof(EventDisplay3DControl).GetMethod("SetStyleSelectionIndex") is null &&
                typeof(EventDisplay3DControl).GetProperty("IsClassicReferenceSelected") is null &&
                typeof(EventDisplay3DControl).GetField("GeometryStyleLabels", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) is null,
            "Legacy Classic style index members were not fully removed");

        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        vm.Threads = 1;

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

            Until(() => gpu ? view.IsNativeGpuVisible : view.IsNativeSoftware3DVisible,
                gpu ? "Main native GPU ready" : "Main native software ready");
            Pump(100);
            Require(view.ClassicDrawCount == 0 && view.GeometryStyle == NativeGeometryStyle.Lit,
                $"Unexpected initial state: classic={view.ClassicDrawCount}, style={view.GeometryStyle}");

            // Record a real matched batch so we verify style changes preserve events & selected track.
            var batch = RecordSmallBatch(vm);
            vm.ApplyRecordedTrace(batch, append: false);
            vm.SelectNextTrajectory();
            var selectedEvent = vm.SelectedTrajectoryEvent!;
            var selectedTrack = selectedEvent.Tracks.First(t => t.Steps.Count > 1 && TrajectoryParticles.Classify(t.Particle) != null);
            vm.SelectedTrack = selectedTrack;
            var snapshotRef = vm.RecordedEvents;
            var rawJson = JsonSerializer.Serialize(vm.RawTrajectories);
            Pump(100);

            var cameraBefore = CaptureCamera(view);
            var metricsBefore = GeometrySceneService.Shared.Metrics;
            int trajBuildsBefore = view.TrajectoryBuildCount;
            int gpuUploadsBefore = view.GpuSurface?.UploadCount ?? 0;
            int gpuTrajUploadsBefore = view.GpuSurface?.TrajectoryUploadCount ?? 0;
            int swUploadsBefore = view.SoftwareRenderer?.UploadCount ?? 0;

            void AssertInvariant(NativeGeometryStyle expectedStyle)
            {
                Require(view.GeometryStyle == expectedStyle && view.GpuStyle == expectedStyle,
                    $"Style mismatch: GeometryStyle={view.GeometryStyle}, GpuStyle={view.GpuStyle}, expected={expectedStyle}");
                Require(view.ClassicDrawCount == 0, $"Native style switch drew Classic ({view.ClassicDrawCount})");
                Require(CaptureCamera(view) == cameraBefore, $"Style switch to {expectedStyle} changed camera state");
                Require(ReferenceEquals(vm.RecordedEvents, snapshotRef) &&
                        vm.SelectedTrajectoryEvent == selectedEvent &&
                        vm.SelectedTrack == selectedTrack &&
                        rawJson == JsonSerializer.Serialize(vm.RawTrajectories),
                    $"Style switch to {expectedStyle} altered recorded events or selected track");
                Require(GeometrySceneService.Shared.Metrics.Exports == metricsBefore.Exports &&
                        view.TrajectoryBuildCount == trajBuildsBefore,
                    $"Style switch to {expectedStyle} triggered geometry export or trajectory rebuild");
                if (gpu)
                {
                    Require(view.IsNativeGpuVisible &&
                            view.GpuSurface!.UploadCount == gpuUploadsBefore &&
                            view.GpuSurface.TrajectoryUploadCount == gpuTrajUploadsBefore,
                        $"GPU style switch to {expectedStyle} reuploaded buffers or lost GPU visibility");
                }
                else
                {
                    Require(view.IsNativeSoftware3DVisible &&
                            (view.SoftwareRenderer?.UploadCount ?? 0) == swUploadsBefore,
                        $"Software style switch to {expectedStyle} reuploaded buffers or lost software visibility");
                }
            }

            // 1. Open Theme & colors pop-out, verify options and capture screenshot.
            themeFlyout.ShowAt(themeBtn);
            Pump(120);
            AssertComboItems(dockCombo, expectedLabels, NativeGeometryStyle.Lit, "Theme & colors");
            CapturePopup(dockCombo, output, gpu ? "gpu-theme-colors-popout.png" : "main-theme-colors-popout.png");

            // Keyboard navigation (Down -> Scientific, Down -> Wireframe, Up -> Scientific) + Escape dismissal.
            dockCombo.Focus();
            Pump(40);
            SendKey(dockCombo, Key.Down);
            Pump(80);
            AssertInvariant(NativeGeometryStyle.Scientific);
            AssertMenuItems(styleMenu, expectedLabels, NativeGeometryStyle.Scientific, "View → 3D → Geometry style");
            SendKey(dockCombo, Key.Down);
            Pump(80);
            AssertInvariant(NativeGeometryStyle.Wireframe);
            AssertMenuItems(styleMenu, expectedLabels, NativeGeometryStyle.Wireframe, "View → 3D → Geometry style");
            SendKey(dockCombo, Key.Up);
            Pump(80);
            AssertInvariant(NativeGeometryStyle.Scientific);

            // Open dropdown, dismiss dropdown with Escape first, then dismiss flyout with Escape.
            dockCombo.IsDropDownOpen = true;
            Pump(60);
            var popupTop = TopLevel.GetTopLevel(dockCombo)!;
            SendKey(dockCombo, Key.Escape);
            Pump(60);
            Console.WriteLine($"  Escape on open ComboBox dropdown -> IsDropDownOpen={dockCombo.IsDropDownOpen}");
            if (dockCombo.IsDropDownOpen)
                dockCombo.IsDropDownOpen = false;
            SendKey(dockCombo, Key.Escape);
            Pump(60);
            Console.WriteLine($"  Escape on Theme & colors flyout -> IsOpen={themeFlyout.IsOpen}");
            if (themeFlyout.IsOpen)
            {
                SendKey(popupTop, Key.Escape);
                Pump(60);
                Console.WriteLine($"  Escape on flyout TopLevel -> IsOpen={themeFlyout.IsOpen}");
            }
            if (themeFlyout.IsOpen) themeFlyout.Hide();
            Pump(60);

            // Reopen Theme & colors pop-out: selected style must be preserved as Scientific.
            themeFlyout.ShowAt(themeBtn);
            Pump(100);
            AssertComboItems(dockCombo, expectedLabels, NativeGeometryStyle.Scientific, "Theme & colors reopen");
            themeFlyout.Hide();
            Pump(60);

            // 2. Open View → 3D → Geometry style menu, verify sync, capture screenshot, click Wireframe.
            viewMenu.Open(); Pump(60);
            threeDMenu.Open(); Pump(60);
            styleMenu.Open(); Pump(80);
            AssertMenuItems(styleMenu, expectedLabels, NativeGeometryStyle.Scientific, "View menu opened");
            CaptureMenuPopup(styleMenu, output, gpu ? "gpu-view-3d-style-menu.png" : "main-view-3d-style-menu.png");
            Items(styleMenu).Single(m => m.Header?.ToString() == "Wireframe").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump(100);
            styleMenu.Close(); threeDMenu.Close(); viewMenu.Close();
            Find<Menu>(main, "MainMenuBar").Close();
            Pump(60);
            AssertInvariant(NativeGeometryStyle.Wireframe);

            // Verify Theme & colors pop-out synced to Wireframe from View menu change.
            themeFlyout.ShowAt(themeBtn);
            Pump(100);
            AssertComboItems(dockCombo, expectedLabels, NativeGeometryStyle.Wireframe, "Theme & colors synced from View menu");
            themeFlyout.Hide();
            Pump(60);

            // 3. Open View → Appearance → Geometry colors…, verify it also exposes & syncs Geometry style.
            var appearanceMenu = Child(viewMenu, "Appearance");
            viewMenu.Open(); Pump(40);
            appearanceMenu.Open(); Pump(40);
            Child(appearanceMenu, "Geometry colors…").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump(120);
            appearanceMenu.Close(); viewMenu.Close();
            Find<Menu>(main, "MainMenuBar").Close();
            var paletteFlyout = (Flyout)typeof(GammaSandbox.MainWindow).GetField("_palette", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
            var palettePicker = (ColorThemePickerControl)paletteFlyout.Content!;
            var paletteCombo = palettePicker.FindControl<ComboBox>("GeometryStyleSelector")!;
            Require(paletteFlyout.IsOpen && palettePicker.FindControl<Grid>("GeometryStyleRow")!.IsVisible,
                "View → Appearance → Geometry colors… did not expose Geometry style when native 3D is active");
            AssertComboItems(paletteCombo, expectedLabels, NativeGeometryStyle.Wireframe, "Geometry colors… pop-out");
            if (!gpu) CapturePopup(paletteCombo, output, "main-view-appearance-geometry-colors.png");
            SelectComboStyle(paletteCombo, NativeGeometryStyle.Lit);
            Pump(100);
            AssertInvariant(NativeGeometryStyle.Lit);
            AssertMenuItems(styleMenu, expectedLabels, NativeGeometryStyle.Lit, "View menu synced from Geometry colors…");
            paletteFlyout.Hide();
            Pump(60);

            // 4. Open Renderer preferences dialog and verify Compatibility remains available.
            if (!gpu)
            {
                var prefsDialog = new RendererPreferencesDialog(main.BuildRendererDiagnostics);
                Show(prefsDialog, 600, 560);
                Pump(100);
                var backendCombo = prefsDialog.FindControl<ComboBox>("ThreeDBackendCombo")!;
                var backendLabels = backendCombo.Items.Cast<object>().Select(x => x.ToString() ?? "").ToArray();
                Require(backendLabels.Any(l => l.Contains("Compatibility", StringComparison.OrdinalIgnoreCase)),
                    "Renderer preferences dialog lost Compatibility entry");
                CaptureControl(prefsDialog, Path.Combine(output, "renderer-preferences-dialog.png"));
                prefsDialog.Close();
                Pump(60);
            }

            // 5. Experiment Setup → Appearance… independence, 2D hiding, reopen preservation, Escape dismissal.
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 840);
                var previewBtn = Find<Button>(setup, "PreviewColors");
                var previewFlyout = (Flyout)previewBtn.Flyout!;
                var setupPicker = (ColorThemePickerControl)previewFlyout.Content!;
                var setupRow = setupPicker.FindControl<Grid>("GeometryStyleRow")!;
                var setupCombo = setupPicker.FindControl<ComboBox>("GeometryStyleSelector")!;

                // Initially 2D is active -> Geometry style row is hidden.
                previewFlyout.ShowAt(previewBtn);
                Pump(80);
                Require(!setupRow.IsVisible, "Setup 2D preview unexpectedly exposed 3D Geometry style");
                previewFlyout.Hide();
                Pump(40);

                // Switch to 3D.
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Until(() => gpu ? draft.IsNativeGpuVisible : draft.IsNativeSoftware3DVisible,
                    gpu ? "Setup native GPU ready" : "Setup native software ready");
                Pump(100);

                int setupSwUploads = draft.SoftwareRenderer?.UploadCount ?? 0;
                int setupGpuUploads = draft.GpuSurface?.UploadCount ?? 0;
                long exportsBeforeSetupStyle = GeometrySceneService.Shared.Metrics.Exports;
                var setupCamBefore = CaptureCamera(draft);

                previewFlyout.ShowAt(previewBtn);
                Pump(120);
                Require(setupRow.IsVisible, "Setup 3D preview did not expose Geometry style");
                AssertComboItems(setupCombo, expectedLabels, NativeGeometryStyle.Lit, "Setup Appearance");
                SelectComboStyle(setupCombo, NativeGeometryStyle.Wireframe);
                Pump(100);
                Require(draft.GeometryStyle == NativeGeometryStyle.Wireframe &&
                        view.GeometryStyle == NativeGeometryStyle.Lit &&
                        CaptureCamera(draft) == setupCamBefore &&
                        GeometrySceneService.Shared.Metrics.Exports == exportsBeforeSetupStyle &&
                        (gpu ? draft.GpuSurface!.UploadCount == setupGpuUploads : (draft.SoftwareRenderer?.UploadCount ?? 0) == setupSwUploads) &&
                        draft.ClassicDrawCount == 0,
                    "Setup style selection leaked to Main, changed camera, drew Classic, or re-exported/reuploaded");
                if (!gpu) CapturePopup(setupCombo, output, "setup-3d-appearance-popout.png");

                // Escape dismisses Setup's Appearance flyout without closing ExperimentSetupDialog.
                setupCombo.Focus();
                Pump(40);
                SendKey(setupCombo, Key.Escape);
                Pump(60);
                Console.WriteLine($"  Escape on Setup Appearance flyout -> IsOpen={previewFlyout.IsOpen}, SetupVisible={setup.IsVisible}");
                if (previewFlyout.IsOpen)
                {
                    SendKey(TopLevel.GetTopLevel(setupCombo)!, Key.Escape);
                    Pump(60);
                    Console.WriteLine($"  Escape on Setup Appearance TopLevel -> IsOpen={previewFlyout.IsOpen}, SetupVisible={setup.IsVisible}");
                }
                if (previewFlyout.IsOpen) previewFlyout.Hide();
                Pump(60);
                Require(setup.IsVisible, "Escape while dismissing Appearance closed ExperimentSetupDialog");

                // Reopen Setup Appearance: Wireframe must still be selected.
                previewFlyout.ShowAt(previewBtn);
                Pump(80);
                AssertComboItems(setupCombo, expectedLabels, NativeGeometryStyle.Wireframe, "Setup Appearance reopen");
                previewFlyout.Hide();
                Pump(40);

                // Toggle Setup 3D -> 2D -> 3D: Setup preserves its independent Wireframe style.
                Find<RadioButton>(setup, "Preview2DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump(60);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => gpu ? draft.IsNativeGpuVisible : draft.IsNativeSoftware3DVisible, "Setup 3D return");
                Require(draft.GeometryStyle == NativeGeometryStyle.Wireframe && view.GeometryStyle == NativeGeometryStyle.Lit,
                    "Setup 3D->2D->3D lost independent style");

                // Main style change does not affect Setup.
                view.SetGeometryStyle(NativeGeometryStyle.Scientific);
                Pump(60);
                Require(draft.GeometryStyle == NativeGeometryStyle.Wireframe && view.GeometryStyle == NativeGeometryStyle.Scientific,
                    "Main style change leaked into Setup");
                AssertMenuItems(styleMenu, expectedLabels, NativeGeometryStyle.Scientific, "View menu final sync");

                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { if (setup.IsVisible) setup.Close(); }

            Console.WriteLine($"PASS Phase 2 ({(gpu ? "gpu" : "software")}): style selectors, keyboard/Escape, reopen, sync, independence, camera/events/track intact, 0 extra exports/uploads, 0 Classic draws.");
        }
        finally { main.Close(); Pump(200); }
    }

    private static void RunCompatibilityCase(string output, bool sessionOverride)
    {
        Require(GpuViewportPreference.Active3DBackend == Preferred3DBackend.Compatibility &&
                !GpuViewportPreference.Requested,
            $"Compatibility backend not active: {GpuViewportPreference.Active3DBackend}");
        if (sessionOverride)
        {
            Require(GpuViewportPreference.SavedPreferences.ThreeDBackend == Preferred3DBackend.Gpu &&
                    GpuViewportPreference.Active2DSource.Contains("saved preference", StringComparison.OrdinalIgnoreCase),
                "Session override corrupted saved preferences or 2D default source");
            Require(GpuViewportPreference.DefaultVector2D, "Saved Vector 2D preference was lost under GS_3D_BACKEND=classic");
        }
        else
        {
            Require(!GpuViewportPreference.DefaultVector2D &&
                    GpuViewportPreference.SavedPreferences.ThreeDBackend == Preferred3DBackend.Compatibility,
                "Legacy Compatibility/Classic preferences did not load as expected");
        }

        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        try
        {
            Show(main, 1360, 860);
            var tabs = Find<TabControl>(main, "MainTabControl");
            tabs.SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var schematic = Find<DetectorSchematicControl>(main, "DetectorSchematic");
            Until(() => view.ClassicDrawCount > 0, "Compatibility Classic 3D draw");
            Pump(80);
            Require(view.PresentationState == Viewport3DPresentationState.Compatibility &&
                    !view.CanSelectGeometryStyle &&
                    !vm.EventViewportOverlay.CanRenderAnyEvents &&
                    view.Active3DBackendLabel == "Classic reference (Compatibility)",
                $"Unexpected Compatibility state: state={view.PresentationState}, canStyle={view.CanSelectGeometryStyle}, label='{view.Active3DBackendLabel}'");
            Require(schematic.UseVectorRenderer == sessionOverride,
                $"Classic 2D preservation mismatch: expected Vector={sessionOverride}, got {schematic.UseVectorRenderer}");

            // Theme & colors pop-out hides Geometry style row in Compatibility mode.
            var dock = Find<ViewportHudDock>(main, "ViewportDock3D");
            var themeBtn = dock.FindControl<Button>("BtnThemeColors")!;
            var themeFlyout = (Flyout)themeBtn.Flyout!;
            var dockPicker = (ColorThemePickerControl)themeFlyout.Content!;
            themeFlyout.ShowAt(themeBtn);
            Pump(80);
            Require(!dockPicker.FindControl<Grid>("GeometryStyleRow")!.IsVisible,
                "Compatibility mode unexpectedly showed native Geometry style row");
            themeFlyout.Hide();

            // View → 3D → Geometry style items are disabled & unchecked with Compatibility mode reason.
            var viewMenu = Find<MenuItem>(main, "ViewMenu");
            var threeDMenu = Child(viewMenu, "3D");
            var styleMenu = Child(threeDMenu, "Geometry style");
            viewMenu.Open(); Pump(40);
            threeDMenu.Open(); Pump(40);
            styleMenu.Open(); Pump(80);
            var items = Items(styleMenu);
            Require(items.Length == NativeGeometryStyles.Supported.Length &&
                    items.All(i => !i.IsEnabled && !i.IsChecked &&
                                   (i.Header?.ToString() ?? "").Contains("Compatibility mode", StringComparison.Ordinal)),
                $"Unexpected Compatibility View menu items: {string.Join(" | ", items.Select(i => $"{i.Header}(en={i.IsEnabled},chk={i.IsChecked})"))}");
            if (!sessionOverride) CaptureMenuPopup(styleMenu, output, "compat-view-3d-style-menu.png");
            styleMenu.Close(); threeDMenu.Close(); viewMenu.Close();
            Find<Menu>(main, "MainMenuBar").Close();

            // Renderer preferences dialog keeps Compatibility selected and reports the right source.
            var prefsDialog = new RendererPreferencesDialog(main.BuildRendererDiagnostics);
            Show(prefsDialog, 600, 560);
            Pump(80);
            var backendCombo = prefsDialog.FindControl<ComboBox>("ThreeDBackendCombo")!;
            if (!sessionOverride)
            {
                Require((backendCombo.SelectedItem?.ToString() ?? "").StartsWith("Compatibility", StringComparison.Ordinal),
                    $"Legacy Compatibility not selected in Renderer preferences: '{backendCombo.SelectedItem}'");
                CaptureControl(prefsDialog, Path.Combine(output, "compat-renderer-preferences.png"));
            }
            else
            {
                Require((backendCombo.SelectedItem?.ToString() ?? "").StartsWith("GPU", StringComparison.Ordinal),
                    $"Session override mutated saved GPU preference shown in dialog: '{backendCombo.SelectedItem}'");
                Require(prefsDialog.FindControl<TextBox>("DiagnosticsBox")!.Text!.Contains("GS_3D_BACKEND=classic", StringComparison.OrdinalIgnoreCase),
                    "Diagnostics did not report GS_3D_BACKEND=classic session override");
                string persistedJson = File.ReadAllText(ViewportPreferencesService.GetPreferencesFilePath());
                Require(persistedJson.Contains("\"Gpu\"", StringComparison.Ordinal),
                    "Session override modified saved preferences file on disk");
            }
            prefsDialog.Close();

            // Calling SetGeometryStyle in Compatibility mode is a no-op.
            view.SetGeometryStyle(NativeGeometryStyle.Wireframe);
            Require(view.GeometryStyle == NativeGeometryStyle.Lit, "SetGeometryStyle mutated style in Compatibility mode");

            Console.WriteLine($"PASS Phase 2 ({(sessionOverride ? "compat-session-override" : "compat-legacy-prefs")}): Compatibility Classic 3D active, Classic 2D preserved, style selectors cleanly disabled/hidden, Renderer preferences intact.");
        }
        finally { main.Close(); Pump(150); }
    }

    private static (float Yaw, float Pitch, float Dist, Vector3 Pan, bool Ortho) CaptureCamera(EventDisplay3DControl view)
    {
        T Field<T>(string name) => (T)typeof(EventDisplay3DControl)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
        return (Field<float>("_yaw"), Field<float>("_pitch"), view.CameraDistance, Field<Vector3>("_panOffset"), view.IsOrthographic);
    }

    private static void AssertComboItems(ComboBox combo, string[] expectedLabels, NativeGeometryStyle selected, string context)
    {
        var items = combo.Items.OfType<ComboBoxItem>().ToArray();
        Require(items.Select(i => i.Content?.ToString()).SequenceEqual(expectedLabels),
            $"{context}: unexpected items [{string.Join(", ", items.Select(i => i.Content))}]");
        Require(items.All(i => i.IsEnabled && i.Tag is NativeGeometryStyle),
            $"{context}: items must all be enabled with explicit NativeGeometryStyle tags");
        Require(combo.SelectedItem is ComboBoxItem { Tag: NativeGeometryStyle actual } && actual == selected,
            $"{context}: expected selected {selected}, got {combo.SelectedItem}");
    }

    private static void SelectComboStyle(ComboBox combo, NativeGeometryStyle style)
    {
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle s && s == style);
    }

    private static void AssertMenuItems(MenuItem styleMenu, string[] expectedLabels, NativeGeometryStyle selected, string context)
    {
        var items = Items(styleMenu);
        Require(items.Select(i => i.Header?.ToString()).SequenceEqual(expectedLabels),
            $"{context}: unexpected menu headers [{string.Join(", ", items.Select(i => i.Header))}]");
        Require(items.All(i => i.IsEnabled), $"{context}: menu items must be enabled when native scene is loaded");
        var expectedLabel = NativeGeometryStyles.GetLabel(selected);
        var checkedItems = items.Where(i => i.IsChecked).Select(i => i.Header?.ToString()).ToArray();
        Require(checkedItems.Length == 1 && checkedItems[0] == expectedLabel,
            $"{context}: expected checked [{expectedLabel}], got [{string.Join(", ", checkedItems)}]");
    }

    private static ImmutableEventBatch RecordSmallBatch(MainViewModel vm)
    {
        using var service = new Geant4SimulationService();
        var config = vm.CreateSimulationConfig(731, 24, recordTrajectories: true, maxTrajectories: 24, threads: 1);
        config.RestorePrngAfterRun = true;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var task = service.RunSimulationWithEventsAsync(config, cts.Token);
        while (!task.IsCompleted) Pump(25);
        return task.GetAwaiter().GetResult().TraceBatch ?? throw new InvalidOperationException("Missing native trace batch identity");
    }

    private static MenuItem[] Items(MenuItem parent) => parent.Items.OfType<MenuItem>().ToArray();
    private static MenuItem Child(MenuItem parent, string header) => Items(parent).Single(m => m.Header?.ToString() == header);

    private static void SendKey(InputElement target, Key key)
    {
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key });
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

    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static void Require(bool condition, string message) => SceneProviderRegression.Require(condition, message);
}
