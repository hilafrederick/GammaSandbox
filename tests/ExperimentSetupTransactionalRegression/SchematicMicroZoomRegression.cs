using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using SkiaSharp;

namespace ExperimentSetupTransactionalRegression;

internal static class SchematicMicroZoomRegression
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run()
    {
        var vm = new MainViewModel();
        vm.SelectedEncapsulationPresetIndex = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        vm.ColorSettings.Preset = DisplayThemePreset.LightPublication;
        var setup = new ExperimentSetupDialog(vm);
        Check(new DetectorSchematicControl { DataContext = vm }, new Size(1200, 760), "main");
        var preview = setup.FindControl<DetectorSchematicControl>("DialogSchematicPreview")!;
        preview.DataContext = setup.WorkingViewModel;
        Check(preview, new Size(440, 520), "setup-preview");
        setup.Close();

        // Room hatching must stay bounded by the viewport, even at the zoom ceiling.
        vm.SurroundingsMode = "counting_room";
        var room = new DetectorSchematicControl { DataContext = vm };
        Render(room, new Size(800, 600));
        room.ZoomAt(new Point(400, 300), 5000);
        Render(room, new Size(800, 600));
        Console.WriteLine("Passed 5000x main/preview micro-zoom, wheel-burst anchoring, physical foil pixel thickness, adaptive readouts and room-scale rendering.");
    }

    private static void Check(DetectorSchematicControl control, Size size, string label)
    {
        var vm = (MainViewModel)control.DataContext!;
        Render(control, size);
        double front = vm.CrystalAxialLengthMm / 2 + vm.ReflectorThicknessMm + vm.WindowThicknessMm + vm.StandoffDistanceMm;
        double midpointZ = front + 0.254 + 0.0254 / 2; // Physical aluminum stratum centre.
        Point initial = Project(control, 0, midpointZ);
        var pan = (Point)control.GetType().GetField("_panOffset", Fields)!.GetValue(control)!;
        var cursor = new Point(size.Width / 2, size.Height / 2);
        control.GetType().GetField("_panOffset", Fields)!.SetValue(control,
            new Point(pan.X + cursor.X - initial.X, pan.Y + cursor.Y - initial.Y));
        Render(control, size);

        // Multiple events arrive without a paint. Anchor must remain exact for
        // geometry and the next render, rather than reusing the previous frame.
        foreach (double factor in new[] { 5d, 25, 250, 2500, 5000 })
        {
            control.ZoomAt(cursor, factor);
            var projected = Project(control, 0, midpointZ);
            Require(Math.Abs(projected.X - cursor.X) < 1e-6 && Math.Abs(projected.Y - cursor.Y) < 1e-6,
                $"{label}: cursor anchor moved during a wheel burst at {factor}x");
        }
        Render(control, size);
        var after = Project(control, 0, midpointZ);
        Require(Math.Abs(after.X - cursor.X) < 1e-6 && Math.Abs(after.Y - cursor.Y) < 1e-6,
            $"{label}: paint changed the zoom anchor");
        Require(control.ZoomFactor == 5000 && control.ZoomReadout == "Zoom: 5000x", "Deep zoom ceiling/readout incorrect");

        string directory = Path.Combine(AppContext.BaseDirectory, "viewport-artifacts");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "micro-5000x-" + label + ".png");
        Render(control, size, path);
        using (var pixels = SKBitmap.Decode(path))
        {
            int x = (int)cursor.X, middle = (int)cursor.Y;
            var aluminum = new SKColor(0x4C, 0x83, 0xAA);
            Require(pixels.GetPixel(x, middle) == aluminum, $"{label}: active cursor no longer points into the Al foil");
            int top = middle, bottom = middle;
            while (top > 0 && pixels.GetPixel(x, top - 1) == aluminum) top--;
            while (bottom + 1 < pixels.Height && pixels.GetPixel(x, bottom + 1) == aluminum) bottom++;
            double expectedPixels = 0.0254 * Field(control, "_lastScale");
            Require(Math.Abs(bottom - top + 1 - expectedPixels) < 3,
                $"{label}: foil thickness was exaggerated or changed: {bottom - top + 1}px versus {expectedPixels}px");
        }

        control.ZoomAt(cursor, 1e9);
        Require(control.ZoomFactor == 5000, "Zoom ceiling must clamp safely");
        control.ZoomAt(cursor, 25);
        Require(control.ZoomReadout == "Zoom: 25.0x", "Moderate zoom needs an adaptive multiplier");
        control.ZoomAt(cursor, double.NaN);
        Require(control.ZoomFactor == 25, "Invalid zoom input must not poison the transform");
        control.ZoomAt(cursor, 0);
        Require(control.ZoomFactor == 0.04 && control.ZoomReadout == "Zoom: 4%", "Macro zoom floor/readout incorrect");
        control.ResetView();
        Require(control.ZoomFactor == 1 && control.ZoomReadout == "Zoom: 100%", "Reset must restore a clear 100% readout");
    }

    private static double Field(Control control, string name) =>
        (double)control.GetType().GetField(name, Fields)!.GetValue(control)!;

    private static Point Project(DetectorSchematicControl control, double x, double z) =>
        new(Field(control, "_lastCx") + x * Field(control, "_lastScale"),
            Field(control, "_lastCy") - z * Field(control, "_lastScale"));

    private static void Render(Control control, Size size, string? path = null)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        bitmap.Render(control);
        if (path != null) bitmap.Save(path);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
