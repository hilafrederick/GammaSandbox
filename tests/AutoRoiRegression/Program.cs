using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using ScottPlot.Plottables;

internal static class Program
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    private static void Main()
    {
        var detector = MainViewModel.Presets.Single(p => p.Id == "hpge-bulletized");
        var vm = new MainViewModel();
        Require(vm.Channels == 2048, "Preserve the original 2048-channel acquisition default");
        int cases = 0;
        foreach (int channels in new[] { 2048, 4096, 8192, 16384, 32768 })
        foreach (var (source, energy) in new[] { ("Am-241", 59.5409), ("Cs-137", 661.657), ("Co-60", 1173.228), ("Co-60", 1332.492) })
        foreach (int counts in new[] { 20, 10000 })
        foreach (int seed in new[] { 42, 1337 })
        {
            var spectrum = Peak(detector, source, energy, channels, counts, seed);
            // Add a known continuum only after sampling the isolated response.
            for (int i = 0; i < channels; i++) spectrum.SmearedCounts[i] += 20;
            Attach(vm, spectrum);
            var roi = vm.Rois.Single(r => r.LowerEnergyKeV <= energy && r.UpperEnergyKeV >= energy);
            bool undersampled = detector.CalculateFwhmKeV(energy) / spectrum.KeVPerChannel <= 3.0;
            Require(!roi.SnapToValleys, "Narrow HPGe windows should remain fixed");
            if (undersampled)
                Require(roi.UpperChannel - roi.LowerChannel + 1 >= 7, "Sub-channel response has no minimum integration width");
            Require(Math.Abs(roi.NetCounts - counts) <= Math.Max(1, counts * 0.001),
                $"Lost peak area: {source} {energy} keV, {channels} channels, {counts} counts, seed {seed}: {roi.NetCounts}");
            Require(roi.LeftBackgroundEndChannel < roi.LowerChannel - roi.BackgroundGapChannels &&
                    roi.RightBackgroundStartChannel > roi.UpperChannel + roi.BackgroundGapChannels,
                "Background bands overlap the integration window or its tail guard");
            double expectedVariance = roi.GrossCounts + Math.Pow((roi.UpperChannel - roi.LowerChannel + 1) / 2.0, 2)
                * (40.0 / vm.RoiBackgroundWidthChannels);
            Near(roi.NetCountsUncertainty * roi.NetCountsUncertainty, expectedVariance, "Counting variance on a known continuum");

            var originalBounds = Bounds(roi);
            double originalNet = roi.NetCounts;
            for (int i = 0; i < channels; i++) spectrum.SmearedCounts[i] *= 2;
            vm.RecalculateRois();
            Require(Bounds(roi) == originalBounds, "Proportional count updates moved an integration/background window");
            Near(roi.NetCounts, originalNet * 2, "Acquisition did not update the area");
            for (int update = 0; update < 3; update++) vm.RecalculateRois();
            Require(Bounds(roi) == originalBounds, "Repeated energy conversion expanded the ROI");
            cases++;
        }
        Console.WriteLine($"PASS {cases} HPGe cases: Am-241/Cs-137/Co-60, coarse/fine binning, low/high counts, continuum, and targeted undersampling correction.");

        foreach (int channels in new[] { 2048, 16384 })
        {
            double[] energies = { 59.5409, 661.657, 1173.228, 1332.492 };
            var raw = new long[channels];
            foreach (double energy in energies) raw[(int)(energy / (3000.0 / channels))] = 10000;
            var mixture = new[] { "Am-241", "Cs-137", "Co-60" }
                .Select(id => new SourceNuclideItem(RadionuclideLibrary.GetById(id))).ToList();
            var mixed = new McaSpectrum(new SimulationResult {
                Metadata = new SpectrumMetadata { Channels = channels, MaxEnergyKeV = 3000, TotalEvents = 40000, ScoredEvents = 40000 },
                EdepRaw = raw
            }, detector.CoeffA, detector.CoeffB, detector.CoeffC, nuclide: mixture[0].Nuclide, nuclideMixture: mixture);
            Attach(vm, mixed);
            foreach (double energy in energies)
            {
                var roi = vm.Rois.Single(r => r.LowerEnergyKeV <= energy && r.UpperEnergyKeV >= energy);
                Require(Math.Abs(roi.NetCounts - 10000) <= 10, "Mixed source lost peak counts at " + energy);
            }
        }
        Console.WriteLine("PASS combined Am-241/Cs-137/Co-60 source at coarse and fine binning.");

        // Broad Co-60 peaks must retain the previous NaI windows. A blanket four-FWHM
        // window puts the neighboring peak into the background and can make area negative.
        var nai = MainViewModel.Presets.Single(p => p.Id == "nai-3x3");
        foreach (int channels in new[] { 2048, 4096, 16384 })
        {
            const int peakCounts = 1_000_000; // Enough statistics to exercise curvature search even at 16384 channels.
            var raw = new long[channels];
            double[] energies = { 1173.228, 1332.492 };
            foreach (double energy in energies) raw[(int)(energy / (3000.0 / channels))] = peakCounts;
            var co60 = new McaSpectrum(new SimulationResult {
                Metadata = new SpectrumMetadata { Channels = channels, MaxEnergyKeV = 3000, TotalEvents = peakCounts, ScoredEvents = peakCounts * 2 },
                EdepRaw = raw
            }, nai.CoeffA, nai.CoeffB, nai.CoeffC, nuclide: RadionuclideLibrary.GetById("Co-60"));
            foreach (double energy in energies)
            {
                var roi = co60.CalculateAutomaticRoi(energy);
                Require(roi.SnapToValleys && roi.BackgroundGapChannels == 0, "NaI sizing/background placement changed");
                Require(roi.NetCounts > 0.8 * peakCounts && roi.NetCounts < 1.05 * peakCounts, "NaI Co-60 area was damaged by neighboring peak subtraction");
                Require(roi.LowerEnergyKeV <= energy && energy <= roi.UpperEnergyKeV, "NaI ROI lost its own peak");
                double otherEnergy = energies.Single(e => e != energy);
                Require(otherEnergy < roi.LowerEnergyKeV || otherEnergy > roi.UpperEnergyKeV, "NaI ROI includes the neighboring peak center");
            }
            Attach(vm, co60);
            var first = vm.Rois.Single(r => r.LowerEnergyKeV < energies[0] && r.UpperEnergyKeV > energies[0]);
            var second = vm.Rois.Single(r => r.LowerEnergyKeV < energies[1] && r.UpperEnergyKeV > energies[1]);
            Require(first.UpperChannel <= second.LowerChannel + 1, "NaI Co-60 integration windows overlap beyond the shared valley");
            vm.RecalculateRois();
            Require(first.SnapToValleys && second.SnapToValleys, "Acquisition disabled the original NaI valley behavior");
            Require(first.NetCounts > 0.8 * peakCounts && second.NetCounts > 0.8 * peakCounts, "NaI area regressed during acquisition");
            var found = co60.AutoFindPeaks();
            foreach (double energy in energies)
                Require(found.Any(r => Math.Abs(r.CentroidEnergyKeV - energy) < 15 && r.SnapToValleys && r.NetCounts > 0.8 * peakCounts),
                    "Empirical search did not preserve the broad NaI Co-60 peaks");
        }
        Console.WriteLine("PASS default NaI/Co-60 separation, positive areas, original valley handling, and empirical search at three channel settings.");

        // Empirical search must use the same safe windows, and retain them during updates.
        var cs = Peak(detector, "Cs-137", 661.657, 2048, 10000, 42);
        Attach(vm, cs);
        vm.ClearRois();
        vm.RoiBackgroundWidthChannels = 5;
        vm.AutoFindPeaks();
        var detected = vm.Rois.Single();
        Near(detected.NetCounts, 10000, "Empirical search lost coarse-bin Cs-137 counts");
        Require(detected.LeftBackgroundEndChannel - detected.LeftBackgroundStartChannel + 1 == 5,
            "Empirical search ignored the selected background width");
        var detectedBounds = Bounds(detected);
        vm.RecalculateRois();
        Require(Bounds(detected) == detectedBounds && !detected.SnapToValleys, "Empirical ROI moved on recalculation");
        foreach (int responseSeed in new[] { 42, 1337, 2026 })
            Require(Peak(detector, "Cs-137", 661.657, 2048, 10000, responseSeed).AutoFindPeaks()
                .Any(r => r.HasDetectedPeak && Math.Abs(r.CentroidEnergyKeV - 661.657) < 2),
                "Fractional empirical centroids rejected a strong narrow peak");

        // Non-integral energy limits must include their outward-rounded channels.
        var manual = cs.CalculateRoiByEnergy(660.1, 662.2);
        Require(manual.LowerChannel == (int)Math.Floor(660.1 / cs.KeVPerChannel) &&
                manual.UpperChannel == (int)Math.Ceiling(662.2 / cs.KeVPerChannel), "Energy limits rounded inward");

        // Preserve the original independent-Poisson formula for complete equal bands.
        var flat = Simple(Enumerable.Repeat(10L, 100).ToArray());
        for (int i = 40; i <= 59; i++) flat.SmearedCounts[i] += 50;
        var symmetric = flat.CalculateRoi(40, 59, 3);
        Near(symmetric.NetCounts, 1000, "Symmetric net area changed");
        Near(symmetric.NetCountsUncertainty * symmetric.NetCountsUncertainty, 1200 + 2000.0 / 3, "Symmetric variance changed");

        // Unequal sidebands must interpolate using their actual centers on a slope.
        var slope = Simple(Enumerable.Range(0, 100).Select(i => (long)(10 + 2 * i)).ToArray());
        var unequal = slope.CalculateRoi(1, 10, 5);
        Near(unequal.NetCounts, 0, "Truncated sideband biased a linear continuum");
        double leftWeight = 10 * (13 - 5.5) / 13;
        double rightWeight = 10 - leftWeight;
        Near(unequal.NetCountsUncertainty * unequal.NetCountsUncertainty,
            unequal.GrossCounts + leftWeight * leftWeight * 10 + rightWeight * rightWeight * 36 / 5,
            "Truncated sideband variance");

        // At either spectrum edge use the independent opposite band, never a peak bin.
        foreach (var (lo, hi) in new[] { (0, 19), (80, 99) })
        {
            var edge = flat.CalculateRoi(lo, hi, 3);
            Near(edge.NetCounts, 0, "One-sided constant continuum");
            Near(edge.NetCountsUncertainty * edge.NetCountsUncertainty, 200 + 4000.0 / 3, "One-sided variance");
            Require(edge.BackgroundStatus.StartsWith("One-sided"), "Missing sideband was not reported");
        }
        var full = flat.CalculateRoi(0, 99);
        Require(full.BackgroundStatus.StartsWith("Background unavailable"), "Missing background was silently accepted");
        Console.WriteLine("PASS empirical search, outward bounds, equal/unequal sidebands, linear continuum, and spectrum-edge uncertainties.");

        // Exercise the real plot and controls, including zero-valued backgrounds.
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        var window = new MainWindow();
        var uiVm = (MainViewModel)window.DataContext!;
        Attach(uiVm, cs);
        uiVm.SelectedRoi = uiVm.Rois.Single(r => r.LowerEnergyKeV <= 661.657 && r.UpperEnergyKeV >= 661.657);
        typeof(MainWindow).GetMethod("RenderSpectrum", PrivateInstance)!.Invoke(window, null);
        var plot = window.FindControl<ScottPlot.Avalonia.AvaPlot>("PlotControl")!.Plot;
        var spans = plot.PlottableList.OfType<HorizontalSpan>().ToArray();
        int expectedSpans = uiVm.Rois.Sum(r => 1 + (r.LeftBackgroundStartChannel >= 0 ? 1 : 0)
            + (r.RightBackgroundStartChannel >= 0 ? 1 : 0));
        Require(spans.Length == expectedSpans, "Each ROI must show its peak band and every available background band");
        Require(window.FindControl<NumericUpDown>("RoiBackgroundWidthInput") == null,
            "Background width must be available only in Acquisition & MCA settings");
        var setup = new ExperimentSetupDialog(uiVm, SetupSection.Acquisition);
        var control = setup.FindControl<NumericUpDown>("RoiBackgroundWidthInput")!;
        var beforeWidth = Bounds(uiVm.SelectedRoi);
        var beforeSpectrum = uiVm.CurrentSpectrum;
        control.Value = 5;
        Dispatcher.UIThread.RunJobs();
        Require(setup.SelectedSection == SetupSection.Acquisition && setup.WorkingViewModel.RoiBackgroundWidthChannels == 5,
            "Acquisition settings did not bind the background width");
        Require(uiVm.RoiBackgroundWidthChannels == 3, "Background width leaked out of the settings working copy");
        Require(!setup.WorkingViewModel.CreateConfigurationSnapshot().HasSpectrumAffectingChanges(uiVm.CreateConfigurationSnapshot()),
            "An ROI-analysis setting must not invalidate acquired spectrum counts");
        typeof(ExperimentSetupDialog).GetMethod("OnSaveClicked", PrivateInstance)!.Invoke(setup, new object?[] { setup, new RoutedEventArgs() });
        Require(setup.IsCommitted && uiVm.RoiBackgroundWidthChannels == 5, "Saving settings did not update the analysis");
        Require(ReferenceEquals(uiVm.CurrentSpectrum, beforeSpectrum), "Saving background width discarded the acquired spectrum");
        Require(uiVm.SelectedRoi.UpperChannel == beforeWidth.Upper && uiVm.SelectedRoi.LowerChannel == beforeWidth.Lower,
            "Changing background width moved the peak window");
        Require(uiVm.SelectedRoi.LeftBackgroundEndChannel - uiVm.SelectedRoi.LeftBackgroundStartChannel + 1 == 5,
            "Background width control did not resize the displayed bands");
        var cancelledSetup = new ExperimentSetupDialog(uiVm, SetupSection.Acquisition);
        cancelledSetup.FindControl<NumericUpDown>("RoiBackgroundWidthInput")!.Value = 9;
        Dispatcher.UIThread.RunJobs();
        typeof(ExperimentSetupDialog).GetMethod("OnCancelClicked", PrivateInstance)!.Invoke(cancelledSetup,
            new object?[] { cancelledSetup, new RoutedEventArgs() });
        Require(uiVm.RoiBackgroundWidthChannels == 5, "Cancel changed the background width");
        uiVm.ShowRoiWindows = false;
        Require(plot.PlottableList.OfType<HorizontalSpan>().All(s => !s.IsVisible), "ROI toggle left background bands visible");
        uiVm.ShowRoiWindows = true;
        var report = uiVm.GenerateRoiReportCsv();
        Require(report.Contains("LeftBackgroundStartChannel") && report.Contains("BackgroundGapChannels"), "CSV omits background placement");
        plot.Axes.SetLimits(650, 675, 0, 11000);
        plot.SavePng(Path.Combine(AppContext.BaseDirectory, "hpge-auto-roi.png"), 1200, 420);
        var pane = window.FindControl<Border>("McaBottomPane")!;
        pane.Measure(new Size(1600, 400));
        pane.Arrange(new Rect(0, 0, 1600, 400));
        Dispatcher.UIThread.RunJobs();
        using (var bitmap = new RenderTargetBitmap(new PixelSize(1600, 400), new Vector(96, 96)))
        {
            bitmap.Render(pane);
            bitmap.Save(Path.Combine(AppContext.BaseDirectory, "roi-controls.png"));
        }
        SpectrumPresentationChecks.Run(window);
        window.Close();
        Console.WriteLine("PASS background bands, Acquisition-only width control, Save/Cancel isolation, spectrum preservation, and CSV export.");
    }

    private static McaSpectrum Peak(DetectorPreset detector, string source, double energy, int channels, int counts, int seed)
    {
        var raw = new long[channels];
        // Match native deposition binning rather than centering peaks on a convenient bin.
        raw[(int)(energy / (3000.0 / channels))] = counts;
        return new McaSpectrum(new SimulationResult {
            Metadata = new SpectrumMetadata { Channels = channels, MaxEnergyKeV = 3000, TotalEvents = counts, ScoredEvents = counts, Source = source },
            EdepRaw = raw
        }, detector.CoeffA, detector.CoeffB, detector.CoeffC, nuclide: RadionuclideLibrary.GetById(source), samplingSeed: seed);
    }

    private static McaSpectrum Simple(long[] counts) => new(new SimulationResult {
        Metadata = new SpectrumMetadata { Channels = counts.Length, MaxEnergyKeV = counts.Length }, EdepRaw = counts,
        EdepSmeared = counts
    }, 0.001, 0, 0, nuclide: new NuclideDefinition());

    private static void Attach(MainViewModel vm, McaSpectrum spectrum)
    {
        vm.SelectedNuclide = spectrum.Nuclide!;
        vm.ActiveNuclides.Clear();
        foreach (var item in spectrum.NuclideMixture ?? new List<SourceNuclideItem> { new(spectrum.Nuclide!) })
            vm.ActiveNuclides.Add(new SourceNuclideItem(item.Nuclide));
        typeof(MainViewModel).GetField("_currentSpectrum", PrivateInstance)!.SetValue(vm, spectrum);
        vm.RefreshExpectedEmissionLines();
        vm.SeedRoisFromExpectedLines(false);
    }

    private static (int Lower, int Upper, int LeftStart, int LeftEnd, int RightStart, int RightEnd) Bounds(RoiRecord roi) =>
        (roi.LowerChannel, roi.UpperChannel, roi.LeftBackgroundStartChannel, roi.LeftBackgroundEndChannel,
            roi.RightBackgroundStartChannel, roi.RightBackgroundEndChannel);

    private static void Near(double actual, double expected, string message) =>
        Require(Math.Abs(actual - expected) <= 1e-7 * Math.Max(1, Math.Abs(expected)), $"{message}: {actual} != {expected}");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
