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
    public class EventDisplay3DControl : Control
    {
        private MainViewModel? _viewModel;

        // Camera Spherical Coordinates
        private float _pitch = (float)(28.0 * Math.PI / 180.0);  // Elevation above XY plane
        private float _yaw = (float)(45.0 * Math.PI / 180.0);    // Azimuth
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
        public bool ShowHits { get; set; } = true;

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
            InvalidateVisual();
        }

        private void OnViewModelChanged()
        {
            Dispatcher.UIThread.Post(InvalidateVisual);
        }

        #region Camera Navigation Presets

        public void ResetView()
        {
            _pitch = (float)(28.0 * Math.PI / 180.0);
            _yaw = (float)(45.0 * Math.PI / 180.0);
            _cameraDistance = 320.0f;
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetTopView()
        {
            _pitch = (float)(85.0 * Math.PI / 180.0);
            _yaw = 0.0f;
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetSideView()
        {
            _pitch = 0.0f;
            _yaw = (float)(90.0 * Math.PI / 180.0);
            _panOffset = Vector3.Zero;
            InvalidateVisual();
        }

        public void SetFrontView()
        {
            _pitch = 0.0f;
            _yaw = 0.0f;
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
            _cameraDistance = Math.Clamp(_cameraDistance * zoomFactor, 30.0f, 2500.0f);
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
                if (clip.W <= 0.001f)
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
            var projMatrix = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 1.0f, 6000.0f);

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

        #region Rendering Pipeline

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            var bounds = Bounds;
            double w = bounds.Width;
            double h = bounds.Height;
            if (w < 40 || h < 40) return;

            // 1. Dark high-tech sci-fi canvas background
            var bgBrush = new SolidColorBrush(Color.Parse("#080D1A")); // Midnight Deep Slate
            context.FillRectangle(bgBrush, new Rect(0, 0, w, h));

            var vm = _viewModel ?? (DataContext as MainViewModel);

            // Extract geometry
            double rCryst = vm != null ? Math.Max(5.0, vm.DetectorRadiusMm) : 38.1;
            double lCryst = vm != null ? Math.Max(10.0, vm.DetectorLengthMm) : 76.2;
            double tRef = vm != null ? Math.Max(0.0, vm.ReflectorThicknessMm) : 0.5;
            double tCas = vm != null ? Math.Max(0.0, vm.CasingThicknessMm) : 0.8;
            double standoff = vm != null ? Math.Max(0.0, vm.StandoffDistanceMm) : 10.0;
            string topology = vm?.Topology ?? "solid_cylinder";
            bool isWell = topology == "well_type" || (vm?.IsWellType ?? false);
            bool isCoax = topology == "coaxial" || (vm?.IsCoaxial ?? false);
            double rWell = vm != null ? Math.Min(rCryst - 2.0, Math.Max(2.0, vm.WellRadiusMm)) : 8.5;
            double dWell = vm != null ? Math.Min(lCryst - 5.0, Math.Max(5.0, vm.WellDepthMm)) : 39.0;
            double rCore = vm != null ? Math.Min(rCryst - 3.0, Math.Max(2.0, vm.CoaxialCoreRadiusMm)) : 5.0;
            double dCore = vm != null ? Math.Min(lCryst - 5.0, Math.Max(5.0, vm.CoaxialCoreDepthMm)) : 50.0;

            // Compute vertical center for camera target
            double frontWindowZ = (lCryst / 2.0) + (isCoax ? 3.0 : (tRef + tCas));
            double sourceZ = frontWindowZ + standoff;
            float zCenter = (float)((0.0 + sourceZ) / 2.0);

            // Build camera projection
            var cam = BuildCamera(w, h, zCenter);

            // 2. Spatial Ground Grid Floor
            if (ShowGridFloor)
            {
                RenderGridFloor(context, cam, (float)(-lCryst / 2.0 - 25.0));
            }

            // 3. Housing and Reflector Wireframes (Faint)
            if (ShowHousing)
            {
                RenderHousingWireframe(context, cam, rCryst, lCryst, tRef, tCas, isCoax);
            }

            // 4. Active Detector Crystal Wireframe
            if (ShowCrystal)
            {
                RenderCrystalWireframe(context, cam, rCryst, lCryst, isWell, rWell, dWell, isCoax, rCore, dCore);
            }

            // 5. Source Geometry (Point/Disk, Vial, Marinelli)
            if (ShowSource && vm != null)
            {
                RenderSourceGeometry(context, cam, vm, frontWindowZ);
            }

            // 6. Particle Trajectories & Energy Deposition Hits
            RenderTrajectories(context, cam, vm);

            // 7. 3D Orientation Gizmo (Corner Compass)
            RenderAxisGizmo(context, cam, w, h);

            // 8. 2D HUD Information Overlay
            RenderHudOverlay(context, vm, w, h);
        }

        #endregion

        #region 3D Primitive Rendering Helpers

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

        private void Draw3DCircle(DrawingContext context, CameraProjection cam, Vector3 center, float radius, Pen pen, int segments = 36)
        {
            Point? firstPt = null;
            Point? prevPt = null;

            for (int i = 0; i <= segments; i++)
            {
                double angle = (2.0 * Math.PI * i) / segments;
                float x = center.X + radius * (float)Math.Cos(angle);
                float y = center.Y + radius * (float)Math.Sin(angle);
                float z = center.Z;

                if (cam.Project(new Vector3(x, y, z), out Point currPt, out _))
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

        private void Draw3DCylinder(DrawingContext context, CameraProjection cam, float radius, float zBottom, float zTop, Pen pen, int strutCount = 12)
        {
            // Top and bottom rims
            Draw3DCircle(context, cam, new Vector3(0, 0, zTop), radius, pen);
            Draw3DCircle(context, cam, new Vector3(0, 0, zBottom), radius, pen);

            // Mid circle
            var faintPen = new Pen(pen.Brush, pen.Thickness * 0.7, dashStyle: DashStyle.Dash);
            Draw3DCircle(context, cam, new Vector3(0, 0, (zBottom + zTop) * 0.5f), radius, faintPen);

            // Longitudinal struts
            for (int i = 0; i < strutCount; i++)
            {
                double angle = (2.0 * Math.PI * i) / strutCount;
                float x = radius * (float)Math.Cos(angle);
                float y = radius * (float)Math.Sin(angle);

                if (cam.Project(new Vector3(x, y, zBottom), out Point pBot, out _) &&
                    cam.Project(new Vector3(x, y, zTop), out Point pTop, out _))
                {
                    context.DrawLine(pen, pBot, pTop);
                }
            }
        }

        private void RenderHousingWireframe(DrawingContext context, CameraProjection cam, double rCryst, double lCryst, double tRef, double tCas, bool isCoax)
        {
            var casingPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 148, 163, 184)), 1.2, dashStyle: DashStyle.Dash); // Slate 400 faint
            float rCas = (float)(rCryst + tRef + tCas);
            float zBot = (float)(-lCryst / 2.0 - tRef - tCas);
            float zTop = (float)(lCryst / 2.0 + (isCoax ? 3.0 : (tRef + tCas)));

            Draw3DCylinder(context, cam, rCas, zBot, zTop, casingPen, 8);
        }

        private void RenderCrystalWireframe(DrawingContext context, CameraProjection cam, double rCryst, double lCryst, bool isWell, double rWell, double dWell, bool isCoax, double rCore, double dCore)
        {
            // Electric Cyan active crystal
            var crystalPen = new Pen(new SolidColorBrush(Color.Parse("#06B6D4")), 2.0); // Cyan 500
            float r = (float)rCryst;
            float zBot = (float)(-lCryst / 2.0);
            float zTop = (float)(lCryst / 2.0);

            Draw3DCylinder(context, cam, r, zBot, zTop, crystalPen, 16);

            // Well Counter Cavity
            if (isWell)
            {
                var wellPen = new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 1.8); // Amber 500
                float rw = (float)rWell;
                float zwBot = (float)(zTop - dWell);
                Draw3DCylinder(context, cam, rw, zwBot, zTop, wellPen, 8);
            }

            // Coaxial HPGe Core Bore
            if (isCoax)
            {
                var coaxPen = new Pen(new SolidColorBrush(Color.Parse("#A855F7")), 1.8); // Purple 500
                float rc = (float)rCore;
                float zcTop = (float)(zBot + dCore);
                Draw3DCylinder(context, cam, rc, zBot, zcTop, coaxPen, 8);
            }
        }

        private void RenderSourceGeometry(DrawingContext context, CameraProjection cam, MainViewModel vm, double frontWindowZ)
        {
            string geom = vm.SourceGeometry;
            double standoff = Math.Max(0.0, vm.StandoffDistanceMm);

            if (geom == "point_disk")
            {
                float zDisk = (float)(frontWindowZ + standoff);
                float rDisk = (float)Math.Max(1.0, vm.SourceDiskRadiusMm);
                var diskPen = new Pen(new SolidColorBrush(Color.Parse("#EF4444")), 2.0); // Red 500
                Draw3DCircle(context, cam, new Vector3(0, 0, zDisk), rDisk, diskPen);

                // Crosshair at emitter center
                if (cam.Project(new Vector3(-rDisk, 0, zDisk), out Point p1, out _) &&
                    cam.Project(new Vector3(rDisk, 0, zDisk), out Point p2, out _))
                {
                    context.DrawLine(diskPen, p1, p2);
                }
                if (cam.Project(new Vector3(0, -rDisk, zDisk), out Point p3, out _) &&
                    cam.Project(new Vector3(0, rDisk, zDisk), out Point p4, out _))
                {
                    context.DrawLine(diskPen, p3, p4);
                }

                // Center origin marker
                if (cam.Project(new Vector3(0, 0, zDisk), out Point pCenter, out _))
                {
                    context.DrawEllipse(new SolidColorBrush(Color.Parse("#F87171")), null, pCenter, 4, 4);
                }
            }
            else if (geom == "cylinder_vial")
            {
                float zBase = (float)(frontWindowZ + standoff);
                float hVial = (float)Math.Max(5.0, vm.VialHeightMm);
                float rVial = (float)Math.Max(2.0, vm.VialOuterRadiusMm);
                float hFill = (float)Math.Min(hVial, Math.Max(1.0, vm.MatrixFillHeightMm));

                var vialPen = new Pen(new SolidColorBrush(Color.Parse("#10B981")), 1.6); // Emerald 500
                Draw3DCylinder(context, cam, rVial, zBase, zBase + hVial, vialPen, 8);

                // Liquid matrix fill level
                var fillPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 52, 211, 153)), 1.4, dashStyle: DashStyle.Dash);
                Draw3DCircle(context, cam, new Vector3(0, 0, zBase + hFill), rVial * 0.95f, fillPen);
            }
            else if (geom == "marinelli")
            {
                float zBase = (float)(frontWindowZ - vm.MarinelliWellDepthMm + standoff);
                float hMar = (float)Math.Max(10.0, vm.MarinelliTotalHeightMm);
                float rMar = (float)Math.Max(10.0, vm.MarinelliOuterRadiusMm);
                float rWellMar = (float)(vm.DetectorRadiusMm + vm.ReflectorThicknessMm + vm.CasingThicknessMm + vm.MarinelliAnnularGapMm);

                var marPen = new Pen(new SolidColorBrush(Color.Parse("#818CF8")), 1.6); // Indigo 400
                Draw3DCylinder(context, cam, rMar, zBase, zBase + hMar, marPen, 10);
                Draw3DCylinder(context, cam, rWellMar, zBase, (float)(zBase + vm.MarinelliWellDepthMm), marPen, 8);
            }
        }

        #endregion

        #region Particle Trajectories & Hit Markers

        private void RenderTrajectories(DrawingContext context, CameraProjection cam, MainViewModel? vm)
        {
            if (vm == null || vm.Trajectories.Count == 0) return;

            // Determine which events to draw
            IEnumerable<EventTrajectory> eventsToDraw;
            if (vm.ShowAllTrajectories || vm.SelectedTrajectoryEvent == null)
            {
                eventsToDraw = vm.Trajectories;
            }
            else
            {
                eventsToDraw = new[] { vm.SelectedTrajectoryEvent };
            }

            // Particle Pens
            var gammaPen = new Pen(new SolidColorBrush(Color.Parse("#22C55E")), 2.0);      // Green 500 (Gamma)
            var electronPen = new Pen(new SolidColorBrush(Color.Parse("#EF4444")), 1.8);   // Red 500 (Electron)
            var positronPen = new Pen(new SolidColorBrush(Color.Parse("#38BDF8")), 1.8);   // Sky 400 (Positron)
            var alphaPen = new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 2.4);      // Amber 500 (Alpha/Ion)
            var defaultPen = new Pen(new SolidColorBrush(Color.Parse("#E2E8F0")), 1.4);    // Slate 200 (Other)

            // Hit Marker Brushes
            var hitFill = new SolidColorBrush(Color.Parse("#FBBF24")); // Amber Yellow 400
            var hitRingPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 251, 191, 36)), 1.2);

            foreach (var evt in eventsToDraw)
            {
                foreach (var trk in evt.Tracks)
                {
                    if (trk.Steps == null || trk.Steps.Count < 2) continue;

                    Pen pen = trk.Particle switch
                    {
                        "gamma" => gammaPen,
                        "e-" => electronPen,
                        "e+" => positronPen,
                        "alpha" or "GenericIon" => alphaPen,
                        _ => defaultPen
                    };

                    Point? prevScreen = null;
                    for (int s = 0; s < trk.Steps.Count; s++)
                    {
                        var stp = trk.Steps[s];
                        var pt3D = new Vector3((float)stp.X, (float)stp.Y, (float)stp.Z);

                        if (cam.Project(pt3D, out Point currScreen, out _))
                        {
                            if (prevScreen.HasValue)
                            {
                                context.DrawLine(pen, prevScreen.Value, currScreen);
                            }

                            // Energy Deposition Hit Marker
                            if (ShowHits && stp.EdepKeV > 0.05)
                            {
                                double radius = Math.Clamp(3.5 + Math.Sqrt(stp.EdepKeV) * 0.22, 3.5, 12.0);
                                context.DrawEllipse(hitFill, null, currScreen, radius, radius);
                                context.DrawEllipse(null, hitRingPen, currScreen, radius + 3.0, radius + 3.0);
                            }

                            prevScreen = currScreen;
                        }
                        else
                        {
                            prevScreen = null;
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
                    ? $"3D Display: All Recorded Events ({vm.Trajectories.Count} events, {vm.Trajectories.Sum(t => t.Tracks.Count)} tracks)"
                    : $"Selected: {vm.SelectedTrajectoryDisplayName}")
                : "3D Geant4 Particle Display • Ready (No trajectories yet)";

            DrawText(context, status, new Point(14, 14), 12.5, Brushes.White, true);

            // Camera View Readout
            int yawDeg = (int)Math.Round(_yaw * 180.0 / Math.PI) % 360;
            if (yawDeg < 0) yawDeg += 360;
            int pitchDeg = (int)Math.Round(_pitch * 180.0 / Math.PI);
            string camText = $"Orbit: {yawDeg}° Azimuth, {pitchDeg}° Elevation • Distance: {_cameraDistance:F0} mm";
            DrawText(context, camText, new Point(14, 32), 10.5, Brushes.DarkGray);

            // Bottom-right: Color Legend & Mouse Controls Guide
            string legend = "● γ Photon (Green)   ● e⁻ Beta/Electron (Red)   ● e⁺ Positron (Blue)   ◆ Edep Interaction Hit (Yellow)";
            DrawText(context, legend, new Point(w - 530, h - 34), 11.0, Brushes.LightSteelBlue, true);

            string guide = "Mouse: Left-Drag: Orbit | Right-Drag: Pan | Wheel: Zoom | Double-Click: Reset View";
            DrawText(context, guide, new Point(w - 470, h - 18), 10.0, Brushes.Gray);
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
