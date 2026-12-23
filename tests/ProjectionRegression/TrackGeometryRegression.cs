using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GammaSandbox.Views;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using SkiaSharp;

internal static class TrackGeometryRegression
{
    private static readonly Type GeometryType = typeof(EventDisplay3DControl).Assembly
        .GetType("GammaSandbox.Views.ParticleTrackGeometry")!;
    private static readonly MethodInfo Quad = GeometryType.GetMethod("TryGetQuad",
        BindingFlags.Static | BindingFlags.NonPublic)!;

    internal static void Run()
    {
        // Screen coordinates that coincide after conversion to float, repeated steps,
        // and steps just below/above the dot threshold must all stay local.
        foreach (double delta in new[] { 0.0, 1e-12, 1e-8, 0.01, 0.2499, 0.25, 10.0 })
        {
            object?[] values = { new Point(64, 64), new Point(64 + delta, 64 + delta), 1.8,
                null, null, null, null };
            Require((bool)Quad.Invoke(null, values)!, "Valid segment rejected");
            double area = 0;
            for (int i = 0; i < 4; i++)
            {
                var p = (Point)values[i + 3]!;
                var next = (Point)values[(i + 1) % 4 + 3]!;
                Require(double.IsFinite(p.X) && double.IsFinite(p.Y) &&
                    p.X >= 63 && p.X <= 65 + delta && p.Y >= 63 && p.Y <= 65 + delta,
                    "Microscopic segment produced a non-local vertex");
                area += p.X * next.Y - next.X * p.Y;
            }
            Require(Math.Abs(area) > 0, "Degenerate filled track");
        }
        object?[] invalid = { new Point(double.NaN, 0), new Point(0, 0), 1.8, null, null, null, null };
        Require(!(bool)Quad.Invoke(null, invalid)!, "Invalid track accepted");

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { CheckRenderedPixels(); }
            catch (Exception e) { failure = e; }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Track rendering regression failed", failure);
        Console.WriteLine("Passed microscopic track geometry and rendered viewport containment checks.");
    }

    private static void CheckRenderedPixels()
    {
        AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting();
        var control = new TrackCanvas();
        control.Measure(new Size(128, 128));
        control.Arrange(new Rect(0, 0, 128, 128));
        using var target = new RenderTargetBitmap(new PixelSize(128, 128), new Vector(96, 96));
        target.Render(control);
        using var stream = new MemoryStream();
        target.Save(stream);
        stream.Position = 0;
        using var pixels = SKBitmap.Decode(stream);
        int colored = 0;
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            var pixel = pixels.GetPixel(x, y);
            if (x < 16 || x >= 112 || y < 16 || y >= 112)
                Require(pixel == SKColors.White, $"Track escaped viewport at {x},{y}");
            else if (pixel.Green > pixel.Red + 20) colored++;
        }
        Require(colored > 100, "Track geometry did not render");
        CheckEventDisplay();
    }

    private static void CheckEventDisplay()
    {
        var vm = new MainViewModel();
        var evt = new EventTrajectory { EventId = 1 };
        var random = new Random(42);
        for (int i = 0; i < 80; i++)
        {
            var track = new TrackTrajectory { Particle = i % 2 == 0 ? "e-" : "gamma", TrackId = i + 1 };
            double x = 40 * random.NextDouble(), y = 40 * random.NextDouble();
            for (int step = 0; step < 250; step++)
                track.Steps.Add(new TrajectoryStep { X = x + step * 1e-7, Y = y,
                    Z = 20 + step * 1e-7, EdepKeV = 1 });
            // Include a long escaping step that can cross the camera plane.
            track.Steps.Add(new TrajectoryStep { X = 3000 * (random.NextDouble() - 0.5), Y = 1000, Z = 200 });
            evt.Tracks.Add(track);
        }
        vm.PopulateTrajectories(new List<EventTrajectory> { evt });
        var display = new EventDisplay3DControl { DataContext = vm, Width = 640, Height = 480 };
        var root = new Canvas { Background = Brushes.White, Width = 672, Height = 576 };
        root.Children.Add(display);
        Canvas.SetLeft(display, 16);
        Canvas.SetTop(display, 64);
        root.Measure(new Size(672, 576));
        root.Arrange(new Rect(0, 0, 672, 576));
        var yaw = typeof(EventDisplay3DControl).GetField("_yaw", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (int i = 0; i < 24; i++)
        {
            yaw.SetValue(display, i * MathF.PI / 12);
            display.InvalidateVisual();
            using var target = new RenderTargetBitmap(new PixelSize(672, 576), new Vector(96, 96));
            target.Render(root);
            using var stream = new MemoryStream();
            target.Save(stream);
            stream.Position = 0;
            using var pixels = SKBitmap.Decode(stream);
            for (int y = 0; y < 576; y++)
            for (int x = 0; x < 672; x++)
                if (x < 16 || x >= 656 || y < 64 || y >= 544)
                    Require(pixels.GetPixel(x, y) == SKColors.White,
                        $"Event display escaped into surrounding UI at angle {i}, pixel {x},{y}");
        }
        var trajectoryCache = typeof(EventDisplay3DControl).GetField("_cachedTrajectories", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Require(trajectoryCache.GetValue(display) == null && vm.RawTrajectories.Count == 1,
            "Classic display rendered the unverified test trace or hid it from raw inspection.");
        Console.WriteLine("Passed 24 rendered event-display angles with an unverified trace available for inspection.");
    }

    private sealed class TrackCanvas : Control
    {
        public override void Render(DrawingContext context)
        {
            context.FillRectangle(Brushes.White, new Rect(0, 0, 128, 128));
            using var clip = context.PushClip(new Rect(16, 16, 96, 96));
            var geometry = new StreamGeometry();
            var append = GeometryType.GetMethod("Append", BindingFlags.Static | BindingFlags.NonPublic)!;
            using (var path = geometry.Open())
            {
                path.SetFillRule(FillRule.NonZero);
                append.Invoke(null, new object[] { path, new Point(0, 0), new Point(128, 128), 2.0 });
                for (int i = 0; i < 10000; i++)
                {
                    var point = new Point(24 + i % 80, 24 + i / 80 % 80);
                    append.Invoke(null, new object[] { path, point,
                        new Point(point.X + 1e-8, point.Y - 1e-8), 1.8 });
                }
            }
            context.DrawGeometry(Brushes.LimeGreen, null, geometry);
        }
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
}
