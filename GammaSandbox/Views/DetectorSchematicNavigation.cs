using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class DetectorSchematicControl
{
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
        double left = width - 168, top = height - 69;
        context.DrawRectangle(background, new Pen(foreground, 0.6), new Rect(left, top, 154, 55), 5);
        DrawText(context, ZoomReadout, new Point(left + 10, top + 5), 11, foreground);
        double x = left + 10, y = top + 41;
        var ruler = new Pen(foreground, 1);
        context.DrawLine(ruler, new Point(x, y), new Point(x + pixels, y));
        context.DrawLine(ruler, new Point(x, y - 4), new Point(x, y + 4));
        context.DrawLine(ruler, new Point(x + pixels, y - 4), new Point(x + pixels, y + 4));
        DrawText(context, MetricLength(lengthMm), new Point(x, y - 17), 10, foreground);
    }

    private void DrawFoilMeasurements(DrawingContext context, Func<double, double, Point> screen,
        Matrix sourceTransform, SourceDisplayDimensions dimensions, double frontZ, MainViewModel vm,
        double width, double height, bool isLight)
    {
        var viewport = new Rect(12, 12, width - 24, Math.Max(1, height - 100));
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
        context.DrawRectangle(background, new Pen(text, 0.6), new Rect(12, 12, Math.Min(294, width - 24), 29 + visible.Count * 19), 5);
        DrawText(context, "Visible foil section · true physical scale", new Point(22, 19), 11, text);
        int row = 0;
        foreach (var layer in visible)
        {
            var definition = TypeMFoilDisk.Layers[layer.Index];
            DrawText(context, $"{definition.Name}: {MetricLength(definition.ThicknessMm)}", new Point(22, 39 + row++ * 19), 10, text);
            // Draw full-thickness calipers only when both actual boundaries fit.
            // Partial layers still have their complete thickness stated in the card.
            if (!layer.Horizontal || layer.Top < 16 || layer.Bottom > height - 90 || layer.Bottom - layer.Top < 22) continue;
            double x = width - 28;
            if (x < layer.Left || x > layer.Right) continue;
            var pen = new Pen(text, 1);
            context.DrawLine(pen, new Point(x, layer.Top), new Point(x, layer.Bottom));
            context.DrawLine(pen, new Point(x - 5, layer.Top), new Point(x + 5, layer.Top));
            context.DrawLine(pen, new Point(x - 5, layer.Bottom), new Point(x + 5, layer.Bottom));
            context.DrawRectangle(background, null, new Rect(x - 92, (layer.Top + layer.Bottom) / 2 - 9, 82, 18), 2);
            DrawText(context, MetricLength(definition.ThicknessMm), new Point(x - 87, (layer.Top + layer.Bottom) / 2 - 7), 10, text);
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
