using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using ScottPlot;

namespace GammaSandbox
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private TitleBar? _titleBar;
        private CaptionButtons? _captionButtons;
        private int _spectrumRenderPending;
        private bool _isBottomPaneMinimized;
        private GridLength _savedBottomRowHeight = new GridLength(2, GridUnitType.Star);
        private GridLength _savedPlotRowHeight = new GridLength(3, GridUnitType.Star);
        private RowDefinition McaPlotRow => McaTabGrid.RowDefinitions[2];
        private RowDefinition McaBottomRow => McaTabGrid.RowDefinitions[4];

        private void RequestSpectrumRender()
        {
            if (Interlocked.Exchange(ref _spectrumRenderPending, 1) != 0) return;
            // Coalesce streaming updates and let pointer/keyboard input run first.
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _spectrumRenderPending, 0);
                RenderSpectrum();
            }, DispatcherPriority.Background);
        }
        private sealed class YAxisClampingRule(IYAxis axis, Func<bool> isLogScale) : IAxisRule
        {
            public void Apply(RenderPack rp, bool beforeLayout)
            {
                if (isLogScale())
                {
                    double max = axis.Range.Max;
                    if (double.IsNaN(max) || double.IsInfinity(max) || max < 0.1) max = 1.0;
                    axis.Range.Set(0, max);
                }
                else
                {
                    double max = axis.Range.Max;
                    if (double.IsNaN(max) || double.IsInfinity(max) || max < 1) max = 1;
                    axis.Range.Set(0, max);
                }
            }
        }

        private sealed class BoundedXAxisRule(IXAxis axis, Func<double> getMaxEnergy) : IAxisRule
        {
            public void Apply(RenderPack rp, bool beforeLayout)
            {
                double maxEnergy = getMaxEnergy();
                if (maxEnergy <= 0 || double.IsNaN(maxEnergy) || double.IsInfinity(maxEnergy)) maxEnergy = 3000.0;

                double span = axis.Range.Span;
                if (span >= maxEnergy || double.IsNaN(span) || double.IsInfinity(span) || span <= 0)
                {
                    axis.Range.Set(0, maxEnergy);
                    return;
                }

                double minSpan = 1.0;
                if (span < minSpan) span = minSpan;

                double min = axis.Range.Min;
                double max = axis.Range.Max;

                if (min < 0)
                {
                    min = 0;
                    max = Math.Min(maxEnergy, min + span);
                }
                if (max > maxEnergy)
                {
                    max = maxEnergy;
                    min = Math.Max(0, max - span);
                }

                axis.Range.Set(min, max);
            }
        }

        private void ConfigureAxisRules()
        {
            PlotControl.Plot.Axes.Rules.Clear();
            PlotControl.Plot.Axes.Rules.Add(new YAxisClampingRule(
                PlotControl.Plot.Axes.Left, () => _viewModel.IsLogScale));
            PlotControl.Plot.Axes.Rules.Add(new BoundedXAxisRule(
                PlotControl.Plot.Axes.Bottom,
                () => _viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV));
            bool showGrid = _viewModel.SpectrumColors.ShowGridlines;
            PlotControl.Plot.Grid.IsVisible = showGrid;
            PlotControl.Plot.Grid.XAxisStyle.IsVisible = showGrid;
            PlotControl.Plot.Grid.YAxisStyle.IsVisible = showGrid;
        }

        private double _axisMaxEnergyKeV;
        private bool _wasContinuousAcquiring = false;

        static MainWindow()
        {
            // Prevent closed ComboBox controls from cycling selections on pointer wheel;
            // cleanly scroll parent ScrollViewer instead.
            ComboBox.PointerWheelChangedEvent.AddClassHandler<ComboBox>((cb, e) =>
            {
                if (!cb.IsDropDownOpen)
                {
                    e.Handled = true;
                    var sv = cb.FindAncestorOfType<ScrollViewer>();
                    if (sv != null)
                    {
                        double dy = -e.Delta.Y * 48.0;
                        double newY = Math.Clamp(sv.Offset.Y + dy, 0, Math.Max(0, sv.Extent.Height - sv.Viewport.Height));
                        sv.Offset = new Vector(sv.Offset.X, newY);
                    }
                }
            }, RoutingStrategies.Tunnel);
        }

        // In-place plotting cache & plottables
        private ScottPlot.Plottables.Scatter? _rawPlottable = null;
        private ScottPlot.Plottables.Scatter? _broadenedPlottable = null;
        private ScottPlot.Plottables.VerticalLine? _markerPlottable = null;
        private readonly List<IPlottable> _roiPlottables = new();
        private readonly List<IPlottable> _roiLabels = new();
        private readonly List<IPlottable> _roiBackgroundPlottables = new();
        private readonly List<IPlottable> _gaussianFitPlottables = new();
        private readonly List<IPlottable> _expectedLinePlottables = new();
        private double[] _plotXs = Array.Empty<double>();
        private double[] _plotYsSmeared = Array.Empty<double>();
        private double[] _plotYsRaw = Array.Empty<double>();
        private bool _plotStructureValid = false;
        private string? _currentNuclideId = null;
        private string? _currentTopology = null;
        private bool _lastLogScale = false;
        private bool _lastRawOverlay = false;
        private bool _lastBroadenedSpectrum = true;

        // Axis Dragging
        private bool _isDraggingXAxis = false;
        private bool _isDraggingYAxis = false;
        private Point _axisDragStartPos;
        private double _axisDragStartXMax;
        private double _axisDragStartXMin;
        private double _axisDragStartYMax;
        private bool _axisDragHasMarker = false;
        private double _axisDragStartMarkerX = 0;
        private double _axisDragStartMarkerAlpha = 0.5;

        // Refresh rate throttling
        private long _lastRefreshTicks = 0;
        private int _isRefreshing = 0;
        internal SchematicMeshOverlayController MeshOverlay2D { get; } = new();

        public MainWindow()
        {
            InitializeComponent();
            WireTitleBar();
            WindowSettingsService.Manage(this);
            _viewModel = new MainViewModel();
            DataContext = _viewModel;
            InitializeShell();
            ViewportSceneSubscription.Connect(this, EventDisplay3D, Scene3DBadge, Scene3DText, _viewModel,
                SceneScopeId.ForMain(Guid.NewGuid().ToString("N")), threeDimensional: true);
            InitializeMeshOverlay2D();
            ViewportSceneSubscription.Connect(this, DetectorSchematic, Scene2DBadge, Scene2DText, _viewModel,
                SceneScopeId.ForMain(Guid.NewGuid().ToString("N")), threeDimensional: false,
                onUpdate: update =>
                {
                    DetectorSchematic.SetSchematicScene(update);
                    MeshOverlay2D.SetSceneUpdate(update);
                });
            Views.TemplatePromptDialogs.RegisterTemplateDropTarget(
                this, () => CanStartAction, file => OpenSetupTemplateAsync(file, sharedOnly: true));

            Loaded += (_, _) =>
            {
                UpdateWindowChrome();
                _viewModel.StartEngineWarmup();
                Dispatcher.UIThread.Post(() =>
                {
                    if (_closed) return;
                    GpuViewportPreference.MarkStartupSucceeded();
                    if (GpuViewportPreference.StartupRecoveryMessage is { } notice &&
                        !_viewModel.IsSimulationBusy)
                    {
                        _viewModel.StatusText = notice;
                    }
                }, DispatcherPriority.Background);
            };
            Closed += async (_, _) =>
            {
                _closed = true;
                GpuViewportPreference.MarkStartupSucceeded();
                SchematicMeshOverlay2D.Detach();
                MeshOverlay2D.Dispose();
                await _viewModel.StopEngineWarmupAsync();
                _viewModel.DisposeSimulationService();
            };

            _viewModel.SpectrumUpdated += OnSpectrumUpdated;
            _viewModel.SpectrumDisplayOptionsChanged += OnSpectrumDisplayOptionsChanged;
            _viewModel.SpectrumThemeChanged += OnSpectrumThemeChanged;
            _viewModel.RoiSelected += OnRoiSelected;
            _viewModel.MarkerPositionChanged += UpdateMarkerPlottable;

            AddHandler(KeyUpEvent, (_, e) => _pressedShortcuts.Remove(e.Key), handledEventsToo: true);
            Deactivated += (_, _) => _pressedShortcuts.Clear();
            PlotControl.AddHandler(InputElement.KeyDownEvent, OnPlotKeyDown, RoutingStrategies.Tunnel);
            PlotControl.AddHandler(InputElement.PointerWheelChangedEvent, OnPlotPointerWheelChanged, RoutingStrategies.Tunnel);
            PlotControl.AddHandler(InputElement.PointerPressedEvent, OnPlotPointerPressed, RoutingStrategies.Tunnel);
            PlotControl.AddHandler(InputElement.PointerMovedEvent, OnPlotPointerMoved, RoutingStrategies.Tunnel);
            PlotControl.AddHandler(InputElement.PointerReleasedEvent, OnPlotPointerReleased, RoutingStrategies.Tunnel);

            ConfigureInitialPlot();
        }

        private void WireTitleBar()
        {
            PropertyChanged += (_, e) =>
            {
                if (e.Property == IsExtendedIntoWindowDecorationsProperty ||
                    e.Property == WindowDecorationMarginProperty ||
                    e.Property == OffScreenMarginProperty ||
                    e.Property == WindowStateProperty)
                {
                    UpdateWindowChrome();
                }
            };
            TopBar.PointerPressed += OnTopBarPointerPressed;
        }

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            base.OnApplyTemplate(e);
            _titleBar = this.GetVisualDescendants().OfType<TitleBar>().FirstOrDefault();
            AttachCaptionButtons(OperatingSystem.IsMacOS() ? null : this.GetVisualDescendants().OfType<CaptionButtons>().FirstOrDefault());
            UpdateWindowChrome();
        }

        private void AttachCaptionButtons(CaptionButtons? buttons)
        {
            if (ReferenceEquals(_captionButtons, buttons)) return;
            if (_captionButtons is not null) _captionButtons.SizeChanged -= OnCaptionButtonsSizeChanged;
            _captionButtons = buttons;
            if (_captionButtons is not null) _captionButtons.SizeChanged += OnCaptionButtonsSizeChanged;
        }

        private void OnCaptionButtonsSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) < 0.5) return;
            UpdateWindowChrome();
        }

        private void UpdateWindowChrome()
        {
            bool extended = IsExtendedIntoWindowDecorations;
            if (extended && _titleBar is null)
                _titleBar = this.GetVisualDescendants().OfType<TitleBar>().FirstOrDefault();
            if (extended && _captionButtons is null && !OperatingSystem.IsMacOS())
                AttachCaptionButtons(this.GetVisualDescendants().OfType<CaptionButtons>().FirstOrDefault());
            var offScreen = extended ? OffScreenMargin : default;
            RootLayout.Margin = offScreen;
            if (_titleBar is not null)
                _titleBar.Margin = new Thickness(offScreen.Left, offScreen.Top, offScreen.Right, 0);
            if (extended && OperatingSystem.IsMacOS())
            {
                LeftCaptionSpacer.Width = Math.Max(72, WindowDecorationMargin.Left);
                CaptionSpacer.Width = 0;
            }
            else if (extended)
            {
                AlignCaptionButtons(45);
                double measured = _captionButtons?.Bounds.Width ?? 0;
                LeftCaptionSpacer.Width = 0;
                CaptionSpacer.Width = measured > 1 ? measured : (OperatingSystem.IsWindows() ? 138 : 0);
            }
            else
            {
                LeftCaptionSpacer.Width = 0;
                CaptionSpacer.Width = 0;
            }
        }

        private void AlignCaptionButtons(double height)
        {
            if (_captionButtons is not { } buttons) return;
            buttons.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            buttons.MinHeight = height;
            buttons.MaxHeight = height;
            buttons.Height = height;
            foreach (var child in buttons.GetVisualDescendants())
            {
                if (child is StackPanel panel)
                {
                    panel.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
                    panel.Height = double.NaN;
                }
                else if (child is Button button)
                {
                    button.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
                    button.Height = height;
                    button.MinHeight = height;
                    button.MaxHeight = height;
                    button.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center;
                }
            }
        }

        private void OnTopBarPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!IsExtendedIntoWindowDecorations || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;
            for (var current = e.Source as Visual; current is not null && !ReferenceEquals(current, TopBar); current = current.GetVisualParent())
            {
                if (current is Menu or MenuItem or Button or ComboBox or ComboBoxItem or TextBox or CheckBox or ToggleButton or ScrollBar)
                    return;
            }
            if (e.ClickCount == 2)
            {
                if (CanResize)
                    WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                e.Handled = true;
                return;
            }
            BeginMoveDrag(e);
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

        private void UpdateMarkerPlottable()
        {
            if (!_viewModel.HasSpectrum)
            {
                if (_markerPlottable != null)
                {
                    lock (PlotControl.Plot.Sync)
                    {
                        _markerPlottable.IsVisible = false;
                    }
                    SafeRefreshPlot(force: true);
                }
                return;
            }

            lock (PlotControl.Plot.Sync)
            {
                var sc = _viewModel.SpectrumColors;
                var markerColor = SpectrumColorSettings.ToScottPlot(
                    sc.EnsureReadableAgainstData(sc.CursorColor, 3.0),
                    0.90);
                if (_markerPlottable == null)
                {
                    _markerPlottable = PlotControl.Plot.Add.VerticalLine(_viewModel.MarkerEnergyKeV);
                    _markerPlottable.Color = markerColor;
                    _markerPlottable.LineWidth = 1.5f;
                    EnsurePlottableAxes(_markerPlottable);
                }
                else
                {
                    _markerPlottable.Color = markerColor;
                    _markerPlottable.X = _viewModel.MarkerEnergyKeV;
                }
                _markerPlottable.IsVisible = _viewModel.ShowInteractiveMarker;
            }
            SafeRefreshPlot(force: true);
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
                PlotControl.Plot.Legend.ManualItems.Clear();
                _plotStructureValid = false;
                _rawPlottable = null;
                _broadenedPlottable = null;
                _roiPlottables.Clear();
                _roiBackgroundPlottables.Clear();
                _gaussianFitPlottables.Clear();
                _expectedLinePlottables.Clear();
                RebuildExpectedLinePlottables();

                ConfigureAxisRules();

                PlotControl.Plot.Axes.Bottom.Label.Text = "Energy (keV)";
                PlotControl.Plot.Axes.Left.Label.Text = "Counts";
                FitSpectrumAxes(_viewModel.MaxEnergyKeV, 100);
                PlotControl.Plot.Legend.Alignment = Alignment.UpperRight;
                _markerPlottable = null;

                ApplySpectrumPlotThemeCore(PlotControl.Plot, _viewModel.SpectrumColors);
                GuardAllPlottables();
            }
            ApplySpectrumChromeTheme();
            SafeRefreshPlot(force: true);
        }

        private void OnSpectrumThemeChanged()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(OnSpectrumThemeChanged);
                return;
            }

            ApplySpectrumThemeNow();
        }

        internal void ApplySpectrumThemeNow()
        {
            var sc = _viewModel.SpectrumColors;
            lock (PlotControl.Plot.Sync)
            {
                ApplySpectrumPlotThemeCore(PlotControl.Plot, sc);
                ApplyPrimarySeriesThemeCore(sc);

                if (_markerPlottable != null)
                {
                    _markerPlottable.Color = SpectrumColorSettings.ToScottPlot(
                        sc.EnsureReadableAgainstData(sc.CursorColor, 3.0),
                        0.90);
                }

                if (_plotStructureValid && _viewModel.CurrentSpectrum != null)
                {
                    RebuildRoiAndFitPlottables(_lastLogScale, _viewModel.CurrentSpectrum.KeVPerChannel);
                }

                RebuildExpectedLinePlottables();
                EnsurePlottableZOrder();
                GuardAllPlottables();
            }

            ApplySpectrumChromeTheme();
            SafeRefreshPlot(force: true);
        }

        private void ApplyPrimarySeriesThemeCore(SpectrumColorSettings sc)
        {
            if (_rawPlottable != null)
            {
                var rawAv = sc.IsMonochrome ? SpectrumColorSettings.Gray(sc.RawStrokeColor) : sc.RawStrokeColor;
                _rawPlottable.Color = SpectrumColorSettings.ToScottPlot(rawAv, sc.IsMonochrome ? 0.88 : 0.85);
                _rawPlottable.LineStyle.IsVisible = sc.RawLineWidth > 0.01;
                _rawPlottable.LineWidth = (float)sc.RawLineWidth;
            }

            if (_broadenedPlottable != null)
            {
                var broadStrokeAv = sc.IsMonochrome ? SpectrumColorSettings.Gray(sc.BroadenedStrokeColor) : sc.BroadenedStrokeColor;
                var broadFillAv = sc.IsMonochrome ? SpectrumColorSettings.Gray(sc.BroadenedFillColor) : sc.BroadenedFillColor;
                _broadenedPlottable.Color = SpectrumColorSettings.ToScottPlot(broadStrokeAv);
                _broadenedPlottable.FillYColor = SpectrumColorSettings.ToScottPlot(broadFillAv, sc.BroadenedFillOpacity);

                bool hasStroke = sc.BroadenedLineWidth > 0.01;
                _broadenedPlottable.LineStyle.IsVisible = hasStroke;
                _broadenedPlottable.LineWidth = hasStroke ? (float)sc.BroadenedLineWidth : 0f;
            }

            SyncBroadenedLegendRepresentation(sc);
        }

        private void SyncBroadenedLegendRepresentation(SpectrumColorSettings sc)
        {
            var manualItems = PlotControl.Plot.Legend.ManualItems;
            manualItems.Clear();
            if (_broadenedPlottable == null) return;

            if (sc.BroadenedLineWidth > 0.01)
            {
                _broadenedPlottable.LegendText = "Broadened Spectrum (MC Sampled)";
                return;
            }

            // Borderless solid-fill mode disables the Scatter line stroke, so use a filled swatch in ManualItems.
            _broadenedPlottable.LegendText = string.Empty;
            if (!_broadenedPlottable.IsVisible) return;

            var broadStrokeAv = sc.IsMonochrome ? SpectrumColorSettings.Gray(sc.BroadenedStrokeColor) : sc.BroadenedStrokeColor;
            var broadFillAv = sc.IsMonochrome ? SpectrumColorSettings.Gray(sc.BroadenedFillColor) : sc.BroadenedFillColor;
            bool hasFill = sc.BroadenedFillOpacity > 0.01;
            manualItems.Add(new ScottPlot.LegendItem
            {
                LabelText = "Broadened Spectrum (MC Sampled)",
                LineStyle = ScottPlot.LineStyle.None,
                MarkerStyle = ScottPlot.MarkerStyle.None,
                FillColor = hasFill
                    ? SpectrumColorSettings.ToScottPlot(broadFillAv, Math.Max(0.35, sc.BroadenedFillOpacity))
                    : SpectrumColorSettings.ToScottPlot(broadStrokeAv, 0.25),
                OutlineColor = SpectrumColorSettings.ToScottPlot(hasFill ? broadFillAv : broadStrokeAv),
                OutlineWidth = hasFill ? 0f : 1f
            });
        }

        private void EnsurePlottableZOrder()
        {
            var list = PlotControl.Plot.PlottableList;
            if (list.Count <= 1) return;

            var ordered = new List<IPlottable>(list.Count);
            var available = new HashSet<IPlottable>(list);

            void AppendIfPresent(IPlottable? p)
            {
                if (p != null && available.Remove(p))
                {
                    ordered.Add(p);
                }
            }
            void AppendRange(IEnumerable<IPlottable> items)
            {
                foreach (var p in items)
                {
                    AppendIfPresent(p);
                }
            }

            AppendIfPresent(_broadenedPlottable);
            AppendRange(_roiBackgroundPlottables);
            AppendIfPresent(_rawPlottable);
            AppendRange(_gaussianFitPlottables);
            AppendRange(_roiPlottables);
            AppendIfPresent(_markerPlottable);
            AppendRange(_expectedLinePlottables);
            AppendRange(_roiLabels);

            foreach (var p in list)
            {
                if (available.Remove(p))
                {
                    ordered.Add(p);
                }
            }

            list.Clear();
            list.AddRange(ordered);
        }

        internal static void ApplySpectrumPlotThemeCore(Plot plot, SpectrumColorSettings sc)
        {
            plot.FigureBackground.Color = SpectrumColorSettings.ToScottPlot(sc.FigureBackgroundColor);
            plot.DataBackground.Color = SpectrumColorSettings.ToScottPlot(sc.DataBackgroundColor);

            var axisFrameSc = SpectrumColorSettings.ToScottPlot(sc.AxisColor);
            var axisTextSc = SpectrumColorSettings.ToScottPlot(sc.AxisTextColor);
            plot.Axes.Color(axisFrameSc);
            foreach (var axis in plot.Axes.GetAxes())
            {
                axis.FrameLineStyle.Color = axisFrameSc;
                axis.TickLabelStyle.ForeColor = axisTextSc;
                axis.TickLabelStyle.FontSize = 11.5f;
                axis.Label.ForeColor = axisTextSc;
                axis.Label.FontSize = 13.5f;
                axis.Label.Bold = false;
            }

            plot.Grid.IsVisible = sc.ShowGridlines;
            plot.Grid.XAxisStyle.IsVisible = sc.ShowGridlines;
            plot.Grid.YAxisStyle.IsVisible = sc.ShowGridlines;
            plot.Grid.IsBeneathPlottables = true;
            plot.Grid.MajorLineColor = SpectrumColorSettings.ToScottPlot(sc.GridColor, sc.GridOpacity);
            plot.Grid.MinorLineColor = SpectrumColorSettings.ToScottPlot(sc.GridColor, sc.GridOpacity * 0.45);

            var legend = plot.Legend;
            legend.BackgroundColor = SpectrumColorSettings.ToScottPlot(sc.LegendBackgroundColor);
            legend.OutlineColor = SpectrumColorSettings.ToScottPlot(sc.LegendBorderColor);
            legend.FontColor = SpectrumColorSettings.ToScottPlot(
                sc.EnsureContrast(sc.LegendTextColor, sc.LegendBackgroundColor, sc.OverlayMinContrast));
            legend.ShadowColor = sc.IsLightCanvas
                ? new ScottPlot.Color(0, 0, 0, 36)
                : new ScottPlot.Color(0, 0, 0, 140);
        }

        private void ApplySpectrumChromeTheme()
        {
            var sc = _viewModel.SpectrumColors;
            var fig = sc.FigureBackgroundColor;
            bool isLight = sc.IsLightFigure;

            if (McaPlotSurface != null)
            {
                McaPlotSurface.Background = new Avalonia.Media.SolidColorBrush(fig);
            }

            if (McaPlotToolbar != null)
            {
                Avalonia.Media.Color solidPill;
                Avalonia.Media.Color surfacePill;
                Avalonia.Media.Color borderPill;
                Avalonia.Media.Color hoverPill;
                Avalonia.Media.Color pressedPill;
                Avalonia.Media.Color dividerPill;

                if (isLight)
                {
                    var tintTarget = sc.UsesWarmPaper
                        ? Avalonia.Media.Color.FromRgb(236, 229, 214)
                        : Avalonia.Media.Color.FromRgb(226, 232, 240);
                    solidPill = BlendRgb(fig, tintTarget, 0.36);
                    surfacePill = Avalonia.Media.Color.FromArgb(228, solidPill.R, solidPill.G, solidPill.B);
                    borderPill = BlendRgb(sc.AxisColor, fig, 0.55);
                    hoverPill = Avalonia.Media.Color.FromArgb(26, 15, 23, 42);
                    pressedPill = Avalonia.Media.Color.FromArgb(46, 15, 23, 42);
                    dividerPill = Avalonia.Media.Color.FromArgb(145, borderPill.R, borderPill.G, borderPill.B);
                }
                else
                {
                    var liftTarget = Avalonia.Media.Color.FromRgb(42, 56, 78);
                    solidPill = BlendRgb(fig, liftTarget, 0.24);
                    surfacePill = Avalonia.Media.Color.FromArgb(234, solidPill.R, solidPill.G, solidPill.B);
                    borderPill = BlendRgb(sc.AxisColor, Avalonia.Media.Color.FromRgb(148, 163, 184), 0.35);
                    hoverPill = Avalonia.Media.Color.FromArgb(36, 248, 250, 252);
                    pressedPill = Avalonia.Media.Color.FromArgb(62, 248, 250, 252);
                    dividerPill = Avalonia.Media.Color.FromArgb(115, 148, 163, 184);
                }

                var fgPill = sc.EnsureContrast(sc.AxisTextColor, solidPill, 5.5);
                var primarySeriesAv = sc.BroadenedLineWidth <= 0.01 && sc.BroadenedFillOpacity > 0.05
                    ? sc.BroadenedFillColor
                    : sc.BroadenedStrokeColor;
                var checkedAccent = sc.IsMonochrome
                    ? (isLight ? Avalonia.Media.Color.FromRgb(24, 24, 27) : Avalonia.Media.Color.FromRgb(228, 228, 231))
                    : sc.EnsureContrast(primarySeriesAv, solidPill, 3.2);
                var checkedFg = SpectrumColorSettings.IsLightColor(checkedAccent)
                    ? Avalonia.Media.Color.FromRgb(15, 23, 42)
                    : Avalonia.Media.Colors.White;
                var swatchColor = sc.IsMonochrome
                    ? SpectrumColorSettings.Gray(primarySeriesAv)
                    : primarySeriesAv;
                var swatchRing = isLight
                    ? Avalonia.Media.Color.FromRgb(100, 116, 139)
                    : Avalonia.Media.Color.FromRgb(203, 213, 225);

                var res = McaPlotToolbar.Resources;
                SetToolbarBrush(res, "McaToolbarSurfaceBrush", surfacePill);
                SetToolbarBrush(res, "McaToolbarBorderBrush", borderPill);
                SetToolbarBrush(res, "McaToolbarForegroundBrush", fgPill);
                SetToolbarBrush(res, "McaToolbarHoverBrush", hoverPill);
                SetToolbarBrush(res, "McaToolbarPressedBrush", pressedPill);
                SetToolbarBrush(res, "McaToolbarDividerBrush", dividerPill);
                SetToolbarBrush(res, "McaToolbarCheckedBrush", checkedAccent);
                SetToolbarBrush(res, "McaToolbarCheckedForegroundBrush", checkedFg);
                SetToolbarBrush(res, "McaToolbarSwatchBrush", swatchColor);
                SetToolbarBrush(res, "McaToolbarSwatchRingBrush", swatchRing);
            }

            if (McaCursorReadout != null)
            {
                Avalonia.Media.Color pillBg;
                Avalonia.Media.Color pillBorder;
                Avalonia.Media.Color titleFg;
                Avalonia.Media.Color mutedFg;
                Avalonia.Media.Color sepFg;
                Avalonia.Media.Color chFg;
                Avalonia.Media.Color energyFg;
                Avalonia.Media.Color countsFg;

                if (isLight)
                {
                    pillBg = sc.LegendBackgroundColor;
                    pillBorder = sc.LegendBorderColor;
                    titleFg = sc.EnsureContrast(sc.AxisTextColor, pillBg, 6.5);
                    mutedFg = sc.EnsureContrast(Avalonia.Media.Color.FromRgb(71, 85, 105), pillBg, 4.6);
                    sepFg = sc.LegendBorderColor;
                    chFg = sc.IsMonochrome
                        ? sc.EnsureContrast(Avalonia.Media.Color.FromRgb(30, 30, 30), pillBg, 5.0)
                        : sc.EnsureContrast(Avalonia.Media.Color.FromRgb(2, 132, 199), pillBg, 4.5);
                    energyFg = sc.IsMonochrome
                        ? sc.EnsureContrast(Avalonia.Media.Color.FromRgb(55, 55, 55), pillBg, 5.0)
                        : sc.EnsureContrast(Avalonia.Media.Color.FromRgb(180, 83, 9), pillBg, 4.5);
                    countsFg = sc.IsMonochrome
                        ? sc.EnsureContrast(Avalonia.Media.Color.FromRgb(20, 20, 20), pillBg, 5.0)
                        : sc.EnsureContrast(Avalonia.Media.Color.FromRgb(4, 120, 87), pillBg, 4.5);
                }
                else
                {
                    pillBg = BlendRgb(fig, Avalonia.Media.Color.FromRgb(30, 41, 59), 0.25);
                    pillBorder = BlendRgb(sc.AxisColor, Avalonia.Media.Color.FromRgb(100, 116, 139), 0.35);
                    titleFg = sc.EnsureContrast(Avalonia.Media.Color.FromRgb(248, 250, 252), pillBg, 7.0);
                    mutedFg = sc.EnsureContrast(Avalonia.Media.Color.FromRgb(148, 163, 184), pillBg, 4.6);
                    sepFg = Avalonia.Media.Color.FromRgb(71, 85, 105);
                    chFg = sc.EnsureContrast(Avalonia.Media.Color.FromRgb(56, 189, 248), pillBg, 5.0);
                    energyFg = sc.EnsureContrast(Avalonia.Media.Color.FromRgb(251, 191, 36), pillBg, 5.0);
                    countsFg = sc.EnsureContrast(Avalonia.Media.Color.FromRgb(52, 211, 153), pillBg, 5.0);
                }

                var cursorDot = sc.EnsureContrast(sc.CursorColor, pillBg, 3.0);
                var cursorRes = McaCursorReadout.Resources;
                SetToolbarBrush(cursorRes, "McaCursorBgBrush", pillBg);
                SetToolbarBrush(cursorRes, "McaCursorBorderBrush", pillBorder);
                SetToolbarBrush(cursorRes, "McaCursorDotBrush", cursorDot);
                SetToolbarBrush(cursorRes, "McaCursorTitleBrush", titleFg);
                SetToolbarBrush(cursorRes, "McaCursorMutedBrush", mutedFg);
                SetToolbarBrush(cursorRes, "McaCursorSepBrush", sepFg);
                SetToolbarBrush(cursorRes, "McaCursorChannelBrush", chFg);
                SetToolbarBrush(cursorRes, "McaCursorEnergyBrush", energyFg);
                SetToolbarBrush(cursorRes, "McaCursorCountsBrush", countsFg);
            }
        }

        private static Avalonia.Media.Color BlendRgb(Avalonia.Media.Color a, Avalonia.Media.Color b, double t)
        {
            double u = Math.Clamp(t, 0.0, 1.0);
            return Avalonia.Media.Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * u),
                (byte)Math.Round(a.G + (b.G - a.G) * u),
                (byte)Math.Round(a.B + (b.B - a.B) * u));
        }

        private static void SetToolbarBrush(IResourceDictionary resources, string key, Avalonia.Media.Color color)
        {
            if (resources.TryGetValue(key, out var existing) && existing is Avalonia.Media.SolidColorBrush scb)
            {
                scb.Color = color;
            }
            else
            {
                resources[key] = new Avalonia.Media.SolidColorBrush(color);
            }
        }

        private void OnSpectrumUpdated(McaSpectrum? spectrum)
        {
            RequestSpectrumRender();
        }

        private void OnSpectrumDisplayOptionsChanged()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                RequestSpectrumRender();
                return;
            }
            if (_linkingSelection) return;
            if (_viewModel.SelectedExpectedLine is { } selected && selected.MatchingRoi != _viewModel.SelectedRoi)
            {
                if (ViewingLines) LinkSelection(() => _viewModel.SelectedRoi = selected.MatchingRoi);
                else if (_viewModel.SelectedRoi is { } active) MatchRoi(active);
            }
            if (_rowDetails.IsOpen) RefreshRowDetails();
            bool isLog = _viewModel.IsLogScale;

            // Changing log scale requires recalculating plotted values and axes.
            if (_lastLogScale != isLog)
            {
                RenderSpectrum();
                return;
            }

            if (_plotStructureValid && _broadenedPlottable != null)
            {
                lock (PlotControl.Plot.Sync)
                {
                    if (_viewModel.CurrentSpectrum != null)
                        RebuildRoiAndFitPlottables(isLog, _viewModel.CurrentSpectrum.KeVPerChannel);
                    RebuildExpectedLinePlottables();
                    EnsurePlottableZOrder();
                }
                UpdateSeriesVisibility();
            }
            else
            {
                RenderSpectrum();
            }
        }

        private void UpdateSeriesVisibility()
        {
            lock (PlotControl.Plot.Sync)
            {
                if (_broadenedPlottable != null)
                    _broadenedPlottable.IsVisible = _viewModel.ShowBroadenedSpectrum;
                if (_rawPlottable != null)
                    _rawPlottable.IsVisible = _viewModel.ShowRawOverlay;
                foreach (var p in _roiPlottables)
                    p.IsVisible = _viewModel.ShowRoiWindows;
                foreach (var p in _gaussianFitPlottables)
                    p.IsVisible = _viewModel.ShowGaussianFits;
                foreach (var p in _expectedLinePlottables)
                    p.IsVisible = _viewModel.ShowExpectedLines && _viewModel.HasSpectrum;
                if (_markerPlottable != null)
                    _markerPlottable.IsVisible = _viewModel.ShowInteractiveMarker && _viewModel.HasSpectrum;
                SyncBroadenedLegendRepresentation(_viewModel.SpectrumColors);
            }
            SafeRefreshPlot(force: true);
        }

        private void RenderSpectrum()
        {
            var spectrum = _viewModel.CurrentSpectrum;
            if (spectrum == null)
            {
                lock (PlotControl.Plot.Sync)
                {
                    PlotControl.Plot.Clear();
                    PlotControl.Plot.Legend.ManualItems.Clear();
                    ConfigureAxisRules();
                    PlotControl.Plot.Axes.Bottom.Label.Text = "Energy (keV)";
                    PlotControl.Plot.Axes.Left.Label.Text = "Counts";
                    FitSpectrumAxes(_viewModel.MaxEnergyKeV, 100);
                    PlotControl.Plot.Legend.Alignment = Alignment.UpperRight;
                    _plotStructureValid = false;
                    _wasContinuousAcquiring = false;
                    _rawPlottable = null;
                    _broadenedPlottable = null;
                    _markerPlottable = null;
                    _roiPlottables.Clear();
                    _roiBackgroundPlottables.Clear();
                    _gaussianFitPlottables.Clear();
                    _expectedLinePlottables.Clear();
                    RebuildExpectedLinePlottables();
                    ApplySpectrumPlotThemeCore(PlotControl.Plot, _viewModel.SpectrumColors);
                    GuardAllPlottables();
                }
                ApplySpectrumChromeTheme();
                SafeRefreshPlot(force: true);
                return;
            }

            int n = spectrum.Channels;
            if (n <= 0) return;

            bool isLog = _viewModel.IsLogScale;
            bool showRaw = _viewModel.ShowRawOverlay;
            bool scaleChanged = _lastLogScale != isLog;
            var nuclide = spectrum.Nuclide ?? _viewModel.SelectedNuclide;
            string nuclideId = nuclide?.Id ?? "";
            string topology = spectrum.Metadata.Detector ?? "";

            // Finalize overlays after Stop without discarding the live viewport.
            if (_wasContinuousAcquiring && !_viewModel.IsContinuousAcquiring)
                _plotStructureValid = false;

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
                    && _lastLogScale == isLog
                    && _lastRawOverlay == showRaw
                    && _lastBroadenedSpectrum == _viewModel.ShowBroadenedSpectrum;

                if (!canUpdateInPlace)
                {
                    RebuildPlotStructure(spectrum, n, isLog, showRaw, nuclideId, topology);
                }
                else
                {
                    UpdatePlotDataInPlace(spectrum, n, isLog, showRaw);
                }
            }

            _wasContinuousAcquiring = _viewModel.IsContinuousAcquiring;
            if (scaleChanged)
                OnResetViewClicked(this, new RoutedEventArgs());
            else
                SafeRefreshPlot(force: !_viewModel.IsContinuousAcquiring);
        }

        private void UpdatePlotDataInPlace(
            McaSpectrum spectrum,
            int n,
            bool isLog,
            bool showRaw)
        {
            double maxBroadened = 0.0;
            double deltaE = spectrum.KeVPerChannel;

            for (int i = 0; i < n; i++)
            {
                _plotXs[i] = i * deltaE;

                double sCount = spectrum.SmearedCounts[i];
                double rCount = spectrum.RawCounts[i];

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

                if (_viewModel.ShowBroadenedSpectrum && _plotYsSmeared[i] > maxBroadened) maxBroadened = _plotYsSmeared[i];
                if (_viewModel.ShowRawOverlay && _plotYsRaw[i] > maxBroadened) maxBroadened = _plotYsRaw[i];
            }

            // Drop vertically to baseline at outer edge of final channel
            _plotXs[n] = n * deltaE;
            _plotYsSmeared[n] = 0.0;
            _plotYsRaw[n] = 0.0;

            if (_rawPlottable != null)
            {
                _rawPlottable.IsVisible = showRaw;
                _rawPlottable.LegendText = "Raw Unbroadened Deposition";
            }

            if (_broadenedPlottable != null)
            {
                _broadenedPlottable.IsVisible = _viewModel.ShowBroadenedSpectrum;
            }

            SyncBroadenedLegendRepresentation(_viewModel.SpectrumColors);

            PlotControl.Plot.Axes.Bottom.Label.Text = "Energy (keV)";
            string yLabelInPlace = "Counts";
            PlotControl.Plot.Axes.Left.Label.Text = isLog ? $"log₁₀({yLabelInPlace})" : yLabelInPlace;

            double yUpper = isLog 
                ? (maxBroadened > 0 ? maxBroadened * 1.15 : 1.0) 
                : Math.Max(10.0, maxBroadened * 1.15);

            ApplyAxisLimits(spectrum.MaxEnergyKeV, yUpper);

            RebuildRoiAndFitPlottables(isLog, deltaE);
            RebuildExpectedLinePlottables();

            UpdateMarkerPlottable();

            EnsurePlottableZOrder();
            GuardAllPlottables();
        }

        private void RebuildPlotStructure(
            McaSpectrum spectrum,
            int n,
            bool isLog,
            bool showRaw,
            string nuclideId,
            string topology)
        {
            PlotControl.Plot.Clear();
            PlotControl.Plot.Legend.ManualItems.Clear();

            int ptCount = n + 1;
            if (_plotXs.Length != ptCount) _plotXs = new double[ptCount];
            if (_plotYsSmeared.Length != ptCount) _plotYsSmeared = new double[ptCount];
            if (_plotYsRaw.Length != ptCount) _plotYsRaw = new double[ptCount];

            double maxBroadened = 0.0;
            double deltaE = spectrum.KeVPerChannel;

            for (int i = 0; i < n; i++)
            {
                _plotXs[i] = i * deltaE;

                double sCount = spectrum.SmearedCounts[i];
                double rCount = spectrum.RawCounts[i];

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

                if (_viewModel.ShowBroadenedSpectrum && _plotYsSmeared[i] > maxBroadened) maxBroadened = _plotYsSmeared[i];
                if (_viewModel.ShowRawOverlay && _plotYsRaw[i] > maxBroadened) maxBroadened = _plotYsRaw[i];
            }

            // Outer boundary of channel N-1 drops vertically to 0
            _plotXs[n] = n * deltaE;
            _plotYsSmeared[n] = 0.0;
            _plotYsRaw[n] = 0.0;

            // 1. MC Event-Sampled broadened pulse height stepped MCA histogram (bottom series layer so opaque fills never hide raw overlay)
            _broadenedPlottable = PlotControl.Plot.Add.ScatterLine(_plotXs, _plotYsSmeared);
            _broadenedPlottable.ConnectStyle = ScottPlot.ConnectStyle.StepHorizontal;
            _broadenedPlottable.FillY = true;
            _broadenedPlottable.FillYValue = 0.0;
            _broadenedPlottable.LegendText = "Broadened Spectrum (MC Sampled)";
            _broadenedPlottable.IsVisible = _viewModel.ShowBroadenedSpectrum;
            EnsurePlottableAxes(_broadenedPlottable);

            // 2. Raw deposition overlay (rendered above broadened fill and ROI fills)
            _rawPlottable = PlotControl.Plot.Add.ScatterLine(_plotXs, _plotYsRaw);
            _rawPlottable.ConnectStyle = ScottPlot.ConnectStyle.StepHorizontal;
            _rawPlottable.LegendText = "Raw Unbroadened Deposition";
            _rawPlottable.IsVisible = _viewModel.ShowRawOverlay;
            EnsurePlottableAxes(_rawPlottable);

            ApplyPrimarySeriesThemeCore(_viewModel.SpectrumColors);

            // 3. Shaded Quantitative ROI Spans, Background Trapezoids, and Gaussian Fit Overlays
            RebuildRoiAndFitPlottables(isLog, deltaE);


            PlotControl.Plot.Axes.Bottom.Label.Text = "Energy (keV)";
            string yLabel = "Counts";
            PlotControl.Plot.Axes.Left.Label.Text = isLog ? $"log₁₀({yLabel})" : yLabel;
            PlotControl.Plot.Legend.Alignment = Alignment.UpperRight;
            PlotControl.Plot.ShowLegend(Alignment.UpperRight);

            double yUpper = isLog 
                ? (maxBroadened > 0 ? maxBroadened * 1.15 : 1.0) 
                : Math.Max(10.0, maxBroadened * 1.15);

            ApplyAxisLimits(spectrum.MaxEnergyKeV, yUpper);
            RebuildExpectedLinePlottables();

            _markerPlottable = null;
            UpdateMarkerPlottable();

            ApplySpectrumPlotThemeCore(PlotControl.Plot, _viewModel.SpectrumColors);
            EnsurePlottableZOrder();
            GuardAllPlottables();

            _currentNuclideId = nuclideId;
            _currentTopology = topology;
            _lastLogScale = isLog;
            _lastRawOverlay = showRaw;
            _lastBroadenedSpectrum = _viewModel.ShowBroadenedSpectrum;
            _plotStructureValid = true;
        }

        private void ClearRoiAndFitPlottables()
        {
            foreach (var p in _roiPlottables)
            {
                PlotControl.Plot.PlottableList.Remove(p);
            }
            _roiPlottables.Clear();
            _roiBackgroundPlottables.Clear();

            foreach (var p in _gaussianFitPlottables)
            {
                PlotControl.Plot.PlottableList.Remove(p);
            }
            _gaussianFitPlottables.Clear();
        }

        private static Avalonia.Media.Color ParseAvaloniaColor(string? hex, Avalonia.Media.Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            return Avalonia.Media.Color.TryParse(hex, out var parsed) ? parsed : fallback;
        }

        private ScottPlot.Coordinates[] BuildRoiPeakPolygonCoordinates(RoiRecord roi, double deltaE)
        {
            int n = _plotYsSmeared.Length - 1;
            if (n <= 0 || deltaE <= 0 || roi.UpperEnergyKeV <= roi.LowerEnergyKeV)
                return Array.Empty<ScottPlot.Coordinates>();

            double xMin = Math.Max(0.0, roi.LowerEnergyKeV);
            double xMax = Math.Min(n * deltaE, roi.UpperEnergyKeV);
            if (xMax <= xMin) return Array.Empty<ScottPlot.Coordinates>();

            int startCh = Math.Clamp((int)Math.Floor(xMin / deltaE), 0, n - 1);
            int endCh = Math.Clamp((int)Math.Ceiling(xMax / deltaE) - 1, startCh, n - 1);

            var coords = new List<ScottPlot.Coordinates>((endCh - startCh + 1) * 2 + 2)
            {
                new ScottPlot.Coordinates(xMin, 0.0)
            };

            for (int ch = startCh; ch <= endCh; ch++)
            {
                double chLeft = Math.Max(xMin, ch * deltaE);
                double chRight = Math.Min(xMax, (ch + 1) * deltaE);
                if (chRight <= chLeft + 1e-9) continue;

                double y = _plotYsSmeared[ch];
                coords.Add(new ScottPlot.Coordinates(chLeft, y));
                coords.Add(new ScottPlot.Coordinates(chRight, y));
            }

            coords.Add(new ScottPlot.Coordinates(xMax, 0.0));
            return coords.Count >= 4 ? coords.ToArray() : Array.Empty<ScottPlot.Coordinates>();
        }

        private void RebuildRoiAndFitPlottables(bool isLog, double deltaE)
        {
            ClearRoiAndFitPlottables();
            var sc = _viewModel.SpectrumColors;
            double spanOpacity = sc.RoiSpanFillOpacity;
            double fitOpacity = sc.GaussianFitOpacity;
            float fitWidth = (float)sc.GaussianFitLineWidth;
            bool solidSpectrumStyle = sc.BroadenedFillOpacity >= 0.45;
            bool highlightPeakBodyBase = _viewModel.ShowBroadenedSpectrum && _plotYsSmeared.Length > 1 && deltaE > 0 && (solidSpectrumStyle || sc.UseUniformRoiColor);

            foreach (var roi in _viewModel.Rois)
            {
                var baseRoiAv = sc.UseUniformRoiColor
                    ? sc.RoiPeakColor
                    : ParseAvaloniaColor(roi.ColorHex, sc.BroadenedStrokeColor);
                var roiAv = sc.EnsureReadableAgainstData(baseRoiAv);
                var roiColor = SpectrumColorSettings.ToScottPlot(roiAv);
                bool highlightPeakBody = highlightPeakBodyBase && roi.UpperEnergyKeV > roi.LowerEnergyKeV;

                // A. Semi-transparent ROI energy range span
                var span = PlotControl.Plot.Add.HorizontalSpan(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
                span.FillStyle.Color = SpectrumColorSettings.ToScottPlot(roiAv, spanOpacity);
                span.LineStyle.Color = SpectrumColorSettings.ToScottPlot(
                    roiAv,
                    Math.Min(1.0, spanOpacity * 3.8 + (sc.UseUniformRoiColor || solidSpectrumStyle ? 0.25 : 0.12)));
                span.LineStyle.Width = (sc.UseUniformRoiColor || solidSpectrumStyle) ? 1.3f : 1.0f;
                if (roi == _viewModel.SelectedRoi)
                {
                    span.LineStyle.Width = 2.5f;
                    span.LineStyle.Color = roiColor;
                }
                span.IsVisible = _viewModel.ShowRoiWindows;
                EnsurePlottableAxes(span);
                _roiPlottables.Add(span);
                _roiBackgroundPlottables.Add(span);

                // Dotted bands show exactly which channels estimate the continuum.
                foreach (var (start, end) in new[] {
                    (roi.LeftBackgroundStartChannel, roi.LeftBackgroundEndChannel),
                    (roi.RightBackgroundStartChannel, roi.RightBackgroundEndChannel) })
                {
                    if (start < 0 || end < start) continue;
                    var backgroundSpan = PlotControl.Plot.Add.HorizontalSpan(start * deltaE, (end + 1) * deltaE);
                    backgroundSpan.FillStyle.Color = SpectrumColorSettings.ToScottPlot(roiAv, Math.Max(0.03, spanOpacity * 0.38));
                    backgroundSpan.LineStyle.Color = SpectrumColorSettings.ToScottPlot(roiAv, 0.68);
                    backgroundSpan.LineStyle.Pattern = LinePattern.Dotted;
                    backgroundSpan.LineStyle.Width = 1.0f;
                    backgroundSpan.IsVisible = _viewModel.ShowRoiWindows;
                    EnsurePlottableAxes(backgroundSpan);
                    _roiPlottables.Add(backgroundSpan);
                    _roiBackgroundPlottables.Add(backgroundSpan);
                }

                // Prominent stepped peak fill over solid/uniform-ROI spectra so peaks stand out clearly
                if (highlightPeakBody)
                {
                    var peakCoords = BuildRoiPeakPolygonCoordinates(roi, deltaE);
                    if (peakCoords.Length >= 4)
                    {
                        var peakPoly = new ScottPlot.Plottables.Polygon(peakCoords);
                        double peakFillAlpha = solidSpectrumStyle
                            ? Math.Clamp(Math.Max(0.92, sc.BroadenedFillOpacity), 0.90, 1.0)
                            : Math.Clamp(Math.Max(0.22, spanOpacity * 1.8), 0.18, 0.42);
                        peakPoly.FillColor = SpectrumColorSettings.ToScottPlot(roiAv, peakFillAlpha);
                        peakPoly.LineColor = ScottPlot.Colors.Transparent;
                        peakPoly.LineStyle.IsVisible = false;
                        peakPoly.LineWidth = 0f;
                        peakPoly.IsVisible = _viewModel.ShowRoiWindows;
                        PlotControl.Plot.Add.Plottable(peakPoly);
                        EnsurePlottableAxes(peakPoly);
                        _roiPlottables.Add(peakPoly);
                        _roiBackgroundPlottables.Add(peakPoly);
                    }
                }

                // B. Linear continuum. Zero is a valid background estimate.
                double rawLeft = roi.LeftBaselineCounts;
                double rawRight = roi.RightBaselineCounts;

                double yL_lin = rawLeft;
                double yR_lin = rawRight;

                double yL = isLog ? (yL_lin > 0 ? Math.Log10(yL_lin) : 0.0) : yL_lin;
                double yR = isLog ? (yR_lin > 0 ? Math.Log10(yR_lin) : 0.0) : yR_lin;

                // Shaded background trapezoid polygon underneath the baseline (transparent border)
                var trapCoords = new ScottPlot.Coordinates[]
                {
                    new ScottPlot.Coordinates(roi.LowerEnergyKeV, 0.0),
                    new ScottPlot.Coordinates(roi.LowerEnergyKeV, yL),
                    new ScottPlot.Coordinates(roi.UpperEnergyKeV, yR),
                    new ScottPlot.Coordinates(roi.UpperEnergyKeV, 0.0)
                };
                var trapPoly = new ScottPlot.Plottables.Polygon(trapCoords);
                trapPoly.FillColor = highlightPeakBody && solidSpectrumStyle
                    ? SpectrumColorSettings.ToScottPlot(BlendRgb(roiAv, sc.DataBackgroundColor, 0.65), 0.78)
                    : SpectrumColorSettings.ToScottPlot(roiAv, Math.Max(0.05, spanOpacity * 0.68));
                trapPoly.LineColor = ScottPlot.Colors.Transparent;
                trapPoly.LineWidth = 0f;
                trapPoly.IsVisible = _viewModel.ShowRoiWindows;
                PlotControl.Plot.Add.Plottable(trapPoly);
                EnsurePlottableAxes(trapPoly);
                _roiPlottables.Add(trapPoly);
                _roiBackgroundPlottables.Add(trapPoly);

                // Dashed continuum underneath the fixed integration window.
                var baseLine = PlotControl.Plot.Add.ScatterLine(
                    new double[] { roi.LowerEnergyKeV, roi.UpperEnergyKeV },
                    new double[] { yL, yR }
                );
                baseLine.Color = highlightPeakBody && solidSpectrumStyle
                    ? SpectrumColorSettings.ToScottPlot(BlendRgb(roiAv, sc.AxisTextColor, 0.55), 0.94)
                    : roiColor.WithAlpha(0.85f);
                baseLine.LinePattern = LinePattern.Dashed;
                baseLine.LineWidth = 1.5f;
                baseLine.IsVisible = _viewModel.ShowRoiWindows;
                EnsurePlottableAxes(baseLine);
                _roiPlottables.Add(baseLine);
                _roiBackgroundPlottables.Add(baseLine);

                // C. Photopeak Gaussian Fit Curve: y(E) = B(E) + A*exp(-0.5*((E - mu)/sigma)^2)
                double fitAmp = roi.FitAmplitude;
                double fitMean = roi.FitMeanEnergyKeV > 0 ? roi.FitMeanEnergyKeV : roi.CentroidEnergyKeV;
                double fitSigma = roi.FitSigmaKeV > 0 ? roi.FitSigmaKeV : (roi.FwhmKeV > 0 ? roi.FwhmKeV / 2.354820045 : 0.0);

                if (fitAmp <= 0 && roi.NetCounts > 0 && fitSigma > 0)
                {
                    fitAmp = roi.NetCounts / (fitSigma * Math.Sqrt(2 * Math.PI)) * deltaE;
                }

                if (roi.CanShowPeakShape && fitAmp > 0 && fitSigma > 0 && roi.UpperEnergyKeV > roi.LowerEnergyKeV)
                {
                    const int fitPts = 60;
                    double[] fitXs = new double[fitPts];
                    double[] fitYs = new double[fitPts];
                    double eSpan = roi.UpperEnergyKeV - roi.LowerEnergyKeV;
                    // Keep the ROI endpoints and sample the Gaussian mean exactly.
                    double meanFraction = (fitMean - roi.LowerEnergyKeV) / eSpan;
                    int meanSample = meanFraction > 0.0 && meanFraction < 1.0
                        ? Math.Clamp((int)Math.Round(meanFraction * (fitPts - 1)), 1, fitPts - 2)
                        : -1;

                    for (int p = 0; p < fitPts; p++)
                    {
                        double e = p == meanSample ? fitMean : roi.LowerEnergyKeV + (p / (double)(fitPts - 1)) * eSpan;
                        fitXs[p] = e;
                        double frac = (e - roi.LowerEnergyKeV) / eSpan;
                        double bLin = yL_lin + frac * (yR_lin - yL_lin);
                        double gLin = fitAmp * Math.Exp(-0.5 * Math.Pow((e - fitMean) / fitSigma, 2));
                        double totalLin = bLin + gLin;

                        fitYs[p] = isLog ? (totalLin > 0 ? Math.Log10(totalLin) : 0.0) : totalLin;
                    }

                    if (highlightPeakBody && solidSpectrumStyle)
                    {
                        var fitCasing = PlotControl.Plot.Add.ScatterLine(fitXs, fitYs);
                        fitCasing.Color = SpectrumColorSettings.ToScottPlot(sc.DataBackgroundColor, 0.85);
                        fitCasing.LineWidth = fitWidth + 2.0f;
                        fitCasing.LegendText = string.Empty;
                        fitCasing.IsVisible = _viewModel.ShowGaussianFits;
                        EnsurePlottableAxes(fitCasing);
                        _gaussianFitPlottables.Add(fitCasing);
                    }

                    var fitLine = PlotControl.Plot.Add.ScatterLine(fitXs, fitYs);
                    fitLine.Color = SpectrumColorSettings.ToScottPlot(roiAv, fitOpacity);
                    fitLine.LineWidth = fitWidth;
                    fitLine.LegendText = _viewModel.Rois.Count <= 3 ? $"{roi.Label} Gaussian Fit"
                        : _gaussianFitPlottables.Count == 0 ? "Gaussian fits" : "";
                    fitLine.IsVisible = _viewModel.ShowGaussianFits;
                    EnsurePlottableAxes(fitLine);
                    _gaussianFitPlottables.Add(fitLine);
                }

                // Expected regions and unresolved groups have no measured centroid.
                if (roi.CanShowPeakShape)
                {
                    var centroidLine = PlotControl.Plot.Add.VerticalLine(roi.CentroidEnergyKeV);
                    centroidLine.Color = roiColor.WithAlpha(highlightPeakBody ? 0.95f : 0.88f);
                    centroidLine.LinePattern = LinePattern.Dotted;
                    centroidLine.LineWidth = (sc.UseUniformRoiColor || solidSpectrumStyle) ? 1.5f : 1.25f;
                    centroidLine.IsVisible = _viewModel.ShowRoiWindows;
                    EnsurePlottableAxes(centroidLine);
                    _roiPlottables.Add(centroidLine);
                }

            }
        }

        // Room for the longest swatch ("Broadened Spectrum (MC Sampled)") and its margins.
        private const double LegendWidth = 260;

        private static double RoiLabelEnergy(RoiRecord roi) => roi.CanShowPeakShape
            ? roi.CentroidEnergyKeV : (roi.LowerEnergyKeV + roi.UpperEnergyKeV) / 2;

        private bool UnderLegend(double center, double halfWidth, double plotWidth) =>
            PlotControl.Plot.Legend.Alignment == Alignment.UpperLeft
                ? center - halfWidth < LegendWidth
                : center + halfWidth > plotWidth - LegendWidth;

        // Each ROI keeps its window and centroid. Reserve a separate lane below
        // expected-energy badges, and give the selected window first choice.
        private void RebuildRoiLabels()
        {
            var plot = PlotControl.Plot;
            foreach (var label in _roiLabels) plot.PlottableList.Remove(label);
            _roiLabels.Clear();
            if (!_viewModel.HasSpectrum || !_viewModel.ShowRoiWindows) return;
            var limits = plot.Axes.GetLimits();
            if (limits.Right <= limits.Left || limits.Top <= 0) return;
            var sc = _viewModel.SpectrumColors;
            var text = sc.EnsureContrast(sc.RoiLabelTextColor, sc.DataBackgroundColor, sc.OverlayMinContrast);
            double width = Math.Max(500, PlotControl.Bounds.Width - 110);
            double height = Math.Max(90, PlotControl.Bounds.Height - 70);
            double offset = _viewModel.ShowExpectedLines ? 68 : 14;
            var reserved = new List<(double Left, double Right)>();
            foreach (var roi in _viewModel.Rois.OrderByDescending(r => r == _viewModel.SelectedRoi)
                         .ThenByDescending(r => r.HasDetectedPeak).ThenByDescending(r => r.NetCounts))
            {
                double energy = RoiLabelEnergy(roi);
                if (energy < limits.Left || energy > limits.Right) continue;
                bool selected = roi == _viewModel.SelectedRoi;
                string caption = $"{(selected ? "> " : "")}ROI {roi.Id}  ·  {roi.NetCounts:N0} net";
                double half = caption.Length * 3.7 + 8;
                double pixel = (energy - limits.Left) * width / (limits.Right - limits.Left);
                double center = Math.Clamp(pixel, half, width - half);
                if (reserved.Any(r => center + half > r.Left && center - half < r.Right)) continue;
                double top = offset;
                if (UnderLegend(center, half, width))
                {
                    // ScottPlot draws its legend over annotations. Use the space below
                    // its rows, or omit a low-priority caption on a very short chart.
                    int rows = (_viewModel.ShowRawOverlay ? 1 : 0) + (_viewModel.ShowBroadenedSpectrum ? 1 : 0)
                        + (_viewModel.ShowGaussianFits ? 1 : 0);
                    top = Math.Max(top, 24 + 22 * rows);
                    if (!selected && top + 24 > height) continue;
                }
                reserved.Add((center - half, center + half));
                var color = sc.UseUniformRoiColor ? sc.RoiPeakColor : ParseAvaloniaColor(roi.ColorHex, sc.BroadenedStrokeColor);
                var label = plot.Add.Text(caption, limits.Left + center / width * (limits.Right - limits.Left),
                    limits.Top * (1 - top / height));
                label.LabelFontSize = 11f;
                label.LabelFontColor = SpectrumColorSettings.ToScottPlot(text);
                label.LabelBackgroundColor = SpectrumColorSettings.ToScottPlot(sc.DataBackgroundColor, 0.96);
                label.LabelBorderColor = SpectrumColorSettings.ToScottPlot(sc.EnsureReadableAgainstData(color));
                label.LabelBorderWidth = selected ? 2 : 1;
                label.LabelBorderRadius = 3;
                label.LabelPadding = 3;
                label.LabelBold = selected;
                label.LabelAlignment = Alignment.UpperCenter;
                EnsurePlottableAxes(label);
                _roiLabels.Add(label);
            }
        }

        private void ClearExpectedLinePlottables()
        {
            foreach (var p in _expectedLinePlottables)
            {
                PlotControl.Plot.PlottableList.Remove(p);
            }
            _expectedLinePlottables.Clear();
        }

        private void RebuildExpectedLinePlottables()
        {
            RebuildEnergyMarkers();
            // Place count badges above the markers on every redraw, including resize and axis drag.
            RebuildRoiLabels();
        }

        private void RebuildEnergyMarkers()
        {
            ClearExpectedLinePlottables();

            PlotControl.Plot.Legend.Alignment = Alignment.UpperRight;
            if (!_viewModel.HasSpectrum) return;

            var selectedLine = _viewModel.ShowExpectedLines ? _viewModel.SelectedExpectedLine : null;

            // Reserve enough horizontal space for compact energy badges in two staggered lanes.
            var limits = PlotControl.Plot.Axes.GetLimits();
            double xMin = limits.Left;
            double xMax = limits.Right;
            double xSpan = (xMax > xMin) ? (xMax - xMin) : (_viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV);
            if (xSpan <= 0.0 || double.IsNaN(xSpan)) xSpan = 3000.0;

            double plotWidthPx = PlotControl.Bounds.Width > 150 ? PlotControl.Bounds.Width - 110 : 600;
            double minDeltaKeV = xSpan * (70.0 / plotWidthPx);
            double fullSpan = _viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV;
            bool isZoomedIn = xSpan <= fullSpan / 4.0;
            // A selected ROI still needs its label when expected lines are hidden.
            double priority = selectedLine?.EnergyKeV ?? (_viewModel.ShowRoiWindows && _viewModel.SelectedRoi is { } roi
                ? RoiLabelEnergy(roi) : double.NaN);
            if (priority <= xMax && priority >= xMax - xSpan * ((LegendWidth + 80) / plotWidthPx))
                PlotControl.Plot.Legend.Alignment = Alignment.UpperLeft;
            if (!_viewModel.ShowExpectedLines) return;
            var lines = _viewModel.ExpectedEmissionLines.Where(l => l.EnergyKeV > 0.0).ToList();

            var labelCandidates = lines
                .Where(l => l.EnergyKeV >= xMin && l.EnergyKeV <= xMax)
                .Where(l => l == selectedLine || isZoomedIn ||
                    (l.YieldPercent >= 5.0 && (l.TransitionType == "Photopeak" || l.TransitionType == "Annihilation")))
                .OrderByDescending(l => l == selectedLine)
                .ThenByDescending(l => l.MatchingRoi != null && l.MatchingRoi == _viewModel.SelectedRoi)
                .ThenByDescending(l => l.YieldPercent)
                .ThenBy(l => l.EnergyKeV);
            var labeledEnergies = new[] { new List<double>(), new List<double>() };
            var labelLanes = new Dictionary<int, int>();
            int nextLane = 0;

            foreach (var line in labelCandidates)
            {
                if (line != selectedLine && PlotControl.Bounds.Width > 150 &&
                    UnderLegend((line.EnergyKeV - xMin) * plotWidthPx / xSpan, 35, plotWidthPx)) continue;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    int lane = (nextLane + attempt) % 2;
                    if (labeledEnergies[lane].Any(e => Math.Abs(e - line.EnergyKeV) < minDeltaKeV)) continue;
                    labeledEnergies[lane].Add(line.EnergyKeV);
                    labelLanes.Add(line.Id, lane);
                    nextLane = 1 - lane;
                    break;
                }
            }

            // 3. Render vertical lines and labels
            var sc = _viewModel.SpectrumColors;
            double opacityScale = Math.Clamp(sc.ExpectedLineOpacity, 0.25, 1.0);
            var selHighlightAv = sc.EnsureReadableAgainstData(
                Avalonia.Media.Color.Parse(sc.IsLightCanvas ? "#C026D3" : "#E879F9"),
                sc.OverlayMinContrast);
            var badgeBgAv = sc.ExpectedBadgeBackgroundColor;
            var badgeTextAv = sc.EnsureContrast(sc.ExpectedBadgeTextColor, badgeBgAv, sc.OverlayMinContrast);
            var badgeBgSc = SpectrumColorSettings.ToScottPlot(badgeBgAv);
            var badgeTextSc = SpectrumColorSettings.ToScottPlot(badgeTextAv);

            foreach (var line in lines.OrderBy(l => l == selectedLine))
            {
                var vLine = PlotControl.Plot.Add.VerticalLine(line.EnergyKeV);
                Avalonia.Media.Color rawLineAv;
                if (sc.IsMonochrome)
                {
                    rawLineAv = sc.ExpectedLineColor;
                }
                else if (line.TransitionType is "Annihilation" or "X-Ray" or "Cascade Sum")
                {
                    rawLineAv = ParseAvaloniaColor(line.LineColorHex, sc.ExpectedLineColor);
                }
                else
                {
                    rawLineAv = sc.ExpectedLineColor;
                }

                bool isMinor = line.YieldPercent < 5.0 && line.TransitionType != "Cascade Sum";
                bool isXRay = line.TransitionType == "X-Ray";
                bool isCascadeSum = line.TransitionType == "Cascade Sum";
                bool isSelected = line == selectedLine;

                var lineAv = isSelected ? selHighlightAv : sc.EnsureReadableAgainstData(rawLineAv, sc.OverlayMinContrast);
                var baseColor = SpectrumColorSettings.ToScottPlot(lineAv);

                if (isSelected)
                {
                    vLine.Color = baseColor;
                    vLine.LineWidth = 2.5f;
                    vLine.LinePattern = LinePattern.Solid;
                }
                else if (isMinor || isXRay)
                {
                    // Style minor lines and X-rays with lighter alpha scaled by theme opacity so they don't overpower photopeaks
                    vLine.Color = baseColor.WithAlpha((float)(0.42 * opacityScale));
                    vLine.LineWidth = 1.0f;
                    vLine.LinePattern = LinePattern.Dotted;
                }
                else if (isCascadeSum)
                {
                    vLine.Color = baseColor.WithAlpha((float)(0.68 * opacityScale));
                    vLine.LineWidth = 1.2f;
                    vLine.LinePattern = LinePattern.Dashed;
                }
                else
                {
                    vLine.Color = baseColor.WithAlpha((float)opacityScale);
                    vLine.LineWidth = 1.3f;
                    vLine.LinePattern = LinePattern.Solid;
                }

                if (labelLanes.TryGetValue(line.Id, out int labelLane))
                {
                    vLine.Text = isSelected ? $"> {line.EnergyKeV:F1}" : $"{line.EnergyKeV:F1}";
                    vLine.LabelOppositeAxis = true;
                    // Keep both badge lanes inside the canvas, below the top border.
                    vLine.LabelOffsetY = 18.0f + labelLane * 26.0f;
                    vLine.LabelFontSize = isSelected ? 11.0f : 9.0f;
                    vLine.LabelBold = true;
                    if (isSelected)
                    {
                        var selFontAv = sc.EnsureContrast(Avalonia.Media.Colors.White, lineAv, 4.5);
                        vLine.LabelFontColor = SpectrumColorSettings.ToScottPlot(selFontAv);
                        vLine.LabelBackgroundColor = baseColor;
                    }
                    else
                    {
                        vLine.LabelFontColor = badgeTextSc;
                        vLine.LabelBackgroundColor = badgeBgSc;
                    }
                    vLine.LabelBorderColor = baseColor;
                    vLine.LabelBorderWidth = 1;
                }
                else
                {
                    vLine.Text = string.Empty;
                }

                vLine.IsVisible = _viewModel.ShowExpectedLines;
                vLine.ExcludeFromLegend = true;
                EnsurePlottableAxes(vLine);
                _expectedLinePlottables.Add(vLine);
            }
        }

        private void ApplyAxisLimits(double maxEnergyKeV, double yUpper)
        {
            if (!_viewModel.IsContinuousAcquiring && !_wasContinuousAcquiring)
            {
                FitSpectrumAxes(maxEnergyKeV, yUpper);
            }
            else if (_axisMaxEnergyKeV != maxEnergyKeV)
            {
                // Live count and ROI updates preserve the viewport. A new energy range needs new X limits.
                PlotControl.Plot.Axes.SetLimitsX(0, maxEnergyKeV);
                _axisMaxEnergyKeV = maxEnergyKeV;
            }
        }

        private void FitSpectrumAxes(double maxEnergyKeV, double yUpper)
        {
            PlotControl.Plot.Axes.SetLimits(0, maxEnergyKeV, 0, yUpper);
            _axisMaxEnergyKeV = maxEnergyKeV;
        }

        private void OnResetViewClicked(object? sender, RoutedEventArgs e)
        {
            lock (PlotControl.Plot.Sync)
            {
                var spectrum = _viewModel.CurrentSpectrum;
                if (spectrum == null)
                {
                    FitSpectrumAxes(_viewModel.MaxEnergyKeV, 100);
                }
                else
                {
                    bool isLog = _viewModel.IsLogScale;

                    double maxB = 0.0;
                    for (int i = 0; i < spectrum.Channels; i++)
                    {
                        double sCount = spectrum.SmearedCounts[i];
                        double rCount = spectrum.RawCounts[i];

                        double yS = isLog ? (sCount > 0 ? Math.Log10(sCount) : 0.0) : sCount;
                        double yR = isLog ? (rCount > 0 ? Math.Log10(rCount) : 0.0) : rCount;

                        if (_viewModel.ShowBroadenedSpectrum && yS > maxB) maxB = yS;
                        if (_viewModel.ShowRawOverlay && yR > maxB) maxB = yR;
                    }
                    double yUpper = maxB > 0 ? maxB * 1.15 : 1.0;
                    FitSpectrumAxes(spectrum.MaxEnergyKeV, yUpper);
                }
                RebuildExpectedLinePlottables();
                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnPlotKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down)) return;

            // Intercept ScottPlot's default pan so Up raises peaks relative to the zero baseline.
            e.Handled = true;
            ZoomY(zoomIn: e.Key == Key.Up);
        }

        private void OnPlotPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            e.Handled = true; // Lock horizontal axis by intercepting event before ScottPlot
            ZoomY(zoomIn: e.Delta.Y > 0);
        }

        private void ZoomY(bool zoomIn)
        {
            lock (PlotControl.Plot.Sync)
            {
                double factor = zoomIn ? 1.25 : (1.0 / 1.25);
                var limits = PlotControl.Plot.Axes.GetLimits();
                if (_viewModel.IsLogScale)
                {
                    double currentTop = Math.Max(0.5, limits.Top);
                    double newTop = Math.Max(0.5, currentTop / factor);
                    PlotControl.Plot.Axes.SetLimitsY(0, newTop);
                }
                else
                {
                    PlotControl.Plot.Axes.SetLimitsY(0, Math.Max(1, limits.Top / factor));
                }
                RebuildRoiLabels();
                GuardAllPlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnPlotPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(PlotControl).Properties;
            if (!props.IsLeftButtonPressed) return;

            var pos = e.GetPosition(PlotControl);
            var dataRect = PlotControl.Plot.RenderManager.LastRender.DataRect;
            if (dataRect.Width <= 0 || dataRect.Height <= 0) return;

            // Near bottom X-axis: below dataRect.Bottom or within bottom 12px margin
            bool nearXAxis = pos.Y >= (dataRect.Bottom - 8) && pos.X >= dataRect.Left && pos.X <= dataRect.Right;

            // Near left Y-axis: left of dataRect.Left or within left 16px margin
            bool nearYAxis = pos.X <= (dataRect.Left + 16) && pos.Y >= dataRect.Top && pos.Y <= dataRect.Bottom;

            if (nearXAxis)
            {
                _isDraggingXAxis = true;
                _axisDragStartPos = pos;
                var limits = PlotControl.Plot.Axes.GetLimits();
                _axisDragStartXMax = limits.Right;
                _axisDragStartXMin = limits.Left;
                double initialSpan = Math.Max(1.0, _axisDragStartXMax - _axisDragStartXMin);
                if (_viewModel.ShowInteractiveMarker && (_viewModel.HasSpectrum || _viewModel.MarkerEnergyKeV > 0) &&
                    _viewModel.MarkerEnergyKeV >= 0)
                {
                    _axisDragHasMarker = true;
                    _axisDragStartMarkerX = _viewModel.MarkerEnergyKeV;
                    _axisDragStartMarkerAlpha = Math.Clamp((_axisDragStartMarkerX - _axisDragStartXMin) / initialSpan, 0.0, 1.0);
                }
                else
                {
                    _axisDragHasMarker = false;
                }
                e.Pointer.Capture(PlotControl);
                e.Handled = true;
            }
            else if (nearYAxis)
            {
                _isDraggingYAxis = true;
                _axisDragStartPos = pos;
                _axisDragStartYMax = PlotControl.Plot.Axes.GetLimits().Top;
                e.Pointer.Capture(PlotControl);
                e.Handled = true;
            }
            else if (pos.X >= dataRect.Left && pos.X <= dataRect.Right && pos.Y >= dataRect.Top && pos.Y <= dataRect.Bottom)
            {
                PlotControl.Focus();
                var limits = PlotControl.Plot.Axes.GetLimits();
                if (!_viewModel.HasSpectrum || limits.Right <= limits.Left) return;
                double energy = limits.Left + (pos.X - dataRect.Left) / dataRect.Width * (limits.Right - limits.Left);
                if (SelectPeakButton.IsChecked == true)
                {
                    e.Handled = true;
                    SelectAtEnergy(energy);
                }
                else if (_viewModel.ShowInteractiveMarker) _viewModel.SnapMarkerToEnergy(energy);
            }
        }

        private void OnPlotPointerMoved(object? sender, PointerEventArgs e)
        {
            var pos = e.GetPosition(PlotControl);
            var dataRect = PlotControl.Plot.RenderManager.LastRender.DataRect;

            if (!_isDraggingXAxis && !_isDraggingYAxis)
            {
                if (dataRect.Width > 0 && dataRect.Height > 0)
                {
                    if (pos.Y >= (dataRect.Bottom - 8) && pos.X >= dataRect.Left && pos.X <= dataRect.Right)
                    {
                        PlotControl.Cursor = new Cursor(StandardCursorType.SizeWestEast);
                        return;
                    }
                    if (pos.X <= (dataRect.Left + 16) && pos.Y >= dataRect.Top && pos.Y <= dataRect.Bottom)
                    {
                        PlotControl.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
                        return;
                    }
                }
                PlotControl.Cursor = Cursor.Default;
                return;
            }

            if (_isDraggingXAxis)
            {
                e.Handled = true;
                double maxEnergy = _viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV;
                if (maxEnergy <= 0 || double.IsNaN(maxEnergy) || double.IsInfinity(maxEnergy)) maxEnergy = 3000.0;

                double deltaX = pos.X - _axisDragStartPos.X;
                // Scale the visible interval about the interactive marker (if active) or center.
                double scaleFactor = Math.Pow(2.0, -deltaX / 160.0);
                double initialSpan = Math.Max(1.0, _axisDragStartXMax - _axisDragStartXMin);
                double newSpan = Math.Clamp(initialSpan * scaleFactor, 1.0, maxEnergy);

                double left, right;
                if (_axisDragHasMarker && _axisDragStartMarkerX >= 0 && _axisDragStartMarkerX <= maxEnergy)
                {
                    left = _axisDragStartMarkerX - _axisDragStartMarkerAlpha * newSpan;
                    right = _axisDragStartMarkerX + (1.0 - _axisDragStartMarkerAlpha) * newSpan;
                }
                else
                {
                    double center = (_axisDragStartXMax + _axisDragStartXMin) / 2;
                    double halfSpan = newSpan / 2;
                    left = center - halfSpan;
                    right = center + halfSpan;
                }

                if (left < 0)
                {
                    left = 0;
                    right = Math.Min(maxEnergy, left + newSpan);
                }
                if (right > maxEnergy)
                {
                    right = maxEnergy;
                    left = Math.Max(0, right - newSpan);
                }

                lock (PlotControl.Plot.Sync)
                {
                    PlotControl.Plot.Axes.SetLimitsX(left, right);
                    GuardAllPlottables();
                    RebuildExpectedLinePlottables();
                }
                SafeRefreshPlot(force: true);
            }
            else if (_isDraggingYAxis)
            {
                e.Handled = true;
                double deltaY = pos.Y - _axisDragStartPos.Y;
                // Scale the visible interval with baseline pinned at 0.
                double scaleFactor = Math.Pow(2.0, deltaY / 130.0);

                lock (PlotControl.Plot.Sync)
                {
                    if (_viewModel.IsLogScale)
                    {
                        double newTop = Math.Max(0.5, _axisDragStartYMax * scaleFactor);
                        PlotControl.Plot.Axes.SetLimitsY(0, newTop);
                    }
                    else
                    {
                        PlotControl.Plot.Axes.SetLimitsY(0, Math.Max(1, _axisDragStartYMax * scaleFactor));
                    }
                    RebuildRoiLabels();
                    GuardAllPlottables();
                }
                SafeRefreshPlot(force: true);
            }
        }

        private void OnPlotPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (_isDraggingXAxis || _isDraggingYAxis)
            {
                _isDraggingXAxis = false;
                _isDraggingYAxis = false;
                e.Pointer.Capture(null);
                e.Handled = true;
                PlotControl.Cursor = Cursor.Default;
            }
        }

        private void ZoomX(double factor)
        {
            lock (PlotControl.Plot.Sync)
            {
                double maxEnergy = _viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV;
                if (maxEnergy <= 0 || double.IsNaN(maxEnergy) || double.IsInfinity(maxEnergy)) maxEnergy = 3000.0;

                var limits = PlotControl.Plot.Axes.GetLimits();
                double currentSpan = limits.Right - limits.Left;
                if (currentSpan <= 0 || currentSpan > maxEnergy || double.IsNaN(currentSpan)) currentSpan = maxEnergy;
                double newSpan = Math.Clamp(currentSpan / factor, 1.0, maxEnergy);
                double left, right;
                if (_viewModel.ShowInteractiveMarker && (_viewModel.HasSpectrum || _viewModel.MarkerEnergyKeV > 0) &&
                    _viewModel.MarkerEnergyKeV >= limits.Left && _viewModel.MarkerEnergyKeV <= limits.Right)
                {
                    double marker = _viewModel.MarkerEnergyKeV;
                    double alpha = Math.Clamp((marker - limits.Left) / currentSpan, 0.0, 1.0);
                    left = marker - alpha * newSpan;
                    right = marker + (1.0 - alpha) * newSpan;
                }
                else
                {
                    double center = (limits.Left + limits.Right) / 2;
                    double halfSpan = newSpan / 2;
                    left = center - halfSpan;
                    right = center + halfSpan;
                }
                if (left < 0)
                {
                    left = 0;
                    right = Math.Min(maxEnergy, left + newSpan);
                }
                if (right > maxEnergy)
                {
                    right = maxEnergy;
                    left = Math.Max(0, right - newSpan);
                }
                PlotControl.Plot.Axes.SetLimitsX(left, right);
                GuardAllPlottables();
                RebuildExpectedLinePlottables();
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

        private void OnGain1000Click(object? sender, RoutedEventArgs e)
        {
            _ = ApplyPresetAsync("Set MCA maximum to 1,000 keV", vm => vm.MaxEnergyKeV = 1000.0);
        }

        private void OnGain2000Click(object? sender, RoutedEventArgs e)
        {
            _ = ApplyPresetAsync("Set MCA maximum to 2,000 keV", vm => vm.MaxEnergyKeV = 2000.0);
        }

        private void OnGain3000Click(object? sender, RoutedEventArgs e)
        {
            _ = ApplyPresetAsync("Set MCA maximum to 3,000 keV", vm => vm.MaxEnergyKeV = 3000.0);
        }

        // Avalonia sends repeated KeyDown events while a key is held. Allow repeating
        // cursor/zoom steps, but never start a second operation or toggle back.
        private readonly HashSet<Key> _pressedShortcuts = new();

        private void OnWindowKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Handled || _reviewOpen || _setupDialog != null || MainMenuBar.IsOpen ||
                ColumnPresetButton.Flyout?.IsOpen == true || CollapsedExportButton.Flyout?.IsOpen == true ||
                _peakCandidates.IsOpen || _rowDetails.IsOpen ||
                CompactDisplayButton.Flyout?.IsOpen == true || StatusDetailsButton.Flyout?.IsOpen == true || _palette?.IsOpen == true ||
                ViewportDock2D.HasOpenFlyout || SchematicInspector.HasOpenFlyout ||
                ViewportDock3D.HasOpenFlyout || ParticleFilters.Flyout?.IsOpen == true || SpectrumExportButton.Flyout?.IsOpen == true ||
                PeakToolsButton.Flyout?.IsOpen == true || BtnSpectrumThemeColors.Flyout?.IsOpen == true ||
                e.Source is Visual popupChild && TopLevel.GetTopLevel(popupChild) is Avalonia.Controls.Primitives.PopupRoot)
                return;

            var source = e.Source as Visual;
            var combo = source as ComboBox ?? source?.FindAncestorOfType<ComboBox>();
            if (combo?.IsDropDownOpen == true) return;

            if (e.Key == Key.Escape && _viewModel.IsSimulationBusy)
            {
                Dispatch("Stop");
                e.Handled = true;
                return;
            }

            bool mca = MainTabControl.SelectedIndex == 0;
            if (MainTabControl.SelectedIndex == 3 && _commands["Find"].Gesture!.Matches(e))
            {
                e.Handled = true;
                if (_pressedShortcuts.Add(e.Key)) Dispatch("Find");
                return;
            }
            if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None && MainTabControl.SelectedIndex is 0 or 1)
            {
                e.Handled = true;
                if (_pressedShortcuts.Add(e.Key)) Dispatch(mca ? "Run" : "Trace");
                return;
            }
            if (combo != null || source?.GetSelfAndVisualAncestors().Any(v =>
                    v is TextBox or AutoCompleteBox or NumericUpDown or ListBox or ListBoxItem or MenuItem) == true)
                return;

            // InputGesture supplies the displayed hint. Route it here only, without
            // registering a second hotkey on either copy of the export menu.
            var export = ResultExports.FirstOrDefault(x => x.Gesture?.Matches(e) == true);
            if (export != null)
            {
                e.Handled = true;
                if (_pressedShortcuts.Add(e.Key)) _ = ExportResultAsync(export);
                return;
            }

            if (e.KeyModifiers == KeyModifiers.Control)
            {
                var key = e.Key is >= Key.NumPad1 and <= Key.NumPad6 ? Key.D1 + (e.Key - Key.NumPad1) : e.Key;
                if (_setupKeys.TryGetValue(key, out var command))
                {
                    e.Handled = true;
                    if (_pressedShortcuts.Add(e.Key)) Dispatch(command);
                }
                return;
            }

            if (!mca) return;
            if (e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                if (_pressedShortcuts.Add(e.Key)) Dispatch(_viewModel.IsContinuousAcquiring ? "Stop" : "Continuous");
                return;
            }

            if (source == null || !(source == PlotControl || PlotControl.IsVisualAncestorOf(source) ||
                source == McaPlotToolbar || McaPlotToolbar.IsVisualAncestorOf(source))) return;
            if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;

            switch (e.Key)
            {
                case Key.Escape when SelectPeakButton.IsChecked == true:
                    SetPeakMode(false);
                    break;
                case Key.Enter when SelectPeakButton.IsChecked == true && _viewModel.ShowInteractiveMarker:
                    SelectAtEnergy(_viewModel.MarkerEnergyKeV);
                    break;
                case Key.A when e.KeyModifiers == KeyModifiers.None:
                    Dispatch("Fit");
                    break;
                case Key.L when e.KeyModifiers == KeyModifiers.None:
                    if (_pressedShortcuts.Add(e.Key)) Dispatch("LogY");
                    break;
                case Key.Add or Key.OemPlus:
                    ZoomX(1.25);
                    break;
                case Key.Subtract or Key.OemMinus:
                    ZoomX(1.0 / 1.25);
                    break;
                case Key.Left or Key.Right when _viewModel.ShowInteractiveMarker && _viewModel.HasSpectrum:
                    int step = e.KeyModifiers == KeyModifiers.Shift ? 10 : 1;
                    _viewModel.NudgeMarker(e.Key == Key.Left ? -step : step);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }

        private void OnContinuousButtonClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Continuous");
        }

        private void OnRunButtonClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Run");
        }

        private void OnClearButtonClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("ClearSpectrum");
        }

        private void OnStopButtonClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Stop");
        }

        private void OnRoiSelected(RoiRecord? roi)
        {
            if (_linkingSelection) return;
            if (roi != null) MatchRoi(roi);
            OnSpectrumDisplayOptionsChanged();
        }

        private void ZoomToRoi(RoiRecord roi)
        {
            if (_viewModel.CurrentSpectrum == null) return;
            lock (PlotControl.Plot.Sync)
            {
                double margin = Math.Max(30.0, roi.FwhmKeV * 2.5);
                double xMin = Math.Max(0, roi.LowerEnergyKeV - margin);
                double xMax = Math.Min(_viewModel.CurrentSpectrum.MaxEnergyKeV, roi.UpperEnergyKeV + margin);
                PlotControl.Plot.Axes.SetLimitsX(xMin, xMax);
                GuardAllPlottables();
                RebuildExpectedLinePlottables();
            }
            SafeRefreshPlot(force: true);
        }

        private void OnAddRoiClicked(object? sender, RoutedEventArgs e)
        {
            AddManualWindow();
        }

        private void OnClearRoisClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("ClearRois");
        }

        private void OnRemoveRoiClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is RoiRecord roi)
            {
                if (_viewModel.CanEditParameters) _viewModel.RemoveRoi(roi);
            }
        }

        private void OnToolbarRoiTextBoxKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                AddManualWindow();
                e.Handled = true;
            }
        }

        private void OnRoiBoundaryTextBoxKeyDown(object? sender, KeyEventArgs e)
        {
            if (sender is not TextBox box || box.DataContext is not RoiRecord roi) return;

            if (e.Key == Key.Enter)
            {
                CommitRoiBoundaryEdit(box, roi);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                RevertRoiBoundaryEdit(box, roi);
                e.Handled = true;
            }
        }

        private void OnRoiBoundaryTextBoxLostFocus(object? sender, RoutedEventArgs e)
        {
            if (sender is not TextBox box || box.DataContext is not RoiRecord roi) return;
            CommitRoiBoundaryEdit(box, roi);
        }

        private void OnRoiBoundaryTextBoxGotFocus(object? sender, GotFocusEventArgs e)
        {
            if (sender is TextBox box && box.DataContext is RoiRecord roi && _viewModel.SelectedRoi != roi)
            {
                _viewModel.SelectedRoi = roi;
            }
        }

        private void OnZoomToRoiRowClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is RoiRecord roi)
            {
                _viewModel.SelectedRoi = roi;
                ZoomToRoi(roi);
            }
        }

        private void OnRemoveRoiContextMenuClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is MenuItem item && item.DataContext is RoiRecord roi)
            {
                if (_viewModel.CanEditParameters) _viewModel.RemoveRoi(roi);
            }
        }

        private void CommitRoiBoundaryEdit(TextBox box, RoiRecord roi)
        {
            bool lower = Equals(box.Tag, "Lower");
            double original = lower ? roi.LowerEnergyKeV : roi.UpperEnergyKeV;
            if (!_viewModel.CanEditParameters || !_viewModel.Rois.Contains(roi) || box.Text == original.ToString("G8"))
                return;

            // A formatted neighbour is never an input to this edit. Focus and Escape
            // must also preserve sub-display precision and automatic window status.
            if (!TryEnergy(box.Text, out double value) || value != original &&
                !_viewModel.UpdateRoiBoundaries(roi, lower ? value : roi.LowerEnergyKeV, lower ? roi.UpperEnergyKeV : value))
                ReportInvalidLimits(_viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV);
            RevertRoiBoundaryEdit(box, roi);
        }

        private static void RevertRoiBoundaryEdit(TextBox box, RoiRecord roi)
        {
            double original = Equals(box.Tag, "Lower") ? roi.LowerEnergyKeV : roi.UpperEnergyKeV;
            box.SetCurrentValue(TextBox.TextProperty, original.ToString("G8"));
        }

        private void OnAddNuclideToCocktailClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.AddSelectedNuclideToCocktail();
        }

        private void OnRemoveNuclideFromCocktailClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SourceNuclideItem item)
            {
                _viewModel.RemoveNuclideFromCocktail(item);
            }
        }

        private void OnAddDiscreteLineClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.AddDiscreteLine();
        }

        private void OnRemoveDiscreteLineClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DiscreteLineItem line)
            {
                _viewModel.RemoveDiscreteLine(line);
            }
        }

        private void OnApplyDiscreteLinesFromTextClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.ApplyDiscreteLinesFromText();
        }

        private void OnApplySpectrumBinsFromTextClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.ApplySpectrumBinsFromText();
        }

        private void OnZoomToExpectedLineRowClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem && menuItem.DataContext is ExpectedEmissionLineItem line)
            {
                _viewModel.SelectedExpectedLine = line;
                lock (PlotControl.Plot.Sync)
                {
                    double margin = Math.Max(25.0, line.EnergyKeV * 0.15);
                    double maxEnergy = _viewModel.CurrentSpectrum?.MaxEnergyKeV ?? _viewModel.MaxEnergyKeV;
                    double xMin = Math.Max(0.0, line.EnergyKeV - margin);
                    double xMax = Math.Min(maxEnergy, line.EnergyKeV + margin);
                    PlotControl.Plot.Axes.SetLimitsX(xMin, xMax);
                    GuardAllPlottables();
                    RebuildExpectedLinePlottables();
                }
                SafeRefreshPlot(force: true);
            }
        }

        private void OnTraceTracksClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Trace");
        }

        private void OnAppendTracksClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Append");
        }

        private void OnResetEventFilters(object? sender, RoutedEventArgs e) => Dispatch("ResetEventFilters");

        private void OnClearTracksClicked(object? sender, RoutedEventArgs e)
        {
            _ = ExecuteResultActionAsync(ResultAction.ClearTracks);
        }

        private void OnStopTrajectoryClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Stop");
        }

        private void OnPrevEventClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.SelectPreviousTrajectory();
        }

        private void OnNextEventClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.SelectNextTrajectory();
        }

        private void On3DCameraPresetSelected(object? sender, string preset)
        {
            if (EventDisplay3D == null) return;
            switch (preset)
            {
                case "Isometric":
                    EventDisplay3D.ResetView();
                    break;
                case "Top":
                    EventDisplay3D.SetTopView();
                    break;
                case "Bottom":
                    EventDisplay3D.SetBottomView();
                    break;
                case "Side":
                    EventDisplay3D.SetSideView();
                    break;
                case "Front":
                    EventDisplay3D.SetFrontView();
                    break;
            }
        }

        private void On3DResetClicked(object? sender, EventArgs e)
        {
            EventDisplay3D?.ResetView();
            UpdateProjectionButtonText();
        }

        private void On3DProjectionToggleClicked(object? sender, EventArgs e)
        {
            if (EventDisplay3D == null) return;
            EventDisplay3D.ToggleProjection();
            UpdateProjectionButtonText();
        }

        private void UpdateProjectionButtonText()
        {
            if (ViewportDock3D != null && EventDisplay3D != null)
            {
                ViewportDock3D.IsOrthographic = EventDisplay3D.IsOrthographic;
            }
        }

        private void InitializeMeshOverlay2D()
        {
            SchematicMeshOverlay2D.Connect(DetectorSchematic, MeshOverlay2D);
            DetectorSchematic.ConnectVectorControls(VectorSchematicToggle, MeshOverlay2D);
            CompareMesh2DToggle.IsCheckedChanged += (_, _) =>
                MeshOverlay2D.SetEnabled(CompareMesh2DToggle.IsChecked == true);
            if (CompareMesh2DPlaneButton.Flyout is Flyout planeFlyout)
            {
                planeFlyout.Opening += (_, _) =>
                    planeFlyout.Content = SchematicMeshOverlayController.BuildPlaneEditorPanel(MeshOverlay2D, planeFlyout.Hide);
            }
            MeshOverlay2D.StateChanged += state =>
            {
                CompareMesh2DToggle.IsChecked = state.IsEnabled;
                CompareMesh2DStatus.Text = !state.IsEnabled
                    ? "Overlay off"
                    : state.ErrorMessage is not null
                        ? "Plane error"
                        : state.SceneStatusLabel;
                ToolTip.SetTip(CompareMesh2DStatus, state.ErrorMessage ?? state.SceneStatusDetail ?? state.SceneStatusLabel);
            };
        }

        internal string BuildRendererDiagnostics()
        {
            var exporter = new GeometryExporterProcess().Locate();
            var metrics = GeometrySceneService.Shared.Metrics;
            string overlay2D = !MeshOverlay2D.IsEnabled
                ? "Off"
                : MeshOverlay2D.CurrentState.ErrorMessage is { } err
                    ? $"Error: {err}"
                    : $"{MeshOverlay2D.CurrentState.SceneStatusLabel} · {MeshOverlay2D.CurrentState.PlaneSpec.Mode} d={MeshOverlay2D.CurrentState.PlaneSpec.SignedOffsetMm:G6} mm";
            string main3D = EventDisplay3D is null
                ? "Unavailable"
                : EventDisplay3D.Active3DBackendLabel +
                  (EventDisplay3D.GpuFallbackReason is { } f
                      ? EventDisplay3D.PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable
                          ? $" (reason: {f})"
                          : $" (fallback: {f})"
                      : "");
            string main2D = DetectorSchematic?.UseVectorRenderer == true ? "Vector schematic" : "Classic schematic";
            string draft = _setupDialog is null
                ? "Closed"
                : $"3D={_setupDialog.Dialog3DPreview.Active3DBackendLabel}, 2D={(_setupDialog.DialogSchematicPreview.UseVectorRenderer ? "Vector" : "Classic")}, Overlay={(_setupDialog.DraftMeshOverlay2D.IsEnabled ? _setupDialog.DraftMeshOverlay2D.CurrentState.SceneStatusLabel : "Off")}";
            return GpuViewportPreference.BuildDiagnosticsReport() + Environment.NewLine +
                $"Main 3D host       {main3D}" + Environment.NewLine +
                $"Main 2D host       {main2D} · Overlay: {overlay2D}" + Environment.NewLine +
                $"Setup preview      {draft}" + Environment.NewLine +
                $"Geometry helper    {(exporter is null ? "Unavailable" : exporter.Executable)}" + Environment.NewLine +
                $"Scene cache        requests={metrics.Requests}, exports={metrics.Exports}, coalesced={metrics.Coalesced}, hits={metrics.CacheHits}, failures={metrics.Failures}, cached={metrics.CachedScenes} ({metrics.CachedBytes:N0} B)";
        }

        private Task OpenRendererPreferencesAsync()
        {
            var dialog = new RendererPreferencesDialog(BuildRendererDiagnostics, restartRequired =>
            {
                if (!restartRequired)
                {
                    DetectorSchematic.SetVectorRenderer(GpuViewportPreference.SavedPreferences.TwoDBackend == Preferred2DBackend.Vector);
                    VectorSchematicToggle.IsChecked = DetectorSchematic.UseVectorRenderer;
                }
            });
            return dialog.ShowDialog(this);
        }

        private void On2DResetClicked(object? sender, EventArgs e)
        {
            DetectorSchematic?.ResetView();
        }

        private void OnExitClicked(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnHistories10kClicked(object? sender, RoutedEventArgs e)
        {
            _viewModel.TotalEvents = 10_000;
        }


        private void OnGeometryWarningBadgeClicked(object? sender, RoutedEventArgs e) =>
            OpenWarning(_viewModel.PrimaryGeometryWarningSection, SetupDestination.GeometryIssue);

        private void OnTimingWarningClicked(object? sender, RoutedEventArgs e) =>
            OpenWarning(SetupSection.Physics, SetupDestination.Decay);

        private void OpenWarning(SetupSection section, SetupDestination destination)
        {
            if (_viewModel.IsSimulationBusy) StatusDetailsButton.Flyout?.ShowAt(StatusDetailsButton);
            else _ = OpenSetupAtAsync(section, destination);
        }

        private readonly SetupTemplateService _setupTemplateService = new();
        private Views.ExperimentSetupDialog? _setupDialog;

        private async Task SaveSetupFileAsync()
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            string suggestedName = $"{_viewModel.SourceSummaryBadge} - {_viewModel.DetectorSummaryBadge}";
            var metadata = await Views.TemplatePromptDialogs.ShowSaveTemplateMetadataDialogAsync(
                this,
                defaultScope: SetupTemplateScope.FullSetup,
                allowScopeSelection: true,
                title: "Save committed setup as .gsx.json",
                initialName: suggestedName);
            if (metadata == null) return;

            try
            {
                SetupTemplateDocument doc = _viewModel.ExportSetupTemplate(
                    metadata.Scope,
                    metadata.Name,
                    metadata.Description,
                    metadata.Author,
                    metadata.Tags);
                string json = _setupTemplateService.Serialize(doc);

                var file = await topLevel.StorageProvider.SaveFilePickerAsync(
                    Views.TemplatePromptDialogs.BuildSaveTemplatePickerOptions("Save committed setup as .gsx.json", metadata.Name));
                if (file == null) return;

                await Views.TemplatePromptDialogs.WriteStorageFileUtf8Async(file, json);
                _viewModel.StatusText =
                    $"Saved {Views.TemplatePromptDialogs.FormatScopeLabel(doc.Scope)} template \"{doc.Name}\" to: {file.Name}";
            }
            catch (Exception ex)
            {
                await Views.TemplatePromptDialogs.ShowMessageDialogAsync(
                    this,
                    "Save Setup Template Failed",
                    "Could not save setup template",
                    ex.Message,
                    isError: true);
            }
        }

        private async Task OpenSetupFileAsync()
        {
            if (!_viewModel.CanEditParameters) return;
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            try
            {
                var files = await topLevel.StorageProvider.OpenFilePickerAsync(
                    Views.TemplatePromptDialogs.BuildOpenTemplatePickerOptions("Open setup file (.gsx.json)"));
                if (files.Count > 0)
                    await OpenSetupTemplateAsync(files[0], sharedOnly: false);
            }
            catch (Exception ex)
            {
                await Views.TemplatePromptDialogs.ShowMessageDialogAsync(
                    this,
                    "Load Setup Template Failed",
                    "Could not load setup template",
                    ex.Message,
                    isError: true);
            }
        }

        internal Task OpenSharedTemplateAtStartupAsync(string path)
            => Views.TemplatePromptDialogs.OpenTemplateFileInteractivelyAsync(
                this, _setupTemplateService, path, () => File.ReadAllTextAsync(path),
                ApplyLiveTemplateAsync, sharedOnly: true);

        internal Task OpenSetupTemplateAsync(IStorageFile file, bool sharedOnly)
            => Views.TemplatePromptDialogs.OpenTemplateFileInteractivelyAsync(
                this, _setupTemplateService, Views.TemplatePromptDialogs.GetTemplateFileLabel(file),
                () => Views.TemplatePromptDialogs.ReadStorageFileUtf8Async(file),
                ApplyLiveTemplateAsync, sharedOnly);

        private SetupSection _lastSetupSection = SetupSection.Source;

        private Task OpenExperimentSetupDialogAsync(SetupSection section) => OpenSetupAtAsync(section, SetupDestination.Section);

        private async Task OpenSetupAtAsync(SetupSection section, SetupDestination destination, ConfigurationIssue? target = null)
        {
            if (!_viewModel.CanEditParameters || _reviewOpen) return;
            if (_setupDialog != null)
            {
                _setupDialog.SelectedSection = section;
                _setupDialog.Activate();
                if (target != null) _setupDialog.NavigateToPart(target);
                return;
            }
            var dialog = _setupDialog = CreateSetupDialog(section);
            if (target != null)
                dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => dialog.NavigateToPart(target), DispatcherPriority.Loaded);
            else if (destination != SetupDestination.Section)
                dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => dialog.NavigateTo(destination), DispatcherPriority.Loaded);
            _setupDialog.Closed += (_, _) => { _lastSetupSection = _setupDialog.SelectedSection; _setupDialog = null; };
            await ShowSetupDialogAsync(_setupDialog);
        }

        internal virtual ExperimentSetupDialog CreateSetupDialog(SetupSection section) => new(_viewModel, section);

        protected virtual Task ShowSetupDialogAsync(Views.ExperimentSetupDialog dialog) => dialog.ShowDialog(this);

        internal static Window CreateDocumentationDialog() =>
            CreateInfoDialog(
                "GammaSandbox Documentation",
                "Getting started",
                "1. Prepare the experiment\n" +
                "Open Experiment Setup (Ctrl+,). Choose a decay mixture, independent photon lines or a binned spectrum in Source. " +
                "Set the sample position, choose a detector and check the enclosure in Environment. Use Show errors to reach a problem field. " +
                "F6 switches between the editor and preview.\n\n" +
                "2. Review before saving\n" +
                "Review changes lists affected sections and results. A background-only edit recalculates ROI analysis. " +
                "A resolution-only edit keeps raw counts. Changing the seed or physics can clear results. " +
                "Export results returns to the review. Keep editing leaves the experiment untouched. " +
                "Cancel discards the draft but keeps files written to disk.\n\n" +
                "3. Acquire on MCA Spectrum\n" +
                "Set the increment and CPU threads on the MCA Spectrum toolbar. F5 runs, adds or resumes and F6 toggles Continuous on MCA only. " +
                "Esc stops active work from any workspace. Clear spectrum restarts from the seed.\n\n" +
                "A bounded run commits 10,000 histories at a time and a smaller final chunk on completion. " +
                "Stopping before the first commit can leave zero new histories. Resume finishes the original target before a new increment applies. " +
                "Continuous ends that target. Playback speed changes how quickly results appear. Wall time measures the current operation.\n\n" +
                "4. Inspect and export\n" +
                "Use Peak tools to analyze expected lines or find peaks. Select peak lets you choose among overlapping windows. " +
                "Press Enter on a row for efficiency and uncertainty details. File → Export results works with the analysis pane collapsed. " +
                "Ctrl+S exports CSV, Ctrl+Shift+S exports JSON and Ctrl+P exports PNG.\n\n" +
                "5. Inspect geometry and worker output\n" +
                "In 2D Schematic, use Parts to locate a component or edit it in Setup. In 3D Events & Geometry, F5 traces a new batch. " +
                "Append keeps earlier events. Both are independent of the MCA acquisition. " +
                "Worker Logs keeps the latest failure and any report link after Clear view. Search with Ctrl+F.");

        private static Window CreateInfoDialog(string title, string header, string content)
        {
            var dialog = new Window
            {
                Title = title,
                Width = 540,
                Height = 380,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false
            };

            var grid = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*,Auto")
            };

            var headerBlock = new TextBlock
            {
                Text = header,
                FontSize = 15,
                FontWeight = Avalonia.Media.FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid.SetRow(headerBlock, 0);

            var contentBlock = new SelectableTextBlock
            {
                Text = content,
                Margin = new Thickness(0, 0, 12, 0),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                FontSize = 13,
                LineHeight = 19
            };
            var sv = new ScrollViewer { Content = contentBlock };
            Grid.SetRow(sv, 1);

            var closeBtn = new Button
            {
                Content = "Close", IsCancel = true,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                Padding = new Thickness(16, 6),
                Margin = new Thickness(0, 12, 0, 0)
            };
            closeBtn.Click += (_, _) => dialog.Close();
            Grid.SetRow(closeBtn, 2);

            grid.Children.Add(headerBlock);
            grid.Children.Add(sv);
            grid.Children.Add(closeBtn);
            var body = new Border { Padding = new Thickness(20), Child = grid };
            App.BindDynamicResource(body, Border.BackgroundProperty, "AppDialogBackground");
            dialog.Content = body;

            return dialog;
        }

        #region MCA Spectrum GridSplitter and Bottom Pane Minimize/Restore
        private void OnToggleBottomPaneClicked(object? sender, RoutedEventArgs e)
        {
            Dispatch("Analysis");
        }

        private void OnSplitterDoubleTapped(object? sender, TappedEventArgs e)
        {
            ToggleBottomPane();
        }

        private void OnSplitterDragStarted(object? sender, VectorEventArgs e)
        {
            if (_isBottomPaneMinimized)
            {
                RestoreBottomPane();
            }
        }

        private void ToggleBottomPane()
        {
            if (_isBottomPaneMinimized)
            {
                RestoreBottomPane();
            }
            else
            {
                MinimizeBottomPane();
            }
        }

        private void MinimizeBottomPane()
        {
            if (_isBottomPaneMinimized) return;

            // A star weight is a ratio, even when smaller than the restore bar in pixels.
            _savedBottomRowHeight = McaBottomRow.Height;
            _savedPlotRowHeight = McaPlotRow.Height;

            _isBottomPaneMinimized = true;
            McaBottomPane.IsVisible = false;
            McaCollapsedRestoreBar.IsVisible = true;
            McaBottomPane.MinHeight = 0;
            McaBottomRow.MinHeight = 28;
            McaBottomRow.Height = new GridLength(28, GridUnitType.Pixel);
            McaPlotRow.Height = new GridLength(1, GridUnitType.Star);

            Dispatcher.UIThread.Post(() => PlotControl.Refresh(), DispatcherPriority.Background);
        }

        private void RestoreBottomPane()
        {
            if (!_isBottomPaneMinimized) return;

            _isBottomPaneMinimized = false;
            McaCollapsedRestoreBar.IsVisible = false;
            McaBottomPane.IsVisible = true;
            McaBottomPane.MinHeight = 148;
            McaBottomRow.MinHeight = 152;
            McaPlotRow.Height = _savedPlotRowHeight;
            McaBottomRow.Height = _savedBottomRowHeight;
            // Re-measure the virtualized list before bringing its selected item back into view.
            Dispatcher.UIThread.Post(() =>
            {
                RevealSelection();
                PlotControl.Refresh();
            }, DispatcherPriority.Background);
        }
        #endregion
    }
}
