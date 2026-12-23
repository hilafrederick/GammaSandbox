using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class DetectorSchematicControl
{
    private bool _useVectorRenderer = GpuViewportPreference.DefaultVector2D;
    private readonly SceneScopeId _localSchematicScope = SceneScopeId.ForMain(Guid.NewGuid().ToString("N"));
    private SectionPlaneSpec _vectorPlane = SectionPlaneSpec.DefaultDetectorXZ;
    private GeometrySceneUpdate? _vectorScene;
    private GeometryRequest? _vectorRequest;
    private SchematicModel2D? _vectorModel;
    private SchematicParts? _vectorParts;
    private Rect2D? _vectorResetBounds;
    private SchematicProjectionSnapshot? _pathProjection;
    private readonly Dictionary<SchematicShape2D, SchematicVectorGeometry.Paths?> _vectorPaths = [];
    private readonly Dictionary<(string Text, double Size, Color Color, double Width), FormattedText> _vectorText = [];
    private Rect _vectorStatusBounds;
    private bool _vectorRefreshPending;

    internal bool UseVectorRenderer => _useVectorRenderer;
    internal bool IsVectorWorldSection => UseVectorRenderer && _vectorPlane.Mode == SectionFrameMode.WorldSection;
    internal Rect VectorStatusBounds => _vectorStatusBounds;
    internal bool VectorCanDrawPart(string id) => !GetVectorFitArea(SchematicFit.Selected, id).IsEmpty;
    internal int LastVectorHatchCount { get; private set; }
    internal event Action? VectorRendererChanged;

    internal void ConnectVectorControls(ToggleButton toggle, SchematicMeshOverlayController overlay)
    {
        // Each host can switch independently, without touching its 3D settings or draft.
        toggle.IsChecked = UseVectorRenderer;
        toggle.IsCheckedChanged += (_, _) => SetVectorRenderer(toggle.IsChecked == true);
        overlay.StateChanged += state =>
        {
            _vectorMeshOverlayVisible = state.IsEnabled;
            SetVectorPlane(state.PlaneSpec);
            if (UseVectorRenderer) InvalidateVisual();
        };
    }

    internal void SetVectorRenderer(bool enabled)
    {
        if (_useVectorRenderer == enabled) return;
        _useVectorRenderer = enabled;
        if (_hasProjection) _pendingFit = SchematicFit.All;
        _hasProjection = false;
        InvalidateVectorModel();
        VectorRendererChanged?.Invoke();
    }

    internal void SetVectorPlane(SectionPlaneSpec plane)
    {
        if (plane == _vectorPlane) return;
        _vectorPlane = plane;
        if (!UseVectorRenderer) return;
        _hasProjection = false;
        _pendingFit = SchematicFit.All;
        InvalidateVectorModel();
    }

    internal void SetSchematicScene(GeometrySceneUpdate? update)
    {
        _vectorScene = update;
        if (UseVectorRenderer) InvalidateVectorModel();
    }

    private void InvalidateVectorInputs()
    {
        _vectorScene = null;
        _vectorRequest = null;
        InvalidateVectorModel(notify: false);
    }

    private void InvalidateVectorModel(bool notify = true)
    {
        _vectorModel = null;
        _vectorParts = null;
        _vectorResetBounds = null;
        _vectorPaths.Clear();
        _vectorText.Clear();
        if (!notify || _vectorRefreshPending) return;
        _vectorRefreshPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _vectorRefreshPending = false;
            InspectionChanged?.Invoke();
            InvalidateVisual();
        });
    }

    internal SchematicModel2D? VectorModel
    {
        get
        {
            if (!UseVectorRenderer || (_viewModel ?? DataContext as MainViewModel) is not { } vm) return null;
            if (_vectorModel is not null) return _vectorModel;
            try
            {
                var request = _vectorScene?.LocalPreview ?? (_vectorRequest ??=
                    SceneSnapshotAdapter.CreateGeometryRequest(vm, _localSchematicScope, new(_localSchematicScope, 0)));
                var overlaps = vm.GetGeometryWarningSummary().OverlappingCustomObjects
                    .Select(o => o.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var native = _vectorScene is { Status.State: SceneTrustState.NativePreview or SceneTrustState.Partial }
                    ? _vectorScene.NativeScene : null;
                return _vectorModel = SchematicModelBuilder.Build(native, request, _vectorPlane,
                    SourceLabel(vm), overlappingCustomObjectIds: overlaps);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or FormatException)
            {
                return _vectorModel = SchematicModel2D.Invalid(_vectorPlane, [ex.Message]);
            }
        }
    }

    private SchematicParts? VectorParts => VectorModel is { } model
        ? _vectorParts ??= new SchematicParts(model, ToCanvasRegion)
        : null;

    private PartRegion ToCanvasRegion(OrientedRegion2D region, CoordinateFrame frame)
    {
        var projection = VectorProjection(0, 0, 1);
        bool local = frame == CoordinateFrame.DetectorLocalMm;
        Point center = SchematicVectorGeometry.ToCanvas(region.CenterMm, local, projection);
        return new PartRegion(center, region.WidthMm, region.HeightMm,
            region.AngleRad + (local ? projection.DetectorTiltRad : 0));
    }

    private SchematicProjectionSnapshot VectorProjection(double cx, double cy, double scale)
    {
        var vm = (_viewModel ?? DataContext as MainViewModel)!;
        return new(cx, cy, scale, _lastBaseScale, vm.DetectorXMm, vm.DetectorZMm,
            vm.DetectorTiltThetaDeg * (Math.PI / 180), Bounds.Size);
    }

    private bool ShowsVectorShape(SchematicModel2D model, SchematicShape2D shape)
    {
        if (shape.Classification == SchematicElementClassification.Unsupported) return false;
        if (model.ActivePlaneSpec.Mode == SectionFrameMode.WorldSection &&
            shape.Classification == SchematicElementClassification.AbstractMarker) return false;
        if (shape.LegendRole == SchematicLegendRole.Standoff && !Shows(SchematicLayer.Dimensions)) return false;
        if (IsEnvironmentShape(model, shape) && !Shows(SchematicLayer.Environment)) return false;
        return shape.CustomObjectId is not { } id ||
            (ShowCustomEnvironmentObjects && !ObjectFilter.Hidden.Contains(id));
    }

    private static bool IsEnvironmentShape(SchematicModel2D model, SchematicShape2D shape) =>
        shape.LegendRole is SchematicLegendRole.ShieldLead or SchematicLegendRole.ShieldTin or
            SchematicLegendRole.ShieldCopper or SchematicLegendRole.ShieldCavity or
            SchematicLegendRole.CountingRoom or SchematicLegendRole.CountingTable or
            SchematicLegendRole.CustomObject or SchematicLegendRole.CustomObjectOverlap or SchematicLegendRole.Atmosphere
        || model.FindPart(shape.PartId)?.SetupTarget.Section == SetupSection.Environment;

    private static bool IsSourceShape(SchematicModel2D model, SchematicShape2D shape) =>
        shape.LegendRole is >= SchematicLegendRole.SourceContainer and <= SchematicLegendRole.SourceEmissionPlane
            or SchematicLegendRole.Standoff
        || model.FindPart(shape.PartId)?.SetupTarget.Section == SetupSection.Source;

    private Rect2D GetVectorFitArea(SchematicFit target, string? selected = null)
    {
        if (VectorModel is not { IsValid: true } model) return Rect2D.Empty;
        bool world = model.ActivePlaneSpec.Mode == SectionFrameMode.WorldSection;
        var projection = VectorProjection(0, 0, 1);
        var area = Rect2D.Empty;
        var part = model.FindPart(selected);
        if (target == SchematicFit.Selected && part is not { IsEnabled: true, IsValid: true }) return area;
        foreach (var shape in model.Shapes)
        {
            if (!ShowsVectorShape(model, shape) || shape.ExactBoundsMm.IsEmpty) continue;
            bool environment = IsEnvironmentShape(model, shape);
            bool source = IsSourceShape(model, shape);
            bool include = target switch
            {
                SchematicFit.All => true,
                SchematicFit.Source => source && shape.LegendRole != SchematicLegendRole.Standoff,
                SchematicFit.Detector => !environment && !source,
                SchematicFit.Selected => shape.PartId == selected ||
                    (shape.PlacementId is { } id && part!.PlacementIds.Contains(id)) ||
                    (selected == "source" && source && shape.LegendRole != SchematicLegendRole.Standoff),
                _ => false
            };
            if (!include) continue;
            var bounds = SchematicVectorGeometry.ToCanvasBounds(shape.ExactBoundsMm,
                shape.ReferenceFrame == CoordinateFrame.DetectorLocalMm, projection);
            area = area.Union(new(bounds.Left, -bounds.Bottom, bounds.Right, -bounds.Top));
        }

        // Synthetic editing regions such as the rear bore don't have an independent placement.
        // Only detector-schematic mode can use them as framing geometry.
        if (!world && part is not null && Visible(part))
        {
            var region = ToCanvasRegion(part.Region, part.ReferenceFrame);
            var r = part.ObjectId == null && part.SetupTarget.Section != SetupSection.Environment ? region.Detail : region.Bounds;
            if (area.IsEmpty || !region.Detail.Equals(region.Bounds))
                return new(r.Left, -r.Bottom, r.Right, -r.Top);
        }
        if (!world && target == SchematicFit.Source && model.FindPart("source") is { } sourcePart)
        {
            var region = ToCanvasRegion(sourcePart.Region, sourcePart.ReferenceFrame);
            if (!region.Detail.Equals(region.Bounds))
            {
                var r = region.Detail;
                return new(r.Left, -r.Bottom, r.Right, -r.Top);
            }
        }

        return area;
    }

    private double GetVectorMinimumZoom()
    {
        Rect2D bounds = GetVectorFitArea(SchematicFit.All);
        if (bounds.IsEmpty) return MinimumZoom;
        double requestedScale = SchematicModel2D.ComputeFitScale(Bounds.Width, Bounds.Height, bounds, marginTop: 80);
        return Math.Clamp(.2 * requestedScale / (_lastBaseScale > 0 ? _lastBaseScale : 1), 1e-6, MinimumZoom);
    }

    private Rect2D GetVectorResetBounds(SchematicModel2D model)
    {
        var projection = VectorProjection(0, 0, 1);
        var area = Rect2D.Empty;
        foreach (var shape in model.Shapes)
        {
            // Fit all can include a room tens of metres wide. Reset should
            // show the apparatus and nearby custom geometry at a useful scale.
            if (shape.LegendRole is SchematicLegendRole.CountingRoom or SchematicLegendRole.CountingTable ||
                shape.ExactBoundsMm.IsEmpty || shape.Classification == SchematicElementClassification.Unsupported ||
                model.ActivePlaneSpec.Mode == SectionFrameMode.WorldSection &&
                shape.Classification == SchematicElementClassification.AbstractMarker) continue;
            var bounds = SchematicVectorGeometry.ToCanvasBounds(shape.ExactBoundsMm,
                shape.ReferenceFrame == CoordinateFrame.DetectorLocalMm, projection);
            area = area.Union(new(bounds.Left, -bounds.Bottom, bounds.Right, -bounds.Top));
        }
        if (!area.IsEmpty && !IsVectorWorldSection && model.Shapes.Any(s => s.CustomObjectId is not null))
        {
            double span = Math.Max(Math.Abs(area.MinX), Math.Abs(area.MaxX));
            area = area with { MinX = -span, MaxX = span };
        }
        return area;
    }

    private void RenderVector(DrawingContext context, MainViewModel vm, bool isLight)
    {
        LastInfoCardBounds = LastWarningBadgeBounds = LastLegendBounds = LastNavigationHudBounds = LastFoilCardBounds = default;
        LastLegendRowBounds = Array.Empty<Rect>();
        AnnotationBounds.Clear();
        LastVectorHatchCount = 0;
        var model = VectorModel!;
        double w = Bounds.Width, h = Bounds.Height;
        var core = _vectorResetBounds ??= GetVectorResetBounds(model);
        if (core.IsEmpty) core = GetVectorFitArea(SchematicFit.All);
        _lastBaseScale = core.IsEmpty ? 1 : Math.Clamp(SchematicModel2D.ComputeFitScale(w, h, core,
            marginX: 80, marginTop: 88), model.Shapes.Any(s => s.CustomObjectId is not null) ? 1e-4 : 1e-6,
            vm.IsRectangular ? 12 : 4.5);

        // Keep the unpanned origin independent of zoom so wheel bursts and a
        // later repaint use exactly the same anchor arithmetic.
        double cx = w / 2 - core.Center.X * _lastBaseScale;
        double cy = h / 2 + core.Center.Z * _lastBaseScale;
        if (_pendingFit is { } fit)
        {
            _pendingFit = null;
            var area = GetVectorFitArea(fit, fit == SchematicFit.Selected ? _partId : null);
            if (!area.IsEmpty)
            {
                double top = 80, bottom = 92;
                double next = Math.Min(Math.Max(40, w - 96) / Math.Max(.001, area.Width),
                    Math.Max(40, h - top - bottom) / Math.Max(.001, area.Height));
                _zoomFactor = Math.Clamp(next / _lastBaseScale, GetVectorMinimumZoom(), MaximumZoom);
                double fittedScale = _lastBaseScale * _zoomFactor;
                _panOffset = new(w / 2 - area.Center.X * fittedScale - cx,
                    (h + top - bottom) / 2 + area.Center.Z * fittedScale - cy);
            }
            else if (fit == SchematicFit.All)
            {
                _zoomFactor = 1;
                _panOffset = default;
            }
        }

        _lastCx = cx + _panOffset.X;
        _lastCy = cy + _panOffset.Y;
        _lastScale = _lastBaseScale * _zoomFactor;
        _hasProjection = true;
        var projection = VectorProjection(_lastCx, _lastCy, _lastScale);
        RecordOverlayProjection(projection.DetectorTiltRad, projection.DetectorXMm, projection.DetectorZMm);
        if (_pathProjection != projection)
        {
            _pathProjection = projection;
            _vectorPaths.Clear();
        }

        if (Shows(SchematicLayer.Grid))
            DrawMetricGrid(context, w, h, _lastCx, _lastCy, _lastScale, vm.ColorSettings.GridFloorColor);

        var visible = model.Shapes.Where(shape => ShowsVectorShape(model, shape)).ToArray();
        var selected = model.FindPart(_partId);
        var highlights = new List<Geometry>();
        foreach (var shape in visible.OrderBy(s => VectorDrawOrder(model, s)))
        {
            if (!_vectorPaths.TryGetValue(shape, out var geometry))
            {
                geometry = SchematicVectorGeometry.Build(shape, projection);
                _vectorPaths.Add(shape, geometry);
            }
            if (geometry is null) continue;
            DrawVectorShape(context, vm, shape, geometry, isLight);
            if (geometry.Outline is { } outline && selected is { IsEnabled: true } &&
                (shape.PartId == selected.Id || shape.PlacementId is { } id && selected.PlacementIds.Contains(id)))
                highlights.Add(outline);
        }
        DrawVectorHighlight(context, highlights, selected, projection, isLight);
        DrawNavigationHud(context, w, h, _lastScale, vm, isLight);
        DrawVectorStatus(context, vm, model, visible.Any(s => s.Contours.Length > 0), isLight);
        DrawVectorFoilMeasurements(context, vm, model, visible, isLight);
        DrawPartAnnotations(context, projection.WorldToScreen, _lastScale, vm, isLight);
    }

    private static int VectorDrawOrder(SchematicModel2D model, SchematicShape2D shape)
    {
        if (shape.Classification == SchematicElementClassification.AbstractMarker) return 4;
        if (shape.Classification == SchematicElementClassification.ProjectedSilhouette) return 3;
        if (IsEnvironmentShape(model, shape)) return -1;
        return IsSourceShape(model, shape) ? 2 : 1;
    }

    private void DrawVectorShape(DrawingContext context, MainViewModel vm, SchematicShape2D shape,
        SchematicVectorGeometry.Paths paths, bool light)
    {
        var (fill, edge) = VectorPaint(vm, shape.LegendRole, shape.MaterialKey, light, shape.CustomObjectId);
        bool projected = shape.Classification == SchematicElementClassification.ProjectedSilhouette;
        bool marker = shape.Classification == SchematicElementClassification.AbstractMarker;
        if (paths.Fill is { } area)
        {
            var brush = projected && fill is ISolidColorBrush solid
                ? new SolidColorBrush(solid.Color, .55 * solid.Opacity)
                : fill;
            context.DrawGeometry(brush, null, area);
            if (shape.IsHatched && paths.VisibleBounds.Width > 2 && paths.VisibleBounds.Height > 2)
                DrawVectorHatches(context, area, paths.VisibleBounds, (ISolidColorBrush)edge);
        }

        var pen = new Pen(edge, marker ? 1.5 : .7,
            projected || shape.LegendRole == SchematicLegendRole.Standoff ? DashStyle.Dash : null);
        if (paths.Outline is { } outline) context.DrawGeometry(null, pen, outline);
        if (paths.Marker is { } point) context.DrawEllipse(null, pen, point, 3, 3);
    }

    private void DrawVectorHatches(DrawingContext context, Geometry area, Rect visible, ISolidColorBrush edge)
    {
        // Geometry and its extent have already been clipped in model space. The
        // screen-space hatch density is thus bounded by this viewport.
        var pen = new Pen(new SolidColorBrush(edge.Color, .22), .7);
        using (context.PushGeometryClip(area))
        {
            for (double x = visible.Left - visible.Height; x <= visible.Right; x += 11)
            {
                context.DrawLine(pen, new Point(x, visible.Bottom), new Point(x + visible.Height, visible.Top));
                LastVectorHatchCount++;
            }
        }
    }

    private void DrawVectorHighlight(DrawingContext ctx, List<Geometry> outlines, SchematicPartEntry? selected,
        SchematicProjectionSnapshot projection, bool light)
    {
        if (selected is null || !Visible(selected)) return;
        var halo = new Pen(PaletteBrush(light ? Colors.White : Color.Parse("#102338")), 3.4);
        var edge = new Pen(PaletteBrush(light ? Color.Parse("#075985") : Color.Parse("#67E8F9")), 1.6);
        foreach (var outline in outlines)
        {
            ctx.DrawGeometry(null, halo, outline);
            ctx.DrawGeometry(null, edge, outline);
        }
        if (outlines.Count != 0 || _vectorPlane.Mode == SectionFrameMode.WorldSection) return;

        // Editing regions such as the bore can have no solid of their own.
        // Draw their oriented boundary as an inspection guide.
        var corners = selected.Region.Corners();
        Point At(Vec2D p)
        {
            var canvas = SchematicVectorGeometry.ToCanvas(p, selected.ReferenceFrame == CoordinateFrame.DetectorLocalMm, projection);
            return projection.WorldToScreen(canvas.X, -canvas.Y);
        }
        var clip = new Rect(Bounds.Size).Inflate(4);
        for (int i = 0; i < corners.Length; i++)
        {
            Point a = At(corners[i]), b = At(corners[(i + 1) % corners.Length]);
            if (!SchematicMeshOverlayControl.ClipSegment(ref a, ref b, clip)) continue;
            ctx.DrawLine(halo, a, b);
            ctx.DrawLine(edge, a, b);
        }
    }

    private bool Visible(SchematicPartEntry part) => part.IsEnabled && part.IsValid &&
        (part.SetupTarget.Section != SetupSection.Environment || VectorEnvironmentVisible(part.ObjectId));

    internal bool VectorEnvironmentVisible(string? objectId) => Shows(SchematicLayer.Environment) &&
        (objectId is null || ShowCustomEnvironmentObjects && !ObjectFilter.Hidden.Contains(objectId));

    private (IBrush Fill, IBrush Stroke) VectorPaint(MainViewModel vm, SchematicLegendRole role, string material,
        bool light, string? objectId = null)
    {
        var colors = vm.ColorSettings;
        if (role == SchematicLegendRole.ActiveCrystal)
            return (GetCrystalBrush(material, vm), GetCrystalOutlineBrush(material, vm));
        var custom = objectId is null ? null : vm.EnvironmentCustomObjects.FirstOrDefault(o => o.Id == objectId);
        Color fill = role switch
        {
            SchematicLegendRole.DeadLayer => Color.Parse("#9462B2"),
            SchematicLegendRole.Housing => colors.HousingColor,
            SchematicLegendRole.EntranceWindow => colors.CryostatColor,
            SchematicLegendRole.Reflector => Color.Parse("#E2E8F0"),
            SchematicLegendRole.OpticalWindow => Color.Parse("#7DD3FC"),
            SchematicLegendRole.PmtBase => Color.Parse("#64748B"),
            SchematicLegendRole.WellLiner => colors.WellCavityColor,
            SchematicLegendRole.CopperCup or SchematicLegendRole.ContactPin => colors.ShieldCopperColor,
            SchematicLegendRole.SourceContainer or SchematicLegendRole.SourceCapsulePlug => colors.SourceContainerColor,
            SchematicLegendRole.SourceMatrix => colors.SourceActiveColor,
            SchematicLegendRole.SourceActiveDeposit or SchematicLegendRole.SourceEmissionPlane => colors.SourceActiveColor,
            SchematicLegendRole.SourceCapsuleWindow => colors.CryostatColor,
            SchematicLegendRole.SourceCapsuleBacking => colors.HousingColor,
            SchematicLegendRole.SourceFoilLayer => FoilColor(material switch
                { "G4_Pt" => 0, "G4_KAPTON" => 1, "G4_Al" => 2, _ => 3 }),
            SchematicLegendRole.ShieldLead => colors.ShieldLeadColor,
            SchematicLegendRole.ShieldTin => colors.ShieldTinColor,
            SchematicLegendRole.ShieldCopper => colors.ShieldCopperColor,
            SchematicLegendRole.CountingRoom => Color.Parse(light ? "#CBD5E1" : "#334155"),
            SchematicLegendRole.CountingTable => Color.Parse(light ? "#C4A485" : "#674D38"),
            SchematicLegendRole.CustomObjectOverlap => Color.Parse("#EF4444"),
            SchematicLegendRole.CustomObject => custom is null ? Color.Parse(light ? "#7FBBAD" : "#3C8176") :
                NativeGeometryAppearance.ResolveCustomObjectColor(custom),
            SchematicLegendRole.Standoff => Color.Parse(light ? "#8A4A0B" : "#FBBF24"),
            _ => colors.BackgroundColor
        };
        Color ink = role is SchematicLegendRole.SourceEmissionPlane or SchematicLegendRole.Standoff or
            SchematicLegendRole.CustomObject or SchematicLegendRole.CustomObjectOverlap
            ? fill : Color.Parse(light ? "#334155" : "#BAC9DB");
        var body = role switch
        {
            SchematicLegendRole.SourceMatrix => new SolidColorBrush(colors.RenderGeometryColor(fill), .48),
            SchematicLegendRole.SourceContainer => new SolidColorBrush(colors.RenderGeometryColor(fill), .72),
            SchematicLegendRole.CustomObject or SchematicLegendRole.CustomObjectOverlap =>
                new SolidColorBrush(colors.RenderGeometryColor(fill), .27),
            _ => PaletteBrush(fill)
        };
        return (body, PaletteBrush(ink));
    }

    private List<(string Label, IBrush Fill, IBrush Stroke)> VectorLegend(MainViewModel vm, SchematicModel2D model)
    {
        var bg = vm.ColorSettings.BackgroundColor;
        bool light = bg.R * .299 + bg.G * .587 + bg.B * .114 > 130;
        return model.Legend.Select(row =>
        {
            var paint = VectorPaint(vm, row.Role, row.MaterialKey, light, model.FindPart(row.PartId)?.ObjectId);
            return (row.Label, paint.Fill, paint.Stroke);
        }).ToList();
    }
}
