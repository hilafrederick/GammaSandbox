using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class DetectorSchematicControl
{
    private bool _vectorMeshOverlayVisible;

    private Rect VectorOverlayReservation => !_vectorMeshOverlayVisible ? default :
        new Rect(Math.Max(0, Bounds.Width - 410), 0, Math.Min(410, Bounds.Width),
            Bounds.Width < 520 ? 175 : 178);

    private FormattedText VectorText(string text, double size, Color color, double width = 0)
    {
        var key = (text, size, color, width);
        if (_vectorText.TryGetValue(key, out var shaped)) return shaped;
        if (_vectorText.Count >= 192) _vectorText.Clear();
        shaped = CreateFormattedText(text, size, new SolidColorBrush(color));
        if (width > 0)
        {
            shaped.MaxTextWidth = width;
            shaped.MaxLineCount = 1;
            shaped.Trimming = TextTrimming.CharacterEllipsis;
        }
        _vectorText.Add(key, shaped);
        return shaped;
    }

    private void DrawVectorStatus(DrawingContext context, MainViewModel vm, SchematicModel2D model,
        bool hasVisibleContours, bool light)
    {
        _vectorStatusBounds = default;
        double width = Bounds.Width;
        if (width < 170) return;
        Color ink = Color.Parse(light ? "#263744" : "#E2E8F0");
        Color warn = Color.Parse(light ? "#964208" : "#FCD34D");
        bool world = model.ActivePlaneSpec.Mode == SectionFrameMode.WorldSection;
        string frame = world ? "World section" : "Detector schematic";
        string origin = model.Provenance switch
        {
            SchematicProvenance.NativeConstructed => model.IsPartial ? "Partial Geant4 geometry" : "Geant4 geometry",
            SchematicProvenance.OfflineAnalytic => _vectorScene?.Status.State switch
            {
                SceneTrustState.Pending => "Local analytic preview · native pending",
                SceneTrustState.Stale => "Local analytic preview · update pending",
                SceneTrustState.Unavailable => "Offline local analytic preview",
                SceneTrustState.Failed => "Local analytic preview · export failed",
                SceneTrustState.Invalid => "Local analytic preview · invalid input",
                _ => "Local analytic preview"
            },
            _ => "Geometry unavailable"
        };
        var warning = vm.GetGeometryWarningSummary();
        var lines = new List<(string Text, Color Color)> { ($"{frame} · {origin}", ink) };
        if (model.IsValid && world && !hasVisibleContours)
        {
            bool hidden = model.Shapes.Any(s => s.HasPhysicalSolid && s.Contours.Length > 0);
            lines.Add((hidden ? "No contours on visible layers" :
                model.IsPartial ? "No supported contours on this plane" : "Empty section", ink));
        }

        if (world && model.ActivePlane is { } plane && !_vectorMeshOverlayVisible)
        {
            var o = plane.EffectiveOriginWorldMm;
            var n = plane.NormalWorld;
            var u = plane.AxisUWorld;
            var v = plane.AxisVWorld;
            lines.Add((string.Create(CultureInfo.InvariantCulture,
                $"O({o.X:G4}, {o.Y:G4}, {o.Z:G4}) mm · N({n.X:G3}, {n.Y:G3}, {n.Z:G3})"), ink));
            lines.Add((string.Create(CultureInfo.InvariantCulture,
                $"U({u.X:G3}, {u.Y:G3}, {u.Z:G3}) · V({v.X:G3}, {v.Y:G3}, {v.Z:G3}) · d={plane.SignedOffsetMm:G4} mm"), ink));
        }
        if (warning.HasGeometryWarning)
            lines.Add(("Geometry blocked · see Problems in Parts", warn));
        else if (_vectorScene?.Status is { State: SceneTrustState.Invalid } && model.IsValid)
            lines.Add(("Editor input is invalid · preview uses the last readable values", warn));
        else if (!model.IsValid && model.Warnings.FirstOrDefault() is { } modelWarning)
            lines.Add((modelWarning.Message, warn));
        else if (model.HasUnsupportedParts)
            lines.Add(("Some parts lack an analytical section", warn));
        else if (model.OutOfPlaneRepresentationNote is not null)
            lines.Add(("World offsets and azimuths are listed in Parts", ink));
        double maxWidth = Math.Min(width - 24, _vectorMeshOverlayVisible && width >= 520 ? width - 426 : 465);
        if (maxWidth < 150) maxWidth = Math.Min(width - 24, 320);
        double font = width < 520 ? 10.5 : 11.25;
        double y = _vectorMeshOverlayVisible && width >= 520 && width < 725 ? 180 : 8;
        DrawVectorCard(context, vm, lines, new Point(10, y), maxWidth, font, ink, out _vectorStatusBounds);
        if (warning.HasGeometryWarning) LastWarningBadgeBounds = _vectorStatusBounds;
    }

    private void DrawVectorCard(DrawingContext context, MainViewModel vm, List<(string Text, Color Color)> lines,
        Point location, double maxWidth, double font, Color ink, out Rect card)
    {
        var formatted = lines.Select(line => VectorText(line.Text, font, line.Color, maxWidth - 16)).ToArray();
        double width = Math.Min(maxWidth, formatted.Max(f => f.Width) + 16);
        double row = font + 5;
        card = new Rect(location, new Size(width, formatted.Length * row + 8));
        context.DrawRectangle(PaletteBrush(vm.ColorSettings.BackgroundColor), new Pen(PaletteBrush(ink), .7), card, 5);
        using (context.PushClip(card.Deflate(4)))
        {
            for (int i = 0; i < formatted.Length; i++)
                context.DrawText(formatted[i], location + new Point(8, 4 + i * row));
        }
    }

    private void DrawVectorFoilMeasurements(DrawingContext context, MainViewModel vm, SchematicModel2D model,
        SchematicShape2D[] shapes, bool light)
    {
        if (_zoomFactor <= 10 || !Shows(SchematicLayer.Dimensions)) return;
        var ink = Color.Parse(light ? "#263744" : "#E2E8F0");
        var pen = new Pen(PaletteBrush(ink), 1);
        var rows = new List<(string Text, Color Color)>();
        var visibleFoils = shapes.Where(s => s.LegendRole == SchematicLegendRole.SourceFoilLayer
            && _vectorPaths.GetValueOrDefault(s) is not null);
        foreach (var layer in visibleFoils)
        {
            var part = model.FindPart(layer.PartId);
            if (part?.EffectiveThicknessMm is not { } thickness) continue;
            bool projected = layer.Classification == SchematicElementClassification.ProjectedSilhouette;
            rows.Add(($"{part.Name} · {MetricLength(thickness)}" + (projected ? " · projected" : ""), ink));
            if (projected || model.ActivePlaneSpec.Mode != SectionFrameMode.DetectorSchematic) continue;
            var region = ToCanvasRegion(part.Region, part.ReferenceFrame);
            if (Math.Abs(Math.Sin(region.Angle)) > 1e-5) continue;
            var b = region.Bounds;
            double top = _lastCy + b.Top * _lastScale;
            double bottom = _lastCy + b.Bottom * _lastScale;
            double left = Math.Max(12, _lastCx + b.Left * _lastScale);
            double right = Math.Min(Bounds.Width - 28, _lastCx + b.Right * _lastScale);
            if (bottom - top < 22 || top < 12 || bottom > Bounds.Height - 84 || right - left < 14) continue;
            var text = VectorText(MetricLength(thickness), 11, ink);
            var label = new Rect(right - text.Width - 16, (top + bottom - text.Height) / 2 - 3,
                text.Width + 8, text.Height + 6);
            if (label.Left < 8 || label.Intersects(_vectorStatusBounds) ||
                label.Intersects(VectorOverlayReservation) ||
                new Rect(right - 5, top, 10, bottom - top).Intersects(VectorOverlayReservation)) continue;
            context.DrawLine(pen, new Point(right, top), new Point(right, bottom));
            foreach (double y in new[] { top, bottom })
                context.DrawLine(pen, new Point(right - 5, y), new Point(right + 5, y));
            context.DrawRectangle(PaletteBrush(vm.ColorSettings.BackgroundColor), null, label, 3);
            context.DrawText(text, label.TopLeft + new Point(4, 3));
            AnnotationBounds.Add(label);
        }
        if (rows.Count == 0 || !Shows(SchematicLayer.Labels) || !Shows(SchematicLayer.Materials)) return;
        rows.Insert(0, ("Visible foil layers · physical thickness", ink));
        double yCard = Math.Max(_vectorStatusBounds.Bottom + 6, 10);
        if (_vectorMeshOverlayVisible && Bounds.Width < 720) yCard = Math.Max(yCard, VectorOverlayReservation.Bottom + 5);
        if (yCard + (rows.Count * 17 + 8) >= Bounds.Height - 85) return;
        DrawVectorCard(context, vm, rows, new Point(10, yCard), Math.Min(Bounds.Width - 20, 308), 11, ink,
            out var card);
        LastFoilCardBounds = card;
    }

    private bool VectorAnnotationIntersectsUi(Rect box)
    {
        if (!UseVectorRenderer) return false;
        var dock = ShowOverlays
            ? new Rect(Math.Max(0, Bounds.Width / 2 - 186), Math.Max(0, Bounds.Height - 67),
                Math.Min(Bounds.Width, 372), 67)
            : default;
        return box.Intersects(_vectorStatusBounds.Inflate(4)) || box.Intersects(dock) ||
            (_vectorMeshOverlayVisible && box.Intersects(VectorOverlayReservation));
    }
}
