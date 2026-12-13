using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    private readonly Stopwatch _wallClock = new();
    private readonly DispatcherTimer _wallTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Flyout _rowDetails = new() { Placement = PlacementMode.Top };
    private readonly SelectableTextBlock _detailText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly Flyout _peakCandidates = new() { Placement = PlacementMode.BottomEdgeAlignedRight };
    private bool _linkingSelection;
    private bool AnalysisColumns => McaBottomPane.GetValue(SpectrumTableGrid.AnalysisProperty);
    private bool ViewingLines => McaBottomTabControl.SelectedIndex == 1;

    private void InitializeMcaWorkspace()
    {
        _wallTimer.Tick += (_, _) => UpdateWallTime();
        Closed += (_, _) => _wallTimer.Stop();
        _rowDetails.Content = new ScrollViewer { Content = _detailText, Width = 410, MaxHeight = 400,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _rowDetails.Opened += (_, _) => _detailText.Focus();
        _detailText.KeyDown += (_, e) =>
        {
            var viewer = (ScrollViewer)_rowDetails.Content!;
            switch (e.Key)
            {
                case Key.PageDown: viewer.PageDown(); break;
                case Key.PageUp: viewer.PageUp(); break;
                default: return;
            }
            e.Handled = true;
        };
        McaBottomTabControl.SelectionChanged += (_, e) =>
        {
            if (e.Source == McaBottomTabControl) RevealSelection();
        };
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (_closed) return;
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.IsSimulationBusy):
                    if (_viewModel.IsSimulationBusy)
                    {
                        _wallClock.Restart();
                        UpdateWallTime();
                        _wallTimer.Start();
                    }
                    else _wallTimer.Stop();
                    break;
                case nameof(MainViewModel.AcquisitionState):
                case nameof(MainViewModel.WarmupState):
                case nameof(MainViewModel.IsEngineInitializing):
                case nameof(MainViewModel.IsStopping):
                    RefreshWorkspaceFeedback();
                    break;
                case nameof(MainViewModel.ShowExpectedLines):
                case nameof(MainViewModel.ShowGaussianFits):
                case nameof(MainViewModel.ShowRoiWindows):
                    UpdateOverlayCount();
                    break;
                case nameof(MainViewModel.SelectedExpectedLine):
                    if (!_linkingSelection && _viewModel.SelectedExpectedLine is { } line)
                        LinkSelection(() => _viewModel.SelectedRoi = line.MatchingRoi);
                    break;
                case nameof(MainViewModel.HasSpectrum):
                    if (!_viewModel.HasSpectrum) SetPeakMode(false);
                    break;
            }
        };
        // A horizontal scroll viewer otherwise measures wrapped status text at infinity.
        RoiResultsScroll.SizeChanged += (_, _) => SizeTables();
        ExpectedResultsScroll.SizeChanged += (_, _) => SizeTables();
        UpdateOverlayCount();
        RefreshWorkspaceFeedback();
        PlotControl.SizeChanged += (_, _) =>
        {
            if (!_closed && _plotStructureValid)
            {
                lock (PlotControl.Plot.Sync) RebuildExpectedLinePlottables();
                SafeRefreshPlot(force: true);
            }
        };
    }

    private void UpdateWallTime() =>
        WallTime.Text = $"Wall time  {(int)_wallClock.Elapsed.TotalMinutes}:{_wallClock.Elapsed.Seconds:00}";

    private void UpdateOverlayCount()
    {
        int count = (_viewModel.ShowRoiWindows ? 1 : 0) + (_viewModel.ShowGaussianFits ? 1 : 0)
            + (_viewModel.ShowExpectedLines ? 1 : 0);
        CompactDisplayButton.Content = $"Overlays ({count}) ▾";
    }

    private static (string? Title, string? Hint, string? Trace) EngineFeedback(MainViewModel vm)
    {
        if (vm.IsStopping)
        {
            string stopping = vm.IsTracingTrajectories ? "Stopping trace…" : "Stopping acquisition…";
            return (stopping, null, stopping);
        }
        if (vm.IsEngineInitializing)
            return ("Initializing Geant4 engine…",
                vm.IsTracingTrajectories ? "Your trace will start automatically." : "Your acquisition will start automatically.",
                vm.IsTracingTrajectories ? "Initializing trace…" : "Initializing MCA…");
        return vm.WarmupState switch
        {
            EngineWarmupState.Warming => ("Preparing Geant4 engine…",
                "You can request a simulation now. It will start when the engine is ready.", "Preparing Geant4…"),
            EngineWarmupState.Ready => ("Ready to acquire", null, "Geant4 ready"),
            EngineWarmupState.Failed => ("Engine warm-up failed",
                "Select Run to try again. See Worker Logs for details.", "Warm-up failed · See Worker Logs"),
            EngineWarmupState.Cancelled => ("Engine warm-up cancelled",
                "Geant4 will initialize on your next request.", "Warm-up cancelled"),
            _ => (null, null, null)
        };
    }

    private void RefreshWorkspaceFeedback()
    {
        var vm = _viewModel;
        var (title, hint, trace) = EngineFeedback(vm);
        bool preparing = vm.IsStatusIndeterminate && !vm.IsStopping;
        TraceEngineSpinner.IsVisible = preparing;
        TraceEngineText.Text = trace;
        TraceEngineText.IsVisible = trace != null;
        TraceActionStatus.IsVisible = vm.IsTracingTrajectories && trace == null;

        var state = vm.AcquisitionState;
        bool blocked = state.NextAction == AcquisitionAction.Blocked;
        PlotNotice.IsVisible = !vm.HasSpectrum || blocked;
        PlotEngineSpinner.IsVisible = !vm.HasSpectrum && !blocked && preparing;
        if (!PlotNotice.IsVisible) return;

        // Keep retained data inspectable even if the next request is blocked.
        PlotNotice.HorizontalAlignment = vm.HasSpectrum ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        PlotNotice.VerticalAlignment = vm.HasSpectrum ? VerticalAlignment.Top : VerticalAlignment.Center;
        PlotNotice.Padding = vm.HasSpectrum ? new Thickness(4, 0) : new Thickness(16, 12);
        PlotNotice.Margin = vm.HasSpectrum ? new Thickness(8, 4) : new Thickness(8, 32, 8, 8);
        PlotNoticeTitle.IsVisible = !vm.HasSpectrum;
        PlotNoticeTitle.Text = state.BlockedReason ?? title ?? (vm.IsRunning ? "Waiting for the first committed chunk"
            : vm.IsContinuousAcquiring ? "Waiting for the first playback batch"
            : vm.IsTracingTrajectories ? "Tracing events" : "Ready to acquire");
        PlotEngineHint.Text = hint;
        PlotEngineHint.IsVisible = !vm.HasSpectrum && !blocked && hint != null;
        PlotSetupNames.IsVisible = !vm.HasSpectrum;
        PlotAction.IsVisible = !vm.IsSimulationBusy;
        PlotAction.Content = blocked ? "Review settings…" : vm.RunButtonText;
    }

    private void OnPlotActionClicked(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.AcquisitionState.NextAction != AcquisitionAction.Blocked) Dispatch("Run");
        else if (!double.IsFinite(_viewModel.AcquisitionEmissionRate) || _viewModel.AcquisitionEmissionRate <= 0) Dispatch("Setup.Source");
        else if (_viewModel.HasGeometryWarning) OnGeometryWarningBadgeClicked(sender, e);
        else Dispatch(_viewModel.ContinuousStartError == null ? "Setup.Acquisition" : "Setup.Environment");
    }

    internal void SetColumns(bool analysis)
    {
        McaBottomPane.SetValue(SpectrumTableGrid.AnalysisProperty, analysis);
        ColumnPresetButton.Content = analysis ? "Columns · Analysis ▾" : "Columns · Compact ▾";
        RoiResultsScroll.Offset = ExpectedResultsScroll.Offset = default;
        SizeTables();
        Dispatcher.UIThread.Post(RevealSelection, DispatcherPriority.Loaded);
    }

    private void SizeTables()
    {
        SizeTable(RoiResultsScroll, RoiHeaderGrid);
        SizeTable(ExpectedResultsScroll, ExpectedHeaderGrid);
        static void SizeTable(ScrollViewer scroll, Grid header)
        {
            if (scroll.Content is Grid body)
                body.Width = Math.Max(header.MinWidth + 16, scroll.Bounds.Width);
        }
    }

    private void RevealSelection()
    {
        if (_closed || _isBottomPaneMinimized) return;
        var list = ViewingLines ? ExpectedResultsList : RoiResultsList;
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
    }

    private void LinkSelection(Action update)
    {
        _linkingSelection = true;
        try { update(); }
        finally { _linkingSelection = false; }
    }

    private void MatchRoi(RoiRecord roi)
    {
        // Never infer an individual line for an unresolved group. A deliberate line
        // selection may still point back to the actual ROI used in the report.
        var matches = _viewModel.ExpectedEmissionLines.Where(l => l.MatchingRoi == roi).Take(2).ToArray();
        LinkSelection(() => _viewModel.SelectedExpectedLine = matches.Length == 1 ? matches[0] : null);
    }

    private void OnSelectPeakClicked(object? sender, RoutedEventArgs e) =>
        SetPeakMode(SelectPeakButton.IsChecked == true);

    private void SetPeakMode(bool active)
    {
        SelectPeakButton.IsChecked = active;
        PeakHint.Text = active ? "Click a peak or press Enter at the cursor" : "";
        if (active) PlotControl.Focus();
        else _peakCandidates.Hide();
    }

    private void SelectAtEnergy(double energy)
    {
        var vm = _viewModel;
        if (vm.CurrentSpectrum == null) return;
        var plot = PlotControl.Plot;
        var limits = plot.Axes.GetLimits();
        double width = plot.RenderManager.LastRender.DataRect.Width;
        double tolerance = Math.Max(vm.CurrentSpectrum.KeVPerChannel / 2,
            6 * (limits.Right - limits.Left) / (width > 0 ? width : 1000));
        var windows = vm.Rois.Where(r => energy >= r.LowerEnergyKeV && energy <= r.UpperEnergyKeV).ToList();
        var lines = vm.ExpectedEmissionLines.Where(l =>
            Math.Abs(l.EnergyKeV - energy) <= tolerance && l.EnergyKeV <= vm.CurrentSpectrum.MaxEnergyKeV &&
            (vm.ShowExpectedLines || l.MatchingRoi is { } match && windows.Contains(match))).ToList();
        // A single associated line and its window are one choice. Expose every
        // alternative when several windows or nearby lines can explain the click.
        if (windows.Count == 1 && (lines.Count == 0 || lines.Count == 1 && lines[0].MatchingRoi == windows[0]))
        {
            Choose(windows[0], lines.SingleOrDefault());
            return;
        }
        if (windows.Count == 0 && lines.Count == 1) { Choose(null, lines[0]); return; }
        if (windows.Count + lines.Count == 0)
        {
            PeakHint.Text = $"No peak near {energy:F2} keV";
            return;
        }

        var choices = new StackPanel { Spacing = 4 };
        choices.Children.Add(new TextBlock { Text = $"Choose a window or line near {energy:F2} keV", FontWeight = FontWeight.SemiBold });
        foreach (var roi in windows)
            AddChoice($"ROI {roi.Id}   {roi.LowerEnergyKeV:G8}–{roi.UpperEnergyKeV:G8} keV   {roi.Label}", () => Choose(roi, null));
        foreach (var line in lines)
            AddChoice($"Line {line.Id}   {line.EnergyKeV:G8} keV   {line.NuclideName}   {line.Label}", () => Choose(null, line));

        _peakCandidates.Content = new ScrollViewer { Content = choices, Width = 420, MaxHeight = 300 };
        _peakCandidates.ShowAt(SelectPeakButton);
        choices.Children[1].Focus();

        void AddChoice(string title, Action choose)
        {
            var button = new Button { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap },
                HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) => choose();
            choices.Children.Add(button);
        }

        void Choose(RoiRecord? window, ExpectedEmissionLineItem? line)
        {
            SetPeakMode(false);
            if (window != null && (!vm.Rois.Contains(window) || energy < window.LowerEnergyKeV || energy > window.UpperEnergyKeV)
                || line != null && !vm.ExpectedEmissionLines.Contains(line)) return;
            RestoreBottomPane();
            McaBottomTabControl.SelectedIndex = window == null ? 1 : 0;
            LinkSelection(() =>
            {
                vm.SelectedRoi = window ?? line?.MatchingRoi;
                vm.SelectedExpectedLine = line;
            });
            if (window != null && line == null) MatchRoi(window);
            OnSpectrumDisplayOptionsChanged();
            RevealSelection();
            var list = ViewingLines ? ExpectedResultsList : RoiResultsList;
            Dispatcher.UIThread.Post(() => list.ContainerFromIndex(list.SelectedIndex)?.Focus(), DispatcherPriority.Loaded);
        }
    }

    private void OnAnalysisKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.Enter || e.Source is TextBox or Button) return;
        e.Handled = true;
        OnRowDetailsClicked(sender, e);
    }

    private void OnRowDetailsClicked(object? sender, RoutedEventArgs e)
    {
        RefreshRowDetails();
        ((ScrollViewer)_rowDetails.Content!).Offset = default;
        _rowDetails.ShowAt(RowDetailsButton);
    }

    private void RefreshRowDetails()
    {
        var vm = _viewModel;
        var line = ViewingLines ? vm.SelectedExpectedLine : null;
        var roi = ViewingLines ? line?.MatchingRoi : vm.SelectedRoi;
        if (line == null && roi == null)
        {
            _detailText.Text = "Select a row and press Enter to inspect its measurement, normalization and uncertainty.";
            return;
        }

        var assessment = line?.Efficiency ?? roi!.Efficiency;
        string title = line != null
            ? $"Line {line.Id}   {line.NuclideName}   {line.EnergyKeV:G10} keV\n{line.Label} · {line.TransitionType} · Yield {line.YieldDisplay}\nEmitted photons   {line.PhotonTallyDisplay}   ·   {line.MatchingRoiDisplay}"
            : $"ROI {roi!.Id}   {roi.Label}\n{roi.LowerEnergyKeV:G12}–{roi.UpperEnergyKeV:G12} keV   ·   {roi.PeakStatusDisplay}";
        string region = "";
        if (roi != null)
        {
            var matches = vm.ExpectedEmissionLines.Where(l => l.MatchingRoi == roi)
                .Select(l => $"{l.NuclideName} {l.EnergyKeV:G8} keV");
            string linked = string.Join(", ", matches);
            if (linked.Length > 0) region += $"\nLinked lines   {linked}";
            if (vm.CurrentSpectrum?.TotalSimulatedHistories > 0)
                region += $"\n\nWhole ROI {roi.Id}   ·   Gross {roi.GrossDisplay} counts\nNet area {roi.NetAreaDisplay} counts   ·   Net rate {roi.NetCpsDisplay}" +
                    $"\nCentroid {roi.CentroidDisplay}   ·   FWHM {roi.FwhmDisplay}   ·   Resolution {roi.ResolutionDisplay}\n{roi.BackgroundRegionsDisplay}";
        }
        string denominator = assessment.Kind switch
        {
            EfficiencyKind.Fepe => "\nFull-energy peak efficiency uses the net ROI counts divided by emitted photons for this line.",
            EfficiencyKind.Apparent => "\nOther contributions may affect this ratio.",
            _ => "\nNo efficiency denominator is available."
        };
        string details = line?.EfficiencyDetails ?? roi!.EfficiencyDetails;
        string counting = assessment.CanCalculate ? "" : "\n" + EfficiencyAssessment.UncertaintyNote;
        _detailText.Text = title + region + $"\n\n{assessment.KindDisplay}   {line?.EfficiencyDisplay ?? roi!.EfficiencyDisplay}" +
            $"\n{line?.EfficiencyStatusDisplay ?? roi!.EfficiencyStatusDisplay}{denominator}\n\n{details}{counting}";
    }

    private static bool TryEnergy(string? text, out double value) =>
        (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);

    private void AddManualWindow()
    {
        var vm = _viewModel;
        if (!vm.CanAddRoi || vm.CurrentSpectrum == null) return;
        if (!TryEnergy(NewRoiStartInput.Text, out double lower) || !TryEnergy(NewRoiEndInput.Text, out double upper)
            || lower < 0 || lower >= upper || upper > vm.CurrentSpectrum.MaxEnergyKeV)
        {
            ReportInvalidLimits(vm.CurrentSpectrum.MaxEnergyKeV);
            return;
        }
        vm.RoiStartEnergyKeV = lower;
        vm.RoiEndEnergyKeV = upper;
        vm.AddManualRoi();
    }

    private void ReportInvalidLimits(double maximum) =>
        _viewModel.StatusText = $"Enter two increasing ROI limits from 0 to {maximum:G8} keV. The ROI was unchanged.";
}
