using System;
using Avalonia;
using Avalonia.Threading;

namespace GammaSandbox.Views;

/// <summary>
/// Non-guarded partial exposing the last rendered projection state of <see cref="DetectorSchematicControl"/>
/// so Stage 07A (and Stage 08) overlays align pixel-for-pixel at any zoom including 5000x without touching
/// guarded drawing methods.
/// </summary>
public partial class DetectorSchematicControl
{
    private double _overlayDetTiltRad;
    private double _overlayDetXMm;
    private double _overlayDetZMm;
    private double _prevNotifiedCx = double.NaN;
    private double _prevNotifiedCy = double.NaN;
    private double _prevNotifiedScale = double.NaN;
    private double _prevNotifiedTilt = double.NaN;
    private double _prevNotifiedDetX = double.NaN;
    private double _prevNotifiedDetZ = double.NaN;

    internal event Action? ProjectionChanged;

    internal readonly record struct SchematicProjectionSnapshot(
        double Cx,
        double Cy,
        double Scale,
        double BaseScale,
        double DetectorXMm,
        double DetectorZMm,
        double DetectorTiltRad,
        Size ViewportSize)
    {
        public Point WorldToScreen(double xMm, double zMm) => new(Cx + xMm * Scale, Cy - zMm * Scale);

        public Point DetectorLocalToScreen(double localXMm, double localZMm)
        {
            double c = Math.Cos(DetectorTiltRad);
            double s = Math.Sin(DetectorTiltRad);
            double wx = DetectorXMm + localXMm * c + localZMm * s;
            double wz = DetectorZMm - localXMm * s + localZMm * c;
            return new(Cx + wx * Scale, Cy - wz * Scale);
        }
    }

    internal bool TryGetProjection(out SchematicProjectionSnapshot snapshot)
    {
        if (!_hasProjection || !double.IsFinite(_lastScale) || _lastScale <= 0.0 ||
            !double.IsFinite(_lastCx) || !double.IsFinite(_lastCy))
        {
            snapshot = default;
            return false;
        }
        snapshot = new SchematicProjectionSnapshot(
            _lastCx, _lastCy, _lastScale, _lastBaseScale,
            _overlayDetXMm, _overlayDetZMm, _overlayDetTiltRad, Bounds.Size);
        return true;
    }

    private void RecordOverlayProjection(double detTiltRad, double detXMm, double detZMm)
    {
        _overlayDetTiltRad = detTiltRad;
        _overlayDetXMm = detXMm;
        _overlayDetZMm = detZMm;
        if (ProjectionChanged is null) return;
        bool changed = _lastCx != _prevNotifiedCx ||
                       _lastCy != _prevNotifiedCy ||
                       _lastScale != _prevNotifiedScale ||
                       _overlayDetTiltRad != _prevNotifiedTilt ||
                       _overlayDetXMm != _prevNotifiedDetX ||
                       _overlayDetZMm != _prevNotifiedDetZ;
        if (!changed) return;
        _prevNotifiedCx = _lastCx;
        _prevNotifiedCy = _lastCy;
        _prevNotifiedScale = _lastScale;
        _prevNotifiedTilt = _overlayDetTiltRad;
        _prevNotifiedDetX = _overlayDetXMm;
        _prevNotifiedDetZ = _overlayDetZMm;
        Dispatcher.UIThread.Post(() => ProjectionChanged?.Invoke(), DispatcherPriority.Render);
    }
}
