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
        public bool ShowGammas { get; set; } = true;
        public bool ShowElectrons { get; set; } = true;
        public bool ShowPositrons { get; set; } = true;
        public bool ShowAlphas { get; set; } = true;
        public bool ShowHits { get; set; } = true;
        public bool ShowSourcePoints { get; set; } = true;

        static EventDisplay3DControl()
        {
            AffectsRender<EventDisplay3DControl>(BoundsProperty);
        }

        public EventDisplay3DControl()
        {
            ClipToBounds = true;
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

        public void ResetView()
        {
            _pitch = (float)(28.0 * Math.PI / 180.0);
            _yaw = (float)(45.0 * Math.PI / 180.0);
            var vm = _viewModel ?? (DataContext as MainViewModel);
            if (vm != null && vm.IsCountingRoom)
            {
                float dRoom = (float)Math.Max(1000.0, vm.EnvironmentRoomDistanceM * 1000.0);
                _cameraDistance = Math.Clamp(dRoom * 1.35f, 900.0f, 3500.0f);
            }
            else
            {
                _cameraDistance = vm != null && vm.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized")
                    ? (float)Math.Clamp(3.2*Math.Max(2*vm.CrystalBoundingRadiusMm,vm.CrystalAxialLengthMm)+vm.StandoffDistanceMm,65,1500) : 320.0f;
                if(vm?.UsesExpandedCoaxial == true) _cameraDistance=(float)(3.0*(vm.DetectorLengthMm+65+vm.StandoffDistanceMm));
                if(vm?.IsShieldEnclosure == true) _cameraDistance=Math.Max(650,_cameraDistance);
            }
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetTopView()
        {
            _pitch = (float)(85.0 * Math.PI / 180.0);
            _yaw = (float)Math.PI;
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
                _pitch = Math.Clamp(_pitch + (float)(dy * 0.012), -1.48f, 1.48f);
                InvalidateVisual();
            }
            else if (_isPanning)
            {
                // Pan along camera right and up directions in world space
                float panScale = _cameraDistance * 0.0018f;
                float sinYaw = (float)Math.Sin(_yaw);
                float cosYaw = (float)Math.Cos(_yaw);
                float sinPitch = (float)Math.Sin(_pitch);
                float cosPitch = (float)Math.Cos(_pitch);

                // Camera Right Vector (perpendicular to look and UnitZ)
                Vector3 right = new Vector3(cosYaw, -sinYaw, 0.0f);
                // Camera Up Vector in world
                Vector3 up = new Vector3(-sinPitch * sinYaw, -sinPitch * cosYaw, cosPitch);

                _panOffset += right * (float)(-dx * panScale) + up * (float)(dy * panScale);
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

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            float zoomFactor = e.Delta.Y > 0 ? 0.88f : 1.14f;
            _cameraDistance = Math.Clamp(_cameraDistance * zoomFactor, 30.0f, 8500.0f);
            InvalidateVisual();
        }

        private int? GetLegendRowAtPoint(Point pt, double width)
        {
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

        private CameraProjection BuildCamera(double width, double height, float zCenter)
        {
            Vector3 target = new Vector3(0.0f, 0.0f, zCenter) + _panOffset;

            float x = (float)(_cameraDistance * Math.Cos(_pitch) * Math.Sin(_yaw));
            float y = (float)(_cameraDistance * Math.Cos(_pitch) * Math.Cos(_yaw));
            float z = (float)(_cameraDistance * Math.Sin(_pitch));
            Vector3 cameraPos = target + new Vector3(x, y, z);
            Vector3 cameraUp = Vector3.UnitZ;

            var viewMatrix = Matrix4x4.CreateLookAt(cameraPos, target, cameraUp);
            float fov = (float)(44.0 * Math.PI / 180.0);
            float aspect = (float)(width / Math.Max(1.0, height));
            var projMatrix = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 1.0f, 20000.0f);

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

            var bounds = Bounds;
            double w = bounds.Width;
            double h = bounds.Height;
            if (w < 40 || h < 40) return;

            using var viewportClip = context.PushClip(new Rect(0, 0, w, h));

            // 1. Dark high-tech sci-fi canvas background
            var bgBrush = new SolidColorBrush(Color.Parse("#080D1A")); // Midnight Deep Slate
            context.FillRectangle(bgBrush, new Rect(0, 0, w, h));

            var vm = _viewModel ?? (DataContext as MainViewModel);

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
            double dWell = vm != null ? Math.Min(lCryst - 5.0, Math.Max(5.0, vm.WellDepthMm)) : 39.0;
            double rCore = vm != null ? Math.Min(rCryst - 3.0, Math.Max(2.0, vm.CoaxialCoreRadiusMm)) : 5.0;
            double dCore = vm != null ? Math.Min(lCryst - 5.0, Math.Max(5.0, vm.CoaxialCoreDepthMm)) : 50.0;

            float detX = (float)(vm?.DetectorXMm ?? 0.0);
            float detY = (float)(vm?.DetectorYMm ?? 0.0);
            float detZ = (float)(vm?.DetectorZMm ?? 0.0);

            // Compute vertical center for camera target
            bool inWell = vm != null && isWell && vm.SourceInWell;
            double bottomGap = Math.Max(0.5, standoff);
            double frontWindowZ = (lCryst / 2.0) + (isCoax ? ((vm?.UsesExpandedCoaxial == true ? vm.CoaxialOuterDeadLayerMm : 0.06) + 6.5 + (tWin > 0.01 ? tWin : 0.9)) : (tRef + tWin));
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
                    double tCu = 0.8;
                    double lCup = Math.Max(lCryst + 35.0, 105.0);
                    double gapSide = 6.2;
                    double gapFront = 6.5;
                    double tWinCf = (tWin > 0.01) ? tWin : 0.9;
                    double tSideCf = (tCas > 0.01) ? tCas : 1.6;

                    float rDeadOuter = (float)rCryst;
                    float zDeadTop = (float)(lCryst / 2.0);
                    float rCuOuter = (float)(rDeadOuter + tCu);
                    float zCupTop = zDeadTop;
                    float zCupBot = (float)(zCupTop - lCup);
                    float zHookBot = (float)(zCupBot - 3.0);

                    float rVac = (float)(rCuOuter + gapSide);
                    float zVacTop = (float)(zDeadTop + 0.06 + gapFront);
                    float zVacBot = (float)(zHookBot - 25.0);

                    float rCryoOuter = (float)(rVac + tSideCf);
                    float zCryoTop = (float)(zVacTop + tWinCf);
                    float zCryoBot = (float)(zVacBot - 0.9);

                    // 1. Outer Carbon Fiber Cryostat Can (Translucent cyan/slate composite)
                    var cfColor = Color.FromArgb(22, 14, 165, 233); // Translucent Sky/Cyan
                    AddCylinderFacets(backFacets, frontFacets, cam, rCryoOuter, zCryoBot, zCryoTop, cfColor, null, true, true, 28, detTransform);

                    // 2. Electrolytic Copper Mounting Cup (Warm bronze copper mantle + bottom hook)
                    var cuColor = Color.FromArgb(70, 180, 83, 9); // Warm bronze copper
                    // Cup side mantle enclosing crystal
                    AddCylinderFacets(backFacets, frontFacets, cam, rCuOuter, zCupBot, zCupTop, cuColor, null, false, false, 28, detTransform);
                    // Cup bottom hook
                    AddCylinderFacets(backFacets, frontFacets, cam, rCuOuter, zHookBot, zCupBot, cuColor, null, true, false, 24, detTransform);
                }
                else
                {
                    var casingColor = Color.FromArgb(20, 148, 163, 184); // Frosted subtle gray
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
                    var coaxColor = Color.FromArgb(32, 192, 132, 252); // Subtle violet core bore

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
                    var cuColor = Color.FromArgb(220, 234, 88, 12); // Warm Copper Orange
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
                        var wellColor = Color.FromArgb(30, 251, 191, 36); // Subtle amber well interior
                        AddCylinderFacets(backFacets, frontFacets, cam, rw, zwBot, zTop, wellColor, null, false, true, 24, detTransform);
                    }
                }
            }

            // --- C. Sample Source Geometry (Vial, Marinelli, Point/Disk) ---
            if (ShowSource && vm != null)
            {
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
                    float hVial = (float)Math.Max(5.0, vm.VialHeightMm);
                    float rVial = (float)Math.Max(2.0, vm.VialOuterRadiusMm);
                    if (inWell && rVial >= (float)rWell)
                    {
                        rVial = Math.Max(2.0f, (float)rWell - 0.5f);
                    }
                    float hFill = (float)Math.Min(hVial, Math.Max(1.0, vm.MatrixFillHeightMm));
                    Matrix4x4 vialLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hVial * 0.5f);
                    Matrix4x4 vialTransform = vialLocalTransform * detTransform;

                    // Outer Vial Wall (color adapts to container wall material)
                    var wallMat = vm.ContainerWallMaterial?.ToLowerInvariant() ?? "";
                    Color vialColor = wallMat.Contains("glass") || wallMat.Contains("pyrex")
                        ? Color.FromArgb(28, 16, 185, 129) // emerald glass
                        : wallMat.Contains("plexi") || wallMat.Contains("acrylic")
                            ? Color.FromArgb(32, 245, 158, 11) // amber acrylic
                            : wallMat.Contains("al") || wallMat.Contains("metal") || wallMat.Contains("steel")
                                ? Color.FromArgb(40, 148, 163, 184) // silver metal
                                : wallMat.Contains("teflon") || wallMat.Contains("ptfe")
                                    ? Color.FromArgb(35, 241, 245, 249) // white teflon
                                    : Color.FromArgb(25, 56, 189, 248); // polyethylene blue

                    AddCylinderFacets(backFacets, frontFacets, cam, rVial, -hVial * 0.5f, hVial * 0.5f, vialColor, null, true, true, 24, vialTransform);

                    // Liquid Matrix Fill
                    var liquidColor = Color.FromArgb(35, 56, 189, 248); // Translucent Water Blue
                    AddCylinderFacets(backFacets, frontFacets, cam, rVial * 0.94f, -hVial * 0.5f, -hVial * 0.5f + hFill, liquidColor, null, true, true, 24, vialTransform);
                }
                else if (geom == "marinelli")
                {
                    float zBase = (float)(frontWindowZ - vm.MarinelliWellDepthMm + standoff + srcZOffset);
                    float hMar = (float)Math.Max(10.0, vm.MarinelliTotalHeightMm);
                    float rMar = (float)Math.Max(10.0, vm.MarinelliOuterRadiusMm);
                    float rWellMar = (float)(vm.CrystalBoundingRadiusMm + (isCoax ? 2.0 : vm.ReflectorThicknessMm) + vm.CasingThicknessMm + vm.MarinelliAnnularGapMm);
                    float hWellMar = (float)vm.MarinelliWellDepthMm;
                    Matrix4x4 marLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hMar * 0.5f);
                    Matrix4x4 marTransform = marLocalTransform * detTransform;

                    var marWallMat = vm.ContainerWallMaterial?.ToLowerInvariant() ?? "";
                    Color marColor = marWallMat.Contains("plexi") || marWallMat.Contains("acrylic")
                        ? Color.FromArgb(35, 245, 158, 11)
                        : Color.FromArgb(30, 56, 189, 248);

                    AddCylinderFacets(backFacets, frontFacets, cam, rMar, -hMar * 0.5f, hMar * 0.5f, marColor, null, true, true, 28, marTransform);
                    AddCylinderFacets(backFacets, frontFacets, cam, rWellMar, -hMar * 0.5f, -hMar * 0.5f + hWellMar, marColor, null, false, true, 24, marTransform);
                }
                else
                {
                    // Point / Disk / Encapsulated Check Source
                    float zBase = (float)(inWell ? ((lCryst / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));

                    if (vm.EncapsulationEnabled)
                    {
                        float rBody = (float)Math.Max(1.0, vm.EncapsulationBodyDiameterMm / 2.0);
                        float hBody = (float)Math.Max(0.5, vm.EncapsulationBodyThicknessMm);
                        float rWellCoin = (float)Math.Min(rBody - 0.2, Math.Max(0.5, vm.EncapsulationWellDiameterMm / 2.0));
                        float rAct = (float)Math.Min(rWellCoin - 0.1, Math.Max(0.2, vm.EncapsulationActiveDiameterMm / 2.0));
                        float hAct = (float)Math.Max(0.05, vm.EncapsulationActiveThicknessMm);
                        float hWin = (float)Math.Max(0.0, vm.EncapsulationWindowThicknessMm);
                        float hBack = (float)Math.Max(0.0, vm.EncapsulationBackingThicknessMm);

                        Matrix4x4 invertRot = vm.EncapsulationInverted ? Matrix4x4.CreateRotationY((float)Math.PI) : Matrix4x4.Identity;
                        Matrix4x4 coinLocalTransform = invertRot * srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase);
                        Matrix4x4 coinTransform = coinLocalTransform * detTransform;

                        // Body color by material
                        string bodyMat = vm.EncapsulationBodyMaterial?.ToLowerInvariant() ?? "";
                        Color bodyColor = bodyMat.Contains("plexi") || bodyMat.Contains("pmma") || bodyMat.Contains("acrylic")
                            ? Color.FromArgb(45, 245, 158, 11) // Amber acrylic
                            : bodyMat.Contains("al") || bodyMat.Contains("steel") || bodyMat.Contains("metal")
                                ? Color.FromArgb(60, 148, 163, 184) // Metal silver
                                : bodyMat.Contains("filter") || bodyMat.Contains("paper")
                                    ? Color.FromArgb(50, 241, 245, 249)
                                    : Color.FromArgb(40, 56, 189, 248); // Polyethylene / plastic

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

                        // 3. Active Core Layer (Bright Red Active Spot)
                        var actColor = Color.FromArgb(220, 239, 68, 68); // Glowing red active deposit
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
                        float rDisk = (float)Math.Max(1.0, vm.SourceDiskRadiusMm);
                        float hDisk = 0.5f; // Thin disk
                        Matrix4x4 diskLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase);
                        Matrix4x4 diskTransform = diskLocalTransform * detTransform;
                        var diskColor = Color.FromArgb(200, 239, 68, 68); // Red
                        AddCylinderFacets(backFacets, frontFacets, cam, rDisk, -hDisk * 0.5f, hDisk * 0.5f, diskColor, null, true, true, 24, diskTransform);
                    }
                }
            }

            // --- D. Surrounding Environmental Enclosure (Lead Shield, Graded Liners, or Counting Bench) ---
            bool showShield = (vm?.ShowShieldEnclosure ?? ShowShieldEnclosure) && ShowShieldEnclosure;
            if (showShield && vm != null)
            {
                if (vm.IsShieldEnclosure)
                {
                    float rDetMax = (float)(rCryst + tRef + tCas);
                    if (isCoax) rDetMax = (float)(rCryst + 2.0 + tCas);
                    if (vm.SourceGeometry == "marinelli")
                    {
                        float rMar = (float)Math.Max(rDetMax + 10.0, vm.MarinelliOuterRadiusMm);
                        rDetMax = Math.Max(rDetMax, rMar);
                    }
                    else if (vm.SourceGeometry == "cylinder_vial")
                    {
                        rDetMax = Math.Max(rDetMax, (float)vm.VialOuterRadiusMm);
                    }
                    float rCav = (float)Math.Max(rDetMax + 15.0, vm.EnvironmentCavityRadiusMm);

                    float zDetBot = (float)(-lCryst / 2.0 - tRef - tCas);
                    if (isCoax) zDetBot = (float)(-lCryst / 2.0 - 5.0);
                    float zSourceTop = (float)(frontWindowZ + standoff + 20.0);
                    if (vm.SourceGeometry == "cylinder_vial")
                    {
                        float zVialBase = (float)(inWell ? (frontWindowZ - dWell + bottomGap) : (frontWindowZ + standoff));
                        zSourceTop = zVialBase + (float)vm.VialHeightMm;
                    }
                    else if (vm.SourceGeometry == "marinelli")
                    {
                        zSourceTop = (float)(frontWindowZ + standoff + vm.MarinelliTotalHeightMm);
                        float zMarBot = (float)(frontWindowZ + standoff - vm.MarinelliWellDepthMm);
                        zDetBot = Math.Min(zDetBot, zMarBot - 10.0f);
                    }

                    float zCavBot = Math.Min(-150.0f, zDetBot - 25.0f);
                    float zCavTop = Math.Max(180.0f, zSourceTop + 40.0f);

                    float tCu = (float)Math.Max(0.0, vm.EnvironmentCopperThicknessMm);
                    float tSn = (float)Math.Max(0.0, vm.EnvironmentTinThicknessMm);
                    float tPb = (float)Math.Max(0.0, vm.EnvironmentLeadThicknessMm);

                    float visCu = tCu > 0 ? Math.Max(tCu, 2.5f) : 0.0f;
                    float visSn = tSn > 0 ? Math.Max(tSn, 3.0f) : 0.0f;

                    float curR = rCav;
                    float curZBot = zCavBot;
                    float curZTop = zCavTop;

                    // 0. Inner Cavity / Interior Void Boundary for Standard Lead Castle
                    // Renders a subtle translucent inner surface when no Cu/Sn liners are present
                    if (tCu <= 0.01f && tSn <= 0.01f)
                    {
                        var cavityColor = Color.FromArgb(20, 100, 116, 139); // Subtle translucent slate inner cavity surface
                        AddCylinderFacets(backFacets, frontFacets, cam, rCav, zCavBot, zCavTop, cavityColor, null, true, true, 28);
                    }

                    // 1. Innermost Liner: Copper (Cu) - Translucent Bronze/Orange
                    if (tCu > 0.01f)
                    {
                        float rCuOut = curR + visCu;
                        float zCuBot = curZBot - visCu;
                        float zCuTop = curZTop + visCu;
                        var cuColor = Color.FromArgb(28, 217, 119, 6); // Amber/Bronze
                        AddCylinderFacets(backFacets, frontFacets, cam, rCuOut, zCuBot, zCuTop, cuColor, null, true, true, 28);
                        curR = rCuOut;
                        curZBot = zCuBot;
                        curZTop = zCuTop;
                    }

                    // 2. Intermediate Liner: Tin (Sn) - Translucent Silver
                    if (tSn > 0.01f)
                    {
                        float rSnOut = curR + visSn;
                        float zSnBot = curZBot - visSn;
                        float zSnTop = curZTop + visSn;
                        var snColor = Color.FromArgb(24, 203, 213, 225); // Silver/Slate
                        AddCylinderFacets(backFacets, frontFacets, cam, rSnOut, zSnBot, zSnTop, snColor, null, true, true, 28);
                        curR = rSnOut;
                        curZBot = zSnBot;
                        curZTop = zSnTop;
                    }

                    // 3. Outermost Shell: Virgin Lead (Pb) - Translucent Dark Slate
                    if (tPb > 0.01f)
                    {
                        float rPbOut = curR + tPb;
                        float zPbBot = curZBot - tPb;
                        float zPbTop = curZTop + tPb;
                        var pbColor = Color.FromArgb(26, 51, 65, 85); // Slate 700 subtle translucency
                        AddCylinderFacets(backFacets, frontFacets, cam, rPbOut, zPbBot, zPbTop, pbColor, null, true, true, 32);
                    }
                }
                if (vm.IsCountingRoom)
                {
                    float zDetBot = (float)(-lCryst / 2.0 - tRef - tCas);
                    if (isCoax) zDetBot = (float)(-lCryst / 2.0 - 5.0);
                    AddCountingRoomFacets(backFacets, frontFacets, cam, vm, zDetBot);
                }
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
            if (ShowHousing && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
            {
                float rCas = (float)(rCryst + (isCoax ? 2.0 : tRef) + tCas);
                bool enablePmt = vm?.EnablePmtBackscatter ?? true;
                float lPmt = (float)(enablePmt ? Math.Max(5.0, vm?.PmtLengthMm ?? 20.0) : 0.0);
                float zCasBot = (float)(-lCryst / 2.0 - (isCoax ? 5.0 : (tLg + (!isCoax && enablePmt ? lPmt : 0.0))) - tCas);
                float zCasTop = (float)(lCryst / 2.0 + (isCoax ? (3.0 + tWin) : (tRef + tWin)));
                var casingPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 148, 163, 184)), 1.2, dashStyle: DashStyle.Dash);
                DrawCylinderContours(context, cam, rCas, zCasBot, zCasTop, casingPen, detTransform);

                if (!isCoax)
                {
                    if (tLg > 0.05)
                    {
                        var lgPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 56, 189, 248)), 1.2);
                        float rLg = (float)(rCryst + tRef);
                        float zLgTop = (float)(-lCryst / 2.0);
                        float zLgBot = (float)(zLgTop - tLg);
                        DrawCylinderContours(context, cam, rLg, zLgBot, zLgTop, lgPen, detTransform);
                    }

                    if (enablePmt && lPmt > 0.1f)
                    {
                        var pmtPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 100, 116, 139)), 1.2);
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
                    var wellPen = new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 1.6);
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
                        var bulletPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 192, 132, 252)), 1.2, dashStyle: DashStyle.Dash);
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

                    var coaxPen = new Pen(new SolidColorBrush(Color.Parse("#A855F7")), 1.6);
                    DrawCylinderContours(context, cam, rc, zBot, zcChord, coaxPen, detTransform);
                    Draw3DCircle(context, cam, new Vector3(0, 0, zcApex), 0.5f, coaxPen, transform: detTransform);

                    // Central Copper Contact Pin contour
                    var cuPen = new Pen(new SolidColorBrush(Color.Parse("#EA580C")), 1.4);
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
            if (showShield && vm != null)
            {
                if (vm.IsShieldEnclosure)
                {
                    float rDetMax = (float)(rCryst + tRef + tCas);
                    if (isCoax) rDetMax = (float)(rCryst + 2.0 + tCas);
                    if (vm.SourceGeometry == "marinelli")
                        rDetMax = Math.Max(rDetMax, (float)Math.Max(rDetMax + 10.0, vm.MarinelliOuterRadiusMm));
                    else if (vm.SourceGeometry == "cylinder_vial")
                        rDetMax = Math.Max(rDetMax, (float)vm.VialOuterRadiusMm);
                    float rCav = (float)Math.Max(rDetMax + 15.0, vm.EnvironmentCavityRadiusMm);

                    float zDetBot = (float)(-lCryst / 2.0 - tRef - tCas);
                    if (isCoax) zDetBot = (float)(-lCryst / 2.0 - 5.0);
                    float zSourceTop = (float)(frontWindowZ + standoff + 20.0);
                    if (vm.SourceGeometry == "cylinder_vial")
                    {
                        float zVialBase = (float)(inWell ? (frontWindowZ - dWell + bottomGap) : (frontWindowZ + standoff));
                        zSourceTop = zVialBase + (float)vm.VialHeightMm;
                    }
                    else if (vm.SourceGeometry == "marinelli")
                    {
                        zSourceTop = (float)(frontWindowZ + standoff + vm.MarinelliTotalHeightMm);
                        float zMarBot = (float)(frontWindowZ + standoff - vm.MarinelliWellDepthMm);
                        zDetBot = Math.Min(zDetBot, zMarBot - 10.0f);
                    }

                    float zCavBot = Math.Min(-150.0f, zDetBot - 25.0f);
                    float zCavTop = Math.Max(180.0f, zSourceTop + 40.0f);

                    float tCu = (float)Math.Max(0.0, vm.EnvironmentCopperThicknessMm);
                    float tSn = (float)Math.Max(0.0, vm.EnvironmentTinThicknessMm);
                    float tPb = (float)Math.Max(0.0, vm.EnvironmentLeadThicknessMm);

                    float visCu = tCu > 0 ? Math.Max(tCu, 2.5f) : 0.0f;
                    float visSn = tSn > 0 ? Math.Max(tSn, 3.0f) : 0.0f;

                    float rPbOut = rCav + visCu + visSn + tPb;
                    float zPbBot = zCavBot - visCu - visSn - tPb;
                    float zPbTop = zCavTop + visCu + visSn + tPb;

                    // 1. Inner Cavity / Interior Void Wireframe Contours
                    if (tCu <= 0.01f && tSn <= 0.01f)
                    {
                        // Standard Lead Castle: Render clear dashed contours for the internal void boundary
                        var cavityPen = new Pen(new SolidColorBrush(Color.FromArgb(145, 148, 163, 184)), 1.2, dashStyle: DashStyle.Dash);
                        DrawCylinderContours(context, cam, rCav, zCavBot, zCavTop, cavityPen);
                    }
                    else
                    {
                        // Graded Shielding: Render inner liner contours
                        if (tCu > 0.01f)
                        {
                            var cuPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 217, 119, 6)), 1.2, dashStyle: DashStyle.Dash);
                            DrawCylinderContours(context, cam, rCav + visCu, zCavBot - visCu, zCavTop + visCu, cuPen);
                        }
                        if (tSn > 0.01f)
                        {
                            var snPen = new Pen(new SolidColorBrush(Color.FromArgb(130, 203, 213, 225)), 1.2, dashStyle: DashStyle.Dash);
                            DrawCylinderContours(context, cam, rCav + visCu + visSn, zCavBot - visCu - visSn, zCavTop + visCu + visSn, snPen);
                        }
                    }

                    // 2. Outermost Lead Shell Contours
                    var leadPen = new Pen(new SolidColorBrush(Color.FromArgb(90, 100, 116, 139)), 1.2, dashStyle: DashStyle.Dash);
                    DrawCylinderContours(context, cam, rPbOut, zPbBot, zPbTop, leadPen);
                }
                if (vm.IsCountingRoom)
                {
                    float zDetBot = (float)(-lCryst / 2.0 - tRef - tCas);
                    if (isCoax) zDetBot = (float)(-lCryst / 2.0 - 5.0);
                    DrawCountingRoomWireframe(context, cam, vm, zDetBot);
                }
            }

            // 8. 3D Orientation Gizmo (Corner Compass)
            RenderAxisGizmo(context, cam, w, h);

            // 9. 2D HUD Information Overlay
            RenderHudOverlay(context, vm, w, h);
        }

        #endregion

        #region 3D Primitive & Facet Rendering Helpers

        private (Color fillColor, Pen contourPen) GetCrystalTheme(MainViewModel? vm)
        {
            if(vm != null && vm.DetectorMaterial != "G4_Ge" && vm.DetectorMaterial != "G4_SODIUM_IODIDE" && GammaSandbox.Models.DetectorLibrary.TryGetMaterial(vm.DetectorMaterial,out var info))
            {
                var color=Color.Parse(info.Fill);
                return (Color.FromArgb(40,color.R,color.G,color.B),new Pen(new SolidColorBrush(Color.Parse(info.Outline)),1.8));
            }
            if(vm?.DetectorMaterial == "G4_Ge") return (Color.FromArgb(40,168,85,247),new Pen(new SolidColorBrush(Color.Parse("#9333EA")),1.8));
            if(vm == null || vm.DetectorMaterial == "G4_SODIUM_IODIDE") return (Color.FromArgb(40,245,158,11),new Pen(new SolidColorBrush(Color.Parse("#D97706")),1.8));
            return (Color.FromArgb(40,148,163,184),new Pen(Brushes.SlateGray,1.8));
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
                    var brush = new SolidColorBrush(Color.FromArgb(baseColor.A, r, g, b));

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
                    var brush = new SolidColorBrush(Color.FromArgb(baseColor.A, r, g, b));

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
                    var brush = new SolidColorBrush(Color.FromArgb(baseColor.A, r, g, b));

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
                    var brush = new SolidColorBrush(Color.FromArgb(baseColor.A, r, g, b));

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
                var normal = transform.HasValue ? Vector3.TransformNormal(localNormal,transform.Value) : localNormal;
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
                    var brush = new SolidColorBrush(Color.FromArgb(baseColor.A, r, g, b));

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
            Pen pen)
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

            (int, int)[] edges = new[]
            {
                (0, 1), (1, 2), (2, 3), (3, 0), // bottom
                (4, 5), (5, 6), (6, 7), (7, 4), // top
                (0, 4), (1, 5), (2, 6), (3, 7)  // verticals
            };

            foreach (var (i1, i2) in edges)
            {
                if (cam.Project(v[i1], out Point p1, out _) && cam.Project(v[i2], out Point p2, out _))
                {
                    context.DrawLine(pen, p1, p2);
                }
            }
        }

        private void AddCountingRoomFacets(
            List<RenderFacet> backFacets,
            List<RenderFacet> frontFacets,
            CameraProjection cam,
            MainViewModel vm,
            float zDetBot)
        {
            float tTable = (float)Math.Max(5.0, vm.EnvironmentTableThicknessMm);
            float wTable = (float)Math.Max(200.0, vm.EnvironmentTableWidthMm);

            float thetaDet = (float)(vm.DetectorTiltThetaDeg * Math.PI / 180.0);
            bool isLyingDown = Math.Abs(thetaDet - Math.PI / 2.0) < 0.25f;

            float xTableMin, xTableMax, yTableMin, yTableMax, zTableTop, zTableBot;

            if (vm.IsShieldEnclosure)
            {
                float totalRadius = (float)vm.CrystalBoundingRadiusMm;
                float rCav = (float)Math.Max(totalRadius + 15.0, vm.EnvironmentCavityRadiusMm);
                float zCavBot = Math.Min(-150.0f, zDetBot - 25.0f);
                float tCu = (float)Math.Max(0.0, vm.EnvironmentCopperThicknessMm);
                float tSn = (float)Math.Max(0.0, vm.EnvironmentTinThicknessMm);
                float tPb = (float)Math.Max(0.0, vm.EnvironmentLeadThicknessMm);
                float visCu = tCu > 0 ? Math.Max(tCu, 2.5f) : 0.0f;
                float visSn = tSn > 0 ? Math.Max(tSn, 3.0f) : 0.0f;
                float rPbOut = rCav + visCu + visSn + tPb;
                float zPbBot = zCavBot - visCu - visSn - tPb;

                zTableTop = zPbBot - 1.0f;
                zTableBot = zTableTop - tTable;
                float lTable = Math.Max(wTable, rPbOut * 2.0f + 100.0f);
                xTableMin = -lTable / 2.0f;
                xTableMax = lTable / 2.0f;
                yTableMin = -lTable / 2.0f;
                yTableMax = lTable / 2.0f;
            }
            else if (isLyingDown)
            {
                float rDetMax = (float)(vm.CrystalBoundingRadiusMm + vm.ReflectorThicknessMm + vm.CasingThicknessMm);
                if (vm.IsCoaxial) rDetMax = (float)(vm.CrystalBoundingRadiusMm + 2.0 + vm.CasingThicknessMm);
                zTableTop = -rDetMax - 2.0f;
                zTableBot = zTableTop - tTable;

                float standoff = (float)Math.Max(0.0, vm.StandoffDistanceMm);
                float lDet = (float)vm.CrystalAxialLengthMm;
                float xCenter = (float)(lDet * 0.25 + standoff * 0.5);
                float xLength = Math.Max(wTable, lDet + standoff + 300.0f);
                xTableMin = xCenter - xLength / 2.0f;
                xTableMax = xCenter + xLength / 2.0f;
                yTableMin = -wTable / 2.0f;
                yTableMax = wTable / 2.0f;
            }
            else
            {
                zTableTop = zDetBot - 2.0f;
                zTableBot = zTableTop - tTable;
                xTableMin = -wTable / 2.0f;
                xTableMax = wTable / 2.0f;
                yTableMin = -wTable / 2.0f;
                yTableMax = wTable / 2.0f;
            }

            // Room physical dimensions (identical to Geant4 DetectorConstruction.cc)
            float dRoom = (float)Math.Max(1000.0, vm.EnvironmentRoomDistanceM * 1000.0);
            float tWall = (float)Math.Max(50.0, vm.EnvironmentWallThicknessMm);

            // 1. Aluminum Tabletop
            var tableColor = Color.FromArgb(55, 100, 116, 139); // Slate 500 aluminum
            AddBoxFacets(backFacets, frontFacets, cam, xTableMin, xTableMax, yTableMin, yTableMax, zTableBot, zTableTop, tableColor);

            // 2. Table Support Legs (extending from underside of tabletop down to concrete floor at -dRoom)
            float legSize = 32.0f;
            var legColor = Color.FromArgb(48, 71, 85, 105);

            AddBoxFacets(backFacets, frontFacets, cam, xTableMin + 20.0f, xTableMin + 20.0f + legSize, yTableMin + 20.0f, yTableMin + 20.0f + legSize, -dRoom, zTableBot, legColor);
            AddBoxFacets(backFacets, frontFacets, cam, xTableMax - 20.0f - legSize, xTableMax - 20.0f, yTableMin + 20.0f, yTableMin + 20.0f + legSize, -dRoom, zTableBot, legColor);
            AddBoxFacets(backFacets, frontFacets, cam, xTableMin + 20.0f, xTableMin + 20.0f + legSize, yTableMax - 20.0f - legSize, yTableMax - 20.0f, -dRoom, zTableBot, legColor);
            AddBoxFacets(backFacets, frontFacets, cam, xTableMax - 20.0f - legSize, xTableMax - 20.0f, yTableMax - 20.0f - legSize, yTableMax - 20.0f, -dRoom, zTableBot, legColor);

            // 3. Concrete Floor Slab (Floor top surface exactly at Z = -dRoom, seamlessly attached to all 4 walls)
            var concreteFloorColor = Color.FromArgb(42, 120, 113, 108); // Warm Stone 600
            AddBoxFacets(backFacets, frontFacets, cam, -dRoom, dRoom, -dRoom, dRoom, -dRoom - tWall, -dRoom, concreteFloorColor);

            // 4. Camera-Adaptive Cutaway Concrete Walls:
            // Background walls (behind the scene relative to camera) are rendered in solid/translucent facets.
            // Foreground walls (between camera and scene) are cut away so interior is fully visible from any orbit angle.
            Vector3 toCam = cam.CameraPos - cam.CameraTarget;
            var wallColor = Color.FromArgb(32, 120, 113, 108);

            // West Wall (-X): Center at (-dRoom, 0, 0). Visible when camera is in positive X
            if (toCam.X > -0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, -dRoom, -dRoom, dRoom, -dRoom, dRoom, wallColor);
            }

            // East Wall (+X): Center at (+dRoom, 0, 0). Visible when camera is in negative X
            if (toCam.X < 0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, dRoom, dRoom + tWall, -dRoom, dRoom, -dRoom, dRoom, wallColor);
            }

            // South Wall (-Y): Center at (0, -dRoom, 0). Visible when camera is in positive Y
            if (toCam.Y > -0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, dRoom + tWall, -dRoom - tWall, -dRoom, -dRoom, dRoom, wallColor);
            }

            // North Wall (+Y): Center at (0, +dRoom, 0). Visible when camera is in negative Y
            if (toCam.Y < 0.05f * dRoom)
            {
                AddBoxFacets(backFacets, frontFacets, cam, -dRoom - tWall, dRoom + tWall, dRoom, dRoom + tWall, -dRoom, dRoom, wallColor);
            }
        }

        private void DrawCountingRoomWireframe(
            DrawingContext context,
            CameraProjection cam,
            MainViewModel vm,
            float zDetBot)
        {
            float tTable = (float)Math.Max(5.0, vm.EnvironmentTableThicknessMm);
            float wTable = (float)Math.Max(200.0, vm.EnvironmentTableWidthMm);

            float thetaDet = (float)(vm.DetectorTiltThetaDeg * Math.PI / 180.0);
            bool isLyingDown = Math.Abs(thetaDet - Math.PI / 2.0) < 0.25f;

            float xTableMin, xTableMax, yTableMin, yTableMax, zTableTop, zTableBot;

            if (vm.IsShieldEnclosure)
            {
                float totalRadius = (float)vm.CrystalBoundingRadiusMm;
                float rCav = (float)Math.Max(totalRadius + 15.0, vm.EnvironmentCavityRadiusMm);
                float zCavBot = Math.Min(-150.0f, zDetBot - 25.0f);
                float tCu = (float)Math.Max(0.0, vm.EnvironmentCopperThicknessMm);
                float tSn = (float)Math.Max(0.0, vm.EnvironmentTinThicknessMm);
                float tPb = (float)Math.Max(0.0, vm.EnvironmentLeadThicknessMm);
                float visCu = tCu > 0 ? Math.Max(tCu, 2.5f) : 0.0f;
                float visSn = tSn > 0 ? Math.Max(tSn, 3.0f) : 0.0f;
                float rPbOut = rCav + visCu + visSn + tPb;
                float zPbBot = zCavBot - visCu - visSn - tPb;

                zTableTop = zPbBot - 1.0f;
                zTableBot = zTableTop - tTable;
                float lTable = Math.Max(wTable, rPbOut * 2.0f + 100.0f);
                xTableMin = -lTable / 2.0f;
                xTableMax = lTable / 2.0f;
                yTableMin = -lTable / 2.0f;
                yTableMax = lTable / 2.0f;
            }
            else if (isLyingDown)
            {
                float rDetMax = (float)(vm.CrystalBoundingRadiusMm + vm.ReflectorThicknessMm + vm.CasingThicknessMm);
                if (vm.IsCoaxial) rDetMax = (float)(vm.CrystalBoundingRadiusMm + 2.0 + vm.CasingThicknessMm);
                zTableTop = -rDetMax - 2.0f;
                zTableBot = zTableTop - tTable;

                float standoff = (float)Math.Max(0.0, vm.StandoffDistanceMm);
                float lDet = (float)vm.CrystalAxialLengthMm;
                float xCenter = (float)(lDet * 0.25 + standoff * 0.5);
                float xLength = Math.Max(wTable, lDet + standoff + 300.0f);
                xTableMin = xCenter - xLength / 2.0f;
                xTableMax = xCenter + xLength / 2.0f;
                yTableMin = -wTable / 2.0f;
                yTableMax = wTable / 2.0f;
            }
            else
            {
                zTableTop = zDetBot - 2.0f;
                zTableBot = zTableTop - tTable;
                xTableMin = -wTable / 2.0f;
                xTableMax = wTable / 2.0f;
                yTableMin = -wTable / 2.0f;
                yTableMax = wTable / 2.0f;
            }

            float dRoom = (float)Math.Max(1000.0, vm.EnvironmentRoomDistanceM * 1000.0);
            float tWall = (float)Math.Max(50.0, vm.EnvironmentWallThicknessMm);

            // 1. Tabletop Wireframe
            var tablePen = new Pen(new SolidColorBrush(Color.FromArgb(160, 148, 163, 184)), 1.2);
            DrawBoxWireframe(context, cam, xTableMin, xTableMax, yTableMin, yTableMax, zTableBot, zTableTop, tablePen);

            // 2. 4 Table Legs Wireframe (connecting tabletop to floor at -dRoom)
            float legSize = 32.0f;
            var legPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 148, 163, 184)), 1.0);

            DrawBoxWireframe(context, cam, xTableMin + 20.0f, xTableMin + 20.0f + legSize, yTableMin + 20.0f, yTableMin + 20.0f + legSize, -dRoom, zTableBot, legPen);
            DrawBoxWireframe(context, cam, xTableMax - 20.0f - legSize, xTableMax - 20.0f, yTableMin + 20.0f, yTableMin + 20.0f + legSize, -dRoom, zTableBot, legPen);
            DrawBoxWireframe(context, cam, xTableMin + 20.0f, xTableMin + 20.0f + legSize, yTableMax - 20.0f - legSize, yTableMax - 20.0f, -dRoom, zTableBot, legPen);
            DrawBoxWireframe(context, cam, xTableMax - 20.0f - legSize, xTableMax - 20.0f, yTableMax - 20.0f - legSize, yTableMax - 20.0f, -dRoom, zTableBot, legPen);

            // 3. Concrete Floor Slab Wireframe
            var floorPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 168, 162, 158)), 1.2);
            DrawBoxWireframe(context, cam, -dRoom, dRoom, -dRoom, dRoom, -dRoom - tWall, -dRoom, floorPen);

            // 4. Floor Expansion Grid Seams (subtle grid every 600 mm on floor surface)
            var seamPen = new Pen(new SolidColorBrush(Color.FromArgb(45, 168, 162, 158)), 1.0, dashStyle: DashStyle.Dash);
            for (float g = -dRoom + 600.0f; g < dRoom; g += 600.0f)
            {
                if (cam.Project(new Vector3(g, -dRoom, -dRoom), out Point pX1, out _) &&
                    cam.Project(new Vector3(g, dRoom, -dRoom), out Point pX2, out _))
                {
                    context.DrawLine(seamPen, pX1, pX2);
                }

                if (cam.Project(new Vector3(-dRoom, g, -dRoom), out Point pY1, out _) &&
                    cam.Project(new Vector3(dRoom, g, -dRoom), out Point pY2, out _))
                {
                    context.DrawLine(seamPen, pY1, pY2);
                }
            }

            // 5. Room Structural Framing (4 vertical corner columns & ceiling cornice)
            var framePen = new Pen(new SolidColorBrush(Color.FromArgb(75, 148, 163, 184)), 1.0, dashStyle: DashStyle.Dash);

            Vector3 cSW_bot = new Vector3(-dRoom, -dRoom, -dRoom);
            Vector3 cSW_top = new Vector3(-dRoom, -dRoom, dRoom);
            Vector3 cSE_bot = new Vector3(dRoom, -dRoom, -dRoom);
            Vector3 cSE_top = new Vector3(dRoom, -dRoom, dRoom);
            Vector3 cNE_bot = new Vector3(dRoom, dRoom, -dRoom);
            Vector3 cNE_top = new Vector3(dRoom, dRoom, dRoom);
            Vector3 cNW_bot = new Vector3(-dRoom, dRoom, -dRoom);
            Vector3 cNW_top = new Vector3(-dRoom, dRoom, dRoom);

            void DrawLine3D(Vector3 v1, Vector3 v2, Pen p)
            {
                if (cam.Project(v1, out Point p1, out _) && cam.Project(v2, out Point p2, out _))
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

        private void DrawCylinderContours(DrawingContext context, CameraProjection cam, float radius, float zBottom, float zTop, Pen pen, Matrix4x4? transform = null)
        {
            // 1. Top and bottom circular rims
            Draw3DCircle(context, cam, new Vector3(0, 0, zTop), radius, pen, transform: transform);
            Draw3DCircle(context, cam, new Vector3(0, 0, zBottom), radius, pen, transform: transform);

            // 2. Silhouette generator lines
            float dx = cam.CameraPos.X;
            float dy = cam.CameraPos.Y;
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

                if (cam.Project(pL1, out Point sL1, out _) && cam.Project(pL2, out Point sL2, out _))
                {
                    context.DrawLine(pen, sL1, sL2);
                }

                if (cam.Project(pR1, out Point sR1, out _) && cam.Project(pR2, out Point sR2, out _))
                {
                    context.DrawLine(pen, sR1, sR2);
                }
            }
        }

        private void RenderSourceContoursAndMarkers(DrawingContext context, CameraProjection cam, MainViewModel vm, double frontWindowZ)
        {
            string geom = vm.SourceGeometry;
            double standoff = Math.Max(0.0, vm.StandoffDistanceMm);
            bool inWell = vm.IsWellType && vm.SourceInWell;
            double dWell = Math.Min(vm.CrystalAxialLengthMm - 5.0, Math.Max(5.0, vm.WellDepthMm));
            double rWell = Math.Min(vm.CrystalBoundingRadiusMm - 2.0, Math.Max(2.0, vm.WellRadiusMm));
            double bottomGap = Math.Max(0.5, standoff);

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

            if (geom == "point_disk")
            {
                float zDiskLocal = (float)(inWell ? ((vm.CrystalAxialLengthMm / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
                float rDisk = (float)Math.Max(1.0, vm.SourceDiskRadiusMm);
                if (inWell && rDisk >= (float)rWell)
                {
                    rDisk = Math.Max(1.0f, (float)rWell - 0.5f);
                }

                Matrix4x4 diskLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zDiskLocal);
                Matrix4x4 diskTransform = diskLocalTransform * detTransform;

                var diskPen = new Pen(new SolidColorBrush(Color.Parse("#EF4444")), 2.0); // Red 500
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
                    context.DrawEllipse(new SolidColorBrush(Color.Parse("#F87171")), null, pCenter, 4, 4);
                }
            }
            else if (geom == "cylinder_vial")
            {
                float zBaseLocal = (float)(inWell ? ((vm.CrystalAxialLengthMm / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
                float hVial = (float)Math.Max(5.0, vm.VialHeightMm);
                float rVial = (float)Math.Max(2.0, vm.VialOuterRadiusMm);
                if (inWell && rVial >= (float)rWell)
                {
                    rVial = Math.Max(2.0f, (float)rWell - 0.5f);
                }
                float hFill = (float)Math.Min(hVial, Math.Max(1.0, vm.MatrixFillHeightMm));
                Matrix4x4 vialLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBaseLocal + hVial * 0.5f);
                Matrix4x4 vialTransform = vialLocalTransform * detTransform;

                var vialPen = new Pen(new SolidColorBrush(Color.Parse("#10B981")), 1.6); // Emerald 500
                DrawCylinderContours(context, cam, rVial, -hVial * 0.5f, hVial * 0.5f, vialPen, vialTransform);

                // Liquid matrix fill level
                var fillPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 52, 211, 153)), 1.4, dashStyle: DashStyle.Dash);
                Draw3DCircle(context, cam, new Vector3(0, 0, -hVial * 0.5f + hFill), rVial * 0.94f, fillPen, transform: vialTransform);
            }
            else if (geom == "marinelli")
            {
                float zBaseLocal = (float)(frontWindowZ - vm.MarinelliWellDepthMm + standoff + srcZOffset);
                float hMar = (float)Math.Max(10.0, vm.MarinelliTotalHeightMm);
                float rMar = (float)Math.Max(10.0, vm.MarinelliOuterRadiusMm);
                float rWellMar = (float)(vm.CrystalBoundingRadiusMm + (vm.IsCoaxial ? 2.0 : vm.ReflectorThicknessMm) + vm.CasingThicknessMm + vm.MarinelliAnnularGapMm);
                float hWellMar = (float)vm.MarinelliWellDepthMm;
                Matrix4x4 marLocalTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBaseLocal + hMar * 0.5f);
                Matrix4x4 marTransform = marLocalTransform * detTransform;

                var marPen = new Pen(new SolidColorBrush(Color.Parse("#818CF8")), 1.6); // Indigo 400
                DrawCylinderContours(context, cam, rMar, -hMar * 0.5f, hMar * 0.5f, marPen, marTransform);
                DrawCylinderContours(context, cam, rWellMar, -hMar * 0.5f, -hMar * 0.5f + hWellMar, marPen, marTransform);
            }
        }

        private void RenderGridFloor(DrawingContext context, CameraProjection cam, float floorZ)
        {
            var floorPen = new Pen(new SolidColorBrush(Color.Parse("#131D33")), 1.0); // Slate 800 subtle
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
            if (vm == null || vm.Trajectories.Count == 0) return;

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

            // Particle Pens
            var gammaPen = new Pen(new SolidColorBrush(Color.Parse("#22C55E")), 2.0);      // Green 500 (Gamma)
            var electronPen = new Pen(new SolidColorBrush(Color.Parse("#EF4444")), 1.8);   // Red 500 (Electron)
            var positronPen = new Pen(new SolidColorBrush(Color.Parse("#38BDF8")), 1.8);   // Sky 400 (Positron)
            var alphaPen = new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 2.4);      // Amber 500 (Alpha/Ion)
            var defaultPen = new Pen(new SolidColorBrush(Color.Parse("#E2E8F0")), 1.4);    // Slate 200 (Other)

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
                var hitFill = new SolidColorBrush(Color.Parse("#FBBF24")); // Amber Yellow 400
                var hitRingPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 251, 191, 36)), 1.2);
                var majorHitPen = new Pen(new SolidColorBrush(Color.FromArgb(220, 245, 158, 11)), 1.5);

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
                var srcFill = new SolidColorBrush(Color.Parse("#E879F9"));      // Fuchsia 400
                var srcRingPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 240, 171, 252)), 1.2);
                var srcCrossPen = new Pen(new SolidColorBrush(Color.Parse("#D946EF")), 1.2);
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

        private void RenderAxisGizmo(DrawingContext context, CameraProjection cam, double w, double h)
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

            // X Axis: Red
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#EF4444")), 2.0), center, pX);
            DrawText(context, "X", new Point(pX.X + 3, pX.Y - 7), 10, Brushes.Coral);

            // Y Axis: Green
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#22C55E")), 2.0), center, pY);
            DrawText(context, "Y", new Point(pY.X + 3, pY.Y - 7), 10, Brushes.LightGreen);

            // Z Axis: Sky Blue (Detector Beam / Symmetry Axis)
            context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#38BDF8")), 2.4), center, pZ);
            DrawText(context, "Z (Axis)", new Point(pZ.X + 3, pZ.Y - 7), 10, Brushes.DeepSkyBlue);

            // Origin hub
            context.DrawEllipse(new SolidColorBrush(Color.Parse("#94A3B8")), null, center, 3, 3);
        }

        private void RenderHudOverlay(DrawingContext context, MainViewModel? vm, double w, double h)
        {
            // Top-left: Simulation / Event Status Badge
            string status = vm != null && vm.HasTrajectories
                ? (vm.ShowAllTrajectories
                    ? $"3D Display: All Recorded Events ({vm.RawTrajectories.Count} events, {vm.RawTrajectories.Sum(t => t.Tracks.Count)} tracks)"
                    : $"Selected: {vm.SelectedTrajectoryDisplayName}")
                : "3D Geant4 Particle Display • Ready (No trajectories yet)";

            DrawText(context, status, new Point(14, 14), 12.5, Brushes.White, true);

            // Camera View Readout
            int yawDeg = (int)Math.Round(_yaw * 180.0 / Math.PI) % 360;
            if (yawDeg < 0) yawDeg += 360;
            int pitchDeg = (int)Math.Round(_pitch * 180.0 / Math.PI);
            string camText = $"Orbit: {yawDeg}° Azimuth, {pitchDeg}° Elevation • Distance: {_cameraDistance:F0} mm";
            DrawText(context, camText, new Point(14, 32), 10.5, Brushes.DarkGray);

            if (vm != null)
            {
                if (vm.EnvironmentPresetId != "bare")
                {
                    bool isEnclosureVisible = (vm.ShowShieldEnclosure && ShowShieldEnclosure);
                    string envBadge = $"Environment: {vm.SelectedEnvironmentPreset.Name}" +
                                      (isEnclosureVisible ? " (Enclosure Visible)" : " (Enclosure Hidden)") +
                                      $" • Medium: {vm.AtmosphereDisplayName}";
                    DrawText(context, envBadge, new Point(14, 49), 10.5, new SolidColorBrush(Color.Parse("#A78BFA")));
                }
                else
                {
                    string envBadge = $"Environment: Bare • Medium: {vm.AtmosphereDisplayName}";
                    DrawText(context, envBadge, new Point(14, 49), 10.5, new SolidColorBrush(Color.Parse("#94A3B8")));
                }
            }

            if(vm != null && vm.SelectedDetectorPresetId is not ("nai-3x3" or "hpge-bulletized"))
                DrawText(context, $"{GammaSandbox.Models.DetectorLibrary.GetMaterial(vm.DetectorMaterial).Label} · {vm.CrystalShape} · {vm.BrowserDetectorPreset?.DimensionsLabel}",new Point(14,67),10.5,GetCrystalTheme(vm).contourPen.Brush ?? Brushes.SlateGray);
            // Top-right: Floating Particle Legend HUD Card
            RenderParticleLegendCard(context, w, vm);

            // Bottom-right: Mouse Controls Guide
            string guide = "Mouse: Left-Drag: Orbit | Right-Drag: Pan | Wheel: Zoom | Double-Click: Reset View";
            DrawText(context, guide, new Point(Math.Max(14, w - 460), h - 20), 10.0, Brushes.Gray);
        }

        private void RenderParticleLegendCard(DrawingContext context, double w, MainViewModel? vm)
        {
            double cardWidth = 225;
            double cardHeight = 176;
            double cardX = w - cardWidth - 14;
            double cardY = 14;

            if (cardX < 260) return; // Hide on very narrow viewport to prevent overlapping status badge

            var cardBg = new SolidColorBrush(Color.FromArgb(235, 15, 23, 42)); // Deep slate #0F172A
            var cardBorder = new Pen(new SolidColorBrush(Color.FromArgb(200, 51, 65, 85)), 1.0); // Slate #334155

            context.DrawRectangle(cardBg, cardBorder, new Rect(cardX, cardY, cardWidth, cardHeight), 6, 6);

            // Title & Hint
            DrawText(context, "Particle Tracks", new Point(cardX + 10, cardY + 6), 11.0, new SolidColorBrush(Color.Parse("#CBD5E1")), true);
            DrawText(context, "(Click row to filter)", new Point(cardX + 10, cardY + 20), 9.0, new SolidColorBrush(Color.Parse("#64748B")), false);

            context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, 51, 65, 85)), 1.0),
                new Point(cardX + 10, cardY + 34), new Point(cardX + cardWidth - 10, cardY + 34));

            bool showGammas = vm?.ShowGammas ?? ShowGammas;
            bool showElectrons = vm?.ShowElectrons ?? ShowElectrons;
            bool showPositrons = vm?.ShowPositrons ?? ShowPositrons;
            bool showAlphas = vm?.ShowAlphas ?? ShowAlphas;
            bool showHits = vm?.ShowHits ?? ShowHits;
            bool showSourcePoints = vm?.ShowSourcePoints ?? ShowSourcePoints;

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
                    context.FillRectangle(new SolidColorBrush(Color.FromArgb(60, activeColor.R, activeColor.G, activeColor.B)), boxRect, 3);
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(activeColor), 1.2), boxRect, 3);
                    DrawText(context, "✓", new Point(boxX + 2.5, boxY - 1.5), 10.0, new SolidColorBrush(activeTextColor), true);
                }
                else
                {
                    context.FillRectangle(new SolidColorBrush(Color.FromArgb(40, 51, 65, 85)), boxRect, 3);
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#475569")), 1.0), boxRect, 3);
                }

                // Icon preview (line or dot)
                Point iconCenter = new Point(cardX + 37, curY + 11);
                if (isVisible)
                {
                    drawIcon(iconCenter);
                }
                else
                {
                    context.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#475569")), 1.2),
                        new Point(iconCenter.X - 7, iconCenter.Y), new Point(iconCenter.X + 7, iconCenter.Y));
                }

                // Label
                IBrush textBrush = isVisible 
                    ? new SolidColorBrush(activeTextColor) 
                    : new SolidColorBrush(Color.Parse("#64748B"));
                DrawText(context, label, new Point(cardX + 50, curY + 3), 10.5, textBrush, isVisible);
            }

            // 1. Photon (Gamma & X-Ray) (Green)
            DrawFilterRow(0, showGammas, "γ  Photon (Gamma / X-Ray)", Color.Parse("#22C55E"), Color.Parse("#4ADE80"), pt =>
            {
                var brush = new SolidColorBrush(Color.Parse("#22C55E"));
                context.DrawLine(new Pen(brush, 2.0), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.5, 2.5);
            });

            // 2. Electron / Beta (Red)
            DrawFilterRow(1, showElectrons, "e⁻ Electron / Beta", Color.Parse("#EF4444"), Color.Parse("#F87171"), pt =>
            {
                var brush = new SolidColorBrush(Color.Parse("#EF4444"));
                context.DrawLine(new Pen(brush, 1.8), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.2, 2.2);
            });

            // 3. Positron (Sky Blue)
            DrawFilterRow(2, showPositrons, "e⁺ Positron", Color.Parse("#38BDF8"), Color.Parse("#38BDF8"), pt =>
            {
                var brush = new SolidColorBrush(Color.Parse("#38BDF8"));
                context.DrawLine(new Pen(brush, 1.8), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.2, 2.2);
            });

            // 4. Alpha / Recoil Ion (Amber)
            DrawFilterRow(3, showAlphas, "α   Alpha / Recoil", Color.Parse("#F59E0B"), Color.Parse("#FBBF24"), pt =>
            {
                var brush = new SolidColorBrush(Color.Parse("#F59E0B"));
                context.DrawLine(new Pen(brush, 2.2), new Point(pt.X - 7, pt.Y), new Point(pt.X + 7, pt.Y));
                context.DrawEllipse(brush, null, pt, 2.5, 2.5);
            });

            // 5. Interaction Hit (Edep) (Gold)
            DrawFilterRow(4, showHits, "◈  Hit Marker (Edep)", Color.Parse("#FBBF24"), Color.Parse("#FDE047"), pt =>
            {
                var brush = new SolidColorBrush(Color.Parse("#FBBF24"));
                context.DrawEllipse(brush, null, pt, 3.2, 3.2);
                context.DrawEllipse(null, new Pen(brush, 1.2), pt, 6.0, 6.0);
            });

            // 6. Source Emission Point (Fuchsia #E879F9)
            DrawFilterRow(5, showSourcePoints, "✦  Source Emission Point", Color.Parse("#E879F9"), Color.Parse("#F0ABFC"), pt =>
            {
                var brush = new SolidColorBrush(Color.Parse("#E879F9"));
                context.DrawEllipse(brush, null, pt, 3.0, 3.0);
                context.DrawLine(new Pen(brush, 1.2), new Point(pt.X - 5, pt.Y), new Point(pt.X + 5, pt.Y));
                context.DrawLine(new Pen(brush, 1.2), new Point(pt.X, pt.Y - 5), new Point(pt.X, pt.Y + 5));
            });
        }

        private static void DrawText(DrawingContext context, string text, Point origin, double fontSize, IBrush brush, bool bold = false)
        {
            var formatted = new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI, -apple-system, Roboto, sans-serif", FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal),
                fontSize,
                brush);
            context.DrawText(formatted, origin);
        }

        #endregion
    }
}
