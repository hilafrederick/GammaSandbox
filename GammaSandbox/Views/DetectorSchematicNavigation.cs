using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal enum SchematicFit { All, Detector, Source, Selected }
[Flags]
internal enum SchematicLayer { Dimensions = 1, Labels = 2, Materials = 4, Grid = 8, Environment = 16 }

public partial class DetectorSchematicControl
{
    internal static readonly (SchematicFit Target, string Label)[] FitOptions =
    [
        (SchematicFit.All, "Fit all"), (SchematicFit.Detector, "Fit detector"),
        (SchematicFit.Source, "Fit source"), (SchematicFit.Selected, "Fit selected")
    ];

    internal static readonly (SchematicLayer Layer, string Label)[] LayerOptions =
    [
        (SchematicLayer.Dimensions, "Dimensions"), (SchematicLayer.Labels, "Labels"),
        (SchematicLayer.Materials, "Material names"), (SchematicLayer.Grid, "Grid"),
        (SchematicLayer.Environment, "Environment outlines")
    ];

    private SchematicFit? _pendingFit;
    private SchematicLayer _layers = SchematicLayer.Dimensions | SchematicLayer.Labels |
        SchematicLayer.Materials | SchematicLayer.Grid | SchematicLayer.Environment;
    private string? _partId;
    private SchematicParts? _parts;
    private bool _refreshPending;
    internal bool Interactive { get; set; }
    internal event Action? InspectionChanged;
    internal SchematicParts? Parts => UseVectorRenderer ? VectorParts :
        _parts ??= _viewModel is { } vm
            ? new(vm, SchematicParts.SourceDimensions(vm), vm.ComputeEnvironmentGeometryBounds()) : null;
    internal SchematicPart? SelectedPart => _partId == null ? null : Parts?.Find(_partId);
    internal string? FitUnavailable => SelectedPart is not { } p ? "select a part" :
        !p.Enabled ? "unavailable geometry" : !Visible(p) ? "outline hidden" :
        UseVectorRenderer && !VectorCanDrawPart(p.Id) ? "outside the active section" : null;
    internal bool Shows(SchematicLayer layer) => (_layers & layer) != 0;
    internal bool Visible(SchematicPart part) => part.Enabled && (part.Section != SetupSection.Environment ||
        Shows(SchematicLayer.Environment) && (part.ObjectId == null ||
            ShowCustomEnvironmentObjects && !ObjectFilter.Hidden.Contains(part.ObjectId)));

    internal void ToggleLayer(SchematicLayer layer)
    {
        _layers ^= layer;
        OnOutlineVisibilityChanged();
    }

    private void OnOutlineVisibilityChanged()
    {
        InspectionChanged?.Invoke();
        InvalidateVisual();
    }

    internal void SelectPart(string? id)
    {
        if (_partId == id) return;
        _partId = id;
        InspectionChanged?.Invoke();
        InvalidateVisual();
    }

    internal void Fit(SchematicFit target)
    {
        if (target == SchematicFit.Selected && FitUnavailable is not null) return;
        _pendingFit = target;
        InvalidateVisual();
    }

    public void FitSource() => Fit(SchematicFit.Source);

