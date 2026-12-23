using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static partial class GpuViewportRegression
{
    internal static void QualifyOrbit(string output, string size, int steps, int warm, int sample, int repeats)
    {
        Require(size is "1080p" or "native", "Expected 1080p or native");
        Require(steps >= 0 && warm >= 0 && sample > 0 && repeats > 0, "Invalid benchmark workload or duration");
        Directory.CreateDirectory(output);
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();
        var vm = new MainViewModel();
        SetFixture(vm);
        if (steps == 0)
        {
            vm.SurroundingsMode = "counting_room";
            vm.EnvironmentRoomDistanceM = 30;
            vm.EnvironmentCeilingHeightM = 12;
            vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
            {
                Id = "qualification-tube", Name = "Steel tube", Shape = "tube", MaterialId = "G4_STAINLESS-STEEL",
                InnerRadiusMm = 17, OuterRadiusMm = 22, HeightMm = 65, XMm = -180, ZMm = 70, RotYDeg = 20
            });
        }
        var view = new OrbitView { DataContext = vm };
        var window = new Window
        {
            Title = "GammaSandbox Stage 10 orbit",
            SystemDecorations = SystemDecorations.None,
            Content = view
        };
        bool classic = !GpuViewportPreference.Requested;
        bool software = GpuViewportPreference.ForceNativeSoftware3D;
        var label = new TextBlock();
        using var subscription = classic ? null :
            ViewportSceneSubscription.Connect(window, view, new Border { Child = label }, label,
                vm, SceneScopeId.ForMain("qualification-orbit"), threeDimensional: true);
        const uint continuous = 0x80000000, displayRequired = 2;
        Require(SetThreadExecutionState(continuous | displayRequired) != 0, "Could not request an awake display");
        using var process = Process.GetCurrentProcess();
        var startup = Stopwatch.StartNew();
        try
        {
            if (size == "native") window.WindowState = WindowState.FullScreen;
            Show(window, 1280, 720, activated: true);
            if (size == "1080p" && window.RenderScaling != 1.5)
            {
                window.Width = 1920 / window.RenderScaling;
                window.Height = 1080 / window.RenderScaling;
                window.UpdateLayout();
            }
            Until(() => classic ? view.UiRenderCount > 0 : software
                ? view.SoftwareRenderer?.FrameCount > 0 : view.IsNativeGpuVisible, "requested renderer first frame");
            double startupMs = startup.Elapsed.TotalMilliseconds;
            GpuViewportPreference.MarkStartupSucceeded();
            var geometry = subscription?.Current?.NativeScene;
            Require(classic || geometry?.Identity.CanProduceMatch == true, "Native benchmark has no complete resolved scene");
            Require(classic || steps != 0 ||
                geometry!.Placements.Any(placement => placement.PartId == "object/qualification-tube"),
                "Complex benchmark room is missing its tube");
            double publicationMs = 0;
            if (steps > 0)
            {
                var batch = CreateBenchmarkBatch(steps, geometry?.Identity ?? ConstructedWorldIdentity.Unknown());
                var publication = Stopwatch.StartNew();
                vm.ApplyRecordedTrace(batch, append: false);
                publicationMs = publication.Elapsed.TotalMilliseconds;
                Require(vm.RecordedEvents.TotalStepCount == steps, "Benchmark step count changed");
            }
            view.ResetView();
            var surface = view.GpuSurface;
            var requestedPixels = size == "native" ? window.Screens.ScreenFromWindow(window)!.Bounds.Size :
                new PixelSize(1920, 1080);
            var sizeInPixels = PixelSize.FromSize(view.Bounds.Size, window.RenderScaling);
            Require(sizeInPixels == requestedPixels, $"Requested {requestedPixels}, viewport was {sizeInPixels}");
            int segments = 0, hits = 0, starts = 0, triangles = 0;
            if (surface is not null)
            {
                var (info, _) = Capture(surface, output, "orbit");
                Require(info.Width == requestedPixels.Width && info.Height == requestedPixels.Height, "Unexpected GL size");
                (segments, hits, starts, triangles) = (info.SubmittedSegments, info.HitMarkers, info.SourceMarkers, info.Triangles);
            }
            else if (software)
            {
                Until(() => view.SoftwareRenderer?.LastFrameInfo.SubmittedSegments > 0 || steps == 0, "software track frame");
                var info = view.SoftwareRenderer!.LastFrameInfo;
                Require(info.Width == requestedPixels.Width && info.Height == requestedPixels.Height, "Unexpected software size");
                (segments, hits, starts, triangles) = (info.SubmittedSegments, info.HitMarkers, info.SourceMarkers, info.Triangles);
                double dpi = window.RenderScaling * 96;
                using var image = new RenderTargetBitmap(requestedPixels, new Vector(dpi, dpi));
                image.Render(view);
                image.Save(Path.Combine(output, "software-bitmap.png"));
            }
            Require(steps == 0 || classic || segments > 0, "Native dense workload produced no segments");
            Require(!classic || !vm.ClassicOverlay.CanRenderAnyEvents, "Classic admitted unverified tracks");

            var details = new
            {
                pid = process.Id, backend = view.Active3DBackendLabel,
                requestedAdapter = GpuViewportPreference.ActiveAdapterPreference,
                gl = GpuViewportPreference.LastGlInfo, dpi = window.RenderScaling * 96,
                width = sizeInPixels.Width, height = sizeInPixels.Height, startupMs, publicationMs,
                initialCpuRasterMs = view.SoftwareRenderer?.LastFrameInfo.CpuRenderMs,
                revision = subscription?.Current?.Revision.ToString(), geometry?.NativeInputDigest,
                meshKey = geometry?.MeshKey.ToString(), physicalDigest = geometry?.Identity.PhysicalDigest,
                placements = geometry?.Placements.Length, meshes = geometry?.Meshes.Length,
                vertices = geometry?.Meshes.Sum(mesh => mesh.Vertices.Count),
                meshBufferBytes = geometry?.MeshBuffer.Length,
                staticTrackUploadBytes = surface is null ? (int?)null : segments * 28,
                syntheticSeed = 606, steps, events = vm.RecordedEvents.AllEvents.Length, segments, hits, starts,
                triangles = classic ? (int?)null : triangles,
                warmSeconds = warm, sampleSeconds = sample, repeats,
                fixture = steps == 0 ? "NaI, vial, counting room, and offset hollow tube" : "NaI and vial",
                resetCamera = new { projection = "perspective", yawDeg = 45, pitchDeg = 28, distanceMm = view.CameraDistance },
                orbit = "routed drag dx=82*sin(ms/680), dy=24*sin(ms/1300)"
            };
            string metadata = JsonSerializer.Serialize(details, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(output, "workload.json"), metadata);
            Console.WriteLine(metadata);

            var initialMetrics = GeometrySceneService.Shared.Metrics;
            int initialUploads = surface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0;
            int initialTrackUploads = surface?.TrajectoryUploadCount ?? 0;
            int initialBuilds = view.TrajectoryBuildCount;
            for (int repeat = 1; repeat <= repeats; repeat++)
                OrbitTrial(window, view, surface, process, output, warm * 1000, sample * 1000, repeat);
            int FrameCount() => surface?.FrameCount ?? view.SoftwareRenderer?.FrameCount ?? view.UiRenderCount;
            int idleFrames = -1;
            // A CPU raster draw queued just before release can finish after the last animation callback.
            for (int drain = 0; drain < 10; drain++)
            {
                idleFrames = FrameCount();
                Pump(500);
                if (FrameCount() == idleFrames) break;
            }
            Require(idleFrames == FrameCount(), "Viewport did not become idle within five seconds after release");
            Pump(3000);
            Require(idleFrames == FrameCount(), $"Unexpected idle frames: {FrameCount() - idleFrames}");
            Require(initialMetrics == GeometrySceneService.Shared.Metrics &&
                initialUploads == (surface?.UploadCount ?? view.SoftwareRenderer?.UploadCount ?? 0) &&
                initialTrackUploads == (surface?.TrajectoryUploadCount ?? 0) &&
                initialBuilds == view.TrajectoryBuildCount, "Orbit requested geometry or rebuilt static data");
            Console.WriteLine("PASS idle frames=0, orbit scene requests=0, static uploads=0, track rebuilds/uploads=0.");
        }
        finally
        {
            window.Close();
            SetThreadExecutionState(continuous);
            Pump(200);
        }
    }

    private static void OrbitTrial(Window window, OrbitView view, NativeGeometryGlSurface? surface,
        Process process, string output, int warmMs, int sampleMs, int repeat)
    {
        var watch = new Stopwatch();
        var callbacks = new List<double>();
        var glFrames = new ConcurrentQueue<(double Time, double Submit)>();
        var uiDraws = new List<(double Time, double Record)>();
        var softwareDraws = new List<(double ObservedAt, double RasterMs)>();
        int observedSoftwareFrame = view.SoftwareRenderer?.FrameCount ?? 0;
        var resourceSamples = new List<string>();
        void GlDrawn(NativeGeometryGlFrameInfo info) => glFrames.Enqueue((watch.Elapsed.TotalMilliseconds, info.CpuRenderMs));
        void UiDrawn(double recordMs) => uiDraws.Add((watch.Elapsed.TotalMilliseconds, recordMs));
        var center = new Point(600, 330);
        using var pointer = new Avalonia.Input.Pointer(62, PointerType.Mouse, true);
        var loop = new DispatcherFrame();
        double resourceDeadline = warmMs;
        view.ResetView();
        Pump(100);
        Press(window, view, pointer, center, left: true);
        view.DrawRecorded += UiDrawn;
        if (surface is not null) surface.FrameRendered += GlDrawn;
        try
        {
            using var timeout = DispatcherTimer.RunOnce(() => loop.Continue = false,
                TimeSpan.FromMilliseconds(warmMs + sampleMs + 5000));
            watch.Start();
            void Animate(TimeSpan _)
            {
                if (!loop.Continue) return;
                double elapsed = watch.Elapsed.TotalMilliseconds;
                callbacks.Add(elapsed);
                if (view.SoftwareRenderer is { } renderer && renderer.FrameCount > observedSoftwareFrame)
                {
                    observedSoftwareFrame = renderer.FrameCount;
                    softwareDraws.Add((elapsed, renderer.LastFrameInfo.CpuRenderMs));
                }
                if (elapsed >= resourceDeadline)
                {
                    process.Refresh();
                    resourceSamples.Add(FormattableString.Invariant(
                        $"{elapsed:F3},{process.TotalProcessorTime.TotalMilliseconds:F3},{process.WorkingSet64},{process.PrivateMemorySize64},{GC.GetTotalAllocatedBytes()}"));
                    resourceDeadline = elapsed + 1000;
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
            view.DrawRecorded -= UiDrawn;
            if (surface is not null) surface.FrameRendered -= GlDrawn;
            Release(window, view, pointer, center, left: true);
        }
        Require(callbacks.Count > 1 && callbacks[^1] >= warmMs + sampleMs, "Orbit trial timed out");
        bool Measured(double time) => time >= warmMs && time <= warmMs + sampleMs;
        Save("animation", "elapsed_ms", callbacks.Where(Measured).Select(Number));
        Save("ui-record", "elapsed_ms,record_ms", uiDraws.Where(frame => Measured(frame.Time))
            .Select(frame => $"{Number(frame.Time)},{Number(frame.Record)}"));
        if (surface is not null)
            Save("gl-render", "elapsed_ms,cpu_submit_ms", glFrames.Where(frame => Measured(frame.Time))
                .Select(frame => $"{Number(frame.Time)},{Number(frame.Submit)}"));
        if (softwareDraws.Count > 0)
            Save("software-raster", "observed_at_ms,cpu_raster_ms", softwareDraws.Where(frame => Measured(frame.ObservedAt))
                .Select(frame => $"{Number(frame.ObservedAt)},{Number(frame.RasterMs)}"));
        Save("process", "elapsed_ms,cpu_ms,working_set_bytes,private_bytes,total_allocated_bytes", resourceSamples);

        void Save(string name, string header, IEnumerable<string> rows) =>
            File.WriteAllLines(Path.Combine(output, $"{name}-r{repeat}.csv"), rows.Prepend(header));
        static string Number(double value) => value.ToString("F5", CultureInfo.InvariantCulture);
    }

    private sealed class OrbitView : EventDisplay3DControl
    {
        internal int UiRenderCount { get; private set; }
        internal event Action<double>? DrawRecorded;

        public override void Render(DrawingContext context)
        {
            long start = Stopwatch.GetTimestamp();
            base.Render(context);
            UiRenderCount++;
            DrawRecorded?.Invoke(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }
}
