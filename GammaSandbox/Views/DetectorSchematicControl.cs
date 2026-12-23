using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.ViewModels;
using GammaSandbox.Models;

namespace GammaSandbox.Views
{
    public partial class DetectorSchematicControl : Control
    {
        private MainViewModel? _viewModel;

        private Point _panOffset = new Point(0, 0);
        private double _zoomFactor = 1.0;
        private Point _lastPointerPos;
        private bool _isPanning = false;
        private double _lastCx;
        private double _lastCy;
        private double _lastScale;
        private double _lastBaseScale;
        private bool _hasProjection;
        public const double MinimumZoom = 0.04;
        public const double MaximumZoom = 5000;
        private ObjectPreview _objectFilter = ObjectPreview.Default;
        private bool _showCustomEnvironmentObjects = true;
        internal ObjectPreview ObjectFilter
        {
            get => _objectFilter;
            set
            {
                if (_objectFilter == value) return;
                _objectFilter = value;
                OnOutlineVisibilityChanged();
            }
        }
        public bool ShowCustomEnvironmentObjects
        {
            get => _showCustomEnvironmentObjects;
            set
            {
                if (_showCustomEnvironmentObjects == value) return;
                _showCustomEnvironmentObjects = value;
                OnOutlineVisibilityChanged();
            }
        }
        public double ZoomFactor => _zoomFactor;
        public string ZoomReadout => _zoomFactor > 2.0
            ? $"Zoom: {_zoomFactor.ToString(_zoomFactor < 100 ? "0.0" : "0", CultureInfo.InvariantCulture)}x"
            : _zoomFactor >= 0.01
                ? $"Zoom: {(_zoomFactor * 100).ToString("0", CultureInfo.InvariantCulture)}%"
                : $"Zoom: {(_zoomFactor * 100).ToString("0.##", CultureInfo.InvariantCulture)}%";

        /// <summary>Computes the minimum zoom factor allowed for the current geometry envelope.</summary>
        public double GetEffectiveMinimumZoom()
        {
            if (UseVectorRenderer) return GetVectorMinimumZoom();
            var vm = _viewModel ?? DataContext as MainViewModel;
            bool hasCustom = Scene.CustomObjectGeometry.HasEnabledObjects(vm?.EnvironmentCustomObjects);
            if (vm == null || (!vm.IsCountingRoom && !vm.IsShieldEnclosure && !hasCustom))
                return MinimumZoom;

            double envSpanMm = 0.0;
            if (vm.IsShieldEnclosure)
            {
                double tShell = Math.Max(0.0, vm.EnvironmentLeadThicknessMm)
                    + Math.Max(0.0, vm.EnvironmentTinThicknessMm)
                    + Math.Max(0.0, vm.EnvironmentCopperThicknessMm);
                double rOuter = Math.Max(50.0, vm.EnvironmentCavityRadiusMm) + tShell;
                double hOuter = Math.Max(100.0, vm.EnvironmentCavityHeightMm) + 2.0 * tShell;
                envSpanMm = Math.Max(envSpanMm, Math.Max(rOuter * 2.4, hOuter * 1.15));
            }
            if (vm.IsCountingRoom)
            {
                double dRoomMm = Math.Max(500.0, vm.EnvironmentRoomDistanceM * 1000.0);
                double tWallMm = Math.Max(50.0, vm.EnvironmentWallThicknessMm);
                double roomWidthMm = 2.0 * (dRoomMm + tWallMm);
                double roomHeightMm = Math.Max(500.0, vm.EnvironmentCeilingHeightM * 1000.0) + 2.0 * tWallMm;
                envSpanMm = Math.Max(envSpanMm, Math.Max(roomWidthMm, roomHeightMm) * 1.15);
            }
            if (hasCustom && TryGetCustomObjectsXZBounds(vm!, out double cMinX, out double cMaxX, out double cMinZ, out double cMaxZ))
            {
                double maxAbsX = Math.Max(Math.Abs(cMinX), Math.Abs(cMaxX));
                double maxAbsZ = Math.Max(Math.Abs(cMinZ), Math.Abs(cMaxZ));
                double spanX = Math.Max(maxAbsX * 2.3, cMaxX - cMinX + 40.0);
                double spanZ = Math.Max(maxAbsZ * 2.3, cMaxZ - cMinZ + 40.0);
                envSpanMm = Math.Max(envSpanMm, Math.Max(spanX, spanZ) * 1.15);
            }

            if (envSpanMm <= 0.0) return MinimumZoom;

            double availW = Bounds.Width > 0 ? Math.Max(100.0, Bounds.Width - 160.0) : 700.0;
            double availH = Bounds.Height > 0 ? Math.Max(100.0, Bounds.Height - 120.0) : 500.0;
            double minPx = Math.Min(availW, availH);
            double baseScale = _lastBaseScale > 0.0 ? _lastBaseScale : Math.Clamp(minPx / 600.0, 0.01, 4.5);
            double minScaleToFit = (minPx / envSpanMm) * 0.5;
            double dynamicMin = minScaleToFit / baseScale;
            return Math.Clamp(dynamicMin, 1e-6, MinimumZoom);
        }

        public DetectorSchematicControl()
        {
            ClipToBounds = true;
            // Grayscale antialiasing stays clean on every canvas and in print exports.
            RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
        }

        private SolidColorBrush PaletteBrush(Color color) => new SolidColorBrush(
            (_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderGeometryColor(color) ?? color);

        private IBrush PaletteBrush(IBrush brush) => brush is ISolidColorBrush solid ? PaletteBrush(solid.Color) : brush;
        private IBrush PaletteTextBrush(IBrush brush) => brush is ISolidColorBrush solid
            ? new SolidColorBrush((_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderTextColor(solid.Color) ?? solid.Color)
            : brush;


        public bool ShowOverlays { get; set; } = true;

        public const double InfoHeaderFontSize = 15.0;
        public const double InfoDetailFontSize = 12.5;
        public const double LegendFontSize = 11.5;
        public const double LegendSwatchSize = 16.0;
        public const double LegendRowStride = 23.0;

        public Rect LastInfoCardBounds { get; private set; }
        public Rect LastWarningBadgeBounds { get; private set; }
        public Rect LastLegendBounds { get; private set; }
        public Rect LastNavigationHudBounds { get; private set; }
        public Rect LastFoilCardBounds { get; private set; }
        public System.Collections.Generic.IReadOnlyList<Rect> LastLegendRowBounds { get; private set; } = Array.Empty<Rect>();

        public void ResetView()
        {
            _pendingFit = null;
            _panOffset = new Point(0, 0);
            _zoomFactor = 1.0;
            _hasProjection = false;
            InvalidateVisual();
        }

        #region Pointer Interaction (Pan & Zoom)

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var prop = e.GetCurrentPoint(this).Properties;
            _lastPointerPos = e.GetPosition(this);

            if (e.ClickCount == 2)
            {
                ResetView();
                e.Handled = true;
                return;
            }

            if (prop.IsLeftButtonPressed || prop.IsRightButtonPressed || prop.IsMiddleButtonPressed)
            {
                _isPanning = true;
                Cursor = new Cursor(StandardCursorType.SizeAll);
                e.Pointer.Capture(this);
                e.Handled = true;
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var currentPos = e.GetPosition(this);

            if (_isPanning)
            {
                double dx = currentPos.X - _lastPointerPos.X;
                double dy = currentPos.Y - _lastPointerPos.Y;
                _panOffset = new Point(_panOffset.X + dx, _panOffset.Y + dy);
                if (_hasProjection) { _lastCx += dx; _lastCy += dy; }
                e.Handled = true;
                InvalidateVisual();
            }
            _lastPointerPos = currentPos;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _isPanning = false;
            Cursor = Cursor.Default;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            if (!_isPanning)
            {
                Cursor = Cursor.Default;
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (e.Delta.Y == 0) return;
            ZoomAt(e.GetPosition(this), _zoomFactor * Math.Pow(1.15, e.Delta.Y));
            e.Handled = true;
        }

        /// <summary>Zooms all physical geometry about a viewport point, including before the next paint.</summary>
        public void ZoomAt(Point position, double zoomFactor)
        {
            if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) || !double.IsFinite(zoomFactor)) return;
            double next = Math.Clamp(zoomFactor, GetEffectiveMinimumZoom(), MaximumZoom);
            double ratio = next / _zoomFactor;
            double cx = _hasProjection ? _lastCx : Bounds.Width / 2 + _panOffset.X;
            double cy = _hasProjection ? _lastCy : Bounds.Height / 2 + _panOffset.Y;
            double dx = (1 - ratio) * (position.X - cx);
            double dy = (1 - ratio) * (position.Y - cy);
            _panOffset = new Point(_panOffset.X + dx, _panOffset.Y + dy);
            // Cache interaction state immediately: a wheel burst need not repaint
            // between events, and must not reuse an old origin at microscopic scales.
            _lastCx = cx + dx;
            _lastCy = cy + dy;
            _lastScale *= ratio;
            _zoomFactor = next;
            InvalidateVisual();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            _isPanning = false;
            Cursor = Cursor.Default;
        }

        #endregion

        static DetectorSchematicControl()
        {
            AffectsRender<DetectorSchematicControl>(BoundsProperty);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _viewModel = DataContext as MainViewModel;
            _parts = null;
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnGeometryChanged;
                _viewModel.PropertyChanged -= OnSourceLabelChanged;
                _viewModel.GeometryChanged += OnGeometryChanged;
                _viewModel.PropertyChanged += OnSourceLabelChanged;
            }
            InvalidateVisual();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnGeometryChanged;
                _viewModel.PropertyChanged -= OnSourceLabelChanged;
            }
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnGeometryChanged;
                _viewModel.PropertyChanged -= OnSourceLabelChanged;
            }