    // Resolve after layout, including a newly revealed compact Setup preview.
    private void Frame(SchematicFit target, double width, double height, double cx, double cy)
    {
        if (Parts is not { } parts) return;
        Rect area;
        switch (target)
        {
            case SchematicFit.Detector:
                area = parts.Detector.Bounds;
                break;
            case SchematicFit.Source:
                area = _viewModel!.IsCompositeFoilSource ? parts.Source.Region.Detail : parts.Source.Region.Bounds;
                break;
            case SchematicFit.Selected:
                if (SelectedPart is not { } part || !Visible(part)) return;
                area = part.ObjectId == null && part.Section != SetupSection.Environment ? part.Region.Detail : part.Region.Bounds;
                break;
            default:
                area = parts.Detector.Bounds.Union(parts.Source.Region.Bounds);
                foreach (var item in parts.Items)
                    if (item.Section == SetupSection.Environment && Visible(item)) area = area.Union(item.Region.Bounds);
                break;
        }

        double top = height > 440 ? 80 : 44, bottom = 92;
        bool foil = _viewModel!.IsCompositeFoilSource &&
            (target == SchematicFit.Source || target == SchematicFit.Selected && SelectedPart?.Section == SetupSection.Source);
        if (foil && height > 290) top = 122;
        double availableH = Math.Max(40, height - top - bottom);
        double desired = Math.Min(Math.Max(40, width - 96) / Math.Max(.001, area.Width),
            availableH / Math.Max(.001, area.Height));
        double zoom = Math.Clamp(desired / _lastBaseScale, GetEffectiveMinimumZoom(), MaximumZoom);
        double next = _lastBaseScale * zoom;
        double x = width / 2 - area.Center.X * next;
        double y = (height + top - bottom) / 2 - area.Center.Y * next;
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(next)) return;
        _panOffset = new Point(x - cx, y - cy);
        _zoomFactor = zoom;
    }

    private double NiceMetricLength(double targetMm)
    {
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(targetMm)));
        double fraction = targetMm / magnitude;
        return (fraction >= 5 ? 5 : fraction >= 2 ? 2 : 1) * magnitude;
    }

    private string MetricLength(double mm) => mm < 1
        ? (mm * 1000).ToString("0.###", CultureInfo.InvariantCulture) + " µm"
        : mm >= 1000 ? (mm / 1000).ToString("0.###", CultureInfo.InvariantCulture) + " m"
        : mm.ToString("0.###", CultureInfo.InvariantCulture) + " mm";

    private void DrawMetricGrid(DrawingContext context, double width, double height,
        double cx, double cy, double scale, Color color)
    {
        if (!double.IsFinite(scale) || scale <= 0) return;
        double step = NiceMetricLength(48 / scale) * scale;
        if (!double.IsFinite(step) || step < 4.0) return;
        var pen = new Pen(PaletteBrush(color), 0.7);
        // Positive modulo keeps the physical origin stable while panning offscreen.
        for (double x = (cx % step + step) % step; x < width; x += step)
            context.DrawLine(pen, new Point(x, 0), new Point(x, height));
        for (double y = (cy % step + step) % step; y < height; y += step)
            context.DrawLine(pen, new Point(0, y), new Point(width, y));
    }

    private void DrawNavigationHud(DrawingContext context, double width, double height, double scale,
        MainViewModel vm, bool isLight)
    {
        if (width < 190 || height < 100) return;
        var foreground = PaletteBrush(isLight ? Color.Parse("#242424") : Color.Parse("#E2E8F0"));
        var background = PaletteBrush(vm.ColorSettings.BackgroundColor);
        double lengthMm = NiceMetricLength(Math.Clamp(width * 0.2, 60, 120) / scale);
        double pixels = lengthMm * scale;

        var zoomFmt = CreateFormattedText(ZoomReadout, 12.5, foreground, FontWeight.SemiBold);
        var scaleFmt = CreateFormattedText(MetricLength(lengthMm), 11.5, foreground, FontWeight.SemiBold);
        double contentW = Math.Max(pixels, Math.Max(zoomFmt.Width, scaleFmt.Width));
        double cardW = Math.Max(164.0, contentW + 24.0);
        const double cardH = 64.0;
        double left = width - cardW - 14.0;
        double top = height - cardH - 14.0;
        var navRect = new Rect(left, top, cardW, cardH);
        LastNavigationHudBounds = navRect;

        context.DrawRectangle(background, new Pen(foreground, 0.7), navRect, 6);
        context.DrawText(zoomFmt, new Point(left + 12.0, top + 7.0));
        double x = left + 12.0;
        double y = top + 50.0;
        var ruler = new Pen(foreground, 1.1);
        context.DrawLine(ruler, new Point(x, y), new Point(x + pixels, y));
        context.DrawLine(ruler, new Point(x, y - 4), new Point(x, y + 4));
        context.DrawLine(ruler, new Point(x + pixels, y - 4), new Point(x + pixels, y + 4));
        context.DrawText(scaleFmt, new Point(x, y - scaleFmt.Height - 4.0));
    }

    private void DrawFoilMeasurements(DrawingContext context, Func<double, double, Point> screen,
        Matrix sourceTransform, SourceDisplayDimensions dimensions, double frontZ, MainViewModel vm,
        double width, double height, bool isLight)
    {
        var viewport = new Rect(12, 12, width - 24, Math.Max(1, height - 104));
        var visible = new List<(int Index, double Top, double Bottom, double Left, double Right, bool Horizontal)>();
        double upper = dimensions.BodyThickness;
        for (int i = 0; i < TypeMFoilDisk.Layers.Count; i++)
        {
            double lower = upper - TypeMFoilDisk.Layers[i].ThicknessMm;
            double MapZ(double z) => frontZ + (vm.EncapsulationInverted ? dimensions.BodyThickness - z : z);
            Point Transform(double x, double z) => sourceTransform.Transform(screen(x, MapZ(z)));
            var corners = new List<Point>
            {
                Transform(-dimensions.BodyRadius, upper), Transform(dimensions.BodyRadius, upper),
                Transform(dimensions.BodyRadius, lower), Transform(-dimensions.BodyRadius, lower)
            };
            var clipped = ClipPolygon(corners, viewport);
            if (clipped.Count >= 3)
            {
                double top = corners.Min(p => p.Y), bottom = corners.Max(p => p.Y);
                bool horizontal = Math.Abs(corners[0].Y - corners[1].Y) < 0.01;
                visible.Add((i, top, bottom, corners.Min(p => p.X), corners.Max(p => p.X), horizontal));
            }
            upper = lower;
        }
        if (visible.Count == 0) return;
        var text = PaletteBrush(isLight ? Color.Parse("#242424") : Color.Parse("#E2E8F0"));
        var background = PaletteBrush(vm.ColorSettings.BackgroundColor);

        var headerFmt = CreateFormattedText("Visible foil section · true physical scale", 12.0, text, FontWeight.Bold);
        var layerFmts = new List<FormattedText>(visible.Count);
        double maxTextW = headerFmt.Width;
        foreach (var layer in visible)
        {
            var definition = TypeMFoilDisk.Layers[layer.Index];
            var fmt = CreateFormattedText($"{definition.Name}: {MetricLength(definition.ThicknessMm)}", 11.0, text, FontWeight.SemiBold);
            maxTextW = Math.Max(maxTextW, fmt.Width);
            layerFmts.Add(fmt);
        }

        double foilCardW = Math.Min(width - 24.0, Math.Max(294.0, maxTextW + 24.0));
        const double lineStride = 18.0;
        const double topPad = 6.0;
        const double headerGap = 3.0;
        const double bottomPad = 6.0;
        double firstRowY = 12.0 + topPad + headerFmt.Height + headerGap;
        double lastRowBottom = visible.Count > 0
            ? firstRowY + (visible.Count - 1) * lineStride + layerFmts[visible.Count - 1].Height
            : firstRowY;
        double foilCardH = (lastRowBottom + bottomPad) - 12.0;
        var foilRect = new Rect(12, 12, foilCardW, foilCardH);
        if (Shows(SchematicLayer.Labels) && Shows(SchematicLayer.Materials) &&
            width >= maxTextW + 48 && foilRect.Bottom < height - 84)
        {
            LastFoilCardBounds = foilRect;
            context.DrawRectangle(background, new Pen(text, 0.7), foilRect, 6);
            context.DrawText(headerFmt, new Point(24, 12.0 + topPad));
        }
        for (int row = 0; row < visible.Count; row++)
        {
            var layer = visible[row];
            var definition = TypeMFoilDisk.Layers[layer.Index];
            if (LastFoilCardBounds != default)
                context.DrawText(layerFmts[row], new Point(24, firstRowY + row * lineStride));
            // Draw full-thickness calipers only when both actual boundaries fit.
            // Partial layers still have their complete thickness stated in the card.
            if (!layer.Horizontal || layer.Top < 16 || layer.Bottom > height - 96 || layer.Bottom - layer.Top < 22) continue;
            double x = width - 28;
            if (x < layer.Left || x > layer.Right) continue;
            var pen = new Pen(text, 1);
            context.DrawLine(pen, new Point(x, layer.Top), new Point(x, layer.Bottom));
            context.DrawLine(pen, new Point(x - 5, layer.Top), new Point(x + 5, layer.Top));
            context.DrawLine(pen, new Point(x - 5, layer.Bottom), new Point(x + 5, layer.Bottom));
            var labelFmt = CreateFormattedText(MetricLength(definition.ThicknessMm), 11.0, text, FontWeight.SemiBold);
            double labelW = Math.Max(82.0, labelFmt.Width + 14.0);
            double labelH = Math.Max(20.0, labelFmt.Height + 4.0);
            double pillY = (layer.Top + layer.Bottom - labelH) * 0.5;
            var pill = new Rect(x - labelW - 10.0, pillY, labelW, labelH);
            if (pill.Intersects(LastFoilCardBounds)) continue;
            if (Interactive) AnnotationBounds.Add(pill);
            context.DrawRectangle(background, null, pill, 3);
            context.DrawText(labelFmt, new Point(x - labelW - 3.0, pillY + (labelH - labelFmt.Height) * 0.5));
        }
    }

    private List<Point> ClipPolygon(List<Point> polygon, Rect bounds)
    {
        foreach (var edge in new[] { 0, 1, 2, 3 })
        {
            if (polygon.Count == 0) break;
            double Distance(Point p) => edge switch
            {
                0 => p.X - bounds.Left, 1 => bounds.Right - p.X,
                2 => p.Y - bounds.Top, _ => bounds.Bottom - p.Y
            };
            var result = new List<Point>();
            Point previous = polygon[^1];
            double previousDistance = Distance(previous);
            foreach (var current in polygon)
            {
                double distance = Distance(current);
                if ((distance >= 0) != (previousDistance >= 0))
                {
                    double t = previousDistance / (previousDistance - distance);
                    result.Add(new Point(previous.X + (current.X - previous.X) * t, previous.Y + (current.Y - previous.Y) * t));
                }
                if (distance >= 0) result.Add(current);
                previous = current;
                previousDistance = distance;
            }
            polygon = result;
        }
        return polygon;
    }
}
