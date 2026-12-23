using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

/// <summary>
/// Separate non-interactive Avalonia overlay control rendering dashed Geant4 mesh cross-sections,
/// reference frame badge, plane coordinates, active scene status and legend above a schematic host.
/// Leaves <see cref="DetectorSchematicControl"/> guarded drawing ranges untouched and can be reused directly in Stage 08.
/// </summary>
public sealed class SchematicMeshOverlayControl : Control
{
    private DetectorSchematicControl? _host;
    private SchematicMeshOverlayController? _controller;
    private SchematicMeshOverlayState? _state;

    public Rect LastLegendBounds { get; private set; }
    public int LastDrawnSegmentCount { get; private set; }
    public int LastSkippedContourCount { get; private set; }

    public SchematicMeshOverlayControl()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
    }

    internal void Connect(DetectorSchematicControl host, SchematicMeshOverlayController controller)
    {
        Detach();
        _host = host;
        _controller = controller;
        _state = controller.CurrentState;
        _host.ProjectionChanged += OnProjectionChanged;
        _host.InspectionChanged += OnProjectionChanged;
        _controller.StateChanged += OnStateChanged;
        InvalidateVisual();
    }

    internal void Detach()
    {
        if (_host is not null)
        {
            _host.ProjectionChanged -= OnProjectionChanged;
            _host.InspectionChanged -= OnProjectionChanged;
        }
        if (_controller is not null) _controller.StateChanged -= OnStateChanged;
        _host = null;
        _controller = null;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // Keep wiring intact across tab switches; explicit Dispose/Detach happens on window Close.
    }

    private void OnProjectionChanged()
    {
        if (_state?.IsEnabled == true) InvalidateVisual();
    }

    private void OnStateChanged(SchematicMeshOverlayState state)
    {
        _state = state;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        LastLegendBounds = default;
        LastDrawnSegmentCount = 0;
        LastSkippedContourCount = 0;

        if (_state is not { IsEnabled: true } state) return;
        double w = Bounds.Width;
        double h = Bounds.Height;
        if (w < 40 || h < 40) return;

        var vm = _host?.DataContext as MainViewModel;
        var bg = vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex);
        bool isLight = (bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114) > 130.0;

        var okColor = isLight ? Color.Parse("#0284C7") : Color.Parse("#22D3EE");
        var warnColor = isLight ? Color.Parse("#D97706") : Color.Parse("#FBBF24");
        var meshOnlyColor = isLight ? Color.Parse("#7C3AED") : Color.Parse("#C084FC");
        var failColor = isLight ? Color.Parse("#DC2626") : Color.Parse("#F87171");
        if (_host is { UseVectorRenderer: true } && vm is not null)
        {
            okColor = vm.ColorSettings.RenderGeometryColor(okColor);
            warnColor = vm.ColorSettings.RenderGeometryColor(warnColor);
            meshOnlyColor = vm.ColorSettings.RenderGeometryColor(meshOnlyColor);
            failColor = vm.ColorSettings.RenderGeometryColor(failColor);
        }

        var dashMain = new DashStyle([6.0, 4.0], 0.0);
        var dashWarn = new DashStyle([3.0, 3.0], 0.0);
        var okPen = new Pen(new SolidColorBrush(okColor), 1.6, dashMain);
        var warnPen = new Pen(new SolidColorBrush(warnColor), 1.6, dashWarn);
        var meshOnlyPen = new Pen(new SolidColorBrush(meshOnlyColor), 1.6, dashMain);
        var failPen = new Pen(new SolidColorBrush(failColor), 2.0, dashMain);

        int drawnSegments = 0;
        int skippedCount = 0;

        using (context.PushClip(new Rect(0, 0, w, h)))
        {
            var clipRect = new Rect(-8, -8, w + 16, h + 16);
            if (_host is not null && _host.TryGetProjection(out var proj) &&
                !state.IsSlicing && state.ErrorMessage is null && state.DetectorSlice is { IsValid: true } detSlice)
            {
                bool isWorld = state.PlaneSpec.Mode == SectionFrameMode.WorldSection;
                var rowByPlacement = new Dictionary<string, MeshComparisonRow>(StringComparer.Ordinal);
                if (state.Comparison is { } comp)
                {
                    foreach (var r in comp.Rows)
                        if (!string.IsNullOrEmpty(r.PlacementId))
                            rowByPlacement[r.PlacementId] = r;
                }

                // Draw helper: clips every segment in double precision so 5000x zoom on a 60 m room never overflows Skia.
                void DrawSlice(MeshCrossSectionResult slice, bool useDetectorLocalMatrix, bool filterEnvOnly, bool skipEnv)
                {
                    foreach (var placement in slice.PlacementSlices)
                    {
                        bool isEnv = IsEnvironmentPlacement(placement.PartId, placement.PlacementName);
                        if (isEnv && _host.UseVectorRenderer && !_host.VectorEnvironmentVisible(
                            placement.PartId.StartsWith("object/", StringComparison.Ordinal) ? placement.PartId[7..] : null)) continue;
                        if (filterEnvOnly && !isEnv) continue;
                        if (skipEnv && isEnv) continue;
                        if (placement.Contours.IsEmpty) continue;

                        if (!isWorld && isEnv && !state.EnvCoplanarWithDetector)
                        {
                            skippedCount++;
                            continue;
                        }

                        rowByPlacement.TryGetValue(placement.PlacementId, out var row);
                        IPen pen;
                        if (row is { Status: MeshComparisonStatus.SkippedProjected or MeshComparisonStatus.SkippedMarker or MeshComparisonStatus.SkippedIncompatibleFrame })
                        {
                            // Do not draw misleading dashed contours for projected silhouettes, abstract markers or incompatible frames.
                            skippedCount++;
                            continue;
                        }
                        if (row is { Status: MeshComparisonStatus.FailOffset or MeshComparisonStatus.FailTopology or MeshComparisonStatus.FailUnexpectedMesh })
                            pen = failPen;
                        else if (row is { Status: MeshComparisonStatus.MeshOnlyAnalyticUnsupported })
                            pen = meshOnlyPen;
                        else if ((placement.Flags & (MeshSliceFlags.CoplanarFaces | MeshSliceFlags.OpenContour | MeshSliceFlags.AmbiguousJunction)) != 0)
                            pen = warnPen;
                        else
                            pen = okPen;

                        foreach (var contour in placement.Contours)
                        {
                            var pts = contour.PointsMm;
                            int n = pts.Length;
                            if (n < 2) continue;
                            int segCount = contour.IsClosed ? n : n - 1;
                            for (int i = 0; i < segCount; i++)
                            {
                                var aMm = pts[i];
                                var bMm = pts[(i + 1) % n];
                                Point a = useDetectorLocalMatrix ? proj.DetectorLocalToScreen(aMm.X, aMm.Z) : proj.WorldToScreen(aMm.X, aMm.Z);
                                Point b = useDetectorLocalMatrix ? proj.DetectorLocalToScreen(bMm.X, bMm.Z) : proj.WorldToScreen(bMm.X, bMm.Z);
                                if (ClipSegment(ref a, ref b, clipRect))
                                {
                                    context.DrawLine(pen, a, b);
                                    drawnSegments++;
                                }
                            }
                        }
                    }
                }

                if (isWorld)
                {
                    DrawSlice(detSlice, useDetectorLocalMatrix: false, filterEnvOnly: false, skipEnv: false);
                }
                else
                {
                    DrawSlice(detSlice, useDetectorLocalMatrix: true, filterEnvOnly: false, skipEnv: true);
                    if (state.EnvironmentSlice is { IsValid: true } envSlice && state.EnvCoplanarWithDetector)
                        DrawSlice(envSlice, useDetectorLocalMatrix: false, filterEnvOnly: true, skipEnv: false);
                }
            }

            LastDrawnSegmentCount = drawnSegments;
            LastSkippedContourCount = skippedCount;

            DrawLegendCard(context, w, h, state, isLight, okColor, warnColor, meshOnlyColor, failColor);
        }
    }

    private void DrawLegendCard(
        DrawingContext context, double w, double h, SchematicMeshOverlayState state, bool isLight,
        Color okColor, Color warnColor, Color meshOnlyColor, Color failColor)
    {
        bool compact = w < 520 || h < 360;
        var cardBg = new SolidColorBrush(isLight ? Color.FromArgb(234, 248, 250, 252) : Color.FromArgb(232, 15, 23, 42));
        var cardBorder = new Pen(new SolidColorBrush(isLight ? Color.FromArgb(210, 100, 116, 139) : Color.FromArgb(180, 148, 163, 184)), 1.0);
        var fg = new SolidColorBrush(isLight ? Color.Parse("#0F172A") : Color.Parse("#F1F5F9"));
        var muted = new SolidColorBrush(isLight ? Color.Parse("#475569") : Color.Parse("#CBD5E1"));

        string frame = state.PlaneSpec.Mode == SectionFrameMode.WorldSection ? "World section" : "Detector schematic";
        var lines = new List<(string Text, IBrush Brush, bool Bold, Color? Swatch)>
        {
            ($"Mesh overlay · {frame}", fg, true, null),
            ($"Scene: {state.SceneStatusLabel}", state.TrustState is SceneTrustState.NativePreview ? fg : new SolidColorBrush(isLight ? Color.Parse("#B45309") : Color.Parse("#FCD34D")), false, null),
        };

        var p = state.ActiveDetectorPlane ??
            (_host is { UseVectorRenderer: true } hostView ? hostView.VectorModel?.ActivePlane : null);
        if (p is not null)
        {
            lines.Add((string.Create(CultureInfo.InvariantCulture,
                $"O({p.EffectiveOriginWorldMm.X:G4},{p.EffectiveOriginWorldMm.Y:G4},{p.EffectiveOriginWorldMm.Z:G4}) N({p.NormalWorld.X:G3},{p.NormalWorld.Y:G3},{p.NormalWorld.Z:G3}) mm"), muted, false, null));
            lines.Add((string.Create(CultureInfo.InvariantCulture,
                $"U({p.AxisUWorld.X:G3},{p.AxisUWorld.Y:G3},{p.AxisUWorld.Z:G3}) V({p.AxisVWorld.X:G3},{p.AxisVWorld.Y:G3},{p.AxisVWorld.Z:G3}) d={p.SignedOffsetMm:G4}"), muted, false, null));
        }
        else if (state.PlaneSpec.Mode == SectionFrameMode.WorldSection || _host is not { UseVectorRenderer: true })
        {
            lines.Add((string.Create(CultureInfo.InvariantCulture,
                $"O({state.PlaneSpec.OriginMm.X:G4},{state.PlaneSpec.OriginMm.Y:G4},{state.PlaneSpec.OriginMm.Z:G4}) N({state.PlaneSpec.Normal.X:G3},{state.PlaneSpec.Normal.Y:G3},{state.PlaneSpec.Normal.Z:G3}) d={state.PlaneSpec.SignedOffsetMm:G4}"), muted, false, null));
        }
        else lines.Add(("Plane unavailable", muted, false, null));

        if (state.ErrorMessage is { } err)
            lines.Add(($"Error: {Trim(err, 56)}", new SolidColorBrush(failColor), false, null));
        else if (state.Comparison is { } comp)
        {
            if (comp.IncompatibleAssemblyReason is not null)
                lines.Add((compact ? "Split plane: env skipped" : "Split assembly plane: env skipped", new SolidColorBrush(warnColor), false, null));
            bool worldDiffersFromDet = state.IsWorldPlaneDifferentFromClassic ||
                (state.PlaneSpec.Mode == SectionFrameMode.WorldSection && _host?.DataContext is MainViewModel mvm &&
                 (Math.Abs(mvm.DetectorYMm - state.PlaneSpec.SignedOffsetMm) > 1e-4 || Math.Abs(mvm.DetectorAzimuthPhiDeg) > 1e-4));
            if (worldDiffersFromDet && _host is not { UseVectorRenderer: true })
                lines.Add((compact ? "World cut ≠ Classic view" : "World cut differs from Classic view", new SolidColorBrush(warnColor), false, null));

            int pass = comp.Rows.Count(r => r.Status == MeshComparisonStatus.Pass);
            int empty = comp.Rows.Count(r => r.Status == MeshComparisonStatus.PassEmpty);
            int fail = comp.FailedCount;
            int meshOnly = comp.Rows.Count(r => r.Status == MeshComparisonStatus.MeshOnlyAnalyticUnsupported);
            int skipped = comp.Rows.Count(r => r.Status is MeshComparisonStatus.SkippedProjected or MeshComparisonStatus.SkippedMarker or MeshComparisonStatus.SkippedIncompatibleFrame or MeshComparisonStatus.SkippedUnsupportedAnalytic);
            bool hasSliceGeomWarn = state.DetectorSlice?.PlacementSlices.Any(ps =>
                (ps.Flags & (MeshSliceFlags.CoplanarFaces | MeshSliceFlags.OpenContour | MeshSliceFlags.AmbiguousJunction)) != 0) == true;

            if (state.DetectorSlice?.IsEmptyCut == true && !state.IsSlicing)
                lines.Add(("Empty section (0 contours)", muted, false, null));
            else if (LastDrawnSegmentCount == 0 && !state.IsSlicing)
                lines.Add(($"Pass {pass} · Empty {empty} · Skip {skipped} (0 in view)", muted, false, null));
            else
                lines.Add(($"Pass {pass} · Empty {empty} · Skip {skipped}" + (fail > 0 ? $" · Fail {fail}" : ""), fail > 0 ? new SolidColorBrush(failColor) : fg, false, null));

            if (!compact)
            {
                lines.Add(("Matched mesh contour", muted, false, okColor));
                if (meshOnly > 0) lines.Add(("Mesh only (unsupported)", muted, false, meshOnlyColor));
                if (fail > 0) lines.Add(("Offset / topology mismatch", muted, false, failColor));
                if (hasSliceGeomWarn) lines.Add(("Coplanar / open / split", muted, false, warnColor));
            }
        }
        else if (!state.IsSlicing && state.TrustState is not (SceneTrustState.NativePreview or SceneTrustState.Partial))
        {
            lines.Add(("Contours suppressed", muted, false, null));
        }

        if (!compact)
            lines.Add(("Ref only · Parts = analytic mm", muted, false, null));

        double fontSize = compact ? 10.0 : 10.5;
        double maxTextW = 0.0;
        var formatted = new List<(FormattedText Ft, Color? Swatch)>(lines.Count);
        foreach (var line in lines)
        {
            var ft = new FormattedText(line.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default, FontStyle.Normal, line.Bold ? FontWeight.SemiBold : FontWeight.Normal),
                fontSize, line.Brush);
            double extra = line.Swatch.HasValue ? 20.0 : 0.0;
            maxTextW = Math.Max(maxTextW, ft.Width + extra);
            formatted.Add((ft, line.Swatch));
        }

        double maxCardW = Math.Max(140.0, w - 24.0);
        double cardW = Math.Min(maxCardW, Math.Ceiling(maxTextW) + 24.0);
        double lineH = compact ? 13.5 : 15.0;
        double cardH = 12.0 + formatted.Count * lineH;
        double top = compact ? 36.0 : 10.0; // Clear top-left single-line badge on narrow Setup panes.
        if (compact && _host is { UseVectorRenderer: true } host)
            top = Math.Max(top, host.VectorStatusBounds.Bottom + 6);
        double left = Math.Max(8.0, w - cardW - 10.0);
        if (top + cardH > h - 78.0 && h > 160)
            top = Math.Max(8.0, h - cardH - 78.0);

        var rect = new Rect(left, top, cardW, cardH);
        LastLegendBounds = rect;
        context.DrawRectangle(cardBg, cardBorder, rect, 5);
        double y = top + 6.0;
        foreach (var (ft, swatch) in formatted)
        {
            double x = left + 10.0;
            if (swatch.HasValue)
            {
                var swPen = new Pen(new SolidColorBrush(swatch.Value), 2.0, new DashStyle([4.0, 2.5], 0.0));
                double midY = y + ft.Height * 0.5;
                context.DrawLine(swPen, new Point(x, midY), new Point(x + 15.0, midY));
                x += 20.0;
            }
            using (context.PushClip(rect.Deflate(4)))
                context.DrawText(ft, new Point(x, y));
            y += lineH;
        }
    }

    private static bool IsEnvironmentPlacement(string partId, string name) =>
        partId is "room" or "bench" or "shield" or "liner" or "inner" ||
        partId.StartsWith("object/", StringComparison.Ordinal) ||
        name.StartsWith("LeadShield_", StringComparison.Ordinal) ||
        name.StartsWith("SnLiner_", StringComparison.Ordinal) ||
        name.StartsWith("CuLiner_", StringComparison.Ordinal);

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    /// <summary>
    /// Double-precision Liang–Barsky line segment clipper preventing huge screen coordinates at 5000x zoom.
    /// </summary>
    internal static bool ClipSegment(ref Point a, ref Point b, Rect bounds)
    {
        if (!double.IsFinite(a.X) || !double.IsFinite(a.Y) || !double.IsFinite(b.X) || !double.IsFinite(b.Y))
            return false;
        double x0 = a.X, y0 = a.Y, x1 = b.X, y1 = b.Y;
        double dx = x1 - x0, dy = y1 - y0;
        double t0 = 0.0, t1 = 1.0;

        bool Clip(double p, double q)
        {
            if (Math.Abs(p) <= 1e-18) return q >= 0.0;
            double r = q / p;
            if (p < 0.0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        if (!Clip(-dx, x0 - bounds.Left) || !Clip(dx, bounds.Right - x0) ||
            !Clip(-dy, y0 - bounds.Top) || !Clip(dy, bounds.Bottom - y0))
            return false;

        a = new Point(x0 + t0 * dx, y0 + t0 * dy);
        b = new Point(x0 + t1 * dx, y0 + t1 * dy);
        return true;
    }
}
