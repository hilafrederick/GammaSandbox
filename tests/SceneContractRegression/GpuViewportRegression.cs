using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox.Scene;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using SkiaSharp;
using Vector = Avalonia.Vector;

namespace SceneContractRegression;

internal static partial class GpuViewportRegression
{
    private static readonly double SpanAtUnitDistance = 2 * Math.Tan(22 * Math.PI / 180);

    internal static void Run(string mode, string output)
    {
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        CheckCamera();
        Console.WriteLine($"Exporter: {new GeometryExporterProcess().Locate()?.Executable}");
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();
        if (mode == "--gpu-traces")
        {
            RunTraceReview(output);
            return;
        }
        if (mode is "--gpu-traces-bench" or "--gpu-traces-bench-native")
        {
            RunTraceBenchmark(output, mode == "--gpu-traces-bench-native");
            return;
        }
        if (mode == "--gpu-catalogue")
        {
            RunCatalogue(output);
            return;
        }
        if (mode is "--gpu-bench" or "--gpu-bench-native" or "--gpu-stress")
        {
            RunStandalone(output, mode);
            return;
        }
        RunHosts(mode == "--gpu-fallback", output);
        if (mode == "--gpu-verify") RunStandalone(output, mode);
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
        vm.VialFillVolumeMl = .22;
        vm.DetectorYMm = 50;
    }

