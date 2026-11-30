using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using ScottPlot.Plottables;

internal static class SpectrumPresentationChecks
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    public static void Run(MainWindow window)
    {
        var vm = (MainViewModel)window.DataContext!;
        var detector = MainViewModel.Presets.Single(p => p.Id == "hpge-bulletized");
        const int channels = 2048;
        const double delta = 3000.0 / channels;
        double[] energies = { 59.54, 661.66, 1173.23, 1332.49, 2505.72 };
        var raw = new long[channels];
        foreach (double energy in energies) raw[(int)(energy / delta)] = energy > 2000 ? 1000 : 10000;
        var mixture = new[] { "Am-241", "Cs-137", "Co-60" }
            .Select(id => new SourceNuclideItem(RadionuclideLibrary.GetById(id))).ToList();
        var spectrum = new McaSpectrum(new SimulationResult {
            Metadata = new SpectrumMetadata { Channels = channels, MaxEnergyKeV = 3000, TotalEvents = 100000, ScoredEvents = raw.Sum() },
            EdepRaw = raw
        }, detector.CoeffA, detector.CoeffB, detector.CoeffC, nuclide: mixture[0].Nuclide, nuclideMixture: mixture);
        // A descending low-energy continuum produces a highly positive grouped area
        // with a one-sided baseline, but has no local peak-shaped excess.
        for (int i = 0; i < channels; i++) spectrum.SmearedCounts[i] += Math.Max(500, 10000 - 200 * i);
        vm.ActiveNuclides.Clear();
        foreach (var item in mixture) vm.ActiveNuclides.Add(item);
        typeof(MainViewModel).GetField("_currentSpectrum", PrivateInstance)!.SetValue(vm, spectrum);
        vm.RefreshExpectedEmissionLines();
        vm.SeedRoisFromExpectedLines(false);
        var low = vm.Rois.Single(r => r.UpperEnergyKeV < 50);
        Require(low.IsGroupedLibraryRegion && low.LibraryLineEnergies.Length > 5, "Overlapping low-energy windows were not grouped");
        Require(low.NetCounts > 3 * low.NetCountsUncertainty, "The sloping-continuum false-peak test is not significant enough");
        Require(!low.HasDetectedPeak && low.PeakStatusDisplay == "Expected region", "A sloping continuum was called a detected peak");
        Require(low.CentroidDisplay == "—" && low.FwhmDisplay == "—" && !low.Efficiency.CanCalculate,
            "An unverified library group has invented peak parameters or efficiency");
        Require(vm.Rois.Count == 6 && vm.Rois.Count(r => r.HasDetectedPeak) == 5 && vm.RoiSummaryBadge == "6 ROIs (5 detected)",
            "The header counts expected windows as peaks");
        foreach (double energy in energies)
            Require(vm.Rois.Single(r => r.LowerEnergyKeV <= energy && energy <= r.UpperEnergyKeV).HasDetectedPeak,
                "A major measured gamma/sum peak was not detected");
        var lowLines = vm.ExpectedEmissionLines.Where(l => l.EnergyKeV < 45).ToArray();
        Require(lowLines.Length > 5 && lowLines.All(l => l.HasMatchingRoi && l.DetectedNetCounts == null),
            "The library lost expected lines or repeats a group's counts as individual peak areas");
        Require(lowLines.All(l => l.EfficiencyStatusDisplay.Contains("not detected")), "Expected lines are mislabeled as detections");
        Require(vm.ExpectedEmissionLines.Count(l => l.HasDetectedPeak) == 5 && vm.ExpectedLinesSummaryBadge.Contains("5 detected"),
            "Expected library badge treats matching a library window as a peak detection");
        Require(vm.GenerateRoiReportCsv().Contains("PeakStatus,HasDetectedPeak,LibraryLineCount"), "CSV omits detection/grouping state");

        // Acquisition may establish a real line later without recreating overlapping ROIs.
        spectrum.SmearedCounts[(int)(17.81 / delta)] += 10000;
        vm.RecalculateRois();
        Require(low.HasDetectedPeak && low.IsLibraryLineDetected(17.81) && !low.IsLibraryLineDetected(26.34),
            "Live peak classification does not distinguish the detected line within a group");
        Require(vm.Rois.Count == 6 && low.IsGroupedLibraryRegion, "Live detection split a grouped region back into duplicate windows");
        Require(vm.ExpectedEmissionLines.First(l => Math.Abs(l.EnergyKeV - 17.81) < .05).DetectedNetCounts == null,
            "A group total was assigned to one detected constituent line");
        spectrum.SmearedCounts[(int)(17.81 / delta)] -= 10000;
        vm.RecalculateRois();
        Require(!low.HasDetectedPeak && vm.RoiSummaryBadge == "6 ROIs (5 detected)", "Live classification retained stale peak evidence");

        vm.RoiStartEnergyKeV = 200;
        vm.RoiEndEnergyKeV = 210;
        vm.AddManualRoi();
        var manual = vm.Rois.Single(r => r.IsManual);
        vm.SeedRoisFromExpectedLines();
        Require(vm.Rois.Contains(manual) && manual.PeakStatusDisplay == "Manual ROI", "Grouping replaced a user-selected ROI");
        Console.WriteLine("PASS expected/detected classification, low-energy grouping, sloping-continuum rejection, per-line library counts, CSV, manual preservation and live updates.");

        vm.SelectedRoi = manual;
        vm.RoiStartEnergyKeV = 300;
        vm.RoiEndEnergyKeV = 310;
        int roiCount = vm.Rois.Count;
        var draftInput = window.FindControl<TextBox>("NewRoiStartInput")!;
        draftInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Require(vm.Rois.Count == roiCount + 1 && vm.Rois.Any(r => r.IsManual && r.LowerEnergyKeV == 300 && r.UpperEnergyKeV == 310),
            "Enter in the toolbar did not add the draft ROI while another ROI was selected");
        Require(manual.LowerEnergyKeV == 200 && manual.UpperEnergyKeV == 210, "Enter in the toolbar modified the selected ROI");
        Console.WriteLine("PASS Enter adds the new ROI without modifying the selected row.");

        void Render() => typeof(MainWindow).GetMethod("RenderSpectrum", PrivateInstance)!.Invoke(window, null);
        Render();
        var plotControl = window.FindControl<ScottPlot.Avalonia.AvaPlot>("PlotControl")!;
        var plot = plotControl.Plot;
        foreach (bool continuous in new[] { false, true })
        {
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsContinuousAcquiring))!.SetValue(vm, continuous);
            vm.IsLogScale = false;
            Render();
            plot.Axes.SetLimits(100, 900, 0, 123456);
            vm.IsLogScale = true;
            var log = plot.Axes.GetLimits();
            Require(log.Left == 0 && log.Right == 3000 && log.Bottom == 0 && log.Top > 1 && log.Top < 10,
                "Lin-to-Log did not fit the transformed spectrum");
            plot.Axes.SetLimits(100, 900, 0, 0.5);
            vm.IsLogScale = false;
            var linear = plot.Axes.GetLimits();
            Require(linear.Left == 0 && linear.Right == 3000 && linear.Bottom == 0 && linear.Top > 1000,
                "Log-to-Lin retained logarithmic axis limits");
            if (continuous)
            {
                typeof(MainWindow).GetMethod("ZoomX", PrivateInstance)!.Invoke(window, new object[] { 1.25 });
                var beforeWheel = plot.Axes.GetLimits();
                plotControl.RaiseEvent(new PointerWheelEventArgs(plotControl, new Avalonia.Input.Pointer(1, PointerType.Mouse, true),
                    window, default, 0, new PointerPointProperties(), KeyModifiers.None, new Vector(0, 1)));
                var zoomed = plot.Axes.GetLimits();
                Require(zoomed.Right - zoomed.Left < 3000 && zoomed.Top < beforeWheel.Top,
                    "The energy zoom and count-axis wheel controls did not rescale the live plot");
                for (int i = 0; i < 3; i++)
                {
                    spectrum.SmearedCounts[(int)(661.66 / delta)] += 1000;
                    vm.RecalculateRois();
                    Render();
                    var live = plot.Axes.GetLimits();
                    Require(live.Left == zoomed.Left && live.Right == zoomed.Right && live.Bottom == 0 && live.Top == zoomed.Top,
                        "A live spectrum and ROI update reset the manually adjusted axis limits");
                }
            }
        }
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsContinuousAcquiring))!.SetValue(vm, false);
        Console.WriteLine("PASS Lin/Log auto-Fit in stopped and continuous modes, and manual X/Y scaling across live updates.");

        VerifyGaussianFitCenter(window);
    }

    private static void VerifyGaussianFitCenter(MainWindow window)
    {
        const int peakChannel = 121;
        var counts = new long[256];
        counts[peakChannel - 1] = counts[peakChannel + 1] = 1500;
        counts[peakChannel] = 10000;
        var spectrum = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata { Channels = counts.Length, MaxEnergyKeV = 256 },
            EdepRaw = counts,
            EdepSmeared = counts
        }, 0.001, 0, 0, nuclide: new NuclideDefinition());
        var roi = spectrum.CalculateRoi(peakChannel - 4, peakChannel + 4);
        var vm = (MainViewModel)window.DataContext!;
        typeof(MainViewModel).GetField("_currentSpectrum", PrivateInstance)!.SetValue(vm, spectrum);
        vm.Rois.Clear();
        vm.Rois.Add(roi);
        typeof(MainWindow).GetMethod("RenderSpectrum", PrivateInstance)!.Invoke(window, null);
        vm.ShowGaussianFits = true;

        var plot = window.FindControl<ScottPlot.Avalonia.AvaPlot>("PlotControl")!.Plot;
        var histogram = plot.PlottableList.OfType<Scatter>().Single(s => s.LegendText == "Broadened Spectrum (MC Sampled)");
        var bins = histogram.Data.GetScatterPoints();
        double binCenter = (bins[peakChannel].X + bins[peakChannel + 1].X) / 2;
        Require(roi.CentroidChannel == peakChannel, "Symmetric peak centroid must retain its channel index");
        Require(roi.CentroidEnergyKeV == binCenter && roi.FitMeanEnergyKeV == binCenter,
            $"A symmetric peak in channel {peakChannel} is centered at {binCenter} keV, got {roi.FitMeanEnergyKeV} keV");

        var fit = plot.PlottableList.OfType<Scatter>().Single(s => s.LegendText == $"{roi.Label} Gaussian Fit");
        Require(fit.IsVisible && fit.Data.GetScatterPoints().MaxBy(p => p.Y).X == binCenter,
            $"Gaussian fits must plot the apex at {binCenter} keV for a symmetric peak on a flat background");
        Console.WriteLine($"PASS Gaussian fit and ROI centroid at the {binCenter} keV histogram bin center.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
