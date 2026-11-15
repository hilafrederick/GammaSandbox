using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views
{
    public partial class EventDisplay3DControl : Control
    {
        private MainViewModel? _viewModel;

        // Camera Spherical Coordinates
        private float _pitch = (float)(28.0 * Math.PI / 180.0);  // Elevation above XY plane
        private float _yaw = (float)(45.0 * Math.PI / 180.0);    // Azimuth
        private string _framedPresetId = string.Empty;
        private float _cameraDistance = 320.0f;                  // Camera orbit distance (mm)
        private Vector3 _panOffset = Vector3.Zero;               // World pan offset (mm)

        // Mouse Drag Tracking
        private Point _lastPointerPos;
        private bool _isOrbiting;
        private bool _isPanning;

        // Display Options
        public bool ShowCrystal { get; set; } = true;
        public bool ShowHousing { get; set; } = true;
        public bool ShowSource { get; set; } = true;
        public bool ShowGridFloor { get; set; } = true;
        public bool ShowShieldEnclosure { get; set; } = true;
        public bool ShowCustomEnvironmentObjects { get; set; } = true;
        public bool ShowGammas { get; set; } = true;
        public bool ShowElectrons { get; set; } = true;
        public bool ShowPositrons { get; set; } = true;
        public bool ShowAlphas { get; set; } = true;
        public bool ShowHits { get; set; } = true;
        public bool ShowSourcePoints { get; set; } = true;
        public bool IsPureGeometryPreview { get; set; } = false;

        private SolidColorBrush PaletteBrush(Color color) => new SolidColorBrush(
            (_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderGeometryColor(color) ?? color);

        private SolidColorBrush ParticleBrush(Color color) => new SolidColorBrush(
            (_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderColor(color) ?? color);

        private IBrush PaletteBrush(IBrush brush) => brush is ISolidColorBrush solid ? PaletteBrush(solid.Color) : brush;
        private IBrush PaletteTextBrush(IBrush brush) => brush is ISolidColorBrush solid
            ? new SolidColorBrush((_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderTextColor(solid.Color) ?? solid.Color)
            : brush;


        static EventDisplay3DControl()
        {
            AffectsRender<EventDisplay3DControl>(BoundsProperty);
        }

        public EventDisplay3DControl()
        {
            ClipToBounds = true;
            // Grayscale antialiasing stays clean on every canvas and in print exports.
            RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _viewModel = DataContext as MainViewModel;
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnViewModelChanged;
                _viewModel.TrajectoriesChanged -= OnViewModelChanged;
                _viewModel.GeometryChanged += OnViewModelChanged;
                _viewModel.TrajectoriesChanged += OnViewModelChanged;
            }
            InvalidateVisual();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnViewModelChanged;
                _viewModel.TrajectoriesChanged -= OnViewModelChanged;
            }
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnViewModelChanged;
                _viewModel.TrajectoriesChanged -= OnViewModelChanged;
            }

            _viewModel = DataContext as MainViewModel;
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged += OnViewModelChanged;
                _viewModel.TrajectoriesChanged += OnViewModelChanged;
            }
            if(_viewModel != null) { _framedPresetId=_viewModel.SelectedDetectorPresetId; if(_viewModel.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized")) ResetView(); }
            InvalidateVisual();
        }

        private void OnViewModelChanged()
        {
            Dispatcher.UIThread.Post(() => {
                if(_viewModel != null && _framedPresetId != _viewModel.SelectedDetectorPresetId) {
                    _framedPresetId=_viewModel.SelectedDetectorPresetId; ResetView();
                }
                InvalidateVisual();
            });
        }

        #region Camera Navigation Presets

        public bool IsOrthographic { get; set; } = false;

        public Rect LastAxisGizmoBounds { get; private set; }
        public Rect LastMouseGuideBounds { get; private set; }

        public void ToggleProjection()
        {
            IsOrthographic = !IsOrthographic;
            InvalidateVisual();
        }

        public void ResetView()
        {
            _pitch = (float)(28.0 * Math.PI / 180.0);
            _yaw = (float)(45.0 * Math.PI / 180.0);
            var vm = _viewModel ?? (DataContext as MainViewModel);
            if (vm != null && vm.IsCountingRoom)
            {
                var env = ComputeEnvironment3DBounds(vm);
                float span = Math.Max(env.DRoom * 2.0f, env.ZCeiling - env.ZFloor);
                _cameraDistance = Math.Clamp(span * 0.72f, 900.0f, GetMaxCameraDistance());
            }
            else
            {
                _cameraDistance = vm != null && vm.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized")
                    ? (float)Math.Clamp(3.2 * Math.Max(2 * vm.CrystalBoundingRadiusMm, vm.CrystalAxialLengthMm) + vm.StandoffDistanceMm, 65, 1500) : 320.0f;
                if (vm?.UsesExpandedCoaxial == true) _cameraDistance = (float)(3.0 * (vm.DetectorLengthMm + 65 + vm.StandoffDistanceMm));
                if (vm != null && (vm.IsShieldEnclosure || HasEnabledCustomObjects(vm)))
                {
                    var env = ComputeEnvironment3DBounds(vm);
                    if (vm.IsShieldEnclosure)
                    {
                        float shieldSpan = Math.Max(env.RShieldOuter * 2.0f, env.ZShieldTop - env.ZShieldBot);
                        _cameraDistance = Math.Max(650.0f, Math.Max(_cameraDistance, shieldSpan * 1.35f));
                    }
                    if (HasEnabledCustomObjects(vm))
                    {
                        _cameraDistance = Math.Clamp(Math.Max(_cameraDistance, env.SceneRadiusMm * 2.8f), 65.0f, GetMaxCameraDistance());
                    }
                }
            }
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetTopView()
        {
            _pitch = MathF.PI / 2;
            _yaw = (float)Math.PI;
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetBottomView()
        {
            _pitch = -MathF.PI / 2;
            _yaw = MathF.PI;
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetSideView()
        {
            _pitch = 0.0f;
            _yaw = (float)(0.5 * Math.PI);
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetFrontView()
        {
            _pitch = 0.0f;
            _yaw = (float)Math.PI;
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        #endregion

        #region Pointer Interaction

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var prop = e.GetCurrentPoint(this).Properties;
            _lastPointerPos = e.GetPosition(this);

            if (prop.IsLeftButtonPressed)
            {
                int? clickedRow = GetLegendRowAtPoint(_lastPointerPos, Bounds.Width);
                if (clickedRow.HasValue)
                {
                    ToggleFilter(clickedRow.Value);
                    e.Handled = true;
                    return;
                }

                if (e.ClickCount == 2)
                {
                    ResetView();
                    return;
                }
                _isOrbiting = true;
                e.Pointer.Capture(this);
            }
            else if (prop.IsRightButtonPressed || prop.IsMiddleButtonPressed)
            {
                _isPanning = true;
                e.Pointer.Capture(this);
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var currentPos = e.GetPosition(this);
            double dx = currentPos.X - _lastPointerPos.X;
            double dy = currentPos.Y - _lastPointerPos.Y;
            _lastPointerPos = currentPos;

            if (_isOrbiting)
            {
                _yaw += (float)(dx * 0.012);
                _pitch = MathF.IEEERemainder(_pitch + (float)(dy * 0.012), 2 * MathF.PI);
                InvalidateVisual();
            }
            else if (_isPanning)
            {
                PanCamera(dx, dy, Bounds.Height);
                InvalidateVisual();
            }
            else
            {
                int? hoverRow = GetLegendRowAtPoint(currentPos, Bounds.Width);
                Cursor = hoverRow.HasValue ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            }
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            Cursor = Cursor.Default;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _isOrbiting = false;
            _isPanning = false;
            e.Pointer.Capture(null);
        }

        public float CameraDistance => _cameraDistance;

        public float GetMaxCameraDistance()
        {
            var vm = _viewModel ?? (DataContext as MainViewModel);
            if (vm == null || (!vm.IsCountingRoom && !vm.IsShieldEnclosure && !HasEnabledCustomObjects(vm)))
                return 12000.0f;
            var env = ComputeEnvironment3DBounds(vm);
            return Math.Max(12000.0f, env.SceneRadiusMm * 6.0f);
        }

        public void ZoomByWheelSteps(double deltaY)
        {
            if (!double.IsFinite(deltaY) || Math.Abs(deltaY) < 1e-6) return;
            float zoomFactor = deltaY > 0
                ? MathF.Pow(0.88f, (float)deltaY)
                : MathF.Pow(1.14f, (float)(-deltaY));
            _cameraDistance = Math.Clamp(_cameraDistance * zoomFactor, 30.0f, GetMaxCameraDistance());
            InvalidateVisual();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            ZoomByWheelSteps(e.Delta.Y);
        }

        // Analytic orthonormal frame stays defined at both poles and through full
        // orbits. Crossing the look direction with world Z is singular at a pole.
        private (Vector3 Back, Vector3 Right, Vector3 Up) GetCameraBasis()
        {
            float sy = MathF.Sin(_yaw), cy = MathF.Cos(_yaw);
            float sp = MathF.Sin(_pitch), cp = MathF.Cos(_pitch);
            if (MathF.Abs(cp) < 1e-6f) cp = 0; // Exact axial presets.
            return (new Vector3(cp * sy, cp * cy, sp),
                new Vector3(-cy, sy, 0), new Vector3(-sp * sy, -sp * cy, cp));
        }

        private void PanCamera(double dx, double dy, double viewportHeight)
        {
            var basis = GetCameraBasis();
            float mmPerPixel = 2 * _cameraDistance * MathF.Tan(22 * MathF.PI / 180)
                / (float)Math.Max(1, viewportHeight);
            // Moving the target opposite the drag moves geometry with the pointer.
            _panOffset += basis.Right * (float)(-dx * mmPerPixel)
                + basis.Up * (float)(dy * mmPerPixel);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            _isOrbiting = _isPanning = false;
        }

        private int? GetLegendRowAtPoint(Point pt, double width)
        {
            if (IsPureGeometryPreview) return null;
            double cardWidth = 225;
            double cardHeight = 176;
            double cardX = width - cardWidth - 14;
            double cardY = 14;

            if (cardX < 260) return null; // Card is hidden on very narrow viewport

            if (pt.X < cardX || pt.X > cardX + cardWidth || pt.Y < cardY || pt.Y > cardY + cardHeight)
            {
                return null;
            }

            double rowsStartY = cardY + 36;
            double rowHeight = 22;
            if (pt.Y >= rowsStartY && pt.Y < rowsStartY + 6 * rowHeight)
            {
                int row = (int)((pt.Y - rowsStartY) / rowHeight);
                if (row >= 0 && row < 6)
                {
                    return row;
                }
            }

            return null;
        }

        private void ToggleFilter(int rowIndex)
        {
            var vm = _viewModel ?? (DataContext as MainViewModel);
            if (vm != null)
            {
                switch (rowIndex)
                {
                    case 0: vm.ShowGammas = !vm.ShowGammas; break;
                    case 1: vm.ShowElectrons = !vm.ShowElectrons; break;
                    case 2: vm.ShowPositrons = !vm.ShowPositrons; break;
                    case 3: vm.ShowAlphas = !vm.ShowAlphas; break;
                    case 4: vm.ShowHits = !vm.ShowHits; break;
                    case 5: vm.ShowSourcePoints = !vm.ShowSourcePoints; break;
                }
            }
            else
            {
                switch (rowIndex)
                {
                    case 0: ShowGammas = !ShowGammas; break;
                    case 1: ShowElectrons = !ShowElectrons; break;
                    case 2: ShowPositrons = !ShowPositrons; break;
                    case 3: ShowAlphas = !ShowAlphas; break;
                    case 4: ShowHits = !ShowHits; break;
                    case 5: ShowSourcePoints = !ShowSourcePoints; break;
                }
            }
            InvalidateVisual();
        }

        #endregion

        #region Perspective Projection Pipeline

        private struct CameraProjection
        {
            public Matrix4x4 ViewProj;
            public Matrix4x4 ViewMatrix;
            public double Width;
            public double Height;
            public Vector3 CameraPos;
            public Vector3 CameraTarget;

            public bool Project(Vector3 worldPoint, out Point screenPoint, out float depth)
            {
                var clip = Vector4.Transform(new Vector4(worldPoint, 1.0f), ViewProj);
                if (!IsFinite(clip) || clip.W <= 0.0f || clip.Z < 0.0f || clip.Z > clip.W)
                {
                    screenPoint = default;
                    depth = float.PositiveInfinity;
                    return false;
                }

                float ndcX = clip.X / clip.W;
                float ndcY = clip.Y / clip.W;
                float ndcZ = clip.Z / clip.W;

                double sx = (ndcX + 1.0) * 0.5 * Width;
                double sy = (1.0 - ndcY) * 0.5 * Height; // Flip Y for screen coordinates
                screenPoint = new Point(sx, sy);
                depth = ndcZ;
                return true;
            }

            public bool ProjectSegment(Vector3 start, Vector3 end, out Point screenStart, out Point screenEnd)
            {
                screenStart = screenEnd = default;
                var a = Vector4.Transform(new Vector4(start, 1.0f), ViewProj);
                var b = Vector4.Transform(new Vector4(end, 1.0f), ViewProj);
                if (!IsFinite(a) || !IsFinite(b)) return false;

                // Clip in homogeneous space BEFORE dividing by W. Projecting endpoints
                // independently lets tracks near the camera plane explode to huge coordinates.
                // System.Numerics uses -W <= X,Y <= W and 0 <= Z <= W.
                double enter = 0.0, exit = 1.0;
                if (!ClipPlane((double)a.X + a.W, (double)b.X + b.W, ref enter, ref exit) ||
                    !ClipPlane((double)a.W - a.X, (double)b.W - b.X, ref enter, ref exit) ||
                    !ClipPlane((double)a.Y + a.W, (double)b.Y + b.W, ref enter, ref exit) ||
                    !ClipPlane((double)a.W - a.Y, (double)b.W - b.Y, ref enter, ref exit) ||
                    !ClipPlane(a.Z, b.Z, ref enter, ref exit) ||
                    !ClipPlane((double)a.W - a.Z, (double)b.W - b.Z, ref enter, ref exit))
                    return false;

                return ProjectClipped(a, b, enter, out screenStart) &&
                       ProjectClipped(a, b, exit, out screenEnd);
            }

            private static bool ClipPlane(double a, double b, ref double enter, ref double exit)
            {
                if (a < 0.0 && b < 0.0) return false;
                if (a < 0.0) enter = Math.Max(enter, a / (a - b));
                else if (b < 0.0) exit = Math.Min(exit, a / (a - b));
                return enter <= exit;
            }

            private bool ProjectClipped(Vector4 a, Vector4 b, double t, out Point point)
            {
                point = default;
                double w = a.W + ((double)b.W - a.W) * t;
                if (w <= 0.0) return false;
                double x = (a.X + ((double)b.X - a.X) * t) / w;
                double y = (a.Y + ((double)b.Y - a.Y) * t) / w;
                // Clamp only roundoff at a clipped viewport boundary.
                point = new Point((Math.Clamp(x, -1.0, 1.0) + 1.0) * 0.5 * Width,
                    (1.0 - Math.Clamp(y, -1.0, 1.0)) * 0.5 * Height);
                return true;
            }

            private static bool IsFinite(Vector4 v) =>
                float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);

            public bool IsOnScreen(Point point) =>
                point.X >= 0.0 && point.X <= Width && point.Y >= 0.0 && point.Y <= Height;
        }

        public float GetEffectiveFarPlaneDistance()
        {
            var vm = _viewModel ?? (DataContext as MainViewModel);
            float sceneRadius = vm != null ? ComputeEnvironment3DBounds(vm).SceneRadiusMm : 500.0f;
            return Math.Max(20000.0f, _cameraDistance + sceneRadius * 2.5f + 2000.0f);
        }

        private CameraProjection BuildCamera(double width, double height, float zCenter)
        {
            Vector3 target = new Vector3(0.0f, 0.0f, zCenter) + _panOffset;

            var basis = GetCameraBasis();
            Vector3 cameraPos = target + basis.Back * _cameraDistance;
            var viewMatrix = Matrix4x4.CreateLookAt(cameraPos, target, basis.Up);
            float fov = (float)(44.0 * Math.PI / 180.0);
            float aspect = (float)(width / Math.Max(1.0, height));
            float nearPlane = Math.Max(1.0f, _cameraDistance * 0.002f);
            float farPlane = GetEffectiveFarPlaneDistance();
            Matrix4x4 projMatrix;
            if (IsOrthographic)
            {
                // Orthographic elevation / CAD parallel projection matching visible field of view at target distance
                float orthoHeight = (float)(2.0 * Math.Tan(fov / 2.0) * _cameraDistance);
                float orthoWidth = orthoHeight * aspect;
                projMatrix = Matrix4x4.CreateOrthographic(orthoWidth, orthoHeight, nearPlane, farPlane);
            }
            else
            {
                projMatrix = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, nearPlane, farPlane);
            }

            return new CameraProjection
            {
                ViewProj = viewMatrix * projMatrix,
                ViewMatrix = viewMatrix,
                Width = width,
                Height = height,
                CameraPos = cameraPos,
                CameraTarget = target
            };
        }

        #endregion

        #region Rendering Pipeline & Facet Depth Sorting

        private sealed class RenderFacet
        {
            public Point[] ScreenPoints = Array.Empty<Point>();
            public Vector3 Centroid;
            public Vector3 Normal;
            public float Depth;
            public bool IsFrontFacing;
            public IBrush FillBrush = Brushes.Transparent;
            public IPen? EdgePen;
            public bool IsValid;
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            LastAxisGizmoBounds = default;
            LastMouseGuideBounds = default;

            var bounds = Bounds;
            double w = bounds.Width;
            double h = bounds.Height;
            if (w < 40 || h < 40) return;

            using var viewportClip = context.PushClip(new Rect(0, 0, w, h));

            var vm = _viewModel ?? (DataContext as MainViewModel);

            // 1. Canvas background
            var bgBrush = PaletteBrush(vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex));
            context.FillRectangle(bgBrush, new Rect(0, 0, w, h));

            // Extract geometry
            double rCryst = vm?.IsRectangular == true ? Math.Sqrt(vm.WidthMm*vm.WidthMm+vm.HeightMm*vm.HeightMm)/2 : vm != null ? Math.Max(5.0, vm.CrystalBoundingRadiusMm) : 38.1;
            double lCryst = vm?.IsRectangular == true ? vm.ThicknessMm : vm != null ? Math.Max(10.0, vm.CrystalAxialLengthMm) : 76.2;
            double tRef = vm != null ? Math.Max(0.0, vm.ReflectorThicknessMm) : 0.5;
            double tCas = vm != null ? Math.Max(0.0, vm.CasingThicknessMm) : 0.8;
            double tWin = vm != null ? (vm.WindowThicknessMm > 0.0 ? vm.WindowThicknessMm : tCas) : 0.8;
            double tLg = (vm != null && vm.IsScintillator) ? Math.Max(0.0, vm.LightGuideThicknessMm) : 0.0;
            double standoff = vm != null ? Math.Max(0.0, vm.StandoffDistanceMm) : 10.0;
            string topology = vm?.Topology ?? "solid_cylinder";
            bool isWell = topology == "well_type" || (vm?.IsWellType ?? false);
            bool isCoax = topology == "coaxial" || (vm?.IsCoaxial ?? false);
            double rWell = vm != null ? Math.Min(rCryst - 2.0, Math.Max(2.0, vm.WellRadiusMm)) : 8.5;
            double dWell = vm != null ? Math.Min(lCryst - 5.0, Math.Max(2.0, vm.WellDepthMm)) : 39.0;
            double rCore = vm != null ? Math.Min(rCryst - 3.0, Math.Max(2.0, vm.CoaxialCoreRadiusMm)) : 5.0;
            double dCore = vm != null ? Math.Min(lCryst - 5.0, Math.Max(5.0, vm.CoaxialCoreDepthMm)) : 50.0;

            float detX = (float)(vm?.DetectorXMm ?? 0.0);
            float detY = (float)(vm?.DetectorYMm ?? 0.0);
            float detZ = (float)(vm?.DetectorZMm ?? 0.0);

            // Compute vertical center for camera target
            bool inWell = vm != null && isWell && vm.SourceInWell;
            double bottomGap = standoff;
            double frontWindowZ = vm != null ? SourceDisplayDimensions.From(vm).FrontWindowZ
                : lCryst / 2.0 + tRef + tWin;
            double sourceZ = detZ + frontWindowZ + standoff + (vm?.SourceZMm ?? 0.0);
            if (inWell)
            {
                double zCavBot = detZ + (lCryst / 2.0) - dWell;
                double zContBase = zCavBot + bottomGap + (vm?.SourceZMm ?? 0.0);
                double hCont = (vm?.SourceGeometry == "cylinder_vial") ? Math.Max(5.0, vm?.VialHeightMm ?? 20.0) : 2.0;
                sourceZ = zContBase + hCont / 2.0;
            }
            float zCenter = (float)((detZ + sourceZ) / 2.0);
            if(vm?.UsesExpandedCoaxial == true)
            {
                double rear=vm.DetectorLengthMm/2+vm.CoaxialOuterDeadLayerMm-105-3-25-vm.CasingThicknessMm;
                zCenter=(float)((detZ+rear+sourceZ)/2);
            }

            // Build camera projection
            var cam = BuildCamera(w, h, zCenter);

            // 2. Spatial Ground Grid Floor
            if (ShowGridFloor)
            {
                RenderGridFloor(context, cam, (float)(detZ - lCryst / 2.0 - tLg - 25.0));
            }

            // 3. Facet Generation for all 3D Volumetric Shapes
            var backFacets = new List<RenderFacet>(128);
            var frontFacets = new List<RenderFacet>(128);

            float thetaDet = (float)((vm?.DetectorTiltThetaDeg ?? 0.0) * Math.PI / 180.0);
            float phiDet = (float)((vm?.DetectorAzimuthPhiDeg ?? 0.0) * Math.PI / 180.0);
            Matrix4x4 detRotMatrix = (Math.Abs(thetaDet) > 1e-4f || Math.Abs(phiDet) > 1e-4f)
                ? Matrix4x4.CreateRotationY(thetaDet) * Matrix4x4.CreateRotationZ(phiDet)
                : Matrix4x4.Identity;
            Matrix4x4 detTransform = detRotMatrix * Matrix4x4.CreateTranslation(detX, detY, detZ);

            if(vm?.UsesIndependentGeometry == true)
                AddIndependentDetector(backFacets, frontFacets, cam, vm, detTransform);
            if(vm?.UsesExpandedCoaxial == true)
                AddExpandedCoaxial(backFacets,frontFacets,cam,vm,detTransform);
            // --- A. Outer Housing / Casing & Rear Optical Light Guide ---
            if (ShowHousing && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
            {
                if (isCoax)
                {
                    var coaxial = CoaxialDisplayDimensions.From(vm!);
                    float rCuOuter = (float)coaxial.CupRadius;
                    float zCupTop = (float)coaxial.OuterCrystalTop;
                    float zCupBot = (float)coaxial.CupBottomZ;
                    float zHookBot = (float)coaxial.HookBottomZ;
                    AddCoaxialHousing(backFacets, frontFacets, cam, vm!, detTransform);

                    // 2. Electrolytic Copper Mounting Cup
                    var cuBase = vm?.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(180, 83, 9);
                    var cuColor = Color.FromArgb(70, cuBase.R, cuBase.G, cuBase.B);
                    // Cup side mantle enclosing crystal
                    AddCylinderFacets(backFacets, frontFacets, cam, rCuOuter, zCupBot, zCupTop, cuColor, null, false, false, 28, detTransform);
                    // Cup bottom hook
                    AddCylinderFacets(backFacets, frontFacets, cam, rCuOuter, zHookBot, zCupBot, cuColor, null, true, false, 24, detTransform);
                }
                else
                {
                    var casingBase = vm?.ColorSettings?.HousingColor ?? Color.FromRgb(148, 163, 184);
                    var casingColor = Color.FromArgb(20, casingBase.R, casingBase.G, casingBase.B);
                    float rCas = (float)(rCryst + tRef + tCas);
                    bool enablePmt = vm?.EnablePmtBackscatter ?? true;
                    float lPmt = (float)(enablePmt ? Math.Max(5.0, vm?.PmtLengthMm ?? 20.0) : 0.0);
                    float zCasBot = (float)(-lCryst / 2.0 - tLg - (enablePmt ? lPmt : 0.0) - tCas);
                    float zCasTop = (float)(lCryst / 2.0 + tRef + tWin);
                    AddCylinderFacets(backFacets, frontFacets, cam, rCas, zCasBot, zCasTop, casingColor, null, true, true, 28, detTransform);

                    // Rear Optical Glass Exit Window / Light Guide (~3 mm SiO2 quartz) attached directly to crystal bottom face
                    if (tLg > 0.05)
                    {
                        var lgColor = Color.FromArgb(48, 56, 189, 248); // Translucent Cyan SiO2
                        float rLg = (float)(rCryst + tRef);
                        float zLgTop = (float)(-lCryst / 2.0);
                        float zLgBot = (float)(zLgTop - tLg);
                        AddCylinderFacets(backFacets, frontFacets, cam, rLg, zLgBot, zLgTop, lgColor, null, true, true, 24, detTransform);
                    }

                    // PMT Dynode / Base Structure
                    if (enablePmt && lPmt > 0.1f)
                    {
                        var pmtColor = Color.FromArgb(36, 30, 41, 59); // Subtle dark slate dynode envelope
                        float rPmt = (float)(rCryst + tRef);
                        float zPmtTop = (float)(-lCryst / 2.0 - tLg);
                        float zPmtBot = (float)(zPmtTop - lPmt);
                        AddCylinderFacets(backFacets, frontFacets, cam, rPmt, zPmtBot, zPmtTop, pmtColor, null, false, true, 24, detTransform);
                    }
                }
            }

            // --- B. Active Detector Crystal (Translucent Colored Scintillator / HPGe) ---
            if (ShowCrystal && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
            {
                var (crystalColor, _) = GetCrystalTheme(vm);
                float r = (float)rCryst;
                float zBot = (float)(-lCryst / 2.0);
                float zTop = (float)(lCryst / 2.0);

                if (isCoax)
                {
                    double rBullet = Math.Min(vm?.CoaxialBulletRadiusMm ?? 8.0, Math.Min(rCryst * 0.45, lCryst * 0.45));
                    double rBoreTip = Math.Max(rCore, vm?.CoaxialBoreTipRadiusMm ?? 5.0);
                    double rPin = Math.Min(rCore - 0.5, Math.Max(0.5, vm?.CoaxialContactPinRadiusMm ?? 1.2));
                    double lPin = Math.Min(dCore, Math.Max(1.0, vm?.CoaxialContactPinLengthMm ?? 20.0));

                    if (rBullet > 0.5)
                    {
                        float zShoulderBot = (float)(zTop - rBullet);
                        // 1. Lower cylindrical mantle
                        AddCylinderFacets(backFacets, frontFacets, cam, r, zBot, zShoulderBot, crystalColor, null, false, true, 32, detTransform);

                        // 2. Rounded shoulder facet rings (sampling quarter-circle)
                        int shoulderSteps = 4;
                        float prevR = r;
                        float prevZ = zShoulderBot;
                        for (int k = 1; k <= shoulderSteps; k++)
                        {
                            double theta = (Math.PI / 2.0) * (k / (double)shoulderSteps);
                            float curR = (float)((r - rBullet) + rBullet * Math.Cos(theta));
                            float curZ = (float)((zTop - rBullet) + rBullet * Math.Sin(theta));
                            AddFrustumFacets(backFacets, frontFacets, cam, prevR, curR, prevZ, curZ, crystalColor, null, 32, detTransform);
                            prevR = curR;
                            prevZ = curZ;
                        }

                        // 3. Flat top disc cap at radius (r - rBullet)
                        AddCylinderFacets(backFacets, frontFacets, cam, (float)(r - rBullet), zTop, zTop, crystalColor, null, true, false, 32, detTransform);
                    }
                    else
                    {
                        AddCylinderFacets(backFacets, frontFacets, cam, r, zBot, zTop, crystalColor, null, true, true, 32, detTransform);
                    }

                    // Rounded Inner Core Bore cavity
                    float rc = (float)rCore;
                    float rRound = (float)Math.Max(rCore, rBoreTip);
                    float d = (float)Math.Sqrt(Math.Max(0.0, rRound * rRound - rCore * rCore));
                    float hCap = rRound - d;
                    float zcChord = (float)(zBot + dCore - hCap);
                    float zcApex = (float)(zBot + dCore);
                    float zcCenter = zcApex - rRound;
                    var boreBase = vm?.ColorSettings?.CrystalColor ?? Color.FromRgb(192, 132, 252);
                    var coaxColor = Color.FromArgb(32, boreBase.R, boreBase.G, boreBase.B);

                    // Lower cylinder of bore
                    AddCylinderFacets(backFacets, frontFacets, cam, rc, zBot, zcChord, coaxColor, null, false, false, 24, detTransform);

                    // Rounded bore tip cap rings
                    double thetaChord = Math.Atan2(d, rCore);
                    int tipSteps = 3;
                    float prevTipR = rc;
                    float prevTipZ = zcChord;
                    for (int k = 1; k <= tipSteps; k++)
                    {
                        double alpha = thetaChord + (Math.PI / 2.0 - thetaChord) * (k / (double)tipSteps);
                        float curTipR = (float)(rRound * Math.Cos(alpha));
                        float curTipZ = (float)(zcCenter + rRound * Math.Sin(alpha));
                        AddFrustumFacets(backFacets, frontFacets, cam, prevTipR, curTipR, prevTipZ, curTipZ, coaxColor, null, 24, detTransform);
                        prevTipR = curTipR;
                        prevTipZ = curTipZ;
                    }

                    // Central Copper Contact Pin Electrode
                    var pinBase = vm?.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(234, 88, 12);
                    var cuColor = Color.FromArgb(220, pinBase.R, pinBase.G, pinBase.B);
                    AddCylinderFacets(backFacets, frontFacets, cam, (float)rPin, zBot, (float)(zBot + lPin), cuColor, null, true, false, 20, detTransform);
                }
                else
                {
                    AddCylinderFacets(backFacets, frontFacets, cam, r, zBot, zTop, crystalColor, null, !isWell, true, 32, detTransform);

                    // Well-Type Counter Cavity (Hole in top)
                    if (isWell)
                    {
                        float rw = (float)rWell;
                        float zwBot = (float)(zTop - dWell);
                        var wellBase = vm?.ColorSettings?.WellCavityColor ?? Color.FromRgb(251, 191, 36);
                        var wellColor = Color.FromArgb(30, wellBase.R, wellBase.G, wellBase.B);
                        AddCylinderFacets(backFacets, frontFacets, cam, rw, zwBot, zTop, wellColor, null, false, true, 24, detTransform);
                    }
                }
            }

            // --- C. Sample Source Geometry (Vial, Marinelli, Point/Disk) ---
            if (ShowSource && vm != null)
            {
                var dimensions = SourceDisplayDimensions.From(vm);
                string geom = vm.SourceGeometry;
                float thetaSrc = (float)(vm.SourceTiltThetaDeg * Math.PI / 180.0);
                float phiSrc = (float)(vm.SourceAzimuthPhiDeg * Math.PI / 180.0);
                Matrix4x4 srcRotMatrix = (Math.Abs(thetaSrc) > 1e-4f || Math.Abs(phiSrc) > 1e-4f)
                    ? Matrix4x4.CreateRotationY(thetaSrc) * Matrix4x4.CreateRotationZ(phiSrc)
                    : Matrix4x4.Identity;

                float srcX = (float)vm.SourceXMm;
                float srcY = (float)vm.SourceYMm;
                float srcZOffset = (float)vm.SourceZMm;

                if (geom == "cylinder_vial")
                {
                    float zBase = (float)(inWell ? ((lCryst / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
                    float hVial = (float)dimensions.VialHeight;
                    float rVial = (float)dimensions.VialRadius;
                    float hFill = (float)dimensions.FillHeight;
                    Matrix4x4 vialLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hVial * 0.5f);
                    Matrix4x4 vialTransform = vialLocalTransform * detTransform;

                    var containerColor = vm.ColorSettings.SourceContainerColor;
                    var vialColor = Color.FromArgb(45, containerColor.R, containerColor.G, containerColor.B);
                    AddCylinderFacets(backFacets, frontFacets, cam, rVial, -hVial * 0.5f, hVial * 0.5f, vialColor, null, true, true, 24, vialTransform);

                    // Liquid Matrix Fill
                    var sampleColor = vm.ColorSettings.SourceActiveColor;
                    var liquidColor = Color.FromArgb(45, sampleColor.R, sampleColor.G, sampleColor.B);
                    AddCylinderFacets(backFacets, frontFacets, cam, rVial - (float)dimensions.Wall, -hVial * 0.5f + (float)dimensions.Wall, -hVial * 0.5f + (float)dimensions.Wall + hFill, liquidColor, null, true, true, 24, vialTransform);
                }
                else if (geom == "marinelli")
                {
                    float zBase = (float)(frontWindowZ - dimensions.MarinelliDepth + standoff + srcZOffset);
                    float hMar = (float)dimensions.MarinelliHeight;
                    float rMar = (float)dimensions.MarinelliRadius;
                    float rWellMar = (float)dimensions.MarinelliCavityRadius;
                    float hWellMar = (float)dimensions.MarinelliDepth;
                    Matrix4x4 marLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hMar * 0.5f);
                    Matrix4x4 marTransform = marLocalTransform * detTransform;

                    var containerColor = vm.ColorSettings.SourceContainerColor;
                    var marColor = Color.FromArgb(40, containerColor.R, containerColor.G, containerColor.B);
                    AddCylinderFacets(backFacets, frontFacets, cam, rMar, -hMar * 0.5f, hMar * 0.5f, marColor, null, true, true, 28, marTransform);
                    AddCylinderFacets(backFacets, frontFacets, cam, rWellMar, -hMar * 0.5f, -hMar * 0.5f + hWellMar, marColor, null, false, true, 24, marTransform);
                }
                else
                {
                    // Point / Disk / Encapsulated Check Source
                    float zBase = (float)(inWell ? ((lCryst / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));

                    if (vm.IsCompositeFoilSource)
                    {
                        float height = (float)dimensions.BodyThickness;
                        var flip = vm.EncapsulationInverted ? Matrix4x4.CreateRotationY(MathF.PI) : Matrix4x4.Identity;
                        var transform = flip * srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + height / 2) * detTransform;
                        float upper = height / 2;
                        for (int i = 0; i < TypeMFoilDisk.Layers.Count; i++)
                        {
                            var layer = TypeMFoilDisk.Layers[i];
                            float lower = upper - (float)layer.ThicknessMm;
                            var color = i switch
                            {
                                0 => Color.Parse("#64748B"), 1 => Color.Parse("#B7791F"),
                                2 => Color.Parse("#4C83AA"), _ => Color.Parse("#528D78")
                            };
                            var edge = new Pen(PaletteBrush(color), 0.8);
                            AddCylinderFacets(backFacets, frontFacets, cam, (float)dimensions.BodyRadius, lower, upper,
                                Color.FromArgb(85, color.R, color.G, color.B), edge, true, true, 48, transform);
                            upper = lower;
                        }
                        float activeZ = -height / 2 + (float)TypeMFoilDisk.ActivePlaneFromFrontMm;
                        var active = vm.ColorSettings.SourceActiveColor;
                        AddCylinderFacets(backFacets, frontFacets, cam, (float)dimensions.ActiveRadius, activeZ, activeZ,
                            Color.FromArgb(220, active.R, active.G, active.B), null, true, false, 32, transform);
                    }
                    else if (vm.EncapsulationEnabled)
                    {
                        float rBody = (float)dimensions.BodyRadius;
                        float hBody = (float)dimensions.BodyThickness;
                        float rWellCoin = (float)dimensions.InsertRadius;
                        float rAct = (float)dimensions.ActiveRadius;
                        float hAct = (float)dimensions.ActiveThickness;
                        float hWin = (float)dimensions.WindowThickness;
                        float hBack = (float)dimensions.BackingThickness;

                        Matrix4x4 invertRot = vm.EncapsulationInverted ? Matrix4x4.CreateRotationY((float)Math.PI) : Matrix4x4.Identity;
                        Matrix4x4 coinLocalTransform = invertRot * srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hBody * 0.5f);
                        Matrix4x4 coinTransform = coinLocalTransform * detTransform;

                        var containerColor = vm.ColorSettings.SourceContainerColor;
                        var bodyColor = Color.FromArgb(55, containerColor.R, containerColor.G, containerColor.B);
                        // 1. Outer Body Ring / Cylinder
                        AddCylinderFacets(backFacets, frontFacets, cam, rBody, -hBody * 0.5f, hBody * 0.5f, bodyColor, null, true, true, 28, coinTransform);

                        // 2. Epoxy / Well Plug Fill
                        var plugColor = Color.FromArgb(60, 217, 119, 6); // Amber epoxy
                        float zPlugBot = -hBody * 0.5f + hWin;
                        float zPlugTop = hBody * 0.5f - hBack;
                        if (zPlugTop > zPlugBot)
                        {
                            AddCylinderFacets(backFacets, frontFacets, cam, rWellCoin, zPlugBot, zPlugTop, plugColor, null, false, false, 24, coinTransform);
                        }

                        // 3. Active Core Layer (Bright Active Spot)
                        var actBase = vm?.ColorSettings?.SourceActiveColor ?? Color.FromRgb(239, 68, 68);
                        var actColor = Color.FromArgb(220, actBase.R, actBase.G, actBase.B);
                        float zActCenter = -hBody * 0.5f + hWin + hAct * 0.5f;
                        AddCylinderFacets(backFacets, frontFacets, cam, rAct, zActCenter - hAct * 0.5f, zActCenter + hAct * 0.5f, actColor, null, true, true, 24, coinTransform);

                        // 4. Backing Substrate (if present)
                        if (hBack > 0.01f)
                        {
                            var backColor = Color.FromArgb(70, 71, 85, 105); // Steel/Substrate
                            AddCylinderFacets(backFacets, frontFacets, cam, rWellCoin, hBody * 0.5f - hBack, hBody * 0.5f, backColor, null, true, false, 24, coinTransform);
                        }
                    }
                    else
                    {
                        // Bare Point / Thin Disk
                        float rDisk = (float)dimensions.DiskRadius;
                        float hDisk = 0; // Ideal emission surface, not a material volume.
                        Matrix4x4 diskLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase);
                        Matrix4x4 diskTransform = diskLocalTransform * detTransform;
                        var diskBase = vm?.ColorSettings?.SourceActiveColor ?? Color.FromRgb(239, 68, 68);
                        var diskColor = Color.FromArgb(200, diskBase.R, diskBase.G, diskBase.B);
                        AddCylinderFacets(backFacets, frontFacets, cam, rDisk, -hDisk * 0.5f, hDisk * 0.5f, diskColor, null, true, true, 24, diskTransform);
                    }
                }
            }

            // --- D. Surrounding Environmental Enclosure (Lead Shield, Graded Liners, or Counting Bench) ---
            bool showShield = (vm?.ShowShieldEnclosure ?? ShowShieldEnclosure) && ShowShieldEnclosure;
            if (showShield && vm != null && (vm.IsShieldEnclosure || vm.IsCountingRoom))
            {
                var env = ComputeEnvironment3DBounds(vm);
                if (vm.IsShieldEnclosure)
                {
                    float curR = env.RCav;
                    float curZBot = env.ZCavBot;
                    float curZTop = env.ZCavTop;

                    // 0. Inner Cavity / Interior Void Boundary for Standard Lead Castle
                    if (env.TCu <= 0.01f && env.TSn <= 0.01f)
                    {
                        var cavityColor = Color.FromArgb(20, 100, 116, 139);
                        AddCylinderFacets(backFacets, frontFacets, cam, env.RCav, env.ZCavBot, env.ZCavTop, cavityColor, null, true, true, 28);
                    }

                    // 1. Innermost Liner: Copper (Cu)
                    if (env.TCu > 0.01f)
                    {
                        float rCuOut = curR + env.VisCu;
                        float zCuBot = curZBot - env.VisCu;
                        float zCuTop = curZTop + env.VisCu;
                        var cuBase = vm?.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(217, 119, 6);
                        var cuColor = Color.FromArgb(28, cuBase.R, cuBase.G, cuBase.B);
                        AddCylinderFacets(backFacets, frontFacets, cam, rCuOut, zCuBot, zCuTop, cuColor, null, true, true, 28);
                        curR = rCuOut;
                        curZBot = zCuBot;
                        curZTop = zCuTop;
                    }

                    // 2. Intermediate Liner: Tin (Sn)
                    if (env.TSn > 0.01f)
                    {
                        float rSnOut = curR + env.VisSn;
                        float zSnBot = curZBot - env.VisSn;
                        float zSnTop = curZTop + env.VisSn;
                        var snBase = vm?.ColorSettings?.ShieldTinColor ?? Color.FromRgb(203, 213, 225);
                        var snColor = Color.FromArgb(24, snBase.R, snBase.G, snBase.B);
                        AddCylinderFacets(backFacets, frontFacets, cam, rSnOut, zSnBot, zSnTop, snColor, null, true, true, 28);
                        curR = rSnOut;
                        curZBot = zSnBot;
                        curZTop = zSnTop;
                    }

                    // 3. Outermost Shell: Virgin Lead (Pb)
                    if (env.TPb > 0.01f)
                    {
                        float rPbOut = curR + env.TPb;
                        float zPbBot = curZBot - env.TPb;
                        float zPbTop = curZTop + env.TPb;
                        var pbBase = vm?.ColorSettings?.ShieldLeadColor ?? Color.FromRgb(51, 65, 85);
                        var pbColor = Color.FromArgb(26, pbBase.R, pbBase.G, pbBase.B);
                        AddCylinderFacets(backFacets, frontFacets, cam, rPbOut, zPbBot, zPbTop, pbColor, null, true, true, 32);
                    }
                }
                if (vm != null && vm.IsCountingRoom)
                {
                    AddCountingRoomFacets(backFacets, frontFacets, cam, env);
                }
            }
            if (showShield && vm != null && ShowCustomEnvironmentObjects && HasEnabledCustomObjects(vm))
            {
                AddCustomEnvironmentObjectsFacets(backFacets, frontFacets, cam, vm);
            }

            // 4. Painter's Algorithm Phase 1: Draw BACK-FACING Facets (Farthest first)
            backFacets.Sort((a, b) => b.Depth.CompareTo(a.Depth));
            foreach (var f in backFacets)
            {
                DrawFacet(context, f);
            }

            // 5. Painter's Algorithm Phase 2: Draw Particle Trajectories & Hits
            // (Physically enclosed inside volume: drawn in front of back faces and behind front faces!)
            RenderTrajectories(context, cam, vm);

            // 6. Painter's Algorithm Phase 3: Draw FRONT-FACING Facets (Farthest first)
            frontFacets.Sort((a, b) => b.Depth.CompareTo(a.Depth));
            foreach (var f in frontFacets)
            {
                DrawFacet(context, f);
            }

            // 7. Draw Crisp Geometric Perimeter Contours & Silhouettes
            if (ShowHousing && vm?.IsCoaxial == true)
            {
                var coaxial = CoaxialDisplayDimensions.From(vm);
                var color = vm.ColorSettings.CryostatColor;
                var rimPen = new Pen(PaletteBrush(Color.FromArgb(100, color.R, color.G, color.B)), .85);
                DrawCylinderContours(context, cam, (float)coaxial.CryostatRadius,
                    (float)coaxial.CryostatBottom, (float)coaxial.FrontWindowZ, rimPen,
                    detTransform, segments: 96);
            }
            else if (ShowHousing && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
            {
                float rCas = (float)(rCryst + tRef + tCas);
                bool enablePmt = vm?.EnablePmtBackscatter ?? true;
                float lPmt = (float)(enablePmt ? Math.Max(5.0, vm?.PmtLengthMm ?? 20.0) : 0.0);
                float zCasBot = (float)(-lCryst / 2.0 - tLg - (enablePmt ? lPmt : 0.0) - tCas);
                float zCasTop = (float)(lCryst / 2.0 + tRef + tWin);
                var casingPen = new Pen(PaletteBrush(Color.FromArgb(120, 148, 163, 184)), 1.2, dashStyle: DashStyle.Dash);
                DrawCylinderContours(context, cam, rCas, zCasBot, zCasTop, casingPen, detTransform);

                if (!isCoax)
                {
                    if (tLg > 0.05)
                    {
                        var lgPen = new Pen(PaletteBrush(Color.FromArgb(140, 56, 189, 248)), 1.2);
                        float rLg = (float)(rCryst + tRef);
                        float zLgTop = (float)(-lCryst / 2.0);
                        float zLgBot = (float)(zLgTop - tLg);
                        DrawCylinderContours(context, cam, rLg, zLgBot, zLgTop, lgPen, detTransform);
                    }

                    if (enablePmt && lPmt > 0.1f)
                    {
                        var pmtPen = new Pen(PaletteBrush(Color.FromArgb(120, 100, 116, 139)), 1.2);
                        float rPmt = (float)(rCryst + tRef);
                        float zPmtTop = (float)(-lCryst / 2.0 - tLg);
                        float zPmtBot = (float)(zPmtTop - lPmt);
                        DrawCylinderContours(context, cam, rPmt, zPmtBot, zPmtTop, pmtPen, detTransform);
                    }
                }
            }

            if (ShowCrystal && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
            {
                var (_, crystalPen) = GetCrystalTheme(vm);
                float r = (float)rCryst;
                float zBot = (float)(-lCryst / 2.0);
                float zTop = (float)(lCryst / 2.0);

                if (isWell)
                {
                    DrawCylinderContours(context, cam, r, zBot, zTop, crystalPen, detTransform);
                    var wellPen = new Pen(PaletteBrush(vm?.ColorSettings.WellCavityColor ?? Color.Parse("#F59E0B")), 1.6);
                    float rw = (float)rWell;
                    float zwBot = (float)(zTop - dWell);
                    DrawCylinderContours(context, cam, rw, zwBot, zTop, wellPen, detTransform);
                }
                else if (isCoax)
                {
                    double rBullet = Math.Min(vm?.CoaxialBulletRadiusMm ?? 8.0, Math.Min(rCryst * 0.45, lCryst * 0.45));
                    double rBoreTip = Math.Max(rCore, vm?.CoaxialBoreTipRadiusMm ?? 5.0);
                    double rPin = Math.Min(rCore - 0.5, Math.Max(0.5, vm?.CoaxialContactPinRadiusMm ?? 1.2));
                    double lPin = Math.Min(dCore, Math.Max(1.0, vm?.CoaxialContactPinLengthMm ?? 20.0));

                    float zShoulderBot = (float)(zTop - rBullet);
                    DrawCylinderContours(context, cam, r, zBot, zShoulderBot, crystalPen, detTransform);

                    if (rBullet > 0.5)
                    {
                        var bulletPen = new Pen(PaletteBrush(Color.FromArgb(180, 192, 132, 252)), 1.2, dashStyle: DashStyle.Dash);
                        Draw3DCircle(context, cam, new Vector3(0, 0, zTop), (float)(r - rBullet), bulletPen, transform: detTransform);
                        Draw3DCircle(context, cam, new Vector3(0, 0, (float)(zTop - rBullet * 0.5)), (float)(r - rBullet * 0.29), bulletPen, transform: detTransform);
                        Draw3DCircle(context, cam, new Vector3(0, 0, zShoulderBot), r, bulletPen, transform: detTransform);
                    }

                    // Rounded bore contours
                    float rc = (float)rCore;
                    float rRound = (float)Math.Max(rCore, rBoreTip);
                    float d = (float)Math.Sqrt(Math.Max(0.0, rRound * rRound - rCore * rCore));
                    float hCap = rRound - d;
                    float zcChord = (float)(zBot + dCore - hCap);
                    float zcApex = (float)(zBot + dCore);

                    var coaxPen = new Pen(PaletteBrush(Color.Parse("#A855F7")), 1.6);
                    DrawCylinderContours(context, cam, rc, zBot, zcChord, coaxPen, detTransform);
                    Draw3DCircle(context, cam, new Vector3(0, 0, zcApex), 0.5f, coaxPen, transform: detTransform);

                    // Central Copper Contact Pin contour
                    var cuPen = new Pen(PaletteBrush(Color.Parse("#EA580C")), 1.4);
                    DrawCylinderContours(context, cam, (float)rPin, zBot, (float)(zBot + lPin), cuPen, detTransform);
                }
                else
                {
                    DrawCylinderContours(context, cam, r, zBot, zTop, crystalPen, detTransform);
                }
            }

            if (ShowSource && vm != null)
            {
                RenderSourceContoursAndMarkers(context, cam, vm, frontWindowZ);
            }

            // Environment Enclosure Contours
            if (showShield && vm != null && (vm.IsShieldEnclosure || vm.IsCountingRoom))
            {
                var env = ComputeEnvironment3DBounds(vm);
                if (vm.IsShieldEnclosure)
                {
                    var overlapPen = new Pen(PaletteBrush(Color.FromArgb(215, 239, 68, 68)), 1.8, dashStyle: DashStyle.Dash);
                    // 1. Inner Cavity / Interior Void Wireframe Contours
                    if (env.TCu <= 0.01f && env.TSn <= 0.01f)
                    {
                        var cavityPen = env.HasShieldOverlap
                            ? overlapPen
                            : new Pen(PaletteBrush(Color.FromArgb(145, 148, 163, 184)), 1.2, dashStyle: DashStyle.Dash);
                        DrawCylinderContours(context, cam, env.RCav, env.ZCavBot, env.ZCavTop, cavityPen);
                    }
                    else
                    {
                        if (env.TCu > 0.01f)
                        {
                            var cuBase = vm.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(217, 119, 6);
                            var cuPen = env.HasShieldOverlap
                                ? overlapPen
                                : new Pen(PaletteBrush(Color.FromArgb(140, cuBase.R, cuBase.G, cuBase.B)), 1.2, dashStyle: DashStyle.Dash);
                            DrawCylinderContours(context, cam, env.RCav + env.VisCu, env.ZCavBot - env.VisCu, env.ZCavTop + env.VisCu, cuPen);
                        }
                        if (env.TSn > 0.01f)
                        {
                            var snBase = vm.ColorSettings?.ShieldTinColor ?? Color.FromRgb(203, 213, 225);
                            var snPen = new Pen(PaletteBrush(Color.FromArgb(130, snBase.R, snBase.G, snBase.B)), 1.2, dashStyle: DashStyle.Dash);
                            DrawCylinderContours(context, cam, env.RCav + env.VisCu + env.VisSn, env.ZCavBot - env.VisCu - env.VisSn, env.ZCavTop + env.VisCu + env.VisSn, snPen);
                        }
                    }

                    // 2. Outermost Lead Shell Contours
                    var pbBase = vm.ColorSettings?.ShieldLeadColor ?? Color.FromRgb(100, 116, 139);
                    var leadPen = env.HasShieldOverlap
                        ? overlapPen
                        : new Pen(PaletteBrush(Color.FromArgb(120, pbBase.R, pbBase.G, pbBase.B)), 1.2, dashStyle: DashStyle.Dash);
                    DrawCylinderContours(context, cam, env.RShieldOuter, env.ZShieldBot, env.ZShieldTop, leadPen);
                }
                if (vm.IsCountingRoom)
                {
                    DrawCountingRoomWireframe(context, cam, env);
                }
            }
            if (showShield && vm != null && ShowCustomEnvironmentObjects && HasEnabledCustomObjects(vm))
            {
                DrawCustomEnvironmentObjectsWireframes(context, cam, vm);
            }

            if (ShowSource && vm != null)
                RenderSourceContoursAndMarkers(context, cam, vm, frontWindowZ);

            // 8. 3D Orientation Gizmo (Corner Compass)
            RenderAxisGizmo(context, cam, h);

            // 9. 2D HUD Information Overlay
            RenderHudOverlay(context, vm, w, h);
        }

        #endregion

        #region 3D Primitive & Facet Rendering Helpers

        private void AddCoaxialHousing(List<RenderFacet> back, List<RenderFacet> front,
            CameraProjection camera, MainViewModel vm, Matrix4x4 transform)
        {
            var dimensions = CoaxialDisplayDimensions.From(vm);
            var materialColor = vm.ColorSettings.CryostatColor;
            var fill = Color.FromArgb(22, materialColor.R, materialColor.G, materialColor.B);
            // The cap and mantle are one continuous outer surface of the same
            // material. A single fill avoids an overlapping, darker window band;
            // perimeter contours are drawn separately, without facet mesh edges.
            AddCylinderFacets(back, front, camera, (float)dimensions.CryostatRadius,
                (float)dimensions.CryostatBottom, (float)dimensions.FrontWindowZ,
                fill, null, true, true, 64, transform);
        }

        private (Color fillColor, Pen contourPen) GetCrystalTheme(MainViewModel? vm)
        {
            var settings = vm?.ColorSettings;
            if (settings != null)
            {
                var baseColor = settings.CrystalColor;
                var fill = Color.FromArgb(settings.CrystalFillOpacity, baseColor.R, baseColor.G, baseColor.B);
                var outline = settings.CrystalOutlineColor;
                return (fill, new Pen(PaletteBrush(outline), settings.CrystalOutlineThickness));
            }
            var fallbackColor = Color.Parse(EventDisplayColorSettings.DefaultCrystalHex);
            return (Color.FromArgb(40, fallbackColor.R, fallbackColor.G, fallbackColor.B),
                new Pen(PaletteBrush(fallbackColor), 1.8));
        }

        private void AddFrustumFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            float rBottom,
            float rTop,
            float zBottom,
            float zTop,
            Color baseColor,
            IPen? edgePen = null,
            int segments = 28,
            Matrix4x4? transform = null)
        {
            Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
            Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

            float dr = rTop - rBottom;
            float dz = zTop - zBottom;
            float slantLen = (float)Math.Sqrt(dr * dr + dz * dz);
            float nRadial = slantLen > 1e-4f ? dz / slantLen : 1.0f;
            float nZ = slantLen > 1e-4f ? -dr / slantLen : 0.0f;

            for (int i = 0; i < segments; i++)
            {
                double a1 = (2.0 * Math.PI * i) / segments;
                double a2 = (2.0 * Math.PI * (i + 1)) / segments;
                double aMid = (a1 + a2) * 0.5;

                float c1 = (float)Math.Cos(a1);
                float s1 = (float)Math.Sin(a1);
                float c2 = (float)Math.Cos(a2);
                float s2 = (float)Math.Sin(a2);
                float cMid = (float)Math.Cos(aMid);
                float sMid = (float)Math.Sin(aMid);

                var v0 = new Vector3(rBottom * c1, rBottom * s1, zBottom);
                var v1 = new Vector3(rBottom * c2, rBottom * s2, zBottom);
                var v2 = new Vector3(rTop * c2, rTop * s2, zTop);
                var v3 = new Vector3(rTop * c1, rTop * s1, zTop);

                float rMid = (rBottom + rTop) * 0.5f;
                var centroid = new Vector3(rMid * cMid, rMid * sMid, (zBottom + zTop) * 0.5f);
                var normal = new Vector3(cMid * nRadial, sMid * nRadial, nZ);

                if (transform.HasValue)
                {
                    v0 = Vector3.Transform(v0, transform.Value);
                    v1 = Vector3.Transform(v1, transform.Value);
                    v2 = Vector3.Transform(v2, transform.Value);
                    v3 = Vector3.Transform(v3, transform.Value);
                    centroid = Vector3.Transform(centroid, transform.Value);
                    normal = Vector3.Normalize(Vector3.TransformNormal(normal, transform.Value));
                }

                Vector3 toCam = cam.CameraPos - centroid;
                bool isFront = Vector3.Dot(normal, toCam) > 0.0f;
                float depth = Vector3.Dot(centroid - cam.CameraPos, viewDir);

                if (cam.Project(v0, out Point p0, out _) &&
                    cam.Project(v1, out Point p1, out _) &&
                    cam.Project(v2, out Point p2, out _) &&
                    cam.Project(v3, out Point p3, out _))
                {
                    float dotL = Math.Max(0.0f, Vector3.Dot(isFront ? normal : -normal, lightDir));
                    float shade = isFront ? (0.75f + 0.35f * dotL) : (0.60f + 0.25f * dotL);

                    byte r = (byte)Math.Clamp((int)(baseColor.R * shade), 0, 255);
                    byte g = (byte)Math.Clamp((int)(baseColor.G * shade), 0, 255);
                    byte b = (byte)Math.Clamp((int)(baseColor.B * shade), 0, 255);
                    var brush = PaletteBrush(Color.FromArgb(baseColor.A, r, g, b));

                    var facet = new RenderFacet
                    {
                        ScreenPoints = new[] { p0, p1, p2, p3 },
                        Centroid = centroid,
                        Normal = normal,
                        Depth = depth,
                        IsFrontFacing = isFront,
                        FillBrush = brush,
                        EdgePen = edgePen,
                        IsValid = true
                    };

                    if (isFront) frontFacets.Add(facet);
                    else backFacets.Add(facet);
                }
            }
        }

        private void AddCylinderFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            float radius,
            float zBottom,
            float zTop,
            Color baseColor,
            IPen? edgePen = null,
            bool includeTopCap = true,
            bool includeBottomCap = true,
            int segments = 28,
            Matrix4x4? transform = null)
        {
            Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
            Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

            // 1. Longitudinal Quad Strips
            for (int i = 0; i < segments; i++)
            {
                double a1 = (2.0 * Math.PI * i) / segments;
                double a2 = (2.0 * Math.PI * (i + 1)) / segments;
                double aMid = (a1 + a2) * 0.5;

                float c1 = (float)Math.Cos(a1);
                float s1 = (float)Math.Sin(a1);
                float c2 = (float)Math.Cos(a2);
                float s2 = (float)Math.Sin(a2);
                float cMid = (float)Math.Cos(aMid);
                float sMid = (float)Math.Sin(aMid);

                var v0 = new Vector3(radius * c1, radius * s1, zBottom);
                var v1 = new Vector3(radius * c2, radius * s2, zBottom);
                var v2 = new Vector3(radius * c2, radius * s2, zTop);
                var v3 = new Vector3(radius * c1, radius * s1, zTop);

                var centroid = new Vector3(radius * cMid, radius * sMid, (zBottom + zTop) * 0.5f);
                var normal = new Vector3(cMid, sMid, 0.0f);

                if (transform.HasValue)
                {
                    v0 = Vector3.Transform(v0, transform.Value);
                    v1 = Vector3.Transform(v1, transform.Value);
                    v2 = Vector3.Transform(v2, transform.Value);
                    v3 = Vector3.Transform(v3, transform.Value);
                    centroid = Vector3.Transform(centroid, transform.Value);
                    normal = Vector3.Normalize(Vector3.TransformNormal(normal, transform.Value));
                }

                Vector3 toCam = cam.CameraPos - centroid;
                bool isFront = Vector3.Dot(normal, toCam) > 0.0f;
                float depth = Vector3.Dot(centroid - cam.CameraPos, viewDir);

                if (cam.Project(v0, out Point p0, out _) &&
                    cam.Project(v1, out Point p1, out _) &&
                    cam.Project(v2, out Point p2, out _) &&
                    cam.Project(v3, out Point p3, out _))
                {
                    float dotL = Math.Max(0.0f, Vector3.Dot(isFront ? normal : -normal, lightDir));
                    float shade = isFront ? (0.75f + 0.35f * dotL) : (0.60f + 0.25f * dotL);

                    byte r = (byte)Math.Clamp((int)(baseColor.R * shade), 0, 255);
                    byte g = (byte)Math.Clamp((int)(baseColor.G * shade), 0, 255);
                    byte b = (byte)Math.Clamp((int)(baseColor.B * shade), 0, 255);
                    var brush = PaletteBrush(Color.FromArgb(baseColor.A, r, g, b));

                    var facet = new RenderFacet
                    {
                        ScreenPoints = new[] { p0, p1, p2, p3 },
                        Centroid = centroid,
                        Normal = normal,
                        Depth = depth,
                        IsFrontFacing = isFront,
                        FillBrush = brush,
                        EdgePen = edgePen,
                        IsValid = true
                    };

                    if (isFront) frontFacets.Add(facet);
                    else backFacets.Add(facet);
                }
            }

            // 2. Circular Top Endcap
            if (includeTopCap)
            {
                var topCenter = new Vector3(0, 0, zTop);
                var topNormal = Vector3.UnitZ;
                if (transform.HasValue)
                {
                    topCenter = Vector3.Transform(topCenter, transform.Value);
                    topNormal = Vector3.Normalize(Vector3.TransformNormal(topNormal, transform.Value));
                }
                bool isFront = Vector3.Dot(topNormal, cam.CameraPos - topCenter) > 0.0f;
                float depth = Vector3.Dot(topCenter - cam.CameraPos, viewDir);

                var pts = new Point[segments];
                bool allProjected = true;
                for (int i = 0; i < segments; i++)
                {
                    double ang = (2.0 * Math.PI * i) / segments;
                    var v = new Vector3(radius * (float)Math.Cos(ang), radius * (float)Math.Sin(ang), zTop);
                    if (transform.HasValue) v = Vector3.Transform(v, transform.Value);
                    if (!cam.Project(v, out pts[i], out _))
                    {
                        allProjected = false;
                        break;
                    }
                }

                if (allProjected)
                {
                    float dotL = Math.Max(0.0f, Vector3.Dot(topNormal, lightDir));
                    float shade = isFront ? (0.85f + 0.25f * dotL) : 0.70f;
                    byte r = (byte)Math.Clamp((int)(baseColor.R * shade), 0, 255);
                    byte g = (byte)Math.Clamp((int)(baseColor.G * shade), 0, 255);
                    byte b = (byte)Math.Clamp((int)(baseColor.B * shade), 0, 255);
                    var brush = PaletteBrush(Color.FromArgb(baseColor.A, r, g, b));

                    var facet = new RenderFacet
                    {
                        ScreenPoints = pts,
                        Centroid = topCenter,
                        Normal = topNormal,
                        Depth = depth,
                        IsFrontFacing = isFront,
                        FillBrush = brush,
                        EdgePen = edgePen,
                        IsValid = true
                    };

                    if (isFront) frontFacets.Add(facet);
                    else backFacets.Add(facet);
                }
            }

            // 3. Circular Bottom Endcap
            if (includeBottomCap)
            {
                var botCenter = new Vector3(0, 0, zBottom);
                var botNormal = -Vector3.UnitZ;
                if (transform.HasValue)
                {
                    botCenter = Vector3.Transform(botCenter, transform.Value);
                    botNormal = Vector3.Normalize(Vector3.TransformNormal(botNormal, transform.Value));
                }
                bool isFront = Vector3.Dot(botNormal, cam.CameraPos - botCenter) > 0.0f;
                float depth = Vector3.Dot(botCenter - cam.CameraPos, viewDir);

                var pts = new Point[segments];
                bool allProjected = true;
                for (int i = 0; i < segments; i++)
                {
                    double ang = (2.0 * Math.PI * i) / segments;
                    var v = new Vector3(radius * (float)Math.Cos(ang), radius * (float)Math.Sin(ang), zBottom);
                    if (transform.HasValue) v = Vector3.Transform(v, transform.Value);
                    if (!cam.Project(v, out pts[i], out _))
                    {
                        allProjected = false;
                        break;
                    }
                }

                if (allProjected)
                {
                    float dotL = Math.Max(0.0f, Vector3.Dot(botNormal, lightDir));
                    float shade = isFront ? (0.80f + 0.20f * dotL) : 0.65f;
                    byte r = (byte)Math.Clamp((int)(baseColor.R * shade), 0, 255);
                    byte g = (byte)Math.Clamp((int)(baseColor.G * shade), 0, 255);
                    byte b = (byte)Math.Clamp((int)(baseColor.B * shade), 0, 255);
                    var brush = PaletteBrush(Color.FromArgb(baseColor.A, r, g, b));

                    var facet = new RenderFacet
                    {
                        ScreenPoints = pts,
                        Centroid = botCenter,
                        Normal = botNormal,
                        Depth = depth,
                        IsFrontFacing = isFront,
                        FillBrush = brush,
                        EdgePen = edgePen,
                        IsValid = true
                    };

                    if (isFront) frontFacets.Add(facet);
                    else backFacets.Add(facet);
                }
            }
        }

        private void AddBoxFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            float minX, float maxX,
            float minY, float maxY,
            float minZ, float maxZ,
            Color baseColor,
            IPen? edgePen = null, Matrix4x4? transform = null)
        {
            Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
            Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

            (Vector3[] corners, Vector3 normal)[] faces = new[]
            {
                // Top face (+Z)
                (new[] { new Vector3(minX, minY, maxZ), new Vector3(maxX, minY, maxZ), new Vector3(maxX, maxY, maxZ), new Vector3(minX, maxY, maxZ) }, Vector3.UnitZ),
                // Bottom face (-Z)
                (new[] { new Vector3(minX, maxY, minZ), new Vector3(maxX, maxY, minZ), new Vector3(maxX, minY, minZ), new Vector3(minX, minY, minZ) }, -Vector3.UnitZ),
                // Front face (+Y)
                (new[] { new Vector3(minX, maxY, minZ), new Vector3(maxX, maxY, minZ), new Vector3(maxX, maxY, maxZ), new Vector3(minX, maxY, maxZ) }, Vector3.UnitY),
                // Back face (-Y)
                (new[] { new Vector3(maxX, minY, minZ), new Vector3(minX, minY, minZ), new Vector3(minX, minY, maxZ), new Vector3(maxX, minY, maxZ) }, -Vector3.UnitY),
                // Right face (+X)
                (new[] { new Vector3(maxX, minY, minZ), new Vector3(maxX, maxY, minZ), new Vector3(maxX, maxY, maxZ), new Vector3(maxX, minY, maxZ) }, Vector3.UnitX),
                // Left face (-X)
                (new[] { new Vector3(minX, maxY, minZ), new Vector3(minX, minY, minZ), new Vector3(minX, minY, maxZ), new Vector3(minX, maxY, maxZ) }, -Vector3.UnitX),
            };

            foreach (var (localCorners, localNormal) in faces)
            {
                var corners = transform.HasValue ? localCorners.Select(v => Vector3.Transform(v,transform.Value)).ToArray() : localCorners;
                var normal = transform.HasValue ? Vector3.Normalize(Vector3.TransformNormal(localNormal,transform.Value)) : localNormal;
                Vector3 centroid = (corners[0] + corners[1] + corners[2] + corners[3]) * 0.25f;
                Vector3 toCam = cam.CameraPos - centroid;
                bool isFront = Vector3.Dot(normal, toCam) > 0.0f;
                float depth = Vector3.Dot(centroid - cam.CameraPos, viewDir);

                var pts = new Point[4];
                bool allProjected = true;
                for (int i = 0; i < 4; i++)
                {
                    if (!cam.Project(corners[i], out pts[i], out _))
                    {
                        allProjected = false;
                        break;
                    }
                }

                if (allProjected)
                {
                    float dotL = Math.Max(0.0f, Vector3.Dot(isFront ? normal : -normal, lightDir));
                    float shade = isFront ? (0.75f + 0.35f * dotL) : (0.60f + 0.25f * dotL);
                    byte r = (byte)Math.Clamp((int)(baseColor.R * shade), 0, 255);
                    byte g = (byte)Math.Clamp((int)(baseColor.G * shade), 0, 255);
                    byte b = (byte)Math.Clamp((int)(baseColor.B * shade), 0, 255);
                    var brush = PaletteBrush(Color.FromArgb(baseColor.A, r, g, b));

                    var facet = new RenderFacet
                    {
                        ScreenPoints = pts,
                        Centroid = centroid,
                        Normal = normal,
                        Depth = depth,
                        IsFrontFacing = isFront,
                        FillBrush = brush,
                        EdgePen = edgePen,
                        IsValid = true
                    };

                    if (isFront) frontFacets.Add(facet);
                    else backFacets.Add(facet);
                }
            }
        }

        private void DrawBoxWireframe(
            DrawingContext context,
            CameraProjection cam,
            float minX, float maxX,
            float minY, float maxY,
            float minZ, float maxZ,
            Pen pen,
            Matrix4x4? transform = null)
        {
            Vector3[] v = new[]
            {
                new Vector3(minX, minY, minZ), // 0
                new Vector3(maxX, minY, minZ), // 1
                new Vector3(maxX, maxY, minZ), // 2
                new Vector3(minX, maxY, minZ), // 3
                new Vector3(minX, minY, maxZ), // 4
                new Vector3(maxX, minY, maxZ), // 5
                new Vector3(maxX, maxY, maxZ), // 6
                new Vector3(minX, maxY, maxZ)  // 7
            };

            if (transform.HasValue)
            {
                for (int i = 0; i < v.Length; i++)
                {
                    v[i] = Vector3.Transform(v[i], transform.Value);
                }
            }

            (int, int)[] edges = new[]
            {
                (0, 1), (1, 2), (2, 3), (3, 0), // bottom
                (4, 5), (5, 6), (6, 7), (7, 4), // top
                (0, 4), (1, 5), (2, 6), (3, 7)  // verticals
            };

            foreach (var (i1, i2) in edges)
            {
                if (cam.ProjectSegment(v[i1], v[i2], out Point p1, out Point p2))
                {
                    context.DrawLine(pen, p1, p2);
                }
            }
        }

        #region Custom Environment Objects (Stage 5)

        internal static bool HasEnabledCustomObjects(MainViewModel? vm)
            => vm?.EnvironmentCustomObjects != null && vm.EnvironmentCustomObjects.Any(o => o != null && o.IsEnabled);

        /// <summary>
        /// Single shared local-to-world matrix helper matching Stage 3/4 canonical transform:
        /// intrinsic Euler Z-Y-X rotation R = Rz(RotZDeg) * Ry(RotYDeg) * Rx(RotXDeg), then translation (XMm, YMm, ZMm).
        /// </summary>
        internal static Matrix4x4 BuildCustomObjectTransformMatrix(EnvironmentCustomObject obj)
        {
            var r = EnvironmentObjectGeometry.Mat3.FromIntrinsicZYXDeg(obj.RotXDeg, obj.RotYDeg, obj.RotZDeg);
            return new Matrix4x4(
                (float)r.M00, (float)r.M10, (float)r.M20, 0.0f,
                (float)r.M01, (float)r.M11, (float)r.M21, 0.0f,
                (float)r.M02, (float)r.M12, (float)r.M22, 0.0f,
                (float)obj.XMm, (float)obj.YMm, (float)obj.ZMm, 1.0f);
        }

        internal static bool HasRenderableShape(EnvironmentCustomObject? obj, out string normalizedShape)
        {
            normalizedShape = string.Empty;
            if (obj == null) return false;
            if (!double.IsFinite(obj.XMm) || !double.IsFinite(obj.YMm) || !double.IsFinite(obj.ZMm) ||
                !double.IsFinite(obj.RotXDeg) || !double.IsFinite(obj.RotYDeg) || !double.IsFinite(obj.RotZDeg) ||
                !double.IsFinite(obj.StartPhiDeg) || !double.IsFinite(obj.DeltaPhiDeg) ||
                obj.DeltaPhiDeg <= 0.0 || obj.DeltaPhiDeg > 360.0)
            {
                return false;
            }

            normalizedShape = EnvironmentObjectShapes.Normalize(obj.Shape);
            switch (normalizedShape)
            {
                case EnvironmentObjectShapes.Cylinder:
                    return double.IsFinite(obj.RadiusMm) && obj.RadiusMm > 0.0 &&
                           double.IsFinite(obj.HeightMm) && obj.HeightMm > 0.0;
                case EnvironmentObjectShapes.Tube:
                    return double.IsFinite(obj.InnerRadiusMm) && obj.InnerRadiusMm >= 0.0 &&
                           double.IsFinite(obj.OuterRadiusMm) && obj.OuterRadiusMm > obj.InnerRadiusMm &&
                           double.IsFinite(obj.HeightMm) && obj.HeightMm > 0.0;
                case EnvironmentObjectShapes.Cone:
                    return double.IsFinite(obj.InnerRadiusBottomMm) && obj.InnerRadiusBottomMm >= 0.0 &&
                           double.IsFinite(obj.OuterRadiusBottomMm) && obj.OuterRadiusBottomMm >= 0.0 &&
                           double.IsFinite(obj.InnerRadiusTopMm) && obj.InnerRadiusTopMm >= 0.0 &&
                           double.IsFinite(obj.OuterRadiusTopMm) && obj.OuterRadiusTopMm >= 0.0 &&
                           double.IsFinite(obj.HeightMm) && obj.HeightMm > 0.0 &&
                           (obj.OuterRadiusBottomMm > 0.0 || obj.OuterRadiusTopMm > 0.0) &&
                           (obj.OuterRadiusBottomMm == 0.0 ? obj.InnerRadiusBottomMm == 0.0 : obj.InnerRadiusBottomMm < obj.OuterRadiusBottomMm) &&
                           (obj.OuterRadiusTopMm == 0.0 ? obj.InnerRadiusTopMm == 0.0 : obj.InnerRadiusTopMm < obj.OuterRadiusTopMm);
                case EnvironmentObjectShapes.Sphere:
                    var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                    return double.IsFinite(sIn) && sIn >= 0.0 && double.IsFinite(sOut) && sOut > sIn;
                case EnvironmentObjectShapes.Box:
                    return double.IsFinite(obj.SizeXMm) && obj.SizeXMm > 0.0 &&
                           double.IsFinite(obj.SizeYMm) && obj.SizeYMm > 0.0 &&
                           double.IsFinite(obj.SizeZMm) && obj.SizeZMm > 0.0;
                case EnvironmentObjectShapes.HollowBox:
                    double minHalf = 0.5 * Math.Min(obj.OuterSizeXMm, Math.Min(obj.OuterSizeYMm, obj.OuterSizeZMm));
                    return double.IsFinite(obj.OuterSizeXMm) && obj.OuterSizeXMm > 0.0 &&
                           double.IsFinite(obj.OuterSizeYMm) && obj.OuterSizeYMm > 0.0 &&
                           double.IsFinite(obj.OuterSizeZMm) && obj.OuterSizeZMm > 0.0 &&
                           double.IsFinite(obj.WallThicknessMm) && obj.WallThicknessMm > 0.0 &&
                           obj.WallThicknessMm < minHalf &&
                           EnvironmentObjectOpenEnds.IsKnown(obj.OpenEnds);
                default:
                    return false;
            }
        }

        private static (double MinP, double MaxP) ComputePhiArcProjectionRange(double ax, double ay, double startPhiDeg, double deltaPhiDeg)
        {
            double rho = Math.Sqrt(ax * ax + ay * ay);
            if (rho <= 1e-12) return (0.0, 0.0);
            if (deltaPhiDeg >= 360.0 - 1e-6) return (-rho, rho);

            const double DegToRad = Math.PI / 180.0;
            const double TwoPi = 2.0 * Math.PI;
            double s = startPhiDeg * DegToRad;
            double d = deltaPhiDeg * DegToRad;
            double e = s + d;

            double Eval(double phi) => ax * Math.Cos(phi) + ay * Math.Sin(phi);
            double minVal = Math.Min(Eval(s), Eval(e));
            double maxVal = Math.Max(Eval(s), Eval(e));

            void CheckCritical(double phiCrit)
            {
                double k = Math.Ceiling((s - phiCrit) / TwoPi);
                double cand = phiCrit + k * TwoPi;
                if (cand >= s - 1e-12 && cand <= e + 1e-12)
                {
                    double v = Eval(cand);
                    if (v < minVal) minVal = v;
                    if (v > maxVal) maxVal = v;
                }
            }

            double phiPos = Math.Atan2(ay, ax);
            CheckCritical(phiPos);
            CheckCritical(phiPos + Math.PI);
            return (minVal, maxVal);
        }

        private static (double MinV, double MaxV) ComputeAnnularDiskAxisRange(
            double ax, double ay, double rIn, double rOut, double startPhiDeg, double deltaPhiDeg)
        {
            var (minP, maxP) = ComputePhiArcProjectionRange(ax, ay, startPhiDeg, deltaPhiDeg);
            double v0 = rIn * minP;
            double v1 = rIn * maxP;
            double v2 = rOut * minP;
            double v3 = rOut * maxP;
            return (Math.Min(Math.Min(v0, v1), Math.Min(v2, v3)),
                    Math.Max(Math.Max(v0, v1), Math.Max(v2, v3)));
        }

        private static (double MinV, double MaxV) ComputeConicalSectorAxisRange(
            double ax, double ay, double az,
            double rInBot, double rOutBot, double rInTop, double rOutTop,
            double halfH, double startPhiDeg, double deltaPhiDeg)
        {
            var (bMin, bMax) = ComputeAnnularDiskAxisRange(ax, ay, rInBot, rOutBot, startPhiDeg, deltaPhiDeg);
            var (tMin, tMax) = ComputeAnnularDiskAxisRange(ax, ay, rInTop, rOutTop, startPhiDeg, deltaPhiDeg);
            double zBotOff = -halfH * az;
            double zTopOff = +halfH * az;
            return (Math.Min(bMin + zBotOff, tMin + zTopOff),
                    Math.Max(bMax + zBotOff, tMax + zTopOff));
        }

        private static (double MinV, double MaxV) ComputeSphereSectorAxisRange(
            double ax, double ay, double az,
            double rIn, double rOut, double startPhiDeg, double deltaPhiDeg)
        {
            if (deltaPhiDeg >= 360.0 - 1e-6)
                return (-rOut, rOut);

            var (minP, maxP) = ComputePhiArcProjectionRange(ax, ay, startPhiDeg, deltaPhiDeg);
            double absAz = Math.Abs(az);
            double qMax = maxP >= 0.0 ? Math.Sqrt(maxP * maxP + az * az) : absAz;
            double qMin = minP <= 0.0 ? -Math.Sqrt(minP * minP + az * az) : -absAz;
            double v0 = rIn * qMin;
            double v1 = rIn * qMax;
            double v2 = rOut * qMin;
            double v3 = rOut * qMax;
            return (Math.Min(Math.Min(v0, v1), Math.Min(v2, v3)),
                    Math.Max(Math.Max(v0, v1), Math.Max(v2, v3)));
        }

        internal static bool TryComputeCustomObjectWorldAabb(EnvironmentCustomObject? obj, out Vector3 min, out Vector3 max)
        {
            min = Vector3.Zero;
            max = Vector3.Zero;
            if (!HasRenderableShape(obj, out string shape)) return false;

            var r = EnvironmentObjectGeometry.Mat3.FromIntrinsicZYXDeg(obj!.RotXDeg, obj.RotYDeg, obj.RotZDeg);

            (double MinV, double MaxV) AxisRange(double ax, double ay, double az)
            {
                switch (shape)
                {
                    case EnvironmentObjectShapes.Cylinder:
                        return ComputeConicalSectorAxisRange(ax, ay, az,
                            0.0, obj.RadiusMm, 0.0, obj.RadiusMm,
                            0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                    case EnvironmentObjectShapes.Tube:
                        return ComputeConicalSectorAxisRange(ax, ay, az,
                            obj.InnerRadiusMm, obj.OuterRadiusMm, obj.InnerRadiusMm, obj.OuterRadiusMm,
                            0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                    case EnvironmentObjectShapes.Cone:
                        return ComputeConicalSectorAxisRange(ax, ay, az,
                            obj.InnerRadiusBottomMm, obj.OuterRadiusBottomMm,
                            obj.InnerRadiusTopMm, obj.OuterRadiusTopMm,
                            0.5 * obj.HeightMm, obj.StartPhiDeg, obj.DeltaPhiDeg);
                    case EnvironmentObjectShapes.Sphere:
                        var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                        return ComputeSphereSectorAxisRange(ax, ay, az, sIn, sOut, obj.StartPhiDeg, obj.DeltaPhiDeg);
                    case EnvironmentObjectShapes.Box:
                    {
                        double delta = 0.5 * (Math.Abs(ax) * obj.SizeXMm + Math.Abs(ay) * obj.SizeYMm + Math.Abs(az) * obj.SizeZMm);
                        return (-delta, delta);
                    }
                    case EnvironmentObjectShapes.HollowBox:
                    {
                        double delta = 0.5 * (Math.Abs(ax) * obj.OuterSizeXMm + Math.Abs(ay) * obj.OuterSizeYMm + Math.Abs(az) * obj.OuterSizeZMm);
                        return (-delta, delta);
                    }
                    default:
                        return (0.0, 0.0);
                }
            }

            var (rxMin, rxMax) = AxisRange(r.M00, r.M01, r.M02);
            var (ryMin, ryMax) = AxisRange(r.M10, r.M11, r.M12);
            var (rzMin, rzMax) = AxisRange(r.M20, r.M21, r.M22);

            min = new Vector3((float)(obj.XMm + rxMin), (float)(obj.YMm + ryMin), (float)(obj.ZMm + rzMin));
            max = new Vector3((float)(obj.XMm + rxMax), (float)(obj.YMm + ryMax), (float)(obj.ZMm + rzMax));
            return true;
        }

        internal static Color ResolveCustomObjectBaseColor(EnvironmentCustomObject obj)
        {
            if (!string.IsNullOrWhiteSpace(obj.ColorHex) && Color.TryParse(obj.ColorHex.Trim(), out Color parsed))
            {
                return parsed;
            }

            string mat = (obj.MaterialId ?? string.Empty).ToUpperInvariant();
            if (mat.Contains("CU") || mat.Contains("COPPER")) return Color.Parse("#D97706");
            if (mat.Contains("SN") || mat.Contains("TIN")) return Color.Parse("#CBD5E1");
            if (mat.Contains("PB") || mat.Contains("LEAD") || mat.Contains("BI")) return Color.Parse("#475569");
            if (mat.Contains("W") || mat.Contains("TUNGSTEN")) return Color.Parse("#52525B");
            if (mat.Contains("AL") || mat.Contains("ALUMIN")) return Color.Parse("#94A3B8");
            if (mat.Contains("STEEL") || mat.Contains("FE") || mat.Contains("IRON")) return Color.Parse("#64748B");
            if (mat.Contains("AU") || mat.Contains("GOLD") || mat.Contains("BRASS")) return Color.Parse("#CA8A04");
            if (mat.Contains("POLY") || mat.Contains("PLEXI") || mat.Contains("ACRYL") || mat.Contains("TEFLON") ||
                mat.Contains("WATER") || mat.Contains("MYLAR") || mat.Contains("KAPTON"))
                return Color.Parse("#38BDF8");
            if (mat.Contains("CONCRETE")) return Color.Parse("#78716C");
            return Color.Parse("#64748B");
        }

        private void EmitFacetPolygon(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            Vector3 viewDir,
            Vector3 lightDir,
            Vector3[] localVertices,
            Vector3 localCentroid,
            Vector3 localNormal,
            Color baseColor,
            IPen? edgePen,
            Matrix4x4 transform,
            float frontAmbient = 0.75f,
            float frontDiffuse = 0.35f)
        {
            var pts = new Point[localVertices.Length];
            for (int i = 0; i < localVertices.Length; i++)
            {
                var wp = Vector3.Transform(localVertices[i], transform);
                if (!cam.Project(wp, out pts[i], out _))
                    return;
            }

            Vector3 worldCentroid = Vector3.Transform(localCentroid, transform);
            Vector3 worldNormal = Vector3.Normalize(Vector3.TransformNormal(localNormal, transform));
            bool isFront = Vector3.Dot(worldNormal, cam.CameraPos - worldCentroid) > 0.0f;
            float depth = Vector3.Dot(worldCentroid - cam.CameraPos, viewDir);

            float dotL = Math.Max(0.0f, Vector3.Dot(isFront ? worldNormal : -worldNormal, lightDir));
            float shade = isFront ? (frontAmbient + frontDiffuse * dotL) : (0.60f + 0.25f * dotL);
            byte r = (byte)Math.Clamp((int)(baseColor.R * shade), 0, 255);
            byte g = (byte)Math.Clamp((int)(baseColor.G * shade), 0, 255);
            byte b = (byte)Math.Clamp((int)(baseColor.B * shade), 0, 255);

            var facet = new RenderFacet
            {
                ScreenPoints = pts,
                Centroid = worldCentroid,
                Normal = worldNormal,
                Depth = depth,
                IsFrontFacing = isFront,
                FillBrush = PaletteBrush(Color.FromArgb(baseColor.A, r, g, b)),
                EdgePen = edgePen,
                IsValid = true
            };

            if (isFront) frontFacets.Add(facet);
            else backFacets.Add(facet);
        }

        private void AddCustomEnvironmentObjectsFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            MainViewModel vm)
        {
            foreach (var obj in vm.EnvironmentCustomObjects)
            {
                if (obj == null || !obj.IsEnabled || !HasRenderableShape(obj, out string shape)) continue;

                Matrix4x4 transform = BuildCustomObjectTransformMatrix(obj);
                Color raw = ResolveCustomObjectBaseColor(obj);
                byte fillAlpha = raw.A < 255 ? raw.A : (byte)85;
                Color fillColor = Color.FromArgb(fillAlpha, raw.R, raw.G, raw.B);

                switch (shape)
                {
                    case EnvironmentObjectShapes.Cylinder:
                        AddConicalShellFacets(backFacets, frontFacets, cam,
                            0.0f, (float)obj.RadiusMm, 0.0f, (float)obj.RadiusMm,
                            -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                            obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                        break;

                    case EnvironmentObjectShapes.Tube:
                        AddConicalShellFacets(backFacets, frontFacets, cam,
                            (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                            (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                            -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                            obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                        break;

                    case EnvironmentObjectShapes.Cone:
                        AddConicalShellFacets(backFacets, frontFacets, cam,
                            (float)obj.InnerRadiusBottomMm, (float)obj.OuterRadiusBottomMm,
                            (float)obj.InnerRadiusTopMm, (float)obj.OuterRadiusTopMm,
                            -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                            obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                        break;

                    case EnvironmentObjectShapes.Sphere:
                        var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                        AddSphereShellFacets(backFacets, frontFacets, cam,
                            (float)sIn, (float)sOut, obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                        break;

                    case EnvironmentObjectShapes.Box:
                    {
                        float hx = (float)(0.5 * obj.SizeXMm);
                        float hy = (float)(0.5 * obj.SizeYMm);
                        float hz = (float)(0.5 * obj.SizeZMm);
                        AddBoxFacets(backFacets, frontFacets, cam, -hx, hx, -hy, hy, -hz, hz, fillColor, null, transform);
                        break;
                    }

                    case EnvironmentObjectShapes.HollowBox:
                        AddHollowBoxFacets(backFacets, frontFacets, cam, obj, fillColor, transform);
                        break;
                }
            }
        }

        private void AddConicalShellFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            float rInBot, float rOutBot,
            float rInTop, float rOutTop,
            float zBot, float zTop,
            double startPhiDeg, double deltaPhiDeg,
            Color baseColor,
            Matrix4x4 transform)
        {
            Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
            Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

            bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
            int segments = isFullPhi ? 32 : Math.Max(4, (int)Math.Ceiling(32.0 * deltaPhiDeg / 360.0));
            const double DegToRad = Math.PI / 180.0;
            double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
            double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

            float dz = zTop - zBot;
            float drOut = rOutTop - rOutBot;
            float slantOut = MathF.Sqrt(drOut * drOut + dz * dz);
            float nOutR = slantOut > 1e-4f ? dz / slantOut : 1.0f;
            float nOutZ = slantOut > 1e-4f ? -drOut / slantOut : 0.0f;

            float drIn = rInTop - rInBot;
            float slantIn = MathF.Sqrt(drIn * drIn + dz * dz);
            float nInR = slantIn > 1e-4f ? -dz / slantIn : -1.0f;
            float nInZ = slantIn > 1e-4f ? drIn / slantIn : 0.0f;

            Color innerColor = Color.FromArgb((byte)Math.Max(28, baseColor.A * 2 / 3), baseColor.R, baseColor.G, baseColor.B);

            for (int i = 0; i < segments; i++)
            {
                double a1 = sPhi + (dPhi * i) / segments;
                double a2 = sPhi + (dPhi * (i + 1)) / segments;
                double aMid = 0.5 * (a1 + a2);
                float c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
                float c2 = (float)Math.Cos(a2), s2 = (float)Math.Sin(a2);
                float cMid = (float)Math.Cos(aMid), sMid = (float)Math.Sin(aMid);

                // 1. Outer lateral strip
                if (rOutBot > 1e-4f && rOutTop > 1e-4f)
                {
                    var verts = new[]
                    {
                        new Vector3(rOutBot * c1, rOutBot * s1, zBot),
                        new Vector3(rOutBot * c2, rOutBot * s2, zBot),
                        new Vector3(rOutTop * c2, rOutTop * s2, zTop),
                        new Vector3(rOutTop * c1, rOutTop * s1, zTop)
                    };
                    var centroid = new Vector3(0.5f * (rOutBot + rOutTop) * cMid, 0.5f * (rOutBot + rOutTop) * sMid, 0.5f * (zBot + zTop));
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid,
                        new Vector3(cMid * nOutR, sMid * nOutR, nOutZ), baseColor, null, transform);
                }
                else if (rOutBot > 1e-4f)
                {
                    var verts = new[]
                    {
                        new Vector3(rOutBot * c1, rOutBot * s1, zBot),
                        new Vector3(rOutBot * c2, rOutBot * s2, zBot),
                        new Vector3(0.0f, 0.0f, zTop)
                    };
                    var centroid = new Vector3((2.0f / 3.0f) * rOutBot * cMid, (2.0f / 3.0f) * rOutBot * sMid, zBot + dz / 3.0f);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid,
                        new Vector3(cMid * nOutR, sMid * nOutR, nOutZ), baseColor, null, transform);
                }
                else if (rOutTop > 1e-4f)
                {
                    var verts = new[]
                    {
                        new Vector3(0.0f, 0.0f, zBot),
                        new Vector3(rOutTop * c2, rOutTop * s2, zTop),
                        new Vector3(rOutTop * c1, rOutTop * s1, zTop)
                    };
                    var centroid = new Vector3((2.0f / 3.0f) * rOutTop * cMid, (2.0f / 3.0f) * rOutTop * sMid, zBot + (2.0f * dz) / 3.0f);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid,
                        new Vector3(cMid * nOutR, sMid * nOutR, nOutZ), baseColor, null, transform);
                }

                // 2. Inner cavity wall (pointing inward)
                if (rInBot > 1e-4f && rInTop > 1e-4f)
                {
                    var verts = new[]
                    {
                        new Vector3(rInBot * c2, rInBot * s2, zBot),
                        new Vector3(rInBot * c1, rInBot * s1, zBot),
                        new Vector3(rInTop * c1, rInTop * s1, zTop),
                        new Vector3(rInTop * c2, rInTop * s2, zTop)
                    };
                    var centroid = new Vector3(0.5f * (rInBot + rInTop) * cMid, 0.5f * (rInBot + rInTop) * sMid, 0.5f * (zBot + zTop));
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid,
                        new Vector3(cMid * nInR, sMid * nInR, nInZ), innerColor, null, transform);
                }
                else if (rInBot > 1e-4f)
                {
                    var verts = new[]
                    {
                        new Vector3(rInBot * c2, rInBot * s2, zBot),
                        new Vector3(rInBot * c1, rInBot * s1, zBot),
                        new Vector3(0.0f, 0.0f, zTop)
                    };
                    var centroid = new Vector3((2.0f / 3.0f) * rInBot * cMid, (2.0f / 3.0f) * rInBot * sMid, zBot + dz / 3.0f);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid,
                        new Vector3(cMid * nInR, sMid * nInR, nInZ), innerColor, null, transform);
                }
                else if (rInTop > 1e-4f)
                {
                    var verts = new[]
                    {
                        new Vector3(0.0f, 0.0f, zBot),
                        new Vector3(rInTop * c1, rInTop * s1, zTop),
                        new Vector3(rInTop * c2, rInTop * s2, zTop)
                    };
                    var centroid = new Vector3((2.0f / 3.0f) * rInTop * cMid, (2.0f / 3.0f) * rInTop * sMid, zBot + (2.0f * dz) / 3.0f);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid,
                        new Vector3(cMid * nInR, sMid * nInR, nInZ), innerColor, null, transform);
                }

                // 3. Top and Bottom Annular Caps
                if (rOutTop > rInTop + 1e-4f)
                {
                    Vector3[] topVerts = rInTop > 1e-4f
                        ? new[]
                        {
                            new Vector3(rInTop * c1, rInTop * s1, zTop),
                            new Vector3(rOutTop * c1, rOutTop * s1, zTop),
                            new Vector3(rOutTop * c2, rOutTop * s2, zTop),
                            new Vector3(rInTop * c2, rInTop * s2, zTop)
                        }
                        : new[]
                        {
                            new Vector3(0.0f, 0.0f, zTop),
                            new Vector3(rOutTop * c1, rOutTop * s1, zTop),
                            new Vector3(rOutTop * c2, rOutTop * s2, zTop)
                        };
                    float rTopMid = 0.5f * (rInTop + rOutTop);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, topVerts,
                        new Vector3(rTopMid * cMid, rTopMid * sMid, zTop), Vector3.UnitZ, baseColor, null, transform, 0.85f, 0.25f);
                }

                if (rOutBot > rInBot + 1e-4f)
                {
                    Vector3[] botVerts = rInBot > 1e-4f
                        ? new[]
                        {
                            new Vector3(rInBot * c2, rInBot * s2, zBot),
                            new Vector3(rOutBot * c2, rOutBot * s2, zBot),
                            new Vector3(rOutBot * c1, rOutBot * s1, zBot),
                            new Vector3(rInBot * c1, rInBot * s1, zBot)
                        }
                        : new[]
                        {
                            new Vector3(0.0f, 0.0f, zBot),
                            new Vector3(rOutBot * c2, rOutBot * s2, zBot),
                            new Vector3(rOutBot * c1, rOutBot * s1, zBot)
                        };
                    float rBotMid = 0.5f * (rInBot + rOutBot);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, botVerts,
                        new Vector3(rBotMid * cMid, rBotMid * sMid, zBot), -Vector3.UnitZ, baseColor, null, transform, 0.80f, 0.20f);
                }
            }

            // 4. Sector meridional cut end faces when DeltaPhiDeg < 360
            if (!isFullPhi)
            {
                void EmitSectorWall(double phi, float normalSign)
                {
                    float cp = (float)Math.Cos(phi);
                    float sp = (float)Math.Sin(phi);
                    var rawVerts = new[]
                    {
                        new Vector3(rInBot * cp, rInBot * sp, zBot),
                        new Vector3(rOutBot * cp, rOutBot * sp, zBot),
                        new Vector3(rOutTop * cp, rOutTop * sp, zTop),
                        new Vector3(rInTop * cp, rInTop * sp, zTop)
                    };
                    var unique = new List<Vector3>(4);
                    foreach (var v in rawVerts)
                    {
                        if (unique.Count == 0 || Vector3.DistanceSquared(unique[^1], v) > 1e-6f)
                            unique.Add(v);
                    }
                    if (unique.Count > 2 && Vector3.DistanceSquared(unique[0], unique[^1]) <= 1e-6f)
                        unique.RemoveAt(unique.Count - 1);
                    if (unique.Count < 3) return;

                    Vector3 c = Vector3.Zero;
                    foreach (var v in unique) c += v;
                    c /= unique.Count;
                    Vector3 norm = new Vector3(-sp * normalSign, cp * normalSign, 0.0f);
                    EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, unique.ToArray(), c, norm, baseColor, null, transform);
                }

                EmitSectorWall(sPhi, -1.0f);
                EmitSectorWall(sPhi + dPhi, +1.0f);
            }
        }

        private void AddSphereShellFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            float rIn, float rOut,
            double startPhiDeg, double deltaPhiDeg,
            Color baseColor,
            Matrix4x4 transform)
        {
            Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
            Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

            bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
            int latSteps = 12;
            int lonSteps = isFullPhi ? 24 : Math.Max(4, (int)Math.Ceiling(24.0 * deltaPhiDeg / 360.0));
            const double DegToRad = Math.PI / 180.0;
            double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
            double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

            void AddShell(float radius, bool inwardNormal, Color color)
            {
                for (int i = 0; i < latSteps; i++)
                {
                    double t1 = (Math.PI * i) / latSteps;
                    double t2 = (Math.PI * (i + 1)) / latSteps;
                    double tMid = 0.5 * (t1 + t2);
                    float sin1 = (float)Math.Sin(t1), cos1 = (float)Math.Cos(t1);
                    float sin2 = (float)Math.Sin(t2), cos2 = (float)Math.Cos(t2);
                    float sinM = (float)Math.Sin(tMid), cosM = (float)Math.Cos(tMid);

                    for (int j = 0; j < lonSteps; j++)
                    {
                        double p1 = sPhi + (dPhi * j) / lonSteps;
                        double p2 = sPhi + (dPhi * (j + 1)) / lonSteps;
                        double pMid = 0.5 * (p1 + p2);
                        float c1 = (float)Math.Cos(p1), s1 = (float)Math.Sin(p1);
                        float c2 = (float)Math.Cos(p2), s2 = (float)Math.Sin(p2);
                        float cM = (float)Math.Cos(pMid), sM = (float)Math.Sin(pMid);

                        var nMid = new Vector3(sinM * cM, sinM * sM, cosM);
                        if (inwardNormal) nMid = -nMid;

                        Vector3[] verts = i == 0
                            ? new[]
                            {
                                new Vector3(0.0f, 0.0f, radius),
                                new Vector3(radius * sin2 * c1, radius * sin2 * s1, radius * cos2),
                                new Vector3(radius * sin2 * c2, radius * sin2 * s2, radius * cos2)
                            }
                            : i == latSteps - 1
                                ? new[]
                                {
                                    new Vector3(radius * sin1 * c1, radius * sin1 * s1, radius * cos1),
                                    new Vector3(0.0f, 0.0f, -radius),
                                    new Vector3(radius * sin1 * c2, radius * sin1 * s2, radius * cos1)
                                }
                                : new[]
                                {
                                    new Vector3(radius * sin1 * c1, radius * sin1 * s1, radius * cos1),
                                    new Vector3(radius * sin2 * c1, radius * sin2 * s1, radius * cos2),
                                    new Vector3(radius * sin2 * c2, radius * sin2 * s2, radius * cos2),
                                    new Vector3(radius * sin1 * c2, radius * sin1 * s2, radius * cos1)
                                };

                        Vector3 centroid = Vector3.Zero;
                        foreach (var v in verts) centroid += v;
                        centroid /= verts.Length;

                        EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid, nMid, color, null, transform);
                    }
                }
            }

            AddShell(rOut, false, baseColor);
            if (rIn > 1e-4f)
            {
                Color innerColor = Color.FromArgb((byte)Math.Max(28, baseColor.A * 2 / 3), baseColor.R, baseColor.G, baseColor.B);
                AddShell(rIn, true, innerColor);
            }

            if (!isFullPhi)
            {
                void AddMeridionalCut(double phi, float normalSign)
                {
                    float cp = (float)Math.Cos(phi);
                    float sp = (float)Math.Sin(phi);
                    Vector3 norm = new Vector3(-sp * normalSign, cp * normalSign, 0.0f);
                    for (int i = 0; i < latSteps; i++)
                    {
                        double t1 = (Math.PI * i) / latSteps;
                        double t2 = (Math.PI * (i + 1)) / latSteps;
                        float sin1 = (float)Math.Sin(t1), cos1 = (float)Math.Cos(t1);
                        float sin2 = (float)Math.Sin(t2), cos2 = (float)Math.Cos(t2);
                        Vector3 o1 = new Vector3(rOut * sin1 * cp, rOut * sin1 * sp, rOut * cos1);
                        Vector3 o2 = new Vector3(rOut * sin2 * cp, rOut * sin2 * sp, rOut * cos2);
                        Vector3[] verts = rIn > 1e-4f
                            ? new[]
                            {
                                new Vector3(rIn * sin1 * cp, rIn * sin1 * sp, rIn * cos1),
                                o1, o2,
                                new Vector3(rIn * sin2 * cp, rIn * sin2 * sp, rIn * cos2)
                            }
                            : new[] { Vector3.Zero, o1, o2 };
                        Vector3 centroid = Vector3.Zero;
                        foreach (var v in verts) centroid += v;
                        centroid /= verts.Length;
                        EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir, verts, centroid, norm, baseColor, null, transform);
                    }
                }

                AddMeridionalCut(sPhi, -1.0f);
                AddMeridionalCut(sPhi + dPhi, +1.0f);
            }
        }

        private void AddHollowBoxFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            EnvironmentCustomObject obj,
            Color baseColor,
            Matrix4x4 transform)
        {
            Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
            Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

            float hx = (float)(0.5 * obj.OuterSizeXMm);
            float hy = (float)(0.5 * obj.OuterSizeYMm);
            float hz = (float)(0.5 * obj.OuterSizeZMm);
            float t = (float)obj.WallThicknessMm;
            float ihx = hx - t;
            float ihy = hy - t;
            bool openZ = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.ZEnds;
            float ihz = openZ ? hz : hz - t;

            void EmitQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 norm, Color col)
            {
                Vector3 centroid = 0.25f * (a + b + c + d);
                EmitFacetPolygon(backFacets, frontFacets, cam, viewDir, lightDir,
                    new[] { a, b, c, d }, centroid, norm, col, null, transform);
            }

            // Outer 4 side walls
            EmitQuad(new(-hx, hy, -hz), new(-hx, -hy, -hz), new(-hx, -hy, hz), new(-hx, hy, hz), -Vector3.UnitX, baseColor);
            EmitQuad(new(hx, -hy, -hz), new(hx, hy, -hz), new(hx, hy, hz), new(hx, -hy, hz), Vector3.UnitX, baseColor);
            EmitQuad(new(-hx, -hy, -hz), new(hx, -hy, -hz), new(hx, -hy, hz), new(-hx, -hy, hz), -Vector3.UnitY, baseColor);
            EmitQuad(new(hx, hy, -hz), new(-hx, hy, -hz), new(-hx, hy, hz), new(hx, hy, hz), Vector3.UnitY, baseColor);

            // Inner 4 cavity walls (inward normals)
            Color innerColor = Color.FromArgb((byte)Math.Max(28, baseColor.A * 2 / 3), baseColor.R, baseColor.G, baseColor.B);
            EmitQuad(new(-ihx, -ihy, -ihz), new(-ihx, ihy, -ihz), new(-ihx, ihy, ihz), new(-ihx, -ihy, ihz), Vector3.UnitX, innerColor);
            EmitQuad(new(ihx, ihy, -ihz), new(ihx, -ihy, -ihz), new(ihx, -ihy, ihz), new(ihx, ihy, ihz), -Vector3.UnitX, innerColor);
            EmitQuad(new(ihx, -ihy, -ihz), new(-ihx, -ihy, -ihz), new(-ihx, -ihy, ihz), new(ihx, -ihy, ihz), Vector3.UnitY, innerColor);
            EmitQuad(new(-ihx, ihy, -ihz), new(ihx, ihy, -ihz), new(ihx, ihy, ihz), new(-ihx, ihy, ihz), -Vector3.UnitY, innerColor);

            if (openZ)
            {
                // Top and bottom annular rectangular end frames (z = +/-hz)
                void EmitEndFrame(float zVal, Vector3 norm)
                {
                    EmitQuad(new(-hx, -hy, zVal), new(-ihx, -hy, zVal), new(-ihx, hy, zVal), new(-hx, hy, zVal), norm, baseColor);
                    EmitQuad(new(ihx, -hy, zVal), new(hx, -hy, zVal), new(hx, hy, zVal), new(ihx, hy, zVal), norm, baseColor);
                    EmitQuad(new(-ihx, -hy, zVal), new(ihx, -hy, zVal), new(ihx, -ihy, zVal), new(-ihx, -ihy, zVal), norm, baseColor);
                    EmitQuad(new(-ihx, ihy, zVal), new(ihx, ihy, zVal), new(ihx, hy, zVal), new(-ihx, hy, zVal), norm, baseColor);
                }
                EmitEndFrame(+hz, Vector3.UnitZ);
                EmitEndFrame(-hz, -Vector3.UnitZ);
            }
            else
            {
                // Closed outer Z caps + inner cavity Z caps
                EmitQuad(new(-hx, -hy, hz), new(hx, -hy, hz), new(hx, hy, hz), new(-hx, hy, hz), Vector3.UnitZ, baseColor);
                EmitQuad(new(-hx, hy, -hz), new(hx, hy, -hz), new(hx, -hy, -hz), new(-hx, -hy, -hz), -Vector3.UnitZ, baseColor);
                EmitQuad(new(-ihx, ihy, ihz), new(ihx, ihy, ihz), new(ihx, -ihy, ihz), new(-ihx, -ihy, ihz), -Vector3.UnitZ, innerColor);
                EmitQuad(new(-ihx, -ihy, -ihz), new(ihx, -ihy, -ihz), new(ihx, ihy, -ihz), new(-ihx, ihy, -ihz), Vector3.UnitZ, innerColor);
            }
        }

        private void DrawCustomEnvironmentObjectsWireframes(DrawingContext context, CameraProjection cam, MainViewModel vm)
        {
            foreach (var obj in vm.EnvironmentCustomObjects)
            {
                if (obj == null || !obj.IsEnabled || !HasRenderableShape(obj, out string shape)) continue;

                Matrix4x4 transform = BuildCustomObjectTransformMatrix(obj);
                Color raw = ResolveCustomObjectBaseColor(obj);
                var edgePen = new Pen(PaletteBrush(Color.FromArgb(205, raw.R, raw.G, raw.B)), 1.3);
                var innerPen = new Pen(PaletteBrush(Color.FromArgb(145, raw.R, raw.G, raw.B)), 1.0, dashStyle: DashStyle.Dash);

                switch (shape)
                {
                    case EnvironmentObjectShapes.Cylinder:
                        DrawConicalShellContours(context, cam,
                            0.0f, (float)obj.RadiusMm, 0.0f, (float)obj.RadiusMm,
                            -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                            obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                        break;

                    case EnvironmentObjectShapes.Tube:
                        DrawConicalShellContours(context, cam,
                            (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                            (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                            -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                            obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                        break;

                    case EnvironmentObjectShapes.Cone:
                        DrawConicalShellContours(context, cam,
                            (float)obj.InnerRadiusBottomMm, (float)obj.OuterRadiusBottomMm,
                            (float)obj.InnerRadiusTopMm, (float)obj.OuterRadiusTopMm,
                            -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                            obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                        break;

                    case EnvironmentObjectShapes.Sphere:
                        var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                        DrawSphereShellContours(context, cam, (float)sIn, (float)sOut,
                            obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                        break;

                    case EnvironmentObjectShapes.Box:
                    {
                        float hx = (float)(0.5 * obj.SizeXMm);
                        float hy = (float)(0.5 * obj.SizeYMm);
                        float hz = (float)(0.5 * obj.SizeZMm);
                        DrawBoxWireframe(context, cam, -hx, hx, -hy, hy, -hz, hz, edgePen, transform);
                        break;
                    }

                    case EnvironmentObjectShapes.HollowBox:
                    {
                        float hx = (float)(0.5 * obj.OuterSizeXMm);
                        float hy = (float)(0.5 * obj.OuterSizeYMm);
                        float hz = (float)(0.5 * obj.OuterSizeZMm);
                        float t = (float)obj.WallThicknessMm;
                        bool openZ = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.ZEnds;
                        float ihz = openZ ? hz : hz - t;
                        DrawBoxWireframe(context, cam, -hx, hx, -hy, hy, -hz, hz, edgePen, transform);
                        DrawBoxWireframe(context, cam, -(hx - t), hx - t, -(hy - t), hy - t, -ihz, ihz, openZ ? edgePen : innerPen, transform);
                        break;
                    }
                }
            }
        }

        private void Draw3DArc(
            DrawingContext context,
            CameraProjection cam,
            Vector3 center,
            float radius,
            double startPhiRad,
            double deltaPhiRad,
            Pen pen,
            int segments,
            Matrix4x4 transform)
        {
            if (radius <= 1e-4f) return;
            Vector3? prev = null;
            for (int i = 0; i <= segments; i++)
            {
                double a = startPhiRad + (deltaPhiRad * i) / segments;
                var curr = Vector3.Transform(new Vector3(center.X + radius * (float)Math.Cos(a),
                    center.Y + radius * (float)Math.Sin(a), center.Z), transform);
                if (prev.HasValue && cam.ProjectSegment(prev.Value, curr, out Point p1, out Point p2))
                {
                    context.DrawLine(pen, p1, p2);
                }
                prev = curr;
            }
        }

        private void DrawConicalShellContours(
            DrawingContext context,
            CameraProjection cam,
            float rInBot, float rOutBot,
            float rInTop, float rOutTop,
            float zBot, float zTop,
            double startPhiDeg, double deltaPhiDeg,
            Pen edgePen, Pen innerPen,
            Matrix4x4 transform)
        {
            bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
            int segments = isFullPhi ? 36 : Math.Max(6, (int)Math.Ceiling(36.0 * deltaPhiDeg / 360.0));
            const double DegToRad = Math.PI / 180.0;
            double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
            double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

            Draw3DArc(context, cam, new Vector3(0, 0, zTop), rOutTop, sPhi, dPhi, edgePen, segments, transform);
            Draw3DArc(context, cam, new Vector3(0, 0, zBot), rOutBot, sPhi, dPhi, edgePen, segments, transform);
            Draw3DArc(context, cam, new Vector3(0, 0, zTop), rInTop, sPhi, dPhi, innerPen, segments, transform);
            Draw3DArc(context, cam, new Vector3(0, 0, zBot), rInBot, sPhi, dPhi, innerPen, segments, transform);

            void DrawWorldSeg(Vector3 l1, Vector3 l2, Pen p)
            {
                if (cam.ProjectSegment(Vector3.Transform(l1, transform), Vector3.Transform(l2, transform), out Point p1, out Point p2))
                    context.DrawLine(p, p1, p2);
            }

            if (isFullPhi)
            {
                Vector3 localCam = cam.CameraPos;
                if (Matrix4x4.Invert(transform, out var inv))
                    localCam = Vector3.Transform(cam.CameraPos, inv);
                float distXY = MathF.Sqrt(localCam.X * localCam.X + localCam.Y * localCam.Y);
                if (distXY > 0.001f)
                {
                    float tx = -localCam.Y / distXY;
                    float ty = localCam.X / distXY;
                    DrawWorldSeg(new(-tx * rOutBot, -ty * rOutBot, zBot), new(-tx * rOutTop, -ty * rOutTop, zTop), edgePen);
                    DrawWorldSeg(new(tx * rOutBot, ty * rOutBot, zBot), new(tx * rOutTop, ty * rOutTop, zTop), edgePen);
                }
            }
            else
            {
                void DrawCutBoundary(double phi)
                {
                    float c = (float)Math.Cos(phi);
                    float s = (float)Math.Sin(phi);
                    DrawWorldSeg(new(rOutBot * c, rOutBot * s, zBot), new(rOutTop * c, rOutTop * s, zTop), edgePen);
                    if (rOutTop > rInTop + 1e-4f)
                        DrawWorldSeg(new(rInTop * c, rInTop * s, zTop), new(rOutTop * c, rOutTop * s, zTop), edgePen);
                    if (rOutBot > rInBot + 1e-4f)
                        DrawWorldSeg(new(rInBot * c, rInBot * s, zBot), new(rOutBot * c, rOutBot * s, zBot), edgePen);
                    if (rInBot > 1e-4f || rInTop > 1e-4f)
                        DrawWorldSeg(new(rInBot * c, rInBot * s, zBot), new(rInTop * c, rInTop * s, zTop), innerPen);
                }
                DrawCutBoundary(sPhi);
                DrawCutBoundary(sPhi + dPhi);
            }
        }

        private void DrawSphereShellContours(
            DrawingContext context,
            CameraProjection cam,
            float rIn, float rOut,
            double startPhiDeg, double deltaPhiDeg,
            Pen edgePen, Pen innerPen,
            Matrix4x4 transform)
        {
            bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
            int segments = isFullPhi ? 36 : Math.Max(6, (int)Math.Ceiling(36.0 * deltaPhiDeg / 360.0));
            const double DegToRad = Math.PI / 180.0;
            double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
            double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

            Draw3DArc(context, cam, Vector3.Zero, rOut, sPhi, dPhi, edgePen, segments, transform);

            void DrawMeridianArc(float r, double phi, Pen p)
            {
                if (r <= 1e-4f) return;
                float cp = (float)Math.Cos(phi), sp = (float)Math.Sin(phi);
                Vector3? prev = null;
                for (int i = 0; i <= 18; i++)
                {
                    double t = (Math.PI * i) / 18;
                    float sinT = (float)Math.Sin(t), cosT = (float)Math.Cos(t);
                    var curr = Vector3.Transform(new Vector3(r * sinT * cp, r * sinT * sp, r * cosT), transform);
                    if (prev.HasValue && cam.ProjectSegment(prev.Value, curr, out Point p1, out Point p2))
                        context.DrawLine(p, p1, p2);
                    prev = curr;
                }
            }

            if (isFullPhi)
            {
                Matrix4x4 rx90 = Matrix4x4.CreateRotationX(MathF.PI * 0.5f) * transform;
                Matrix4x4 ry90 = Matrix4x4.CreateRotationY(MathF.PI * 0.5f) * transform;
                Draw3DArc(context, cam, Vector3.Zero, rOut, 0.0, 2.0 * Math.PI, edgePen, 36, rx90);
                Draw3DArc(context, cam, Vector3.Zero, rOut, 0.0, 2.0 * Math.PI, edgePen, 36, ry90);
                if (rIn > 1e-4f)
                {
                    Draw3DArc(context, cam, Vector3.Zero, rIn, 0.0, 2.0 * Math.PI, innerPen, 28, transform);
                    Draw3DArc(context, cam, Vector3.Zero, rIn, 0.0, 2.0 * Math.PI, innerPen, 28, rx90);
                }
            }
            else
            {
                DrawMeridianArc(rOut, sPhi, edgePen);
                DrawMeridianArc(rOut, sPhi + dPhi, edgePen);
                if (rIn > 1e-4f)
                {
                    Draw3DArc(context, cam, Vector3.Zero, rIn, sPhi, dPhi, innerPen, segments, transform);
                    DrawMeridianArc(rIn, sPhi, innerPen);
                    DrawMeridianArc(rIn, sPhi + dPhi, innerPen);
                }
            }
        }

        #endregion

        private readonly record struct Environment3DBounds(
            float RCav,
            float ZCavBot,
            float ZCavTop,
            float TCu,
            float TSn,
            float TPb,
            float VisCu,
            float VisSn,
            float RShieldOuter,
            float ZShieldBot,
            float ZShieldTop,
            float XTableMin,
            float XTableMax,
            float YTableMin,
            float YTableMax,
            float ZTableBot,
            float ZTableTop,
            float DRoom,
            float TWall,
            float ZFloor,
            float ZCeiling,
            float SceneRadiusMm,
            bool HasShieldOverlap);

        private static Environment3DBounds ComputeEnvironment3DBounds(MainViewModel vm)
        {
            var bounds = vm.ComputeEnvironmentGeometryBounds();

            float rCav = (float)Math.Max(5.0, bounds.RequestedCavityRadiusMm);
            float zCavBot = (float)bounds.CavityZBotMm;
            float zCavTop = (float)bounds.CavityZTopMm;

            float tCu = (float)bounds.LinerCuMm;
            float tSn = (float)bounds.LinerSnMm;
            float tPb = (float)bounds.LeadThicknessMm;
            float visCu = tCu > 0 ? Math.Max(tCu, 2.5f) : 0.0f;
            float visSn = tSn > 0 ? Math.Max(tSn, 3.0f) : 0.0f;

            float rShieldOuter = rCav + visCu + visSn + tPb;
            float zShieldBot = zCavBot - visCu - visSn - tPb;
            float zShieldTop = zCavTop + visCu + visSn + tPb;

            float xTableMin = (float)(bounds.TableCenterXMm - bounds.TableLengthXMm / 2.0);
            float xTableMax = (float)(bounds.TableCenterXMm + bounds.TableLengthXMm / 2.0);
            float yTableMin = (float)(-bounds.TableWidthYMm / 2.0);
            float yTableMax = (float)(bounds.TableWidthYMm / 2.0);
            float zTableBot = (float)bounds.TableZBotMm;
            float zTableTop = (float)bounds.TableZTopMm;
            float zFloor = (float)bounds.RoomFloorZMm;
            float zCeiling = (float)bounds.RoomCeilingZMm;
            float dRoom = (float)Math.Max(50.0, bounds.RoomWallDistanceMm);
            float tWall = (float)Math.Max(5.0, bounds.RoomWallThicknessMm);

            double contentSpanZ = bounds.ContentZMaxMm - bounds.ContentZMinMm;
            float sceneRadius = (float)Math.Max(250.0, Math.Max(bounds.ContentRadialExtentMm, contentSpanZ));
            if (vm.IsShieldEnclosure)
            {
                sceneRadius = Math.Max(sceneRadius, Math.Max(rShieldOuter, Math.Max(Math.Abs(zShieldBot), Math.Abs(zShieldTop))));
            }
            if (vm.IsCountingRoom)
            {
                float maxRoomZ = Math.Max(Math.Abs(zFloor - tWall), Math.Abs(zCeiling + tWall));
                float maxRoomXY = dRoom + tWall;
                float cornerDist = MathF.Sqrt(2.0f * maxRoomXY * maxRoomXY + maxRoomZ * maxRoomZ);
                sceneRadius = Math.Max(sceneRadius, cornerDist);
            }
            if (HasEnabledCustomObjects(vm))
            {
                foreach (var customObj in vm.EnvironmentCustomObjects)
                {
                    if (customObj == null || !customObj.IsEnabled) continue;
                    if (!TryComputeCustomObjectWorldAabb(customObj, out var bMin, out var bMax)) continue;
                    float maxAbsX = Math.Max(Math.Abs(bMin.X), Math.Abs(bMax.X));
                    float maxAbsY = Math.Max(Math.Abs(bMin.Y), Math.Abs(bMax.Y));
                    float maxAbsZ = Math.Max(Math.Abs(bMin.Z), Math.Abs(bMax.Z));
                    float cornerDist = MathF.Sqrt(maxAbsX * maxAbsX + maxAbsY * maxAbsY + maxAbsZ * maxAbsZ);
                    sceneRadius = Math.Max(sceneRadius, cornerDist);
                }
            }

            return new Environment3DBounds(
                rCav, zCavBot, zCavTop,
                tCu, tSn, tPb, visCu, visSn,
                rShieldOuter, zShieldBot, zShieldTop,
                xTableMin, xTableMax, yTableMin, yTableMax, zTableBot, zTableTop,
                dRoom, tWall, zFloor, zCeiling, sceneRadius, bounds.HasShieldOverlap);
        }

        private void AddCountingRoomFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            Environment3DBounds env)
        {
            float dRoom = env.DRoom;
            float tWall = env.TWall;
            float zFloor = env.ZFloor;
            float zCeiling = env.ZCeiling;

            // 1. Aluminum Tabletop
            var tableColor = Color.FromArgb(55, 100, 116, 139); // Slate 500 aluminum
            AddBoxFacets(backFacets, frontFacets, cam, env.XTableMin, env.XTableMax, env.YTableMin, env.YTableMax, env.ZTableBot, env.ZTableTop, tableColor);

            // 2. Table Support Legs (extending from underside of tabletop down to concrete floor at zFloor)
            if (env.ZTableBot > zFloor + 1.0f)
            {
                float legSize = 32.0f;
                var legColor = Color.FromArgb(48, 71, 85, 105);

                AddBoxFacets(backFacets, frontFacets, cam, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legColor);
                AddBoxFacets(backFacets, frontFacets, cam, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legColor);
                AddBoxFacets(backFacets, frontFacets, cam, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legColor);
                AddBoxFacets(backFacets, frontFacets, cam, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legColor);
            }

            // 3. Concrete Floor Slab (Floor top surface at zFloor, sealed under walls)
            var concreteFloorColor = Color.FromArgb(42, 120, 113, 108); // Warm Stone 600
            AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, dRoom + tWall, -dRoom - tWall, dRoom + tWall, zFloor - tWall, zFloor, concreteFloorColor);

            // 4. Camera-Adaptive Cutaway Concrete Walls (spanning [zFloor, zCeiling]):
            Vector3 toCam = cam.CameraPos - cam.CameraTarget;
            var wallColor = Color.FromArgb(32, 120, 113, 108);

            // West Wall (-X): Visible when camera is in positive X
            if (toCam.X > -0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, -dRoom, -dRoom, dRoom, zFloor, zCeiling, wallColor);
            }

            // East Wall (+X): Visible when camera is in negative X
            if (toCam.X < 0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, dRoom, dRoom + tWall, -dRoom, dRoom, zFloor, zCeiling, wallColor);
            }

            // South Wall (-Y): Visible when camera is in positive Y
            if (toCam.Y > -0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, dRoom + tWall, -dRoom - tWall, -dRoom, zFloor, zCeiling, wallColor);
            }

            // North Wall (+Y): Visible when camera is in negative Y
            if (toCam.Y < 0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, dRoom + tWall, dRoom, dRoom + tWall, zFloor, zCeiling, wallColor);
            }
        }

        private void DrawCountingRoomWireframe(
            DrawingContext context,
            CameraProjection cam,
            Environment3DBounds env)
        {
            float dRoom = env.DRoom;
            float tWall = env.TWall;
            float zFloor = env.ZFloor;
            float zCeiling = env.ZCeiling;

            // 1. Tabletop Wireframe
            var tablePen = new Pen(PaletteBrush(Color.FromArgb(160, 148, 163, 184)), 1.2);
            DrawBoxWireframe(context, cam, env.XTableMin, env.XTableMax, env.YTableMin, env.YTableMax, env.ZTableBot, env.ZTableTop, tablePen);

            // 2. 4 Table Legs Wireframe (connecting tabletop to floor at zFloor)
            if (env.ZTableBot > zFloor + 1.0f)
            {
                float legSize = 32.0f;
                var legPen = new Pen(PaletteBrush(Color.FromArgb(120, 148, 163, 184)), 1.0);

                DrawBoxWireframe(context, cam, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legPen);
                DrawBoxWireframe(context, cam, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legPen);
                DrawBoxWireframe(context, cam, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legPen);
                DrawBoxWireframe(context, cam, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legPen);
            }

            // 3. Concrete Floor Slab Wireframe
            var floorPen = new Pen(PaletteBrush(Color.FromArgb(140, 168, 162, 158)), 1.2);
            DrawBoxWireframe(context, cam, -dRoom - tWall, dRoom + tWall, -dRoom - tWall, dRoom + tWall, zFloor - tWall, zFloor, floorPen);

            // 4. Floor Expansion Grid Seams (adapts step for very large rooms to stay responsive)
            float seamStep = 600.0f;
            while ((2.0f * dRoom) / seamStep > 20.0f)
            {
                seamStep *= 2.0f;
            }
            var seamPen = new Pen(PaletteBrush(Color.FromArgb(45, 168, 162, 158)), 1.0, dashStyle: DashStyle.Dash);
            for (float g = -dRoom + seamStep; g < dRoom; g += seamStep)
            {
                if (cam.ProjectSegment(new Vector3(g, -dRoom, zFloor), new Vector3(g, dRoom, zFloor), out Point pX1, out Point pX2))
                {
                    context.DrawLine(seamPen, pX1, pX2);
                }

                if (cam.ProjectSegment(new Vector3(-dRoom, g, zFloor), new Vector3(dRoom, g, zFloor), out Point pY1, out Point pY2))
                {
                    context.DrawLine(seamPen, pY1, pY2);
                }
            }

            // 5. Room Structural Framing (4 vertical corner columns & ceiling cornice at [zFloor, zCeiling])
            var framePen = new Pen(PaletteBrush(Color.FromArgb(75, 148, 163, 184)), 1.0, dashStyle: DashStyle.Dash);

            Vector3 cSW_bot = new Vector3(-dRoom, -dRoom, zFloor);
            Vector3 cSW_top = new Vector3(-dRoom, -dRoom, zCeiling);
            Vector3 cSE_bot = new Vector3(dRoom, -dRoom, zFloor);
            Vector3 cSE_top = new Vector3(dRoom, -dRoom, zCeiling);
            Vector3 cNE_bot = new Vector3(dRoom, dRoom, zFloor);
            Vector3 cNE_top = new Vector3(dRoom, dRoom, zCeiling);
            Vector3 cNW_bot = new Vector3(-dRoom, dRoom, zFloor);
            Vector3 cNW_top = new Vector3(-dRoom, dRoom, zCeiling);

            void DrawLine3D(Vector3 v1, Vector3 v2, Pen p)
            {
                if (cam.ProjectSegment(v1, v2, out Point p1, out Point p2))
                    context.DrawLine(p, p1, p2);
            }

            // 4 corner columns
            DrawLine3D(cSW_bot, cSW_top, framePen);
            DrawLine3D(cSE_bot, cSE_top, framePen);
            DrawLine3D(cNE_bot, cNE_top, framePen);
            DrawLine3D(cNW_bot, cNW_top, framePen);

            // Ceiling cornice rim
            DrawLine3D(cSW_top, cSE_top, framePen);
            DrawLine3D(cSE_top, cNE_top, framePen);
            DrawLine3D(cNE_top, cNW_top, framePen);
            DrawLine3D(cNW_top, cSW_top, framePen);
        }

        private static void DrawFacet(DrawingContext context, RenderFacet facet)
        {
            if (!facet.IsValid || facet.ScreenPoints.Length < 3) return;

            var geom = new StreamGeometry();
            using (var ctx = geom.Open())
            {
                ctx.BeginFigure(facet.ScreenPoints[0], isFilled: true);
                for (int i = 1; i < facet.ScreenPoints.Length; i++)
                {
                    ctx.LineTo(facet.ScreenPoints[i]);
                }
                ctx.EndFigure(isClosed: true);
            }
            context.DrawGeometry(facet.FillBrush, facet.EdgePen, geom);
        }

        private void DrawCylinderContours(DrawingContext context, CameraProjection cam, float radius, float zBottom, float zTop, Pen pen, Matrix4x4? transform = null, int segments = 36)
        {
            // 1. Top and bottom circular rims
            Draw3DCircle(context, cam, new Vector3(0, 0, zTop), radius, pen, segments, transform);
            Draw3DCircle(context, cam, new Vector3(0, 0, zBottom), radius, pen, segments, transform);

            // 2. Silhouette generator lines evaluated in solid local space
            Vector3 localCam = cam.CameraPos;
            if (transform.HasValue && Matrix4x4.Invert(transform.Value, out var inv))
            {
                localCam = Vector3.Transform(cam.CameraPos, inv);
            }
            float dx = localCam.X;
            float dy = localCam.Y;
            float distXY = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distXY > 0.001f)
            {
                float tx = -dy / distXY;
                float ty = dx / distXY;

                var pL1 = new Vector3(-tx * radius, -ty * radius, zBottom);
                var pL2 = new Vector3(-tx * radius, -ty * radius, zTop);
                var pR1 = new Vector3(tx * radius, ty * radius, zBottom);
                var pR2 = new Vector3(tx * radius, ty * radius, zTop);

                if (transform.HasValue)
                {
                    pL1 = Vector3.Transform(pL1, transform.Value);
                    pL2 = Vector3.Transform(pL2, transform.Value);
                    pR1 = Vector3.Transform(pR1, transform.Value);
                    pR2 = Vector3.Transform(pR2, transform.Value);
                }

                if (cam.ProjectSegment(pL1, pL2, out Point sL1, out Point sL2))
                {
                    context.DrawLine(pen, sL1, sL2);
                }

                if (cam.ProjectSegment(pR1, pR2, out Point sR1, out Point sR2))
                {
                    context.DrawLine(pen, sR1, sR2);
                }
            }
        }

        private void RenderSourceContoursAndMarkers(DrawingContext context, CameraProjection cam, MainViewModel vm, double frontWindowZ)
        {
            var dimensions = SourceDisplayDimensions.From(vm);
            frontWindowZ = dimensions.FrontWindowZ;
            string geom = vm.SourceGeometry;
            double standoff = Math.Max(0.0, vm.StandoffDistanceMm);
            bool inWell = vm.IsWellType && vm.SourceInWell;
            double dWell = Math.Min(vm.CrystalAxialLengthMm - 5.0, Math.Max(2.0, vm.WellDepthMm));
            double rWell = Math.Min(vm.CrystalBoundingRadiusMm - 2.0, Math.Max(2.0, vm.WellRadiusMm));
            double bottomGap = standoff;

            float detX = (float)vm.DetectorXMm;
            float detY = (float)vm.DetectorYMm;
            float detZ = (float)vm.DetectorZMm;
            float thetaDet = (float)(vm.DetectorTiltThetaDeg * Math.PI / 180.0);
            float phiDet = (float)(vm.DetectorAzimuthPhiDeg * Math.PI / 180.0);
            Matrix4x4 detRotMatrix = (Math.Abs(thetaDet) > 1e-4f || Math.Abs(phiDet) > 1e-4f)
                ? Matrix4x4.CreateRotationY(thetaDet) * Matrix4x4.CreateRotationZ(phiDet)
                : Matrix4x4.Identity;
            Matrix4x4 detTransform = detRotMatrix * Matrix4x4.CreateTranslation(detX, detY, detZ);

            float srcX = (float)vm.SourceXMm;
            float srcY = (float)vm.SourceYMm;
            float srcZOffset = (float)vm.SourceZMm;

            float thetaSrc = (float)(vm.SourceTiltThetaDeg * Math.PI / 180.0);
            float phiSrc = (float)(vm.SourceAzimuthPhiDeg * Math.PI / 180.0);
            Matrix4x4 srcRotMatrix = (Math.Abs(thetaSrc) > 1e-4f || Math.Abs(phiSrc) > 1e-4f)
                ? Matrix4x4.CreateRotationY(thetaSrc) * Matrix4x4.CreateRotationZ(phiSrc)
                : Matrix4x4.Identity;

            if (geom == "point_disk" && !vm.EncapsulationEnabled)
            {
                float zDiskLocal = (float)(inWell ? ((vm.CrystalAxialLengthMm / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
                float rDisk = (float)dimensions.DiskRadius;

                Matrix4x4 diskLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zDiskLocal);
                Matrix4x4 diskTransform = diskLocalTransform * detTransform;

                var diskPen = new Pen(PaletteBrush(vm.ColorSettings.SourceActiveColor), 1.5);
                var diskCenter = Vector3.Transform(Vector3.Zero, diskTransform);

                Point? firstPt = null;
                Point? prevPt = null;
                for (int i = 0; i <= 36; i++)
                {
                    double angle = (2.0 * Math.PI * i) / 36;
                    var localPt = new Vector3(rDisk * (float)Math.Cos(angle), rDisk * (float)Math.Sin(angle), 0);
                    var worldPt = Vector3.Transform(localPt, diskTransform);
                    if (cam.Project(worldPt, out Point currPt, out _))
                    {
                        if (prevPt.HasValue) context.DrawLine(diskPen, prevPt.Value, currPt);
                        if (!firstPt.HasValue) firstPt = currPt;
                        prevPt = currPt;
                    }
                    else
                    {
                        prevPt = null;
                    }
                }

                // Crosshair at emitter center
                var p1 = Vector3.Transform(new Vector3(-rDisk, 0, 0), diskTransform);
                var p2 = Vector3.Transform(new Vector3(rDisk, 0, 0), diskTransform);
                var p3 = Vector3.Transform(new Vector3(0, -rDisk, 0), diskTransform);
                var p4 = Vector3.Transform(new Vector3(0, rDisk, 0), diskTransform);

                if (cam.Project(p1, out Point s1, out _) && cam.Project(p2, out Point s2, out _))
                {
                    context.DrawLine(diskPen, s1, s2);
                }
                if (cam.Project(p3, out Point s3, out _) && cam.Project(p4, out Point s4, out _))
                {
                    context.DrawLine(diskPen, s3, s4);
                }

                // Center origin marker
                if (cam.Project(diskCenter, out Point pCenter, out _))
                {
                    context.DrawEllipse(PaletteBrush(vm.ColorSettings.SourceActiveColor), null, pCenter, 4, 4);
                }
            }
            else if (geom == "cylinder_vial")
            {
                float zBaseLocal = (float)(inWell ? ((vm.CrystalAxialLengthMm / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
                float hVial = (float)dimensions.VialHeight;
                float rVial = (float)dimensions.VialRadius;
                float hFill = (float)dimensions.FillHeight;
                Matrix4x4 vialLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBaseLocal + hVial * 0.5f);
                Matrix4x4 vialTransform = vialLocalTransform * detTransform;

                var vialPen = new Pen(PaletteBrush(vm.ColorSettings.SourceContainerColor), 1.6);
                DrawCylinderContours(context, cam, rVial, -hVial * 0.5f, hVial * 0.5f, vialPen, vialTransform);

                // Liquid matrix fill level
                var fillPen = new Pen(PaletteBrush(Color.FromArgb(180, 52, 211, 153)), 1.4, dashStyle: DashStyle.Dash);
                Draw3DCircle(context, cam, new Vector3(0, 0, -hVial * 0.5f + (float)dimensions.Wall + hFill), rVial - (float)dimensions.Wall, fillPen, transform: vialTransform);
            }
            else if (geom == "marinelli")
            {
                float zBaseLocal = (float)(frontWindowZ - dimensions.MarinelliDepth + standoff + srcZOffset);
                float hMar = (float)dimensions.MarinelliHeight;
                float rMar = (float)dimensions.MarinelliRadius;
                float rWellMar = (float)dimensions.MarinelliCavityRadius;
                float hWellMar = (float)dimensions.MarinelliDepth;
                Matrix4x4 marLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBaseLocal + hMar * 0.5f);
                Matrix4x4 marTransform = marLocalTransform * detTransform;

                var marPen = new Pen(PaletteBrush(vm.ColorSettings.SourceContainerColor), 1.6);
                DrawCylinderContours(context, cam, rMar, -hMar * 0.5f, hMar * 0.5f, marPen, marTransform);
                DrawCylinderContours(context, cam, rWellMar, -hMar * 0.5f, -hMar * 0.5f + hWellMar, marPen, marTransform);
            }
        }

        private void RenderGridFloor(DrawingContext context, CameraProjection cam, float floorZ)
        {
            var gridColor = _viewModel?.ColorSettings?.GridFloorColor ?? Color.Parse(EventDisplayColorSettings.DefaultGridHex);
            var floorPen = new Pen(PaletteBrush(gridColor), 1.0);
            const float extent = 140.0f;
            const float step = 20.0f;

            for (float x = -extent; x <= extent; x += step)
            {
                if (cam.Project(new Vector3(x, -extent, floorZ), out Point p1, out _) &&
                    cam.Project(new Vector3(x, extent, floorZ), out Point p2, out _))
                {
                    context.DrawLine(floorPen, p1, p2);
                }
            }

            for (float y = -extent; y <= extent; y += step)
            {
                if (cam.Project(new Vector3(-extent, y, floorZ), out Point p1, out _) &&
                    cam.Project(new Vector3(extent, y, floorZ), out Point p2, out _))
                {
                    context.DrawLine(floorPen, p1, p2);
                }
            }
        }

        private void Draw3DCircle(DrawingContext context, CameraProjection cam, Vector3 center, float radius, Pen pen, int segments = 36, Matrix4x4? transform = null)
        {
            Point? firstPt = null;
            Point? prevPt = null;

            for (int i = 0; i <= segments; i++)
            {
                double angle = (2.0 * Math.PI * i) / segments;
                float x = center.X + radius * (float)Math.Cos(angle);
                float y = center.Y + radius * (float)Math.Sin(angle);
                float z = center.Z;
                var pt = new Vector3(x, y, z);
                if (transform.HasValue)
                {
                    pt = Vector3.Transform(pt, transform.Value);
                }

                if (cam.Project(pt, out Point currPt, out _))
                {
                    if (prevPt.HasValue)
                    {
                        context.DrawLine(pen, prevPt.Value, currPt);
                    }
                    if (!firstPt.HasValue) firstPt = currPt;
                    prevPt = currPt;
                }
                else
                {
                    prevPt = null;
                }
            }
        }

        #endregion

        #region Particle Trajectories & Hit Markers

        private void RenderTrajectories(DrawingContext context, CameraProjection cam, MainViewModel? vm)
        {
            if (IsPureGeometryPreview || vm == null || vm.Trajectories.Count == 0) return;

            // Skip only the overlay option; event zero is a real recorded event.
            IEnumerable<EventTrajectory> eventsToDraw;
            if (vm.ShowAllTrajectories || vm.SelectedTrajectoryEvent == null)
            {
                eventsToDraw = vm.Trajectories.Where(t => !t.IsAllEvents);
            }
            else
            {
                eventsToDraw = new[] { vm.SelectedTrajectoryEvent };
            }

            bool showGammas = vm?.ShowGammas ?? ShowGammas;
            bool showElectrons = vm?.ShowElectrons ?? ShowElectrons;
            bool showPositrons = vm?.ShowPositrons ?? ShowPositrons;
            bool showAlphas = vm?.ShowAlphas ?? ShowAlphas;
            bool showHits = vm?.ShowHits ?? ShowHits;
            bool showSourcePoints = vm?.ShowSourcePoints ?? ShowSourcePoints;

            var gammaColor = vm?.ColorSettings?.GammaTrackColor ?? Color.Parse("#22C55E");
            var electronColor = vm?.ColorSettings?.ElectronTrackColor ?? Color.Parse("#EF4444");
            var positronColor = vm?.ColorSettings?.PositronTrackColor ?? Color.Parse("#38BDF8");
            var alphaColor = vm?.ColorSettings?.AlphaTrackColor ?? Color.Parse("#F59E0B");

            // Particle Pens
            double gammaThick = vm?.ColorSettings?.GammaTrackThickness ?? 2.0;
            double electronThick = vm?.ColorSettings?.ElectronTrackThickness ?? 1.8;
            double positronThick = vm?.ColorSettings?.PositronTrackThickness ?? 1.8;
            double alphaThick = vm?.ColorSettings?.AlphaTrackThickness ?? 2.4;

            var gammaPen = new Pen(ParticleBrush(gammaColor), gammaThick);      // Gamma
            var electronPen = new Pen(ParticleBrush(electronColor), electronThick);   // Electron
            var positronPen = new Pen(ParticleBrush(positronColor), positronThick);   // Positron
            var alphaPen = new Pen(ParticleBrush(alphaColor), alphaThick);      // Alpha/Ion
            var defaultPen = new Pen(ParticleBrush(Color.Parse("#E2E8F0")), 1.4);    // Other

            // High-Performance Screen-Space Decimation Grid for Hit Markers
            // Collapses 30,000+ microscopic continuous slowing-down steps into ~100-300 unique screen cells
            Dictionary<long, (Point ScreenPt, double EdepKeV)>? hitCells = showHits ? new() : null;

            foreach (var evt in eventsToDraw)
            {
                foreach (var trk in evt.Tracks)
                {
                    if (trk.Steps == null || trk.Steps.Count < 2) continue;

                    // Strictly filter out non-interacting neutrinos (cannot interact or be detected in gamma spectroscopy)
                    if (trk.Particle == "anti_nu_e" || trk.Particle == "nu_e" ||
                        trk.Particle == "anti_nu_mu" || trk.Particle == "nu_mu" ||
                        trk.Particle == "anti_nu_tau" || trk.Particle == "nu_tau" ||
                        trk.Particle.StartsWith("nu_") || trk.Particle.StartsWith("anti_nu_") ||
                        trk.Particle.EndsWith("_nu") || trk.Particle.Contains("neutrino"))
                    {
                        continue;
                    }

                    bool isIon = trk.Particle == "alpha" || trk.Particle == "GenericIon" ||
                                 trk.Particle.StartsWith("GenericIon") ||
                                 (trk.Particle.Length >= 2 && char.IsUpper(trk.Particle[0]) && trk.Particle.Any(char.IsDigit));

                    bool shouldDrawTrack = trk.Particle switch
                    {
                        "gamma" => showGammas,
                        "e-" => showElectrons,
                        "e+" => showPositrons,
                        _ when isIon => showAlphas,
                        _ => false
                    };
                    if (!shouldDrawTrack) continue;

                    Pen pen = trk.Particle switch
                    {
                        "gamma" => gammaPen,
                        "e-" => electronPen,
                        "e+" => positronPen,
                        _ when isIon => alphaPen,
                        _ => defaultPen
                    };

                    // Batch a track into filled, bounded shapes instead of submitting
                    // thousands of near-zero-length GPU line strokes during rotation.
                    var trackGeometry = new StreamGeometry();
                    using (var trackContext = trackGeometry.Open())
                    {
                        trackContext.SetFillRule(FillRule.NonZero);
                        Vector3? prevWorld = null;
                        for (int s = 0; s < trk.Steps.Count; s++)
                        {
                            var stp = trk.Steps[s];
                            var pt3D = new Vector3((float)stp.X, (float)stp.Y, (float)stp.Z);

                            if (prevWorld.HasValue && cam.ProjectSegment(prevWorld.Value, pt3D,
                                out Point segmentStart, out Point segmentEnd))
                            {
                                ParticleTrackGeometry.Append(trackContext, segmentStart, segmentEnd, pen.Thickness);
                            }
                            prevWorld = pt3D;

                            if (cam.Project(pt3D, out Point currScreen, out _) && cam.IsOnScreen(currScreen))
                            {
                                // Collect and decimate energy deposition hits (screen cell: 6x6 pixels)
                                if (showHits && stp.EdepKeV >= 0.1)
                                {
                                    int cellX = (int)(currScreen.X / 6.0);
                                    int cellY = (int)(currScreen.Y / 6.0);
                                    long cellKey = ((long)cellX << 32) | (uint)cellY;
                                    if (!hitCells!.TryGetValue(cellKey, out var existing) || stp.EdepKeV > existing.EdepKeV)
                                    {
                                        hitCells[cellKey] = (currScreen, stp.EdepKeV);
                                    }
                                }
                            }
                        }
                    }
                    context.DrawGeometry(pen.Brush, null, trackGeometry);
                }
            }

            // Draw Decimated Hit Markers (Single efficient pass)
            if (showHits && hitCells != null && hitCells.Count > 0)
            {
                var hitColor = vm?.ColorSettings?.HitMarkerColor ?? Color.Parse("#FBBF24");
                var hitFill = ParticleBrush(hitColor);
                var hitRingPen = new Pen(ParticleBrush(Color.FromArgb(180, hitColor.R, hitColor.G, hitColor.B)), 1.2);
                var majorHitPen = new Pen(ParticleBrush(Color.FromArgb(220, hitColor.R, hitColor.G, hitColor.B)), 1.5);

                foreach (var hit in hitCells.Values)
                {
                    double radius = Math.Clamp(3.0 + Math.Sqrt(hit.EdepKeV) * 0.20, 3.0, 10.0);
                    context.DrawEllipse(hitFill, null, hit.ScreenPt, radius, radius);
                    if (hit.EdepKeV >= 15.0)
                    {
                        context.DrawEllipse(null, majorHitPen, hit.ScreenPt, radius + 2.5, radius + 2.5);
                    }
                    else
                    {
                        context.DrawEllipse(null, hitRingPen, hit.ScreenPt, radius + 1.8, radius + 1.8);
                    }
                }
            }

            // Draw Source Particle Emission Points (Primary Vertices)
            if (showSourcePoints)
            {
                var srcColor = vm?.ColorSettings?.SourcePointColor ?? Color.Parse("#E879F9");
                var srcFill = ParticleBrush(srcColor);
                var srcRingPen = new Pen(ParticleBrush(Color.FromArgb(200, srcColor.R, srcColor.G, srcColor.B)), 1.2);
                var srcCrossPen = new Pen(ParticleBrush(srcColor), 1.2);
                var sourceCells = new HashSet<long>();

                foreach (var evt in eventsToDraw)
                {
                    foreach (var trk in evt.Tracks)
                    {
                        // Primary particle vertex (ParentId == 0 or initial track, excluding neutrinos)
                        if (trk.ParentId != 0 || trk.Steps == null || trk.Steps.Count == 0) continue;
                        if (trk.Particle == "anti_nu_e" || trk.Particle == "nu_e" ||
                            trk.Particle.StartsWith("nu_") || trk.Particle.StartsWith("anti_nu_") ||
                            trk.Particle.EndsWith("_nu") || trk.Particle.Contains("neutrino")) continue;
                        var stp0 = trk.Steps[0];
                        var pt3D = new Vector3((float)stp0.X, (float)stp0.Y, (float)stp0.Z);
                        if (cam.Project(pt3D, out Point srcPt, out _) && cam.IsOnScreen(srcPt))
                        {
                            int cellX = (int)(srcPt.X / 4.0);
                            int cellY = (int)(srcPt.Y / 4.0);
                            long key = ((long)cellX << 32) | (uint)cellY;
                            if (sourceCells.Add(key))
                            {
                                context.DrawEllipse(srcFill, null, srcPt, 3.0, 3.0);
                                context.DrawEllipse(null, srcRingPen, srcPt, 5.5, 5.5);
                                context.DrawLine(srcCrossPen, new Point(srcPt.X - 4.5, srcPt.Y), new Point(srcPt.X + 4.5, srcPt.Y));
                                context.DrawLine(srcCrossPen, new Point(srcPt.X, srcPt.Y - 4.5), new Point(srcPt.X, srcPt.Y + 4.5));
                            }
                        }
                    }
                }
            }
        }

        #endregion

        #region Compass & HUD Overlays

        private void RenderAxisGizmo(DrawingContext context, CameraProjection cam, double h)
        {
            // Bottom-left corner coordinate compass
            Point center = new Point(50, h - 50);
            const float axisLen = 32.0f;

            // Transform axes by camera view rotation matrix
            Vector3 xWorld = Vector3.UnitX * axisLen;
            Vector3 yWorld = Vector3.UnitY * axisLen;
            Vector3 zWorld = Vector3.UnitZ * axisLen;

            var rX = Vector3.TransformNormal(xWorld, cam.ViewMatrix);
            var rY = Vector3.TransformNormal(yWorld, cam.ViewMatrix);
            var rZ = Vector3.TransformNormal(zWorld, cam.ViewMatrix);

            Point pX = new Point(center.X + rX.X, center.Y - rX.Y);
            Point pY = new Point(center.X + rY.X, center.Y - rY.Y);
            Point pZ = new Point(center.X + rZ.X, center.Y - rZ.Y);

            var vm = _viewModel ?? (DataContext as MainViewModel);
            var bgColor = vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex);
            bool isLight = (bgColor.R * 0.299 + bgColor.G * 0.587 + bgColor.B * 0.114) > 130;

            // X Axis: Red
            var xFmt = CreateFormattedText("X", 10, isLight ? Brushes.Crimson : Brushes.Coral);
            context.DrawLine(new Pen(PaletteBrush(Color.Parse("#EF4444")), 2.0), center, pX);
            var xLabelPos = new Point(pX.X + 3, pX.Y - 7);
            context.DrawText(xFmt, xLabelPos);

            // Y Axis: Green
            var yFmt = CreateFormattedText("Y", 10, isLight ? Brushes.DarkGreen : Brushes.LightGreen);
            context.DrawLine(new Pen(PaletteBrush(Color.Parse("#22C55E")), 2.0), center, pY);
            var yLabelPos = new Point(pY.X + 3, pY.Y - 7);
            context.DrawText(yFmt, yLabelPos);

            // Z Axis: Sky Blue (Detector Beam / Symmetry Axis)
            var zFmt = CreateFormattedText("Z (Axis)", 10, isLight ? PaletteBrush(Color.Parse("#0369A1")) : Brushes.DeepSkyBlue);
            context.DrawLine(new Pen(PaletteBrush(isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8")), 2.4), center, pZ);
            var zLabelPos = new Point(pZ.X + 3, pZ.Y - 7);
            context.DrawText(zFmt, zLabelPos);

            // Origin hub
            context.DrawEllipse(PaletteBrush(Color.Parse("#94A3B8")), null, center, 3, 3);

            double minX = Math.Min(center.X - 4, Math.Min(pX.X, Math.Min(pY.X, pZ.X)));
            double minY = Math.Min(center.Y - 4, Math.Min(xLabelPos.Y, Math.Min(yLabelPos.Y, zLabelPos.Y)));
            double maxX = Math.Max(center.X + 4, Math.Max(xLabelPos.X + xFmt.Width, Math.Max(yLabelPos.X + yFmt.Width, zLabelPos.X + zFmt.Width)));
            double maxY = Math.Max(center.Y + 4, Math.Max(xLabelPos.Y + xFmt.Height, Math.Max(yLabelPos.Y + yFmt.Height, zLabelPos.Y + zFmt.Height)));
            LastAxisGizmoBounds = new Rect(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
        }

        private static Color GetHighContrastTextColor(Color c)
        {
            double lum = (c.R * 0.299 + c.G * 0.587 + c.B * 0.114);
            if (lum > 135)
            {
                return Color.FromArgb(255, (byte)(c.R * 0.62), (byte)(c.G * 0.62), (byte)(c.B * 0.62));
            }
            return c;
        }

        private void RenderHudOverlay(DrawingContext context, MainViewModel? vm, double w, double h)
        {
            if (IsPureGeometryPreview) return;
            var bgColor = vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex);
            bool isLight = (bgColor.R * 0.299 + bgColor.G * 0.587 + bgColor.B * 0.114) > 130;

            // Top-left: Simulation / Event Status Badge
            string status = vm != null && vm.HasTrajectories
                ? (vm.ShowAllTrajectories
                    ? $"3D Display: All Recorded Events ({vm.RawTrajectories.Count} events, {vm.RawTrajectories.Sum(t => t.Tracks.Count)} tracks)"
                    : $"Selected: {vm.SelectedTrajectoryDisplayName}")
                : "3D Geant4 Particle Display • Ready (No trajectories yet)";

            DrawText(context, status, new Point(14, 14), 12.5, isLight ? PaletteBrush(Color.Parse("#0F172A")) : Brushes.White, true);

            // Camera View Readout
            int yawDeg = (int)Math.Round(_yaw * 180.0 / Math.PI) % 360;
            if (yawDeg < 0) yawDeg += 360;
            int pitchDeg = (int)Math.Round(_pitch * 180.0 / Math.PI);
            string projLabel = IsOrthographic ? "Orthographic (CAD Parallel)" : "3D Perspective";
            string camText = $"Orbit: {yawDeg}° Azimuth, {pitchDeg}° Elevation • Mode: {projLabel} • Distance: {_cameraDistance:F0} mm";
            DrawText(context, camText, new Point(14, 32), 10.5, isLight ? PaletteBrush(Color.Parse("#334155")) : Brushes.DarkGray);

            if (vm != null)
            {
                if (vm.EnvironmentPresetId != "bare")
                {
                    bool isEnclosureVisible = (vm.ShowShieldEnclosure && ShowShieldEnclosure);
                    string envBadge = $"Environment: {vm.SelectedEnvironmentPreset.Name}" +
                                      (isEnclosureVisible ? " (Enclosure Visible)" : " (Enclosure Hidden)") +
                                      $" • Medium: {vm.AtmosphereDisplayName}";
                    DrawText(context, envBadge, new Point(14, 49), 10.5, isLight ? PaletteBrush(Color.Parse("#6D28D9")) : PaletteBrush(Color.Parse("#A78BFA")));
                }
                else
                {
                    string envBadge = $"Environment: Bare • Medium: {vm.AtmosphereDisplayName}";
                    DrawText(context, envBadge, new Point(14, 49), 10.5, isLight ? PaletteBrush(Color.Parse("#475569")) : PaletteBrush(Color.Parse("#94A3B8")));
                }
            }

            if(vm != null && vm.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized"))
                DrawText(context, $"{GammaSandbox.Models.DetectorLibrary.GetMaterial(vm.DetectorMaterial).Label} · {vm.CrystalShape} · {vm.BrowserDetectorPreset?.DimensionsLabel}",new Point(14,67),10.5, isLight ? PaletteBrush(Color.Parse("#0369A1")) : (GetCrystalTheme(vm).contourPen.Brush ?? Brushes.SlateGray));
            if (vm?.IsCompositeFoilSource == true)
                DrawText(context, "Composite foil disc: Pt 25.4 · Kapton 65 · Al 25.4 · Mylar 254 µm | planar Ø3 mm deposit",
                    new Point(14, 85), 10.5, isLight ? Brushes.DarkSlateGray : Brushes.LightGray);
            // Top-right: Floating Particle Legend HUD Card
            RenderParticleLegendCard(context, w, vm, isLight);

            // Bottom-right: Compact two-line Mouse Controls Guide flush right, safely clear of bottom-center HUD dock
            var guideBrush = isLight ? PaletteBrush(Color.Parse("#475569")) : PaletteBrush(Color.Parse("#94A3B8"));
            var guideLine1 = CreateFormattedText("L-Drag: Orbit · R-Drag: Pan", 10.5, guideBrush);
            var guideLine2 = CreateFormattedText("Wheel: Zoom · 2×Click: Reset", 10.5, guideBrush);
            double rightEdge = w - 14.0;
            double maxGuideW = Math.Max(guideLine1.Width, guideLine2.Width);
            double line2Y = h - 14.0 - guideLine2.Height;
            double line1Y = line2Y - 3.0 - guideLine1.Height;

            if (rightEdge - maxGuideW >= 14.0 && line1Y >= 14.0)
            {
                context.DrawText(guideLine1, new Point(rightEdge - guideLine1.Width, line1Y));
                context.DrawText(guideLine2, new Point(rightEdge - guideLine2.Width, line2Y));
                LastMouseGuideBounds = new Rect(
                    rightEdge - maxGuideW,
                    line1Y,
                    maxGuideW,
                    (line2Y + guideLine2.Height) - line1Y);
            }
        }

        private void RenderParticleLegendCard(DrawingContext context, double w, MainViewModel? vm, bool isLight = false)
        {
            if (IsPureGeometryPreview) return;

            double cardWidth = 225;
            double cardHeight = 176;
            double cardX = w - cardWidth - 14;
            double cardY = 14;

            if (cardX < 260) return; // Hide on very narrow viewport to prevent overlapping status badge

            var cardBg = isLight
                ? PaletteBrush(Color.FromArgb(240, 248, 250, 252))
                : PaletteBrush(Color.FromArgb(235, 15, 23, 42)); // Deep slate #0F172A
            var cardBorder = new Pen(PaletteBrush(isLight ? Color.FromArgb(200, 203, 213, 225) : Color.FromArgb(200, 51, 65, 85)), 1.0);

            context.DrawRectangle(cardBg, cardBorder, new Rect(cardX, cardY, cardWidth, cardHeight), 6, 6);

            // Title & Hint
            DrawText(context, "Particle Tracks", new Point(cardX + 10, cardY + 6), 11.0, isLight ? PaletteBrush(Color.Parse("#0F172A")) : PaletteBrush(Color.Parse("#CBD5E1")), true);
            DrawText(context, "(Click row to filter)", new Point(cardX + 10, cardY + 20), 9.0, PaletteBrush(Color.Parse("#64748B")), false);

            context.DrawLine(new Pen(PaletteBrush(isLight ? Color.FromArgb(120, 203, 213, 225) : Color.FromArgb(120, 51, 65, 85)), 1.0),
                new Point(cardX + 10, cardY + 34), new Point(cardX + cardWidth - 10, cardY + 34));

            bool showGammas = vm?.ShowGammas ?? ShowGammas;
            bool showElectrons = vm?.ShowElectrons ?? ShowElectrons;
            bool showPositrons = vm?.ShowPositrons ?? ShowPositrons;
            bool showAlphas = vm?.ShowAlphas ?? ShowAlphas;
            bool showHits = vm?.ShowHits ?? ShowHits;
            bool showSourcePoints = vm?.ShowSourcePoints ?? ShowSourcePoints;

            var gammaColor = vm?.ColorSettings?.GammaTrackColor ?? Color.Parse("#22C55E");
            var electronColor = vm?.ColorSettings?.ElectronTrackColor ?? Color.Parse("#EF4444");
            var positronColor = vm?.ColorSettings?.PositronTrackColor ?? Color.Parse("#38BDF8");
            var alphaColor = vm?.ColorSettings?.AlphaTrackColor ?? Color.Parse("#F59E0B");
            var hitColor = vm?.ColorSettings?.HitMarkerColor ?? Color.Parse("#FBBF24");
            var srcPtColor = vm?.ColorSettings?.SourcePointColor ?? Color.Parse("#E879F9");

            double rowY = cardY + 36;
            const double rowH = 22;

            void DrawFilterRow(int index, bool isVisible, string label, Color activeColor, Color activeTextColor, Action<Point> drawIcon)
            {
                double curY = rowY + index * rowH;

                // Checkbox indicator box
                double boxX = cardX + 10;
                double boxY = curY + 4;
                var boxRect = new Rect(boxX, boxY, 14, 14);

                if (isVisible)
                {
                    context.FillRectangle(ParticleBrush(Color.FromArgb(isLight ? (byte)40 : (byte)60, activeColor.R, activeColor.G, activeColor.B)), boxRect, 3);
                    context.DrawRectangle(null, new Pen(ParticleBrush(activeColor), 1.2), boxRect, 3);
                    Color tickColor = isLight ? GetHighContrastTextColor(activeTextColor) : activeTextColor;
                    DrawText(context, "✓", new Point(boxX + 2.5, boxY - 1.5), 10.0, PaletteBrush(tickColor), true);
                }
                else
                {
                    context.FillRectangle(PaletteBrush(isLight ? Color.FromArgb(40, 203, 213, 225) : Color.FromArgb(40, 51, 65, 85)), boxRect, 3);
                    context.DrawRectangle(null, new Pen(PaletteBrush(isLight ? Color.Parse("#94A3B8") : Color.Parse("#475569")), 1.0), boxRect, 3);
                }

                // Icon preview (line or dot)
                Point iconCenter = new Point(cardX + 37, curY + 11);
                if (isVisible)
                {
                    drawIcon(iconCenter);
                }
                else
                {
                    context.DrawLine(new Pen(PaletteBrush(isLight ? Color.Parse("#94A3B8") : Color.Parse("#475569")), 1.2),
                        new Point(iconCenter.X - 7, iconCenter.Y), new Point(iconCenter.X + 7, iconCenter.Y));
                }

                // Label
                IBrush textBrush = isVisible 
                    ? PaletteBrush(isLight ? GetHighContrastTextColor(activeTextColor) : activeTextColor)
                    : PaletteBrush(isLight ? Color.Parse("#94A3B8") : Color.Parse("#64748B"));
                DrawText(context, label, new Point(cardX + 50, curY + 3), 10.5, textBrush, isVisible);
            }

            double legendGammaThick = Math.Clamp(vm?.ColorSettings?.GammaTrackThickness ?? 2.0, 1.0, 4.0);
            double legendElectronThick = Math.Clamp(vm?.ColorSettings?.ElectronTrackThickness ?? 1.8, 1.0, 4.0);
            double legendPositronThick = Math.Clamp(vm?.ColorSettings?.PositronTrackThickness ?? 1.8, 1.0, 4.0);
            double legendAlphaThick = Math.Clamp(vm?.ColorSettings?.AlphaTrackThickness ?? 2.4, 1.0, 4.0);

            // 1. Photon (Gamma & X-Ray)
            DrawFilterRow(0, showGammas, "γ  Photon (Gamma / X-Ray)", gammaColor, gammaColor, pt =>
            {
                var brush = ParticleBrush(gammaColor);
                context.DrawLine(new Pen(brush, legendGammaThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.5, 2.5);
            });

            // 2. Electron / Beta
            DrawFilterRow(1, showElectrons, "e⁻ Electron / Beta", electronColor, electronColor, pt =>
            {
                var brush = ParticleBrush(electronColor);
                context.DrawLine(new Pen(brush, legendElectronThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.2, 2.2);
            });

            // 3. Positron
            DrawFilterRow(2, showPositrons, "e⁺ Positron", positronColor, positronColor, pt =>
            {
                var brush = ParticleBrush(positronColor);
                context.DrawLine(new Pen(brush, legendPositronThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.2, 2.2);
            });

            // 4. Alpha / Recoil Ion
            DrawFilterRow(3, showAlphas, "α   Alpha / Recoil", alphaColor, alphaColor, pt =>
            {
                var brush = ParticleBrush(alphaColor);
                context.DrawLine(new Pen(brush, legendAlphaThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.5, 2.5);
            });

            // 5. Interaction Hit (Edep)
            DrawFilterRow(4, showHits, "◈  Hit Marker (Edep)", hitColor, hitColor, pt =>
            {
                var brush = ParticleBrush(hitColor);
                context.DrawEllipse(brush, null, pt, 3.2, 3.2);
                context.DrawEllipse(null, new Pen(brush, 1.2), pt, 6.0, 6.0);
            });

            // 6. Source Emission Point
            DrawFilterRow(5, showSourcePoints, "✦  Source Emission Point", srcPtColor, srcPtColor, pt =>
            {
                var brush = ParticleBrush(srcPtColor);
                context.DrawEllipse(brush, null, pt, 3.0, 3.0);
                context.DrawLine(new Pen(brush, 1.2), new Point(pt.X - 5, pt.Y), new Point(pt.X + 5, pt.Y));
                context.DrawLine(new Pen(brush, 1.2), new Point(pt.X, pt.Y - 5), new Point(pt.X, pt.Y + 5));
            });
        }

        private FormattedText CreateFormattedText(string text, double fontSize, IBrush brush, bool bold = false)
        {
            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI, -apple-system, Roboto, sans-serif", FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
                fontSize,
                PaletteTextBrush(brush));
        }

        private void DrawText(DrawingContext context, string text, Point origin, double fontSize, IBrush brush, bool bold = false)
        {
            context.DrawText(CreateFormattedText(text, fontSize, brush, bold), origin);
        }

        #endregion
    }
}
