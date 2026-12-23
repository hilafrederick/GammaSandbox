using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.Scene;

namespace GammaSandbox.Views;

internal static class SchematicVectorGeometry
{
    internal sealed record Paths(Geometry? Fill, Geometry? Outline, Point? Marker, Rect VisibleBounds);

    // Both coordinates here are still in millimetres. The canvas uses X right and
    // negative section Z down to match the control's pan and grid origin.
    internal static Point ToCanvas(Vec2D point, bool detectorLocal,
        DetectorSchematicControl.SchematicProjectionSnapshot projection)
    {
        if (!detectorLocal) return new(point.X, -point.Z);
        double c = Math.Cos(projection.DetectorTiltRad);
        double s = Math.Sin(projection.DetectorTiltRad);
        return new(projection.DetectorXMm + c * point.X + s * point.Z,
            -projection.DetectorZMm + s * point.X - c * point.Z);
    }

    internal static Rect ToCanvasBounds(Rect2D bounds, bool detectorLocal,
        DetectorSchematicControl.SchematicProjectionSnapshot projection)
    {
        if (bounds.IsEmpty) return default;
        var a = ToCanvas(new(bounds.MinX, bounds.MinZ), detectorLocal, projection);
        var b = ToCanvas(new(bounds.MinX, bounds.MaxZ), detectorLocal, projection);
        var c = ToCanvas(new(bounds.MaxX, bounds.MinZ), detectorLocal, projection);
        var d = ToCanvas(new(bounds.MaxX, bounds.MaxZ), detectorLocal, projection);
        double left = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X));
        double right = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X));
        double top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
        double bottom = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
        return new Rect(left, top, right - left, bottom - top);
    }

    internal static Paths? Build(SchematicShape2D shape,
        DetectorSchematicControl.SchematicProjectionSnapshot projection)
    {
        bool local = shape.ReferenceFrame == CoordinateFrame.DetectorLocalMm;
        double scale = projection.Scale;
        Point Canvas(Vec2D pt) => ToCanvas(pt, local, projection);
        Point Screen(Point pt) => new(projection.Cx + pt.X * scale, projection.Cy + pt.Y * scale);
        double margin = 8 / scale;
        var clip = new Rect(-projection.Cx / scale, -projection.Cy / scale,
            projection.ViewportSize.Width / scale, projection.ViewportSize.Height / scale).Inflate(margin);
        if (shape.ExactBoundsMm.IsEmpty || !Touches(clip, ToCanvasBounds(shape.ExactBoundsMm, local, projection)))
            return null;

        var fill = new StreamGeometry();
        var outline = new StreamGeometry();
        using var fillPath = fill.Open();
        using var inkPath = outline.Open();
        fillPath.SetFillRule(FillRule.EvenOdd);
        bool hasFill = false, hasOutline = false;
        Point? marker = null;
        Rect? visible = null;

        foreach (var contour in shape.Contours)
        {
            var points = new List<Point> { Canvas(contour.StartMm) };
            foreach (var command in contour.Commands)
            {
                if (command.Kind == SchematicPathSegmentKind.Arc)
                    AppendArc(command, Canvas, points, clip, .15 / scale);
                else
                    points.Add(Canvas(command.EndMm));
            }

            bool pointMarker = shape.Classification == SchematicElementClassification.AbstractMarker &&
                shape.LegendRole == SchematicLegendRole.SourceEmissionPlane &&
                points.TrueForAll(p => Near(p, points[0], 1e-10));
            if (pointMarker && clip.Contains(points[0]))
            {
                marker = Screen(points[0]);
                Include(marker.Value);
                continue;
            }

            if (contour.IsClosed && points.Count >= 3)
            {
                if (points[^1] != points[0]) points.Add(points[0]);
                var polygon = ClipPolygon(points, clip);
                if (polygon.Count >= 3)
                {
                    fillPath.BeginFigure(Screen(polygon[0]), true);
                    foreach (var pt in polygon)
                    {
                        fillPath.LineTo(Screen(pt));
                        Include(Screen(pt));
                    }
                    fillPath.EndFigure(true);
                    hasFill = true;
                }
            }

            bool open = false;
            Point previous = default;
            for (int i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                if (!SchematicMeshOverlayControl.ClipSegment(ref a, ref b, clip) || a == b) continue;
                if (!open || !Near(a, previous, 1e-5 / scale))
                {
                    if (open) inkPath.EndFigure(false);
                    inkPath.BeginFigure(Screen(a), false);
                    open = true;
                }
                inkPath.LineTo(Screen(b));
                Include(Screen(a));
                Include(Screen(b));
                previous = b;
                hasOutline = true;
            }
            if (open) inkPath.EndFigure(false);
        }

        return visible is { } bounds ? new(hasFill ? fill : null, hasOutline ? outline : null, marker, bounds) : null;

        void Include(Point pt)
        {
            visible = visible is { } bounds
                ? new Rect(new Point(Math.Min(pt.X, bounds.Left), Math.Min(pt.Y, bounds.Top)),
                    new Point(Math.Max(pt.X, bounds.Right), Math.Max(pt.Y, bounds.Bottom)))
                : new Rect(pt, pt);
        }
    }

    private static bool Touches(Rect a, Rect b) =>
        a.Left <= b.Right && b.Left <= a.Right && a.Top <= b.Bottom && b.Top <= a.Bottom;

    private static bool Near(Point a, Point b, double tolerance) =>
        Math.Abs(a.X - b.X) <= tolerance && Math.Abs(a.Y - b.Y) <= tolerance;

    private static void AppendArc(SchematicPathCommand arc, Func<Vec2D, Point> canvas,
        List<Point> points, Rect clip, double tolerance)
    {
        Point At(double angle) => canvas(arc.ArcCenterMm + new Vec2D(Math.Cos(angle), Math.Sin(angle)) * arc.ArcRadiusMm);

        // Quarter arcs bound the exact curve by the chord's box inflated by the
        // sagitta. Outside that box the chord can stand in for clipping and parity.
        int quarters = Math.Max(1, (int)Math.Ceiling(Math.Abs(arc.ArcSweepRad) / (Math.PI / 2)));
        for (int i = 0; i < quarters; i++)
        {
            double a = arc.ArcStartRad + arc.ArcSweepRad * i / quarters;
            double b = arc.ArcStartRad + arc.ArcSweepRad * (i + 1) / quarters;
            Append(a, b, At(a), At(b), 0);
        }

        void Append(double a, double b, Point pa, Point pb, int depth)
        {
            double sin = Math.Sin((b - a) * .25);
            double sagitta = 2 * arc.ArcRadiusMm * sin * sin;
            if (sagitta <= tolerance || depth == 24 || !Touches(clip, new Rect(pa, pb).Inflate(sagitta)))
            {
                points.Add(pb);
                return;
            }
            double mid = (a + b) * .5;
            Point pm = At(mid);
            Append(a, mid, pa, pm, depth + 1);
            Append(mid, b, pm, pb, depth + 1);
        }
    }

    private static List<Point> ClipPolygon(List<Point> points, Rect clip)
    {
        for (int edge = 0; edge < 4 && points.Count > 0; edge++)
        {
            double Distance(Point p) => edge switch
            {
                0 => p.X - clip.Left,
                1 => clip.Right - p.X,
                2 => p.Y - clip.Top,
                _ => clip.Bottom - p.Y
            };

            var clipped = new List<Point>();
            var previous = points[^1];
            double last = Distance(previous);
            foreach (var current in points)
            {
                double next = Distance(current);
                if ((last >= 0) != (next >= 0))
                    clipped.Add(previous + (current - previous) * (last / (last - next)));
                if (next >= 0) clipped.Add(current);
                previous = current;
                last = next;
            }
            points = clipped;
        }
        return points;
    }
}