            _viewModel = DataContext as MainViewModel;
            _parts = null;
            InvalidateVectorInputs();
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged += OnGeometryChanged;
                _viewModel.PropertyChanged += OnSourceLabelChanged;
            }
            InvalidateVisual();
        }

        private void OnSourceLabelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(MainViewModel.SourceSummaryBadge)) return;
            if (UseVectorRenderer) InvalidateVectorModel();
            else OnGeometryChanged();
        }

        internal static string SourceLabel(MainViewModel vm)
        {
            if (vm.IsDiscreteLinesMode) return "Discrete lines";
            if (vm.IsHistogramSpectrumMode) return "Binned spectrum";
            var active = vm.ActiveNuclides.Where(n => n.IsEnabled).ToArray();
            return active.Length switch
            {
                0 => "No active nuclides",
                1 => active[0].Nuclide.Name,
                _ => $"{active.Length} nuclides"
            };
        }

        private void OnGeometryChanged()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(OnGeometryChanged);
                return;
            }
            _parts = null;
            if (_viewModel?.IsNotifyingViewportAppearance == true) _vectorText.Clear();
            else InvalidateVectorInputs();
            if (_refreshPending) return;
            _refreshPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _refreshPending = false;
                if (Interactive && IsLoaded)
                {
                    if (SelectedPart == null) _partId = null;
                    InspectionChanged?.Invoke();
                }
                InvalidateVisual();
            });
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            var bounds = Bounds;
            double w = bounds.Width;
            double h = bounds.Height;
            if (w < 40 || h < 40) return;

            using (context.PushClip(new Rect(0, 0, w, h)))
            {
            var vm = _viewModel ?? (DataContext as MainViewModel);

            // 1. Technical background & subtle grid
            var bgColor = vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex);
            bool isLight = (bgColor.R * 0.299 + bgColor.G * 0.587 + bgColor.B * 0.114) > 130;
            var bgBrush = PaletteBrush(bgColor);
            context.FillRectangle(bgBrush, new Rect(0, 0, w, h));

            if (vm == null)
            {
                DrawText(context, "No Geometry Data Available", new Point(20, 20), 14, isLight ? PaletteBrush(Brushes.DimGray) : PaletteBrush(Brushes.Gray));
                return;
            }

            if (UseVectorRenderer)
            {
                RenderVector(context, vm, isLight);
                return;
            }

            // Extract geometry in mm
            string topology = vm.Topology;
            string material = vm.DetectorMaterial;
            double rCryst = vm.IsRectangular ? vm.WidthMm/2 : Math.Max(5.0, vm.DetectorRadiusMm);
            double lCryst = vm.IsRectangular ? vm.ThicknessMm : Math.Max(10.0, vm.DetectorLengthMm);
            double tRef = Math.Max(0.0, vm.ReflectorThicknessMm);
            double tCas = Math.Max(0.0, vm.CasingThicknessMm);
            double tWin = vm.EntranceWindowThicknessMm;
            double tLg = vm.IsScintillator ? Math.Max(0.0, vm.OpticalWindowThicknessMm) : 0.0;
            double standoff = Math.Max(0.0, vm.StandoffDistanceMm);
            bool enablePmt = vm.IsScintillator && vm.EnablePmtBackscatter;
            double lPmt = enablePmt ? Math.Max(5.0, vm.PmtLengthMm) : 0.0;

            // Well parameters
            double rWell = Math.Min(rCryst - 2.0, Math.Max(2.0, vm.WellRadiusMm));
            double dWell = Math.Min(lCryst - 5.0, Math.Max(2.0, vm.WellDepthMm));
            double tLiner = Math.Max(0.0, vm.WellLinerThicknessMm);
            bool inWell = vm.SourceInWell && vm.IsWellType;

            // Coaxial parameters
            double rCore = Math.Min(rCryst - 3.0, Math.Max(2.0, vm.CoaxialCoreRadiusMm));
            double dCore = Math.Min(lCryst - 5.0, Math.Max(5.0, vm.CoaxialCoreDepthMm));
            double tOdl = Math.Max(0.0, vm.CoaxialOuterDeadLayerMm);
            double tIdl = Math.Max(0.0, vm.CoaxialInnerDeadLayerMm);
            double rBullet = Math.Min(vm.CoaxialBulletRadiusMm, Math.Min(rCryst * 0.4, lCryst * 0.3));
            double rBoreTip = Math.Max(rCore, vm.CoaxialBoreTipRadiusMm);
            double rPin = Math.Min(rCore - 0.5, Math.Max(0.5, vm.CoaxialContactPinRadiusMm));
            double lPin = Math.Min(dCore, Math.Max(1.0, vm.CoaxialContactPinLengthMm));

            // Coordinate system:
            // Orientation: Z axis vertical.
            // Detector Front (+Z) is at the TOP.
            // Detector Rear (-Z) is at the BOTTOM.
            // Symmetry axis R=0 is horizontal center.
            // Container parameters
            string containerGeom = vm.SourceGeometry;
            string matrixMat = vm.MatrixMaterial;
            double matrixDensity = vm.MatrixDensityGcm3;
            var sourceDimensions = SchematicParts.SourceDimensions(vm);
            double fillHeight = Math.Max(1.0, vm.MatrixFillHeightMm);
            double containerWall = sourceDimensions.Wall;
            double vialRadius = sourceDimensions.VialRadius;
            double vialHeight = sourceDimensions.VialHeight;
            double marRadius = sourceDimensions.MarinelliRadius;
            double marHeight = sourceDimensions.MarinelliHeight;
            double marWellDepth = sourceDimensions.MarinelliDepth;
            double marGap = Math.Max(0.5, vm.MarinelliAnnularGapMm);
            double sampleVolMl = vm.SampleVolumeMl;

            double containerSpanR = Math.Max(rCryst, sourceDimensions.DiskRadius);
            double containerSpanH = vm.EncapsulationEnabled ? sourceDimensions.BodyThickness : 0;
            if (vm.EncapsulationEnabled) containerSpanR = Math.Max(containerSpanR, sourceDimensions.BodyRadius);
            if (containerGeom == "cylinder_vial")
            {
                containerSpanR = Math.Max(containerSpanR, vialRadius);
                containerSpanH = vialHeight;
            }
            else if (containerGeom == "marinelli")
            {
                containerSpanR = Math.Max(containerSpanR, marRadius);
                containerSpanH = marHeight;
            }

            double totalRadius;
            double totalLength;
            double zDetBot;
            double frontWindowZ;

            if (topology == "coaxial")
            {
                var coaxial = CoaxialDisplayDimensions.From(vm);
                totalRadius = Math.Max(coaxial.CryostatRadius, containerSpanR);
                frontWindowZ = coaxial.FrontWindowZ;
                zDetBot = coaxial.CryostatBottom;
                totalLength = frontWindowZ - zDetBot;
            }
            else
            {
                totalRadius = Math.Max(rCryst + tRef + tCas, containerSpanR);
                totalLength = lCryst + 2 * (tRef + tCas) + tLg + lPmt;
                frontWindowZ = (lCryst / 2.0) + tRef + tWin;
                zDetBot = -(lCryst / 2.0) - tLg - lPmt - tCas;
            }

            frontWindowZ = sourceDimensions.FrontWindowZ;
            double sourceSpan = inWell ? 0.0 : (standoff + containerSpanH);

            // Surrounding Environmental Enclosure calculations (shared bounds solver; never silently inflate overlaps)
            var envBounds = vm.ComputeEnvironmentGeometryBounds();
            bool isShield = vm.IsShieldEnclosure;
            bool isRoom = vm.IsCountingRoom;
            double tPb = envBounds.LeadThicknessMm;
            double tSn = envBounds.LinerSnMm;
            double tCu = envBounds.LinerCuMm;
            double rCav = Math.Max(5.0, envBounds.RequestedCavityRadiusMm);

            double zSourceTop = envBounds.ContentZMaxMm;
            double zEffDetBot = envBounds.ContentZMinMm;

            double zCavBot = envBounds.CavityZBotMm;
            double zCavTop = envBounds.CavityZTopMm;

            double rShieldOuter = envBounds.ShieldOuterRadiusMm;
            double zShieldBot = envBounds.ShieldZBotMm;
            double zShieldTop = envBounds.ShieldZTopMm;

            double sceneWidthMm = totalRadius * 2.8;
            double sceneHeightMm = totalLength + sourceSpan + 25.0;

            if (isShield)
            {
                sceneWidthMm = Math.Max(sceneWidthMm, rShieldOuter * 2.3);
                sceneHeightMm = Math.Max(sceneHeightMm, (zShieldTop - zShieldBot) + 35.0);
            }
            if (isRoom)
            {
                double tTable = Math.Max(5.0, vm.EnvironmentTableThicknessMm);
                sceneWidthMm = Math.Max(sceneWidthMm, isShield ? Math.Max(rShieldOuter * 2.3, envBounds.TableLengthXMm * 0.9) : totalRadius * 3.4);
                sceneHeightMm += tTable + 40.0;
            }

            bool hasCustom = TryGetCustomObjectsXZBounds(vm, out double customMinX, out double customMaxX, out double customMinZ, out double customMaxZ);
            double combinedZMin = isRoom
                ? (envBounds.RoomFloorZMm - envBounds.RoomWallThicknessMm)
                : (isShield ? zShieldBot : zEffDetBot);
            double combinedZMax = isRoom
                ? (envBounds.RoomCeilingZMm + envBounds.RoomWallThicknessMm)
                : (isShield ? zShieldTop : Math.Max(zSourceTop, frontWindowZ));
            if (hasCustom)
            {
                combinedZMin = Math.Min(combinedZMin, customMinZ);
                combinedZMax = Math.Max(combinedZMax, customMaxZ);
                double customMaxAbsX = Math.Max(Math.Abs(customMinX), Math.Abs(customMaxX));
                sceneWidthMm = Math.Max(sceneWidthMm, Math.Max(customMaxAbsX * 2.3, (customMaxX - customMinX) * 1.25 + 40.0));
                sceneHeightMm = Math.Max(sceneHeightMm, (combinedZMax - combinedZMin) * 1.15 + 40.0);
            }

            // Available drawing rect leaving margin for legends and labels
            double marginX = 80;
            double marginY = 60;
            double availW = Math.Max(100, w - marginX * 2);
            double availH = Math.Max(100, h - marginY * 2);

            double baseScale = Math.Min(availW / sceneWidthMm, availH / sceneHeightMm);
            double minBaseScale = hasCustom ? 1e-4 : 0.01;
            baseScale = Math.Max(minBaseScale, Math.Min(vm.IsRectangular ? 12.0 : 4.5, baseScale));
            _lastBaseScale = baseScale;

            // Compute the unpanned origin first. Fit and every subsequent repaint
            // use the same additions, even when a microscopic view is far from zero.
            double cx = w / 2.0;
            double cy = h / 2.0;
            if (hasCustom)
            {
                double zCombinedMid = 0.5 * (combinedZMin + combinedZMax);
                cy += zCombinedMid * baseScale;
            }
            else if (isShield)
            {
                double zCavMid = (zShieldBot + zShieldTop) / 2.0;
                cy += (zCavMid * baseScale * 0.35);
            }
            else if (vm.IsCoaxial)
            {
                // A coaxial cryostat extends far behind the short crystal. Frame
                // the physical assembly rather than centering its active crystal.
                cy += (zDetBot + frontWindowZ + sourceSpan) * baseScale / 2.0;
            }
            else
            {
                cy += (sourceSpan * baseScale / 3.0);
            }

            double srcRefZ = (inWell ? lCryst / 2 - dWell : frontWindowZ) + standoff + vm.SourceZMm;
            double sourceCenterOffset = containerSpanH / 2 - (vm.IsMarinelli ? marWellDepth : 0);
            double detTiltRad = vm.DetectorTiltThetaDeg * Math.PI / 180.0;
            double srcThetaRad = vm.SourceTiltThetaDeg * Math.PI / 180.0;
            if (_pendingFit is { } target)
            {
                _pendingFit = null;
                Frame(target, w, h, cx, cy);
            }
            double scale = baseScale * _zoomFactor;
            cx += _panOffset.X;
            cy += _panOffset.Y;
            _lastCx = cx;
            _lastCy = cy;
            _lastScale = scale;
            _hasProjection = true;
            RecordOverlayProjection(detTiltRad, vm.DetectorXMm, vm.DetectorZMm);

            // Helper lambda: mm (r, z) -> screen Point
            Point ToScreen(double rMm, double zMm) => new Point(cx + rMm * scale, cy - zMm * scale);

            if (Shows(SchematicLayer.Grid))
                DrawMetricGrid(context, w, h, cx, cy, scale, vm.ColorSettings.GridFloorColor);

            // Brushes and Pens
            IBrush crystalBrush = GetCrystalBrush(material, vm);
            IPen crystalPen = new Pen(GetCrystalOutlineBrush(material, vm), 1.5);
            IBrush casingBrush = PaletteBrush(vm.ColorSettings.HousingColor);
            IPen casingPen = new Pen(casingBrush, 1.2);
            IBrush reflectorBrush = PaletteBrush(Color.Parse("#E2E8F0")); // White/light grey
            IPen reflectorPen = new Pen(PaletteBrush(Color.Parse("#CBD5E1")), 1.0);
            IBrush cavityBrush = PaletteBrush(vm.ColorSettings.BackgroundColor); // Cavity fill
            IBrush deadLayerBrush = PaletteBrush(Color.Parse("#3B0764")); // Dark purple for inactive Ge
            IPen deadLayerPen = new Pen(PaletteBrush(Color.Parse("#6B21A8")), 1.0);

            // 1b. Draw Surrounding Environment Enclosure (Lead castle, Graded liners, and/or Table)
            bool environment = Shows(SchematicLayer.Environment);
            if (environment && isRoom)
            {
                DrawCountingRoomEnvironment(context, ToScreen, envBounds,
                    vm.EnvironmentTableThicknessMm, vm.EnvironmentTableHeightMm,
                    isLight);
            }

            if (environment && isShield)
            {
                DrawLeadShield(context, ToScreen, rCav, zCavBot, zCavTop, tPb, tSn, tCu, envBounds, vm.ColorSettings, isLight);
            }

            bool showCustomObjects = environment && (Interactive || vm.ShowShieldEnclosure) && ShowCustomEnvironmentObjects && hasCustom;
            if (showCustomObjects)
            {
                DrawCustomEnvironmentObjects(context, ToScreen, vm, isLight, projectedPass: false);
            }

            // 2. Draw Master Envelope 2D Transform (X, Z, Theta)
            Matrix detMatrix = Matrix.CreateTranslation(-cx, -cy)
                             * Matrix.CreateRotation(detTiltRad)
                             * Matrix.CreateTranslation(cx + vm.DetectorXMm * scale, cy - vm.DetectorZMm * scale);

            // 3. Draw Symmetry Axis (Center-line)
            var axisPen = new Pen(PaletteBrush(isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8")), 1.0,
                new DashStyle(new double[] { 6, 4, 2, 4 }, 0));
            double axisZTop = isShield ? zShieldTop + 10.0 : totalLength / 2.0 + sourceSpan + 10.0;
            double axisZBot = isShield ? zShieldBot - 10.0 : -totalLength / 2.0 - 15.0;

            if (Interactive || isRoom && Math.Abs(detTiltRad - Math.PI / 2.0) < 0.25)
            {
                // When detector is horizontal, draw the centerline through the rotated detector
                using (context.PushTransform(detMatrix))
                {
                    context.DrawLine(axisPen, ToScreen(0, axisZTop), ToScreen(0, axisZBot));
                }
            }
            else
            {
                context.DrawLine(axisPen, ToScreen(0, axisZTop), ToScreen(0, axisZBot));
            }

            // 4. Draw Detector Assembly Geometry with Master Envelope 2D Transform
            using (context.PushTransform(detMatrix))
            {
                if(vm.UsesExpandedCoaxial)
                {
                    DrawExpandedCoaxial(context,ToScreen,vm);
                }
                else if (vm.UsesIndependentGeometry)
                {
                    DrawIndependent(context, ToScreen, vm);
                }
                else if (topology == "well_type")
                {
                    DrawWellType(context, ToScreen, rCryst, lCryst, tRef, tCas, tWin, tLg, enablePmt, lPmt, rWell, dWell, tLiner,
                        casingBrush, casingPen, reflectorBrush, reflectorPen, crystalBrush, crystalPen, cavityBrush, vm.ColorSettings.WellCavityColor);
                }
                else if (topology == "coaxial")
                {
                    DrawCoaxial(context, ToScreen, scale, rCryst, lCryst, tCas, tWin, rCore, dCore, tOdl, tIdl, rBullet, rBoreTip, rPin, lPin,
                        crystalBrush, crystalPen, deadLayerBrush, deadLayerPen, cavityBrush, vm.ColorSettings, CoaxialDisplayDimensions.From(vm));
                }
                else
                {
                    DrawSolidCylinder(context, ToScreen, rCryst, lCryst, tRef, tCas, tWin, tLg, enablePmt, lPmt,
                        casingBrush, casingPen, reflectorBrush, reflectorPen, crystalBrush, crystalPen);
                }
            }

            // 5. Draw Radioactive Source & Container with Source 2D Transform (relative to Detector)
            Point srcPivot = ToScreen(0, srcRefZ - vm.SourceZMm + sourceCenterOffset);
            double srcShiftX = vm.SourceXMm * scale;
            double srcShiftY = -vm.SourceZMm * scale;
            Matrix srcMatrix = Matrix.CreateTranslation(-srcPivot.X, -srcPivot.Y)
                             * Matrix.CreateRotation(srcThetaRad)
                             * Matrix.CreateTranslation(srcPivot.X + srcShiftX, srcPivot.Y + srcShiftY);
            Matrix combinedSrcMatrix = srcMatrix * detMatrix;
            using (context.PushTransform(combinedSrcMatrix))
            {
                DrawSource(context, ToScreen, scale, vm, sourceDimensions,
                    rCryst, lCryst, rWell, dWell, inWell, isLight, ShowOverlays && _zoomFactor <= 10);
            }

            if (showCustomObjects)
            {
                DrawCustomEnvironmentObjects(context, ToScreen, vm, isLight, projectedPass: true);
            }

            LastInfoCardBounds = default;
            LastWarningBadgeBounds = default;
            LastLegendBounds = default;
            LastNavigationHudBounds = default;
            LastFoilCardBounds = default;
            LastLegendRowBounds = Array.Empty<Rect>();

            // Macro annotations leave the viewport at high magnification. Keep
            // micro measurements in viewport space instead of scaling their text.
            if (!Interactive && _zoomFactor <= 10)
            {
                if (vm.IsRectangular)
                    DrawText(context, $"W × H × T = {vm.WidthMm:G4} × {vm.HeightMm:G4} × {vm.ThicknessMm:G4} mm", ToScreen(-rCryst, -lCryst / 2 - 5), 11,
                        isLight ? PaletteBrush(Brushes.DarkSlateGray) : PaletteBrush(Brushes.LightSkyBlue));
                else DrawAnnotations(context, ToScreen, scale, cx, cy, frontWindowZ, detTiltRad, topology, inWell,
                    rCryst, lCryst, tRef, tCas, rWell, dWell, rCore, dCore, standoff, zDetBot, isLight);
                if (ShowOverlays)
                    DrawInfoOverlay(context, w, h, vm, topology, material, inWell, isLight);
            }
            AnnotationBounds.Clear();
            if (Interactive) DrawPartHighlight(context, ToScreen, scale, isLight);
            if (vm.IsCompositeFoilSource && _zoomFactor > 10 && Shows(SchematicLayer.Dimensions))
                DrawFoilMeasurements(context, ToScreen, combinedSrcMatrix, sourceDimensions,
                    srcRefZ - vm.SourceZMm, vm, w, h, isLight);
            DrawNavigationHud(context, w, h, scale, vm, isLight);
            if (Interactive)
                DrawPartAnnotations(context, ToScreen, scale, vm, isLight);
            else if (ShowOverlays && vm.GetGeometryWarningSummary() is { HasGeometryWarning: true } warning)
            {
                DrawGeometryWarningOverlay(context, w, h, warning, isLight);
            }

            }
        }

        private void DrawIndependent(DrawingContext context, Func<double,double,Point> screen, MainViewModel vm)
        {
            double half=vm.IsRectangular ? vm.WidthMm/2 : vm.DetectorRadiusMm;
            double h=vm.IsRectangular ? vm.ThicknessMm : vm.DetectorLengthMm;
            void Rect(double x1,double x2,double z1,double z2,IBrush fill,IPen? pen=null) => context.DrawRectangle(fill,pen,new Rect(screen(x1,z2),screen(x2,z1)));
            var passive=PaletteBrush(vm.ColorSettings.HousingColor);
            double c=vm.CasingThicknessMm, w=vm.WindowThicknessMm>=0 ? vm.WindowThicknessMm : c;
            Rect(-half-c,half+c,-h/2-c,h/2+w,passive,new Pen(PaletteBrush(Brushes.SlateGray),1));
            Rect(-half,half,-h/2,h/2,PaletteBrush(Color.Parse("#CBD5E1")));
            Rect(-half+vm.SideDeadLayerMm,half-vm.SideDeadLayerMm,-h/2+vm.RearDeadLayerMm,h/2-vm.FrontDeadLayerMm,GetCrystalBrush(vm.DetectorMaterial, vm),new Pen(GetCrystalOutlineBrush(vm.DetectorMaterial, vm),1));
            if(vm.IsWellType)
            {
                double rw=vm.WellRadiusMm, liner=vm.WellLinerThicknessMm, bottom=h/2-vm.WellDepthMm;
                Rect(-rw-liner-vm.FrontDeadLayerMm,rw+liner+vm.FrontDeadLayerMm,bottom-liner-vm.FrontDeadLayerMm,h/2,PaletteBrush(Brushes.LightGray));
                Rect(-rw-liner,rw+liner,bottom-liner,h/2+w,passive);
                Rect(-rw,rw,bottom,h/2+w,PaletteBrush(vm.ColorSettings.BackgroundColor),new Pen(PaletteBrush(vm.ColorSettings.WellCavityColor),1));
            }
        }

        private void DrawSolidCylinder(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            double rCryst,
            double lCryst,
            double tRef,
            double tCas,
            double tWin,
            double tLg,
            bool enablePmt,
            double lPmt,
            IBrush casingBrush, IPen casingPen,
            IBrush reflectorBrush, IPen reflectorPen,
            IBrush crystalBrush, IPen crystalPen)
        {
            double zFrontCryst = lCryst / 2.0;
            double zRearCryst = -lCryst / 2.0;
            double zFrontCan = zFrontCryst + tRef + tWin;
            double zRearCan = zRearCryst - tLg - (enablePmt ? lPmt : 0.0) - tCas;
            double rCan = rCryst + tRef + tCas;

            // 1. Outer Aluminum / Stainless Steel Casing Can
            if (tCas > 0.01 || tWin > 0.01)
            {
                var pTopLeft = toScreen(-rCan, zFrontCan);
                var pBotRight = toScreen(rCan, zRearCan);
                context.FillRectangle(casingBrush, new Rect(pTopLeft, pBotRight), 3);
                context.DrawRectangle(casingPen, new Rect(pTopLeft, pBotRight), 3);
            }

            // 2. PMT Dynode / Base Structure (Optional Backscatter Model)
            if (enablePmt && lPmt > 0.1)
            {
                double rPmt = rCryst + tRef;
                double zTopPmt = zRearCryst - tLg;
                double zBotPmt = zTopPmt - lPmt;
                var pmtBrush = PaletteBrush(Color.Parse("#1E293B"));
                var pmtPen = new Pen(PaletteBrush(Color.Parse("#475569")), 1.0);
                var pPmtTopLeft = toScreen(-rPmt, zTopPmt);
                var pPmtBotRight = toScreen(rPmt, zBotPmt);
                context.FillRectangle(pmtBrush, new Rect(pPmtTopLeft, pPmtBotRight), 2);
                context.DrawRectangle(pmtPen, new Rect(pPmtTopLeft, pPmtBotRight), 2);

                int numSlats = 4;
                var slatPen = new Pen(PaletteBrush(Color.Parse("#64748B")), 1.0);
                for (int i = 1; i <= numSlats; i++)
                {
                    double zSlat = zTopPmt - (lPmt * i / (numSlats + 1));
                    double rSlat = rPmt * 0.75;
                    context.DrawLine(slatPen, toScreen(-rSlat, zSlat), toScreen(rSlat, zSlat));
                }
            }

            // 3. Rear Optical Exit Window / Light Guide
            // Attached directly to bottom face of the active crystal: no bottom reflector!
            if (tLg > 0.001)
            {
                double rLg = rCryst + tRef;
                double zTopLg = zRearCryst;
                double zBotLg = zTopLg - tLg;
                var lgBrush = PaletteBrush(Color.Parse("#5538BDF8"));
                var lgPen = new Pen(PaletteBrush(Color.Parse("#38BDF8")), 1.0);
                var pLgTopLeft = toScreen(-rLg, zTopLg);
                var pLgBotRight = toScreen(rLg, zBotLg);
                context.FillRectangle(lgBrush, new Rect(pLgTopLeft, pLgBotRight), 1);
                context.DrawRectangle(lgPen, new Rect(pLgTopLeft, pLgBotRight), 1);
            }

            // 4. Reflector: strictly on front entrance face and cylindrical side mantle (no bottom reflector)
            if (tRef > 0.01)
            {
                double rRef = rCryst + tRef;
                var pFrontRefTL = toScreen(-rRef, zFrontCryst + tRef);
                var pFrontRefBR = toScreen(rRef, zFrontCryst);
                context.FillRectangle(reflectorBrush, new Rect(pFrontRefTL, pFrontRefBR), 1);
                context.DrawRectangle(reflectorPen, new Rect(pFrontRefTL, pFrontRefBR), 1);

                var pLeftRefTL = toScreen(-rRef, zFrontCryst);
                var pLeftRefBR = toScreen(-rCryst, zRearCryst);
                context.FillRectangle(reflectorBrush, new Rect(pLeftRefTL, pLeftRefBR));
                context.DrawRectangle(reflectorPen, new Rect(pLeftRefTL, pLeftRefBR));

                var pRightRefTL = toScreen(rCryst, zFrontCryst);
                var pRightRefBR = toScreen(rRef, zRearCryst);
                context.FillRectangle(reflectorBrush, new Rect(pRightRefTL, pRightRefBR));
                context.DrawRectangle(reflectorPen, new Rect(pRightRefTL, pRightRefBR));
            }

            // 5. Active Crystal Base
            var pCrystTopLeft = toScreen(-rCryst, zFrontCryst);
            var pCrystBotRight = toScreen(rCryst, zRearCryst);
            context.FillRectangle(crystalBrush, new Rect(pCrystTopLeft, pCrystBotRight), 1);
            context.DrawRectangle(crystalPen, new Rect(pCrystTopLeft, pCrystBotRight), 1);
        }

        private void DrawWellType(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            double rCryst,
            double lCryst,
            double tRef,
            double tCas,
            double tWin,
            double tLg,
            bool enablePmt,
            double lPmt,
            double rWell,
            double dWell,
            double tLiner,
            IBrush casingBrush, IPen casingPen,
            IBrush reflectorBrush, IPen reflectorPen,
            IBrush crystalBrush, IPen crystalPen,
            IBrush cavityBrush, Color wellColor)
        {
            double rCut = rWell + tLiner + tRef;
            double zFrontCryst = lCryst / 2.0;
            double zRearCryst = -lCryst / 2.0;
            double zFrontCan = zFrontCryst + tRef + tWin;
            double zRearCan = zRearCryst - tLg - (enablePmt ? lPmt : 0.0) - tCas;
            double zWellBot = zFrontCryst - dWell;
            double rCan = rCryst + tRef + tCas;

            // 1. Outer Casing Can
            if (tCas > 0.01 || tWin > 0.01)
            {
                var pTopLeft = toScreen(-rCan, zFrontCan);
                var pBotRight = toScreen(rCan, zRearCan);
                context.FillRectangle(casingBrush, new Rect(pTopLeft, pBotRight), 3);
                context.DrawRectangle(casingPen, new Rect(pTopLeft, pBotRight), 3);
            }

            // 2. PMT Dynode / Base Structure
            if (enablePmt && lPmt > 0.1)
            {
                double rPmt = rCryst + tRef;
                double zTopPmt = zRearCryst - tLg;
                double zBotPmt = zTopPmt - lPmt;
                var pmtBrush = PaletteBrush(Color.Parse("#1E293B"));
                var pmtPen = new Pen(PaletteBrush(Color.Parse("#475569")), 1.0);
                var pPmtTopLeft = toScreen(-rPmt, zTopPmt);
                var pPmtBotRight = toScreen(rPmt, zBotPmt);
                context.FillRectangle(pmtBrush, new Rect(pPmtTopLeft, pPmtBotRight), 2);
                context.DrawRectangle(pmtPen, new Rect(pPmtTopLeft, pPmtBotRight), 2);

                int numSlats = 4;
                var slatPen = new Pen(PaletteBrush(Color.Parse("#64748B")), 1.0);
                for (int i = 1; i <= numSlats; i++)
                {
                    double zSlat = zTopPmt - (lPmt * i / (numSlats + 1));
                    double rSlat = rPmt * 0.75;
                    context.DrawLine(slatPen, toScreen(-rSlat, zSlat), toScreen(rSlat, zSlat));
                }
            }

            // 3. Rear Optical Exit Window / Light Guide
            if (tLg > 0.001)
            {
                double rLg = rCryst + tRef;
                double zTopLg = zRearCryst;
                double zBotLg = zTopLg - tLg;
                var lgBrush = PaletteBrush(Color.Parse("#5538BDF8"));
                var lgPen = new Pen(PaletteBrush(Color.Parse("#38BDF8")), 1.0);
                var pLgTopLeft = toScreen(-rLg, zTopLg);
                var pLgBotRight = toScreen(rLg, zBotLg);
                context.FillRectangle(lgBrush, new Rect(pLgTopLeft, pLgBotRight), 1);
                context.DrawRectangle(lgPen, new Rect(pLgTopLeft, pLgBotRight), 1);
            }

            // 4. Reflector: strictly on front entrance face and cylindrical side mantle (no bottom reflector)
            if (tRef > 0.01)
            {
                double rRef = rCryst + tRef;
                var pFrontRefTL = toScreen(-rRef, zFrontCryst + tRef);
                var pFrontRefBR = toScreen(rRef, zFrontCryst);
                context.FillRectangle(reflectorBrush, new Rect(pFrontRefTL, pFrontRefBR), 1);
                context.DrawRectangle(reflectorPen, new Rect(pFrontRefTL, pFrontRefBR), 1);

                var pLeftRefTL = toScreen(-rRef, zFrontCryst);
                var pLeftRefBR = toScreen(-rCryst, zRearCryst);
                context.FillRectangle(reflectorBrush, new Rect(pLeftRefTL, pLeftRefBR));
                context.DrawRectangle(reflectorPen, new Rect(pLeftRefTL, pLeftRefBR));

                var pRightRefTL = toScreen(rCryst, zFrontCryst);
                var pRightRefBR = toScreen(rRef, zRearCryst);
                context.FillRectangle(reflectorBrush, new Rect(pRightRefTL, pRightRefBR));
                context.DrawRectangle(reflectorPen, new Rect(pRightRefTL, pRightRefBR));
            }

            // 5. Active Crystal Base
            var pCrystTopLeft = toScreen(-rCryst, zFrontCryst);
            var pCrystBotRight = toScreen(rCryst, zRearCryst);
            context.FillRectangle(crystalBrush, new Rect(pCrystTopLeft, pCrystBotRight), 1);
            context.DrawRectangle(crystalPen, new Rect(pCrystTopLeft, pCrystBotRight), 1);

            // 6. Well Cut-out (displays Reflector + Liner + Cavity)
            double zCutBot = zWellBot - tLiner - tRef;
            var pCutTopLeft = toScreen(-rCut, zFrontCryst + tRef + 0.1);
            var pCutBotRight = toScreen(rCut, zCutBot);
            context.FillRectangle(reflectorBrush, new Rect(pCutTopLeft, pCutBotRight));
            context.DrawRectangle(reflectorPen, new Rect(pCutTopLeft, pCutBotRight));

            // 7. Liner inside well
            if (tLiner > 0.01)
            {
                double rLiner = rWell + tLiner;
                double zLinerBot = zWellBot - tLiner;
                var pLinerTopLeft = toScreen(-rLiner, zFrontCan + 0.1);
                var pLinerBotRight = toScreen(rLiner, zLinerBot);
                context.FillRectangle(casingBrush, new Rect(pLinerTopLeft, pLinerBotRight));
                context.DrawRectangle(casingPen, new Rect(pLinerTopLeft, pLinerBotRight));
            }

            // 8. Well Cavity (Air space)
            var pCavTopLeft = toScreen(-rWell, zFrontCan + 0.5);
            var pCavBotRight = toScreen(rWell, zWellBot);
            context.FillRectangle(cavityBrush, new Rect(pCavTopLeft, pCavBotRight));
            context.DrawRectangle(new Pen(PaletteBrush(wellColor), 1.0), new Rect(pCavTopLeft, pCavBotRight));
        }

        private void DrawCoaxial(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            double scale,
            double rCryst,
            double lCryst,
            double tCas,
            double tWin,
            double rCore,
            double dCore,
            double tOdl,
            double tIdl,
            double rBullet,
            double rBoreTip,
            double rPin,
            double lPin,
            IBrush crystalBrush, IPen crystalPen,
            IBrush deadLayerBrush, IPen deadLayerPen,
            IBrush cavityBrush, EventDisplayColorSettings colors, CoaxialDisplayDimensions dimensions)
        {
            double zFrontCryst = lCryst / 2.0;
            double zRearCryst = -lCryst / 2.0;

            double rDeadOuter = dimensions.OuterRadius;
            double zDeadTop = dimensions.OuterCrystalTop;
            double rCuOuter = dimensions.CupRadius;
            double zCupTop = zDeadTop;
            double zCupBot = dimensions.CupBottomZ;
            double zHookBot = dimensions.HookBottomZ;
            double rVac = dimensions.VacuumRadius;
            double zVacTop = dimensions.VacuumTop;
            double zVacBot = dimensions.VacuumBottom;
            double rCryoOuter = dimensions.CryostatRadius;
            double zCryoTop = dimensions.FrontWindowZ;
            double zCryoBot = dimensions.CryostatBottom;

            // 1. Aluminum Cryostat Outer Shell (Mantle & Rear Plate)
            var pCryoTL = toScreen(-rCryoOuter, zVacTop);
            var pCryoBR = toScreen(rCryoOuter, zCryoBot);
            var cryoShellBrush = PaletteBrush(colors.HousingColor);
            var cryoShellPen = new Pen(PaletteBrush(Color.Parse("#CBD5E1")), 1.0);
            context.FillRectangle(cryoShellBrush, new Rect(pCryoTL, pCryoBR), 2);
            context.DrawRectangle(cryoShellPen, new Rect(pCryoTL, pCryoBR), 2);

            // 2. Cryostat Vacuum Gap (insulating interior)
            var pVacTL = toScreen(-rVac, zVacTop);
            var pVacBR = toScreen(rVac, zVacBot);
            context.FillRectangle(cavityBrush, new Rect(pVacTL, pVacBR));

            // 3. Front Entrance Window highlight (Carbon Fiber / Beryllium / Al)
            var pWinTL = toScreen(-rCryoOuter, zCryoTop);
            var pWinBR = toScreen(rCryoOuter, zVacTop);
            var winBrush = PaletteBrush(colors.CryostatColor);
            var winPen = new Pen(PaletteBrush(Color.Parse("#38BDF8")), 1.0);
            context.FillRectangle(winBrush, new Rect(pWinTL, pWinBR));
            context.DrawRectangle(winPen, new Rect(pWinTL, pWinBR));

            // 4. Electrolytic Copper Mounting Cup
            var cuBrush = PaletteBrush(colors.ShieldCopperColor); // Copper bronze
            var cuPen = new Pen(PaletteBrush(Color.Parse("#D97706")), 1.0);

            // Left vertical side mantle: from -(rDeadOuter + tCu) to -rDeadOuter, from zCupBot to zCupTop
            var pCuLeftTL = toScreen(-rCuOuter, zCupTop);
            var pCuLeftBR = toScreen(-rDeadOuter, zCupBot);
            context.FillRectangle(cuBrush, new Rect(pCuLeftTL, pCuLeftBR));
            context.DrawRectangle(cuPen, new Rect(pCuLeftTL, pCuLeftBR));

            // Right vertical side mantle: from rDeadOuter to rCuOuter, from zCupBot to zCupTop
            var pCuRightTL = toScreen(rDeadOuter, zCupTop);
            var pCuRightBR = toScreen(rCuOuter, zCupBot);
            context.FillRectangle(cuBrush, new Rect(pCuRightTL, pCuRightBR));
            context.DrawRectangle(cuPen, new Rect(pCuRightTL, pCuRightBR));

            // Bottom Hook / Flange: horizontal bars extending towards core bore
            // Left hook: from -(rDeadOuter + tCu) to -rCore, from zHookBot to zCupBot
            var pHookLeftTL = toScreen(-rCuOuter, zCupBot);
            var pHookLeftBR = toScreen(-rCore, zHookBot);
            context.FillRectangle(cuBrush, new Rect(pHookLeftTL, pHookLeftBR));
            context.DrawRectangle(cuPen, new Rect(pHookLeftTL, pHookLeftBR));

            // Right hook: from +rCore to +(rDeadOuter + tCu), from zHookBot to zCupBot
            var pHookRightTL = toScreen(rCore, zCupBot);
            var pHookRightBR = toScreen(rCuOuter, zHookBot);
            context.FillRectangle(cuBrush, new Rect(pHookRightTL, pHookRightBR));
            context.DrawRectangle(cuPen, new Rect(pHookRightTL, pHookRightBR));

            // Parametric concentric bulletized polygon builder matching main_HPGE_Schematic_rev1.py
            StreamGeometry BuildBulletizedPath(double r, double zR, double zF, double rArc, double cxArc, double czArc)
            {
                var geom = new StreamGeometry();
                using (var gctx = geom.Open())
                {
                    gctx.BeginFigure(toScreen(-r, zR), true);
                    if (rArc > 0.1)
                    {
                        gctx.LineTo(toScreen(-r, czArc));
                        int steps = 16;
                        for (int i = 1; i <= steps; i++)
                        {
                            double theta = Math.PI - (Math.PI / 2.0) * (i / (double)steps);
                            double x = -cxArc + rArc * Math.Cos(theta);
                            double z = czArc + rArc * Math.Sin(theta);
                            gctx.LineTo(toScreen(x, z));
                        }
                        gctx.LineTo(toScreen(cxArc, zF));
                        for (int i = 1; i <= steps; i++)
                        {
                            double theta = (Math.PI / 2.0) - (Math.PI / 2.0) * (i / (double)steps);
                            double x = cxArc + rArc * Math.Cos(theta);
                            double z = czArc + rArc * Math.Sin(theta);
                            gctx.LineTo(toScreen(x, z));
                        }
                        gctx.LineTo(toScreen(r, zR));
                    }
                    else
                    {
                        gctx.LineTo(toScreen(-r, zF));
                        gctx.LineTo(toScreen(r, zF));
                        gctx.LineTo(toScreen(r, zR));
                    }
                    gctx.EndFigure(true);
                }
                return geom;
            }

            // Shared corner arc center ensuring exact uniform dead layer thickness across curved shoulder
            double cornerCenterX = rCryst - rBullet;
            double cornerCenterZ = zFrontCryst - rBullet;

            // 5. Outer Dead Layer Shell (as outer bulletized envelope)
            var odlGeom = BuildBulletizedPath(rDeadOuter, zRearCryst, zDeadTop, rBullet + tOdl, cornerCenterX, cornerCenterZ);
            context.DrawGeometry(deadLayerBrush, deadLayerPen, odlGeom);

            // 6. Active Germanium Region (concentric bulletized core)
            double rAct = rCryst;
            double zFrontAct = zFrontCryst;
            double rBulletAct = rBullet;
            var actGeom = BuildBulletizedPath(rAct, zRearCryst, zFrontAct, rBulletAct, cornerCenterX, cornerCenterZ);
            context.DrawGeometry(crystalBrush, crystalPen, actGeom);

            // Parametric rounded inner core bore builder matching main_HPGE_Schematic_rev1.py
            StreamGeometry BuildBorePath(double rBore, double zR, double depth, double rRound)
            {
                var geom = new StreamGeometry();
                using (var gctx = geom.Open())
                {
                    rRound = Math.Max(rBore, rRound);
                    double d = Math.Sqrt(Math.Max(0.0, rRound * rRound - rBore * rBore));
                    double h = rRound - d;
                    double zTop = zR + depth;
                    double zChord = zTop - h;
                    double zCenter = zTop - rRound;
                    double thetaRight = Math.Atan2(d, rBore);
                    double thetaLeft = Math.PI - thetaRight;

                    gctx.BeginFigure(toScreen(-rBore, zR), true);
                    gctx.LineTo(toScreen(-rBore, zChord));

                    int steps = 16;
                    for (int i = 1; i <= steps; i++)
                    {
                        double alpha = thetaLeft - (thetaLeft - thetaRight) * (i / (double)steps);
                        double x = rRound * Math.Cos(alpha);
                        double z = zCenter + rRound * Math.Sin(alpha);
                        gctx.LineTo(toScreen(x, z));
                    }

                    gctx.LineTo(toScreen(rBore, zChord));
                    gctx.LineTo(toScreen(rBore, zR));
                    gctx.EndFigure(true);
                }
                return geom;
            }

            // 7. Inner Dead Layer Shell on rounded bore
            double rBoreOuter = rCore + tIdl;
            double dBoreOuter = dCore + tIdl;
            double rTipOuter = rBoreTip + tIdl;
            var idlGeom = BuildBorePath(rBoreOuter, zRearCryst, dBoreOuter, rTipOuter);
            context.DrawGeometry(deadLayerBrush, deadLayerPen, idlGeom);

            // 8. Core Bore Hole Cavity (Rounded tip cap)
            var boreCavityGeom = BuildBorePath(rCore, zRearCryst, dCore, rBoreTip);
            context.DrawGeometry(cavityBrush, new Pen(PaletteBrush(Color.Parse("#38BDF8")), 1.0), boreCavityGeom);

            // 9. Central Copper Contact Pin Electrode
            double pinR = Math.Min(rCore - 0.1, Math.Max(0.1, rPin));
            double rRoundPin = Math.Max(rCore, rBoreTip);
            double pinLMax = (dCore - rRoundPin) + Math.Sqrt(Math.Max(0.0, rRoundPin * rRoundPin - pinR * pinR));
            double pinL = Math.Min(Math.Max(0.5, lPin), Math.Max(0.5, pinLMax - 0.01));
            var pinBrush = PaletteBrush(Color.Parse("#EA580C")); // Copper Orange
            var pinPen = new Pen(PaletteBrush(Color.Parse("#C2410C")), 1.0);
            var pinTopLeft = toScreen(-pinR, zRearCryst + pinL);
            var pinBotRight = toScreen(pinR, zHookBot); // Pin passes through copper hook to cryostat base
            var pinRect = new Rect(pinTopLeft, pinBotRight);
            context.FillRectangle(pinBrush, pinRect);
            context.DrawRectangle(pinPen, pinRect);

            // The native coaxial assembly has no extra front Mylar layer.

        }

        private (IBrush brush, IPen pen) GetContainerWallStyling(string wallMat)
        {
            var m = wallMat?.ToLowerInvariant() ?? "";
            if (m.Contains("glass") || m.Contains("pyrex") || m.Contains("borosilicate"))
                return (PaletteBrush(Color.Parse("#2034D399")), new Pen(PaletteBrush(Color.Parse("#34D399")), 1.2)); // Glass mint green
            if (m.Contains("plexi") || m.Contains("pmma") || m.Contains("acrylic"))
                return (PaletteBrush(Color.Parse("#20FBBF24")), new Pen(PaletteBrush(Color.Parse("#FBBF24")), 1.2)); // Acrylic amber
            if (m.Contains("al") || m.Contains("steel") || m.Contains("metal"))
                return (PaletteBrush(Color.Parse("#3094A3B8")), new Pen(PaletteBrush(Color.Parse("#94A3B8")), 1.2)); // Metal silver
            if (m.Contains("teflon") || m.Contains("ptfe"))
                return (PaletteBrush(Color.Parse("#25F8FAFC")), new Pen(PaletteBrush(Color.Parse("#E2E8F0")), 1.2)); // Teflon white
            // Default: Polyethylene
            return (PaletteBrush(Color.Parse("#1A38BDF8")), new Pen(PaletteBrush(Color.Parse("#38BDF8")), 1.2));
        }

        private (IBrush brush, IPen pen) GetEncapsulationMaterialStyling(string mat)
        {
            var m = mat?.ToLowerInvariant() ?? "";
            if (m.Contains("plexi") || m.Contains("pmma") || m.Contains("acrylic"))
                return (PaletteBrush(Color.Parse("#40FBBF24")), new Pen(PaletteBrush(Color.Parse("#F59E0B")), 1.2)); // Amber acrylic
            if (m.Contains("epoxy"))
                return (PaletteBrush(Color.Parse("#50D97706")), new Pen(PaletteBrush(Color.Parse("#B45309")), 1.0)); // Epoxy amber-orange
            if (m.Contains("mylar") || m.Contains("kapton"))
                return (PaletteBrush(Color.Parse("#50F97316")), new Pen(PaletteBrush(Color.Parse("#EA580C")), 1.0)); // Polyimide orange
            if (m.Contains("steel") || m.Contains("pt") || m.Contains("platinum"))
                return (PaletteBrush(Color.Parse("#5064748B")), new Pen(PaletteBrush(Color.Parse("#94A3B8")), 1.2)); // Steel / metal
            if (m.Contains("al") || m.Contains("aluminum"))
                return (PaletteBrush(Color.Parse("#4094A3B8")), new Pen(PaletteBrush(Color.Parse("#CBD5E1")), 1.2)); // Aluminum
            if (m.Contains("filter") || m.Contains("paper"))
                return (PaletteBrush(Color.Parse("#40F1F5F9")), new Pen(PaletteBrush(Color.Parse("#CBD5E1")), 1.0)); // Filter paper
            if (m.Contains("poly") || m.Contains("plastic"))
                return (PaletteBrush(Color.Parse("#4038BDF8")), new Pen(PaletteBrush(Color.Parse("#0284C7")), 1.2)); // Plastic
            // Default: translucent gray
            return (PaletteBrush(Color.Parse("#3564748B")), new Pen(PaletteBrush(Color.Parse("#94A3B8")), 1.0));
        }

        private void DrawSource(
            DrawingContext context, Func<double, double, Point> toScreen, double scale,
            MainViewModel vm, SourceDisplayDimensions dimensions,
            double rCryst, double lCryst, double rWell, double dWell, bool inWell, bool isLight, bool showDetails)
        {
            var colors = vm.ColorSettings;
            string topology = vm.Topology, nuclideName = SourceLabel(vm);
            string containerGeom = vm.SourceGeometry, matrixMat = vm.MatrixMaterial;
            string containerWallMat = vm.ContainerWallMaterial;
            double diskRadius = dimensions.DiskRadius, standoff = Math.Max(0, vm.StandoffDistanceMm);
            double fillHeight = Math.Max(1, vm.MatrixFillHeightMm), containerWall = dimensions.Wall;
            double vialRadius = dimensions.VialRadius, vialHeight = dimensions.VialHeight;
            double marRadius = dimensions.MarinelliRadius, marHeight = dimensions.MarinelliHeight;
            double marWellDepth = dimensions.MarinelliDepth, marGap = Math.Max(0.5, vm.MarinelliAnnularGapMm);
            double sampleVolMl = vm.SampleVolumeMl;
            bool encEnabled = vm.EncapsulationEnabled, encInverted = vm.EncapsulationInverted;
            string encPlugMat = vm.EncapsulationPlugMaterial, encWinMat = vm.EncapsulationWindowMaterial;
            string encBackMat = vm.EncapsulationBackingMaterial;
            double encBodyDia = dimensions.BodyRadius * 2, encActDia = dimensions.ActiveRadius * 2;
            var wallBrush = PaletteBrush(colors.SourceContainerColor);
            var wallPen = new Pen(wallBrush, 1.0);
            var matrixBrush = PaletteBrush(Color.FromArgb(75, colors.SourceActiveColor.R, colors.SourceActiveColor.G, colors.SourceActiveColor.B));
            var matrixPen = new Pen(PaletteBrush(colors.SourceActiveColor), 1.0);
            var sparkBrush = PaletteBrush(colors.SourceActiveColor);
            var rayPen = new Pen(PaletteBrush(Color.Parse("#F59E0B")), 1.0, new DashStyle(new double[] { 3, 3 }, 0));

            double zFront = dimensions.FrontWindowZ;

            if (containerGeom == "cylinder_vial")
            {
                double zVialBot = (topology == "well_type" && inWell) 
                    ? ((lCryst / 2.0) - dWell + standoff)
                    : (zFront + standoff);

                double rVial = vialRadius;

                double zVialTop = zVialBot + vialHeight;

                // 1. Container Shell
                var pVialTopLeft = toScreen(-rVial, zVialTop);
                var pVialBotRight = toScreen(rVial, zVialBot);
                context.FillRectangle(wallBrush, new Rect(pVialTopLeft, pVialBotRight));
                context.DrawRectangle(wallPen, new Rect(pVialTopLeft, pVialBotRight));

                // 2. Matrix Fill
                double rMatrix = Math.Max(0.5, rVial - containerWall);
                double zMatBot = zVialBot + containerWall;
                double hMat = dimensions.FillHeight;
                double zMatTop = zMatBot + hMat;

                var pMatTopLeft = toScreen(-rMatrix, zMatTop);
                var pMatBotRight = toScreen(rMatrix, zMatBot);
                context.FillRectangle(matrixBrush, new Rect(pMatTopLeft, pMatBotRight));
                context.DrawRectangle(matrixPen, new Rect(pMatTopLeft, pMatBotRight));

                // 3. Volumetric Radioactive Point Cloud (Deterministic seed for stable visual sparkles)
                var rng = new Random(42);
                for (int i = 0; i < 20; i++)
                {
                    double pr = (rng.NextDouble() * 2.0 - 1.0) * rMatrix * 0.85;
                    double pz = zMatBot + rng.NextDouble() * hMat;
                    Point pSpark = toScreen(pr, pz);
                    context.DrawEllipse(sparkBrush, null, pSpark, 2.0, 2.0);

                    // Occasional photon emission ray towards detector
                    if (i % 4 == 0)
                    {
                        Point pTarget = toScreen(pr * 0.5, zFront);
                        context.DrawLine(rayPen, pSpark, pTarget);
                    }
                }

                // Callout label
                string matLabel = matrixMat.Contains("WATER") ? "Water" : (matrixMat.Contains("SILICON") ? "Soil" : "Air");
                string wallLabel = containerWallMat.Replace("G4_", "").Replace("_", " ");
                string vialText = !ShowOverlays ? $"{nuclideName} · vial" : $"☢ {nuclideName} in {wallLabel} Vial ({sampleVolMl:F1} mL {matLabel})";
                DrawText(context, vialText, new Point(pVialBotRight.X + 8, (pVialTopLeft.Y + pVialBotRight.Y) / 2.0 - 8), 11,
                    PaletteBrush(isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8")));
            }
            else if (containerGeom == "marinelli")
            {
                double rDetOuter = dimensions.DetectorOuterRadius;
                double rCav = rDetOuter + marGap;
                double rMarOut = marRadius;
                double zCavCeil = zFront + standoff;
                double zMarBot = zCavCeil - marWellDepth;
                double zMarTop = zMarBot + marHeight;

                // 1. Container Cross-Section Shell:
                // Left mantle: [-rMarOut, -rCav] from zMarBot to zCavCeil
                var pLeftMantleTopLeft = toScreen(-rMarOut, zCavCeil);
                var pLeftMantleBotRight = toScreen(-rCav, zMarBot);
                context.FillRectangle(wallBrush, new Rect(pLeftMantleTopLeft, pLeftMantleBotRight));
                context.DrawRectangle(wallPen, new Rect(pLeftMantleTopLeft, pLeftMantleBotRight));

                // Right mantle: [rCav, rMarOut] from zMarBot to zCavCeil
                var pRightMantleTopLeft = toScreen(rCav, zCavCeil);
                var pRightMantleBotRight = toScreen(rMarOut, zMarBot);
                context.FillRectangle(wallBrush, new Rect(pRightMantleTopLeft, pRightMantleBotRight));
                context.DrawRectangle(wallPen, new Rect(pRightMantleTopLeft, pRightMantleBotRight));

                // Top cylinder: [-rMarOut, rMarOut] from zCavCeil to zMarTop
                var pTopCylTopLeft = toScreen(-rMarOut, zMarTop);
                var pTopCylBotRight = toScreen(rMarOut, zCavCeil);
                context.FillRectangle(wallBrush, new Rect(pTopCylTopLeft, pTopCylBotRight));
                context.DrawRectangle(wallPen, new Rect(pTopCylTopLeft, pTopCylBotRight));

                // 2. Sample Matrix Fill:
                double rAnnIn = rCav + containerWall;
                double rAnnOut = rMarOut - containerWall;
                double zAnnBot = zMarBot + containerWall;
                double zAnnTopMax = zCavCeil + containerWall;
                double hAnnMax = zAnnTopMax - zAnnBot;
                double hFill = fillHeight;

                double hAnnMat = Math.Min(hAnnMax, hFill);
                double zAnnMatTop = zAnnBot + hAnnMat;

                // Left annular matrix fill
                var pLMatTopLeft = toScreen(-rAnnOut, zAnnMatTop);
                var pLMatBotRight = toScreen(-rAnnIn, zAnnBot);
                context.FillRectangle(matrixBrush, new Rect(pLMatTopLeft, pLMatBotRight));
                context.DrawRectangle(matrixPen, new Rect(pLMatTopLeft, pLMatBotRight));

                // Right annular matrix fill
                var pRMatTopLeft = toScreen(rAnnIn, zAnnMatTop);
                var pRMatBotRight = toScreen(rAnnOut, zAnnBot);
                context.FillRectangle(matrixBrush, new Rect(pRMatTopLeft, pRMatBotRight));
                context.DrawRectangle(matrixPen, new Rect(pRMatTopLeft, pRMatBotRight));

                // Top matrix fill (if fillHeight > hAnnMax)
                if (hFill > hAnnMax)
                {
                    double hTopAvail = Math.Max(0.0, zMarTop - containerWall - zAnnTopMax);
                    double hTopMat = Math.Min(hTopAvail, hFill - hAnnMax);
                    double zTopMatTop = zAnnTopMax + hTopMat;

                    var pTMatTopLeft = toScreen(-rAnnOut, zTopMatTop);
                    var pTMatBotRight = toScreen(rAnnOut, zAnnTopMax);
                    context.FillRectangle(matrixBrush, new Rect(pTMatTopLeft, pTMatBotRight));
                    context.DrawRectangle(matrixPen, new Rect(pTMatTopLeft, pTMatBotRight));
                }

                // 3. Volumetric sparkles
                var rng = new Random(77);
                for (int i = 0; i < 28; i++)
                {
                    double pr, pz;
                    if (rng.NextDouble() < 0.55 || hFill <= hAnnMax)
                    {
                        // In annular mantles (left or right)
                        double sign = rng.NextDouble() < 0.5 ? -1.0 : 1.0;
                        pr = sign * (rAnnIn + rng.NextDouble() * (rAnnOut - rAnnIn));
                        pz = zAnnBot + rng.NextDouble() * hAnnMat;
                    }
                    else
                    {
                        // In top disk
                        pr = (rng.NextDouble() * 2.0 - 1.0) * rAnnOut * 0.9;
                        double hTopMat = Math.Min(zMarTop - containerWall - zAnnTopMax, hFill - hAnnMax);
                        pz = zAnnTopMax + rng.NextDouble() * hTopMat;
                    }

                    Point pSpark = toScreen(pr, pz);
                    context.DrawEllipse(sparkBrush, null, pSpark, 2.0, 2.0);

                    if (i % 5 == 0)
                    {
                        Point pTarget = toScreen(pr * 0.3, zFront - 10.0);
                        context.DrawLine(rayPen, pSpark, pTarget);
                    }
                }

                // Callout label
                string matLabel = matrixMat.Contains("WATER") ? "Water" : (matrixMat.Contains("SILICON") ? "Soil" : "Air");
                string wallLabel = containerWallMat.Replace("G4_", "").Replace("_", " ");
                string marText = !ShowOverlays ? $"{nuclideName} · Marinelli" : $"☢ {nuclideName} in {wallLabel} Marinelli ({sampleVolMl:F1} mL {matLabel})";
                DrawText(context, marText, new Point(pRightMantleBotRight.X + 8, (pTopCylTopLeft.Y + pTopCylBotRight.Y) / 2.0 - 8), 11,
                    PaletteBrush(isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8")));
            }
            else if (encEnabled)
            {
                // Physical Source Encapsulation & Generic Check Source Form Factor
                double srcZ;
                if (topology == "well_type" && inWell)
                {
                    double zWellBot = (lCryst / 2.0) - dWell;
                    srcZ = zWellBot + standoff;
                }
                else
                {
                    srcZ = zFront + standoff;
                }

                if (vm.IsCompositeFoilSource)
                {
                    DrawCompositeFoilSource(context, toScreen, scale, vm, dimensions, srcZ, isLight, showDetails);
                    return;
                }

                double rBody = dimensions.BodyRadius;
                double tBody = dimensions.BodyThickness;
                double rWellCoin = dimensions.InsertRadius;
                double rAct = dimensions.ActiveRadius;
                double tWin = dimensions.WindowThickness;
                double tAct = dimensions.ActiveThickness;
                double tBack = dimensions.BackingThickness;

                double zCoinBot = srcZ;
                double zCoinTop = srcZ + tBody;

                IBrush bodyBrush = PaletteBrush(colors.SourceContainerColor);
                IPen bodyPen = new Pen(bodyBrush, 1);
                var (plugBrush, plugPen) = GetEncapsulationMaterialStyling(encPlugMat);
                var (winBrush, winPen) = GetEncapsulationMaterialStyling(encWinMat);
                var (backBrush, backPen) = GetEncapsulationMaterialStyling(encBackMat);

                // 1. Outer Annular Body Rim (from rWellCoin to rBody, left & right)
                var pRimL_TL = toScreen(-rBody, zCoinTop);
                var pRimL_BR = toScreen(-rWellCoin, zCoinBot);
                context.FillRectangle(bodyBrush, new Rect(pRimL_TL, pRimL_BR));
                context.DrawRectangle(bodyPen, new Rect(pRimL_TL, pRimL_BR));

                var pRimR_TL = toScreen(rWellCoin, zCoinTop);
                var pRimR_BR = toScreen(rBody, zCoinBot);
                context.FillRectangle(bodyBrush, new Rect(pRimR_TL, pRimR_BR));
                context.DrawRectangle(bodyPen, new Rect(pRimR_TL, pRimR_BR));

                // 2. Multi-layer Stack in Central Well:
                // Normal orientation: bottom face is closest to detector (-Z)
                // Window at bottom (zCoinBot to zCoinBot + tWin)
                // Active core above window (zCoinBot + tWin to zCoinBot + tWin + tAct)
                // Plug fill from (zCoinBot + tWin + tAct to zCoinTop - tBack)
                // Backing at top (zCoinTop - tBack to zCoinTop)
                // Inverted: everything flipped (backing at bottom, active core near top, window at top)
                double zActBot, zActTop;
                if (!encInverted)
                {
                    // Backing (at top)
                    if (tBack > 0)
                    {
                        var pBackTL = toScreen(-rWellCoin, zCoinTop);
                        var pBackBR = toScreen(rWellCoin, zCoinTop - tBack);
                        context.FillRectangle(backBrush, new Rect(pBackTL, pBackBR));
                        context.DrawRectangle(backPen, new Rect(pBackTL, pBackBR));
                    }

                    // Well Plug / Epoxy Fill (between active deposit and backing)
                    double zPlugBot = zCoinBot + tWin + tAct;
                    double zPlugTop = zCoinTop - tBack;
                    if (zPlugTop > zPlugBot)
                    {
                        var pPlugTL = toScreen(-rWellCoin, zPlugTop);
                        var pPlugBR = toScreen(rWellCoin, zPlugBot);
                        context.FillRectangle(plugBrush, new Rect(pPlugTL, pPlugBR));
                        context.DrawRectangle(plugPen, new Rect(pPlugTL, pPlugBR));
                    }

                    // Window (at bottom facing detector)
                    if (tWin > 0)
                    {
                        var pWinTL = toScreen(-rWellCoin, zCoinBot + tWin);
                        var pWinBR = toScreen(rWellCoin, zCoinBot);
                        context.FillRectangle(winBrush, new Rect(pWinTL, pWinBR));
                        context.DrawRectangle(winPen, new Rect(pWinTL, pWinBR));
                    }

                    zActBot = zCoinBot + tWin;
                    zActTop = zCoinBot + tWin + tAct;
                }
                else
                {
                    // Inverted: Backing at bottom facing detector
                    if (tBack > 0)
                    {
                        var pBackTL = toScreen(-rWellCoin, zCoinBot + tBack);
                        var pBackBR = toScreen(rWellCoin, zCoinBot);
                        context.FillRectangle(backBrush, new Rect(pBackTL, pBackBR));
                        context.DrawRectangle(backPen, new Rect(pBackTL, pBackBR));
                    }

                    // Well Plug / Epoxy Fill (between backing and active deposit)
                    double zPlugBot = zCoinBot + tBack;
                    double zPlugTop = zCoinTop - tWin - tAct;
                    if (zPlugTop > zPlugBot)
                    {
                        var pPlugTL = toScreen(-rWellCoin, zPlugTop);
                        var pPlugBR = toScreen(rWellCoin, zPlugBot);
                        context.FillRectangle(plugBrush, new Rect(pPlugTL, pPlugBR));
                        context.DrawRectangle(plugPen, new Rect(pPlugTL, pPlugBR));
                    }

                    // Window (at top facing away from detector)
                    if (tWin > 0)
                    {
                        var pWinTL = toScreen(-rWellCoin, zCoinTop);
                        var pWinBR = toScreen(rWellCoin, zCoinTop - tWin);
                        context.FillRectangle(winBrush, new Rect(pWinTL, pWinBR));
                        context.DrawRectangle(winPen, new Rect(pWinTL, pWinBR));
                    }

                    zActBot = zCoinTop - tWin - tAct;
                    zActTop = zCoinTop - tWin;
                }

                // Annular plug fill surrounding active deposit if rAct < rWellCoin
                if (rAct < rWellCoin)
                {
                    var pAnnL_TL = toScreen(-rWellCoin, zActTop);
                    var pAnnL_BR = toScreen(-rAct, zActBot);
                    context.FillRectangle(plugBrush, new Rect(pAnnL_TL, pAnnL_BR));

                    var pAnnR_TL = toScreen(rAct, zActTop);
                    var pAnnR_BR = toScreen(rWellCoin, zActBot);
                    context.FillRectangle(plugBrush, new Rect(pAnnR_TL, pAnnR_BR));
                }

                // 3. Active Core Layer (Bright Red Active Spot)
                var haloBrush = PaletteBrush(Color.Parse("#50EF4444"));
                var sourceBrush = PaletteBrush(colors.SourceActiveColor);
                var sourcePen = new Pen(PaletteBrush(colors.SourceActiveColor), 1.2);

                var pActTL = toScreen(-rAct, zActTop);
                var pActBR = toScreen(rAct, zActBot);
                Rect actRect = new Rect(pActTL, pActBR);
                context.DrawRectangle(haloBrush, null, actRect.Inflate(2), 1.5, 1.5);
                context.DrawRectangle(sourceBrush, sourcePen, actRect);

                // Emission rays towards detector
                Point actCenter = toScreen(0, (zActBot + zActTop) / 2.0);
                Point pLeft = toScreen(-rAct, zActBot);
                Point pRight = toScreen(rAct, zActBot);
                Point targetLeft = toScreen(-rCryst * 0.9, zFront);
                Point targetMid = toScreen(0, zFront);
                Point targetRight = toScreen(rCryst * 0.9, zFront);
                context.DrawLine(rayPen, pLeft, targetLeft);
                context.DrawLine(rayPen, actCenter, targetMid);
                context.DrawLine(rayPen, pRight, targetRight);

                // Active center bead
                context.DrawEllipse(PaletteBrush(Brushes.White), null, actCenter, 1.5, 1.5);

                // Inverted Orientation Indicator Arrow
                if (encInverted)
                {
                    var invPen = new Pen(PaletteBrush(Color.Parse("#F59E0B")), 1.2);
                    Point pArrTop = toScreen(-rBody - 4, zCoinTop);
                    Point pArrBot = toScreen(-rBody - 4, zCoinBot);
                    context.DrawLine(invPen, pArrTop, pArrBot);
                    context.DrawLine(invPen, pArrBot, new Point(pArrBot.X - 3, pArrBot.Y - 4));
                    context.DrawLine(invPen, pArrBot, new Point(pArrBot.X + 3, pArrBot.Y - 4));
                }

                // Callout label
                var encBrush = PaletteBrush(isLight ? Color.Parse("#B45309") : Color.Parse("#FDE047"));
                string invTag = encInverted ? " 🔄 [INVERTED: Backing Facing Det]" : "";
                string encText = !ShowOverlays ? $"{nuclideName} · Ø{encBodyDia:G4} mm" : $"☢ {nuclideName} Check Source (Ø {encBodyDia:F1} mm × {tBody:F1} mm, Core Ø {encActDia:F1} mm){invTag}";
                var pOuterBR = toScreen(rBody, zCoinBot);
                DrawText(context, encText, new Point(pOuterBR.X + 8, actCenter.Y - 8), 11, encBrush);
            }
            else
            {
                // Baseline: Point / Thin Disk Source
                // In axial (r-z) plane, a disk facing the front entrance window of the detector
                // projects as a transverse line segment parallel to the entrance window,
                // spanning from r = -R_disk to r = +R_disk at axial position z = srcZ.
                double srcZ;
                double srcR = Math.Max(0, diskRadius);

                if (topology == "well_type" && inWell)
                {
                    double zWellBot = (lCryst / 2.0) - dWell;
                    srcZ = zWellBot + standoff;
                }
                else
                {
                    srcZ = zFront + standoff;
                }

                Point srcCenter = toScreen(0, srcZ);
                double halfW = srcR * scale;
                // An ideal emission disk has no physical axial thickness.
                double halfH = 0;

                Point pLeft = new Point(srcCenter.X - halfW, srcCenter.Y);
                Point pRight = new Point(srcCenter.X + halfW, srcCenter.Y);

                // Emission rays
                if (topology == "well_type" && inWell)
                {
                    for (int a = 0; a < 360; a += 30)
                    {
                        double rad = a * Math.PI / 180.0;
                        double rayLen = (rWell + 8.0) * scale;
                        double originOffset = Math.Cos(rad) * Math.Min(halfW * 0.7, (rWell * 0.5) * scale);
                        Point pStart = new Point(srcCenter.X + originOffset, srcCenter.Y);
                        Point pEnd = new Point(srcCenter.X + Math.Cos(rad) * rayLen, srcCenter.Y + Math.Sin(rad) * rayLen);
                        context.DrawLine(rayPen, pStart, pEnd);
                    }
                }
                else
                {
                    Point targetLeft = toScreen(-rCryst * 0.9, zFront);
                    Point targetMid = toScreen(0, zFront);
                    Point targetRight = toScreen(rCryst * 0.9, zFront);
                    context.DrawLine(rayPen, pLeft, targetLeft);
                    context.DrawLine(rayPen, srcCenter, targetMid);
                    context.DrawLine(rayPen, pRight, targetRight);
                }

                var sourceBrush = PaletteBrush(colors.SourceActiveColor);
                var sourcePen = new Pen(PaletteBrush(colors.SourceActiveColor), 1.2);
                var capPen = sourcePen;

                // Physical transverse extent; stroke width is a screen-space cue.
                context.DrawLine(new Pen(sourceBrush, 1.5), pLeft, pRight);
                if (srcR == 0)
                {
                    // Screen-space locator for an ideal point, not a material volume.
                    context.DrawLine(sourcePen, new Point(srcCenter.X - 4, srcCenter.Y), new Point(srcCenter.X + 4, srcCenter.Y));
                    context.DrawLine(sourcePen, new Point(srcCenter.X, srcCenter.Y - 4), new Point(srcCenter.X, srcCenter.Y + 4));
                }

                // End-cap tick markers
                context.DrawLine(capPen, new Point(srcCenter.X - halfW, srcCenter.Y - halfH - 2), new Point(srcCenter.X - halfW, srcCenter.Y + halfH + 2));
                context.DrawLine(capPen, new Point(srcCenter.X + halfW, srcCenter.Y - halfH - 2), new Point(srcCenter.X + halfW, srcCenter.Y + halfH + 2));

                // Active center bead
                if (srcR == 0) context.DrawEllipse(sourceBrush, null, srcCenter, 1.5, 1.5);

                // Dimension callout for disk diameter when disk radius is significant
                if (!Interactive && !inWell && diskRadius >= 2.0 && halfW > 12)
                {
                    double dimY = srcCenter.Y - halfH - 6;
                    var diskDimPen = new Pen(PaletteBrush(Color.Parse("#EF4444")), 1.0);
                    context.DrawLine(diskDimPen, new Point(srcCenter.X - halfW, dimY), new Point(srcCenter.X + halfW, dimY));
                    context.DrawLine(diskDimPen, new Point(srcCenter.X - halfW, dimY - 3), new Point(srcCenter.X - halfW, dimY + 3));
                    context.DrawLine(diskDimPen, new Point(srcCenter.X + halfW, dimY - 3), new Point(srcCenter.X + halfW, dimY + 3));
                    DrawText(context, $"Ø {srcR * 2.0:F1} mm", new Point(srcCenter.X - 22, dimY - 14), 10,
                        PaletteBrush(isLight ? Color.Parse("#DC2626") : Color.Parse("#F87171")));
                }

                string srcLabel = !ShowOverlays
                    ? (srcR > 0 ? $"{nuclideName} · Ø{srcR * 2.0:G4} mm" : $"{nuclideName} · point")
                    : inWell
                        ? (srcR > 0 ? $"☢ {nuclideName} (In Well, Ø={srcR * 2.0:F1} mm)" : $"☢ {nuclideName} (In Well, Point)")
                        : (srcR > 0 ? $"☢ {nuclideName} (Disk Ø={srcR * 2.0:F1} mm, r={srcR:F1} mm)" : $"☢ {nuclideName} (Point Source)");
                DrawText(context, srcLabel, new Point(srcCenter.X + halfW + 8, srcCenter.Y - 8), 11,
                    PaletteBrush(isLight ? Color.Parse("#B91C1C") : Color.Parse("#FCA5A5")));
            }
        }

        private Color FoilColor(int index) => index switch
        {
            0 => Color.Parse("#64748B"), // Platinum: neutral metal.
            1 => Color.Parse("#B7791F"), // Kapton: amber.
            2 => Color.Parse("#4C83AA"), // Aluminum: cool blue.
            _ => Color.Parse("#528D78") // Mylar: teal.
        };

        private void DrawCompositeFoilSource(DrawingContext context, Func<double, double, Point> screen,
            double scale, MainViewModel vm, SourceDisplayDimensions dimensions, double frontZ, bool isLight, bool showDetails)
        {
            // Every axis uses the same physical mm-to-pixel scale, at all zoom levels.
            double displayThickness = dimensions.BodyThickness;
            double cursor = displayThickness;
            var outline = new Pen(PaletteBrush(isLight ? Color.Parse("#334155") : Color.Parse("#CBD5E1")), 0.6);
            double MapZ(double z) => vm.EncapsulationInverted ? frontZ + displayThickness - z : frontZ + z;
            for (int i = 0; i < TypeMFoilDisk.Layers.Count; i++)
            {
                var layer = TypeMFoilDisk.Layers[i];
                double thickness = layer.ThicknessMm;
                double a = MapZ(cursor), b = MapZ(cursor - thickness);
                var bounds = new Rect(screen(-dimensions.BodyRadius, Math.Max(a, b)), screen(dimensions.BodyRadius, Math.Min(a, b)));
                context.DrawRectangle(PaletteBrush(FoilColor(i)), outline, bounds);
                cursor -= thickness;
            }
            double activeZ = MapZ(TypeMFoilDisk.ActivePlaneFromFrontMm);
            var activePen = new Pen(PaletteBrush(vm.ColorSettings.SourceActiveColor), 2.2);
            context.DrawLine(activePen, screen(-dimensions.ActiveRadius, activeZ), screen(dimensions.ActiveRadius, activeZ));
            var label = screen(dimensions.BodyRadius, frontZ + displayThickness / 2);
            var textBrush = PaletteBrush(isLight ? Color.Parse("#1E293B") : Color.Parse("#E2E8F0"));
            if (!showDetails) return;
            DrawText(context, $"Composite foil disc · Ø {dimensions.BodyRadius * 2:G4} mm", new Point(label.X + 8, label.Y - 22), 11, textBrush);
            DrawText(context, "Pt 25.4 / Kapton 65 / Al 25.4 / Mylar 254 µm", new Point(label.X + 8, label.Y - 6), 10, textBrush);
            DrawText(context, $"Planar Ø {dimensions.ActiveRadius * 2:G4} mm · true scale", new Point(label.X + 8, label.Y + 10), 10, textBrush);
        }

        private void DrawAnnotations(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            double scale,
            double cx,
            double cy,
            double frontWindowZ,
            double detTiltRad,
            string topology,
            bool inWell,
            double rCryst,
            double lCryst,
            double tRef,
            double tCas,
            double rWell,
            double dWell,
            double rCore,
            double dCore,
            double standoff,
            double assemblyBottomZ,
            bool isLight = false)
        {
            var dimPen = new Pen(PaletteBrush(isLight ? Color.Parse("#475569") : Color.Parse("#64748B")), 1.0); // Slate 600 in light mode
            var dimTextBrush = PaletteBrush(isLight ? Color.Parse("#0F172A") : Color.Parse("#94A3B8"));
            bool isLyingDown = Math.Abs(detTiltRad - Math.PI / 2.0) < 0.25;

            if (isLyingDown)
            {
                // In horizontal orientation (rotated 90 deg clockwise):
                // Crystal X spans from cx - (lCryst / 2.0) * scale to cx + (lCryst / 2.0) * scale
                // Crystal Y spans from cy - rCryst * scale to cy + rCryst * scale
                double xLeft = cx - (lCryst / 2.0) * scale;
                double xRight = cx + (lCryst / 2.0) * scale;

                // 1. Crystal Length (horizontal dimension line above crystal)
                double dimYLen = cy - (rCryst + tCas + tRef) * scale - 20.0;
                context.DrawLine(dimPen, new Point(xLeft, dimYLen), new Point(xRight, dimYLen));
                context.DrawLine(dimPen, new Point(xLeft, dimYLen - 4), new Point(xLeft, dimYLen + 4));
                context.DrawLine(dimPen, new Point(xRight, dimYLen - 4), new Point(xRight, dimYLen + 4));
                string lenText = $"L = {lCryst:F1} mm";
                DrawTextCentered(context, lenText, (xLeft + xRight) / 2.0, dimYLen - 14, 10.5, dimTextBrush);

                // 2. Crystal Diameter (vertical dimension line to the left of crystal)
                double dimX = xLeft - (tRef + tCas) * scale - 22.0;
                double yTop = cy - rCryst * scale;
                double yBot = cy + rCryst * scale;
                context.DrawLine(dimPen, new Point(dimX, yTop), new Point(dimX, yBot));
                context.DrawLine(dimPen, new Point(dimX - 4, yTop), new Point(dimX + 4, yTop));
                context.DrawLine(dimPen, new Point(dimX - 4, yBot), new Point(dimX + 4, yBot));
                string diamText = $"Ø {rCryst * 2.0:F1} mm";
                DrawText(context, diamText, new Point(dimX - 65, (yTop + yBot) / 2.0 - 7), 10.5, dimTextBrush);

                // 3. Standoff distance (horizontal dimension line between window and source)
                if (!inWell && standoff > 0.1)
                {
                    double winX = cx + frontWindowZ * scale;
                    double srcX = cx + (frontWindowZ + standoff) * scale;
                    if (Math.Abs(srcX - winX) > 4)
                    {
                        double sY = cy - (rCryst + tRef + tCas) * scale - 20.0;
                        context.DrawLine(dimPen, new Point(winX, sY), new Point(srcX, sY));
                        context.DrawLine(dimPen, new Point(winX, sY - 3), new Point(winX, sY + 3));
                        context.DrawLine(dimPen, new Point(srcX, sY - 3), new Point(srcX, sY + 3));
                        DrawTextCentered(context, $"Standoff {standoff:F1} mm", (winX + srcX) / 2.0, sY - 14, 10,
                            PaletteBrush(isLight ? Color.Parse("#B45309") : Color.Parse("#F59E0B")));
                    }
                }
            }
            else
            {
                // 1. Crystal Diameter (horizontal annotation at bottom)
                double zRear = -(lCryst / 2.0);
                Point pCrystLeft = toScreen(-rCryst, zRear);
                Point pCrystRight = toScreen(rCryst, zRear);
                double dimY = Math.Max(pCrystLeft.Y, toScreen(0, assemblyBottomZ).Y) + 18;

                context.DrawLine(dimPen, new Point(pCrystLeft.X, dimY), new Point(pCrystRight.X, dimY));
                context.DrawLine(dimPen, new Point(pCrystLeft.X, dimY - 4), new Point(pCrystLeft.X, dimY + 4));
                context.DrawLine(dimPen, new Point(pCrystRight.X, dimY - 4), new Point(pCrystRight.X, dimY + 4));
                string diamText = $"Ø {rCryst * 2.0:F1} mm";
                DrawTextCentered(context, diamText, (pCrystLeft.X + pCrystRight.X) / 2.0, dimY + 4, 10.5, dimTextBrush);

                // 2. Crystal Length (vertical annotation on left)
                Point pTopCryst = toScreen(-rCryst, lCryst / 2.0);
                Point pBotCryst = toScreen(-rCryst, -lCryst / 2.0);
                double dimX = pTopCryst.X - 25;

                context.DrawLine(dimPen, new Point(dimX, pTopCryst.Y), new Point(dimX, pBotCryst.Y));
                context.DrawLine(dimPen, new Point(dimX - 4, pTopCryst.Y), new Point(dimX + 4, pTopCryst.Y));
                context.DrawLine(dimPen, new Point(dimX - 4, pBotCryst.Y), new Point(dimX + 4, pBotCryst.Y));
                string lenText = $"L = {lCryst:F1} mm";
                DrawText(context, lenText, new Point(dimX - 65, (pTopCryst.Y + pBotCryst.Y) / 2.0 - 7), 10.5, dimTextBrush);

                // 3. Topology specific dimensions
                if (topology == "well_type")
                {
                    Point pWellTop = toScreen(rWell, lCryst / 2.0);
                    Point pWellBot = toScreen(rWell, (lCryst / 2.0) - dWell);
                    double wellDimX = pWellTop.X + 22;
                    context.DrawLine(dimPen, new Point(wellDimX, pWellTop.Y), new Point(wellDimX, pWellBot.Y));
                    context.DrawLine(dimPen, new Point(wellDimX - 3, pWellTop.Y), new Point(wellDimX + 3, pWellTop.Y));
                    context.DrawLine(dimPen, new Point(wellDimX - 3, pWellBot.Y), new Point(wellDimX + 3, pWellBot.Y));
                    DrawText(context, $"Well D={dWell:F1} mm", new Point(wellDimX + 6, (pWellTop.Y + pWellBot.Y) / 2.0 - 7), 10,
                        PaletteBrush(isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8")));
                }
                else if (topology == "coaxial")
                {
                    Point pCoreBot = toScreen(rCore, -lCryst / 2.0);
                    Point pCoreTop = toScreen(rCore, (-lCryst / 2.0) + dCore);
                    double coreDimX = pCoreBot.X + 18;
                    context.DrawLine(dimPen, new Point(coreDimX, pCoreBot.Y), new Point(coreDimX, pCoreTop.Y));
                    context.DrawLine(dimPen, new Point(coreDimX - 3, pCoreBot.Y), new Point(coreDimX + 3, pCoreBot.Y));
                    context.DrawLine(dimPen, new Point(coreDimX - 3, pCoreTop.Y), new Point(coreDimX + 3, pCoreTop.Y));
                    DrawText(context, $"Bore D={dCore:F1} mm", new Point(coreDimX + 6, (pCoreBot.Y + pCoreTop.Y) / 2.0 - 7), 10,
                        PaletteBrush(isLight ? Color.Parse("#7C3AED") : Color.Parse("#A78BFA")));
                }

                // 4. Standoff distance (if external)
                if (!inWell)
                {
                    double zFront = frontWindowZ;
                    Point pFront = toScreen(0, zFront);
                    Point pSrc = toScreen(0, zFront + standoff);
                    if (Math.Abs(pFront.Y - pSrc.Y) > 6)
                    {
                        double sX = pFront.X + 35;
                        context.DrawLine(dimPen, new Point(sX, pFront.Y), new Point(sX, pSrc.Y));
                        context.DrawLine(dimPen, new Point(sX - 3, pFront.Y), new Point(sX + 3, pFront.Y));
                        context.DrawLine(dimPen, new Point(sX - 3, pSrc.Y), new Point(sX + 3, pSrc.Y));
                        DrawText(context, $"Standoff {standoff:F1} mm", new Point(sX + 6, (pFront.Y + pSrc.Y) / 2.0 - 6), 10,
                            PaletteBrush(isLight ? Color.Parse("#B45309") : Color.Parse("#F59E0B")));
                    }
                }
            }
        }

        // Retain the original schematic estimate in the inspector's legend.
        internal static double SchematicVolume(MainViewModel vm)
        {
            if (vm.UsesIndependentGeometry) return vm.IndependentActiveVolumeMm3 / 1000;
            string topology = vm.Topology;
            double rCryst = Math.Max(5, vm.DetectorRadiusMm), lCryst = Math.Max(10, vm.DetectorLengthMm);
            double rWell = Math.Min(rCryst - 2, Math.Max(2, vm.WellRadiusMm));
            double dWell = Math.Min(lCryst - 5, Math.Max(2, vm.WellDepthMm));
            double rCore = Math.Min(rCryst - 3, Math.Max(2, vm.CoaxialCoreRadiusMm));
            double dCore = Math.Min(lCryst - 5, Math.Max(5, vm.CoaxialCoreDepthMm));
            double tOdl = Math.Max(0, vm.CoaxialOuterDeadLayerMm);
            double activeVolCm3 = (Math.PI * rCryst * rCryst * lCryst) / 1000.0;
            if (topology == "well_type")
            {
                double wellVolCm3 = (Math.PI * rWell * rWell * dWell) / 1000.0;
                activeVolCm3 = Math.Max(0.1, activeVolCm3 - wellVolCm3);
            }
            else if (topology == "coaxial")
            {
                double rAct = Math.Max(1.0, rCryst - tOdl);
                double lAct = Math.Max(1.0, lCryst - 2.0 * tOdl);
                double coreVolCm3 = (Math.PI * rCore * rCore * dCore) / 1000.0;
                activeVolCm3 = Math.Max(0.1, (Math.PI * rAct * rAct * lAct) / 1000.0 - coreVolCm3);
            }

            return activeVolCm3;
        }

        private void DrawInfoOverlay(
            DrawingContext context,
            double w, double h,
            MainViewModel vm,
            string topology,
            string material,
            bool inWell,
            bool isLight = false)
        {
            string topoName = topology switch
            {
                "well_type" => "Well-Type Scintillation Counter",
                "coaxial" => "Closed-End Coaxial HPGe",
                _ => "Solid Cylindrical Detector"
            };
            if (vm.IsRectangular) topoName = "Rectangular semiconductor";
            else if (vm.UsesIndependentGeometry && vm.IsWellType) topoName = "HPGe front sample well";
            else if (vm.UsesIndependentGeometry) topoName = "Broad-energy HPGe cylinder";

            double activeVolCm3 = SchematicVolume(vm);
            string matText = $"Material: {material} (ρ = {vm.DetectorDensityGcm3:F2} g/cm³)";
            string volText = $"Active Crystal Volume: {activeVolCm3:F1} cm³";
            string placeText = inWell
                ? "Geometry: 4π Internal Cavity (Near 100% Geometry)"
                : $"Geometry: 2π External Facing (Standoff = {vm.StandoffDistanceMm:F1} mm)";
            string envText = $"Environment: {vm.SelectedEnvironmentPreset.Name}";
            if (vm.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized"))
                placeText = inWell ? "Geometry: internal sample well; high solid angle" : $"External source; standoff {vm.StandoffDistanceMm:F1} mm";
            string atmoText = $"Atmosphere: {vm.AtmosphereDisplayName}";

            const double padX = 14.0;
            const double padTop = 12.0;
            const double padBottom = 12.0;
            const double headerGap = 7.0;
            const double lineGap = 4.0;
            const double cardLeft = 14.0;
            const double cardTop = 14.0;
            double maxCardW = Math.Max(220.0, w - cardLeft * 2.0);
            double maxTextW = Math.Max(180.0, maxCardW - padX * 2.0);

            var titleFormatted = CreateFormattedText(
                topoName,
                InfoHeaderFontSize,
                isLight ? PaletteBrush(Color.Parse("#0F172A")) : PaletteBrush(Brushes.White),
                FontWeight.Bold);
            if (titleFormatted.Width > maxTextW)
                titleFormatted.MaxTextWidth = maxTextW;

            var detailSpecs = new (string Text, IBrush Brush)[]
            {
                (matText, PaletteBrush(isLight ? Color.Parse("#334155") : Color.Parse("#CBD5E1"))),
                (volText, PaletteBrush(isLight ? Color.Parse("#0369A1") : Color.Parse("#38BDF8"))),
                (placeText, PaletteBrush(isLight ? Color.Parse("#B45309") : Color.Parse("#F59E0B"))),
                (envText, PaletteBrush(isLight ? Color.Parse("#6D28D9") : Color.Parse("#A78BFA"))),
                (atmoText, PaletteBrush(isLight ? Color.Parse("#0369A1") : Color.Parse("#38BDF8")))
            };

            var detailFormatted = new List<FormattedText>(detailSpecs.Length);
            double maxMeasuredW = titleFormatted.Width;
            double contentH = titleFormatted.Height + headerGap;

            for (int i = 0; i < detailSpecs.Length; i++)
            {
                var fmt = CreateFormattedText(detailSpecs[i].Text, InfoDetailFontSize, detailSpecs[i].Brush);
                if (fmt.Width > maxTextW)
                    fmt.MaxTextWidth = maxTextW;
                maxMeasuredW = Math.Max(maxMeasuredW, fmt.Width);
                contentH += fmt.Height + (i < detailSpecs.Length - 1 ? lineGap : 0.0);
                detailFormatted.Add(fmt);
            }

            double cardWidth = Math.Min(maxCardW, Math.Max(310.0, maxMeasuredW + padX * 2.0));
            double cardHeight = padTop + contentH + padBottom;
            Rect cardRect = new Rect(cardLeft, cardTop, cardWidth, cardHeight);
            LastInfoCardBounds = cardRect;

            var cardBg = isLight
                ? PaletteBrush(Color.FromArgb(240, 255, 255, 255))
                : PaletteBrush(Color.Parse("#D80F172A"));
            var cardBorder = new Pen(PaletteBrush(isLight ? Color.Parse("#CBD5E1") : Color.Parse("#334155")), 1.0);
            context.FillRectangle(cardBg, cardRect, 7);
            context.DrawRectangle(cardBorder, cardRect, 7);

            double textX = cardLeft + padX;
            double curY = cardTop + padTop;
            context.DrawText(titleFormatted, new Point(textX, curY));
            curY += titleFormatted.Height + headerGap;

            for (int i = 0; i < detailFormatted.Count; i++)
            {
                var fmt = detailFormatted[i];
                context.DrawText(fmt, new Point(textX, curY));
                curY += fmt.Height + (i < detailFormatted.Count - 1 ? lineGap : 0.0);
            }

            // Legend badges at Bottom Left
            DrawLegend(context, 14, h, vm, w, isLight);
        }

        private void DrawGeometryWarningOverlay(
            DrawingContext context,
            double viewWidth,
            double viewHeight,
            GeometryWarningSummary warning,
            bool isLight)
        {
            double rightAvailW = viewWidth - 14.0 - (LastInfoCardBounds.Height > 0 ? LastInfoCardBounds.Right + 12.0 : 14.0);
            if (rightAvailW >= 200.0)
            {
                double maxW = Math.Min(360.0, rightAvailW);
                LastWarningBadgeBounds = ViewportWarningOverlay.DrawBanner(
                    context, viewWidth - 14.0, 14.0, alignRight: true, maxW,
                    warning.SummaryMessage, warning.Messages.Count, isLight);
                return;
            }

            double belowTop = LastInfoCardBounds.Height > 0 ? LastInfoCardBounds.Bottom + 8.0 : 14.0;
            double bottomLimit = LastLegendBounds.Height > 0 ? LastLegendBounds.Top - 8.0 : viewHeight - 90.0;
            if (belowTop + 56.0 <= bottomLimit)
            {
                double maxW = Math.Min(360.0, viewWidth - 28.0);
                LastWarningBadgeBounds = ViewportWarningOverlay.DrawBanner(
                    context, 14.0, belowTop, alignRight: false, maxW,
                    warning.SummaryMessage, warning.Messages.Count, isLight);
            }
        }

        internal List<(string Label, IBrush Fill, IBrush Stroke)> LegendBadges(MainViewModel vm)
        {
            if (VectorModel is { } model) return VectorLegend(vm, model);
            string topology = vm.Topology;
            var badges = new List<(string Label, IBrush Fill, IBrush Stroke)>();
            static string FormatWindowShort(string? mat) => mat switch
            {
                "G4_GRAPHITE" => "CF/Graphite",
                "G4_Be" => "Be",
                "G4_Al" => "Al",
                "G4_KAPTON" => "Kapton",
                "G4_MYLAR" => "Mylar",
                "G4_Pyrex_Glass" => "Pyrex",
                "G4_SILICON_DIOXIDE" => "SiO₂ Quartz",
                "G4_PLEXIGLASS" => "PMMA",
                _ => string.IsNullOrWhiteSpace(mat) ? "Default" : mat.Replace("G4_", "").Replace("_", " ")
            };

            if (vm.UsesIndependentGeometry)
            {
                badges.Add(($"Active {vm.DetectorMaterial}", GetCrystalBrush(vm.DetectorMaterial, vm), GetCrystalOutlineBrush(vm.DetectorMaterial, vm)));
                badges.Add(("Inactive host/contact layer", PaletteBrush(Brushes.LightGray), PaletteBrush(Brushes.SlateGray)));
                badges.Add(($"Window ({vm.WindowMaterial})", PaletteBrush(Brushes.LightGray), PaletteBrush(Brushes.SlateGray)));
                badges.Add(("Housing (Al)", PaletteBrush(Brushes.SlateGray), PaletteBrush(Brushes.LightGray)));
                if (vm.IsWellType) badges.Add(("Clear well / Al liner", PaletteBrush(Brushes.Gray), PaletteBrush(Brushes.Cyan)));
            }
            else if (topology == "coaxial")
            {
                badges.Add(($"Active Crystal ({vm.DetectorMaterial})", GetCrystalBrush(vm.DetectorMaterial, vm), GetCrystalOutlineBrush(vm.DetectorMaterial, vm)));
                badges.Add(("Dead Layer (Inactive Ge)", PaletteBrush(Color.Parse("#3B0764")), PaletteBrush(Brushes.Purple)));
                badges.Add(("Mounting Cup (Electrolytic Cu)", PaletteBrush(Color.Parse("#B45309")), PaletteBrush(Brushes.Orange)));
                badges.Add(("Cryostat Mantle/Rear (Al-6061)", PaletteBrush(vm.ColorSettings.HousingColor), PaletteBrush(Brushes.LightGray)));
                badges.Add(($"Window ({vm.WindowThicknessMm:G4} mm {FormatWindowShort(vm.WindowMaterial)})", PaletteBrush(vm.ColorSettings.CryostatColor), PaletteBrush(Brushes.DeepSkyBlue)));
                badges.Add(("Contact Pin (Copper)", PaletteBrush(Color.Parse("#EA580C")), PaletteBrush(Brushes.OrangeRed)));
                badges.Add(("Bore Cavity (Vacuum)", PaletteBrush(Color.Parse("#090D16")), PaletteBrush(Brushes.Cyan)));
            }
            else if (topology == "well_type")
            {
                badges.Add(($"Active Crystal ({vm.DetectorMaterial})", GetCrystalBrush(vm.DetectorMaterial, vm), GetCrystalOutlineBrush(vm.DetectorMaterial, vm)));
                badges.Add(("Reflector (PTFE / MgO)", PaletteBrush(Color.Parse("#E2E8F0")), PaletteBrush(Brushes.White)));
                badges.Add(("Outer Casing (Al-6061)", PaletteBrush(vm.ColorSettings.HousingColor), PaletteBrush(Brushes.LightGray)));
                badges.Add(($"Well Liner ({vm.WellLinerMaterial})", PaletteBrush(Color.Parse("#334155")), PaletteBrush(Brushes.SlateGray)));
                badges.Add(("Well Cavity (Air)", PaletteBrush(Color.Parse("#090D16")), PaletteBrush(Brushes.Cyan)));
                if (vm.IsScintillator)
                {
                    if (vm.OpticalWindowThicknessMm > 0.001)
                        badges.Add(($"Exit Window ({FormatWindowShort(vm.OpticalWindowMaterial)})", PaletteBrush(Color.Parse("#5538BDF8")), PaletteBrush(Brushes.SkyBlue)));
                    if (vm.EnablePmtBackscatter) badges.Add(("PMT Base (Al/Steel Dynode)", PaletteBrush(Color.Parse("#1E293B")), PaletteBrush(Brushes.SlateGray)));
                }
            }
            else
            {
                badges.Add(($"Active Crystal ({vm.DetectorMaterial})", GetCrystalBrush(vm.DetectorMaterial, vm), GetCrystalOutlineBrush(vm.DetectorMaterial, vm)));
                badges.Add(("Reflector (PTFE / MgO)", PaletteBrush(Color.Parse("#E2E8F0")), PaletteBrush(Brushes.White)));
                badges.Add(("Outer Casing (Al-6061)", PaletteBrush(vm.ColorSettings.HousingColor), PaletteBrush(Brushes.LightGray)));
                if (vm.IsScintillator)
                {
                    if (vm.OpticalWindowThicknessMm > 0.001)
                        badges.Add(($"Exit Window ({FormatWindowShort(vm.OpticalWindowMaterial)})", PaletteBrush(Color.Parse("#5538BDF8")), PaletteBrush(Brushes.SkyBlue)));
                    if (vm.EnablePmtBackscatter) badges.Add(("PMT Base (Al/Steel Dynode)", PaletteBrush(Color.Parse("#1E293B")), PaletteBrush(Brushes.SlateGray)));
                }
            }

            // Source & Container badges
            if (vm.SourceGeometry == "cylinder_vial")
            {
                var (wallBrush, wallPen) = GetContainerWallStyling(vm.ContainerWallMaterial);
                string wallName = vm.ContainerWallMaterial.Replace("G4_", "").Replace("_", " ");
                badges.Add(($"Vial Wall ({wallName})", wallBrush, wallPen.Brush ?? PaletteBrush(Brushes.LightSkyBlue)));
                badges.Add(($"Matrix: {vm.MatrixMaterial} ({vm.SampleVolumeMl:F1} mL)", GetMatrixBrush(vm.MatrixMaterial), PaletteBrush(Brushes.White)));
            }
            else if (vm.SourceGeometry == "marinelli")
            {
                var (wallBrush, wallPen) = GetContainerWallStyling(vm.ContainerWallMaterial);
                string wallName = vm.ContainerWallMaterial.Replace("G4_", "").Replace("_", " ");
                badges.Add(($"Marinelli Wall ({wallName})", wallBrush, wallPen.Brush ?? PaletteBrush(Brushes.LightSkyBlue)));
                badges.Add(($"Matrix: {vm.MatrixMaterial} ({vm.SampleVolumeMl:F1} mL)", GetMatrixBrush(vm.MatrixMaterial), PaletteBrush(Brushes.White)));
            }
            else
            {
                if (vm.IsCompositeFoilSource)
                {
                    for (int i = 0; i < TypeMFoilDisk.Layers.Count; i++)
                    {
                        var layer = TypeMFoilDisk.Layers[i];
                        var brush = PaletteBrush(FoilColor(i));
                        badges.Add(($"{layer.Name} ({layer.ThicknessMm * 1000:G4} µm)", brush, brush));
                    }
                    badges.Add(("Planar active deposit (Kapton / Al)", PaletteBrush(vm.ColorSettings.SourceActiveColor), PaletteBrush(Brushes.White)));
                }
                else if (vm.EncapsulationEnabled)
                {
                    var (bodyBrush, bodyPen) = GetEncapsulationMaterialStyling(vm.EncapsulationBodyMaterial);
                    var (plugBrush, plugPen) = GetEncapsulationMaterialStyling(vm.EncapsulationPlugMaterial);
                    var (winBrush, winPen) = GetEncapsulationMaterialStyling(vm.EncapsulationWindowMaterial);
                    string bodyMatName = vm.EncapsulationBodyMaterial.Replace("G4_", "").Replace("_", " ");
                    string plugMatName = vm.EncapsulationPlugMaterial.Replace("G4_", "").Replace("_", " ");
                    string winMatName = vm.EncapsulationWindowMaterial.Replace("G4_", "").Replace("_", " ");

                    badges.Add(($"Check Source Body ({bodyMatName})", bodyBrush, bodyPen.Brush ?? PaletteBrush(Color.Parse("#F59E0B"))));
                    badges.Add(("Active Deposit Core", PaletteBrush(Color.Parse("#EF4444")), PaletteBrush(Brushes.White)));
                    badges.Add(($"Epoxy / Well Plug ({plugMatName})", plugBrush, plugPen.Brush ?? PaletteBrush(Brushes.Orange)));
                    if (vm.EncapsulationWindowThicknessMm > 0)
                    {
                        badges.Add(($"Window / Cover ({winMatName})", winBrush, winPen.Brush ?? PaletteBrush(Brushes.SlateGray)));
                    }
                    if (vm.EncapsulationBackingThicknessMm > 0)
                    {
                        var (backBrush, backPen) = GetEncapsulationMaterialStyling(vm.EncapsulationBackingMaterial);
                        string backMatName = vm.EncapsulationBackingMaterial.Replace("G4_", "").Replace("_", " ");
                        badges.Add(($"Backing ({backMatName})", backBrush, backPen.Brush ?? PaletteBrush(Brushes.SlateGray)));
                    }
                }
                else
                {
                    badges.Add(("Active Source Spot / Disk", PaletteBrush(vm.ColorSettings.SourceActiveColor), PaletteBrush(Brushes.White)));
                }
            }

            if (vm.IsShieldEnclosure)
            {
                badges.Add(("Lead Castle (Virgin Pb)", PaletteBrush(Color.Parse("#334155")), PaletteBrush(Brushes.SlateGray)));
                if (vm.HasLinerLayers)
                {
                    badges.Add(("Graded Liner (Tin / Sn)", PaletteBrush(Color.Parse("#94A3B8")), PaletteBrush(Brushes.White)));
                    badges.Add(("Graded Liner (Copper / Cu)", PaletteBrush(Color.Parse("#B45309")), PaletteBrush(Brushes.Orange)));
                }
            }
            if (vm.IsCountingRoom)
            {
                badges.Add(("Counting Table (Al-6061)", PaletteBrush(Color.Parse("#475569")), PaletteBrush(Brushes.LightGray)));
                badges.Add(("Counting Room (Concrete)", PaletteBrush(Color.Parse("#1E293B")), PaletteBrush(Brushes.SlateGray)));
            }

            badges.Add((vm.IsVacuumAtmosphere ? "Atmosphere (Ideal Vacuum)" : "Atmosphere (Air)",
                       vm.IsVacuumAtmosphere ? PaletteBrush(Color.Parse("#1E293B")) : PaletteBrush(Color.Parse("#0369A1")),
                       PaletteBrush(Brushes.White)));

            return badges;
        }

        private void DrawLegend(DrawingContext context, double x, double h, MainViewModel vm, double viewWidth, bool isLight = false)
        {
            var badges = LegendBadges(vm);
            // Pack badges into wrapped rows safely clear of the bottom-center HUD dock
            const double badgeHorizontalGap = 12.0;
            const double swatchToTextGap = 6.0;
            const double bottomAnchorOffset = 34.0; // Bottom row top = h - 34 (swatch bottom at h - 18)

            double leftZoneMaxW = Math.Max(200.0, ViewportHudDock.GetLeftZoneMaxX(viewWidth, showCameraControls: false) - x);
            var labelBrush = isLight ? PaletteBrush(Color.Parse("#0F172A")) : PaletteBrush(Color.Parse("#E2E8F0"));

            var measuredBadges = new List<(IBrush Fill, IBrush Stroke, FormattedText Formatted, double Width)>(badges.Count);
            foreach (var b in badges)
            {
                var formatted = CreateFormattedText(b.Label, LegendFontSize, labelBrush, FontWeight.SemiBold);
                double maxLabelTextW = Math.Max(80.0, leftZoneMaxW - LegendSwatchSize - swatchToTextGap - 4.0);
                if (formatted.Width > maxLabelTextW)
                    formatted.MaxTextWidth = maxLabelTextW;
                double badgeWidth = LegendSwatchSize + swatchToTextGap + formatted.Width + 2.0;
                measuredBadges.Add((b.Fill, b.Stroke, formatted, badgeWidth));
            }

            List<List<(IBrush Fill, IBrush Stroke, FormattedText Formatted, double Width)>> PackLegendLines(double narrowW, double wideW, int narrowBottomRowCount)
            {
                var packed = new List<List<(IBrush Fill, IBrush Stroke, FormattedText Formatted, double Width)>>();
                // Pack bottom-up so lower rows sharing vertical space with the dock/scale bar respect narrowW
                var current = new List<(IBrush Fill, IBrush Stroke, FormattedText Formatted, double Width)>();
                double curW = 0.0;
                foreach (var item in measuredBadges)
                {
                    double limitW = packed.Count < narrowBottomRowCount ? narrowW : wideW;
                    double nextW = current.Count == 0 ? item.Width : curW + badgeHorizontalGap + item.Width;
                    if (current.Count > 0 && nextW > limitW)
                    {
                        packed.Add(current);
                        current = new List<(IBrush Fill, IBrush Stroke, FormattedText Formatted, double Width)>();
                        curW = 0.0;
                    }
                    current.Add(item);
                    curW = curW == 0.0 ? item.Width : curW + badgeHorizontalGap + item.Width;
                }
                if (current.Count > 0) packed.Add(current);
                // Reverse so index 0 is the top-most legend row and last index sits nearest the bottom
                packed.Reverse();
                return packed;
            }

            // First try clean flush-left column constrained to leftZoneMaxW on every row.
            var lines = PackLegendLines(leftZoneMaxW, leftZoneMaxW, int.MaxValue);
            double infoBottomLimit = LastInfoCardBounds.Height > 0 ? LastInfoCardBounds.Bottom + 12.0 : 12.0;
            double estimatedTopY = h - bottomAnchorOffset - Math.Max(0, lines.Count - 1) * LegendRowStride;
            if (estimatedTopY < infoBottomLimit)
            {
                // Tight viewport height fallback: bottom rows above dock & nav HUD can span full width
                double wideMaxW = Math.Max(leftZoneMaxW, viewWidth - x - 14.0);
                lines = PackLegendLines(leftZoneMaxW, wideMaxW, narrowBottomRowCount: 3);
            }

            var rowBounds = new List<Rect>(lines.Count);
            double minLeft = double.PositiveInfinity, minTop = double.PositiveInfinity;
            double maxRight = double.NegativeInfinity, maxBottom = double.NegativeInfinity;

            for (int i = 0; i < lines.Count; i++)
            {
                double lineY = h - bottomAnchorOffset - (lines.Count - 1 - i) * LegendRowStride;
                double curX = x;
                double rowTop = lineY;
                double rowBottom = lineY + LegendSwatchSize;

                foreach (var item in lines[i])
                {
                    var swatchRect = new Rect(curX, lineY, LegendSwatchSize, LegendSwatchSize);
                    context.FillRectangle(item.Fill, swatchRect, 3.5f);
                    context.DrawRectangle(new Pen(item.Stroke, 1.0), swatchRect, 3.5f);

                    double textY = lineY + (LegendSwatchSize - item.Formatted.Height) * 0.5;
                    context.DrawText(item.Formatted, new Point(curX + LegendSwatchSize + swatchToTextGap, textY));

                    rowTop = Math.Min(rowTop, textY);
                    rowBottom = Math.Max(rowBottom, textY + item.Formatted.Height);
                    curX += item.Width + badgeHorizontalGap;
                }

                double rowRight = Math.Max(x, curX - badgeHorizontalGap);
                var rowRect = new Rect(x, rowTop, Math.Max(0, rowRight - x), Math.Max(LegendSwatchSize, rowBottom - rowTop));
                rowBounds.Add(rowRect);
                minLeft = Math.Min(minLeft, rowRect.Left);
                minTop = Math.Min(minTop, rowRect.Top);
                maxRight = Math.Max(maxRight, rowRect.Right);
                maxBottom = Math.Max(maxBottom, rowRect.Bottom);
            }

            LastLegendRowBounds = rowBounds;
            LastLegendBounds = rowBounds.Count > 0
                ? new Rect(minLeft, minTop, maxRight - minLeft, maxBottom - minTop)
                : default;
        }

        private void DrawLeadShield(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            double rCav,
            double zCavBot,
            double zCavTop,
            double tPb,
            double tSn,
            double tCu,
            GammaSandbox.ViewModels.EnvironmentGeometryBounds envBounds,
            EventDisplayColorSettings colors,
            bool isLight = false)
        {
            // Material extents use the same millimetre scale as the detector.
            double visCu = tCu;
            double visSn = tSn;

            double rCu = rCav + visCu;
            double zCuBot = zCavBot - visCu;
            double zCuTop = zCavTop + visCu;

            double rSn = rCu + visSn;
            double zSnBot = zCuBot - visSn;
            double zSnTop = zCuTop + visSn;

            double rPb = rSn + tPb;
            double zPbBot = zSnBot - tPb;
            double zPbTop = zSnTop + tPb;

            // 1. Outermost Lead Shell (Pb)
            if (tPb > 0.01)
            {
                var pPbTopLeft = toScreen(-rPb, zPbTop);
                var pPbBotRight = toScreen(rPb, zPbBot);
                var pbRect = new Rect(pPbTopLeft, pPbBotRight);

                var pbBrush = PaletteBrush(colors.ShieldLeadColor); // Lead slate
                var pbStroke = new Pen(PaletteBrush(Color.Parse("#475569")), 1.5);
                var pbHatch = new Pen(PaletteBrush(isLight ? Color.Parse("#CBD5E1") : Color.Parse("#334155")), 1.0);

                DrawHatchedRect(context, pbRect, pbBrush, pbStroke, pbHatch, 12.0);

                // Lead Shell Callout
                var pCall = toScreen(rPb, (zPbTop + zCavTop) / 2.0);
                DrawText(context, $"Virgin Lead Castle ({tPb:F0} mm Pb)", new Point(pCall.X + 8, pCall.Y - 7), 10.5,
                    PaletteBrush(isLight ? Color.Parse("#1E293B") : Color.Parse("#94A3B8")));
            }

            // 2. Intermediate Tin Liner (Sn)
            if (tSn > 0.01)
            {
                var pSnTopLeft = toScreen(-rSn, zSnTop);
                var pSnBotRight = toScreen(rSn, zSnBot);
                var snRect = new Rect(pSnTopLeft, pSnBotRight);

                var snBrush = PaletteBrush(colors.ShieldTinColor); // Tin silver
                var snStroke = new Pen(PaletteBrush(Color.Parse("#CBD5E1")), 1.0);
                context.FillRectangle(snBrush, snRect, 1);
                context.DrawRectangle(snStroke, snRect, 1);

                // Sn Callout
                var pCallSn = toScreen(rSn, (zSnTop + zCuTop) / 2.0);
                DrawText(context, $"Sn Liner ({tSn:F1} mm)", new Point(pCallSn.X + 8, pCallSn.Y - 6), 9.5,
                    PaletteBrush(isLight ? Color.Parse("#334155") : Color.Parse("#CBD5E1")));
            }

            // 3. Innermost Copper Liner (Cu)
            if (tCu > 0.01)
            {
                var pCuTopLeft = toScreen(-rCu, zCuTop);
                var pCuBotRight = toScreen(rCu, zCuBot);
                var cuRect = new Rect(pCuTopLeft, pCuBotRight);

                var cuBrush = PaletteBrush(colors.ShieldCopperColor); // Copper bronze
                var cuStroke = new Pen(PaletteBrush(Color.Parse("#D97706")), 1.0);
                context.FillRectangle(cuBrush, cuRect, 1);
                context.DrawRectangle(cuStroke, cuRect, 1);

                // Cu Callout
                var pCallCu = toScreen(rCu, (zCuTop + zCavTop) / 2.0);
                DrawText(context, $"Cu Liner ({tCu:F1} mm)", new Point(pCallCu.X + 8, pCallCu.Y - 6), 9.5,
                    PaletteBrush(isLight ? Color.Parse("#B45309") : Color.Parse("#F59E0B")));
            }

            // 4. Air Cavity interior (cavity where detector sits)
            var pCavTopLeft = toScreen(-rCav, zCavTop);
            var pCavBotRight = toScreen(rCav, zCavBot);
            var cavRect = new Rect(pCavTopLeft, pCavBotRight);
            var cavBg = PaletteBrush(colors.BackgroundColor);
            bool hasOverlap = envBounds.HasShieldOverlap;
            var cavBorder = hasOverlap
                ? new Pen(PaletteBrush(Color.Parse("#EF4444")), 1.6, dashStyle: DashStyle.Dash)
                : new Pen(PaletteBrush(isLight ? Color.Parse("#CBD5E1") : Color.Parse("#1E293B")), 1.0, dashStyle: DashStyle.Dash);
            context.FillRectangle(cavBg, cavRect, 1);
            if (Interactive && Shows(SchematicLayer.Grid))
            {
                using (context.PushClip(cavRect))
                    DrawMetricGrid(context, Bounds.Width, Bounds.Height, _lastCx, _lastCy, _lastScale, colors.GridFloorColor);
            }
            context.DrawRectangle(cavBorder, cavRect, 1);

            // Cavity dimension note (shows exact requested cavity; highlights red if overlapping)
            var pCavCall = toScreen(-rCav, (zCavTop + zCavBot) / 2.0);
            string cavText = hasOverlap
                ? $"OVERLAP Cavity R={rCav:F0} × H={(zCavTop - zCavBot):F0} mm (min R={envBounds.MinCavityRadiusMm:F0}, H={envBounds.MinCavityHeightMm:F0})"
                : $"Cavity R={rCav:F0} × H={(zCavTop - zCavBot):F0} mm";
            var cavTextBrush = hasOverlap
                ? PaletteBrush(isLight ? Color.Parse("#DC2626") : Color.Parse("#F87171"))
                : PaletteBrush(isLight ? Color.Parse("#475569") : Color.Parse("#64748B"));
            DrawText(context, cavText, new Point(pCavCall.X + 6, pCavCall.Y - 6), 9.5, cavTextBrush);
        }

        private void DrawCountingRoomEnvironment(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            GammaSandbox.ViewModels.EnvironmentGeometryBounds envBounds,
            double tableThicknessMm,
            double tableHeightMm,
            bool isLight = false)
        {
            double tTable = Math.Max(1.0, tableThicknessMm);
            double tableHeight = Math.Max(1.0, tableHeightMm);
            double tWall = Math.Max(5.0, envBounds.RoomWallThicknessMm);

            double zTableTop = envBounds.TableZTopMm;
            double xTableMin = envBounds.TableCenterXMm - envBounds.TableLengthXMm / 2.0;
            double xTableMax = envBounds.TableCenterXMm + envBounds.TableLengthXMm / 2.0;
            double zTableBot = envBounds.TableZBotMm;
            double zFloor = envBounds.RoomFloorZMm;
            double zCeiling = envBounds.RoomCeilingZMm;
            double zRoomMid = 0.5 * (zFloor + zCeiling);
            double dRoom = Math.Max(50.0, envBounds.RoomWallDistanceMm);
            bool wallOverlap = envBounds.HasRoomWallOverlap;
            bool ceilingOverlap = envBounds.HasRoomCeilingOverlap;
            bool tableOverlap = envBounds.HasTableHeightOverlap || envBounds.HasTableWidthOverlap;

            // 1. Concrete Room Cavity (Interior air space)
            var roomCavityBrush = PaletteBrush(isLight ? Color.Parse("#F8FAFC") : Color.Parse("#090D16"));
            var roomCavityPen = new Pen(PaletteBrush((wallOverlap || ceilingOverlap)
                ? Color.Parse("#EF4444")
                : (isLight ? Color.Parse("#CBD5E1") : Color.Parse("#1E293B"))), (wallOverlap || ceilingOverlap) ? 1.5 : 1.0, dashStyle: DashStyle.Dash);
            var pCavTL = toScreen(-dRoom, zCeiling);
            var pCavBR = toScreen(dRoom, zFloor);
            var cavRect = new Rect(pCavTL, pCavBR);
            if (!Interactive) context.FillRectangle(roomCavityBrush, cavRect);
            context.DrawRectangle(roomCavityPen, cavRect);

            // 2. Concrete Enclosure (Floor at zFloor, Ceiling at zCeiling, West/East Walls)
            var concreteBrush = PaletteBrush(isLight ? Color.Parse("#E2E8F0") : Color.Parse("#1E293B")); // Stone slate
            var concretePen = new Pen(PaletteBrush(isLight ? Color.Parse("#94A3B8") : Color.Parse("#64748B")), 1.2);
            var overlapWallPen = new Pen(PaletteBrush(Color.Parse("#EF4444")), 1.5);
            var concreteHatch = new Pen(PaletteBrush(isLight ? Color.Parse("#CBD5E1") : Color.Parse("#334155")), 1.0);

            // Floor: Z from zFloor down to zFloor - tWall; X from -dRoom - tWall to +dRoom + tWall
            var pFloorTL = toScreen(-dRoom - tWall, zFloor);
            var pFloorBR = toScreen(dRoom + tWall, zFloor - tWall);
            DrawHatchedRect(context, new Rect(pFloorTL, pFloorBR), concreteBrush, concretePen, concreteHatch, 14.0);

            // Ceiling: Z from zCeiling + tWall down to zCeiling; X from -dRoom - tWall to +dRoom + tWall
            var pCeilTL = toScreen(-dRoom - tWall, zCeiling + tWall);
            var pCeilBR = toScreen(dRoom + tWall, zCeiling);
            DrawHatchedRect(context, new Rect(pCeilTL, pCeilBR), concreteBrush, ceilingOverlap ? overlapWallPen : concretePen, concreteHatch, 14.0);

            // West Wall (-X): X from -dRoom - tWall to -dRoom; Z from zCeiling down to zFloor
            var pWallWTL = toScreen(-dRoom - tWall, zCeiling);
            var pWallWBR = toScreen(-dRoom, zFloor);
            DrawHatchedRect(context, new Rect(pWallWTL, pWallWBR), concreteBrush, wallOverlap ? overlapWallPen : concretePen, concreteHatch, 14.0);

            // East Wall (+X): X from +dRoom to +dRoom + tWall; Z from zCeiling down to zFloor
            var pWallETL = toScreen(dRoom, zCeiling);
            var pWallEBR = toScreen(dRoom + tWall, zFloor);
            DrawHatchedRect(context, new Rect(pWallETL, pWallEBR), concreteBrush, wallOverlap ? overlapWallPen : concretePen, concreteHatch, 14.0);

            // 3. Table Support Legs (from table underside down to concrete floor at zFloor)
            if (zTableBot > zFloor + 1.0)
            {
                double legWidth = 35.0;
                var legBrush = PaletteBrush(isLight ? Color.Parse("#94A3B8") : Color.Parse("#1E293B"));
                var legPen = new Pen(PaletteBrush(isLight ? Color.Parse("#64748B") : Color.Parse("#475569")), 1.2);

                var pLeg1TL = toScreen(xTableMin + 25.0, zTableBot);
                var pLeg1BR = toScreen(xTableMin + 25.0 + legWidth, zFloor);
                context.FillRectangle(legBrush, new Rect(pLeg1TL, pLeg1BR));
                context.DrawRectangle(legPen, new Rect(pLeg1TL, pLeg1BR));

                var pLeg2TL = toScreen(xTableMax - 25.0 - legWidth, zTableBot);
                var pLeg2BR = toScreen(xTableMax - 25.0, zFloor);
                context.FillRectangle(legBrush, new Rect(pLeg2TL, pLeg2BR));
                context.DrawRectangle(legPen, new Rect(pLeg2TL, pLeg2BR));
            }

            // 4. Aluminum Tabletop
            var tableBrush = PaletteBrush(isLight ? Color.Parse("#CBD5E1") : Color.Parse("#334155"));
            var tablePen = new Pen(PaletteBrush(tableOverlap ? Color.Parse("#EF4444") : (isLight ? Color.Parse("#475569") : Color.Parse("#94A3B8"))), tableOverlap ? 1.5 : 1.2);
            var tableHatch = new Pen(PaletteBrush(isLight ? Color.Parse("#94A3B8") : Color.Parse("#475569")), 1.0);
            var pTableTL = toScreen(xTableMin, zTableTop);
            var pTableBR = toScreen(xTableMax, zTableBot);
            var tableRect = new Rect(pTableTL, pTableBR);
            DrawHatchedRect(context, tableRect, tableBrush, tablePen, tableHatch, 8.0);

            // 5. Annotations and Labels
            var alertBrush = PaletteBrush(isLight ? Color.Parse("#DC2626") : Color.Parse("#F87171"));
            DrawText(context, $"Al Counting Bench ({tTable:F0} mm, H={tableHeight:F0} mm)" + (tableOverlap ? " — OVERLAP" : ""),
                new Point(tableRect.X + 8, tableRect.Y + 4), 10.0,
                tableOverlap ? alertBrush : PaletteBrush(isLight ? Color.Parse("#1E293B") : Color.Parse("#94A3B8")));

            var dimTextBrush = PaletteBrush(isLight ? Color.Parse("#334155") : Color.Parse("#64748B"));
            Point pFloorLabel = toScreen(0, zFloor - tWall / 2.0);
            DrawTextCentered(context, $"Concrete Floor ({tWall:F0} mm, bench H={tableHeight:F0} mm)", pFloorLabel.X, pFloorLabel.Y - 6, 10.0, dimTextBrush);

            Point pCeilLabel = toScreen(0, zCeiling + tWall / 2.0);
            DrawTextCentered(context, $"Concrete Ceiling ({tWall:F0} mm, H={(zCeiling - zFloor) / 1000.0:F2} m)" + (ceilingOverlap ? " — OVERLAP" : ""),
                pCeilLabel.X, pCeilLabel.Y - 6, 10.0, ceilingOverlap ? alertBrush : dimTextBrush);

            Point pWallELabel = toScreen(dRoom + tWall / 2.0, zRoomMid);
            DrawText(context, $"Concrete Wall ({tWall:F0} mm, +{dRoom / 1000.0:F2} m)" + (wallOverlap ? " — OVERLAP" : ""),
                new Point(pWallELabel.X + 8, pWallELabel.Y - 6), 10.0, wallOverlap ? alertBrush : dimTextBrush);

            Point pWallWLabel = toScreen(-dRoom - tWall / 2.0, zRoomMid);
            DrawText(context, $"Concrete Wall ({tWall:F0} mm, -{dRoom / 1000.0:F2} m)" + (wallOverlap ? " — OVERLAP" : ""),
                new Point(pWallWLabel.X - 185, pWallWLabel.Y - 6), 10.0, wallOverlap ? alertBrush : dimTextBrush);
        }

        private static bool TryGetCustomObjectsXZBounds(
            MainViewModel? vm,
            out double minX, out double maxX,
            out double minZ, out double maxZ)
        {
            minX = double.PositiveInfinity;
            maxX = double.NegativeInfinity;
            minZ = double.PositiveInfinity;
            maxZ = double.NegativeInfinity;
            bool any = false;

            if (vm?.EnvironmentCustomObjects == null) return false;
            foreach (var obj in vm.EnvironmentCustomObjects)
            {
                if (obj == null || !obj.IsEnabled) continue;
                if (!Scene.CustomObjectGeometry.TryComputeWorldAabb(obj, out var bMin, out var bMax)) continue;
                minX = Math.Min(minX, bMin.X);
                maxX = Math.Max(maxX, bMax.X);
                minZ = Math.Min(minZ, bMin.Z);
                maxZ = Math.Max(maxZ, bMax.Z);
                any = true;
            }
            return any;
        }

        private static bool IsAngleInSectorDeg(double angleDeg, double startPhiDeg, double deltaPhiDeg)
        {
            if (deltaPhiDeg >= 360.0 - 1e-4) return true;
            double diff = ((angleDeg - startPhiDeg) % 360.0 + 360.0) % 360.0;
            return diff <= deltaPhiDeg + 1e-4 || Math.Abs(diff - 360.0) <= 1e-4;
        }

        internal static bool IsAlignedInXZPlane(
            EnvironmentCustomObject obj,
            string shape,
            out bool coverRightHalf,
            out bool coverLeftHalf)
        {
            coverRightHalf = true;
            coverLeftHalf = true;
            if (Math.Abs(obj.YMm) > 1e-4 || Math.Abs(obj.RotXDeg) > 1e-4) return false;

            bool isBoxType = shape is EnvironmentObjectShapes.Box or EnvironmentObjectShapes.HollowBox;
            bool isPartialPhi = obj.DeltaPhiDeg < 360.0 - 1e-4;
            if ((isBoxType || isPartialPhi) && Math.Abs(obj.RotZDeg) > 1e-4) return false;

            if (isPartialPhi)
            {
                coverRightHalf = IsAngleInSectorDeg(0.0, obj.StartPhiDeg, obj.DeltaPhiDeg);
                coverLeftHalf = IsAngleInSectorDeg(180.0, obj.StartPhiDeg, obj.DeltaPhiDeg);
                if (!coverRightHalf && !coverLeftHalf) return false;
            }
            return true;
        }

        private void DrawWallPolygon(
            DrawingContext context,
            Point[] screenPts,
            IBrush? fillBrush,
            IPen? strokePen,
            IPen? hatchPen,
            double hatchSpacing = 11.0)
        {
            if (screenPts.Length < 3) return;
            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(screenPts[0], isFilled: true);
                for (int i = 1; i < screenPts.Length; i++) ctx.LineTo(screenPts[i]);
                ctx.EndFigure(isClosed: true);
            }
            context.DrawGeometry(fillBrush, strokePen, geom);

            if (hatchPen != null)
            {
                double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
                double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
                foreach (var p in screenPts)
                {
                    if (p.X < minX) minX = p.X;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.Y > maxY) maxY = p.Y;
                }
                var boundsRect = new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
                var visible = boundsRect.Intersect(new Rect(Bounds.Size));
                if (visible.Width > 0 && visible.Height > 0)
                {
                    using (context.PushGeometryClip(geom))
                    {
                        double phase = (boundsRect.X - boundsRect.Y) % hatchSpacing;
                        double start = Math.Floor((visible.Left - visible.Bottom - phase) / hatchSpacing) * hatchSpacing + phase;
                        for (double diagonal = start; diagonal <= visible.Right - visible.Top; diagonal += hatchSpacing)
                        {
                            context.DrawLine(hatchPen,
                                new Point(diagonal + visible.Top, visible.Top),
                                new Point(diagonal + visible.Bottom, visible.Bottom));
                        }
                    }
                }
            }
        }

        private static Point[] ComputeConvexHull2D(IReadOnlyList<Point> points)
        {
            var sorted = new List<Point>(points.Count);
            for (int i = 0; i < points.Count; i++)
                sorted.Add(points[i]);
            sorted.Sort(static (a, b) =>
            {
                int cmp = a.X.CompareTo(b.X);
                return cmp != 0 ? cmp : a.Y.CompareTo(b.Y);
            });
            // Deduplicate coincident points so degenerate hulls don't collapse below 1 vertex
            var unique = new List<Point>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                if (unique.Count == 0 ||
                    Math.Abs(unique[^1].X - sorted[i].X) > 1e-6 ||
                    Math.Abs(unique[^1].Y - sorted[i].Y) > 1e-6)
                {
                    unique.Add(sorted[i]);
                }
            }
            if (unique.Count <= 2) return unique.ToArray();

            static double Cross(Point o, Point a, Point b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

            var lower = new List<Point>(unique.Count);
            foreach (var p in unique)
            {
                while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0)
                    lower.RemoveAt(lower.Count - 1);
                lower.Add(p);
            }
            var upper = new List<Point>(unique.Count);
            for (int i = unique.Count - 1; i >= 0; i--)
            {
                var p = unique[i];
                while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0)
                    upper.RemoveAt(upper.Count - 1);
                upper.Add(p);
            }
            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower.ToArray();
        }

        private void DrawCustomEnvironmentObjects(
            DrawingContext context,
            Func<double, double, Point> toScreen,
            MainViewModel vm,
            bool isLight,
            bool projectedPass)
        {
            var labelBounds = !Interactive && ShowOverlays && _zoomFactor <= 10.0 ? new List<Rect>() : null;
            var overlappingObjects = vm.GetGeometryWarningSummary().OverlappingCustomObjects;
            string? selectedId = Interactive ? SelectedPart?.ObjectId : ObjectFilter.SelectedId;
            foreach (var obj in vm.EnvironmentCustomObjects)
            {
                if (obj == null || !ObjectFilter.Shows(obj) || !Scene.CustomObjectGeometry.HasRenderableShape(obj, out string shape))
                    continue;

                bool isInPlane = IsAlignedInXZPlane(obj, shape, out bool coverRight, out bool coverLeft);
                bool selected = string.Equals(selectedId, obj.Id, StringComparison.OrdinalIgnoreCase);
                // Draw the selected section in front even if the clash puts
                // its whole outline behind the detector.
                if (projectedPass != (!isInPlane || selected)) continue;

                bool isOverlap = overlappingObjects.Contains(obj);
                System.Numerics.Matrix4x4 worldMtx = Scene.CustomObjectGeometry.BuildTransformMatrix(obj);
                Point ToWorldScreen(double lx, double ly, double lz)
                {
                    var wp = System.Numerics.Vector3.Transform(
                        new System.Numerics.Vector3((float)lx, (float)ly, (float)lz), worldMtx);
                    return toScreen(wp.X, wp.Z);
                }

                Color raw = selected && !isOverlap ? (isLight ? Colors.DarkCyan : Colors.Cyan) : NativeGeometryAppearance.ResolveCustomObjectColor(obj);
                if (isInPlane)
                {
                    Color strokeRgb = isOverlap
                        ? (isLight ? ViewportWarningOverlay.AlertRedLight : ViewportWarningOverlay.AlertRed)
                        : raw;
                    var wallFill = isOverlap
                        ? PaletteBrush(Color.FromArgb(68, 239, 68, 68))
                        : PaletteBrush(Color.FromArgb(48, raw.R, raw.G, raw.B));
                    var wallStroke = new Pen(PaletteBrush(Color.FromArgb(isOverlap ? (byte)235 : (byte)215, strokeRgb.R, strokeRgb.G, strokeRgb.B)), selected ? 3.6 : isOverlap ? 1.8 : 1.4);
                    var wallHatch = isOverlap
                        ? new Pen(PaletteBrush(Color.FromArgb(120, 239, 68, 68)), 1.0)
                        : new Pen(PaletteBrush(Color.FromArgb(95, raw.R, raw.G, raw.B)), 0.9);
                    var boreGuide = new Pen(PaletteBrush(Color.FromArgb(120, strokeRgb.R, strokeRgb.G, strokeRgb.B)), 1.0,
                        new DashStyle(new double[] { 4, 3 }, 0));

                    void DrawXZQuad(double x0, double z0, double x1, double z1, double x2, double z2, double x3, double z3)
                        => DrawWallPolygon(context, new[]
                        {
                            ToWorldScreen(x0, 0, z0), ToWorldScreen(x1, 0, z1),
                            ToWorldScreen(x2, 0, z2), ToWorldScreen(x3, 0, z3)
                        }, wallFill, wallStroke, wallHatch);

                    switch (shape)
                    {
                        case EnvironmentObjectShapes.Cylinder:
                        {
                            double hh = 0.5 * obj.HeightMm;
                            if (coverLeft && coverRight)
                            {
                                DrawXZQuad(-obj.RadiusMm, -hh, obj.RadiusMm, -hh, obj.RadiusMm, hh, -obj.RadiusMm, hh);
                            }
                            else if (coverRight)
                            {
                                DrawXZQuad(0, -hh, obj.RadiusMm, -hh, obj.RadiusMm, hh, 0, hh);
                            }
                            else if (coverLeft)
                            {
                                DrawXZQuad(-obj.RadiusMm, -hh, 0, -hh, 0, hh, -obj.RadiusMm, hh);
                            }
                            break;
                        }

                        case EnvironmentObjectShapes.Tube:
                        {
                            double hh = 0.5 * obj.HeightMm;
                            double rIn = obj.InnerRadiusMm;
                            double rOut = obj.OuterRadiusMm;
                            if (coverLeft)
                                DrawXZQuad(-rOut, -hh, -rIn, -hh, -rIn, hh, -rOut, hh);
                            if (coverRight)
                                DrawXZQuad(rIn, -hh, rOut, -hh, rOut, hh, rIn, hh);
                            if (coverLeft && coverRight && rIn > 0.05)
                            {
                                context.DrawLine(boreGuide, ToWorldScreen(-rIn, 0, hh), ToWorldScreen(rIn, 0, hh));
                                context.DrawLine(boreGuide, ToWorldScreen(-rIn, 0, -hh), ToWorldScreen(rIn, 0, -hh));
                            }
                            break;
                        }

                        case EnvironmentObjectShapes.Cone:
                        {
                            double hh = 0.5 * obj.HeightMm;
                            double rInB = obj.InnerRadiusBottomMm, rOutB = obj.OuterRadiusBottomMm;
                            double rInT = obj.InnerRadiusTopMm, rOutT = obj.OuterRadiusTopMm;
                            bool hasHollow = rInB > 1e-4 || rInT > 1e-4;
                            if (!hasHollow && coverLeft && coverRight)
                            {
                                DrawXZQuad(-rOutB, -hh, rOutB, -hh, rOutT, hh, -rOutT, hh);
                            }
                            else
                            {
                                if (coverLeft)
                                    DrawXZQuad(-rOutB, -hh, -rInB, -hh, -rInT, hh, -rOutT, hh);
                                if (coverRight)
                                    DrawXZQuad(rInB, -hh, rOutB, -hh, rOutT, hh, rInT, hh);
                                if (coverLeft && coverRight)
                                {
                                    if (rInT > 0.05)
                                        context.DrawLine(boreGuide, ToWorldScreen(-rInT, 0, hh), ToWorldScreen(rInT, 0, hh));
                                    if (rInB > 0.05)
                                        context.DrawLine(boreGuide, ToWorldScreen(-rInB, 0, -hh), ToWorldScreen(rInB, 0, -hh));
                                }
                            }
                            break;
                        }

                        case EnvironmentObjectShapes.Box:
                        {
                            double hx = 0.5 * obj.SizeXMm;
                            double hz = 0.5 * obj.SizeZMm;
                            DrawXZQuad(-hx, -hz, hx, -hz, hx, hz, -hx, hz);
                            break;
                        }

                        case EnvironmentObjectShapes.HollowBox:
                        {
                            double hx = 0.5 * obj.OuterSizeXMm;
                            double hz = 0.5 * obj.OuterSizeZMm;
                            double t = obj.WallThicknessMm;
                            double ihx = hx - t;
                            double ihz = hz - t;
                            DrawXZQuad(-hx, -hz, -ihx, -hz, -ihx, hz, -hx, hz);
                            DrawXZQuad(ihx, -hz, hx, -hz, hx, hz, ihx, hz);
                            if (EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.None)
                            {
                                DrawXZQuad(-ihx, hz - t, ihx, hz - t, ihx, hz, -ihx, hz);
                                DrawXZQuad(-ihx, -hz, ihx, -hz, ihx, -hz + t, -ihx, -hz + t);
                            }
                            else
                            {
                                context.DrawLine(boreGuide, ToWorldScreen(-ihx, 0, hz), ToWorldScreen(ihx, 0, hz));
                                context.DrawLine(boreGuide, ToWorldScreen(-ihx, 0, -hz), ToWorldScreen(ihx, 0, -hz));
                            }
                            break;
                        }

                        case EnvironmentObjectShapes.Sphere:
                        {
                            var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                            const int arcSegs = 24;
                            void DrawSemiAnnulus(double signX)
                            {
                                var pts = new List<Point>(arcSegs * 2 + 2);
                                for (int i = 0; i <= arcSegs; i++)
                                {
                                    double t = (Math.PI * i) / arcSegs;
                                    pts.Add(ToWorldScreen(signX * sOut * Math.Sin(t), 0, sOut * Math.Cos(t)));
                                }
                                if (sIn > 1e-4)
                                {
                                    for (int i = arcSegs; i >= 0; i--)
                                    {
                                        double t = (Math.PI * i) / arcSegs;
                                        pts.Add(ToWorldScreen(signX * sIn * Math.Sin(t), 0, sIn * Math.Cos(t)));
                                    }
                                }
                                DrawWallPolygon(context, pts.ToArray(), wallFill, sIn > 1e-4 ? null : wallStroke, wallHatch);
                            }

                            if (sIn <= 1e-4 && coverLeft && coverRight)
                            {
                                var circlePts = new Point[48];
                                for (int i = 0; i < 48; i++)
                                {
                                    double a = (2.0 * Math.PI * i) / 48;
                                    circlePts[i] = ToWorldScreen(sOut * Math.Cos(a), 0, sOut * Math.Sin(a));
                                }
                                DrawWallPolygon(context, circlePts, wallFill, wallStroke, wallHatch);
                            }
                            else
                            {
                                if (coverRight) DrawSemiAnnulus(+1.0);
                                if (coverLeft) DrawSemiAnnulus(-1.0);
                                if (sIn > 1e-4 && (coverLeft || coverRight))
                                {
                                    void StrokeCircle(double radius)
                                    {
                                        int steps = (coverLeft && coverRight) ? 48 : arcSegs;
                                        double startT = 0.0;
                                        double endT = (coverLeft && coverRight) ? 2.0 * Math.PI : Math.PI;
                                        double sx = coverRight ? 1.0 : -1.0;
                                        var g = new StreamGeometry();
                                        using (var ctx = g.Open())
                                        {
                                            Point p0 = (coverLeft && coverRight)
                                                ? ToWorldScreen(radius, 0, 0)
                                                : ToWorldScreen(0, 0, radius);
                                            ctx.BeginFigure(p0, isFilled: false);
                                            for (int i = 1; i <= steps; i++)
                                            {
                                                double t = startT + (endT * i) / steps;
                                                Point pt = (coverLeft && coverRight)
                                                    ? ToWorldScreen(radius * Math.Cos(t), 0, radius * Math.Sin(t))
                                                    : ToWorldScreen(sx * radius * Math.Sin(t), 0, radius * Math.Cos(t));
                                                ctx.LineTo(pt);
                                            }
                                            ctx.EndFigure(isClosed: coverLeft && coverRight);
                                        }
                                        context.DrawGeometry(null, wallStroke, g);
                                    }
                                    StrokeCircle(sOut);
                                    StrokeCircle(sIn);
                                }
                            }
                            break;
                        }
                    }

                    if (isOverlap && labelBounds != null &&
                        Scene.CustomObjectGeometry.TryComputeWorldAabb(obj, out var bMin, out var bMax))
                    {
                        var pTopLeft = toScreen(bMin.X, bMax.Z);
                        var pBotRight = toScreen(bMax.X, bMin.Z);
                        double minX = Math.Min(pTopLeft.X, pBotRight.X);
                        double maxX = Math.Max(pTopLeft.X, pBotRight.X);
                        double minY = Math.Min(pTopLeft.Y, pBotRight.Y);
                        if (maxX - minX >= 10.0 && minY > 22.0 && minY < Bounds.Height - 40.0)
                        {
                            var alertText = CreateFormattedText("OVERLAP", 9.5,
                                PaletteBrush(isLight ? ViewportWarningOverlay.AlertRedLight : ViewportWarningOverlay.AlertRed), FontWeight.Bold);
                            var origin = new Point(0.5 * (minX + maxX - alertText.Width), minY - 15.0);
                            var rect = new Rect(origin, new Size(alertText.Width, alertText.Height)).Inflate(2.0);
                            if (new Rect(Bounds.Size).Contains(rect) && !labelBounds.Exists(occupied => occupied.Intersects(rect)))
                            {
                                context.DrawText(alertText, origin);
                                labelBounds.Add(rect);
                            }
                        }
                    }
                }
                else
                {
                    // Off-axis (|Y| > 0) or out-of-plane 3D-rotated projected silhouette
                    var outerSamples = new List<Point>(72);
                    var innerSamples = new List<Point>(48);

                    void AddRingSamples(List<Point> dst, double r, double zLocal, double sPhiDeg, double dPhiDeg, int steps = 32)
                    {
                        bool full = dPhiDeg >= 360.0 - 1e-4;
                        double sPhi = (full ? 0.0 : sPhiDeg) * Math.PI / 180.0;
                        double dPhi = (full ? 360.0 : dPhiDeg) * Math.PI / 180.0;
                        for (int i = 0; i <= steps; i++)
                        {
                            double p = sPhi + (dPhi * i) / steps;
                            dst.Add(ToWorldScreen(r * Math.Cos(p), r * Math.Sin(p), zLocal));
                        }
                        if (!full) dst.Add(ToWorldScreen(0, 0, zLocal));
                    }

                    switch (shape)
                    {
                        case EnvironmentObjectShapes.Cylinder:
                            AddRingSamples(outerSamples, obj.RadiusMm, -0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                            AddRingSamples(outerSamples, obj.RadiusMm, +0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                            break;

                        case EnvironmentObjectShapes.Tube:
                            AddRingSamples(outerSamples, obj.OuterRadiusMm, -0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                            AddRingSamples(outerSamples, obj.OuterRadiusMm, +0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                            if (obj.InnerRadiusMm > 1e-4)
                            {
                                AddRingSamples(innerSamples, obj.InnerRadiusMm, -0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg, 24);
                                AddRingSamples(innerSamples, obj.InnerRadiusMm, +0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg, 24);
                            }
                            break;

                        case EnvironmentObjectShapes.Cone:
                            AddRingSamples(outerSamples, obj.OuterRadiusBottomMm, -0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                            AddRingSamples(outerSamples, obj.OuterRadiusTopMm, +0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                            if (obj.InnerRadiusBottomMm > 1e-4 || obj.InnerRadiusTopMm > 1e-4)
                            {
                                AddRingSamples(innerSamples, obj.InnerRadiusBottomMm, -0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg, 24);
                                AddRingSamples(innerSamples, obj.InnerRadiusTopMm, +0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg, 24);
                            }
                            break;

                        case EnvironmentObjectShapes.Sphere:
                        {
                            var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                            bool full = obj.DeltaPhiDeg >= 360.0 - 1e-4;
                            double sPhi = (full ? 0.0 : obj.StartPhiDeg) * Math.PI / 180.0;
                            double dPhi = (full ? 360.0 : obj.DeltaPhiDeg) * Math.PI / 180.0;
                            for (int it = 0; it <= 12; it++)
                            {
                                double th = (Math.PI * it) / 12;
                                double sinT = Math.Sin(th), cosT = Math.Cos(th);
                                for (int ip = 0; ip <= 18; ip++)
                                {
                                    double ph = sPhi + (dPhi * ip) / 18;
                                    outerSamples.Add(ToWorldScreen(sOut * sinT * Math.Cos(ph), sOut * sinT * Math.Sin(ph), sOut * cosT));
                                    if (sIn > 1e-4)
                                        innerSamples.Add(ToWorldScreen(sIn * sinT * Math.Cos(ph), sIn * sinT * Math.Sin(ph), sIn * cosT));
                                }
                            }
                            if (!full)
                            {
                                outerSamples.Add(ToWorldScreen(0, 0, -sOut));
                                outerSamples.Add(ToWorldScreen(0, 0, +sOut));
                            }
                            break;
                        }

                        case EnvironmentObjectShapes.Box:
                        case EnvironmentObjectShapes.HollowBox:
                        {
                            bool isHollow = shape == EnvironmentObjectShapes.HollowBox;
                            double hx = 0.5 * (isHollow ? obj.OuterSizeXMm : obj.SizeXMm);
                            double hy = 0.5 * (isHollow ? obj.OuterSizeYMm : obj.SizeYMm);
                            double hz = 0.5 * (isHollow ? obj.OuterSizeZMm : obj.SizeZMm);
                            foreach (double sx in new[] { -hx, hx })
                            foreach (double sy in new[] { -hy, hy })
                            foreach (double sz in new[] { -hz, hz })
                                outerSamples.Add(ToWorldScreen(sx, sy, sz));

                            if (isHollow)
                            {
                                double t = obj.WallThicknessMm;
                                double ihx = hx - t;
                                double ihy = hy - t;
                                double ihz = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.ZEnds ? hz : hz - t;
                                foreach (double sx in new[] { -ihx, ihx })
                                foreach (double sy in new[] { -ihy, ihy })
                                foreach (double sz in new[] { -ihz, ihz })
                                    innerSamples.Add(ToWorldScreen(sx, sy, sz));
                            }
                            break;
                        }
                    }

                    var outerHull = ComputeConvexHull2D(outerSamples);
                    var projFill = isOverlap
                        ? PaletteBrush(Color.FromArgb(42, 239, 68, 68))
                        : PaletteBrush(Color.FromArgb(26, raw.R, raw.G, raw.B));
                    var projPen = isOverlap
                        ? new Pen(PaletteBrush(Color.FromArgb(230, 239, 68, 68)), selected ? 3.6 : 1.8, new DashStyle(new double[] { 5, 4 }, 0))
                        : new Pen(PaletteBrush(Color.FromArgb(205, raw.R, raw.G, raw.B)), selected ? 3.6 : 1.4,
                            new DashStyle(new double[] { 5, 4 }, 0));
                    DrawWallPolygon(context, outerHull, projFill, projPen, null);

                    if (innerSamples.Count >= 3)
                    {
                        var innerHull = ComputeConvexHull2D(innerSamples);
                        var innerPen = isOverlap
                            ? new Pen(PaletteBrush(Color.FromArgb(180, 239, 68, 68)), 1.1, new DashStyle(new double[] { 2, 3 }, 0))
                            : new Pen(PaletteBrush(Color.FromArgb(135, raw.R, raw.G, raw.B)), 1.0,
                                new DashStyle(new double[] { 2, 3 }, 0));
                        DrawWallPolygon(context, innerHull, null, innerPen, null);
                    }

                    if (labelBounds != null && outerHull.Length >= 3)
                    {
                        double minY = outerHull[0].Y;
                        double minX = outerHull[0].X;
                        double maxX = outerHull[0].X;
                        for (int i = 1; i < outerHull.Length; i++)
                        {
                            if (outerHull[i].Y < minY) minY = outerHull[i].Y;
                            if (outerHull[i].X < minX) minX = outerHull[i].X;
                            if (outerHull[i].X > maxX) maxX = outerHull[i].X;
                        }
                        if (maxX - minX >= 14.0 && minY > 22.0 && minY < Bounds.Height - 40.0)
                        {
                            string tag = BuildCustomObject2DProjectionTag(obj);
                            if (isOverlap) tag = string.IsNullOrEmpty(tag) ? "OVERLAP" : $"{tag} — OVERLAP";
                            var badgeColor = isOverlap
                                ? (isLight ? ViewportWarningOverlay.AlertRedLight : ViewportWarningOverlay.AlertRed)
                                : Color.FromArgb(215, raw.R, raw.G, raw.B);
                            var badgeBrush = PaletteBrush(badgeColor);
                            var label = CreateFormattedText(tag, 9.5, badgeBrush);
                            var origin = new Point(0.5 * (minX + maxX - label.Width), minY - 15.0);
                            var rect = new Rect(origin, new Size(label.Width, label.Height)).Inflate(2.0);
                            if (new Rect(Bounds.Size).Contains(rect) && !labelBounds.Exists(occupied => occupied.Intersects(rect)))
                            {
                                context.DrawText(label, origin);
                                labelBounds.Add(rect);
                            }
                        }
                    }
                }
            }
        }

        internal static string BuildCustomObject2DProjectionTag(EnvironmentCustomObject obj)
        {
            string title = string.IsNullOrWhiteSpace(obj.Name) ? string.Empty : obj.Name.Trim() + " ";
            if (Math.Abs(obj.YMm) > 1e-4)
                return $"{title}[proj · Y={obj.YMm.ToString("G3", CultureInfo.InvariantCulture)} mm]";
            return $"{title}[3D proj]";
        }

        private void DrawHatchedRect(
            DrawingContext context,
            Rect rect,
            IBrush bgBrush,
            IPen strokePen,
            IPen hatchPen,
            double hatchSpacing = 10.0)
        {
            context.FillRectangle(bgBrush, rect, 2);
            context.DrawRectangle(strokePen, rect, 2);

            var visible = rect.Intersect(new Rect(Bounds.Size));
            if (visible.Width <= 0 || visible.Height <= 0) return;
            using (context.PushClip(visible))
            {
                // Bound hatch work by viewport size, not by a room magnified 5000x.
                double phase = (rect.X - rect.Y) % hatchSpacing;
                double start = Math.Floor((visible.Left - visible.Bottom - phase) / hatchSpacing) * hatchSpacing + phase;
                for (double diagonal = start; diagonal <= visible.Right - visible.Top; diagonal += hatchSpacing)
                    context.DrawLine(hatchPen, new Point(diagonal + visible.Top, visible.Top),
                        new Point(diagonal + visible.Bottom, visible.Bottom));
            }
        }

        private IBrush GetCrystalBrush(string material, MainViewModel? vm = null)
        {
            if (vm?.ColorSettings != null)
            {
                return PaletteBrush(vm.ColorSettings.CrystalColor);
            }
            return PaletteBrush(Color.Parse(GammaSandbox.Models.DetectorLibrary.TryGetMaterial(material, out var info) ? info.Fill : "#64748B"));
        }

        private IBrush GetCrystalOutlineBrush(string material, MainViewModel? vm = null)
        {
            if (vm?.ColorSettings != null)
            {
                return PaletteBrush(vm.ColorSettings.CrystalOutlineColor);
            }
            return PaletteBrush(Color.Parse(GammaSandbox.Models.DetectorLibrary.TryGetMaterial(material, out var info) ? info.Outline : "#94A3B8"));
        }

        private IBrush GetMatrixBrush(string material)
        {
            if (material.Contains("SILICON") || material.Contains("soil") || material.Contains("Soil") || material.Contains("sand"))
                return PaletteBrush(Color.Parse("#8092400E")); // Amber 800 translucent
            if (material.Contains("AIR") || material.Contains("air"))
                return PaletteBrush(Color.Parse("#2594A3B8")); // Translucent air
            return PaletteBrush(Color.Parse("#600284C7"));     // Cyan 600 translucent (Water)
        }

        private IBrush GetMatrixOutlineBrush(string material)
        {
            if (material.Contains("SILICON") || material.Contains("soil") || material.Contains("Soil") || material.Contains("sand"))
                return PaletteBrush(Color.Parse("#F59E0B")); // Amber 500
            if (material.Contains("AIR") || material.Contains("air"))
                return PaletteBrush(Color.Parse("#CBD5E1")); // Slate 300
            return PaletteBrush(Color.Parse("#38BDF8"));     // Sky 400
        }

        private FormattedText CreateFormattedText(
            string text,
            double fontSize,
            IBrush brush,
            FontWeight weight = FontWeight.SemiBold)
        {
            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, weight),
                fontSize,
                PaletteTextBrush(brush));
        }

        private void DrawText(DrawingContext context, string text, Point origin, double fontSize, IBrush brush)
        {
            if (Interactive) return; // The inspector places level callouts after all geometry transforms.
            var formatted = CreateFormattedText(text, fontSize, brush);
            context.DrawText(formatted, origin);
        }

        private void DrawTextCentered(DrawingContext context, string text, double centerX, double topY, double fontSize, IBrush brush)
        {
            if (Interactive) return;
            var formatted = CreateFormattedText(text, fontSize, brush);
            context.DrawText(formatted, new Point(centerX - formatted.Width / 2.0, topY));
        }
    }
}
