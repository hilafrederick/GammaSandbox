using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class DarkThemeRegression
{
    internal static void Run()
    {
        var startup = new MainViewModel().ColorSettings;
        Require(startup.Preset == DisplayThemePreset.CyberSlate && startup.BackgroundColorHex == "#020617" &&
            startup.GridFloorColorHex == "#0F172A" && startup.CrystalColorHex == "#3B82F6",
            "Startup must use the sapphire Cyber Slate hero palette");
        var reset = new EventDisplayColorSettings();
        reset.ApplyPreset(DisplayThemePreset.LightLaboratory);
        reset.GammaTrackThickness = 7;
        reset.ResetToDefaults();
        Require(!reset.IsMonochrome, "Reset must clear the print rendering style");
        SamePalette(startup, reset);

        var vm = new MainViewModel();
        var evt = new EventTrajectory { EventId = 1, TotalEdepKeV = 30 };
        string[] particles = { "gamma", "e-", "e+", "alpha" };
        for (int i = 0; i < particles.Length; i++)
        {
            var track = new TrackTrajectory { TrackId = i + 1, Particle = particles[i],
                Charge = i == 0 ? 0 : i == 1 ? -1 : i == 2 ? 1 : 2, InitialEnergyKeV = 662 };
            track.Steps.Add(new TrajectoryStep { X = 0, Y = 0, Z = 85 });
            track.Steps.Add(new TrajectoryStep { X = (i - 1.5) * 18, Y = i * 5, Z = 35,
                EdepKeV = 10, Process = "compt", Volume = "Crystal" });
            track.Steps.Add(new TrajectoryStep { X = (i - 1.5) * 30, Y = i * 8, Z = -15 });
            evt.Tracks.Add(track);
        }
        vm.PopulateTrajectories(new List<EventTrajectory> { evt });
        string artifacts = Path.Combine(AppContext.BaseDirectory, "viewport-artifacts");
        Directory.CreateDirectory(artifacts);
        var signatures = new HashSet<string>();
        foreach (var preset in new[] { DisplayThemePreset.CyberSlate, DisplayThemePreset.Geant4Classic,
            DisplayThemePreset.HighContrastLab, DisplayThemePreset.SynthwaveNeon, DisplayThemePreset.TechnicalBlueprint,
            DisplayThemePreset.DarkObsidian, DisplayThemePreset.ColorblindSafe })
        {
            var colors = vm.ColorSettings;
            colors.ApplyPreset(DisplayThemePreset.LightLaboratory);
            colors.GammaTrackThickness = 7;
            colors.ApplyPreset(preset);
            var fresh = new EventDisplayColorSettings();
            fresh.ApplyPreset(preset);
            SamePalette(colors, fresh);
            SamePalette(colors, colors.Clone());
            Require(!colors.IsMonochrome && !colors.UsesWarmPaper, $"{preset} must restore dark color rendering");
            Require(signatures.Add(colors.BackgroundColorHex + colors.CrystalColorHex),
                $"{preset} must have a distinct canvas/crystal pairing");
            Require(Contrast(colors.BackgroundColor, colors.CrystalOutlineColor) >= 3,
                $"{preset}: crystal outline must remain visible");
            double gridContrast = Contrast(colors.BackgroundColor, colors.GridFloorColor);
            Require(gridContrast > 1.03 && gridContrast < 2.5, $"{preset}: grid must remain subordinate to geometry");
            foreach (var color in new[] { colors.GammaTrackColor, colors.ElectronTrackColor, colors.PositronTrackColor,
                colors.AlphaTrackColor, colors.HitMarkerColor, colors.SourcePointColor })
            {
                // Geant4's standard pure blue intentionally takes precedence over a contrast-adjusted blue.
                double minimum = preset == DisplayThemePreset.CyberSlate ? 6 :
                    preset == DisplayThemePreset.Geant4Classic && color == Colors.Blue ? 2.4 : 3;
                Require(Contrast(colors.BackgroundColor, color) >= minimum,
                    $"{preset}: {color} trajectory/marker contrast is below {minimum}:1");
            }
            Render(new DetectorSchematicControl { DataContext = vm }, Path.Combine(artifacts, preset + "-2d.png"));
            var viewport = new EventDisplay3DControl { DataContext = vm };
            viewport.ResetView();
            Render(viewport, Path.Combine(artifacts, preset + "-3d.png"));
        }

        var classic = new EventDisplayColorSettings();
        classic.ApplyPreset(DisplayThemePreset.Geant4Classic);
        Require(classic.BackgroundColor == Colors.Black && classic.GammaTrackColor == Colors.Lime &&
            classic.ElectronTrackColor == Colors.Red && classic.PositronTrackColor == Colors.Blue &&
            classic.HitMarkerColor == Colors.Yellow, "Geant4 classic must preserve exact standard primary colors");
        var accessible = new EventDisplayColorSettings();
        accessible.ApplyPreset(DisplayThemePreset.ColorblindSafe);
        Require(accessible.GammaTrackColorHex == "#56B4E9" && accessible.ElectronTrackColorHex == "#E69F00" &&
            accessible.PositronTrackColorHex == "#009E73" && accessible.AlphaTrackColorHex == "#D55E00" &&
            accessible.HitMarkerColorHex == "#F0E442", "Okabe-Ito signal colors must remain unchanged");
        Console.WriteLine("Passed seven dark presets: startup/reset/clone consistency, signal and grid contrast, standard colors and 2D/3D renders.");
    }

    private static void SamePalette(EventDisplayColorSettings a, EventDisplayColorSettings b)
    {
        foreach (var property in typeof(EventDisplayColorSettings).GetProperties().Where(p =>
            p.Name.EndsWith("ColorHex", StringComparison.Ordinal) || p.Name.EndsWith("Thickness", StringComparison.Ordinal)))
            Require(Equals(property.GetValue(a), property.GetValue(b)), $"Palette mismatch: {property.Name}");
    }

    private static double Contrast(Color a, Color b)
    {
        double Channel(byte value)
        {
            double x = value / 255d;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }
        double Luminance(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    private static void Render(Control control, string path)
    {
        var size = new Size(1200, 760);
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var bitmap = new RenderTargetBitmap(new PixelSize(1200, 760), new Vector(96, 96));
        bitmap.Render(control);
        bitmap.Save(path);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
