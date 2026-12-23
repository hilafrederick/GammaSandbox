using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal enum Viewport3DPresentationState
{
    WaitingForNativeGeometry,
    WaitingForGpuFrame,
    GpuReady,
    NativeSoftwareReady,
    NativeGeometryUnavailable,
    Compatibility
}

internal readonly record struct Viewport3DPresentationStatus(
    Viewport3DPresentationState State,
    string Label,
    string? TooltipExtra);

public partial class EventDisplay3DControl
{
    private const string CompatibilityRecoveryHint =
        "To use Compatibility mode, open View → Appearance → Renderer preferences.";

    private NativeGeometryGlSurface? _gpuSurface;
    private GpuOverlay? _gpuOverlay;
    private NativeGeometryStyle _geometryStyle = NativeGeometryStyle.Lit;
    private int _particleTrackOpacityPercent = ViewportPreferencesService.DefaultParticleTrackOpacityPercent;
    private SurfaceFillOpacities _surfaceFillByStyle = SurfaceFillOpacities.Defaults;
    private NativeGeometryScene? _gpuScene;
    private SceneAvailabilityStatus? _geometryStatus;
    private SceneRevisionId? _lastSceneRevision;
    private GpuTrajectoryScene? _gpuTrajectories;
    private Vec3D _gpuOrigin;
    private BoundingBox3D _gpuBounds;
    private BoundingBox3D _gpuWorldBounds;
    private double _gpuFloor;
    private IDisposable? _gpuWatchdog;
    private TopLevel? _gpuRoot;
    private bool _gpuAttached;
    private bool _gpuVisible;
    private bool _gpuFrameQueued;
    private long _hostGeneration;
    private long _sceneGeneration;
    private string? _gpuFailure;
    private string? _gpuSceneIssue;

    internal NativeGeometryGlSurface? GpuSurface => _gpuSurface;
    internal Viewport3DPresentationState PresentationState => ResolvePresentationState();
    internal Viewport3DPresentationState? LastRenderedState { get; private set; }
    internal long ClassicDrawCount { get; private set; }
    internal long NativeSoftwareDrawCount { get; private set; }
    internal long PlaceholderDrawCount { get; private set; }
    internal long HostGeneration => _hostGeneration;
    internal long SceneGeneration => _sceneGeneration;
    internal bool IsNativeGpuVisible => PresentationState == Viewport3DPresentationState.GpuReady;
    internal bool IsNativeSceneVisible => PresentationState is
        Viewport3DPresentationState.GpuReady or Viewport3DPresentationState.NativeSoftwareReady;
    internal bool CanSelectGeometryStyle => GpuViewportPreference.Requested && _gpuScene is not null;
    internal NativeGeometryScene? ActiveNativeScene => _gpuScene;
    internal int TrajectoryBuildCount { get; private set; }
    internal string? GpuFallbackReason =>
        PresentationState == Viewport3DPresentationState.NativeGeometryUnavailable
            ? _gpuSceneIssue ?? _gpuFailure
            : _gpuFailure ?? _gpuSceneIssue;
    private bool ShowsViewportScene => PresentationState is
        Viewport3DPresentationState.GpuReady or
        Viewport3DPresentationState.NativeSoftwareReady or
        Viewport3DPresentationState.Compatibility;

    private Viewport3DPresentationState ResolvePresentationState()
    {
        if (!GpuViewportPreference.Requested)
            return Viewport3DPresentationState.Compatibility;

        if (_gpuScene is not null)
        {
            if (_gpuVisible && _gpuFailure is null && GpuViewportPreference.GlAttemptAllowed)
                return Viewport3DPresentationState.GpuReady;
            if (ShouldUseNativeSoftware3D())
                return Viewport3DPresentationState.NativeSoftwareReady;
            if (GpuViewportPreference.GlAttemptAllowed && _gpuFailure is null && _gpuSurface is not null)
                return Viewport3DPresentationState.WaitingForGpuFrame;
            return Viewport3DPresentationState.NativeGeometryUnavailable;
        }

        if (_gpuSceneIssue is not null ||
            _geometryStatus is
            {
                State: SceneTrustState.Unavailable or SceneTrustState.Failed or
                    SceneTrustState.Invalid or SceneTrustState.Partial or SceneTrustState.Unsupported
            })
            return Viewport3DPresentationState.NativeGeometryUnavailable;

        return Viewport3DPresentationState.WaitingForNativeGeometry;
    }