    private static void RunHosts(bool fallback, string output)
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
            if (fallback)
            {
                bool shaderFail = string.Equals(Environment.GetEnvironmentVariable("GS_3D_TEST_FAIL_SHADER"), "1", StringComparison.Ordinal);
                Until(() => view.GpuFallbackReason is not null, "no-frame watchdog");
                Require(!view.IsNativeGpuVisible && view.GpuSurface is { FrameCount: 0 } &&
                    (shaderFail || view.GpuSurface.InitCount == 0) &&
                    view.IsNativeSoftware3DVisible &&
                    badge.Text!.Contains("Native software 3D"),
                    $"Software fallback did not leave a usable Native software 3D viewport: sw={view.IsNativeSoftware3DVisible}, init={view.GpuSurface?.InitCount}, scene={view.ActiveNativeScene != null}, badge='{badge.Text}'");
                var before = view.CameraDistance;
                Wheel(main, view, 1);
                Require(view.CameraDistance < before, "Fallback pointer wheel became unusable");
                Pump(100);
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)view.Bounds.Width, (int)view.Bounds.Height), new Vector(96, 96));
                bitmap.Render(view);
                bitmap.Save(Path.Combine(output, "classic-fallback.png"));
                tabs.SelectedIndex = 2;
                Until(() => Find<TextBlock>(main, "Scene2DText").Text?.StartsWith("Native geometry ready") == true, "2D after failure");
                Console.WriteLine($"PASS software no-frame fallback ({badge.Text}), wheel and 2D recovery. {view.GpuFallbackReason}");
                return;
            }

            Until(() => view.IsNativeGpuVisible, "main GPU");
            Until(() => view.LastAxisGizmoBounds.Width > 0, "Avalonia compass over the GL surface");
            Require(badge.Text == "Native GPU preview · Geometry only", $"Main provenance: {badge.Text}");
            var surface = view.GpuSurface!;
            var beforeInput = Capture(surface, output, "main-perspective");
            int uploads = surface.UploadCount;
            var metrics = GeometrySceneService.Shared.Metrics;
            Drag(main, view, new Point(260, 270), new Point(312, 304), left: true);
            var afterOrbit = Capture(surface, output, "main-pointer-orbit");
            Require(!beforeInput.Pixels.SequenceEqual(afterOrbit.Pixels), "Left drag did not update the framebuffer");
            var distance = view.CameraDistance;
            Wheel(main, view, 2);
            Require(view.CameraDistance < distance, "Positive pointer wheel did not zoom in");
            Drag(main, view, new Point(300, 270), new Point(322, 289), left: false);
            var afterPan = Capture(surface, output, "main-pointer-pan-zoom");
            Require(!afterOrbit.Pixels.SequenceEqual(afterPan.Pixels), "Pan and zoom did not update the framebuffer");
            vm.ColorSettings.BackgroundColor = Color.FromRgb(39, 53, 68);
            var palette = Capture(surface, output, "main-palette");
            var background = vm.ColorSettings.RenderGeometryColor(vm.ColorSettings.BackgroundColor);
            Require(IsColor(palette, 0, 0, background.R, background.G, background.B), "Palette did not update the framebuffer");
            Require(surface.UploadCount == uploads && GeometrySceneService.Shared.Metrics == metrics, "Camera interaction requested geometry or uploaded new buffers");
            var size = view.Bounds.Size;
            main.Width -= 90;
            Until(() => view.Bounds.Width < size.Width, "main resize");
            var resized = Capture(surface, output, "main-resize");
            Require(resized.Info.Width < beforeInput.Info.Width, "Framebuffer did not resize");
            Pump(120);
            int frames = surface.FrameCount;
            Pump(500);
            Require(surface.FrameCount == frames, "An idle viewport rendered continuously");
            tabs.SelectedIndex = 0;
            Pump(200);
            frames = surface.FrameCount;
            Pump(350);
            Require(!view.IsNativeGpuVisible && surface.FrameCount == frames, "A hidden viewport rendered frames");
            tabs.SelectedIndex = 1;
            Until(() => view.IsNativeGpuVisible, "main tab return");
            Require(view.CameraDistance < distance, "Tab switch reset main camera");

            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 850);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Until(() => draft.IsNativeGpuVisible, "Setup GPU");
                Until(() => draft.LastAxisGizmoBounds.Width > 0, "Setup compass over the GL surface");
                Require(draft.IsPureGeometryPreview && draft.GpuSurface != view.GpuSurface && draft.CameraDistance != view.CameraDistance,
                    "Setup borrowed the main viewport or camera");
                Capture(draft.GpuSurface!, output, "setup-perspective");
                var mainColor = vm.ColorSettings.CrystalColor;
                draft.GpuStyle = NativeGeometryStyle.Wireframe;
                setup.WorkingViewModel.ColorSettings.CrystalColor = Colors.Magenta;
                var draftWire = Capture(draft.GpuSurface!, output, "setup-draft-wireframe");
                Require(draftWire.Info.Triangles == 0 && draftWire.Info.ContourEdges > 0 &&
                    view.GpuStyle == NativeGeometryStyle.Lit && vm.ColorSettings.CrystalColor == mainColor,
                    "Draft style or palette leaked into Main");
                setup.WorkingViewModel.DetectorYMm = 53;
                Require(!draft.IsNativeGpuVisible, "Superseded draft frame remained visible");
                Find<Button>(setup, "CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(vm.DetectorYMm == 50 && !setup.IsCommitted && vm.ColorSettings.CrystalColor == mainColor,
                    "Draft Cancel changed committed inputs or palette");
            }
            finally { if (setup.IsVisible) setup.Close(); }
            Console.WriteLine("PASS main and Setup frame readback, left/right drag, wheel, resize, idle, hidden tab and draft Cancel.");
        }
        finally { main.Close(); Pump(400); }
    }

    private static void RunStandalone(string output, string mode)
    {
        bool bench = mode is "--gpu-bench" or "--gpu-bench-native";
        bool nativeScreen = mode == "--gpu-bench-native";
        var vm = new MainViewModel();
        SetFixture(vm);
        var view = new EventDisplay3DControl { DataContext = vm };
        var container = new Grid { Children = { view } };
        var window = new Window { Title = "GammaSandbox Stage 04", SystemDecorations = SystemDecorations.None, Content = container };
        if (nativeScreen) window.WindowState = WindowState.FullScreen;
        var text = new TextBlock();
        using var subscription = ViewportSceneSubscription.Connect(window, view, new Border { Child = text }, text,
            vm, SceneScopeId.ForMain("stage04-regression"), threeDimensional: true)!;
        const uint continuous = 0x80000000, displayRequired = 0x00000002;
        if (bench) Require(SetThreadExecutionState(continuous | displayRequired) != 0, "Could not request an awake display");
        try
        {
            var startup = Stopwatch.StartNew();
            Show(window, bench ? 1280 : 780, bench ? 720 : 560, activated: bench);
            Until(() => view.IsNativeGpuVisible, "standalone GPU");
            Console.WriteLine($"Window show to observed first GPU frame: {startup.Elapsed.TotalMilliseconds:F1} ms.");
            var surface = view.GpuSurface!;
            var first = Capture(surface, output, bench ? "bench-fixture" : "offset-perspective");
            if (bench)
            {
                var expectedSize = nativeScreen ? window.Screens.ScreenFromWindow(window)!.Bounds.Size : new PixelSize(1920, 1080);
                Require(first.Info.Width == expectedSize.Width && first.Info.Height == expectedSize.Height,
                    $"Benchmark target {expectedSize}, actual {first.Info.Width}×{first.Info.Height}");
                Benchmark(window, view, surface, output);
                return;
            }
            if (mode == "--gpu-stress")
            {
                int init = surface.InitCount, deinit = surface.DeinitCount, initialUploads = surface.UploadCount;
                var metrics = GeometrySceneService.Shared.Metrics;
                for (int i = 0; i < 100; i++)
                {
                    container.Children.Remove(view);
                    Require(surface.DeinitCount == deinit + i + 1, $"Cycle {i + 1} did not release GPU resources");
                    container.Children.Add(view);
                    Until(() => view.IsNativeGpuVisible, $"cycle {i + 1} reattach");
                }
                var after = GeometrySceneService.Shared.Metrics;
                Require(surface.InitCount - init == 100 && surface.UploadCount - initialUploads == 100 &&
                    after.Exports == metrics.Exports && after.CacheHits - metrics.CacheHits == 100,
                    "Context reconstruction lost the managed warm cache or recreated extra GPU resources");
                var beforeCaptureLoss = Capture(surface, output, "after-100-reattachments");
                using var pointer = new Avalonia.Input.Pointer(37, PointerType.Mouse, true);
                var start = new Point(320, 200);
                Press(window, view, pointer, start, left: true);
                Require(pointer.Captured == view, "Orbit did not capture the pointer");
                pointer.Capture(null);
                Pump(30);
                Move(window, view, pointer, start + new Vector(75, 40), left: true);
                var afterCaptureLoss = Capture(surface, output, "after-capture-loss");
                Require(pointer.Captured is null && afterCaptureLoss.Pixels.SequenceEqual(beforeCaptureLoss.Pixels),
                    "Orbit continued after losing pointer capture");
                view.SimulateContextLoss();
                Require(!view.IsNativeGpuVisible && view.IsNativeSoftware3DVisible,
                    "Simulated GL context loss did not select native software");
                var recovered = Capture(surface, output, "after-context-loss-notification");
                Until(() => view.IsNativeGpuVisible && !view.IsNativeSoftware3DVisible, "GPU after simulated loss");
                Require(recovered.Pixels.SequenceEqual(beforeCaptureLoss.Pixels),
                    "GL did not restore the same frame after simulated loss");
                Console.WriteLine("PASS 100 detach/reattach cycles with one deinit, init, upload and cache hit each, zero extra native exports.");
                Console.WriteLine("PASS pointer capture loss stopped the orbit.");
                return;
            }
            // From the default positive-Y orbit a real crystal occludes two axes.
            // Rotate behind the origin to verify all three without defeating depth.
            Drag(window, view, new Point(240, 290), new Point(502, 290), left: true);
            view.ShowCrystal = view.ShowHousing = view.ShowSource = false;
            var axes = Capture(surface, output, "offset-perspective-xyz");
            Require(Count(axes, 248, 93, 94) > 5 && Count(axes, 73, 222, 128) > 5 && Count(axes, 95, 182, 255) > 5,
                "Positive XYZ axes are missing from the framebuffer");
            var scene = subscription.Current!.NativeScene!;
            CheckNativeLandmarks(scene);
            view.ShowCrystal = true;
            view.ShowGridFloor = false;
            view.GpuStyle = NativeGeometryStyle.Scientific;
            view.SetFrontView();
            view.ToggleProjection();
            var side = Capture(surface, output, "front-orthographic");
            double pxPerMm = side.Info.Height / (SpanAtUnitDistance * view.CameraDistance);
            var crystalColor = Pixel(side, side.Info.Width / 2, side.Info.Height / 2 + (int)(24.7 * pxPerMm));
            Require(crystalColor != (0, 0, 0), "No crystal at projected center");
            double contourAndRounding = vm.ColorSettings.CrystalOutlineThickness * side.Info.Scale + 1;
            CheckPixelHeight(side, crystalColor, 76.2 * pxPerMm, contourAndRounding, "NaI axial crystal");
            view.SetTopView();
            var top = Capture(surface, output, "top-orthographic");
            int centerX = top.Info.Width / 2;
            int centerY = (int)Math.Round(top.Info.Height / 2.0 - 50 * pxPerMm);
            Require(Pixel(top, centerX + (int)(25 * pxPerMm), centerY) == crystalColor &&
                Pixel(top, centerX + (int)(42 * pxPerMm), centerY) == (0, 0, 0), "Top view did not show the Y=+50, R=38.1 mm crystal in the expected quadrant");
            view.SetBottomView();
            var bottom = Capture(surface, output, "bottom-orthographic");
            Require(Pixel(bottom, centerX + (int)(25 * pxPerMm), top.Info.Height - centerY) == crystalColor,
                "Bottom preset did not reverse the landmark's screen Y");
            view.SetFrontView();
            view.ShowSource = true;
            vm.ColorSettings.SourceActiveColor = Color.FromRgb(248, 186, 59);
            Wheel(window, view, 30);
            Require(view.CameraDistance == 30, "Zoom did not preserve the 30 mm minimum");
            double dy = (50.75 - 24.7) * view.Bounds.Height / (SpanAtUnitDistance * view.CameraDistance);
            Drag(window, view, new Point(300, 250), new Point(300, 250 + dy), left: false);
            var vial = Capture(surface, output, "vial-fill-detail");
            int goldRows = Enumerable.Range(0, vial.Info.Height).Count(y => IsSample(vial, vial.Info.Width / 2, y));
            double expected = .70 * vial.Info.Height / (SpanAtUnitDistance * view.CameraDistance);
            Require(Math.Abs(goldRows - expected) <= 2, $"Vial pixels: {goldRows} versus {expected:F2} predicted from 0.70 mm");
            Require(IsSample(vial, vial.Info.Width / 2, vial.Info.Height / 2), "Pan did not center the vial landmark");
            Console.WriteLine($"Vial framebuffer at orthographic detail: {goldRows} rows, 0.70 mm predicts {expected:F2}; 1.00 mm predicts {expected / .70:F2}.");

            view.ResetView();
            view.ShowGridFloor = true;
            view.ShowHousing = true;
            CheckDpi(window, surface, output);
            int inits = surface.InitCount, deinits = surface.DeinitCount, uploads = surface.UploadCount;
            container.Children.Remove(view);
            Until(() => surface.DeinitCount > deinits, "OpenGL deinit on detach");
            container.Children.Add(view);
            Until(() => view.IsNativeGpuVisible, "OpenGL reattach");
            var reattached = Capture(surface, output, "reattached");
            Require(surface.InitCount == inits + 1 && surface.UploadCount == uploads + 1 && reattached.Info.DepthBits > 0,
                "Reattach did not rebuild independent resources");
            Console.WriteLine($"PASS detach/reattach Init {inits}->{surface.InitCount}, Deinit {deinits}->{surface.DeinitCount}, uploads {uploads}->{surface.UploadCount}.");
        }
        finally
        {
            window.Close();
            Pump(400);
            if (bench) SetThreadExecutionState(continuous);
        }
    }

    private static void CheckNativeLandmarks(NativeGeometryScene scene)
    {
        var crystal = scene.Placements.Single(p => p.PartId == "crystal");
        var matrix = scene.Placements.Single(p => p.PartId == "matrix");
        var mesh = scene.Meshes.Single(m => m.Id == matrix.MeshId);
        var vertices = scene.Read(mesh.Vertices);
        double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
        for (int offset = 0; offset < vertices.Length; offset += mesh.Vertices.Stride)
        {
            var point = matrix.WorldTransform.TransformPoint(new Vec3D(BinaryPrimitives.ReadSingleLittleEndian(vertices[offset..]),
                BinaryPrimitives.ReadSingleLittleEndian(vertices[(offset + 4)..]), BinaryPrimitives.ReadSingleLittleEndian(vertices[(offset + 8)..])));
            minimum = Math.Min(point.Z, minimum);
            maximum = Math.Max(point.Z, maximum);
        }
        Near(crystal.WorldBounds.CenterMm.Y, 50, "detector Y");
        Near(crystal.LocalBounds.SizeMm.X, 76.2, "detector diameter");
        Near(matrix.WorldBounds.CenterMm.Y, 50, "vial Y");
        Near(minimum, 50.4, "sample floor landmark");
        Near(maximum, 51.1, "sample top landmark");
        Require(minimum + .85 > maximum, "0.85 mm probe would be inside the uploaded matrix");
        Console.WriteLine($"Native mesh matrix world Z={minimum:F9}..{maximum:F9} mm, height={maximum - minimum:F9} mm. {scene.Identity}");
    }

    private static void CheckCamera()
    {
        foreach (bool ortho in new[] { false, true })
        {
            var c = ViewportCamera.Build(MathF.PI, 0, Vector3.Zero, 100, ortho, 800, 600, 1000);
            var gl = ViewportCamera.OpenGlClip(c.ViewProjection);
            var landmark = Vector4.Transform(new Vector4(11, 8, 23, 1), gl);
            Require(landmark.X > 0 && landmark.Y > 0, "Front view inverted asymmetric landmark");
            var original = Vector4.Transform(new Vector4(11, 8, 23, 1), c.ViewProjection);
            Near((landmark.Z + landmark.W) / 2 / landmark.W, original.Z / original.W, "GL clip-depth conversion");
            bool Inside(Vector3 point)
            {
                var v = Vector4.Transform(new Vector4(point, 1), gl);
                return v.W > 0 && Math.Abs(v.X) <= v.W && Math.Abs(v.Y) <= v.W && Math.Abs(v.Z) <= v.W;
            }
            Require(Inside(new(0, -98.9f, 0)) && !Inside(new(0, -99.1f, 0)) &&
                Inside(new(0, 899, 0)) && !Inside(new(0, 901, 0)) && !Inside(new(0, -102, 0)) &&
                !Inside(new(-200, 0, 0)) && !Inside(new(200, 0, 0)) && !Inside(new(0, 0, -200)) &&
                !Inside(new(0, 0, 200)), "GL projection did not enforce all six planes and the camera plane");
        }
        foreach (float pitch in new[] { MathF.PI / 2, -MathF.PI / 2 })
        {
            var axis = ViewportCamera.Basis(MathF.PI, pitch);
            Require(axis.Back.X == 0 && axis.Back.Y == 0 && Math.Abs(axis.Back.Z) == 1, "Camera preset missed exact pole");
        }
        Require(ViewportCamera.Zoom(300, 1, 12000) < 300 && ViewportCamera.Zoom(300, -1, 12000) > 300, "Zoom directions reversed");
        Console.WriteLine("PASS shared camera perspective/orthographic asymmetric landmark, six clip planes, camera plane, poles and zoom directions.");
    }

    private static void Benchmark(Window window, EventDisplay3DControl view, NativeGeometryGlSurface surface, string output)
    {
        var metrics = GeometrySceneService.Shared.Metrics;
        int uploads = surface.UploadCount;
        var watch = Stopwatch.StartNew();
        var callbacks = new List<double>();
        var renders = new List<double>();
        surface.FrameRendered += _ => renders.Add(watch.Elapsed.TotalMilliseconds);
        for (int repeat = 1; repeat <= 3; repeat++)
        {
            watch.Restart();
            callbacks.Clear();
            renders.Clear();
            var loop = new DispatcherFrame();
            using var timeout = DispatcherTimer.RunOnce(() => loop.Continue = false, TimeSpan.FromSeconds(36));
            var center = new Point(600, 330);
            var pointer = new Avalonia.Input.Pointer(31, PointerType.Mouse, true);
            Press(window, view, pointer, center, true);
            void OnAnimation(TimeSpan _)
            {
                if (!loop.Continue) return;
                double elapsed = watch.Elapsed.TotalMilliseconds;
                callbacks.Add(elapsed);
                Move(window, view, pointer, center + new Vector(82 * Math.Sin(elapsed / 680), 24 * Math.Sin(elapsed / 1300)), true);
                if (elapsed < 35000) window.RequestAnimationFrame(OnAnimation);
                else loop.Continue = false;
            }
            window.RequestAnimationFrame(OnAnimation);
            Dispatcher.UIThread.PushFrame(loop);
            Release(window, view, pointer, center, true);
            SaveTimings(callbacks, "animation", repeat, output);
            SaveTimings(renders, "gl-render", repeat, output);
        }
        Pump(250);
        int frames = surface.FrameCount;
        Pump(3000);
        Require(surface.FrameCount == frames && surface.UploadCount == uploads && GeometrySceneService.Shared.Metrics == metrics,
            "Benchmark generated idle draws, geometry requests, or static reuploads");
        Console.WriteLine("PASS benchmark steady orbit: zero scene requests, zero static uploads, zero draws over three idle seconds.");
    }

    private static void SaveTimings(List<double> timestamps, string name, int repeat, string output)
    {
        var samples = timestamps.Where(t => t is >= 5000 and <= 35000).ToArray();
        var intervals = samples.Skip(1).Select((time, i) => time - samples[i]).ToArray();
        Require(intervals.Length > 0, $"{name} benchmark produced no frame intervals");
        File.WriteAllLines(Path.Combine(output, $"{name}-r{repeat}.csv"),
            new[] { "interval_ms" }.Concat(intervals.Select(t => t.ToString("F5", CultureInfo.InvariantCulture))));
        Array.Sort(intervals);
        double Percentile(double p) => intervals[(int)Math.Round((intervals.Length - 1) * p)];
        Console.WriteLine($"{name} r{repeat} n={intervals.Length} p50/p95/p99={Percentile(.5):F2}/{Percentile(.95):F2}/{Percentile(.99):F2} ms, over 4.17 ms={intervals.Count(t => t > 1000d / 240)}");
    }

    private static void CheckDpi(Window window, NativeGeometryGlSurface surface, string output)
    {
        var handle = window.TryGetPlatformHandle()!.Handle;
        int original = (int)Math.Round(window.RenderScaling * 96);
        foreach (int dpi in new[] { 96, 192, original })
        {
            int priorFrames = surface.FrameCount;
            var rect = new NativeRect { Left = 32, Top = 32, Right = 32 + 660 * dpi / 96, Bottom = 32 + 430 * dpi / 96 };
            SendMessage(handle, 0x02E0, (nuint)(dpi | (dpi << 16)), ref rect); // WM_DPICHANGED
            Until(() => Math.Abs(window.RenderScaling - dpi / 96d) < 1e-6 && surface.FrameCount > priorFrames,
                $"window DPI change to {dpi}");
            var frame = Capture(surface, output, $"dpi-{dpi}");
            Require(frame.Info.Scale == dpi / 96d, $"GL frame scale disagreed with WM_DPICHANGED {dpi}");
        }
    }

    private static (NativeGeometryGlFrameInfo Info, byte[] Pixels) Capture(NativeGeometryGlSurface surface, string output,
        string name, NativeGeometryVerificationPath[]? paths = null)
    {
        NativeGeometryGlFrameInfo info = default;
        Size sampledBounds = default;
        byte[]? pixels = null;
        surface.CaptureNextFrame((frame, bytes) => { info = frame; sampledBounds = surface.Bounds.Size; pixels = bytes; }, paths);
        Until(() => pixels is not null, $"{name} framebuffer readback");
        Require(info.Width > 40 && info.Height > 40 && info.DepthBits > 0 &&
            info.Width == (int)(sampledBounds.Width * info.Scale) && info.Height == (int)(sampledBounds.Height * info.Scale),
            $"{name}: invalid framebuffer {info}");
        var adapter = Environment.GetEnvironmentVariable("GS_3D_ADAPTER");
        Require(string.IsNullOrEmpty(adapter) || info.Renderer.Contains(adapter, StringComparison.OrdinalIgnoreCase),
            $"Requested {adapter}; got {info.Renderer}");
        Require(Enumerable.Range(0, pixels!.Length / 4).All(i => pixels[4 * i + 3] == 255), "Framebuffer alpha became translucent");
        using var bitmap = new SKBitmap(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        int stride = info.Width * 4;
        for (int y = 0; y < info.Height; y++)
            Marshal.Copy(pixels, (info.Height - 1 - y) * stride, bitmap.GetPixels() + y * stride, stride);
        using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(Path.Combine(output, name + ".png"));
        image.SaveTo(stream);
        Console.WriteLine($"{name}: {info}");
        return (info, pixels);
    }

    private static int Count((NativeGeometryGlFrameInfo Info, byte[] Pixels) frame, byte r, byte g, byte b) =>
        Enumerable.Range(0, frame.Pixels.Length / 4).Count(i => frame.Pixels[4 * i] == r && frame.Pixels[4 * i + 1] == g && frame.Pixels[4 * i + 2] == b);

    private static bool IsColor((NativeGeometryGlFrameInfo Info, byte[] Pixels) frame, int x, int y, byte r, byte g, byte b)
        => Pixel(frame, x, y) == (r, g, b);

    private static (byte R, byte G, byte B) Pixel((NativeGeometryGlFrameInfo Info, byte[] Pixels) frame, int x, int y)
    {
        int offset = 4 * ((frame.Info.Height - 1 - y) * frame.Info.Width + x);
        return (frame.Pixels[offset], frame.Pixels[offset + 1], frame.Pixels[offset + 2]);
    }

    private static bool IsSample((NativeGeometryGlFrameInfo Info, byte[] Pixels) frame, int x, int y)
    {
        int offset = 4 * ((frame.Info.Height - 1 - y) * frame.Info.Width + x);
        return frame.Pixels[offset] >= 175 && frame.Pixels[offset + 1] >= 150 && frame.Pixels[offset + 2] <= 120;
    }

    private static void CheckPixelHeight((NativeGeometryGlFrameInfo Info, byte[] Pixels) frame,
        (byte R, byte G, byte B) color, double expected, double tolerance, string label)
    {
        var rows = Enumerable.Range(0, frame.Info.Height)
            .Where(y => IsColor(frame, frame.Info.Width / 2, y, color.R, color.G, color.B)).ToArray();
        int fillHeight = rows.Length == 0 ? 0 : rows[^1] - rows[0] + 1;
        Require(rows.Length > 0 && Math.Abs(fillHeight - expected) <= tolerance,
            $"{label}: {fillHeight} rows versus {expected:F2}, tolerance {tolerance:F2}");
        Console.WriteLine($"{label}: {fillHeight} fill rows, predicted {expected:F2}, contour and rounding allowance {tolerance:F2} pixels.");
    }

    private static void Wheel(Window root, Control view, double steps) =>
        view.RaiseEvent(new PointerWheelEventArgs(view, new Avalonia.Input.Pointer(28, PointerType.Mouse, true), root,
            Position(root, view, new Point(320, 280)), 0, new PointerPointProperties(), KeyModifiers.None, new Vector(0, steps)));

    private static void Drag(Window root, Control view, Point start, Point end, bool left)
    {
        var pointer = new Avalonia.Input.Pointer(30, PointerType.Mouse, true);
        Press(root, view, pointer, start, left);
        Require(pointer.Captured == view, "Pointer drag did not capture");
        Move(root, view, pointer, end, left);
        Release(root, view, pointer, end, left);
        Require(pointer.Captured is null, "Pointer drag did not release capture");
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
    private static T Find<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static void Require(bool condition, string message) => SceneProviderRegression.Require(condition, message);
    private static void Near(double actual, double expected, string label) =>
        Require(Math.Abs(actual - expected) < 1e-6, $"{label} expected {expected:R}, observed {actual:R}");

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

    private static void Until(Func<bool> condition, string label)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Require(watch.Elapsed.TotalSeconds < 10, $"Timed out: {label}. {GeometrySceneService.Shared.Metrics}");
            Pump(20);
        }
    }

    private static void Pump(int durationMs)
    {
        var frame = new DispatcherFrame();
        using var stop = DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(durationMs));
        Dispatcher.UIThread.PushFrame(frame);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr handle, uint message, nuint wParam, ref NativeRect lParam);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
