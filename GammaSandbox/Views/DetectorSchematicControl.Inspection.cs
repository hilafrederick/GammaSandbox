using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class DetectorSchematicControl
{
    internal readonly List<Rect> AnnotationBounds = [];

    private void DrawPartHighlight(DrawingContext context, Func<double, double, Point> screen, double scale, bool light)
    {
        // Custom objects use their own section or projected hull, including the
        // overlap colour. For assemblies mark the oriented envelope, never a hit point.
        if (SelectedPart is not { ObjectId: null } part || !Visible(part)) return;
        var r = part.Region;
        Point center = screen(r.Center.X, -r.Center.Y);
        double x = r.Width * scale / 2, y = r.Height * scale / 2;
        var dark = PaletteBrush(Color.Parse("#102338"));
        var bright = PaletteBrush(Color.Parse(light ? "#FFFFFF" : "#67E8F9"));
        var border = new Pen(light ? bright : dark, 4);
        var line = new Pen(light ? dark : bright, 2, DashStyle.Dash);
        using (context.PushTransform(Matrix.CreateRotation(r.Angle) * Matrix.CreateTranslation(center.X, center.Y)))
        {
            // Stroke the actual interfaces. Even a layer spanning many viewport
            // widths has visible edges when its ends are outside the clip.
            foreach (var pen in new[] { border, line })
            {
                if (x == 0 || y == 0)
                    context.DrawLine(pen, new(-x, -y), new(x, y));
                else context.DrawRectangle(null, pen, new Rect(-x, -y, 2*x, 2*y));
            }
        }
    }

    private void DrawPartAnnotations(DrawingContext context, Func<double, double, Point> screen,
        double scale, MainViewModel vm, bool light)
    {
        if (Parts is not { } parts) return;
        var viewport = new Rect(Bounds.Size).Deflate(8);
        var labelArea = new Rect(8, 8, viewport.Width, Math.Max(0, viewport.Height - (ShowOverlays ? 68 : 0)));
        var ink = PaletteBrush(light ? Color.Parse("#182E46") : Color.Parse("#E2E8F0"));
        var accent = PaletteBrush(light ? Color.Parse("#075985") : Color.Parse("#67E8F9"));
        var background = PaletteBrush(vm.ColorSettings.BackgroundColor);
        var selected = SelectedPart;
        Rect Project(PartRegion region)
        {
            var b = region.Bounds;
            return new Rect(screen(b.X, -b.Y), new Size(b.Width * scale, b.Height * scale));
        }
        var detector = Project(parts.Detector);
        var source = Project(parts.Source.Region);
        // In a narrow Setup pane even a single crystal label can cover an
        // entire neighbouring object, including its selection or clash outline.
        var objects = new List<Rect>();
        foreach (var item in parts.Items)
            if (item.ObjectId != null && Visible(item))
                objects.Add(Project(item.Region).Inflate(4));
        // There is always a full, keyboard-accessible readout in Parts. Only draw
        // a label if it fits near its own part, clear of the scale, dock and earlier labels.
        void Place(SchematicPart? part)
        {
            if (part == null || !Visible(part) || UseVectorRenderer && !VectorCanDrawPart(part.Id)) return;
            var b = Project(part.Region);
            if (b.Right < 0 || b.Left > Bounds.Width || b.Top > Bounds.Height || b.Bottom < 0) return;
            bool primary = part == selected;
            var lines = new List<string>();
            if (Shows(SchematicLayer.Labels))
            {
                var tag = VectorModel?.FindPart(part.Id)?.ProjectionTag;
                string name = part.Name;
                if (UseVectorRenderer && part.Id == "source" && !name.Contains(SourceLabel(vm), StringComparison.Ordinal))
                    name = $"{name} · {SourceLabel(vm)}";
                lines.Add(tag is null || name.Contains(tag, StringComparison.Ordinal) ? name :
                    tag.StartsWith(name, StringComparison.Ordinal) ? tag : $"{name} {tag}");
            }
            if (Shows(SchematicLayer.Dimensions)) lines.Add(part.Dimensions);
            if (Shows(SchematicLayer.Materials) && part.Material.Length > 0) lines.Add(part.Material);
            if (lines.Count == 0) return;
            FormattedText Format(string label) => UseVectorRenderer && (primary ? accent : ink) is ISolidColorBrush solid
                ? VectorText(label, 12, solid.Color)
                : CreateFormattedText(label, 12, primary ? accent : ink);
            var text = Format(string.Join("\n", lines));
            if (TryPlace(text)) return;
            if (lines.Count > 1 && Shows(SchematicLayer.Dimensions))
            {
                string brief = part.Id == "standoff" ? $"{part.Name} {part.Dimensions}" : part.Dimensions;
                TryPlace(Format(brief));
            }

            bool TryPlace(FormattedText text)
            {
                double w = Math.Ceiling(text.Width) + 16, h = Math.Ceiling(text.Height) + 8;
                double x = Math.Clamp(b.Center.X - w / 2, 8, Math.Max(8, labelArea.Right - w));
                double y = Math.Clamp(b.Center.Y - h / 2, 8, Math.Max(8, labelArea.Bottom - h));
                double gap = 10;
                Rect[] positions =
                [
                    new(b.Right + gap, y, w, h), new(b.Left - gap - w, y, w, h),
                    new(x, b.Top - gap - h, w, h), new(x, b.Bottom + gap, w, h)
                ];
                foreach (var box in positions)
                {
                    if (!labelArea.Contains(box) || box.Intersects(LastNavigationHudBounds.Inflate(4)) ||
                        box.Intersects(LastFoilCardBounds.Inflate(4)) || VectorAnnotationIntersectsUi(box) ||
                        objects.Exists(box.Intersects) ||
                        AnnotationBounds.Exists(other => other.Inflate(6).Intersects(box))) continue;
                    // Avoid covering the neighbouring assembly even for a selected part.
                    // In a deep section the whole viewport can be inside its parent.
                    if (box.Intersects(source.Inflate(4)) &&
                        !(primary && part.Section == SetupSection.Source && source.Contains(box))) continue;
                    if (box.Intersects(detector.Inflate(4)) &&
                        !(primary && part.Section == SetupSection.Detector && detector.Contains(box))) continue;
                    context.DrawRectangle(background, new Pen(primary ? accent : ink, primary ? 1.6 : .6), box, 5);
                    context.DrawText(text, box.TopLeft + new Point(8, 4));
                    AnnotationBounds.Add(box);
                    return true;
                }
                return false;
            }
        }

        Place(selected);
        foreach (var id in new[] { "crystal", "source", "standoff", "well", "bore", "shield", "bench", "room" })
            if (selected?.Id != id) Place(parts.Find(id));
        if (UseVectorRenderer && Shows(SchematicLayer.Labels))
            foreach (var item in parts.Items)
                if (item.ObjectId != null && item != selected) Place(item);
    }
}
