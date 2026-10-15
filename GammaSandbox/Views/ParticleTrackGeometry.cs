using System;
using Avalonia;
using Avalonia.Media;

namespace GammaSandbox.Views;

// Filled quads avoid the GPU's stroked-line path for microscopic Geant4 steps.
// In particular, endpoints can collapse to the same float when Skia receives them.
internal static class ParticleTrackGeometry
{
    internal static bool TryGetQuad(Point start, Point end, double thickness,
        out Point p0, out Point p1, out Point p2, out Point p3)
    {
        p0 = p1 = p2 = p3 = default;
        double dx = end.X - start.X, dy = end.Y - start.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(start.X) || !double.IsFinite(start.Y) ||
            !double.IsFinite(end.X) || !double.IsFinite(end.Y) ||
            !double.IsFinite(length) || !double.IsFinite(thickness) || thickness <= 0)
            return false;

        double half = thickness * 0.5;
        if (length < 0.25)
        {
            // Preserve subpixel tracks as a local dot without normalizing a tiny vector.
            double x = start.X + dx * 0.5, y = start.Y + dy * 0.5;
            p0 = new Point(x - half, y + half);
            p1 = new Point(x + half, y + half);
            p2 = new Point(x + half, y - half);
            p3 = new Point(x - half, y - half);
        }
        else
        {
            var normal = new Vector(-dy / length * half, dx / length * half);
            p0 = start + normal;
            p1 = end + normal;
            p2 = end - normal;
            p3 = start - normal;
        }
        return true;
    }

    internal static void Append(StreamGeometryContext context, Point start, Point end, double thickness)
    {
        if (!TryGetQuad(start, end, thickness, out var p0, out var p1, out var p2, out var p3)) return;
        context.BeginFigure(p0, isFilled: true);
        context.LineTo(p1);
        context.LineTo(p2);
        context.LineTo(p3);
        context.EndFigure(isClosed: true);
    }
}
