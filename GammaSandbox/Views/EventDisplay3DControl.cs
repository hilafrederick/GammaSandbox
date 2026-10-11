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
        public bool ShowGammas { get; set; } = true;
        public bool ShowElectrons { get; set; } = true;
        public bool ShowPositrons { get; set; } = true;
        public bool ShowAlphas { get; set; } = true;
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
            _cameraDistance = Math.Clamp(_cameraDistance * zoomFactor, 30.0f, 2500.0f);
            InvalidateVisual();
        }

        private int? GetLegendRowAtPoint(Point pt, double width)
        {
            double cardWidth = 225;
            double cardHeight = 154;
            double cardX = width - cardWidth - 14;
            double cardY = 14;

            if (cardX < 260) return null; // Card is hidden on very narrow viewport

            if (pt.X < cardX || pt.X > cardX + cardWidth || pt.Y < cardY || pt.Y > cardY + cardHeight)
            {
                return null;
            }

            double rowsStartY = cardY + 36;
            double rowHeight = 22;
            if (pt.Y >= rowsStartY && pt.Y < rowsStartY + 5 * rowHeight)
            {
                int row = (int)((pt.Y - rowsStartY) / rowHeight);
                if (row >= 0 && row < 5)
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

            // 3. Facet Generation for all 3D Volumetric Shapes
            var backFacets = new List<RenderFacet>(128);
            var frontFacets = new List<RenderFacet>(128);

            // --- A. Outer Housing / Casing (Frosted subtle gray) ---
            if (ShowHousing)
            {
                var casingColor = Color.FromArgb(20, 148, 163, 184); // Frosted subtle gray
                float rCas = (float)(rCryst + tRef + tCas);
                float zCasBot = (float)(-lCryst / 2.0 - tRef - tCas);
                float zCasTop = (float)(lCryst / 2.0 + (isCoax ? 3.0 : (tRef + tCas)));
                AddCylinderFacets(backFacets, frontFacets, cam, rCas, zCasBot, zCasTop, casingColor, null, true, true, 28);
            }

            // --- B. Active Detector Crystal (Translucent Colored Scintillator) ---
            if (ShowCrystal)
            {
                var (crystalColor, _) = GetCrystalTheme(vm);
                float r = (float)rCryst;
                float zBot = (float)(-lCryst / 2.0);
                float zTop = (float)(lCryst / 2.0);
                AddCylinderFacets(backFacets, frontFacets, cam, r, zBot, zTop, crystalColor, null, !isWell, true, 32);

                // Well-Type Counter Cavity (Hole in top)
                if (isWell)
                {
                    float rw = (float)rWell;
                    float zwBot = (float)(zTop - dWell);
                    var wellColor = Color.FromArgb(30, 251, 191, 36); // Subtle amber well interior
                    AddCylinderFacets(backFacets, frontFacets, cam, rw, zwBot, zTop, wellColor, null, false, true, 24);
                }

                // Coaxial HPGe Core Bore (Hole in bottom)
                if (isCoax)
                {
                    float rc = (float)rCore;
                    float zcTop = (float)(zBot + dCore);
                    var coaxColor = Color.FromArgb(30, 192, 132, 252); // Subtle violet core bore
                    AddCylinderFacets(backFacets, frontFacets, cam, rc, zBot, zcTop, coaxColor, null, true, false, 24);
                }
            }

            // --- C. Sample Source Geometry (Vial, Marinelli, Point/Disk) ---
            if (ShowSource && vm != null)
            {
                string geom = vm.SourceGeometry;
                if (geom == "cylinder_vial")
                {
                    float zBase = (float)(frontWindowZ + standoff);
                    float hVial = (float)Math.Max(5.0, vm.VialHeightMm);
                    float rVial = (float)Math.Max(2.0, vm.VialOuterRadiusMm);
                    float hFill = (float)Math.Min(hVial, Math.Max(1.0, vm.MatrixFillHeightMm));

                    // Outer Vial Wall
                    var vialColor = Color.FromArgb(25, 16, 185, 129); // Faint emerald glass
                    AddCylinderFacets(backFacets, frontFacets, cam, rVial, zBase, zBase + hVial, vialColor, null, true, true, 24);

                    // Liquid Matrix Fill
                    var liquidColor = Color.FromArgb(35, 56, 189, 248); // Translucent Water Blue
                    AddCylinderFacets(backFacets, frontFacets, cam, rVial * 0.94f, zBase, zBase + hFill, liquidColor, null, true, true, 24);
                }
                else if (geom == "marinelli")
                {
                    float zBase = (float)(frontWindowZ - vm.MarinelliWellDepthMm + standoff);
                    float hMar = (float)Math.Max(10.0, vm.MarinelliTotalHeightMm);
                    float rMar = (float)Math.Max(10.0, vm.MarinelliOuterRadiusMm);
                    float rWellMar = (float)(vm.DetectorRadiusMm + vm.ReflectorThicknessMm + vm.CasingThicknessMm + vm.MarinelliAnnularGapMm);
                    float hWellMar = (float)vm.MarinelliWellDepthMm;

                    var marColor = Color.FromArgb(30, 129, 140, 248); // Translucent indigo
                    AddCylinderFacets(backFacets, frontFacets, cam, rMar, zBase, zBase + hMar, marColor, null, true, true, 28);
                    AddCylinderFacets(backFacets, frontFacets, cam, rWellMar, zBase, zBase + hWellMar, marColor, null, false, true, 24);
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
            if (ShowHousing)
            {
                float rCas = (float)(rCryst + tRef + tCas);
                float zCasBot = (float)(-lCryst / 2.0 - tRef - tCas);
                float zCasTop = (float)(lCryst / 2.0 + (isCoax ? 3.0 : (tRef + tCas)));
                var casingPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 148, 163, 184)), 1.2, dashStyle: DashStyle.Dash);
                DrawCylinderContours(context, cam, rCas, zCasBot, zCasTop, casingPen);
            }

            if (ShowCrystal)
            {
                var (_, crystalPen) = GetCrystalTheme(vm);
                float r = (float)rCryst;
                float zBot = (float)(-lCryst / 2.0);
                float zTop = (float)(lCryst / 2.0);
                DrawCylinderContours(context, cam, r, zBot, zTop, crystalPen);

                if (isWell)
                {
                    var wellPen = new Pen(new SolidColorBrush(Color.Parse("#F59E0B")), 1.6);
                    float rw = (float)rWell;
                    float zwBot = (float)(zTop - dWell);
                    DrawCylinderContours(context, cam, rw, zwBot, zTop, wellPen);
                }
                if (isCoax)
                {
                    var coaxPen = new Pen(new SolidColorBrush(Color.Parse("#A855F7")), 1.6);
                    float rc = (float)rCore;
                    float zcTop = (float)(zBot + dCore);
                    DrawCylinderContours(context, cam, rc, zBot, zcTop, coaxPen);
                }
            }

            if (ShowSource && vm != null)
            {
                RenderSourceContoursAndMarkers(context, cam, vm, frontWindowZ);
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
            string mat = vm?.DetectorMaterial?.ToUpperInvariant() ?? "G4_SODIUM_IODIDE";
            if (mat.Contains("SODIUM") || mat.Contains("NAI"))
            {
                // NaI Crystal: Translucent Amber
                var fill = Color.FromArgb(40, 245, 158, 11);
                var pen = new Pen(new SolidColorBrush(Color.Parse("#D97706")), 1.8);
                return (fill, pen);
            }
            else if (mat.Contains("GE") || mat.Contains("GERMANIUM"))
            {
                // HPGe Crystal: Translucent Violet
                var fill = Color.FromArgb(40, 168, 85, 247);
                var pen = new Pen(new SolidColorBrush(Color.Parse("#9333EA")), 1.8);
                return (fill, pen);
            }
            else if (mat.Contains("LABR"))
            {
                // LaBr3 Crystal: Translucent Emerald
                var fill = Color.FromArgb(40, 16, 185, 129);
                var pen = new Pen(new SolidColorBrush(Color.Parse("#059669")), 1.8);
                return (fill, pen);
            }
            else if (mat.Contains("BGO"))
            {
                // BGO Crystal: Translucent Cyan
                var fill = Color.FromArgb(40, 6, 182, 212);
                var pen = new Pen(new SolidColorBrush(Color.Parse("#0891B2")), 1.8);
                return (fill, pen);
            }
            else
            {
                // Default / Custom: Translucent Cyan
                var fill = Color.FromArgb(40, 6, 182, 212);
                var pen = new Pen(new SolidColorBrush(Color.Parse("#0891B2")), 1.8);
                return (fill, pen);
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
            int segments = 28)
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
                bool isFront = cam.CameraPos.Z > zTop;
                float depth = Vector3.Dot(topCenter - cam.CameraPos, viewDir);

                var pts = new Point[segments];
                bool allProjected = true;
                for (int i = 0; i < segments; i++)
                {
                    double ang = (2.0 * Math.PI * i) / segments;
                    var v = new Vector3(radius * (float)Math.Cos(ang), radius * (float)Math.Sin(ang), zTop);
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
                bool isFront = cam.CameraPos.Z < zBottom;
                float depth = Vector3.Dot(botCenter - cam.CameraPos, viewDir);

                var pts = new Point[segments];
                bool allProjected = true;
                for (int i = 0; i < segments; i++)
                {
                    double ang = (2.0 * Math.PI * i) / segments;
                    var v = new Vector3(radius * (float)Math.Cos(ang), radius * (float)Math.Sin(ang), zBottom);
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

        private void DrawCylinderContours(DrawingContext context, CameraProjection cam, float radius, float zBottom, float zTop, Pen pen)
        {
            // 1. Top and bottom circular rims
            Draw3DCircle(context, cam, new Vector3(0, 0, zTop), radius, pen);
            Draw3DCircle(context, cam, new Vector3(0, 0, zBottom), radius, pen);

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
                if (cam.Project(pL1, out Point sL1, out _) && cam.Project(pL2, out Point sL2, out _))
                {
                    context.DrawLine(pen, sL1, sL2);
                }

                var pR1 = new Vector3(tx * radius, ty * radius, zBottom);
                var pR2 = new Vector3(tx * radius, ty * radius, zTop);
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
                DrawCylinderContours(context, cam, rVial, zBase, zBase + hVial, vialPen);

                // Liquid matrix fill level
                var fillPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 52, 211, 153)), 1.4, dashStyle: DashStyle.Dash);
                Draw3DCircle(context, cam, new Vector3(0, 0, zBase + hFill), rVial * 0.94f, fillPen);
            }
            else if (geom == "marinelli")
            {
                float zBase = (float)(frontWindowZ - vm.MarinelliWellDepthMm + standoff);
                float hMar = (float)Math.Max(10.0, vm.MarinelliTotalHeightMm);
                float rMar = (float)Math.Max(10.0, vm.MarinelliOuterRadiusMm);
                float rWellMar = (float)(vm.DetectorRadiusMm + vm.ReflectorThicknessMm + vm.CasingThicknessMm + vm.MarinelliAnnularGapMm);
                float hWellMar = (float)vm.MarinelliWellDepthMm;

                var marPen = new Pen(new SolidColorBrush(Color.Parse("#818CF8")), 1.6); // Indigo 400
                DrawCylinderContours(context, cam, rMar, zBase, zBase + hMar, marPen);
                DrawCylinderContours(context, cam, rWellMar, zBase, zBase + hWellMar, marPen);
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

        #endregion

        #region Particle Trajectories & Hit Markers

        private void RenderTrajectories(DrawingContext context, CameraProjection cam, MainViewModel? vm)
        {
            if (vm == null || vm.Trajectories.Count == 0) return;

            // Determine which events to draw (skipping sentinel EventId == 0)
            IEnumerable<EventTrajectory> eventsToDraw;
            if (vm.ShowAllTrajectories || vm.SelectedTrajectoryEvent == null || vm.SelectedTrajectoryEvent.EventId == 0)
            {
                eventsToDraw = vm.Trajectories.Where(t => t.EventId != 0);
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

                    bool shouldDrawTrack = trk.Particle switch
                    {
                        "gamma" => showGammas,
                        "e-" => showElectrons,
                        "e+" => showPositrons,
                        "alpha" or "GenericIon" => showAlphas,
                        _ => true
                    };
                    if (!shouldDrawTrack) continue;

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
                            if (showHits && stp.EdepKeV > 0.05)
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

            // Top-right: Floating Particle Legend HUD Card
            RenderParticleLegendCard(context, w, vm);

            // Bottom-right: Mouse Controls Guide
            string guide = "Mouse: Left-Drag: Orbit | Right-Drag: Pan | Wheel: Zoom | Double-Click: Reset View";
            DrawText(context, guide, new Point(Math.Max(14, w - 460), h - 20), 10.0, Brushes.Gray);
        }

        private void RenderParticleLegendCard(DrawingContext context, double w, MainViewModel? vm)
        {
            double cardWidth = 225;
            double cardHeight = 154;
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