    internal Viewport3DPresentationStatus GetPresentationStatus(
        bool showRunStatus,
        bool hasTrajectories,
        bool isSingleEvent,
        bool selectionEligible,
        EventOverlayTrustEvaluation overlay,
        SceneAvailabilityStatus currentStatus)
    {
        var state = PresentationState;
        switch (state)
        {
            case Viewport3DPresentationState.GpuReady:
            case Viewport3DPresentationState.NativeSoftwareReady:
            {
                bool gpu = state == Viewport3DPresentationState.GpuReady;
                string kind = gpu
                    ? "Native GPU"
                    : _gpuContextLost
                        ? "Native software 3D (recovering GPU)"
                        : _gpuFailure is not null
                            ? "Native software 3D (fallback)"
                            : "Native software 3D";
                string previewSuffix = gpu ? " preview" : "";
                string label = !showRunStatus || !hasTrajectories ? $"{kind}{previewSuffix} · Geometry only"
                    : isSingleEvent && !selectionEligible ? $"{kind} · Selected batch excluded"
                    : overlay.MatchedBatchCount == 0 ? $"{kind} · Tracks excluded"
                    : overlay.ExcludedBatchCount > 0 ? $"{kind} · {overlay.MatchedBatchCount} matched, {overlay.ExcludedBatchCount} excluded"
                    : $"{kind} · Matched to run";
                string? extra = null;
                if (_gpuFailure is { } fallbackReason)
                    extra = $"GPU fallback: {fallbackReason}";
                else if (_gpuContextLost)
                    extra = "OpenGL context lost. Rendering Native software 3D while recreating the GPU context.";
                if (showRunStatus && !overlay.ExclusionReasons.IsEmpty)
                {
                    string reasons = string.Join("\n", overlay.ExclusionReasons.Take(5));
                    extra = extra is null ? reasons : extra + "\n" + reasons;
                }
                return new(state, label, extra);
            }

            case Viewport3DPresentationState.WaitingForGpuFrame:
                return new(state,
                    showRunStatus && hasTrajectories
                        ? "Waiting for first GPU frame · Tracks pending"
                        : "Waiting for first GPU frame…",
                    "Native geometry is loaded. Waiting for the first OpenGL ES / ANGLE frame before showing 3D geometry.");

            case Viewport3DPresentationState.WaitingForNativeGeometry:
                return new(state,
                    currentStatus.State == SceneTrustState.Stale
                        ? "Waiting for updated geometry…"
                        : "Waiting for native geometry…",
                    showRunStatus && hasTrajectories
                        ? "Recorded tracks stay unavailable until the native geometry finishes loading."
                        : "Exporting native Geant4 geometry.");

            case Viewport3DPresentationState.NativeGeometryUnavailable:
            {
                string? extra = null;
                if (_gpuSceneIssue is not null && !string.Equals(_gpuSceneIssue, currentStatus.Reason, StringComparison.Ordinal))
                    extra = _gpuSceneIssue;
                if (_gpuFailure is { } gpuReason)
                    extra = extra is null ? $"GPU fallback: {gpuReason}" : $"{extra}\nGPU fallback: {gpuReason}";
                extra = extra is null ? CompatibilityRecoveryHint : $"{extra}\n{CompatibilityRecoveryHint}";
                return new(state, "Native geometry unavailable · Compatibility available", extra);
            }

            case Viewport3DPresentationState.Compatibility:
            default:
                return new(
                    Viewport3DPresentationState.Compatibility,
                    string.Empty,
                    _gpuFailure is { } classicFallback ? $"GPU fallback: {classicFallback}" : null);
        }
    }

    internal NativeGeometryStyle GeometryStyle
    {
        get => _geometryStyle;
        set => SetGeometryStyle(value);
    }

    internal NativeGeometryStyle GpuStyle
    {
        get => _geometryStyle;
        set => SetGeometryStyle(value);
    }

    internal int ParticleTrackOpacityPercent
    {
        get => _particleTrackOpacityPercent;
        set => SetParticleTrackOpacityPercent(value);
    }

    internal double ParticleTrackOpacity => _particleTrackOpacityPercent / 100.0;

