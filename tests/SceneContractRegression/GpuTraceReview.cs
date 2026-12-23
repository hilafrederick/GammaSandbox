using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static partial class GpuViewportRegression
{
    private static void RunTraceReview(string output)
    {
        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        SetFixture(vm);
        vm.ColorSettings.ApplyPreset(DisplayThemePreset.CyberSlate);
        vm.Threads = 1;
        try
        {
            Show(main, 1280, 850, activated: true);
            var tabs = Find<TabControl>(main, "MainTabControl");
            tabs.SelectedIndex = 1;
            var view = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var badge = Find<TextBlock>(main, "Scene3DText");
            Until(() => view.IsNativeGpuVisible, "main native geometry");
            var surface = view.GpuSurface!;

            var completed = RecordTrace(vm);
            var batch = completed.TraceBatch ?? throw new InvalidOperationException("Native trace identity missing");
            vm.ApplyRecordedTrace(batch, append: false);
            var raw = JsonSerializer.Serialize(completed.Spectrum.Trajectories);
            var snapshot = vm.RecordedEvents;
            int rawSteps = snapshot.TotalStepCount;
            Require(raw == JsonSerializer.Serialize(vm.RawTrajectories) && vm.RawTrajectories[0].EventId == 0 &&
                vm.ShowAllTrajectories && rawSteps > 0, "Native event fields were changed before rendering");
            File.WriteAllText(Path.Combine(output, "recorded-events.json"), raw);
            Console.WriteLine($"Recorded {snapshot.AllEvents.Length} events, {snapshot.TotalTrackCount} tracks, {rawSteps} steps, digest {batch.Identity.WorldIdentity.PhysicalDigest}.");
            var matched = Capture(surface, output, "main-recorded-overlay");
            Require(matched.Info.SubmittedSegments > 0 && matched.Info.HitMarkers > 0 && matched.Info.SourceMarkers > 0 &&
                badge.Text!.Contains("Matched to run"), "Matched traces did not reach GPU draw ranges");

            vm.EventDetailsOpen = true;
            vm.SelectNextTrajectory();
            var evt = vm.RawTrajectories[0];
            vm.SelectedTrack = evt.Tracks.First(track => track.Steps.Count > 1 && TrajectoryParticles.Classify(track.Particle) != null);
            var selected = Capture(surface, output, "main-recorded-event-zero");
            Require(selected.Info.HighlightSegments > 0 && selected.Info.SubmittedSegments < matched.Info.SubmittedSegments &&
                vm.EventHeading == "Event #0" && vm.EventDeposit == $"{evt.TotalEdepKeV:G} keV in detector", "Event zero or its selected track was lost");
            var trackRef = vm.SelectedTrack;
            int builds = view.TrajectoryBuildCount, uploads = surface.TrajectoryUploadCount, staticUploads = surface.UploadCount;
            var metrics = GeometrySceneService.Shared.Metrics;
            foreach (int row in Enumerable.Range(0, 6))
            {
                ClickLegend(main, view, row);
                Require(row switch
                {
                    0 => !vm.ShowGammas, 1 => !vm.ShowElectrons, 2 => !vm.ShowPositrons,
                    3 => !vm.ShowAlphas, 4 => !vm.ShowHits, _ => !vm.ShowSourcePoints
                }, $"Legend switch {row} did not route to the view model");
            }
            var hidden = Capture(surface, output, "main-recorded-filters");
            Require(hidden.Info.SubmittedSegments == 0 && hidden.Info.HitMarkers == 0 && hidden.Info.SourceMarkers == 0 &&
                vm.SelectedTrack == trackRef && vm.TrackNotice.Contains("Hidden"), "Filters removed raw inspection or left an overlay");
            vm.ResetEventFilters();
            vm.FilterInteractingOnly = true;
            ObserveInput(surface, "Main drag", () => Drag(main, view, new(220, 270), new(286, 315), left: true));
            ObserveInput(surface, "Main wheel", () => Wheel(main, view, 1));
            vm.ColorSettings.GammaTrackThickness += 0.5;
            var moved = Capture(surface, output, "main-recorded-input");
            Require(!moved.Pixels.SequenceEqual(selected.Pixels) && builds == view.TrajectoryBuildCount &&
                uploads == surface.TrajectoryUploadCount && staticUploads == surface.UploadCount && metrics == GeometrySceneService.Shared.Metrics,
                "View changes rebuilt buffers or requested geometry");
            vm.ResetEventFilters();
            vm.SelectedTrajectoryEvent = evt;
            vm.SelectedTrack = trackRef;
            Pump(200);
            var appearanceFlyout = (Flyout)Find<ViewportHudDock>(main, "ViewportDock3D").FindControl<Button>("BtnThemeColors")!.Flyout!;
            var picker = ((ColorThemePickerControl)appearanceFlyout.Content!).FindControl<ComboBox>("GeometryStyleSelector")!;
            ComboBoxItem StyleItem(NativeGeometryStyle style) =>
                picker.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle s && s == style);
            Require(picker.Items.Count == NativeGeometryStyles.Supported.Length &&
                picker.Items.OfType<ComboBoxItem>().All(i => !string.Equals(i.Content?.ToString(), "Classic reference", StringComparison.OrdinalIgnoreCase)),
                "Native style selector must not include Classic reference");
            appearanceFlyout.ShowAt(Find<ViewportHudDock>(main, "ViewportDock3D").FindControl<Button>("BtnThemeColors")!);
            Pump(100);
            picker.SelectedItem = StyleItem(NativeGeometryStyle.Wireframe);
            Pump(120);
            var wire = Capture(surface, output, "main-recorded-wireframe");
            Require(view.IsNativeGpuVisible && wire.Info.Triangles == 0 &&
                ReferenceEquals(vm.RecordedEvents, snapshot) && vm.SelectedTrack == trackRef &&
                raw == JsonSerializer.Serialize(vm.RawTrajectories) && vm.EventViewportOverlay.CanRenderAnyEvents &&
                surface.TrajectoryUploadCount == uploads && surface.UploadCount == staticUploads &&
                metrics == GeometrySceneService.Shared.Metrics,
                "Style switch changed recorded events, selection, trust or triggered uploads/exports");
            picker.SelectedItem = StyleItem(NativeGeometryStyle.Lit);
            Pump(120);
            appearanceFlyout.Hide();
            Require(Capture(surface, output, "main-recorded-restored").Info.HighlightSegments > 0 &&
                surface.TrajectoryUploadCount == uploads && surface.UploadCount == staticUploads &&
                metrics == GeometrySceneService.Shared.Metrics && vm.SelectedTrack == trackRef,
                "Style switch lost the selected track or reuploaded its buffer");
            CaptureUi(main, output, "main-gpu-inspector-ui");

            tabs.SelectedIndex = 0;
            Until(() => !view.IsNativeGpuVisible, "recorded viewport hidden on return to MCA");
            int hiddenFrames = surface.FrameCount;
            Pump(350);
            Require(surface.FrameCount == hiddenFrames && ReferenceEquals(vm.RecordedEvents, snapshot),
                "Hidden 3D workspace rendered or lost its recorded events");
            tabs.SelectedIndex = 1;
            Until(() => view.IsNativeGpuVisible, "return from MCA with recorded events");
            Require(vm.SelectedTrack == trackRef, "MCA tab switch dropped trace selection");

            var mismatch = Reidentify(batch, "different-world", batch.Identity.WorldIdentity with { PhysicalDigest = new string('F', 64) });
            vm.ApplyRecordedTrace(mismatch, append: true);
            vm.AppendTrajectories(completed.Spectrum.Trajectories);
            vm.ShowAllTrajectories = true;
            var mixed = Capture(surface, output, "main-mixed-batches");
            Require(mixed.Info.SubmittedSegments == matched.Info.SubmittedSegments && badge.Text!.Contains("1 matched, 2 excluded") &&
                vm.RecordedEvents.Batches.All(item => item.Events[0].NativeEventId == 0), "Mixed batches leaked paths or lost native IDs");
            foreach (var excluded in vm.RecordedEvents.Batches.Skip(1))
            {
                vm.SelectedTrajectoryEvent = vm.RawTrajectories.Single(e => e.EventId == excluded.Events[0].DisplayEventId);
                vm.SelectedTrack = vm.SelectedTrajectoryEvent.Tracks.First();
                var wrong = Capture(surface, output, excluded == vm.RecordedEvents.Batches[1] ? "main-mismatch" : "main-legacy");
                Require(wrong.Info.SubmittedSegments == 0 && wrong.Info.HitMarkers == 0 && wrong.Info.SourceMarkers == 0 &&
                    wrong.Info.HighlightSegments == 0 && vm.SelectedTrack.Steps.Count > 0 && badge.Text!.Contains("Selected batch excluded"),
                    "Excluded batch rendered or became uninspectable");
            }

            vm.ApplyRecordedTrace(batch, append: false);
            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 850, activated: true);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Until(() => draft.IsNativeGpuVisible, "geometry-only Setup GPU");
                // Plant events in the draft VM as a negative control for host isolation.
                setup.WorkingViewModel.ApplyRecordedTrace(batch, append: false);
                var geometry = Capture(draft.GpuSurface!, output, "setup-geometry-only");
                Require(draft.TrajectoryBuildCount == 0 && geometry.Info.SubmittedSegments == 0 &&
                    geometry.Info.HitMarkers == 0 && geometry.Info.SourceMarkers == 0, "Production paths leaked into Setup");
                var mainDistance = view.CameraDistance;
                var setupDistance = draft.CameraDistance;
                ObserveInput(draft.GpuSurface!, "Setup drag", () => Drag(setup, draft, new(165, 235), new(213, 261), left: true));
                ObserveInput(draft.GpuSurface!, "Setup wheel", () => Wheel(setup, draft, 1));
                var movedDraft = Capture(draft.GpuSurface!, output, "setup-geometry-after-input");
                Require(!geometry.Pixels.SequenceEqual(movedDraft.Pixels) && draft.CameraDistance < setupDistance &&
                    view.CameraDistance == mainDistance && movedDraft.Info.SubmittedSegments == 0,
                    "Setup input did not update independent geometry-only framing");
                setup.WorkingViewModel.DetectorYMm += 2;
                Require(!draft.IsNativeGpuVisible, "Pending draft displayed stale geometry");
                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(!setup.IsCommitted && vm.DetectorYMm == 50 && vm.RecordedEvents.AllEvents.Length == batch.Events.Length,
                    "Draft cancellation changed committed data");
            }
            finally { if (setup.IsVisible) setup.Close(); }

            CheckSyntheticPaths(main, view, vm, batch.Identity.WorldIdentity, output);
            vm.ClearTrajectories();
            var clear = Capture(surface, output, "main-clear");
            Require(!vm.HasTrajectories && clear.Info.SubmittedSegments == 0 && clear.Info.HitMarkers == 0 && clear.Info.SourceMarkers == 0,
                "Clear left geometry-bound paths allocated for drawing");
            tabs.SelectedIndex = 2;
            Until(() => Find<TextBlock>(main, "Scene2DText").Text?.StartsWith("Native geometry ready") == true, "2D remaining available");
            Console.WriteLine("PASS recorded values, filters, GPU legend, style switching, hidden viewport during MCA, mixed/legacy batches, Setup Cancel, Clear and 2D.");
        }
        finally { main.Close(); Pump(200); }
    }

    private static (McaSpectrum Spectrum, ImmutableEventBatch? TraceBatch) RecordTrace(MainViewModel vm)
    {
        using var service = new Geant4SimulationService();
        string worker = service.DiscoverEngine().WorkerExePath;
        Console.WriteLine($"Worker: {worker} SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(worker)))}");
        var config = vm.CreateSimulationConfig(731, 32, recordTrajectories: true, maxTrajectories: 32, threads: 1);
        config.RestorePrngAfterRun = true;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var run = service.RunSimulationWithEventsAsync(config, deadline.Token);
        while (!run.IsCompleted) Pump(25);
        return run.GetAwaiter().GetResult();
    }

    private static void ClickLegend(Window root, EventDisplay3DControl view, int row)
    {
        var pointer = new Avalonia.Input.Pointer(39, Avalonia.Input.PointerType.Mouse, true);
        var point = new Point(view.Bounds.Width - 225, 14 + 36 + row * 22 + 11);
        Press(root, view, pointer, point, left: true);
        Release(root, view, pointer, point, left: true);
    }

    private static void ObserveInput(NativeGeometryGlSurface surface, string label, Action input)
    {
        int priorFrame = surface.FrameCount;
        var watch = Stopwatch.StartNew();
        input();
        Until(() => surface.FrameCount > priorFrame, $"render after routed {label}");
        Console.WriteLine($"Routed {label} to observed next GL callback: {watch.Elapsed.TotalMilliseconds:F2} ms (20 ms observation polling).");
    }

    private static void CaptureUi(Window window, string output, string name)
    {
        var content = (Control)window.Content!;
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new(96, 96));
        bitmap.Render(content);
        bitmap.Save(Path.Combine(output, name + ".png"));
    }

    private static ImmutableEventBatch Reidentify(ImmutableEventBatch batch, string id, ConstructedWorldIdentity world) =>
        new(batch.Identity with { BatchId = id, WorldIdentity = world }, batch.Events.Select(evt => evt with { BatchId = id }).ToImmutableArray());

    private static void CheckSyntheticPaths(Window window, EventDisplay3DControl view, MainViewModel vm,
        ConstructedWorldIdentity world, string output)
    {
        vm.EventDetailsOpen = false;
        view.ResetView();
        view.SetFrontView();
        view.GpuStyle = NativeGeometryStyle.Scientific;
        view.ShowGridFloor = view.ShowHousing = view.ShowSource = false;
        vm.ColorSettings.GammaTrackColor = Colors.Lime;
        vm.ColorSettings.ElectronTrackColor = Colors.Red;
        vm.ColorSettings.PositronTrackColor = Colors.Cyan;
        vm.ColorSettings.AlphaTrackColor = Colors.Orange;
        vm.ColorSettings.HitMarkerColor = Colors.Yellow;
        vm.ColorSettings.SourcePointColor = Colors.Magenta;
        var tracks = new List<TrackTrajectory>();
        string[] species = ["gamma", "e-", "e+", "alpha"];
        for (int i = 0; i < species.Length; i++)
        {
            double z = -22 + i * 16;
            tracks.Add(new() { TrackId = i + 1, ParentId = i == 0 ? 0 : 1, Particle = species[i], InitialEnergyKeV = 200,
                Steps = [Step(-60, 50, z), Step(-10, 50, z, 0.1), Step(-10, 50, z, 20), Step(60, 50, z)] });
        }
        tracks.Add(new() { TrackId = 5, ParentId = 1, Particle = "e+", Steps = [Step(24, 50, 41), Step(24, 50, 41)] });
        tracks.Add(new() { TrackId = 6, ParentId = 1, Particle = "gamma", Steps = [Step(-20, 500, 80), Step(20, 0, 55), Step(10000, 0, 55)] });
        var testEvent = new EventTrajectory { EventId = 0, Tracks = tracks, TotalEdepKeV = 12 };
        var nonInteracting = new EventTrajectory { EventId = 1, Tracks = [new() { TrackId = 1, Particle = "gamma",
            Steps = [Step(-80, 50, 58), Step(-45, 50, 58)] }] };
        var controlled = Batch([testEvent, nonInteracting], world, "synthetic-depth");
        vm.ApplyRecordedTrace(controlled, append: false);
        vm.SelectedTrajectoryEvent = vm.RawTrajectories[0];
        vm.SelectedTrack = vm.RawTrajectories[0].Tracks[0];
        var surface = view.GpuSurface!;
        var depth = Capture(surface, output, "main-synthetic-particles-and-markers");
        Require(depth.Info.HighlightSegments == 2 && depth.Info.HitMarkers == 4 && depth.Info.SourceMarkers == 1,
            "Synthetic selected span, hit coalescing or source policy differed");
        view.ShowCrystal = false;
        var isolated = Capture(surface, output, "main-synthetic-particle-palette");
        foreach (var color in new[] { Colors.Lime, Colors.Red, Colors.Cyan, Colors.Orange, Colors.Yellow, Colors.Magenta })
            Require(Count(isolated, color.R, color.G, color.B) > 0, $"Missing visible ink {color}");
        Require(Count(depth, 255, 255, 0) < Count(isolated, 255, 255, 0), "Front crystal surface failed to tint internal hits");
        view.ShowCrystal = true;
        view.ToggleProjection();
        var ortho = Capture(surface, output, "main-synthetic-orthographic");
        Require(ortho.Info.HighlightSegments == 2 && ortho.Info.HitMarkers == 4, "Projection changed event metadata or marker policies");
        view.ToggleProjection();
        vm.ResetEventFilters();
        vm.ShowAllTrajectories = true;
        var all = Capture(surface, output, "main-synthetic-all");
        vm.FilterInteractingOnly = true;
        var interacting = Capture(surface, output, "main-synthetic-interacting");
        Require(!all.Pixels.SequenceEqual(interacting.Pixels) && vm.RawTrajectories.Count == 2 && vm.MatchingEventCount == 1,
            "Interacting-only filter did not use event detector energy");
        vm.ResetEventFilters();
        vm.ApplyRecordedTrace(Reidentify(controlled, "synthetic-append", world), append: true);
        vm.SelectedTrajectoryEvent = vm.RawTrajectories[2];
        vm.SelectedTrack = vm.SelectedTrajectoryEvent.Tracks[0];
        var appended = Capture(surface, output, "main-synthetic-repeated-track");
        Require(appended.Info.HighlightSegments == 2 && depth.Pixels.SequenceEqual(appended.Pixels) &&
            vm.RecordedEvents.Batches[1].Events[0] is { NativeEventId: 0, DisplayEventId: 2 }, "Repeated track number selected another event span");
        CheckSelectedDepth(window, view, vm, world, output);
        Console.WriteLine("PASS four particle colors, decimation, collapsed step and camera-crossing segment, repeated IDs, perspective and orthographic.");
    }

    private static void CheckSelectedDepth(Window window, EventDisplay3DControl view, MainViewModel vm,
        ConstructedWorldIdentity world, string output)
    {
        view.IsOrthographic = true;
        view.ShowCrystal = false;
        view.ShowSource = true;
        view.SetFrontView();
        const double matrixZ = 50.75;
        Wheel(window, view, 30);
        double dy = (matrixZ - 24.7) * view.Bounds.Height / (SpanAtUnitDistance * view.CameraDistance);
        Drag(window, view, new(300, 250), new(300, 250 + dy), left: false);
        vm.ShowHits = vm.ShowSourcePoints = false;
        var path = new TrackTrajectory { TrackId = 1, Particle = "e+", ParentId = 2,
            Steps = [Step(-15, 0, matrixZ), Step(15, 0, matrixZ)] };
        vm.ApplyRecordedTrace(Batch([new() { EventId = 0, Tracks = [path] }], world, "depth-vial"), append: false);
        vm.SelectNextTrajectory();
        vm.SelectedTrack = vm.SelectedTrajectoryEvent!.Tracks[0];
        var surface = view.GpuSurface!;
        var blocked = Capture(surface, output, "main-selected-behind-opaque-matrix");
        view.ShowSource = false;
        var exposed = Capture(surface, output, "main-selected-with-matrix-hidden");
        int x = blocked.Info.Width / 2, y = blocked.Info.Height / 2;
        Require(blocked.Info.HighlightSegments == 1 && Pixel(blocked, x, y) != Pixel(exposed, x, y) &&
            Enumerable.Range(y - 3, 7).Any(row => IsColor(exposed, x, row, 0, 255, 255)) &&
            !Enumerable.Range(y - 3, 7).Any(row => IsColor(blocked, x, row, 0, 255, 255)),
            "Selected ribbon ignored opaque matrix depth");

        vm.SelectedTrack = null;
        vm.ColorSettings.PositronTrackThickness = 5;
        var handle = window.TryGetPlatformHandle()!.Handle;
        int original = (int)Math.Round(window.RenderScaling * 96);
        int builds = view.TrajectoryBuildCount, uploads = surface.TrajectoryUploadCount;
        foreach (int dpi in new[] { 96, 192, original })
        {
            var rect = new NativeRect { Left = 32, Top = 32, Right = 32 + 1100 * dpi / 96, Bottom = 32 + 720 * dpi / 96 };
            SendMessage(handle, 0x02E0, (nuint)(dpi | (dpi << 16)), ref rect);
            Until(() => Math.Abs(window.RenderScaling - dpi / 96d) < 1e-6, $"track DPI {dpi}");
            var frame = Capture(surface, output, $"main-track-width-dpi-{dpi}");
            int column = frame.Info.Width / 2;
            int rows = Enumerable.Range(0, frame.Info.Height).Count(row =>
            {
                var color = Pixel(frame, column, row);
                return color.G > 128 && color.B > 128 && color.R < 32;
            });
            double expected = 5 * frame.Info.Scale;
            Require(Math.Abs(rows - expected) <= 1, $"Track width at {dpi} DPI was {rows} pixels, expected {expected:F1}");
            Console.WriteLine($"Track at {dpi} DPI: {rows} physical pixels for 5 logical units; expected {expected:F1}.");
        }
        Require(builds == view.TrajectoryBuildCount && uploads == surface.TrajectoryUploadCount,
            "DPI or track width rebuilt geometry-bound event buffers");
    }

    private static TrajectoryStep Step(double x, double y, double z, double deposit = 0) =>
        new() { X = x, Y = y, Z = z, EdepKeV = deposit, Process = "synthetic", Volume = "synthetic" };

    private static ImmutableEventBatch Batch(List<EventTrajectory> events, ConstructedWorldIdentity world, string id) =>
        EventSnapshotBuilder.CreateBatch(events, EventBatchIdentity.CreateUnknown(1, events.Count, id) with { WorldIdentity = world });

    private static void RunTraceBenchmark(string output, bool nativeScreen)
    {
        var vm = new MainViewModel();
        SetFixture(vm);
        var view = new EventDisplay3DControl { DataContext = vm };
        var window = new Window { Title = "GammaSandbox recorded path benchmark", SystemDecorations = SystemDecorations.None,
            Content = new Grid { Children = { view } } };
        var text = new TextBlock();
        using var subscription = ViewportSceneSubscription.Connect(window, view, new Border { Child = text }, text,
            vm, SceneScopeId.ForMain("trace-benchmark"), threeDimensional: true)!;
        const uint continuous = 0x80000000, displayRequired = 0x00000002;
        Require(SetThreadExecutionState(continuous | displayRequired) != 0, "Could not request an awake display");
        try
        {
            if (nativeScreen) window.WindowState = WindowState.FullScreen;
            Show(window, 1280, 720, activated: true);
            Until(() => view.IsNativeGpuVisible, "benchmark geometry");
            var geometry = subscription.Current!.NativeScene!;
            int[] workloads = int.TryParse(Environment.GetEnvironmentVariable("GS_STAGE06_STEPS"), out int steps)
                ? [steps] : [1000, 10000, 50000];
            var surface = view.GpuSurface!;
            foreach (int workload in workloads)
            {
                var folder = Path.Combine(output, workload.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                vm.ApplyRecordedTrace(CreateBenchmarkBatch(workload, geometry.Identity), append: false);
                view.ResetView();
                var first = Capture(surface, folder, "bench-fixture");
                var expected = nativeScreen ? window.Screens.ScreenFromWindow(window)!.Bounds.Size : new PixelSize(1920, 1080);
                Require(first.Info.Width == expected.Width && first.Info.Height == expected.Height &&
                    vm.RecordedEvents.TotalStepCount == workload && first.Info.SubmittedSegments > 0,
                    $"Invalid {workload} step workload or framebuffer {first.Info.Width}×{first.Info.Height} expected {expected}");
                Console.WriteLine($"Synthetic fixed {workload} recorded points, {vm.RecordedEvents.TotalTrackCount} tracks, " +
                    $"{first.Info.SubmittedSegments * 28} static event bytes, {first.Info.HitMarkers} hits, {first.Info.SourceMarkers} source markers.");
                int builds = view.TrajectoryBuildCount, uploads = surface.TrajectoryUploadCount;
                BenchmarkTracks(window, view, surface, folder);
                Require(builds == view.TrajectoryBuildCount && uploads == surface.TrajectoryUploadCount,
                    "Stable orbit rebuilt or uploaded static track paths");
            }
        }
        finally { window.Close(); SetThreadExecutionState(continuous); Pump(200); }
    }

    private static ImmutableEventBatch CreateBenchmarkBatch(int steps, ConstructedWorldIdentity world)
    {
        Require(steps > 0 && steps % 100 == 0, "Benchmark needs whole 100-step tracks");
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
        return Batch(events, world, $"synthetic-{steps}");
    }

    private static void BenchmarkTracks(Window window, EventDisplay3DControl view, NativeGeometryGlSurface surface, string output)
    {
        var metrics = GeometrySceneService.Shared.Metrics;
        int uploads = surface.UploadCount;
        var watch = new Stopwatch();
        var callbacks = new List<double>();
        var renders = new List<double>();
        var cpu = new List<double>();
        void OnDraw(NativeGeometryGlFrameInfo info)
        {
            renders.Add(watch.Elapsed.TotalMilliseconds);
            if (watch.Elapsed.TotalMilliseconds is >= 5000 and <= 35000) cpu.Add(info.CpuRenderMs);
        }
        surface.FrameRendered += OnDraw;
        try
        {
            for (int repeat = 1; repeat <= 3; repeat++)
            {
                callbacks.Clear(); renders.Clear(); cpu.Clear();
                var loop = new DispatcherFrame();
                using var timeout = DispatcherTimer.RunOnce(() => loop.Continue = false, TimeSpan.FromSeconds(37));
                var center = new Point(600, 330);
                var pointer = new Avalonia.Input.Pointer(42, Avalonia.Input.PointerType.Mouse, true);
                Press(window, view, pointer, center, left: true);
                watch.Restart();
                void Animate(TimeSpan _)
                {
                    if (!loop.Continue) return;
                    double elapsed = watch.Elapsed.TotalMilliseconds;
                    callbacks.Add(elapsed);
                    Move(window, view, pointer, center + new Vector(82 * Math.Sin(elapsed / 680), 24 * Math.Sin(elapsed / 1300)), left: true);
                    if (elapsed < 35000) window.RequestAnimationFrame(Animate);
                    else loop.Continue = false;
                }
                window.RequestAnimationFrame(Animate);
                Dispatcher.UIThread.PushFrame(loop);
                Release(window, view, pointer, center, left: true);
                SaveTimings(callbacks, "animation", repeat, output);
                SaveTimings(renders, "gl-render", repeat, output);
                File.WriteAllLines(Path.Combine(output, $"gl-cpu-r{repeat}.csv"), new[] { "submit_ms" }
                    .Concat(cpu.Select(ms => ms.ToString("F5", CultureInfo.InvariantCulture))));
                cpu.Sort();
                double At(double p) => cpu[(int)Math.Round((cpu.Count - 1) * p)];
                Console.WriteLine($"GL CPU r{repeat} n={cpu.Count} p50/p95/p99={At(.5):F3}/{At(.95):F3}/{At(.99):F3} ms");
            }
        }
        finally { surface.FrameRendered -= OnDraw; }
        Pump(250);
        int frames = surface.FrameCount;
        Pump(3000);
        Require(surface.FrameCount == frames && surface.UploadCount == uploads && GeometrySceneService.Shared.Metrics == metrics,
            "Stable orbit caused idle frames, static uploads or native requests");
        Console.WriteLine("PASS zero orbit scene requests, static or track uploads and zero idle renders over 3 seconds.");
    }
}
