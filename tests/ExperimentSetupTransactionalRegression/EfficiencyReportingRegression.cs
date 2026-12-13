using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using Microsoft.VisualBasic.FileIO;

namespace ExperimentSetupTransactionalRegression;

internal static class EfficiencyReportingRegression
{
    internal static void Run()
    {
        var vm = new MainViewModel();
        vm.SelectedPresetIndex = vm.DetectorPresets.ToList().FindIndex(p => p.Topology == "coaxial");
        vm.SelectedAddNuclideIndex = vm.Nuclides.ToList().FindIndex(n => n.Id == RadionuclideLibrary.GetById("Cs-137")!.Id);
        vm.AddSelectedNuclideToCocktail();
        var configuration = vm.CreateSimulationConfig();
        var metadata = new SpectrumMetadata { Channels = 3000, MaxEnergyKeV = 3000, KeVPerChannel = 1,
            TotalEvents = 20000, ScoredEvents = 500 };
        foreach (var source in configuration.NuclideMixture) metadata.PrimaryNuclideHistories[source.Nuclide.Name] = 10000;
        var counts = new long[3000];
        counts[662] = 100; counts[1173] = 400;
        var spectrum = new McaSpectrum(new SimulationResult { Metadata = metadata, EdepRaw = counts },
            configuration.ResolutionCoeffA, configuration.ResolutionCoeffB, configuration.ResolutionCoeffC,
            nuclideMixture: configuration.NuclideMixture);
        typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(vm, spectrum);
        RoiRecord Roi(double low, double high, double net, double sigma)
        {
            var roi = new RoiRecord { Id = vm.Rois.Count + 1, Label = "Test ROI", LowerEnergyKeV = low, UpperEnergyKeV = high,
                CentroidEnergyKeV = (low + high) / 2, NetCounts = net, NetCountsUncertainty = sigma, NetCPS = net / spectrum.LiveTimeSeconds };
            spectrum.EvaluateRoiFepe(roi);
            vm.Rois.Add(roi);
            return roi;
        }
        var apparent = Roi(658, 665, 100, 10);
        apparent.Label = "Cs-137, \"check\"\nmanual ROI";
        var isolated = Roi(1170, 1177, 400, 20);
        var multiplet = Roi(650, 1340, 500, 30);
        var continuum = Roi(400, 450, 20, 8);
        var xray = Roi(30, 36, 10, 4);
        Require(apparent.Efficiency.Kind == EfficiencyKind.Apparent && apparent.EfficiencyKindDisplay == "Apparent",
            "Single identified gamma with an escape overlap must report apparent efficiency");
        Near(apparent.EfficiencyPercent, 100.0 / (10000 * .851) * 100, "Apparent photon denominator");
        Near(apparent.EfficiencyUncertaintyPercent, 10.0 / (10000 * .851) * 100, "Counting-only apparent uncertainty");
        Require(apparent.EfficiencyDetails.Contains("Co-60") && apparent.EfficiencyDetails.Contains("662.") &&
            apparent.EfficiencyDetails.Contains("possible", StringComparison.OrdinalIgnoreCase) &&
            apparent.EfficiencyDetails.Contains(EfficiencyAssessment.UncertaintyNote), "Apparent interpretation must explain overlap and uncertainty limits");
        Require(!apparent.HasFepe && apparent.FepeDisplay == "—", "An apparent ratio must never populate legacy FEPE-only fields");
        Require(isolated.Efficiency.Kind == EfficiencyKind.Fepe && isolated.EfficiencyPercent.HasValue &&
            isolated.EfficiencyStatusDisplay.Contains("No known peak overlap"), "Isolated gamma must retain FEPE");
        Require(isolated.Efficiency.PotentialSumming && isolated.EfficiencyStatusDisplay.Contains("Summing possible"),
            "Known cascade/sum emissions must carry a summing advisory");
        foreach (var unavailable in new[] { multiplet, continuum, xray })
            Require(unavailable.Efficiency.Kind == EfficiencyKind.Unavailable && unavailable.EfficiencyPercent == null &&
                unavailable.EfficiencyDisplay == "—" && unavailable.NetCounts > 0,
                "Multiplets and unnormalized regions must retain net counts without an arbitrary efficiency");
        Require(multiplet.EfficiencyStatusDisplay.Contains("Multiple gamma"), "Multiplet status must be explicit");
        var unacquired = new RoiRecord();
        Require(unacquired.EfficiencyStatusDisplay == "Awaiting acquisition" && unacquired.EfficiencyPercent == null,
            "Unacquired ROI must not manufacture efficiency");

        apparent.NetCountsUncertainty = 30;
        apparent.IsManual = true;
        Require(apparent.EfficiencyStatusDisplay.Contains("Low statistics") && apparent.EfficiencyStatusDisplay.Contains("Manual bounds"),
            "Statistical precision and manually chosen bounds must remain visible");
        var copied = new RoiRecord();
        copied.CopyFrom(apparent);
        Require(copied.Efficiency == apparent.Efficiency && copied.EfficiencyStatusDisplay == apparent.EfficiencyStatusDisplay,
            "ROI recalculation/copy must preserve efficiency interpretation");

        vm.RefreshExpectedEmissionLines();
        vm.UpdateExpectedLinesMatchingRois();
        var cs = vm.ExpectedEmissionLines.Single(l => l.NuclideId == RadionuclideLibrary.GetById("Cs-137")!.Id && Math.Abs(l.EnergyKeV - 661.657) < .05);
        Require(cs.Efficiency.Kind == EfficiencyKind.Apparent && ReferenceEquals(cs.MatchingRoi, apparent),
            "Expected-line table must share the ROI interpretation");
        Near(cs.EfficiencyPercent, apparent.EfficiencyPercent!.Value, "Expected-line/ROI apparent efficiency agreement");
        bool notified = false;
        cs.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ExpectedEmissionLineItem.EfficiencyDisplay)) notified = true; };
        cs.EmittedPhotons *= 2;
        Near(cs.EfficiencyPercent, apparent.EfficiencyPercent!.Value / 2, "Live expected-line normalization update");
        Require(notified, "Derived efficiency cells must notify during live acquisition");
        vm.UpdateExpectedEmissionLineCounts();

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var roiRows = Csv(vm.GenerateRoiReportCsv());
            var lineRows = Csv(vm.GenerateExpectedLinesReportCsv());
            var exported = roiRows.Single(r => r["Label"] == apparent.Label);
            Require(exported["EfficiencyType"] == "Apparent" && exported["FEPE_Pct"] == "" && exported["ApparentEfficiency_Pct"] != "",
                "CSV must separate apparent values from FEPE-only columns");
            Near(double.Parse(exported["Efficiency_Pct"], CultureInfo.InvariantCulture), apparent.EfficiencyPercent!.Value, "Invariant CSV number", .0001);
            Require(exported["EfficiencyStatus"].Contains("Low statistics") && exported["EfficiencyDetails"].Contains("662.") &&
                exported["EfficiencyUncertaintyNote"] == EfficiencyAssessment.UncertaintyNote, "CSV must retain complete interpretation and notes");
            var line = lineRows.Single(r => r["Nuclide"] == cs.NuclideName && r["Energy_keV"] == "661.66");
            Require(line["EfficiencyType"] == "Apparent" && line["FEPE_Pct"] == "" && line["EfficiencyDetails"].Contains("single-escape"),
                "Expected-line CSV must carry the same apparent interpretation");
            Require(roiRows.Where(r => r["EfficiencyType"] == "Unavailable").All(r => r["Efficiency_Pct"] == ""),
                "Unavailable efficiencies must export as empty values");
            var clean = roiRows.Single(r => r["ID"] == isolated.Id.ToString(CultureInfo.InvariantCulture));
            Require(clean["EfficiencyType"] == "FEPE" && clean["FEPE_Pct"] != "" && clean["ApparentEfficiency_Pct"] == "",
                "Isolated FEPE export must retain its original meaning");
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }

        // Explicit zero native histories must not be replaced by an activity-weight estimate.
        string csName = RadionuclideLibrary.GetById("Cs-137")!.Name;
        string coName = RadionuclideLibrary.GetById("Co-60")!.Name;
        metadata.PrimaryNuclideHistories[csName] = 0;
        metadata.PrimaryNuclideHistories[coName] = 20000;
        spectrum.EvaluateRoiFepe(apparent);
        vm.UpdateExpectedEmissionLineCounts();
        Require(apparent.EfficiencyPercent == null && cs.EfficiencyPercent == null && cs.EmittedPhotons == 0 &&
            cs.HasAcquisition && cs.PhotonTallyDisplay == "0" && cs.EfficiencyStatusDisplay.Contains("No emitted photons"),
            "Explicit zero photon histories must remain unavailable, distinct from no acquisition");
        metadata.PrimaryNuclideHistories[csName] = metadata.PrimaryNuclideHistories[coName] = 10000;
        spectrum.EvaluateRoiFepe(apparent);
        vm.UpdateExpectedEmissionLineCounts();

        CheckTables(vm);
        Console.WriteLine("Passed FEPE/apparent/unavailable classification, quality notes, live updates, copy, quoted/invariant CSV and scrollable table rendering.");
    }

    private static List<Dictionary<string, string>> Csv(string text)
    {
        using var parser = new TextFieldParser(new StringReader(text)) { HasFieldsEnclosedInQuotes = true, CommentTokens = new[] { "#" } };
        parser.SetDelimiters(",");
        var header = parser.ReadFields()!;
        var rows = new List<Dictionary<string, string>>();
        while (!parser.EndOfData)
        {
            var values = parser.ReadFields()!;
            Require(values.Length == header.Length, "CSV row/header lengths diverged after quoted multiline details");
            rows.Add(header.Select((name, i) => (name, values[i])).ToDictionary(x => x.name, x => x.Item2));
        }
        return rows;
    }

    private static void CheckTables(MainViewModel vm)
    {
        var window = new MainWindow { DataContext = vm };
        var pane = window.FindControl<Border>("McaBottomPane")!;
        var tabs = window.FindControl<TabControl>("McaBottomTabControl")!;
        var sampleRoi = vm.Rois.First();
        string originalRoiLabel = sampleRoi.Label;
        var sampleLine = vm.ExpectedEmissionLines.First();
        string originalLineLabel = sampleLine.Label;
        string longPeakLabel = "Cs-137 photopeak region with a long descriptive name and potential contributions from neighboring gamma lines";
        string longLineLabel = "Characteristic X-ray emission with a long description that should remain readable without resizing a column";
        sampleRoi.Label = longPeakLabel;
        sampleRoi.NotifyAllPropertiesChanged();
        sampleLine.Label = longLineLabel;
        // A real, offscreen visual root is required for ScrollViewer's attachment
        // bindings. Do not open the main window or start its engine warm-up.
        ((Panel)pane.Parent!).Children.Remove(pane);
        pane.DataContext = vm;
        var host = new Window { Content = pane, Width = 1600, Height = 400,
            ShowActivated = false, ShowInTaskbar = false, SystemDecorations = SystemDecorations.None,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-32000, -32000) };
        host.Show();
        string artifacts = Path.Combine(AppContext.BaseDirectory, "viewport-artifacts");
        Directory.CreateDirectory(artifacts);
        var peakTools = window.FindControl<Button>("PeakToolsButton")!;
        var export = window.FindControl<Button>("SpectrumExportButton")!;
        try
        {
            for (int index = 0; index < 2; index++)
            {
                tabs.SelectedIndex = index;
                var header = window.FindControl<Grid>(index == 0 ? "RoiHeaderGrid" : "ExpectedHeaderGrid")!;
                Render(1600, $"efficiency-table-{index}-wide.png");
                CheckExportMenu(vm);
                if (index == 0) CheckPeakTools(vm);
                var realizedRows = pane.GetVisualDescendants().OfType<Grid>()
                    .Where(g => g.Classes.Contains("spectrum-table-row")).ToArray();
                Require(header.ColumnDefinitions.Any(c => c.Width.Value == 0), "Compact must hide secondary fields");
                Require(realizedRows.Length > 0 && realizedRows.All(g => g.ColumnDefinitions.Count == header.ColumnDefinitions.Count &&
                    Enumerable.Range(0, g.ColumnDefinitions.Count).All(i => g.ColumnDefinitions[i].Width == header.ColumnDefinitions[i].Width)),
                    "Headers and table rows must retain matching column widths");
                string longLabel = index == 0 ? longPeakLabel : longLineLabel;
                var wrappedLabel = pane.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == longLabel);
                Require(wrappedLabel.Bounds.Height > 25 && wrappedLabel.TextTrimming == Avalonia.Media.TextTrimming.None &&
                    ((Control)wrappedLabel.Parent!).Bounds.Height >= wrappedLabel.Bounds.Height,
                    "Long descriptions must expand their row without truncation");
                Require(ToolTip.GetTip(wrappedLabel) as string == longLabel, "Full-text tooltips must remain available");
                Require(!pane.GetVisualDescendants().Any(c => c is Control control && control.Classes.Contains("column-resize-handle")),
                    "Resize handles must not appear in the simplified tables");
                if (!pane.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Apparent"))
                {
                    // Wrapped descriptions may move the photopeak below the viewport.
                    var list = window.FindControl<ListBox>(index == 0 ? "RoiResultsList" : "ExpectedResultsList")!;
                    list.ScrollIntoView(index == 0
                        ? vm.Rois.First(r => r.EfficiencyKindDisplay == "Apparent")
                        : vm.ExpectedEmissionLines.First(l => l.EfficiencyKindDisplay == "Apparent"));
                    Dispatcher.UIThread.RunJobs();
                }
                Require(pane.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Apparent"), "Apparent badge must remain reachable in both tables");
                window.SetColumns(true);
                Render(1100, null);
                var scroll = window.FindControl<ScrollViewer>(index == 0 ? "RoiResultsScroll" : "ExpectedResultsScroll")!;
                Require(scroll.Extent.Width > scroll.Viewport.Width, "Narrow tables must allow shared header/row horizontal scrolling");
                scroll.Offset = new Vector(scroll.Extent.Width - scroll.Viewport.Width, 0);
                Render(1100, $"efficiency-table-{index}-status.png");
                Require(header.ColumnDefinitions.All(c => c.Width.Value > 0) &&
                    pane.GetVisualDescendants().OfType<Grid>().Where(g => g.Classes.Contains("spectrum-table-row"))
                    .All(g => g.ColumnDefinitions.Select(c => c.Width).SequenceEqual(header.ColumnDefinitions.Select(c => c.Width))),
                    "Analysis must restore every column on headers and virtualized rows");
                window.SetColumns(false);
            }

            tabs.SelectedIndex = 0;
            var emptyVm = new MainViewModel();
            pane.DataContext = emptyVm;
            Render(1100, null);
            CheckPeakTools(emptyVm);
            CheckExportMenu(emptyVm);
        }
        finally
        {
            sampleRoi.Label = originalRoiLabel;
            sampleRoi.NotifyAllPropertiesChanged();
            sampleLine.Label = originalLineLabel;
            host.Close();
            window.Close();
        }

        void CheckPeakTools(MainViewModel viewModel) => CheckMenu(peakTools,
            ("Analyze expected lines", viewModel.HasExpectedLines), ("Find peaks in spectrum", viewModel.HasSpectrum),
            ("Clear ROIs…", viewModel.HasRois));

        void CheckExportMenu(MainViewModel viewModel) => CheckMenu(export,
            ("Spectrum CSV", viewModel.HasSpectrum), ("Spectrum JSON", viewModel.HasSpectrum), ("Plot PNG", viewModel.HasSpectrum),
            ("ROI Report CSV", viewModel.HasSpectrum && viewModel.HasRois), ("Expected Lines CSV", viewModel.HasExpectedLines));

        static void CheckMenu(Button button, params (string Header, bool IsEnabled)[] expected)
        {
            var menu = (MenuFlyout)button.Flyout!;
            menu.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var actual = menu.Items.OfType<MenuItem>().Select(item =>
                (((string)item.Header!).Split(" · ")[0], item.IsEnabled));
            Require(menu.IsOpen && actual.SequenceEqual(expected), $"{button.Content} menu items or enabled states are incorrect");
            menu.Hide();
        }
        void Render(int width, string? name)
        {
            host.Width = width;
            Dispatcher.UIThread.RunJobs();
            pane.Measure(new Size(width, 400));
            pane.Arrange(new Rect(0, 0, width, 400));
            Dispatcher.UIThread.RunJobs();
            if (name == null) return;
            using var image = new RenderTargetBitmap(new PixelSize(width, 400), new Vector(96, 96));
            image.Render(pane);
            image.Save(Path.Combine(artifacts, name));
        }
    }

    private static void Near(double? actual, double expected, string message, double tolerance = 1e-9)
        => Require(actual.HasValue && Math.Abs(actual.Value - expected) < tolerance, message + $": {actual} != {expected}");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