    internal int SurfaceFillOpacityPercent
    {
        get => GetSurfaceFillOpacity(_surfaceFillByStyle);
        set => SetSurfaceFillOpacityPercent(value);
    }

    internal int DefaultSurfaceFillOpacityPercent => GetSurfaceFillOpacity(SurfaceFillOpacities.Defaults);
    internal SurfaceFillOpacities SurfaceFillByStyle => _surfaceFillByStyle;
    internal double SurfaceFillOpacity => SurfaceFillOpacityPercent / 100.0;

    private int GetSurfaceFillOpacity(SurfaceFillOpacities values) => _geometryStyle switch
    {
        NativeGeometryStyle.Lit => values.Lit,
        NativeGeometryStyle.Scientific => values.Scientific,
        NativeGeometryStyle.SolidShaded => values.SolidShaded,
        _ => 0
    };

    internal void SetParticleTrackOpacityPercent(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (clamped == _particleTrackOpacityPercent) return;
        _particleTrackOpacityPercent = clamped;
        OpacityChanged?.Invoke();
        if (_gpuScene is not null) InvalidateViewportFrame();
    }

    internal void SetSurfaceFillOpacityPercent(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        if (_geometryStyle == NativeGeometryStyle.Wireframe || clamped == SurfaceFillOpacityPercent) return;
        _surfaceFillByStyle = _geometryStyle switch
        {
            NativeGeometryStyle.Lit => _surfaceFillByStyle with { Lit = clamped },
            NativeGeometryStyle.Scientific => _surfaceFillByStyle with { Scientific = clamped },
            NativeGeometryStyle.SolidShaded => _surfaceFillByStyle with { SolidShaded = clamped },
            _ => _surfaceFillByStyle
        };
        OpacityChanged?.Invoke();
        if (_gpuScene is not null) InvalidateViewportFrame();
    }

    internal void InitializeOpacityFromPreferences(ViewportPreferences preferences)
    {
        _particleTrackOpacityPercent = preferences.ParticleTrackOpacityPercent;
        _surfaceFillByStyle = preferences.SurfaceFillByStyle;
    }

    internal void SetGeometryStyle(NativeGeometryStyle style)
    {
        if (!GpuViewportPreference.Requested || !NativeGeometryStyles.IsSupported(style) || style == _geometryStyle)
            return;
        _geometryStyle = style;
        GpuStatusChanged?.Invoke();
        if (_gpuScene is not null) InvalidateViewportFrame();
    }
    internal event Action? GpuStatusChanged;
    internal event Action? OpacityChanged;

    internal void SetGpuScene(GeometrySceneUpdate? update)
    {
        if (!GpuViewportPreference.Requested) return;
        if (update is not null &&
            _lastSceneRevision is { } last &&
            update.Revision.Scope == last.Scope &&
            update.Revision.Generation < last.Generation)
        {
            return;
        }
        if (update is not null) _lastSceneRevision = update.Revision;

        var previousStatus = _geometryStatus;
        _geometryStatus = update?.Status;
        var scene = update is { Status.State: SceneTrustState.NativePreview, NativeScene: { } candidate } &&
            update.Status.WorldIdentity?.CompareWith(candidate.Status.WorldIdentity).IsMatched == true ? candidate : null;
        string? reason = update?.NativeScene is { } native ? NativeGeometryAppearance.UnsupportedReason(native) : null;
        if (reason is not null) scene = null;
        if (reason is null && update is { Status.State: SceneTrustState.NativePreview } && scene is null)
        {
            reason = update.NativeScene is null
                ? "Native geometry export did not include a scene payload."
                : "Native geometry identity did not match the exported scene status.";
        }
        if (ReferenceEquals(_gpuScene, scene) && _gpuSceneIssue == reason)
        {
            RefreshEventViewportStatus();
            if (previousStatus != _geometryStatus)
            {
                GpuStatusChanged?.Invoke();
                if (!_gpuVisible) InvalidateVisual();
            }
            return;
        }
        _gpuSceneIssue = reason;
        _gpuScene = scene;
        if (scene is not null)
        {
            _gpuOrigin = scene.Placements.First(part => part.PartId == "crystal").WorldBounds.CenterMm;
            _gpuBounds = scene.Placements.Where(part => NativeGeometryAppearance.Classify(part) != NativeDisplayPart.Hidden)
                .Select(part => part.WorldBounds).Aggregate((a, b) => new(
                    new(Math.Min(a.MinMm.X, b.MinMm.X), Math.Min(a.MinMm.Y, b.MinMm.Y), Math.Min(a.MinMm.Z, b.MinMm.Z)),
                    new(Math.Max(a.MaxMm.X, b.MaxMm.X), Math.Max(a.MaxMm.Y, b.MaxMm.Y), Math.Max(a.MaxMm.Z, b.MaxMm.Z))));
            _gpuWorldBounds = scene.Placements.FirstOrDefault(part => part.ParentId is null)?.WorldBounds ?? _gpuBounds;
            var roomFloor = scene.Placements.FirstOrDefault(part => part.PartId == "room" &&
                part.Descriptor.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String &&
                name.ValueEquals("RoomFloor_Phys"));
            _gpuFloor = roomFloor?.WorldBounds.MaxMm.Z ?? scene.Placements
                .Where(part => NativeGeometryAppearance.Classify(part) is NativeDisplayPart.Crystal or NativeDisplayPart.Optical)
                .Min(part => part.WorldBounds.MinMm.Z) - 25;
            if (_gpuSurface is null && _gpuFailure is null && GpuViewportPreference.GlAttemptAllowed) CreateGpuViewport();
        }
        SuspendGpuViewport();
    }

