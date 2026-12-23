using System;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal sealed class ViewportSceneSubscription : IDisposable
{
    private readonly Control _viewport;
    private readonly Border _badge;
    private readonly TextBlock _text;
    private readonly MainViewModel _viewModel;
    private readonly GeometrySceneSubscription _subscription;
    private readonly Action<GeometrySceneUpdate?>? _onUpdate;
    private readonly bool _draft;
    private readonly bool _showRunStatus;
    private bool _attached;
    private bool _visible;
    private bool _queued;
    private bool _disposed;
    private string? _invalidReason;

    public static ViewportSceneSubscription? Connect(Window window, Control viewport, Border badge, TextBlock text,
        MainViewModel viewModel, SceneScopeId scope, bool threeDimensional, Action<GeometrySceneUpdate?>? onUpdate = null)
    {
        if (Environment.GetEnvironmentVariable(threeDimensional ? "GS_SCENE_PROVIDER_3D" : "GS_SCENE_PROVIDER_2D") == "0")
        {
            onUpdate?.Invoke(new(new SceneRevisionId(scope, 0), null, null,
                new SceneAvailabilityStatus(SceneTrustState.Unavailable, SceneSourceKind.Unavailable,
                    "Scene provider disabled by environment flag.", [])));
            return null;
        }
        var subscription = new ViewportSceneSubscription(viewport, badge, text, viewModel, scope, threeDimensional, onUpdate);
        window.Closed += (_, _) => subscription.Dispose();
        return subscription;
    }

    private ViewportSceneSubscription(Control viewport, Border badge, TextBlock text, MainViewModel viewModel,
        SceneScopeId scope, bool threeDimensional, Action<GeometrySceneUpdate?>? onUpdate)
    {
        _viewport = viewport;
        _badge = badge;
        _text = text;
        _viewModel = viewModel;
        _onUpdate = onUpdate;
        _draft = scope.IsDraft;
        _showRunStatus = threeDimensional && !_draft;
        _subscription = new GeometrySceneSubscription(GeometrySceneService.Shared, scope,
            action => Dispatcher.UIThread.Post(action), Publish);
        _viewport.AttachedToVisualTree += OnAttached;
        _viewport.DetachedFromVisualTree += OnDetached;
        _viewport.LayoutUpdated += OnLayoutUpdated;
        if (_viewport is EventDisplay3DControl threeD) threeD.GpuStatusChanged += UpdateLabel;
        if (_viewport is DetectorSchematicControl schematic) schematic.VectorRendererChanged += UpdateLabel;
        _viewModel.GeometryChanged += OnModelGeometryChanged;
        if (_showRunStatus) _viewModel.PropertyChanged += OnViewModelChanged;
    }

    internal GeometrySceneUpdate? Current { get; private set; }

    public void SetValidationIssue(string? reason)
    {
        if (reason == _invalidReason) return;
        _invalidReason = reason;
        OnGeometryChanged();
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _attached = true;
        OnGeometryChanged();
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        OnGeometryChanged();
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (_visible != (_attached && _viewport.IsEffectivelyVisible)) OnGeometryChanged();
    }

    private void OnModelGeometryChanged()
    {
        if (!_viewModel.IsNotifyingViewportAppearance) OnGeometryChanged();
    }

    private void OnGeometryChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnGeometryChanged);
            return;
        }
        if (_disposed) return;
        _visible = _attached && _viewport.IsEffectivelyVisible;
        if (!_visible)
        {
            _subscription.Supersede(showStatus: false);
            Current = null;
            if (_viewport is EventDisplay3DControl threeD) threeD.SetGpuScene(null);
            _onUpdate?.Invoke(null);
            _badge.IsVisible = false;
            return;
        }
        if (_queued) return;
        _subscription.Supersede(showStatus: Current is not null);
        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            if (_disposed || !_attached || !_viewport.IsEffectivelyVisible) return;
            try
            {
                _ = _subscription.SubmitAsync(_invalidReason is null ? _viewModel.CreateSimulationConfig() : null, _invalidReason);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException)
            {
                _ = _subscription.SubmitAsync(null, ex.Message);
            }
        });
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.EventGeometryStatus)) return;
        if (Dispatcher.UIThread.CheckAccess()) UpdateLabel();
        else Dispatcher.UIThread.Post(UpdateLabel);
    }

    private void Publish(GeometrySceneUpdate update)
    {
        Current = update;
        if (_viewport is EventDisplay3DControl threeD) threeD.SetGpuScene(update);
        _onUpdate?.Invoke(update);
        UpdateLabel();
    }

    private void UpdateLabel()
    {
        if (_viewport is DetectorSchematicControl { UseVectorRenderer: true })
        {
            _badge.IsVisible = false;
            return;
        }
        if (_disposed || Current is not { } current) return;
        string tooltip = current.Status.Reason;
        string status = current.Status.State switch
        {
            SceneTrustState.NativePreview => "Native geometry ready · Classic reference",
            SceneTrustState.Pending => _draft ? "Draft approximation · native geometry pending" : "Classic reference · native geometry pending",
            SceneTrustState.Stale => "Classic reference · geometry update pending",
            SceneTrustState.Partial => "Partial native geometry · Classic reference",
            SceneTrustState.Invalid => "Invalid geometry input · Classic reference may be stale",
            SceneTrustState.Unavailable => _draft ? "Offline draft approximation" : "Native geometry unavailable · Classic reference",
            SceneTrustState.Failed => _draft ? "Draft approximation · native export failed" : "Native export failed · Classic reference",
            _ => "Classic reference"
        };
        if (_draft && current.LocalPreview?.ResolvedDimensions?.Source is { Geometry: "cylinder_vial" } source)
            tooltip += $"\nLocal vial fill {PartDimensionsMetadata.FormatMm(source.EffectiveVialFillHeight.ValueMm)}.";
        if (_viewport is EventDisplay3DControl threeD)
        {
            if (threeD.IsNativeGpuVisible || threeD.IsNativeSoftware3DVisible)
            {
                string kind = threeD.IsNativeGpuVisible
                    ? "Native GPU"
                    : threeD.GpuFallbackReason is not null
                        ? "Native software 3D (fallback)"
                        : "Native software 3D";
                string previewSuffix = threeD.IsNativeGpuVisible ? " preview" : "";
                var overlay = _viewModel.EventViewportOverlay;
                status = !_showRunStatus || !_viewModel.HasTrajectories ? $"{kind}{previewSuffix} · Geometry only"
                    : _viewModel.IsSingleEvent && !_viewModel.EventViewportSelectionEligible ? $"{kind} · Selected batch excluded"
                    : overlay.MatchedBatchCount == 0 ? $"{kind} · Tracks excluded"
                    : overlay.ExcludedBatchCount > 0 ? $"{kind} · {overlay.MatchedBatchCount} matched, {overlay.ExcludedBatchCount} excluded"
                    : $"{kind} · Matched to run";
                if (threeD.GpuFallbackReason is { } fallbackReason)
                    tooltip += $"\nGPU fallback: {fallbackReason}";
                if (_showRunStatus && !overlay.ExclusionReasons.IsEmpty)
                    tooltip += "\n" + string.Join("\n", overlay.ExclusionReasons.Take(5));
            }
            else if (threeD.GpuFallbackReason is { } failure)
            {
                status = current.Status.State is SceneTrustState.Unavailable or SceneTrustState.Failed && _draft
                    ? "Offline draft preview · GPU unavailable"
                    : "Classic reference · GPU unavailable";
                tooltip += $"\nGPU fallback: {failure}";
            }
            else if (threeD.IsClassicReferenceSelected)
                status = "Classic reference";
        }
        if (_showRunStatus && _viewModel.HasTrajectories) tooltip += "\n" + _viewModel.EventGeometryStatus;
        _text.Text = status;
        ToolTip.SetTip(_badge, tooltip);
        _badge.IsVisible = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _subscription.Dispose();
        _viewport.AttachedToVisualTree -= OnAttached;
        _viewport.DetachedFromVisualTree -= OnDetached;
        _viewport.LayoutUpdated -= OnLayoutUpdated;
        if (_viewport is DetectorSchematicControl schematic) schematic.VectorRendererChanged -= UpdateLabel;
        if (_viewport is EventDisplay3DControl threeD)
        {
            threeD.GpuStatusChanged -= UpdateLabel;
            threeD.SetGpuScene(null);
        }
        _onUpdate?.Invoke(null);
        _viewModel.GeometryChanged -= OnModelGeometryChanged;
        if (_showRunStatus) _viewModel.PropertyChanged -= OnViewModelChanged;
        Current = null;
    }
}
