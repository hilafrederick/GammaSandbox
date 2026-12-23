using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class EventDisplay3DControl
{
    private NativeGeometrySoftwareRenderer? _softwareRenderer;
    private bool _software3DVisible;
    private bool _gpuContextLost;

    internal bool IsNativeSoftware3DVisible => PresentationState == Viewport3DPresentationState.NativeSoftwareReady;
    internal NativeGeometrySoftwareRenderer? SoftwareRenderer => _softwareRenderer;

    /// <summary>
    /// Diagnostic helper simulating an OpenGL context loss without tearing down the host window.
    /// </summary>
    internal void SimulateContextLoss() => OnGpuLoss();

    /// <summary>
    /// Resets any sticky GPU failure state on this host (used after explicit preference changes or diagnostics).
    /// </summary>
    internal void ResetGpuFailure()
    {
        _gpuFailure = null;
        _gpuContextLost = false;
        _software3DVisible = ShouldUseNativeSoftware3D();
        RefreshEventViewportStatus();
        GpuStatusChanged?.Invoke();
        InvalidateViewportFrame();
    }

    private bool ShouldUseNativeSoftware3D() =>
        _gpuScene is not null &&
        GpuViewportPreference.Requested &&
        (GpuViewportPreference.ForceNativeSoftware3D ||
         !GpuViewportPreference.GlAttemptAllowed ||
         _gpuFailure is not null ||
         _gpuContextLost);

    private bool RenderNativeSoftware3D(DrawingContext context, double w, double h)
    {
        if (!ShouldUseNativeSoftware3D() || GetGpuFrame() is not { } frame)
            return false;

        _softwareRenderer ??= new NativeGeometrySoftwareRenderer();
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        context.Custom(new NativeSoftware3DDrawOperation(_softwareRenderer, frame, w, h, scale));

        var vm = _viewModel ?? DataContext as MainViewModel;
        var camera = BuildCamera(w, h, vm is not null ? GpuCameraCenterZ(vm) : 0f);
        RenderAxisGizmo(context, camera, h);
        RenderHudOverlay(context, vm, w, h);
        if (IsPureGeometryPreview && vm?.GetGeometryWarningSummary() is { HasGeometryWarning: true } warning &&
            w >= 260 && h >= 160)
        {
            var bg = vm.ColorSettings.BackgroundColor;
            LastWarningBadgeBounds = ViewportWarningOverlay.DrawBanner(context, 14, 42, false,
                Math.Min(360, w - 28), warning.SummaryMessage, warning.Messages.Count,
                bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114 > 130);
        }
        return true;
    }

    private void DisposeNativeSoftware3D()
    {
        _software3DVisible = false;
        _softwareRenderer?.Dispose();
        _softwareRenderer = null;
    }

    internal string Active3DBackendLabel => PresentationState switch
    {
        Viewport3DPresentationState.GpuReady => "GPU (ANGLE)",
        Viewport3DPresentationState.NativeSoftwareReady =>
            _gpuContextLost ? "Native software 3D (recovering GPU)" :
            _gpuFailure is not null ? "Native software 3D (fallback)" :
            "Native software 3D",
        Viewport3DPresentationState.WaitingForGpuFrame => "Waiting for first GPU frame",
        Viewport3DPresentationState.WaitingForNativeGeometry => "Waiting for native geometry",
        Viewport3DPresentationState.NativeGeometryUnavailable => "Native geometry unavailable",
        Viewport3DPresentationState.Compatibility => "Classic reference (Compatibility)",
        _ => "Classic reference"
    };

    private sealed class NativeSoftware3DDrawOperation(
        NativeGeometrySoftwareRenderer renderer,
        NativeGeometryGlFrame frame,
        double width,
        double height,
        double scale) : ICustomDrawOperation
    {
        public Rect Bounds => new(0, 0, width, height);
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature leaseFeature)
                return;
            using var lease = leaseFeature.Lease();
            renderer.Render(lease.SkCanvas, in frame, width, height, scale);
        }
    }
}
