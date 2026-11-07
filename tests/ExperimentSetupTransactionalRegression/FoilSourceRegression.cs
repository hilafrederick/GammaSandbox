using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SkiaSharp;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class FoilSourceRegression
{
    internal static void Run()
    {
        var vm = new MainViewModel();
        int index = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        Require(index >= 0 && vm.EncapsulationPresets[index].Name == "Multi-Layer Composite Foil Disc Standard",
            "Foil standard must have a vendor-neutral display name and a stable saved ID");
        var working = vm.CreateConfigurationWorkingCopy();
        working.SelectedEncapsulationPresetIndex = index;
        Require(working.IsCompositeFoilSource && !vm.IsCompositeFoilSource, "Foil source editing must remain buffered");
        Require(!working.ValidateConfiguration().Any(issue => issue.Property.StartsWith("Encapsulation")),
            "A zero-thickness planar deposit must pass setup validation");
        vm.CommitConfigurationFromWorkingCopy(working);
        var encapsulation = vm.CreateSimulationConfig().Encapsulation;
        Require(encapsulation.IsCompositeFoil && encapsulation.ActiveThicknessMm == 0, "Type M must retain its planar model on commit");
        bool rejectedLegacyWorker = false;
        try
        {
            typeof(Geant4SimulationService).GetMethod("VerifySource", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { vm.CreateSimulationConfig(), new SpectrumMetadata() });
        }
        catch (TargetInvocationException e) when (e.InnerException?.Message.Contains("composite foil geometry support") == true)
        {
            rejectedLegacyWorker = true;
        }
        Require(rejectedLegacyWorker, "Older workers must not silently interpret Type M as a legacy capsule");
        var copy = encapsulation.Clone();
        Require(copy.IsCompositeFoil && copy.FoilLayers.Count == 4, "Config cloning must retain the foil stack");
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(copy));
        var layers = json.RootElement.GetProperty("foil_layers");
        Require(layers.GetArrayLength() == 4, "Worker payload must contain all four layers");
        double[] thicknesses = { 0.0254, 0.0650, 0.0254, 0.2540 };
        double[] densities = { 21.45, 1.42, 2.6989, 1.38 };
        double rearZ = 54.4298;
        for (int i = 0; i < 4; i++)
        {
            Require(layers[i].GetProperty("thickness_mm").GetDouble() == thicknesses[i] &&
                layers[i].GetProperty("density_g_cm3").GetDouble() == densities[i], "Benchmark strata must serialize exactly");
            rearZ -= thicknesses[i];
            if (i == 1) Require(Math.Abs(rearZ - TypeMFoilDisk.BenchmarkActiveZMm) < 1e-10, "Deposit must lie at Kapton/Al interface");
        }
        Require(Math.Abs(rearZ - TypeMFoilDisk.BenchmarkFrontZMm) < 1e-10, "Stack must end at z=54.06 mm");
        Require(Math.Abs(TypeMFoilDisk.Layers[1].ThicknessMm / 10 * densities[1] * 1000 - 9.23) < 1e-10,
            "Kapton areal density must equal 9.23 mg/cm²");

        var dimensionsType = typeof(DetectorSchematicControl).Assembly.GetType("GammaSandbox.Views.SourceDisplayDimensions")!;
        var dimensions = dimensionsType.GetMethod("From")!.Invoke(null, new object[] { vm })!;
        Require((double)dimensionsType.GetProperty("BodyThickness")!.GetValue(dimensions)! == 0.3698 &&
            (double)dimensionsType.GetProperty("ActiveThickness")!.GetValue(dimensions)! == 0,
            "Visual physical dimensions must not apply the legacy capsule minima");

        var picker = new ColorThemePickerControl { DataContext = vm };
        var selector = picker.FindControl<ComboBox>("ThemePresetSelector")!;
        var headers = selector.Items.OfType<ComboBoxItem>().Where(item => item.Classes.Contains("theme-section")).ToArray();
        Require(headers.Length == 3 && headers.All(item => !item.IsEnabled && !item.Focusable && !item.IsHitTestVisible),
            "Theme sections must not be selectable, focusable or pointer targets");
        Require((int)DisplayThemePreset.Custom == 8, "Existing persisted preset identities must remain stable");

        string artifacts = Path.Combine(AppContext.BaseDirectory, "viewport-artifacts");
        Directory.CreateDirectory(artifacts);
        foreach (var preset in new[] { DisplayThemePreset.LightPublication, DisplayThemePreset.PaperJournal, DisplayThemePreset.NordFrost,
            DisplayThemePreset.LightBlueprint, DisplayThemePreset.IvoryTechnical, DisplayThemePreset.LightLaboratory })
        {
            vm.ColorSettings.Preset = preset;
            foreach (var color in new[] { vm.ColorSettings.GammaTrackColor, vm.ColorSettings.ElectronTrackColor,
                vm.ColorSettings.PositronTrackColor, vm.ColorSettings.AlphaTrackColor, vm.ColorSettings.CrystalOutlineColor })
                Require(Contrast(vm.ColorSettings.BackgroundColor, color) >= 3,
                    $"{preset} must provide crisp particle and outline contrast");
            if (preset == DisplayThemePreset.NordFrost)
                Require(vm.ColorSettings.BackgroundColorHex == "#F1F5F9", "Laboratory Cleanroom canvas must match its specification");
            Render(new DetectorSchematicControl { DataContext = vm }, Path.Combine(artifacts, preset + "-2d.png"));
            var display = new EventDisplay3DControl { DataContext = vm };
            display.ResetView();
            Render(display, Path.Combine(artifacts, preset + "-3d.png"));
        }
        Render(new DetectorSchematicControl { DataContext = vm, ShowOverlays = false }, Path.Combine(artifacts, "type-m-compact-2d.png"));
        vm.ColorSettings.GammaTrackThickness = 3.1;
        Require(vm.ColorSettings.IsMonochrome && vm.ColorSettings.Clone().IsMonochrome,
            "Custom width edits and working-copy clones must preserve the monochrome rendering style");
        vm.EncapsulationInverted = true;
        Render(new DetectorSchematicControl { DataContext = vm }, Path.Combine(artifacts, "type-m-inverted-2d.png"));
        Console.WriteLine("Passed foil preset transaction, serialization, planar dimensions, divider semantics and light-palette rendering/contrast checks.");
    }

    private static void Render(Control control, string path)
    {
        var size = new Size(1200, 760);
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var image = new RenderTargetBitmap(new PixelSize(1200, 760), new Vector(96, 96));
        image.Render(control);
        image.Save(path);
        if ((control.DataContext as MainViewModel)?.ColorSettings.IsMonochrome == true)
        {
            using var pixels = SKBitmap.Decode(path);
            for (int y = 0; y < pixels.Height; y++)
                for (int x = 0; x < pixels.Width; x++)
                {
                    var pixel = pixels.GetPixel(x, y);
                    Require(pixel.Red == pixel.Green && pixel.Green == pixel.Blue,
                        $"Monochrome renderer retained a colored decoration at {x},{y} in {path}");
                }
        }
    }

    private static double Contrast(Color a, Color b)
    {
        double Channel(byte value)
        {
            double x = value / 255d;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }
        double Luminance(Color color) => 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
