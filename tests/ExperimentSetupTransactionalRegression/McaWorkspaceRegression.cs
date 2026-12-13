using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using ScottPlot.Avalonia;
using ScottPlot.Plottables;

namespace ExperimentSetupTransactionalRegression;

internal static class McaWorkspaceRegression
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void ClickItem(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Choose a new capture directory.");
            Directory.CreateDirectory(output);
        }
        foreach (var size in new[] { new Size(1200, 700), new Size(1400, 880) })
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        {
            var window = new MainWindow();
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = mode;
            T Get<T>(string name) where T : Control => window.FindControl<T>(name)!;
            T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var chart = Get<AvaPlot>("PlotControl");
            var plot = chart.Plot;
            var tabs = Get<TabControl>("McaBottomTabControl");
            var rois = Get<ListBox>("RoiResultsList");
            var expected = Get<ListBox>("ExpectedResultsList");
            var controls = Get<Grid>("McaTabGrid");
            var preset = Get<Button>("ColumnPresetButton");
            var peak = Get<ToggleButton>("SelectPeakButton");
            void Capture(string state, TopLevel? root = null)
            {
                Pump();
                root ??= window;
                root.UpdateLayout();
                var content = (Control)root.Content!;
                using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
                image.Render(content);
                if (output != null) image.Save(Path.Combine(output, $"{state}-{mode}-{size.Width}x{size.Height}.png"));
            }
            void Details(string state, string phrase)
            {
                var list = tabs.SelectedIndex == 0 ? rois : expected;
                list.ScrollIntoView(list.SelectedItem!);
                Pump();
                Check(list.ContainerFromIndex(list.SelectedIndex)!.Focus(), "Could not focus analysis row");
                GuiConsistencyRegression.Press(window, Key.Enter);
                var flyout = Field<Flyout>("_rowDetails");
                var text = Field<SelectableTextBlock>("_detailText");
                Check(flyout.IsOpen && text.Text!.Contains(phrase) && text.Text.Contains(EfficiencyAssessment.UncertaintyNote),
                    $"Keyboard details missing {phrase}. {text.Text}");
                Capture(state, TopLevel.GetTopLevel(text));
                var viewer = (ScrollViewer)flyout.Content!;
                Check(viewer.ScrollBarMaximum.X == 0, "Row details clipped horizontally");
                if (viewer.ScrollBarMaximum.Y > 0)
                {
                    text.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.PageDown });
                    Pump();
                    Check(viewer.Offset.Y > 0, "Long row details cannot scroll by keyboard");
                }
                flyout.Hide();
                Pump();
            }
            void PointAt(double energy)
            {
                var rect = plot.RenderManager.LastRender.DataRect;
                var limits = plot.Axes.GetLimits();
                Check(rect.Width > 0 && rect.Height > 0, "Plot failed to render");
                var local = new Point(rect.Left + rect.Width * (energy - limits.Left) / (limits.Right - limits.Left),
                    rect.Top + rect.Height / 2);
                var pointer = new Avalonia.Input.Pointer(1, PointerType.Mouse, true);
                chart.RaiseEvent(new PointerPressedEventArgs(chart, pointer, window, chart.TranslatePoint(local, window)!.Value, 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None, 1));
                Pump();
            }
            try
            {
                GuiBaselineCapture.ShowOffscreen(window, size);
                vm.BatchIncrementModeIndex = 1;
                vm.BatchIncrementValue = 1.25m;
                Capture("time");
                Check(Get<Button>("PlotAction").IsEffectivelyVisible && vm.AcquisitionSummary.Contains("1.25 s") &&
                    vm.AcquisitionSummary.Contains($"{vm.AcquisitionState.RequestedHistories:N0} histories"), vm.AcquisitionSummary);
                vm.BatchIncrementModeIndex = 0;
                vm.ActivityKBq = 0;
                Capture("blocked");
                Check(!Get<Button>("RunButton").IsEnabled && !Get<Button>("ContinuousButton").IsEnabled &&
                    Get<TextBlock>("PlotNoticeTitle").Text!.Contains("positive activity"), "Missing source blocker");
                var acquisition = Get<MenuItem>("AcquisitionMenu");
                Check(acquisition.Items.OfType<MenuItem>().Count(i => i.InputGesture?.Key is Key.F5 or Key.F6 && !i.IsEnabled) == 2,
                    "Blocked MCA menu actions still enabled");
                vm.ActivityKBq = 37;
                var paused = new PausedAcquisition(vm);
                vm.TotalEvents = 7000;
                Capture("paused");
                vm.IsRunning = true;
                vm.ProgressValue = 38;
                Capture("bounded");
                Check(Get<TextBlock>("WallTime").IsEffectivelyVisible && vm.AcquisitionSummary.Contains("uncommitted") &&
                    vm.AcquisitionSummary.Contains($"{30_000:N0} retained"), "Bounded timing");
                vm.IsRunning = false;
                paused.ExpectRetained("MCA presentation");
                vm.ClearSpectrum();
                vm.SelectedPresetIndex = vm.DetectorPresets.ToList().FindIndex(p => p.Topology == "coaxial");
                vm.SelectedAddNuclideIndex = vm.Nuclides.ToList().FindIndex(n => n.Id == RadionuclideLibrary.GetById("Cs-137")!.Id);
                vm.AddSelectedNuclideToCocktail();
                var config = vm.CreateSimulationConfig();
                var metadata = new SpectrumMetadata { Channels = 3000, MaxEnergyKeV = 3000, KeVPerChannel = 1,
                    TotalEvents = 20_000, ScoredEvents = 500 };
                foreach (var n in config.NuclideMixture) metadata.PrimaryNuclideHistories[n.Nuclide.Name] = 10_000;
                var raw = new long[3000];
                raw[662] = 100;
                raw[1173] = 400;
                var spectrum = new McaSpectrum(new SimulationResult { Metadata = metadata, EdepRaw = raw },
                    config.ResolutionCoeffA, config.ResolutionCoeffB, config.ResolutionCoeffC,
                    samplingSeed: 42, nuclideMixture: config.NuclideMixture);
                typeof(MainViewModel).GetProperty(nameof(vm.CurrentSpectrum))!.SetValue(vm, spectrum);
                vm.ClearRois();
                RoiRecord Add(double low, double high)
                {
                    vm.RoiStartEnergyKeV = low;
                    vm.RoiEndEnergyKeV = high;
                    Click(Get<Button>("AddRoiButton"));
                    return vm.Rois.Last();
                }
                var narrow = Add(658.025, 665.123456789);
                var isolated = Add(1170, 1177);
                var broad = Add(650, 1340);
                // The first live recalculation runs peak detection on newly added manual windows.
                Check(narrow.PeakStatusDisplay == "Manual ROI", "A new manual window should start unclassified");
                vm.RecalculateRois();
                Check(narrow.HasDetectedPeak && isolated.HasDetectedPeak, "Live peak classification missing");
                vm.ShowRawOverlay = vm.ShowExpectedLines = true;
                vm.SelectedRoi = isolated;
                Capture("overlap");
                Check(narrow.Efficiency.Kind == EfficiencyKind.Apparent && isolated.Efficiency.Kind == EfficiencyKind.Fepe &&
                    broad.Efficiency.Kind == EfficiencyKind.Unavailable, "Expected all three efficiency types");
                Check(Get<ScrollViewer>("RoiResultsScroll").ScrollBarMaximum.X == 0, "Compact ROI table overflow");
                PointAt(662);
                Check(vm.MarkerChannel == 662 && vm.SelectedRoi == isolated && vm.MarkerSeriesDisplay == "Broadened" &&
                    vm.MarkerCounts == spectrum.SmearedCounts[662], "Normal click or cursor source changed");
                vm.ShowBroadenedSpectrum = false;
                Check(vm.MarkerSeriesDisplay == "Raw" && vm.MarkerCounts == 100, "Raw-only cursor is stale");
                vm.ShowBroadenedSpectrum = true;
                peak.IsChecked = true;
                Click(peak);
                PointAt(662);
                var candidates = Field<Flyout>("_peakCandidates");
                var options = ((ScrollViewer)candidates.Content!).GetVisualDescendants().OfType<Button>().ToArray();
                Check(candidates.IsOpen && options.Length >= 3 && vm.SelectedRoi == isolated, "Overlapping windows were silently resolved");
                Capture("candidates", TopLevel.GetTopLevel(options[0]));
                candidates.Hide();
                Pump();
                Check(vm.SelectedRoi == isolated && chart.Focus(), "Dismissal changed selection");
                GuiConsistencyRegression.Press(window, Key.Enter);
                Check(candidates.IsOpen, "Keyboard reverse selection");
                Click(((ScrollViewer)candidates.Content!).GetVisualDescendants().OfType<Button>().First());
                Pump();
                Check(vm.SelectedRoi == narrow && peak.IsChecked == false && vm.SelectedExpectedLine?.MatchingRoi == narrow,
                    "Chosen window did not link its actual expected line");
                Details("apparent", "single-escape");
                vm.SelectedRoi = broad;
                Details("ambiguous", "Multiple gamma lines");
                vm.SelectedRoi = isolated;
                Details("fepe", "Normalization");
                tabs.SelectedIndex = 1;
                Pump();
                Details("line", "emitted photons");
                Check(Get<ScrollViewer>("ExpectedResultsScroll").ScrollBarMaximum.X == 0, "Compact line table overflow");
                var cs = vm.ExpectedEmissionLines.Single(l => Math.Abs(l.EnergyKeV - 661.657) < .1);
                vm.SelectedExpectedLine = cs;
                Pump();
                Check(vm.SelectedRoi == narrow && plot.PlottableList.OfType<VerticalLine>().Any(l => l.Text.StartsWith(">") &&
                    l.X == cs.EnergyKeV), "Expected selection did not identify the matching window and marker");
                Capture("linked");
                // The existing context action still zooms independently of a normal row selection.
                var row = expected.ContainerFromIndex(expected.SelectedIndex)!;
                var target = row.GetVisualDescendants().OfType<Border>().Single(b => b.ContextMenu != null);
                var context = target.ContextMenu!;
                context.Open(target);
                Pump();
                ClickItem(context.Items.OfType<MenuItem>().Single());
                context.Close();
                Check(plot.Axes.GetLimits().Left > 0 && plot.Axes.GetLimits().Left < cs.EnergyKeV &&
                    plot.Axes.GetLimits().Right > cs.EnergyKeV && plot.Axes.GetLimits().Right < 1000, "Line context zoom");
                chart.Focus();
                GuiConsistencyRegression.Press(window, Key.A);
                var snapshot = vm.CreateConfigurationSnapshot();
                string roiCsv = vm.GenerateRoiReportCsv(), linesCsv = vm.GenerateExpectedLinesReportCsv();
                var columns = (MenuFlyout)preset.Flyout!;
                columns.ShowAt(preset);
                Pump();
                ClickItem(columns.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Analysis")));
                columns.Hide();
                Pump();
                var scroll = Get<ScrollViewer>("ExpectedResultsScroll");
                Check(scroll.ScrollBarMaximum.X > 0, "Analysis columns inaccessible");
                scroll.Offset = new Vector(scroll.ScrollBarMaximum.X, 0);
                Capture("analysis");
                var top = controls.RowDefinitions[2].Height = new GridLength(2.5, GridUnitType.Star);
                var bottom = controls.RowDefinitions[4].Height = new GridLength(2.25, GridUnitType.Star);
                plot.Axes.SetLimits(580, 730, 0, 200);
                vm.IsContinuousAcquiring = true;
                var speed = Get<ComboBox>("PlaybackSpeedComboBox");
                Check(speed.Focus(), "Playback focus");
                for (int i = 0; i < 3; i++)
                {
                    vm.RecalculateRois();
                    vm.NotifyLiveAcquisitionProperties();
                    typeof(MainWindow).GetMethod("RenderSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
                    Pump();
                    Check(speed.IsKeyboardFocusWithin && plot.Axes.GetLimits().Left == 580 && plot.Axes.GetLimits().Top == 200 &&
                        vm.SelectedExpectedLine == cs && vm.SelectedRoi == narrow, "Streaming stole focus, zoom or selection");
                }
                Capture("streaming");
                Click(Get<Button>("CollapseBottomPaneButton"));
                window.Width = 1320;
                Capture("resized-1320");
                window.Width = size.Width;
                Capture("collapsed");
                Click(Get<Button>("RestoreAnalysisButton"));
                Capture("restored");
                var rowBounds = expected.GetVisualDescendants().OfType<ListBoxItem>().Where(item => item.IsEffectivelyVisible)
                    .Select(item => (item.DataContext, Y: item.TranslatePoint(default, expected)!.Value.Y, item.Bounds.Height))
                    .Where(b => b.Y + b.Height > 0 && b.Y < expected.Bounds.Height).OrderBy(b => b.Y).ToArray();
                Check(rowBounds.Length > 0 && rowBounds.Zip(rowBounds.Skip(1)).All(pair => pair.First.Y + pair.First.Height <= pair.Second.Y) &&
                    rowBounds.Any(b => b.DataContext == cs && b.Y >= -1 && b.Y + b.Height <= expected.Bounds.Height + 1),
                    "Restored rows clipped or overlapping. " + string.Join(", ", rowBounds.Select(b => $"{b.Y}/{b.Height}")));
                Check(controls.RowDefinitions[2].Height == top && controls.RowDefinitions[4].Height == bottom &&
                    tabs.SelectedIndex == 1 && preset.Content!.ToString()!.Contains("Analysis") && vm.SelectedExpectedLine == cs &&
                    plot.Axes.GetLimits().Left == 580 && plot.Axes.GetLimits().Top == 200, "Layout reset table, columns, selection or plot");
                vm.IsContinuousAcquiring = false;
                typeof(MainWindow).GetMethod("RenderSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
                Check(plot.Axes.GetLimits().Left == 580 && plot.Axes.GetLimits().Top == 200, "Stop lost manual zoom");
                static string Stable(string csv) => string.Join("\n", csv.Split('\n').Where(l => !l.StartsWith("# Generated: ")));
                Check(!snapshot.HasAnyChanges(vm.CreateConfigurationSnapshot()), "Presentation changed the setup snapshot");
                Check(Stable(vm.GenerateRoiReportCsv()) == Stable(roiCsv), "Presentation changed the ROI report");
                Check(Stable(vm.GenerateExpectedLinesReportCsv()) == Stable(linesCsv), "Presentation changed the line report");
                var savedLimits = plot.Axes.GetLimits();
                vm.SelectedRoi = narrow;
                plot.Axes.SetLimitsX(0, 750);
                vm.ShowExpectedLines = true;
                vm.ShowExpectedLines = false;
                Capture("right-edge-roi");
                Check(plot.Legend.Alignment == ScottPlot.Alignment.UpperLeft &&
                    plot.PlottableList.OfType<ScottPlot.Plottables.Text>().Any(t => t.LabelBold),
                    "Legend covers the selected ROI when expected lines are hidden");
                plot.Axes.SetLimitsX(savedLimits.Left, savedLimits.Right);
                vm.ShowExpectedLines = true;
                tabs.SelectedIndex = 0;
                window.SetColumns(false);
                rois.ScrollIntoView(narrow);
                Pump();
                var edit = rois.GetVisualDescendants().OfType<TextBox>().Single(t => t.DataContext == narrow && Equals(t.Tag, "Lower"));
                Check(edit.Focus(), "Boundary focus");
                double originalHigh = narrow.UpperEnergyKeV;
                foreach (var bad in new[] { "", "NaN", "Infinity", "-1", "900" })
                {
                    edit.Text = bad;
                    GuiConsistencyRegression.Press(window, Key.Enter);
                    Check(narrow.LowerEnergyKeV == 658.025 && narrow.UpperEnergyKeV == originalHigh, "Invalid boundary accepted");
                }
                edit.Text = "657.001";
                GuiConsistencyRegression.Press(window, Key.Escape);
                Check(narrow.LowerEnergyKeV == 658.025, "Esc committed boundary");
                edit.Text = "657.001";
                GuiConsistencyRegression.Press(window, Key.Enter);
                Check(narrow.LowerEnergyKeV == 657.001 && narrow.UpperEnergyKeV == originalHigh, "Boundary rounded its unedited neighbour");
                Get<TextBox>("NewRoiStartInput").Text = "NaN";
                Click(Get<Button>("AddRoiButton"));
                Check(vm.Rois.Count == 3, "Invalid draft created a window");
                var tools = Get<Button>("PeakToolsButton");
                var menu = (MenuFlyout)tools.Flyout!;
                foreach (var command in menu.Items.OfType<MenuItem>().Take(2))
                {
                    menu.ShowAt(tools);
                    Pump();
                    if (command == menu.Items[0]) Capture("peak-tools", TopLevel.GetTopLevel(command));
                    ClickItem(command);
                    menu.Hide();
                    Pump();
                    Check(vm.Rois.Contains(narrow) && narrow.UpperEnergyKeV == originalHigh && narrow.LowerEnergyKeV == 657.001,
                        "Peak tools replaced manual bounds");
                }
                vm.ClearSpectrum();
                vm.SelectedNuclide = RadionuclideLibrary.GetById("Eu-152");
                var dense = new long[3000];
                foreach (var line in vm.ExpectedEmissionLines.Where(l => l.EnergyKeV is > 0 and < 3000))
                    dense[(int)line.EnergyKeV] += 25 + (int)(line.YieldPercent * 30);
                var result = new McaSpectrum(new SimulationResult
                {
                    Metadata = new SpectrumMetadata { Channels = 3000, MaxEnergyKeV = 3000, TotalEvents = 100_000, ScoredEvents = dense.Sum() },
                    EdepRaw = dense
                }, vm.CoeffA, vm.CoeffB, vm.CoeffC, nuclide: vm.SelectedNuclide, samplingSeed: 42);
                typeof(MainViewModel).GetProperty(nameof(vm.CurrentSpectrum))!.SetValue(vm, result);
                vm.SeedRoisFromExpectedLines();
                vm.ShowGaussianFits = true;
                vm.ShowRawOverlay = false;
                vm.SelectedExpectedLine = vm.ExpectedEmissionLines.Where(l => l.EnergyKeV > 50).MinBy(l => l.YieldPercent);
                tabs.SelectedIndex = 1;
                Capture("dense");
                var markers = plot.PlottableList.OfType<VerticalLine>().Where(l => l.ExcludeFromLegend).ToArray();
                Check(markers.Length > 10 && markers.Length == vm.ExpectedEmissionLines.Count(l => l.EnergyKeV > 0) &&
                    markers.Count(l => !string.IsNullOrEmpty(l.Text)) < markers.Length &&
                    markers.Any(l => l.Text.StartsWith(">") && l.X == vm.SelectedExpectedLine!.EnergyKeV), "Dense marker loss");
                expected.ScrollIntoView(expected.Items.Count - 1);
                Pump();
                Capture("scrolled");
                Check(expected.ContainerFromIndex(expected.Items.Count - 1) != null, "Last row unreachable");
                window.MinWidth = 840;
                window.MinHeight = 460;
                window.Width = 960;
                window.Height = 540;
                Capture("compact-960x540");
                var shell = Get<ScrollViewer>("ShellScroll");
                shell.ScrollToEnd();
                Capture("compact-table-960x540");
                Check(Get<Button>("RowDetailsButton").TranslatePoint(default, window)!.Value.Y is > 0 and < 478,
                    "Analysis toolbar unreachable in compact workspace");
            }
            finally { window.Close(); }
        }
        Console.WriteLine("PASS MCA timing, cursor, peak candidates, keyboard details, bounds, presets, scrolling, live focus and layout.");
    }
}
