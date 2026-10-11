using System;
using System.IO;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using ScottPlot;

namespace GammaSandbox
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private bool _continuousYLimitsLocked = false;
        private bool _wasContinuousAcquiring = false;

        // In-place plotting cache & plottables
        private ScottPlot.Plottables.Scatter? _rawPlottable = null;
        private ScottPlot.Plottables.Scatter? _broadenedPlottable = null;
        private double[] _plotXs = Array.Empty<double>();
        private double[] _plotYsSmeared = Array.Empty<double>();
        private double[] _plotYsRaw = Array.Empty<double>();
        private bool _plotStructureValid = false;
        private string? _currentNuclideId = null;
        private string? _currentTopology = null;
        private bool _lastScalePhysical = false;
        private bool _lastLogScale = false;
        private bool _lastRawOverlay = false;

        // Refresh rate throttling
        private long _lastRefreshTicks = 0;
        private int _isRefreshing = 0;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = new MainViewModel();
            DataContext = _viewModel;

            _viewModel.SpectrumUpdated += OnSpectrumUpdated;
            _viewModel.SpectrumDisplayOptionsChanged += OnSpectrumDisplayOptionsChanged;
            _viewModel.RoiSelected += OnRoiSelected;

            PlotControl.AddHandler(InputElement.PointerWheelChangedEvent, OnPlotPointerWheelChanged, RoutingStrategies.Tunnel);

            ConfigureInitialPlot();
        }

        private void EnsurePlottableAxes(IPlottable? plottable)
        {
            if (plottable == null) return;
            if (plottable.Axes == null)
            {
                plottable.Axes = new ScottPlot.Axes();
            }
            if (plottable.Axes.XAxis == null) plottable.Axes.XAxis = PlotControl.Plot.Axes.Bottom;
            if (plottable.Axes.YAxis == null) plottable.Axes.YAxis = PlotControl.Plot.Axes.Left;
        }

        private void GuardAllPlottables()
        {
            for (int i = PlotControl.Plot.PlottableList.Count - 1; i >= 0; i--)
            {
                var p = PlotControl.Plot.PlottableList[i];
                if (p == null)
                {
                    PlotControl.Plot.PlottableList.RemoveAt(i);
                    continue;
                }
                EnsurePlottableAxes(p);
            }
        }

        private void SafeRefreshPlot(bool force = false)
        {
            long now = Environment.TickCount64;
            if (!force)
            {
                // Throttle redraws to ~50 FPS (min 20 ms between refreshes)
                if (now - _lastRefreshTicks < 20) return;
            }

            if (Interlocked.CompareExchange(ref _isRefreshing, 1, 0) != 0)
            {
                return; // Prior refresh invocation still in flight
            }

            try
            {
                _lastRefreshTicks = now;
                PlotControl.Refresh();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Plot Refresh Warning] {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _isRefreshing, 0);
            }
        }

        private void ConfigureInitialPlot()
        {
            lock (PlotControl.Plot.Sync)
            {
                PlotControl.Plot.Clear();
                _plotStructureValid = false;
                _rawPlottable = null;
                _broadenedPlottable = null;

                PlotControl.Plot.Title("3\"×3\" NaI(Tl) Scintillation Detector — Ready");
                PlotControl.Plot.Axes.Bottom.Label.Text = "Energy (keV)";
                PlotControl.Plot.Axes.Left.Label.Text = "Counts / channel";
                PlotControl.Plot.Axes.SetLimits(0, 3000, 0, 100);
                PlotControl.Plot.Legend.Alignment = Alignment.UpperRight;

                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnSpectrumUpdated(McaSpectrum? spectrum)
        {
            RenderSpectrum();
        }

        private void OnSpectrumDisplayOptionsChanged()
        {
            _continuousYLimitsLocked = false;
            _plotStructureValid = false;
            RenderSpectrum();
        }

        private void RenderSpectrum()
        {
            var spectrum = _viewModel.CurrentSpectrum;
            if (spectrum == null)
            {
                lock (PlotControl.Plot.Sync)
                {
                    PlotControl.Plot.Clear();
                    PlotControl.Plot.Title("No Spectrum Data");
                    PlotControl.Plot.Axes.SetLimits(0, 3000, 0, 100);
                    _plotStructureValid = false;
                    _rawPlottable = null;
                    _broadenedPlottable = null;
                }
                SafeRefreshPlot(force: true);
                return;
            }

            int n = spectrum.Channels;
            if (n <= 0) return;

            bool isLog = _viewModel.IsLogScale;
            bool scalePhysical = _viewModel.ScaleToPhysicalCounts;
            bool showRaw = _viewModel.ShowRawOverlay;
            var nuclide = spectrum.Nuclide ?? _viewModel.SelectedNuclide;
            string nuclideId = nuclide?.Id ?? "";
            string topology = spectrum.Metadata.Detector ?? "";

            if (_wasContinuousAcquiring && !_viewModel.IsContinuousAcquiring)
            {
                // Continuous acquisition just stopped: force full rebuild for final ROI spectrometry and peak fitting
                _plotStructureValid = false;
            }
            _wasContinuousAcquiring = _viewModel.IsContinuousAcquiring;

            lock (PlotControl.Plot.Sync)
            {
                int ptCount = n + 1;
                // In continuous acquisition mode, reuse existing plottables and update data arrays in place.
                // Do NOT call Plot.Clear() or re-create plottables on every 25ms timer tick.
                bool canUpdateInPlace = _plotStructureValid
                    && _broadenedPlottable != null
                    && _rawPlottable != null
                    && _plotXs.Length == ptCount
                    && _plotYsSmeared.Length == ptCount
                    && _plotYsRaw.Length == ptCount
                    && _currentNuclideId == nuclideId
                    && _currentTopology == topology
                    && _lastScalePhysical == scalePhysical
                    && _lastLogScale == isLog
                    && _lastRawOverlay == showRaw;

                if (!canUpdateInPlace)
                {
                    RebuildPlotStructure(spectrum, n, isLog, scalePhysical, showRaw, nuclide, nuclideId, topology);
                }
                else
                {
                    UpdatePlotDataInPlace(spectrum, n, isLog, scalePhysical, showRaw, nuclide);
                }
            }

            SafeRefreshPlot(force: !_viewModel.IsContinuousAcquiring);
        }

        private void UpdatePlotDataInPlace(
            McaSpectrum spectrum,
            int n,
            bool isLog,
            bool scalePhysical,
            bool showRaw,
            NuclideDefinition? nuclide)
        {
            double scale = scalePhysical ? spectrum.ScaleFactor : 1.0;
            double maxBroadened = 0.0;
            double deltaE = spectrum.KeVPerChannel;

            for (int i = 0; i < n; i++)
            {
                _plotXs[i] = i * deltaE;

                double sCount = (spectrum.FractionalSmearedCounts != null 
                    ? spectrum.FractionalSmearedCounts[i] 
                    : spectrum.SmearedCounts[i]) * scale;
                double rCount = (spectrum.FractionalRawCounts != null 
                    ? spectrum.FractionalRawCounts[i] 
                    : spectrum.RawCounts[i]) * scale;

                if (isLog)
                {
                    _plotYsSmeared[i] = sCount > 0 ? Math.Log10(sCount) : 0.0;
                    _plotYsRaw[i] = rCount > 0 ? Math.Log10(rCount) : 0.0;
                }
                else
                {
                    _plotYsSmeared[i] = sCount;
                    _plotYsRaw[i] = rCount;
                }

                if (_plotYsSmeared[i] > maxBroadened) maxBroadened = _plotYsSmeared[i];
            }

            // Drop vertically to baseline at outer edge of final channel
            _plotXs[n] = n * deltaE;
            _plotYsSmeared[n] = 0.0;
            _plotYsRaw[n] = 0.0;

            if (_rawPlottable != null)
            {
                _rawPlottable.IsVisible = showRaw;
            }

            if (_broadenedPlottable != null)
            {
                _broadenedPlottable.LegendText = $"Pulse Height ({_viewModel.ResolutionReadoutText})";
            }

            string sourceName = nuclide?.DisplayName ?? spectrum.Metadata.Source;
            string countMode = scalePhysical 
                ? $"Physical Counts ({spectrum.LiveTimeSeconds:F0}s live time)" 
                : $"{spectrum.Metadata.TotalEvents:N0} simulated events";
            PlotControl.Plot.Title($"{spectrum.Metadata.Detector} — {sourceName} ({countMode})");

            double yUpper = isLog 
                ? (maxBroadened > 0 ? maxBroadened * 1.15 : 1.0) 
                : Math.Max(10.0, maxBroadened * 1.15);

            ApplyAxisLimits(spectrum, maxBroadened, yUpper, isLog);

            GuardAllPlottables();
        }

        private void RebuildPlotStructure(
            McaSpectrum spectrum,
            int n,
            bool isLog,
            bool scalePhysical,
            bool showRaw,
            NuclideDefinition? nuclide,
            string nuclideId,
            string topology)
        {
            PlotControl.Plot.Clear();

            int ptCount = n + 1;
            if (_plotXs.Length != ptCount) _plotXs = new double[ptCount];
            if (_plotYsSmeared.Length != ptCount) _plotYsSmeared = new double[ptCount];
            if (_plotYsRaw.Length != ptCount) _plotYsRaw = new double[ptCount];

            double scale = scalePhysical ? spectrum.ScaleFactor : 1.0;
            double maxBroadened = 0.0;
            double deltaE = spectrum.KeVPerChannel;

            for (int i = 0; i < n; i++)
            {
                _plotXs[i] = i * deltaE;

                double sCount = (spectrum.FractionalSmearedCounts != null 
                    ? spectrum.FractionalSmearedCounts[i] 
                    : spectrum.SmearedCounts[i]) * scale;
                double rCount = (spectrum.FractionalRawCounts != null 
                    ? spectrum.FractionalRawCounts[i] 
                    : spectrum.RawCounts[i]) * scale;

                if (isLog)
                {
                    _plotYsSmeared[i] = sCount > 0 ? Math.Log10(sCount) : 0.0;
                    _plotYsRaw[i] = rCount > 0 ? Math.Log10(rCount) : 0.0;
                }
                else
                {
                    _plotYsSmeared[i] = sCount;
                    _plotYsRaw[i] = rCount;
                }

                if (_plotYsSmeared[i] > maxBroadened) maxBroadened = _plotYsSmeared[i];
            }

            // Outer boundary of channel N-1 drops vertically to 0
            _plotXs[n] = n * deltaE;
            _plotYsSmeared[n] = 0.0;
            _plotYsRaw[n] = 0.0;

            // 1. Raw deposition overlay (unbroadened physical energy deposition stepped histogram)
            _rawPlottable = PlotControl.Plot.Add.ScatterLine(_plotXs, _plotYsRaw);
            _rawPlottable.ConnectStyle = ScottPlot.ConnectStyle.StepHorizontal;
            _rawPlottable.Color = new Color(59, 130, 246, 140); // Subtle blue stepped border
            _rawPlottable.LineWidth = 1.0f;
            _rawPlottable.LegendText = "Raw Energy Deposition";
            _rawPlottable.IsVisible = showRaw;
            EnsurePlottableAxes(_rawPlottable);

            // 2. Convolved pulse height stepped MCA histogram with translucent fill
            _broadenedPlottable = PlotControl.Plot.Add.ScatterLine(_plotXs, _plotYsSmeared);
            _broadenedPlottable.ConnectStyle = ScottPlot.ConnectStyle.StepHorizontal;
            _broadenedPlottable.FillY = true;
            _broadenedPlottable.FillYValue = 0.0;
            _broadenedPlottable.FillYColor = new Color(14, 165, 233, 38); // Subtle semi-transparent cyan fill
            _broadenedPlottable.Color = new Color(2, 132, 199, 255);       // Crisp darker border stroke (#0284C7)
            _broadenedPlottable.LineWidth = 1.4f;
            _broadenedPlottable.LegendText = $"Pulse Height ({_viewModel.ResolutionReadoutText})";
            EnsurePlottableAxes(_broadenedPlottable);

            // 3. Shaded Quantitative ROI Spans, Background Trapezoids, and Gaussian Fit Overlays
            foreach (var roi in _viewModel.Rois)
            {
                var roiColor = ScottPlot.Color.FromHex(roi.ColorHex);

                // A. Semi-transparent ROI energy range span
                var span = PlotControl.Plot.Add.HorizontalSpan(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
                span.FillStyle.Color = roiColor.WithAlpha(0.12f);
                span.LineStyle.Color = roiColor.WithAlpha(0.50f);
                span.LineStyle.Width = 1.0f;
                EnsurePlottableAxes(span);

                // B. ANSI N42.14 Trapezoidal Linear Baseline
                double yL = (roi.LeftBaselineCounts > 0 
                    ? roi.LeftBaselineCounts 
                    : (spectrum.SmearedCounts.Length > roi.LowerChannel ? spectrum.SmearedCounts[roi.LowerChannel] : 0.0)) * scale;
                double yR = (roi.RightBaselineCounts > 0 
                    ? roi.RightBaselineCounts 
                    : (spectrum.SmearedCounts.Length > roi.UpperChannel ? spectrum.SmearedCounts[roi.UpperChannel] : 0.0)) * scale;
                if (isLog)
                {
                    yL = yL > 0 ? Math.Log10(yL) : 0.0;
                    yR = yR > 0 ? Math.Log10(yR) : 0.0;
                }

                // Shaded background trapezoid polygon underneath the baseline
                var trapCoords = new ScottPlot.Coordinates[]
                {
                    new ScottPlot.Coordinates(roi.LowerEnergyKeV, 0.0),
                    new ScottPlot.Coordinates(roi.LowerEnergyKeV, yL),
                    new ScottPlot.Coordinates(roi.UpperEnergyKeV, yR),
                    new ScottPlot.Coordinates(roi.UpperEnergyKeV, 0.0)
                };
                var trapPoly = new ScottPlot.Plottables.Polygon(trapCoords);
                trapPoly.FillColor = roiColor.WithAlpha(0.08f);
                trapPoly.LineColor = roiColor.WithAlpha(0.70f);
                trapPoly.LinePattern = LinePattern.Dashed;
                trapPoly.LineWidth = 1.2f;
                PlotControl.Plot.Add.Plottable(trapPoly);
                EnsurePlottableAxes(trapPoly);

                // C. Photopeak Gaussian Fit Curve
                double netArea = scalePhysical ? roi.PhysicalNetCounts : roi.NetCounts;
                if (netArea > 0 && roi.FwhmKeV > 0)
                {
                    double sigmaKeV = roi.FwhmKeV / 2.354820045;
                    double peakHeight = (roi.NetCounts * scale) / (sigmaKeV * Math.Sqrt(2 * Math.PI)) * deltaE;

                    int fitPts = 60;
                    double[] fitXs = new double[fitPts];
                    double[] fitYs = new double[fitPts];
                    double eSpan = roi.UpperEnergyKeV - roi.LowerEnergyKeV;
                    for (int p = 0; p < fitPts; p++)
                    {
                        double e = roi.LowerEnergyKeV + (p / (double)(fitPts - 1)) * eSpan;
                        fitXs[p] = e;
                        double frac = eSpan > 0 ? (e - roi.LowerEnergyKeV) / eSpan : 0.0;
                        double baseLin = yL + frac * (yR - yL);
                        double gVal = baseLin + peakHeight * Math.Exp(-0.5 * Math.Pow((e - roi.CentroidEnergyKeV) / sigmaKeV, 2));
                        fitYs[p] = isLog ? (gVal > 0 ? Math.Log10(gVal) : 0.0) : gVal;
                    }

                    var fitLine = PlotControl.Plot.Add.ScatterLine(fitXs, fitYs);
                    fitLine.Color = roiColor;
                    fitLine.LineWidth = 2.0f;
                    fitLine.LegendText = $"{roi.Label} Gaussian Fit";
                    EnsurePlottableAxes(fitLine);
                }

                // D. Centroid marker vertical line
                var centroidLine = PlotControl.Plot.Add.VerticalLine(roi.CentroidEnergyKeV);
                centroidLine.Color = roiColor.WithAlpha(0.85f);
                centroidLine.LinePattern = LinePattern.Dotted;
                centroidLine.LineWidth = 1.2f;
                EnsurePlottableAxes(centroidLine);

                // E. ROI count label annotation
                double yRoiText = isLog ? (maxBroadened > 0 ? maxBroadened * 0.90 : 0.9) : maxBroadened * 0.90;
                string countLabel = scalePhysical ? $"{roi.PhysicalNetCounts:N0} cts" : $"{roi.NetCounts:N0} cts";
                var roiTxt = PlotControl.Plot.Add.Text($"ROI {roi.Id}\n{countLabel}\n({roi.CentroidEnergyKeV:F1} keV)", roi.CentroidEnergyKeV, yRoiText);
                roiTxt.LabelFontSize = 10f;
                roiTxt.LabelFontColor = roiColor;
                roiTxt.LabelBold = true;
                roiTxt.LabelAlignment = Alignment.LowerCenter;
                EnsurePlottableAxes(roiTxt);
            }

            // 4. Peak markers & annotations
            if (nuclide?.CharacteristicPeaks != null)
            {
                foreach (var peak in nuclide.CharacteristicPeaks)
                {
                    if (peak.EnergyKeV <= spectrum.MaxEnergyKeV)
                    {
                        AddPeakMarker(peak.EnergyKeV, peak.Label, maxBroadened, isLog, spectrum, scale);
                    }
                }
            }

            string sourceName = nuclide?.DisplayName ?? spectrum.Metadata.Source;
            string countMode = scalePhysical 
                ? $"Physical Counts ({spectrum.LiveTimeSeconds:F0}s live time)" 
                : $"{spectrum.Metadata.TotalEvents:N0} simulated events";
            PlotControl.Plot.Title($"{spectrum.Metadata.Detector} — {sourceName} ({countMode})");
            PlotControl.Plot.Axes.Bottom.Label.Text = "Energy (keV)";
            PlotControl.Plot.Axes.Left.Label.Text = isLog 
                ? (scalePhysical ? "log₁₀(Physical Counts / channel)" : "log₁₀(Simulated Events / channel)") 
                : (scalePhysical ? $"Physical Counts / channel ({spectrum.LiveTimeSeconds:F0}s)" : "Simulated Events / channel");
            PlotControl.Plot.Legend.Alignment = Alignment.UpperRight;
            PlotControl.Plot.ShowLegend(Alignment.UpperRight);

            double yUpper = isLog 
                ? (maxBroadened > 0 ? maxBroadened * 1.15 : 1.0) 
                : Math.Max(10.0, maxBroadened * 1.15);

            ApplyAxisLimits(spectrum, maxBroadened, yUpper, isLog);

            GuardAllPlottables();

            _currentNuclideId = nuclideId;
            _currentTopology = topology;
            _lastScalePhysical = scalePhysical;
            _lastLogScale = isLog;
            _lastRawOverlay = showRaw;
            _plotStructureValid = true;
        }

        private void ApplyAxisLimits(McaSpectrum spectrum, double maxBroadened, double yUpper, bool isLog)
        {
            if (!_viewModel.IsContinuousAcquiring)
            {
                _continuousYLimitsLocked = false;
                PlotControl.Plot.Axes.SetLimits(0, spectrum.MaxEnergyKeV, 0, yUpper);
            }
            else
            {
                // Lock Y-axis limits during continuous acquisition mode so the plot doesn't constantly jitter or bounce
                if (!_continuousYLimitsLocked && maxBroadened > 0)
                {
                    double initialYMax = isLog ? Math.Max(1.0, yUpper) : Math.Max(25.0, yUpper * 1.25);
                    PlotControl.Plot.Axes.SetLimits(0, spectrum.MaxEnergyKeV, 0, initialYMax);
                    _continuousYLimitsLocked = true;
                }
                else if (!_continuousYLimitsLocked)
                {
                    PlotControl.Plot.Axes.SetLimits(0, spectrum.MaxEnergyKeV, 0, Math.Max(100.0, yUpper));
                }
            }
        }

        private void AddPeakMarker(double energyKeV, string label, double maxY, bool isLog, McaSpectrum spectrum, double scale)
        {
            var vline = PlotControl.Plot.Add.VerticalLine(energyKeV);
            vline.Color = new Color(100, 116, 139, 160);
            vline.LinePattern = LinePattern.Dotted;
            vline.LineWidth = 1.2f;
            EnsurePlottableAxes(vline);

            int ch = (int)Math.Round(energyKeV / spectrum.KeVPerChannel);
            double y = 0.0;
            if (ch >= 0 && ch < spectrum.SmearedCounts.Length)
            {
                double maxLoc = 0;
                int minW = Math.Max(0, ch - 3);
                int maxW = Math.Min(spectrum.SmearedCounts.Length - 1, ch + 3);
                for (int k = minW; k <= maxW; k++)
                {
                    double val = (spectrum.FractionalSmearedCounts != null 
                        ? spectrum.FractionalSmearedCounts[k] 
                        : spectrum.SmearedCounts[k]) * scale;
                    if (val > maxLoc) maxLoc = val;
                }
                y = isLog ? (maxLoc > 0 ? Math.Log10(maxLoc) : 0.0) : maxLoc;
            }
            if (y <= 0) y = maxY * 0.75;

            var txt = PlotControl.Plot.Add.Text(label, energyKeV, y);
            txt.LabelFontSize = 10.5f;
            txt.LabelFontColor = new Color(30, 41, 59);
            txt.LabelBold = true;
            txt.LabelAlignment = Alignment.LowerCenter;
            EnsurePlottableAxes(txt);
        }

        private void OnResetViewClicked(object? sender, RoutedEventArgs e)
        {
            lock (PlotControl.Plot.Sync)
            {
                var spectrum = _viewModel.CurrentSpectrum;
                if (spectrum == null)
                {
                    PlotControl.Plot.Axes.SetLimits(0, 3000, 0, 100);
                }
                else
                {
                    bool isLog = _viewModel.IsLogScale;
                    double scale = _viewModel.ScaleToPhysicalCounts ? spectrum.ScaleFactor : 1.0;
                    double maxB = 0.0;
                    for (int i = 0; i < spectrum.Channels; i++)
                    {
                        double sCount = (spectrum.FractionalSmearedCounts != null 
                            ? spectrum.FractionalSmearedCounts[i] 
                            : spectrum.SmearedCounts[i]) * scale;
                        double y = isLog ? (sCount > 0 ? Math.Log10(sCount) : 0.0) : sCount;
                        if (y > maxB) maxB = y;
                    }
                    double yUpper = isLog ? (maxB > 0 ? maxB * 1.15 : 1.0) : Math.Max(10.0, maxB * 1.15);
                    PlotControl.Plot.Axes.SetLimits(0, spectrum.MaxEnergyKeV, 0, yUpper);
                    if (_viewModel.IsContinuousAcquiring)
                    {
                        _continuousYLimitsLocked = true;
                    }
                }
                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnPlotPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            e.Handled = true; // Lock horizontal axis by intercepting event before ScottPlot

            lock (PlotControl.Plot.Sync)
            {
                double factor = e.Delta.Y > 0 ? 1.25 : (1.0 / 1.25);
                var limits = PlotControl.Plot.Axes.GetLimits();
                double currentMin = limits.Bottom;
                double currentMax = limits.Top;
                double span = currentMax - currentMin;
                if (span <= 0) span = 100.0;
                double newSpan = span / factor;
                double newMax = currentMin + newSpan;
                if (newMax <= currentMin + 1e-4) newMax = currentMin + 1.0;
                PlotControl.Plot.Axes.SetLimitsY(currentMin, newMax);
                _continuousYLimitsLocked = true;
                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void ZoomX(double factor)
        {
            lock (PlotControl.Plot.Sync)
            {
                var limits = PlotControl.Plot.Axes.GetLimits();
                double currentSpan = limits.Right - limits.Left;
                if (currentSpan <= 0) currentSpan = 1000.0;
                double newSpan = currentSpan / factor;
                double centerX = (limits.Left + limits.Right) / 2.0;
                PlotControl.Plot.Axes.SetLimitsX(centerX - newSpan / 2.0, centerX + newSpan / 2.0);
                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnZoomInXClicked(object? sender, RoutedEventArgs e)
        {
            ZoomX(1.25);
        }

        private void OnZoomOutXClicked(object? sender, RoutedEventArgs e)
        {
            ZoomX(1.0 / 1.25);
        }

        private void OnWindowKeyDown(object? sender, KeyEventArgs e)
        {
            // Do not intercept if typing inside an editable TextBox or ComboBox
            if (e.Source is TextBox || e.Source is AutoCompleteBox) return;

            if (e.Key == Key.Add || e.Key == Key.OemPlus)
            {
                ZoomX(1.25);
                e.Handled = true;
            }
            else if (e.Key == Key.Subtract || e.Key == Key.OemMinus)
            {
                ZoomX(1.0 / 1.25);
                e.Handled = true;
            }
        }

        private async void OnContinuousButtonClicked(object? sender, RoutedEventArgs e)
        {
            await _viewModel.ToggleContinuousAcquisitionAsync();
        }

        private async void OnExportButtonClicked(object? sender, RoutedEventArgs e)
        {
            var spectrum = _viewModel.CurrentSpectrum;
            if (spectrum == null) return;

            string csvContent = _viewModel.GenerateSpectrumCsv();
            if (string.IsNullOrEmpty(csvContent)) return;

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export MCA Spectrum CSV",
                DefaultExtension = "csv",
                SuggestedFileName = $"spectrum_{spectrum.Metadata.Source}_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
            });

            if (file != null)
            {
                using var stream = await file.OpenWriteAsync();
                using var writer = new StreamWriter(stream);
                await writer.WriteAsync(csvContent);
                _viewModel.StatusText = $"Exported spectrum to: {file.Name}";
            }
        }

        private async void OnRunButtonClicked(object? sender, RoutedEventArgs e)
        {
            await _viewModel.RunSimulationAsync();
        }

        private void OnClearButtonClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.ClearSpectrum();
        }

        private void OnStopButtonClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.StopSimulation();
        }

        private void OnClearLogClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.LogOutput = string.Empty;
        }

        private void OnRoiSelected(RoiRecord? roi)
        {
            if (roi == null || _viewModel.CurrentSpectrum == null) return;
            lock (PlotControl.Plot.Sync)
            {
                double margin = Math.Max(30.0, roi.FwhmKeV * 2.5);
                double xMin = Math.Max(0, roi.LowerEnergyKeV - margin);
                double xMax = Math.Min(_viewModel.CurrentSpectrum.MaxEnergyKeV, roi.UpperEnergyKeV + margin);
                PlotControl.Plot.Axes.SetLimitsX(xMin, xMax);
                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnAddRoiClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.AddManualRoi();
        }

        private void OnAutoFindPeaksClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.AutoFindPeaks();
        }

        private void OnClearRoisClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.ClearRois();
        }

        private void OnRemoveRoiClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is RoiRecord roi)
            {
                _viewModel.RemoveRoi(roi);
            }
        }

        private async void OnExportRoiReportClicked(object? sender, RoutedEventArgs e)
        {
            var spectrum = _viewModel.CurrentSpectrum;
            if (spectrum == null || !_viewModel.HasRois) return;

            string reportContent = _viewModel.GenerateRoiReportCsv();
            if (string.IsNullOrEmpty(reportContent)) return;

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Quantitative ROI Spectrometry Report (CSV)",
                DefaultExtension = "csv",
                SuggestedFileName = $"roi_report_{spectrum.Metadata.Source}_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
            });

            if (file != null)
            {
                using var stream = await file.OpenWriteAsync();
                using var writer = new StreamWriter(stream);
                await writer.WriteAsync(reportContent);
                _viewModel.StatusText = $"Exported ROI analysis report to: {file.Name}";
            }
        }

        private async void OnTraceTracksClicked(object? sender, RoutedEventArgs e)
        {
            await _viewModel.RunTrajectorySimulationAsync(append: true);
        }

        private void OnClearTracksClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.ClearTrajectories();
        }

        private void OnStopTrajectoryClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.StopTrajectorySimulation();
        }

        private void OnPrevEventClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.SelectPreviousTrajectory();
        }

        private void OnNextEventClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.SelectNextTrajectory();
        }

        private void On3DIsometricClicked(object? sender, RoutedEventArgs e)
        {
            EventDisplay3D.ResetView();
        }

        private void On3DTopClicked(object? sender, RoutedEventArgs e)
        {
            EventDisplay3D.SetTopView();
        }

        private void On3DSideClicked(object? sender, RoutedEventArgs e)
        {
            EventDisplay3D.SetSideView();
        }

        private void On3DFrontClicked(object? sender, RoutedEventArgs e)
        {
            EventDisplay3D.SetFrontView();
        }

        private void On3DResetClicked(object? sender, RoutedEventArgs e)
        {
            EventDisplay3D.ResetView();
        }
    }
}