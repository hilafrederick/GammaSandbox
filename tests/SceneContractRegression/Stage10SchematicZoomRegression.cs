using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace SceneContractRegression;

internal static partial class GpuViewportRegression
{
    internal static void QualifySchematicZoom(string output)
    {
        Directory.CreateDirectory(output);
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();
        var vm = new MainViewModel
        {
            SelectedDetectorPresetId = "nai-3x3",
            SurroundingsMode = "counting_room",
            EnvironmentRoomDistanceM = 30,
            EnvironmentCeilingHeightM = 12
        };
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "qualification-al", Name = "Thin Al foil", Shape = "box", MaterialId = "G4_Al",
            SizeXMm = 60, SizeYMm = 60, SizeZMm = .0254, ZMm = 185
        });
        var view = new ZoomView { DataContext = vm };
        var window = new Window
        {
            Title = "GammaSandbox Stage 10 schematic zoom",
            SystemDecorations = SystemDecorations.None,
            Content = view
        };
        string backend = view.UseVectorRenderer ? "Vector" : "Classic";
        var label = new TextBlock();
        using var subscription = ViewportSceneSubscription.Connect(window, view, new Border { Child = label }, label,
            vm, SceneScopeId.ForMain("qualification-zoom"), threeDimensional: false);
        using var pointer = new Avalonia.Input.Pointer(63, PointerType.Mouse, true);
        var measurements = new List<string> { "repeat,input,zoom,input_to_ui_record_ms,ui_record_ms" };
        try
        {
            Show(window, 800, 507, activated: true);
            Until(() => subscription?.Current?.NativeScene is not null, "registered room and foil");
            var metrics = GeometrySceneService.Shared.Metrics;
            var matrix = subscription!.Current!.NativeScene!;
            var foil = matrix.Placements.Single(placement => placement.PartId == "object/qualification-al");
            Near(foil.LocalBounds.SizeMm.Z, .0254, "native foil thickness");
            for (int repeat = 0; repeat <= 3; repeat++)
            {
                int previous = view.RenderCount;
                view.Fit(SchematicFit.All);
                Until(() => view.RenderCount > previous, "room Fit");
                Require(view.TryGetProjection(out var room), "Missing zoom projection");
                var anchor = room.WorldToScreen(0, -185);
                var rootPoint = view.TranslatePoint(anchor, window)!.Value;
                double startingZoom = view.ZoomFactor;
                const int inputs = 24;
                for (int input = 1; input <= inputs; input++)
                {
                    double target = startingZoom * Math.Pow(5000.00001 / startingZoom, (double)input / inputs);
                    double wheel = Math.Log(target / view.ZoomFactor, 1.15);
                    previous = view.RenderCount;
                    long sent = Stopwatch.GetTimestamp();
                    view.RaiseEvent(new PointerWheelEventArgs(view, pointer, window, rootPoint, 0,
                        new PointerPointProperties(), KeyModifiers.None, new Vector(0, wheel)));
                    Until(() => view.RenderCount > previous, $"wheel burst input {input}");
                    if (repeat > 0)
                    {
                        double latency = Stopwatch.GetElapsedTime(sent, view.LastRenderTick).TotalMilliseconds;
                        measurements.Add(FormattableString.Invariant(
                            $"{repeat},{input},{view.ZoomFactor:R},{latency:F4},{view.LastRenderMilliseconds:F4}"));
                    }
                }
                Require(view.TryGetProjection(out var close) && view.ZoomFactor == 5000, "Wheel burst did not reach 5000×");
                Near(close.WorldToScreen(0, -185).X, anchor.X, "zoom anchor X");
                Near(close.WorldToScreen(0, -185).Y, anchor.Y, "zoom anchor Y");
            }
            Require(GeometrySceneService.Shared.Metrics == metrics, "Zoom requested native geometry");
            File.WriteAllLines(Path.Combine(output, "wheel-zoom.csv"), measurements);
            Console.WriteLine($"PASS {backend}: 24 wheel inputs per trial, three measured trials, foil 0.0254 mm, " +
                $"5000×, zero native requests, scale {window.RenderScaling}, viewport {view.Bounds}, " +
                $"revision {subscription.Current.Revision}, scene {matrix.MeshKey.Key}.");
        }
        finally { window.Close(); Pump(160); }
    }

    private sealed class ZoomView : DetectorSchematicControl
    {
        internal int RenderCount { get; private set; }
        internal long LastRenderTick { get; private set; }
        internal double LastRenderMilliseconds { get; private set; }

        public override void Render(DrawingContext context)
        {
            long start = Stopwatch.GetTimestamp();
            base.Render(context);
            LastRenderTick = Stopwatch.GetTimestamp();
            LastRenderMilliseconds = Stopwatch.GetElapsedTime(start, LastRenderTick).TotalMilliseconds;
            RenderCount++;
        }
    }
}
