using System;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class EventDisplay3DControl
{
    private NativeGeometryGlSurface? _gpuSurface;
    private GpuOverlay? _gpuOverlay;
    private ComboBox? _gpuStylePicker;
    private NativeGeometryScene? _gpuScene;
    private SceneAvailabilityStatus? _geometryStatus;
    private GpuTrajectoryScene? _gpuTrajectories;
    private Vec3D _gpuOrigin;
    private BoundingBox3D _gpuBounds;
    private BoundingBox3D _gpuWorldBounds;
    private double _gpuFloor;
    private IDisposable? _gpuWatchdog;
    private TopLevel? _gpuRoot;
    private bool _gpuVisible;
    private bool _gpuFrameQueued;
    private string? _gpuFailure;
    private string? _gpuSceneIssue;

    internal NativeGeometryGlSurface? GpuSurface => _gpuSurface;
    internal bool IsNativeGpuVisible => _gpuVisible;
    internal bool IsNativeSceneVisible => _gpuVisible || _software3DVisible;
    internal bool IsClassicReferenceSelected => _gpuStylePicker?.SelectedIndex == 3;
    internal NativeGeometryScene? ActiveNativeScene => _gpuScene;
    internal int TrajectoryBuildCount { get; private set; }
    internal string? GpuFallbackReason => _gpuFailure ?? _gpuSceneIssue;
    internal NativeGeometryStyle GpuStyle
    {
        get => (NativeGeometryStyle)(_gpuStylePicker?.SelectedIndex ?? 0);
        set { if (_gpuStylePicker is not null) _gpuStylePicker.SelectedIndex = (int)value; }
    }
    internal void SetStyleSelectionIndex(int index)
    {
        if (index is < 0 or > 3) return;
        if (_gpuStylePicker is null && GpuViewportPreference.Requested) CreateStylePickerOnly();
        if (_gpuStylePicker is not null) _gpuStylePicker.SelectedIndex = index;
    }
    internal int StyleSelectionIndex => _gpuStylePicker?.SelectedIndex ?? (GpuViewportPreference.Requested ? 0 : 3);
    internal event Action? GpuStatusChanged;

    internal void SetGpuScene(GeometrySceneUpdate? update)
    {
        if (!GpuViewportPreference.Requested) return;
        _geometryStatus = update?.Status;
        var scene = update is { Status.State: SceneTrustState.NativePreview, NativeScene: { } candidate } &&
            update.Status.WorldIdentity?.CompareWith(candidate.Status.WorldIdentity).IsMatched == true ? candidate : null;
        string? reason = update?.NativeScene is { } native ? NativeGeometryAppearance.UnsupportedReason(native) : null;
        if (reason is not null) scene = null;
        if (ReferenceEquals(_gpuScene, scene) && _gpuSceneIssue == reason)
        {
            RefreshEventViewportStatus();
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
            else if (_gpuStylePicker is null) CreateStylePickerOnly();
        }
        SuspendGpuViewport();
    }

    private void CreateStylePickerOnly()
    {
        if (_gpuStylePicker is not null) return;
        _gpuStylePicker = new ComboBox
        {
            ItemsSource = new[] { "Lit", "Scientific", "Wireframe", "Classic reference" }, SelectedIndex = 0, IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 12, 0), MinWidth = 108, FontSize = 12
        };
        AutomationProperties.SetName(_gpuStylePicker, "Geometry appearance");
        ToolTip.SetTip(_gpuStylePicker, "Geometry appearance");
        _gpuStylePicker.SelectionChanged += (_, _) =>
        {
            if (IsClassicReferenceSelected)
            {
                _software3DVisible = false;
                SuspendGpuViewport();
            }
            else
            {
                _software3DVisible = !_gpuVisible && ShouldUseNativeSoftware3D();
                RefreshEventViewportStatus();
                InvalidateViewportFrame();
                GpuStatusChanged?.Invoke();
            }
        };
        LogicalChildren.Add(_gpuStylePicker);
        VisualChildren.Add(_gpuStylePicker);
        InvalidateMeasure();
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
        CreateStylePickerOnly();
        InvalidateMeasure();
    }

    private void AttachGpuViewport()
    {
        if (!GpuViewportPreference.Requested) return;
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
        _gpuScene = null;
        _geometryStatus = null;
        SuspendGpuViewport();
        DisposeNativeSoftware3D();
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
        _gpuStylePicker?.Measure(availableSize);
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _gpuSurface?.Arrange(new Rect(finalSize));
        _gpuOverlay?.Arrange(new Rect(finalSize));
        _gpuStylePicker?.Arrange(new Rect(finalSize));
        return base.ArrangeOverride(finalSize);
    }

    private bool RenderGpuViewport()
    {
        if (_gpuScene is null || _gpuSurface is null || _gpuFailure is not null ||
            !GpuViewportPreference.GlAttemptAllowed || IsClassicReferenceSelected || !IsEffectivelyVisible)
            return false;
        if (!_gpuFrameQueued)
        {
            _gpuFrameQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                _gpuFrameQueued = false;
                if (_gpuScene is null || _gpuFailure is not null || !GpuViewportPreference.GlAttemptAllowed ||
                    IsClassicReferenceSelected || !IsEffectivelyVisible) return;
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
        if (_gpuScene is null || IsClassicReferenceSelected || !IsEffectivelyVisible ||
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
            objects, vm.GetGeometryWarningSummary());
        return new(_gpuScene, _gpuOrigin, camera.ViewProjection, camera.Eye, back, IsOrthographic,
            grid, gridSpacing, color, appearance, ShowGridFloor, trajectories);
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
            vm.SelectedTrack?.TrackId, vm.FilterInteractingOnly, species, vm.ShowHits, vm.ShowSourcePoints);
    }

    private void RefreshEventViewportStatus()
    {
        if (IsPureGeometryPreview || (_viewModel ?? DataContext as MainViewModel) is not { } vm) return;
        vm.SetEventViewportScene((_gpuVisible || _software3DVisible) && _gpuScene is not null ? _gpuScene.Status :
            _geometryStatus is { State: not SceneTrustState.NativePreview } status ? status : MainViewModel.ClassicEventScene);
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
        _gpuWatchdog = DispatcherTimer.RunOnce(() =>
        {
            _gpuWatchdog = null;
            if (_gpuScene is not null && IsEffectivelyVisible && !_gpuVisible)
                OnGpuFailure("No OpenGL frame arrived within three seconds. GPU interop may be unavailable.");
        }, TimeSpan.FromSeconds(3));
    }

    private void ShowGpuFrame()
    {
        if (_gpuVisible || _gpuScene is null || _gpuFailure is not null || !GpuViewportPreference.GlAttemptAllowed ||
            IsClassicReferenceSelected || !IsEffectivelyVisible) return;
        _gpuWatchdog?.Dispose();
        _gpuWatchdog = null;
        _gpuContextLost = false;
        _software3DVisible = false;
        _gpuVisible = true;
        _gpuSurface!.Opacity = 1;
        _gpuOverlay!.IsVisible = true;
        _gpuStylePicker!.IsVisible = true;
        InvalidateMeasure();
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
        GpuViewportPreference.Log($"Software 3D / Classic fallback: {reason}");
        SuspendGpuViewport();
    }

    private void SuspendGpuViewport()
    {
        _gpuWatchdog?.Dispose();
        _gpuWatchdog = null;
        _gpuVisible = false;
        _software3DVisible = ShouldUseNativeSoftware3D();
        if (_gpuSurface is not null) _gpuSurface.Opacity = 0;
        if (_gpuOverlay is not null) _gpuOverlay.IsVisible = false;
        if (_gpuStylePicker is not null)
            _gpuStylePicker.IsVisible = IsClassicReferenceSelected || _software3DVisible;
        RefreshEventViewportStatus();
        GpuStatusChanged?.Invoke();
        InvalidateVisual();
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
