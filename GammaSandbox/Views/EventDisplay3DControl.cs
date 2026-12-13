using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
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

        private SolidColorBrush PaletteBrush(Color color) => GetCachedBrush(
            (_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderGeometryColor(color) ?? color);

        private SolidColorBrush ParticleBrush(Color color) => GetCachedBrush(
            (_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderColor(color) ?? color);

        private IBrush PaletteBrush(IBrush brush) => brush is ISolidColorBrush solid ? PaletteBrush(solid.Color) : brush;

        private Pen GetPalettePen(Color color, double thickness, bool dashed = false) =>
            GetCachedPen((_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderGeometryColor(color) ?? color, thickness, dashed);

        private Pen GetParticlePen(Color color, double thickness, bool dashed = false) =>
            GetCachedPen((_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderColor(color) ?? color, thickness, dashed);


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
                _viewModel.GeometryChanged -= OnViewModelGeometryChanged;
                _viewModel.TrajectoriesChanged -= OnViewModelTrajectoriesChanged;
                _viewModel.GeometryChanged += OnViewModelGeometryChanged;
                _viewModel.TrajectoriesChanged += OnViewModelTrajectoriesChanged;
            }
            _geometryDirty = true;
            InvalidateVisual();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnViewModelGeometryChanged;
                _viewModel.TrajectoriesChanged -= OnViewModelTrajectoriesChanged;
            }
            DisposeSkiaResources();
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged -= OnViewModelGeometryChanged;
                _viewModel.TrajectoriesChanged -= OnViewModelTrajectoriesChanged;
            }

            _viewModel = DataContext as MainViewModel;
            if (_viewModel != null)
            {
                _viewModel.GeometryChanged += OnViewModelGeometryChanged;
                _viewModel.TrajectoriesChanged += OnViewModelTrajectoriesChanged;
            }
            _geometryDirty = true;
            _cachedTrajectories = null;
            if(_viewModel != null) { _framedPresetId=_viewModel.SelectedDetectorPresetId; if(_viewModel.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized")) ResetView(); }
            InvalidateVisual();
        }

        private void OnViewModelGeometryChanged()
        {
            _geometryDirty = true;
            Dispatcher.UIThread.Post(() => {
                _geometryDirty = true;
                if(_viewModel != null && _framedPresetId != _viewModel.SelectedDetectorPresetId) {
                    _framedPresetId=_viewModel.SelectedDetectorPresetId; ResetView();
                }
                InvalidateVisual();
            });
        }

        private void OnViewModelTrajectoriesChanged()
        {
            // EnsureTrajectoryScene checks the data snapshot when drawing. A
            // visibility or highlight change only needs new frame options.
            if (Dispatcher.UIThread.CheckAccess()) InvalidateVisual();
            else Dispatcher.UIThread.Post(InvalidateVisual);
        }

        #region Camera Navigation Presets

        public bool IsOrthographic { get; set; } = false;

        public Rect LastAxisGizmoBounds { get; private set; }
        public Rect LastMouseGuideBounds { get; private set; }
        public Rect LastWarningBadgeBounds { get; private set; }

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

            public Vector4 TransformToClip(Vector3 worldPoint) =>
                Vector4.Transform(new Vector4(worldPoint, 1.0f), ViewProj);

            public bool TryProjectInsideClip(Vector4 clip, out Point screenPoint)
            {
                if (!IsFinite(clip) || clip.W <= 0.0f ||
                    clip.X < -clip.W || clip.X > clip.W ||
                    clip.Y < -clip.W || clip.Y > clip.W ||
                    clip.Z < 0.0f || clip.Z > clip.W)
                {
                    screenPoint = default;
                    return false;
                }

                float ndcX = clip.X / clip.W;
                float ndcY = clip.Y / clip.W;
                screenPoint = new Point((ndcX + 1.0) * 0.5 * Width, (1.0 - ndcY) * 0.5 * Height);
                return true;
            }

            public bool ProjectClipSegment(Vector4 a, Vector4 b, out Point screenStart, out Point screenEnd)
            {
                screenStart = screenEnd = default;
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

            public bool ProjectSegment(Vector3 start, Vector3 end, out Point screenStart, out Point screenEnd) =>
                ProjectClipSegment(TransformToClip(start), TransformToClip(end), out screenStart, out screenEnd);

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
            return GetEffectiveFarPlaneDistanceForRadius(sceneRadius);
        }

        private float GetEffectiveFarPlaneDistanceForRadius(float sceneRadius) =>
            Math.Max(20000.0f, _cameraDistance + sceneRadius * 2.5f + 2000.0f);

        private CameraProjection BuildCamera(double width, double height, float zCenter) =>
            BuildCameraForScene(width, height, zCenter, GetEffectiveFarPlaneDistance());

        private CameraProjection BuildCameraForScene(double width, double height, float zCenter, float farPlane)
        {
            Vector3 target = new Vector3(0.0f, 0.0f, zCenter) + _panOffset;

            var basis = GetCameraBasis();
            Vector3 cameraPos = target + basis.Back * _cameraDistance;
            var viewMatrix = Matrix4x4.CreateLookAt(cameraPos, target, basis.Up);
            float fov = (float)(44.0 * Math.PI / 180.0);
            float aspect = (float)(width / Math.Max(1.0, height));
            float nearPlane = Math.Max(1.0f, _cameraDistance * 0.002f);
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

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            LastAxisGizmoBounds = default;
            LastMouseGuideBounds = default;
            LastWarningBadgeBounds = default;

            var bounds = Bounds;
            double w = bounds.Width;
            double h = bounds.Height;
            if (w < 40 || h < 40) return;

            using var viewportClip = context.PushClip(new Rect(0, 0, w, h));

            var vm = _viewModel ?? (DataContext as MainViewModel);

            // 1. Canvas background
            var bgBrush = PaletteBrush(vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex));
            context.FillRectangle(bgBrush, new Rect(0, 0, w, h));

            // 2. Ensure cached static world-space geometry, trajectories & build camera projection
            var scene = EnsureStaticScene(vm);
            var trajScene = IsPureGeometryPreview ? null : EnsureTrajectoryScene(vm);
            float farPlane = GetEffectiveFarPlaneDistanceForRadius(scene.EffectiveSceneRadiusMm);
            var cam = BuildCameraForScene(w, h, scene.ZCenter, farPlane);

            // 3-8. Render Grid Floor, Back Facets, Particle Trajectories/Hits, Front Facets, and Contours
            // directly onto Skia canvas without per-frame StreamGeometry heap/native churn.
            var opts = CaptureFrameSceneOptions(vm, scene);
            context.Custom(new Scene3DDrawOperation(this, scene, trajScene, cam, w, h, in opts));

            // 9. 3D Orientation Gizmo (Corner Compass)
            RenderAxisGizmo(context, cam, h);

            // 10. 2D HUD Information Overlay
            RenderHudOverlay(context, vm, w, h);
        }

        #endregion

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
            bool HasShieldOverlap,
            bool HasTableOverlap,
            bool HasRoomWallOverlap,
            bool HasRoomCeilingOverlap);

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
                dRoom, tWall, zFloor, zCeiling, sceneRadius,
                bounds.HasShieldOverlap,
                bounds.HasTableHeightOverlap || bounds.HasTableWidthOverlap,
                bounds.HasRoomWallOverlap,
                bounds.HasRoomCeilingOverlap);
        }

        #region Compass & HUD Overlays

        private void RenderAxisGizmo(DrawingContext context, CameraProjection cam, double h)
        {
            // Bottom-left corner coordinate compass
            Point center = new Point(50, h - (Bounds.Width < 740 ? 104 : 50));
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
            context.DrawLine(GetPalettePen(Color.Parse("#EF4444"), 2.0), center, pX);
            var xLabelPos = new Point(pX.X + 3, pX.Y - 7);
            context.DrawText(xFmt, xLabelPos);

            // Y Axis: Green
            var yFmt = CreateFormattedText("Y", 10, isLight ? Brushes.DarkGreen : Brushes.LightGreen);
            context.DrawLine(GetPalettePen(Color.Parse("#22C55E"), 2.0), center, pY);
            var yLabelPos = new Point(pY.X + 3, pY.Y - 7);
            context.DrawText(yFmt, yLabelPos);

            // Z Axis: Sky Blue (Detector Beam / Symmetry Axis)
            var zFmt = CreateFormattedText("Z (Axis)", 10, isLight ? PaletteBrush(Color.Parse("#0369A1")) : Brushes.DeepSkyBlue);
            context.DrawLine(GetPalettePen(isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8"), 2.4), center, pZ);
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
            string status = vm switch
            {
                { HasTrajectories: true, CanNavigateEvents: false } => "No matching events · Reset filters to show all",
                { HasTrajectories: true, AllParticlesHidden: true } => "All particle types hidden · Reset filters",
                { HasTrajectories: true } when _cachedTrajectories?.PathsHidden(vm) == true =>
                    "Particle filters hide all paths in this view",
                { ShowAllTrajectories: true } => $"Overlay · {vm.OverlaySummary}",
                { IsSingleEvent: true } => vm.SelectedTrajectoryDisplayName,
                _ => w < 640 ? "Ready · No recorded events" : "3D Geant4 Particle Display • Ready (No trajectories yet)"
            };

            DrawText(context, status, new Point(14, 14), 12.5, isLight ? PaletteBrush(Color.Parse("#0F172A")) : Brushes.White, true);

            // Camera View Readout
            int yawDeg = (int)Math.Round(_yaw * 180.0 / Math.PI) % 360;
            if (yawDeg < 0) yawDeg += 360;
            int pitchDeg = (int)Math.Round(_pitch * 180.0 / Math.PI);
            string projLabel = IsOrthographic ? "Orthographic (CAD Parallel)" : "3D Perspective";
            string camText = w < 680
                ? $"Orbit: {yawDeg}° / {pitchDeg}° · {(IsOrthographic ? "Orthographic" : "Perspective")} · {_cameraDistance:F0} mm"
                : $"Orbit: {yawDeg}° Azimuth, {pitchDeg}° Elevation • Mode: {projLabel} • Distance: {_cameraDistance:F0} mm";
            DrawText(context, camText, new Point(14, 32), 10.5, isLight ? PaletteBrush(Color.Parse("#334155")) : Brushes.DarkGray);

            if (vm != null)
            {
                if (vm.EnvironmentPresetId != "bare")
                {
                    bool isEnclosureVisible = (vm.ShowShieldEnclosure && ShowShieldEnclosure);
                    string visibility = isEnclosureVisible ? "Visible" : "Hidden";
                    string envBadge = w < 780
                        ? $"Environment: {visibility} • Medium: {vm.AtmosphereDisplayName}"
                        : $"Environment: {vm.SelectedEnvironmentPreset.Name} (Enclosure {visibility}) • Medium: {vm.AtmosphereDisplayName}";
                    DrawText(context, envBadge, new Point(14, 49), 10.5, isLight ? PaletteBrush(Color.Parse("#6D28D9")) : PaletteBrush(Color.Parse("#A78BFA")));
                }
                else
                {
                    string envBadge = $"Environment: Bare • Medium: {vm.AtmosphereDisplayName}";
                    DrawText(context, envBadge, new Point(14, 49), 10.5, isLight ? PaletteBrush(Color.Parse("#475569")) : PaletteBrush(Color.Parse("#94A3B8")));
                }
            }

            double nextHudY = 67.0;
            if (vm != null && vm.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized"))
            {
                DrawText(context, $"{GammaSandbox.Models.DetectorLibrary.GetMaterial(vm.DetectorMaterial).Label} · {vm.CrystalShape} · {vm.BrowserDetectorPreset?.DimensionsLabel}", new Point(14, nextHudY), 10.5, isLight ? PaletteBrush(Color.Parse("#0369A1")) : (GetCachedPen(GetCrystalThemeColors(vm).contourPenKey).Brush ?? Brushes.SlateGray));
                nextHudY += 18.0;
            }
            if (vm?.IsCompositeFoilSource == true)
            {
                DrawText(context, "Composite foil disc: Pt 25.4 · Kapton 65 · Al 25.4 · Mylar 254 µm | planar Ø3 mm deposit",
                    new Point(14, nextHudY), 10.5, isLight ? Brushes.DarkSlateGray : Brushes.LightGray);
                nextHudY += 18.0;
            }
            if (vm?.GetGeometryWarningSummary() is { HasGeometryWarning: true } warning)
            {
                double legendCardX = w - 225.0 - 14.0;
                double maxBannerW = legendCardX >= 260.0
                    ? Math.Min(420.0, legendCardX - 28.0)
                    : Math.Min(420.0, w - 28.0);
                if (nextHudY + 56.0 < h - 90.0)
                {
                    LastWarningBadgeBounds = ViewportWarningOverlay.DrawBanner(
                        context, 14.0, nextHudY + 2.0, alignRight: false, maxBannerW,
                        warning.SummaryMessage, warning.Messages.Count, isLight);
                }
            }
            // Top-right: Floating Particle Legend HUD Card
            RenderParticleLegendCard(context, w, vm, isLight);

            // Bottom-right: Compact two-line Mouse Controls Guide flush right, safely clear of bottom-center HUD dock
            var guideBrush = isLight ? PaletteBrush(Color.Parse("#475569")) : PaletteBrush(Color.Parse("#94A3B8"));
            var guideLine1 = CreateFormattedText("L-Drag: Orbit · R-Drag: Pan", 10.5, guideBrush);
            var guideLine2 = CreateFormattedText("Wheel: Zoom · 2×Click: Reset", 10.5, guideBrush);
            double rightEdge = w - 14.0;
            double maxGuideW = Math.Max(guideLine1.Width, guideLine2.Width);
            double line2Y = h - (w < 850 ? 66.0 : 14.0) - guideLine2.Height;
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
            var cardBorder = GetPalettePen(isLight ? Color.FromArgb(200, 203, 213, 225) : Color.FromArgb(200, 51, 65, 85), 1.0);

            context.DrawRectangle(cardBg, cardBorder, new Rect(cardX, cardY, cardWidth, cardHeight), 6, 6);

            // Title & Hint
            DrawText(context, "Particle Tracks", new Point(cardX + 10, cardY + 6), 11.0, isLight ? PaletteBrush(Color.Parse("#0F172A")) : PaletteBrush(Color.Parse("#CBD5E1")), true);
            DrawText(context, "(Click row to filter)", new Point(cardX + 10, cardY + 20), 9.0, PaletteBrush(Color.Parse("#64748B")), false);

            context.DrawLine(GetPalettePen(isLight ? Color.FromArgb(120, 203, 213, 225) : Color.FromArgb(120, 51, 65, 85), 1.0),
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
                    context.DrawRectangle(null, GetParticlePen(activeColor, 1.2), boxRect, 3);
                    Color tickColor = isLight ? GetHighContrastTextColor(activeTextColor) : activeTextColor;
                    DrawText(context, "✓", new Point(boxX + 2.5, boxY - 1.5), 10.0, PaletteBrush(tickColor), true);
                }
                else
                {
                    context.FillRectangle(PaletteBrush(isLight ? Color.FromArgb(40, 203, 213, 225) : Color.FromArgb(40, 51, 65, 85)), boxRect, 3);
                    context.DrawRectangle(null, GetPalettePen(isLight ? Color.Parse("#94A3B8") : Color.Parse("#475569"), 1.0), boxRect, 3);
                }

                // Icon preview (line or dot)
                Point iconCenter = new Point(cardX + 37, curY + 11);
                if (isVisible)
                {
                    drawIcon(iconCenter);
                }
                else
                {
                    context.DrawLine(GetPalettePen(isLight ? Color.Parse("#94A3B8") : Color.Parse("#475569"), 1.2),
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
                context.DrawLine(GetParticlePen(gammaColor, legendGammaThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.5, 2.5);
            });

            // 2. Electron / Beta
            DrawFilterRow(1, showElectrons, "e⁻ Electron / Beta", electronColor, electronColor, pt =>
            {
                var brush = ParticleBrush(electronColor);
                context.DrawLine(GetParticlePen(electronColor, legendElectronThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.2, 2.2);
            });

            // 3. Positron
            DrawFilterRow(2, showPositrons, "e⁺ Positron", positronColor, positronColor, pt =>
            {
                var brush = ParticleBrush(positronColor);
                context.DrawLine(GetParticlePen(positronColor, legendPositronThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.2, 2.2);
            });

            // 4. Alpha / Recoil Ion
            DrawFilterRow(3, showAlphas, "α   Alpha / Recoil", alphaColor, alphaColor, pt =>
            {
                var brush = ParticleBrush(alphaColor);
                context.DrawLine(GetParticlePen(alphaColor, legendAlphaThick), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.5, 2.5);
            });

            // 5. Interaction Hit (Edep)
            DrawFilterRow(4, showHits, "◈  Hit Marker (Edep)", hitColor, hitColor, pt =>
            {
                var brush = ParticleBrush(hitColor);
                context.DrawEllipse(brush, null, pt, 3.2, 3.2);
                context.DrawEllipse(null, GetParticlePen(hitColor, 1.2), pt, 6.0, 6.0);
            });

            // 6. Source Emission Point
            DrawFilterRow(5, showSourcePoints, "✦  Source Emission Point", srcPtColor, srcPtColor, pt =>
            {
                var brush = ParticleBrush(srcPtColor);
                var pen = GetParticlePen(srcPtColor, 1.2);
                context.DrawEllipse(brush, null, pt, 3.0, 3.0);
                context.DrawLine(pen, new Point(pt.X - 5, pt.Y), new Point(pt.X + 5, pt.Y));
                context.DrawLine(pen, new Point(pt.X, pt.Y - 5), new Point(pt.X, pt.Y + 5));
            });
        }

        private FormattedText CreateFormattedText(string text, double fontSize, IBrush brush, bool bold = false)
        {
            if (brush is ISolidColorBrush solid)
            {
                Color resolvedColor = (_viewModel ?? DataContext as MainViewModel)?.ColorSettings.RenderTextColor(solid.Color)
                    ?? solid.Color;
                var key = new TextCacheKey(text, fontSize, ColorToKey(resolvedColor), bold);
                if (_textCache.TryGetValue(key, out var cached))
                    return cached;

                if (_textCache.Count >= 256)
                    _textCache.Clear();

                var created = new FormattedText(
                    text,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    bold ? s_hudTypefaceBold : s_hudTypefaceRegular,
                    fontSize,
                    GetCachedBrush(resolvedColor));
                _textCache[key] = created;
                return created;
            }

            return new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                bold ? s_hudTypefaceBold : s_hudTypefaceRegular,
                fontSize,
                brush);
        }

        private void DrawText(DrawingContext context, string text, Point origin, double fontSize, IBrush brush, bool bold = false)
        {
            context.DrawText(CreateFormattedText(text, fontSize, brush, bold), origin);
        }

        #endregion
    }
}