    private void CreateGpuViewport()
    {
        _gpuSurface = new NativeGeometryGlSurface(GetNativeGlFrame, ShowGpuFrame, OnGpuFailure, OnGpuLoss)
        {
            IsHitTestVisible = false, Opacity = 0
        };
        _gpuOverlay = new GpuOverlay(this) { IsHitTestVisible = false, IsVisible = false };
        LogicalChildren.Add(_gpuSurface);
        LogicalChildren.Add(_gpuOverlay);
        VisualChildren.Add(_gpuSurface);
        VisualChildren.Add(_gpuOverlay);
        InvalidateMeasure();
    }

    private void AttachGpuViewport()
    {
        if (!GpuViewportPreference.Requested) return;
        _gpuAttached = true;
        _hostGeneration++;
        _gpuRoot = TopLevel.GetTopLevel(this);
        if (_gpuRoot is not null)
        {
            _gpuRoot.ScalingChanged -= OnGpuScalingChanged;
            _gpuRoot.ScalingChanged += OnGpuScalingChanged;
        }
    }

    private void DetachGpuViewport()
    {
        if (_gpuRoot is not null) _gpuRoot.ScalingChanged -= OnGpuScalingChanged;
        _gpuRoot = null;
        _gpuAttached = false;
        _hostGeneration++;
        _gpuScene = null;
        _geometryStatus = null;
        _gpuSceneIssue = null;
        SuspendGpuViewport();
        DisposeNativeSoftware3D();
    }

    private void OnGpuHostContextChanged()
    {
        _hostGeneration++;
        _sceneGeneration++;
        if (_gpuVisible || _software3DVisible)
            SuspendGpuViewport();
        else
            RefreshEventViewportStatus();
    }

    private void OnGpuScalingChanged(object? sender, EventArgs args) => InvalidateViewportFrame();

