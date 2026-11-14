using System;
using System.Numerics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Styling;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class ViewportRegression
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static void Run()
    {
        CheckCamera();
        CheckPalette();
        CheckSourceDimensions();
        CheckCustomObjects3DAnd2D();
        Console.WriteLine("Viewport regression: axial cameras, orbit sweep, CAD pan, palette context, color rollback and physical dimensions passed.");
    }

    private static void CheckCustomObjects3DAnd2D() => CustomObjectViewportRegression.Run();

    private static void CheckCamera()
    {
        var control = new EventDisplay3DControl();
        var type = control.GetType();
        var build = type.GetMethod("BuildCamera", PrivateInstance)!;
        var pan = type.GetMethod("PanCamera", PrivateInstance)!;
        var pitch = type.GetField("_pitch", PrivateInstance)!;
        var yaw = type.GetField("_yaw", PrivateInstance)!;
        var offset = type.GetField("_panOffset", PrivateInstance)!;

        object Camera() => build.Invoke(control, new object[] { 800d, 600d, 0f })!;
        Matrix4x4 Matrix(object camera) => (Matrix4x4)camera.GetType().GetField("ViewProj")!.GetValue(camera)!;
        Vector3 Vector(object camera, string name) => (Vector3)camera.GetType().GetField(name)!.GetValue(camera)!;
        Point ProjectOrigin(object camera)
        {
            var clip = Vector4.Transform(new Vector4(0, 0, 0, 1), Matrix(camera));
            return new Point((1 + clip.X / clip.W) * 400, (1 - clip.Y / clip.W) * 300);
        }

        foreach (bool orthographic in new[] { false, true })
        {
            control.IsOrthographic = orthographic;
            foreach (var preset in new Action[] { control.SetTopView, control.SetBottomView,
                control.SetFrontView, control.SetSideView, control.ResetView })
            {
                preset();
                var before = Camera();
                Require(float.IsFinite(Matrix(before).GetDeterminant()), "Camera matrix must remain finite");
                if (preset.Method.Name is nameof(control.SetTopView) or nameof(control.SetBottomView))
                {
                    var direction = Vector(before, "CameraPos") - Vector(before, "CameraTarget");
                    Require(direction.X == 0 && direction.Y == 0, "Axial presets must look exactly down Z");
                    Require(MathF.Sign(direction.Z) == (preset.Method.Name == nameof(control.SetTopView) ? 1 : -1),
                        "Axial view must look from the correct pole");
                }
                var start = ProjectOrigin(before);
                pan.Invoke(control, new object[] { 64d, 37d, 600d });
                var end = ProjectOrigin(Camera());
                Require(Math.Abs(end.X - start.X - 64) < 0.01 && Math.Abs(end.Y - start.Y - 37) < 0.01,
                    "Geometry must follow the pointer in both directions and projections");
                offset.SetValue(control, Vector3.Zero);
            }

            // Exercise the renderer's actual camera, including both sides of each pole.
            for (int degrees = -360; degrees <= 360; degrees++)
            {
                pitch.SetValue(control, degrees * MathF.PI / 180);
                yaw.SetValue(control, degrees * 0.73f * MathF.PI / 180);
                var matrix = Matrix(Camera());
                Require(float.IsFinite(matrix.GetDeterminant()) && MathF.Abs(matrix.GetDeterminant()) > 1e-9,
                    $"Camera became singular at elevation {degrees}");
            }
        }

        control.IsPureGeometryPreview = true;
        var legend = type.GetMethod("GetLegendRowAtPoint", PrivateInstance)!;
        Require(legend.Invoke(control, new object[] { new Point(580, 52), 800d }) == null,
            "Hidden preview legend must not intercept orbit gestures");
    }

    private static void CheckPalette()
    {
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Require(Application.Current!.Resources.TryGetResource("ViewportToolbarBackground", variant, out var background) &&
                Application.Current.Resources.TryGetResource("ViewportToolbarForeground", variant, out var foreground) &&
                background is ISolidColorBrush backgroundBrush && foreground is ISolidColorBrush foregroundBrush &&
                Contrast(backgroundBrush.Color, foregroundBrush.Color) >= 4.5,
                $"Toolbar text must meet 4.5:1 contrast in the {variant} application theme");
        }
        var vm = new MainViewModel();
        var picker = new ColorThemePickerControl { DataContext = vm };
        bool Visible(string name) => picker.FindControl<Control>(name + "ColorHexRow")!.IsVisible;
        Require(!Visible("Cryostat") && !Visible("WellCavity") && !Visible("ShieldLead"),
            "Bare NaI must not offer HPGe, well or shield colors");
        vm.Topology = "coaxial";
        Dispatcher.UIThread.RunJobs();
        Require(Visible("Cryostat") && Visible("ShieldCopper") && !Visible("WellCavity"),
            "Coaxial geometry must expose its cryostat and copper structures");
        vm.Topology = "well_type";
        Dispatcher.UIThread.RunJobs();
        Require(!Visible("Cryostat") && Visible("WellCavity"), "Palette must react to topology changes");

        var settings = vm.ColorSettings;
        settings.ApplyPreset(DisplayThemePreset.LightPublication);
        Require(settings.Preset == DisplayThemePreset.LightPublication, "Direct preset application must update selection");
        string original = settings.CrystalColorHex;
        settings.CrystalColorHex = "invalid hex";
        settings.GammaTrackThickness = double.NaN;
        Require(settings.CrystalColorHex == original && settings.Preset == DisplayThemePreset.LightPublication,
            "Invalid edits must preserve the current palette");
        Require(double.IsFinite(settings.GammaTrackThickness), "Invalid widths must never reach the renderer");
        settings.GammaTrackThickness = 99;
        Require(settings.GammaTrackThickness == 8 && settings.Preset == DisplayThemePreset.Custom,
            "Track widths must clamp and identify custom palettes");

        var oldSettings = vm.ColorSettings;
        vm.ColorSettings = oldSettings.Clone();
        int geometryUpdates = 0;
        vm.GeometryChanged += () => geometryUpdates++;
        oldSettings.CrystalColorHex = "#123456";
        Require(geometryUpdates == 0, "Replaced palette must release its view-model subscription");

        string reported = "";
        var dialog = new ColorPickerDialog("Crystal", "#22C55E", hex => reported = hex);
        dialog.Show();
        dialog.FindControl<ColorView>("PickerColorView")!.Color = Colors.Red;
        Require(reported == "#FF0000", "Picker must preview without a redundant checkbox");
        dialog.Close();
        Require(reported == "#22C55E", "Window close must roll back the preview");

        var setup = new ExperimentSetupDialog(vm);
        Require(!setup.FindControl<DetectorSchematicControl>("DialogSchematicPreview")!.ShowOverlays,
            "Compact setup schematic must hide status and legend overlays");
        Require(setup.FindControl<EventDisplay3DControl>("Dialog3DPreview")!.IsPureGeometryPreview,
            "Setup 3D viewport must remain a pure geometry preview");
        setup.Close();
    }

    private static void CheckSourceDimensions()
    {
        var vm = new MainViewModel();
        var type = typeof(EventDisplay3DControl).Assembly.GetType("GammaSandbox.Views.SourceDisplayDimensions")!;
        object Dimensions() => type.GetMethod("From")!.Invoke(null, new object[] { vm })!;
        double Get(object dimensions, string property) => (double)type.GetProperty(property)!.GetValue(dimensions)!;
        var dimensions = Dimensions();
        Require(Math.Abs(Get(dimensions, "VialRadius") - vm.VialOuterRadiusMm) < 1e-8,
            "Valid vial radius must retain its physical size");
        vm.SourceDiskRadiusMm = 0.1;
        dimensions = Dimensions();
        Require(Math.Abs(Get(dimensions, "DiskRadius") - 0.1) < 1e-8,
            "Submillimetre disks must retain their physical radius without a pixel minimum");
        vm.Topology = "well_type";
        vm.SourceInWell = true;
        vm.SourceDiskRadiusMm = 50;
        dimensions = Dimensions();
        Require(Math.Abs(Get(dimensions, "DiskRadius") - Math.Max(0.5, vm.WellRadiusMm - 0.5)) < 1e-8,
            "In-well emission radius must use the native clearance rule");
        vm.Topology = "solid_cylinder";
        vm.SourceInWell = false;
        vm.EncapsulationBodyThicknessMm = 0.5;
        vm.EncapsulationActiveThicknessMm = 0.02;
        vm.EncapsulationWindowThicknessMm = 0.4;
        vm.EncapsulationBackingThicknessMm = 0.3;
        dimensions = Dimensions();
        Require(Math.Abs(Get(dimensions, "ActiveThickness") - 0.02) < 1e-8,
            "Thin active layers must not be inflated for display");
        Require(Math.Abs(Get(dimensions, "BodyThickness") - 0.82) < 1e-8,
            "Encapsulation envelope must contain the native layer stack plus clearance");
        vm.Topology = "coaxial";
        vm.MarinelliOuterRadiusMm = 10;
        dimensions = Dimensions();
        Require(Get(dimensions, "MarinelliRadius") >= Get(dimensions, "DetectorOuterRadius")
            + Math.Max(0.5, vm.MarinelliAnnularGapMm) + 2 * Get(dimensions, "Wall") + 5,
            "Marinelli cavity must clear the complete cryostat at physical scale");
    }

    private static double Contrast(Color a, Color b)
    {
        double Channel(byte c)
        {
            double normalized = c / 255.0;
            return normalized <= 0.04045 ? normalized / 12.92 : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }
        double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
