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

namespace ExperimentSetupTransactionalRegression;

internal static class CoaxialSourceRegression
{
    internal static void Run()
    {
        var vm = new MainViewModel();
        vm.SelectedPresetIndex = vm.DetectorPresets.ToList().FindIndex(p => p.Name.StartsWith("Closed-End Coaxial HPGe", StringComparison.Ordinal));
        Require(vm.IsCoaxial && !vm.UsesExpandedCoaxial, "Must exercise the original closed-end coaxial preset");
        var working = vm.CreateConfigurationWorkingCopy();
        working.SelectedEncapsulationPresetIndex = working.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        working.SelectedAddNuclideIndex = working.Nuclides.ToList().FindIndex(n => n.Id == RadionuclideLibrary.GetById("Cs-137")!.Id);
        working.AddSelectedNuclideToCocktail();
        working.StandoffDistanceMm = 0;
        vm.CommitConfigurationFromWorkingCopy(working);
        Require(vm.ActiveNuclides.Count(n => n.IsEnabled) == 2 && vm.IsCompositeFoilSource,
            "Saving setup must retain Co-60, added Cs-137 and the composite foil mount");
        Require(vm.ExpectedEmissionLines.Where(l => l.TransitionType == "Photopeak").All(l => l.FepeDisplay == "—"),
            "Setup alone must not manufacture measured efficiencies");

        var config = vm.CreateSimulationConfig();
        const int channels = 8192;
        const double maximum = 3000;
        var counts = new long[channels];
        foreach (double energy in new[] { 661.657, 1173.228, 1332.492 }) counts[(int)(energy / maximum * channels)] = 100;
        var metadata = new SpectrumMetadata { Channels = channels, MaxEnergyKeV = maximum,
            KeVPerChannel = maximum / channels, TotalEvents = 10000, ScoredEvents = 300 };
        foreach (var item in config.NuclideMixture) metadata.PrimaryNuclideHistories[item.Nuclide.Name] = 5000;
        var spectrum = new McaSpectrum(new SimulationResult { Metadata = metadata, EdepRaw = counts },
            config.ResolutionCoeffA, config.ResolutionCoeffB, config.ResolutionCoeffC,
            nuclideMixture: config.NuclideMixture);
        typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, spectrum);
        vm.RefreshExpectedEmissionLines();
        vm.UpdateRoiSeedingForCurrentMode();
        var csLine = vm.ExpectedEmissionLines.Single(l => l.NuclideId == RadionuclideLibrary.GetById("Cs-137")!.Id &&
            Math.Abs(l.EnergyKeV - 661.657) < .05);
        Require(csLine.HasMatchingRoi && !csLine.MatchingRoi!.HasIsolatedGammaLine,
            "The Cs-137 ROI overlaps Co-60's 1173-keV single-escape peak");
        Require(csLine.FepePercent == null && csLine.FepeDisplay == "—",
            "Expected-line and ROI tables must both withhold a contaminated FEPE");
        string reason = csLine.FepeUnavailableReason;
        Require(reason.Contains("Co-60") && reason.Contains("single-escape") && reason.Contains("662."),
            "The unavailable FEPE must explain the specific Co-60 escape overlap");
        Require(vm.ExpectedEmissionLines.Where(l => l.NuclideName.Contains("Co-60") && l.TransitionType == "Photopeak")
            .Where(l => Math.Abs(l.EnergyKeV - 1173.228) < 1 || Math.Abs(l.EnergyKeV - 1332.492) < 1).All(l => l.FepePercent.HasValue),
            "Isolated Co-60 photopeaks must remain reportable");

        var sourceType = typeof(DetectorSchematicControl).Assembly.GetType("GammaSandbox.Views.SourceDisplayDimensions")!;
        var dimensions = sourceType.GetMethod("From")!.Invoke(null, new object[] { vm })!;
        double front = (double)sourceType.GetProperty("FrontWindowZ")!.GetValue(dimensions)!;
        double physicalFace = vm.DetectorLengthMm / 2 + vm.CoaxialOuterDeadLayerMm + 6.5 + vm.WindowThicknessMm;
        Require(Math.Abs(front - physicalFace) < 1e-10, "Zero standoff must anchor the source to the physical cryostat face without an artificial foil gap");

        string artifacts = Path.Combine(AppContext.BaseDirectory, "viewport-artifacts");
        Directory.CreateDirectory(artifacts);
        foreach (bool foil in new[] { false, true })
        {
            vm.EncapsulationEnabled = foil;
            Render(new DetectorSchematicControl { DataContext = vm }, Path.Combine(artifacts, $"coaxial-contact-{foil}-2d.png"));
            var display = new EventDisplay3DControl { DataContext = vm };
            display.ResetView();
            Render(display, Path.Combine(artifacts, $"coaxial-contact-{foil}-3d.png"));
        }
        // Visual review artifacts for the shared enclosure styling, including
        // the compact setup-preview mode and both coaxial geometry paths.
        foreach (string id in new[] { "hpge-bulletized", "hpge-large-coaxial" })
        {
            var previewVm = vm.CreateConfigurationWorkingCopy();
            previewVm.SelectedDetectorPresetId = id;
            previewVm.EncapsulationEnabled = false;
            foreach (var theme in new[] { DisplayThemePreset.Geant4Classic, DisplayThemePreset.LightPublication })
            {
                previewVm.ColorSettings.ApplyPreset(theme);
                foreach (bool preview in new[] { false, true })
                {
                    var display = new EventDisplay3DControl { DataContext = previewVm, IsPureGeometryPreview = preview };
                    display.ResetView();
                    Render(display, Path.Combine(artifacts, $"coaxial-enclosure-{id}-{theme}-preview-{preview}.png"), preview);
                }
            }
        }
        Console.WriteLine("Passed coaxial setup transaction, mixed-source FEPE interference and zero-standoff source rendering checks.");
    }

    private static void Render(Control control, string path, bool compact = false)
    {
        var size = compact ? new Size(520, 360) : new Size(1200, 760);
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        bitmap.Render(control);
        bitmap.Save(path);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
