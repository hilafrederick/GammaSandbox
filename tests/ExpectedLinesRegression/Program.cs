using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using ScottPlot.Plottables;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        var window = new MainWindow();
        var vm = (MainViewModel)window.DataContext!;
        var plot = window.FindControl<ScottPlot.Avalonia.AvaPlot>("PlotControl")!.Plot;
        void Invoke(string method) => typeof(MainWindow).GetMethod(method,
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
        void Render() => Invoke("RenderSpectrum");
        VerticalLine[] Lines() => plot.PlottableList.OfType<VerticalLine>().Where(l => l.ExcludeFromLegend).ToArray();
        void SetSpectrum(McaSpectrum? spectrum)
        {
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentSpectrum))!.SetValue(vm, spectrum);
            Render();
        }

        bool showGrid = vm.SpectrumColors.ShowGridlines;
        Require(plot.PlottableList.Count == 0 && plot.Grid.IsVisible == showGrid &&
            plot.Grid.XAxisStyle.IsVisible == showGrid && plot.Grid.YAxisStyle.IsVisible == showGrid,
            "Startup canvas must be empty with gridlines matching SpectrumColors.ShowGridlines");
        Require(vm.ExpectedEmissionLines.All(l => l.ExpectedDecays == 0 && l.EmittedPhotons == 0 && l.EmittedPhotonsDisplay == "—"),
            "Startup table must not show photons from requested histories");
        Require(vm.ExpectedEmissionLines.All(l => l.PhotonTallyDisplay == "—"), "No acquisition is distinct from a measured zero");
        vm.SeedRoisFromExpectedLines();
        Require(vm.HasRois && !vm.HasSpectrum && vm.GenerateRoiReportCsv() == "",
            "Seeded windows before acquisition are not a quantitative ROI report");
        var initialReport = vm.GenerateExpectedLinesReportCsv();
        Require(vm.HasExpectedLines && initialReport.Contains("# Total Decays / MC Events: 0") &&
            initialReport.Split('\n').Count(row => row.Length > 0 && char.IsDigit(row[0])) == vm.ExpectedEmissionLines.Count,
            "Expected lines must export before acquisition with zero histories and one row per line");
        vm.ClearRois();
        vm.ShowExpectedLines = false;
        vm.ShowExpectedLines = true;
        Require(plot.PlottableList.Count == 0, "Toggling expected lines before acquisition must leave the canvas clean");

        foreach (string source in new[] { "Co-60", "Eu-152" })
        {
            vm.SelectedNuclide = RadionuclideLibrary.GetById(source);
            vm.MaxEnergyKeV = 3000;
            McaSpectrum spectrum;
            if (args.Contains("--native"))
            {
                spectrum = new Geant4SimulationService().RunSimulationAsync(new SimulationConfig
                {
                    Source = source, Nuclide = vm.SelectedNuclide, TotalEvents = 10_000,
                    Channels = 4096, MaxEnergyKeV = 3000, Threads = 2, ActivityKBq = 37
                }).GetAwaiter().GetResult();
            }
            else
            {
                spectrum = MakeSpectrum(vm.SelectedNuclide, 10_000);
            }
            SetSpectrum(spectrum);
            Require(vm.ExpectedEmissionLines.Where(l => l.TransitionType == "Photopeak").All(l => l.EmittedPhotons > 0),
                $"{source}: acquired photons did not populate");
            Require(plot.PlottableList.OfType<Scatter>().Count() == 2, "Only raw and sampled spectra should be plotted");
            Require(plot.Grid.IsVisible == vm.SpectrumColors.ShowGridlines &&
                plot.Grid.XAxisStyle.IsVisible == vm.SpectrumColors.ShowGridlines &&
                plot.Grid.YAxisStyle.IsVisible == vm.SpectrumColors.ShowGridlines,
                "Acquisition altered coordinate gridlines unexpectedly");
            if (source == "Co-60")
            {
                Require(Lines().Count(l => l.Text == "1173.2" || l.Text == "1332.5") == 2,
                    "Both Co-60 labels must survive the unmeasured-width fallback");
            }

            Require(Lines().Length == vm.ExpectedEmissionLines.Count(l => l.EnergyKeV > 0),
                "Every expected emission line should have a chart marker");
            var minor = vm.ExpectedEmissionLines.FirstOrDefault(l => l.TransitionType == "X-Ray" || l.YieldPercent < 5);
            Require(Lines().All(l => !l.Text.Contains("keV") && !l.Text.Contains('\n')), "Expected labels must contain compact nominal energies only");
            if (minor != null)
            {
                Require(Lines().Single(l => l.X == minor.EnergyKeV).Text == "", "Minor lines should not have a full-view badge");
                vm.SelectedExpectedLine = minor;
                Require(Lines().Any(l => l.X == minor.EnergyKeV && l.LineWidth == 2.5f && l.Text.StartsWith(">")),
                    "Selecting a minor line must reveal a distinct marker badge");
                vm.RefreshExpectedEmissionLines();
                Require(vm.SelectedExpectedLine?.EnergyKeV == minor.EnergyKeV &&
                    vm.ExpectedEmissionLines.Contains(vm.SelectedExpectedLine), "Refreshing rows lost the selected line identity");
                vm.SelectedExpectedLine = null;
                plot.Axes.SetLimitsX(Math.Max(0, minor.EnergyKeV - 30), minor.EnergyKeV + 30);
                Invoke("RebuildExpectedLinePlottables");
                Require(Lines().Single(l => l.X == minor.EnergyKeV).Text.Length > 0, "Zooming in should reveal minor-line labels");
            }

            plot.Axes.SetLimits(0, 3000, 0, 100);
            Invoke("RebuildExpectedLinePlottables");
            plot.SavePng(Path.Combine(AppContext.BaseDirectory, source + ".png"), 1200, 400);
            var badges = Lines().Where(l => l.Text.Length > 0).ToArray();
            Require(badges.Select(l => l.LabelOffsetY).Distinct().Count() > 1, "Labels must use staggered heights");
            for (int i = 0; i < badges.Length; i++)
                for (int j = i + 1; j < badges.Length; j++)
                {
                    var a = badges[i].LabelLastRenderPixelRect;
                    var b = badges[j].LabelLastRenderPixelRect;
                    Require(!(a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top),
                        $"{source}: badges overlap at {badges[i].X} and {badges[j].X}");
                }
            if (source == "Eu-152")
            {
                var coincident = Enumerable.Range(1, 4).Select(n => new ExpectedEmissionLineItem
                {
                    Id = 500 + n, EnergyKeV = 2730, YieldPercent = n == 4 ? 0.01 : 80
                }).ToArray();
                foreach (var line in coincident) vm.ExpectedEmissionLines.Add(line);
                vm.SelectedExpectedLine = coincident[^1];
                var crowded = Lines().Where(l => l.X == 2730).ToArray();
                Require(crowded.Length == 4 && crowded.Count(l => l.Text.Length > 0) == 2 &&
                    crowded.Last().Text.StartsWith(">") && crowded.Last().LineWidth == 2.5 &&
                    plot.Legend.Alignment == ScottPlot.Alignment.UpperLeft, "Selected coincident line lost priority");
                vm.SelectedExpectedLine = null;
                foreach (var line in coincident) vm.ExpectedEmissionLines.Remove(line);
            }
            vm.ShowExpectedLines = false;
            Require(Lines().Length == 0, "Disabling expected lines must remove all expected markers");
            Require(vm.HasExpectedLines && vm.GenerateExpectedLinesReportCsv().Contains("Energy_keV,Label,Type,Yield_Pct"),
                "Hiding plot annotations must not disable the expected lines report");
            vm.ShowExpectedLines = true;
            SetSpectrum(null);
            Require(plot.PlottableList.Count == 0, "Clearing a spectrum left premature markers");
        }

        SetSpectrum(MakeSpectrum(vm.SelectedNuclide, 0));
        vm.UpdateExpectedEmissionLineCounts();
        Require(vm.ExpectedEmissionLines.All(l => l.ExpectedDecays == 0 && l.EmittedPhotons == 0 && l.EmittedPhotonsDisplay == "—"),
            "An empty spectrum must not emit photons");

        // Verify Geant4 isomer PrimaryNuclideHistories resolution in ExpectedEmissionLines (single and mixture)
        var in116m = RadionuclideLibrary.GetById("In116m");
        var co60 = RadionuclideLibrary.GetById("Co60");
        vm.SelectedNuclide = in116m;
        var inSpec = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata
            {
                Channels = 2048,
                MaxEnergyKeV = 2500,
                TotalEvents = 5000,
                Source = in116m.Name,
                PrimaryNuclideHistories = new() { ["In116[127.26700]"] = 4321 }
            },
            EdepRaw = new long[2048],
            EdepSmeared = new long[2048]
        }, 0, 0, 0, nuclide: in116m);
        SetSpectrum(inSpec);
        Require(vm.ExpectedEmissionLines.All(l => l.ExpectedDecays == 4321),
            "Single-isomer ExpectedEmissionLines did not resolve Geant4 In116[127.26700] key");
        Require(vm.ExpectedEmissionLines.First(l => Math.Abs(l.EnergyKeV - 1293.6) < 0.2).EmittedPhotons > 3600,
            "Single-isomer emitted photons did not scale with resolved PrimaryNuclideHistories");

        vm.ActiveNuclides.Clear();
        vm.ActiveNuclides.Add(new SourceNuclideItem(in116m, 50));
        vm.ActiveNuclides.Add(new SourceNuclideItem(co60, 50));
        var mixSpec = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata
            {
                Channels = 2048,
                MaxEnergyKeV = 3000,
                TotalEvents = 6000,
                PrimaryNuclideHistories = new() { ["In116[127.26700]"] = 2750, ["Co60"] = 3250 }
            },
            EdepRaw = new long[2048],
            EdepSmeared = new long[2048]
        }, 0, 0, 0, nuclideMixture: vm.ActiveNuclides.ToList());
        SetSpectrum(mixSpec);
        vm.UpdateExpectedEmissionLineCounts();
        Require(vm.ExpectedEmissionLines.Where(l => l.NuclideId == in116m.Id).All(l => l.ExpectedDecays == 2750),
            "Mixture ExpectedEmissionLines did not resolve Geant4 In116[127.26700] key");
        Require(vm.ExpectedEmissionLines.Where(l => l.NuclideId == co60.Id).All(l => l.ExpectedDecays == 3250),
            "Mixture ExpectedEmissionLines did not resolve Co60 key alongside isomer");

        Console.WriteLine("Passed startup/clear, Co-60 and Eu-152 acquisition, compact/staggered badges, selection, zoom, all-line visibility, isomer key tallies, and zero-history tallies.");
        window.Close();
    }

    private static McaSpectrum MakeSpectrum(NuclideDefinition nuclide, long histories) => new(new SimulationResult
    {
        Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 3000, TotalEvents = histories, Source = nuclide.Name },
        EdepRaw = new long[64], EdepSmeared = new long[64]
    }, 0, 0, 0, nuclide: nuclide);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