    private void InvalidateViewportFrame()
    {
        if (_gpuVisible && IsEffectivelyVisible)
        {
            _gpuSurface!.RequestNextFrameRendering();
            _gpuOverlay!.InvalidateVisual();
        }
        else
        {
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _gpuSurface?.Measure(availableSize);
        _gpuOverlay?.Measure(availableSize);
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _gpuSurface?.Arrange(new Rect(finalSize));
        _gpuOverlay?.Arrange(new Rect(finalSize));
        return base.ArrangeOverride(finalSize);
    }

    private bool RenderGpuViewport()
    {
        if (_gpuScene is null || _gpuSurface is null || _gpuFailure is not null ||
            !GpuViewportPreference.GlAttemptAllowed || !IsEffectivelyVisible)
            return false;
        if (!_gpuFrameQueued)
        {
            _gpuFrameQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _gpuFrameQueued = false;
                if (_gpuScene is null || _gpuFailure is not null || !GpuViewportPreference.GlAttemptAllowed ||
                    !IsEffectivelyVisible) return;
                if (!_gpuVisible) ArmGpuWatchdog();
                _gpuSurface.RequestNextFrameRendering();
                _gpuOverlay?.InvalidateVisual();
            }, DispatcherPriority.Render);
        }
        return _gpuVisible;
    }

    private NativeGeometryGlFrame? GetNativeGlFrame() =>
        _gpuFailure is not null || !GpuViewportPreference.GlAttemptAllowed ? null : GetGpuFrame();

    private NativeGeometryGlFrame? GetGpuFrame()
    {
        var vm = _viewModel ?? DataContext as MainViewModel;
        if (_gpuScene is null || !GpuViewportPreference.Requested || !IsEffectivelyVisible ||
            Bounds.Width < 40 || Bounds.Height < 40 || vm is null)
            return null;

        // Match Classic framing and retain double-precision world coordinates until rebasing.
        var target = _panOffset + new Vector3(-(float)_gpuOrigin.X, -(float)_gpuOrigin.Y,
            (float)(GpuCameraCenterZ(vm) - _gpuOrigin.Z));
        var back = ViewportCamera.Basis(_yaw, _pitch).Back;
        var backMm = new Vec3D(back.X, back.Y, back.Z);
        var targetMm = new Vec3D(target.X, target.Y, target.Z) + _gpuOrigin;
        double CenterDepth(BoundingBox3D bounds) => _cameraDistance + (targetMm - bounds.CenterMm).Dot(backMm);
        double Reach(BoundingBox3D bounds) => bounds.SizeMm.Dot(new(Math.Abs(back.X), Math.Abs(back.Y), Math.Abs(back.Z))) * 0.5;
        double centerDepth = CenterDepth(_gpuBounds), reach = Reach(_gpuBounds);
        var trajectories = GetGpuTrajectories(vm, _gpuScene);
        // Expand clip range for the grid and retain the normal near plane when inside a shell.
        float near = (float)Math.Max(1, Math.Min(_cameraDistance * 0.25, (centerDepth - reach) * 0.5));
        double farthest = trajectories.HasValue ? CenterDepth(_gpuWorldBounds) + Reach(_gpuWorldBounds) : centerDepth + reach;
        float far = (float)Math.Max(_cameraDistance * 4, farthest + 50);
        var camera = ViewportCamera.Build(_yaw, _pitch, target, _cameraDistance, IsOrthographic,
            Bounds.Width, Bounds.Height, far, near);
        var gridSpacing = (float)Math.Pow(10, Math.Floor(Math.Log10(_cameraDistance / 4)));
        var grid = new Vector3((float)(Math.Round((target.X + _gpuOrigin.X) / gridSpacing) * gridSpacing - _gpuOrigin.X),
            (float)(Math.Round((target.Y + _gpuOrigin.Y) / gridSpacing) * gridSpacing - _gpuOrigin.Y),
            (float)(_gpuFloor - _gpuOrigin.Z));
        var color = PaletteBrush(vm.ColorSettings.BackgroundColor).Color;
        bool enclosure = vm.ShowShieldEnclosure && ShowShieldEnclosure;
        var objects = vm.EnvironmentCustomObjects.Where(obj => obj.IsEnabled)
            .GroupBy(obj => string.IsNullOrEmpty(obj.Id) ? obj.Name : obj.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var appearance = new NativeGeometryAppearance(vm.ColorSettings, GpuStyle, ShowCrystal, ShowHousing,
            ShowSource, enclosure, enclosure && ShowCustomEnvironmentObjects, ObjectFilter,
            objects, vm.GetGeometryWarningSummary(), SurfaceFillOpacity);
        return new(_gpuScene, _gpuOrigin, camera.ViewProjection, camera.Eye, back, IsOrthographic,
            grid, gridSpacing, color, appearance, ShowGridFloor, trajectories,
            new(_gpuScene, _sceneGeneration, _hostGeneration));
    }

    private GpuTrajectoryFrame? GetGpuTrajectories(MainViewModel vm, NativeGeometryScene scene)
    {
        if (IsPureGeometryPreview || !vm.RecordedEvents.HasEvents) return null;
        if (_gpuTrajectories is null || _gpuTrajectories.EventKey != vm.RecordedEvents.CacheKey ||
            !ReferenceEquals(_gpuTrajectories.Geometry, scene))
        {
            _gpuTrajectories = new GpuTrajectoryScene(vm.RecordedEvents, scene, _gpuOrigin);
            TrajectoryBuildCount++;
        }
        if (_gpuTrajectories.Events.IsEmpty) return null;
        int species = (vm.ShowGammas ? 1 : 0) | (vm.ShowElectrons ? 2 : 0) |
            (vm.ShowPositrons ? 4 : 0) | (vm.ShowAlphas ? 8 : 0);
        return new(_gpuTrajectories, vm.ShowAllTrajectories, vm.SelectedTrajectoryEvent?.EventId,
            vm.SelectedTrack?.TrackId, vm.FilterInteractingOnly, species, vm.ShowHits, vm.ShowSourcePoints,
            ParticleTrackOpacity);
    }

    private void RefreshEventViewportStatus()
    {
        if (IsPureGeometryPreview || (_viewModel ?? DataContext as MainViewModel) is not { } vm) return;
        var status = PresentationState switch
        {
            Viewport3DPresentationState.GpuReady or Viewport3DPresentationState.NativeSoftwareReady
                when _gpuScene is not null => _gpuScene.Status,
            Viewport3DPresentationState.WaitingForGpuFrame => SceneAvailabilityStatus.Pending(
                SceneSourceKind.NativeExport,
                "Native geometry is loaded. Waiting for the first OpenGL frame."),
            Viewport3DPresentationState.WaitingForNativeGeometry =>
                _geometryStatus is { State: SceneTrustState.Pending or SceneTrustState.Stale } pending
                    ? pending
                    : SceneAvailabilityStatus.Pending(
                        SceneSourceKind.Unavailable,
                        "Waiting for native Geant4 geometry."),
            Viewport3DPresentationState.NativeGeometryUnavailable =>
                _geometryStatus is { State: not SceneTrustState.NativePreview and not SceneTrustState.Pending and not SceneTrustState.Stale } unavailable
                    ? unavailable
                    : SceneAvailabilityStatus.Unsupported(
                        SceneSourceKind.Unavailable,
                        _gpuSceneIssue ?? "Native geometry is unavailable."),
            _ => MainViewModel.ClassicEventScene
        };
        vm.SetEventViewportScene(status);
    }

    private static float GpuCameraCenterZ(MainViewModel vm)
    {
        double length = vm.IsRectangular ? vm.ThicknessMm : Math.Max(10, vm.CrystalAxialLengthMm);
        return GeometryCameraCenterZ(vm, length, Math.Min(length - 5, Math.Max(2, vm.WellDepthMm)),
            SourceDisplayDimensions.From(vm).FrontWindowZ, Math.Max(0, vm.StandoffDistanceMm),
            (vm.Topology == "well_type" || vm.IsWellType) && vm.SourceInWell);
    }

    private static float GeometryCameraCenterZ(MainViewModel? vm, double crystalLength, double wellDepth,
        double frontWindowZ, double standoff, bool inWell)
    {
        float detectorZ = (float)(vm?.DetectorZMm ?? 0);
        double sourceZ = detectorZ + frontWindowZ + standoff + (vm?.SourceZMm ?? 0);
        if (inWell)
        {
            double height = vm?.SourceGeometry == "cylinder_vial" ? Math.Max(5, vm.VialHeightMm) : 2;
            sourceZ = detectorZ + crystalLength / 2 - wellDepth + standoff + (vm?.SourceZMm ?? 0) + height / 2;
        }
        double rear = vm?.UsesExpandedCoaxial == true
            ? vm.DetectorLengthMm / 2 + vm.CoaxialOuterDeadLayerMm - 105 - 3 - 25 - vm.CasingThicknessMm : 0;
        return (float)((detectorZ + rear + sourceZ) / 2);
    }

    private void ArmGpuWatchdog()
    {
        if (_gpuWatchdog is not null) return;
        long sceneGen = _sceneGeneration;
        long hostGen = _hostGeneration;
        _gpuWatchdog = DispatcherTimer.RunOnce(() =>
        {
            _gpuWatchdog = null;
            if (sceneGen != _sceneGeneration || hostGen != _hostGeneration) return;
            if (_gpuScene is not null && IsEffectivelyVisible && !_gpuVisible &&
                _gpuFailure is null && GpuViewportPreference.GlAttemptAllowed)
                OnGpuFailure("No OpenGL frame arrived within three seconds. GPU interop may be unavailable.");
        }, TimeSpan.FromSeconds(3));
    }

    internal void ShowGpuFrame(NativeGeometryFrameToken token)
    {
        if (_gpuVisible || !_gpuAttached || _gpuScene is null ||
            token.SceneGeneration != _sceneGeneration ||
            token.HostGeneration != _hostGeneration ||
            !ReferenceEquals(token.Scene, _gpuScene) ||
            _gpuFailure is not null || !GpuViewportPreference.GlAttemptAllowed ||
            !IsEffectivelyVisible) return;
        _gpuWatchdog?.Dispose();
        _gpuWatchdog = null;
        _gpuContextLost = false;
        _software3DVisible = false;
        _gpuVisible = true;
        _gpuSurface!.Opacity = 1;
        _gpuOverlay!.IsVisible = true;
        RefreshEventViewportStatus();
        GpuStatusChanged?.Invoke();
        InvalidateVisual();
    }

    private void OnGpuLoss()
    {
        GpuViewportPreference.Log("OpenGL context lost. Switching to native software 3D while Avalonia recreates it.");
        _gpuContextLost = true;
        SuspendGpuViewport();
    }

    private void OnGpuFailure(string reason)
    {
        if (_gpuFailure is not null) return;
        _gpuFailure = reason;
        GpuViewportPreference.Log($"GPU rendering failed: {reason}");
        SuspendGpuViewport();
    }

    private void SuspendGpuViewport()
    {
        _gpuWatchdog?.Dispose();
        _gpuWatchdog = null;
        _sceneGeneration++;
        _gpuVisible = false;
        _software3DVisible = ShouldUseNativeSoftware3D();
        if (_gpuSurface is not null) _gpuSurface.Opacity = 0;
        if (_gpuOverlay is not null) _gpuOverlay.IsVisible = false;
        RefreshEventViewportStatus();
        GpuStatusChanged?.Invoke();
        InvalidateVisual();
    }

    private void RenderPresentationPlaceholder(
        DrawingContext context, MainViewModel? vm, double w, double h, Viewport3DPresentationState state)
    {
        var bgColor = vm?.ColorSettings?.BackgroundColor ?? Color.Parse(EventDisplayColorSettings.DefaultBackgroundHex);
        bool isLight = (bgColor.R * 0.299 + bgColor.G * 0.587 + bgColor.B * 0.114) > 130;

        string title;
        string detail;
        string? recovery = null;
        Color accent;
        switch (state)
        {
            case Viewport3DPresentationState.WaitingForGpuFrame:
                title = "Waiting for first GPU frame…";
                detail = "Native geometry is loaded. Preparing OpenGL ES / ANGLE rendering.";
                accent = isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8");
                break;
            case Viewport3DPresentationState.NativeGeometryUnavailable:
                title = "Native 3D geometry unavailable";
                detail = _gpuSceneIssue ?? _geometryStatus?.Reason ?? "The geometry exporter did not return a usable native scene.";
                if (_gpuFailure is { } failure)
                    detail += $" GPU status: {failure}";
                recovery = CompatibilityRecoveryHint;
                accent = isLight ? Color.Parse("#B45309") : Color.Parse("#F59E0B");
                break;
            default:
                title = _geometryStatus?.State == SceneTrustState.Stale
                    ? "Updating native 3D geometry…"
                    : "Waiting for native 3D geometry…";
                detail = _geometryStatus?.State == SceneTrustState.Stale
                    ? "Refreshing Geant4 geometry for the latest edits."
                    : "Exporting native Geant4 geometry before showing this viewport.";
                accent = isLight ? Color.Parse("#0284C7") : Color.Parse("#38BDF8");
                break;
        }

        double maxCardW = Math.Clamp(w - 28.0, 120.0, 460.0);
        const double padX = 16.0;
        const double padY = 12.0;
        const double dotDiameter = 8.0;
        const double dotGap = 8.0;
        double maxTextW = Math.Max(60.0, maxCardW - padX * 2.0);
        double maxTitleW = Math.Max(40.0, maxTextW - dotDiameter - dotGap);

        var titleColor = vm?.ColorSettings.RenderTextColor(isLight ? Color.Parse("#0F172A") : Color.Parse("#F1F5F9"))
            ?? (isLight ? Color.Parse("#0F172A") : Color.Parse("#F1F5F9"));
        var detailColor = vm?.ColorSettings.RenderTextColor(isLight ? Color.Parse("#475569") : Color.Parse("#94A3B8"))
            ?? (isLight ? Color.Parse("#475569") : Color.Parse("#94A3B8"));
        var recoveryColor = vm?.ColorSettings.RenderTextColor(isLight ? Color.Parse("#334155") : Color.Parse("#CBD5E1"))
            ?? (isLight ? Color.Parse("#334155") : Color.Parse("#CBD5E1"));

        var titleFmt = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            s_hudTypefaceBold, 13.0, GetCachedBrush(titleColor))
        {
            MaxTextWidth = maxTitleW,
            MaxLineCount = 2,
            Trimming = TextTrimming.CharacterEllipsis
        };
        var detailFmt = new FormattedText(detail, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            s_hudTypefaceRegular, 11.0, GetCachedBrush(detailColor))
        {
            MaxTextWidth = maxTextW,
            MaxLineCount = 3,
            Trimming = TextTrimming.CharacterEllipsis
        };
        FormattedText? recoveryFmt = recovery is null
            ? null
            : new FormattedText(recovery, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                s_hudTypefaceRegular, 10.5, GetCachedBrush(recoveryColor))
            {
                MaxTextWidth = maxTextW,
                MaxLineCount = 2,
                Trimming = TextTrimming.CharacterEllipsis
            };

        double contentW = Math.Max(titleFmt.Width + dotDiameter + dotGap, detailFmt.Width);
        if (recoveryFmt is not null) contentW = Math.Max(contentW, recoveryFmt.Width);
        double cardW = Math.Min(maxCardW, Math.Max(140.0, contentW + padX * 2.0));
        double cardH = padY * 2.0 + titleFmt.Height + 5.0 + detailFmt.Height +
            (recoveryFmt is null ? 0.0 : 6.0 + recoveryFmt.Height);
        double left = Math.Max(8.0, (w - cardW) * 0.5);
        double top = Math.Max(42.0, (h - cardH) * 0.5);
        if (top + cardH > h - 8.0) top = Math.Max(8.0, (h - cardH) * 0.5);

        var cardBg = PaletteBrush(isLight
            ? Color.FromArgb(232, 248, 250, 252)
            : Color.FromArgb(232, 15, 23, 42));
        var cardBorder = GetPalettePen(isLight
            ? Color.FromArgb(200, 203, 213, 225)
            : Color.FromArgb(200, 51, 65, 85), 1.0);
        context.DrawRectangle(cardBg, cardBorder, new Rect(left, top, cardW, cardH), 8, 8);

        double textX = left + padX;
        double titleY = top + padY;
        var dotCenter = new Point(textX + dotDiameter * 0.5, titleY + titleFmt.Height * 0.5);
        context.DrawEllipse(PaletteBrush(accent), null, dotCenter, dotDiameter * 0.5, dotDiameter * 0.5);
        context.DrawText(titleFmt, new Point(textX + dotDiameter + dotGap, titleY));

        double detailY = titleY + titleFmt.Height + 5.0;
        context.DrawText(detailFmt, new Point(textX, detailY));
        if (recoveryFmt is not null)
            context.DrawText(recoveryFmt, new Point(textX, detailY + detailFmt.Height + 6.0));
    }

    private sealed class GpuOverlay(EventDisplay3DControl owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            if (!owner._gpuVisible || (owner._viewModel ?? owner.DataContext as MainViewModel) is not { } vm) return;
            using var clip = context.PushClip(new Rect(Bounds.Size));
            var camera = owner.BuildCamera(Bounds.Width, Bounds.Height, (float)GpuCameraCenterZ(vm));
            owner.RenderAxisGizmo(context, camera, Bounds.Height);
            owner.RenderHudOverlay(context, vm, Bounds.Width, Bounds.Height);
            if (owner.IsPureGeometryPreview && vm.GetGeometryWarningSummary() is { HasGeometryWarning: true } warning &&
                Bounds.Width >= 260 && Bounds.Height >= 160)
            {
                var bg = vm.ColorSettings.BackgroundColor;
                owner.LastWarningBadgeBounds = ViewportWarningOverlay.DrawBanner(context, 14, 42, false,
                    Math.Min(360, Bounds.Width - 28), warning.SummaryMessage, warning.Messages.Count,
                    bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114 > 130);
            }
        }
    }
}
