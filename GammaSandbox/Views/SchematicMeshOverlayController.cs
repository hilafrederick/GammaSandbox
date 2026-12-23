using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal sealed record SchematicMeshOverlayState(
    bool IsEnabled,
    bool IsSlicing,
    bool HasContours,
    bool IsCacheHit,
    bool IsWorldPlaneDifferentFromClassic,
    string SceneStatusLabel,
    string? SceneStatusDetail,
    SceneTrustState? TrustState,
    SectionPlaneSpec PlaneSpec,
    SchematicPlaneTransform? ActiveDetectorPlane,
    SchematicPlaneTransform? EnvironmentPlane,
    bool EnvCoplanarWithDetector,
    string? ErrorMessage,
    MeshCrossSectionResult? DetectorSlice,
    MeshCrossSectionResult? EnvironmentSlice,
    MeshComparisonReport? Comparison,
    long Generation);

/// <summary>
/// Per-viewport controller managing optional Geant4 mesh cross-section overlay state,
/// caching by scene/detail/plane, cancellation of obsolete cuts and strict stale suppression.
/// Never launches the acquisition worker or requests extra geometry exports when the cut changes.
/// Reusable by Stage 08 vector schematic renderer.
/// </summary>
internal sealed class SchematicMeshOverlayController : IDisposable
{
    private readonly MeshCrossSectionCache _cache = new(maxEntries: 24);
    private readonly Action<Action> _dispatch;
    private GeometrySceneUpdate? _latestSceneUpdate;
    private SectionPlaneSpec _planeSpec = SectionPlaneSpec.DefaultDetectorXZ;
    private bool _isEnabled;
    private bool _disposed;
    private long _generation;
    private CancellationTokenSource? _sliceCts;
    private int _sliceRuns;
    private int _canceledSlices;

    public SchematicMeshOverlayController(Action<Action>? dispatch = null)
    {
        _dispatch = dispatch ?? (action =>
        {
            if (Dispatcher.UIThread.CheckAccess()) action();
            else Dispatcher.UIThread.Post(action);
        });
        CurrentState = EmptyState(_planeSpec, isEnabled: false);
    }

    public bool IsEnabled => _isEnabled;
    public SectionPlaneSpec PlaneSpec => _planeSpec;
    public SchematicMeshOverlayState CurrentState { get; private set; }
    public event Action<SchematicMeshOverlayState>? StateChanged;

    public (int Hits, int Misses, int Count) CacheStats => _cache.Stats;
    public int SliceRuns => Volatile.Read(ref _sliceRuns);
    public int CanceledSlices => Volatile.Read(ref _canceledSlices);
    public long ActiveGeneration => Volatile.Read(ref _generation);

    /// <summary>
    /// Optional test hook allowing deterministic simulation of slow in-flight slice jobs to prove cancellation
    /// and rejection of late results. Leave null in production.
    /// </summary>
    internal Func<NativeGeometryScene, SectionPlaneSpec, SchematicPlaneTransform, CancellationToken, MeshCrossSectionResult>? SliceOverride { get; set; }

    public void SetEnabled(bool enabled)
    {
        if (_disposed || _isEnabled == enabled) return;
        _isEnabled = enabled;
        Recompute();
    }

    public bool TrySetPlane(SectionPlaneSpec spec, out string? error)
    {
        error = null;
        if (_disposed)
        {
            error = "Overlay controller is disposed.";
            return false;
        }
        if (spec.Mode == SectionFrameMode.WorldSection &&
            !SchematicPlaneTransform.TryCreateWorldSection(spec, out _, out error))
        {
            return false;
        }
        if (!double.IsFinite(spec.SignedOffsetMm))
        {
            error = "Section plane signed offset must be finite.";
            return false;
        }
        if (_planeSpec == spec) return true;
        _planeSpec = spec;
        if (_isEnabled) Recompute();
        else Publish(EmptyState(_planeSpec, isEnabled: false));
        return true;
    }

    public void SetSceneUpdate(GeometrySceneUpdate? update)
    {
        if (_disposed) return;
        _latestSceneUpdate = update;
        if (_isEnabled) Recompute();
        else
        {
            // Keep cache/latest scene fresh without running any slicer while overlay is off.
            CancelActiveSlice();
            Publish(BuildInactiveState(update, _planeSpec));
        }
    }

    public void ClearCache() => _cache.Clear();

    public void Recompute()
    {
        if (_disposed) return;
        CancelActiveSlice();
        long gen = Interlocked.Increment(ref _generation);

        if (!_isEnabled)
        {
            Publish(BuildInactiveState(_latestSceneUpdate, _planeSpec));
            return;
        }

        var update = _latestSceneUpdate;
        if (update is null)
        {
            Publish(new SchematicMeshOverlayState(
                IsEnabled: true, IsSlicing: false, HasContours: false, IsCacheHit: false,
                IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(_planeSpec),
                SceneStatusLabel: "Waiting for geometry",
                SceneStatusDetail: "No scene update received yet.",
                TrustState: null,
                PlaneSpec: _planeSpec,
                ActiveDetectorPlane: null, EnvironmentPlane: null, EnvCoplanarWithDetector: false,
                ErrorMessage: null, DetectorSlice: null, EnvironmentSlice: null, Comparison: null, Generation: gen));
            return;
        }

        // Strict stale suppression: never draw cached contours over Pending, Stale, Invalid, Unavailable or Failed scenes.
        bool sceneUsable = update.NativeScene is not null &&
                           update.Status.State is SceneTrustState.NativePreview or SceneTrustState.Partial;
        if (!sceneUsable)
        {
            var label = FormatTrustLabel(update.Status.State);
            Publish(new SchematicMeshOverlayState(
                IsEnabled: true, IsSlicing: false, HasContours: false, IsCacheHit: false,
                IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(_planeSpec),
                SceneStatusLabel: label,
                SceneStatusDetail: update.Status.Reason,
                TrustState: update.Status.State,
                PlaneSpec: _planeSpec,
                ActiveDetectorPlane: null, EnvironmentPlane: null, EnvCoplanarWithDetector: false,
                ErrorMessage: null, DetectorSlice: null, EnvironmentSlice: null, Comparison: null, Generation: gen));
            return;
        }

        var nativeScene = update.NativeScene!;
        var request = update.LocalPreview;
        var spec = _planeSpec;

        // Immediately publish a slicing-pending placeholder clearing any previous plane's contours so stale cuts never linger.
        Publish(new SchematicMeshOverlayState(
            IsEnabled: true, IsSlicing: true, HasContours: false, IsCacheHit: false,
            IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(spec),
            SceneStatusLabel: FormatTrustLabel(update.Status.State) + " · slicing…",
            SceneStatusDetail: update.Status.Reason,
            TrustState: update.Status.State,
            PlaneSpec: spec,
            ActiveDetectorPlane: null, EnvironmentPlane: null, EnvCoplanarWithDetector: false,
            ErrorMessage: null, DetectorSlice: null, EnvironmentSlice: null, Comparison: null, Generation: gen));

        var cts = new CancellationTokenSource();
        _sliceCts = cts;
        var token = cts.Token;

        _ = Task.Run(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                Interlocked.Increment(ref _sliceRuns);
                var hitsBefore = _cache.Stats.Hits;

                // Resolve analytic model first for registration plane and independent comparison (never modifies Inspector/Parts).
                var model = SchematicModelBuilder.Build(nativeScene, request, spec);
                if (!model.IsValid || model.ActivePlane is null)
                {
                    PostResult(gen, new SchematicMeshOverlayState(
                        IsEnabled: true, IsSlicing: false, HasContours: false, IsCacheHit: false,
                        IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(spec),
                        SceneStatusLabel: FormatTrustLabel(update.Status.State),
                        SceneStatusDetail: update.Status.Reason,
                        TrustState: update.Status.State,
                        PlaneSpec: spec,
                        ActiveDetectorPlane: null, EnvironmentPlane: null, EnvCoplanarWithDetector: false,
                        ErrorMessage: model.Warnings.Length > 0 ? model.Warnings[0].Message : "Invalid section plane or model.",
                        DetectorSlice: null, EnvironmentSlice: null, Comparison: null, Generation: gen));
                    return;
                }

                var activePlane = model.ActivePlane;
                var envPlane = spec.Mode == SectionFrameMode.WorldSection
                    ? activePlane
                    : SchematicPlaneTransform.WorldXZ(0.0);
                bool envCoplanar = spec.Mode == SectionFrameMode.WorldSection ||
                                   SchematicMeshComparison.ArePlanesCoplanar(activePlane, envPlane);

                MeshCrossSectionResult SlicePlane(SectionPlaneSpec pSpec, SchematicPlaneTransform pTr)
                {
                    if (SliceOverride is { } ov)
                        return ov(nativeScene, pSpec, pTr, token);
                    return _cache.GetOrSlice(nativeScene, pSpec, pTr, MeshSlicerTolerances.Default, token);
                }

                var detSlice = SlicePlane(spec, activePlane);
                token.ThrowIfCancellationRequested();

                MeshCrossSectionResult? envSlice = null;
                if (spec.Mode == SectionFrameMode.WorldSection)
                {
                    envSlice = detSlice;
                }
                else if (envCoplanar)
                {
                    // Detector-local plane lies in World X-Z (e.g. detY=0, detPhi=0, offsetY=0) but may be tilted by detTheta:
                    // slice environment placements directly on WorldXZ(0) so shield/room/custom objects stay unrotated!
                    var worldSpec = SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection };
                    envSlice = SlicePlane(worldSpec, envPlane);
                    token.ThrowIfCancellationRequested();
                }

                var comparison = SchematicMeshComparison.Compare(model, detSlice, nativeScene, environmentMeshSlice: envSlice);
                token.ThrowIfCancellationRequested();

                bool isCacheHit = _cache.Stats.Hits > hitsBefore && SliceOverride is null;
                bool hasAnyContour = !detSlice.IsEmptyCut || (envSlice is not null && !envSlice.IsEmptyCut);
                string statusLabel = FormatTrustLabel(update.Status.State) + (isCacheHit ? " (cached)" : "");

                PostResult(gen, new SchematicMeshOverlayState(
                    IsEnabled: true, IsSlicing: false, HasContours: hasAnyContour, IsCacheHit: isCacheHit,
                    IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(spec),
                    SceneStatusLabel: statusLabel,
                    SceneStatusDetail: update.Status.Reason,
                    TrustState: update.Status.State,
                    PlaneSpec: spec,
                    ActiveDetectorPlane: activePlane,
                    EnvironmentPlane: envPlane,
                    EnvCoplanarWithDetector: envCoplanar,
                    ErrorMessage: detSlice.IsValid ? null : detSlice.Error,
                    DetectorSlice: detSlice,
                    EnvironmentSlice: envSlice,
                    Comparison: comparison,
                    Generation: gen));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Interlocked.Increment(ref _canceledSlices);
            }
            catch (Exception ex)
            {
                PostResult(gen, new SchematicMeshOverlayState(
                    IsEnabled: true, IsSlicing: false, HasContours: false, IsCacheHit: false,
                    IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(spec),
                    SceneStatusLabel: "Slice failed",
                    SceneStatusDetail: ex.Message,
                    TrustState: update.Status.State,
                    PlaneSpec: spec,
                    ActiveDetectorPlane: null, EnvironmentPlane: null, EnvCoplanarWithDetector: false,
                    ErrorMessage: ex.Message, DetectorSlice: null, EnvironmentSlice: null, Comparison: null, Generation: gen));
            }
        }, token);
    }

    private void PostResult(long generation, SchematicMeshOverlayState state)
    {
        _dispatch(() =>
        {
            if (_disposed || !_isEnabled || generation != Volatile.Read(ref _generation)) return;
            Publish(state);
        });
    }

    private void CancelActiveSlice()
    {
        var previous = Interlocked.Exchange(ref _sliceCts, null);
        if (previous is not null)
        {
            try { previous.Cancel(); }
            catch (ObjectDisposedException) { }
            previous.Dispose();
        }
    }

    private void Publish(SchematicMeshOverlayState state)
    {
        CurrentState = state;
        StateChanged?.Invoke(state);
    }

    private static bool IsWorldPlaneDifferentFromClassic(SectionPlaneSpec spec)
    {
        if (spec.Mode != SectionFrameMode.WorldSection) return false;
        var def = SchematicPlaneTransform.WorldXZ(0.0);
        if (!SchematicPlaneTransform.TryCreateWorldSection(spec, out var world, out _)) return true;
        return !SchematicMeshComparison.ArePlanesCoplanar(world!, def);
    }

    private static SchematicMeshOverlayState EmptyState(SectionPlaneSpec spec, bool isEnabled) => new(
        IsEnabled: isEnabled, IsSlicing: false, HasContours: false, IsCacheHit: false,
        IsWorldPlaneDifferentFromClassic: IsWorldPlaneDifferentFromClassic(spec),
        SceneStatusLabel: "Off", SceneStatusDetail: null, TrustState: null,
        PlaneSpec: spec, ActiveDetectorPlane: null, EnvironmentPlane: null, EnvCoplanarWithDetector: false,
        ErrorMessage: null, DetectorSlice: null, EnvironmentSlice: null, Comparison: null, Generation: 0);

    private static SchematicMeshOverlayState BuildInactiveState(GeometrySceneUpdate? update, SectionPlaneSpec spec) =>
        EmptyState(spec, isEnabled: false) with
        {
            SceneStatusLabel = update is null ? "Off" : FormatTrustLabel(update.Status.State),
            SceneStatusDetail = update?.Status.Reason,
            TrustState = update?.Status.State
        };

    public static string FormatTrustLabel(SceneTrustState state) => state switch
    {
        SceneTrustState.NativePreview => "Native preview",
        SceneTrustState.Pending => "Pending",
        SceneTrustState.Stale => "Stale",
        SceneTrustState.Partial => "Partial native",
        SceneTrustState.Invalid => "Invalid input",
        SceneTrustState.Unavailable => "Helper unavailable",
        SceneTrustState.Failed => "Export failed",
        _ => state.ToString()
    };

    /// <summary>
    /// Builds a reusable section-plane configuration panel for the Plane… flyout in both Main and Setup hosts.
    /// Zero worker/exporter launches occur when changing the cut plane.
    /// </summary>
    public static Control BuildPlaneEditorPanel(SchematicMeshOverlayController controller, Action? dismiss = null)
    {
        var panel = new StackPanel { Width = 300, Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = "Section plane (cached mesh only)",
            FontWeight = FontWeight.SemiBold,
            FontSize = 13
        });

        var modeCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { "Detector schematic", "World section" },
            SelectedIndex = controller.PlaneSpec.Mode == SectionFrameMode.WorldSection ? 1 : 0
        };
        panel.Children.Add(new TextBlock { Text = "Reference frame", FontSize = 11.5 });
        panel.Children.Add(modeCombo);

        var originBox = new TextBox { Text = FormatVec(controller.PlaneSpec.OriginMm), FontSize = 12 };
        var normalBox = new TextBox { Text = FormatVec(controller.PlaneSpec.Normal), FontSize = 12 };
        var uBox = new TextBox { Text = FormatVec(controller.PlaneSpec.AxisU), FontSize = 12 };
        var vBox = new TextBox { Text = FormatVec(controller.PlaneSpec.AxisV), FontSize = 12 };
        var offsetBox = new TextBox { Text = controller.PlaneSpec.SignedOffsetMm.ToString("G8", CultureInfo.InvariantCulture), FontSize = 12 };
        var errorText = new TextBlock { FontSize = 11, Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        void SyncFieldsFromSpec(SectionPlaneSpec s)
        {
            modeCombo.SelectedIndex = s.Mode == SectionFrameMode.WorldSection ? 1 : 0;
            originBox.Text = FormatVec(s.OriginMm);
            normalBox.Text = FormatVec(s.Normal);
            uBox.Text = FormatVec(s.AxisU);
            vBox.Text = FormatVec(s.AxisV);
            offsetBox.Text = s.SignedOffsetMm.ToString("G8", CultureInfo.InvariantCulture);
            bool world = s.Mode == SectionFrameMode.WorldSection;
            originBox.IsEnabled = normalBox.IsEnabled = uBox.IsEnabled = vBox.IsEnabled = world;
            errorText.IsVisible = false;
        }

        modeCombo.SelectionChanged += (_, _) =>
        {
            bool world = modeCombo.SelectedIndex == 1;
            originBox.IsEnabled = normalBox.IsEnabled = uBox.IsEnabled = vBox.IsEnabled = world;
        };

        var presets = new WrapPanel { Orientation = Orientation.Horizontal };
        Button PresetBtn(string text, SectionPlaneSpec spec)
        {
            var b = new Button { Content = text, FontSize = 11, Padding = new Thickness(6, 2), Margin = new Thickness(0, 0, 4, 4) };
            b.Click += (_, _) =>
            {
                SyncFieldsFromSpec(spec);
                if (!controller.TrySetPlane(spec, out var err))
                {
                    errorText.Text = err ?? "Invalid plane.";
                    errorText.IsVisible = true;
                }
            };
            return b;
        }
        presets.Children.Add(PresetBtn("Detector X–Z", SectionPlaneSpec.DefaultDetectorXZ));
        presets.Children.Add(PresetBtn("World Y=0", new(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 0.0)));
        presets.Children.Add(PresetBtn("World Y=25", new(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 25.0)));
        presets.Children.Add(PresetBtn("World Y=50", new(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitY, Vec3D.UnitX, Vec3D.UnitZ, 50.0)));
        presets.Children.Add(PresetBtn("World X–Y", new(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitZ, Vec3D.UnitX, Vec3D.UnitY, 0.0)));
        presets.Children.Add(PresetBtn("World Y–Z", new(SectionFrameMode.WorldSection, Vec3D.Zero, Vec3D.UnitX, Vec3D.UnitY, Vec3D.UnitZ, 0.0)));
        panel.Children.Add(presets);

        panel.Children.Add(LabeledRow("Origin (mm)", originBox));
        panel.Children.Add(LabeledRow("Normal", normalBox));
        panel.Children.Add(LabeledRow("Axis U (right)", uBox));
        panel.Children.Add(LabeledRow("Axis V (up)", vBox));
        panel.Children.Add(LabeledRow("Signed offset (mm)", offsetBox));
        panel.Children.Add(errorText);

        var applyBtn = new Button
        {
            Content = "Apply cut plane",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            FontSize = 12
        };
        applyBtn.Click += (_, _) =>
        {
            if (!double.TryParse(offsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double offset) ||
                !double.IsFinite(offset))
            {
                errorText.Text = "Signed offset must be a finite number (mm).";
                errorText.IsVisible = true;
                return;
            }
            if (modeCombo.SelectedIndex == 0)
            {
                var next = SectionPlaneSpec.DefaultDetectorXZ with { SignedOffsetMm = offset };
                if (controller.TrySetPlane(next, out var err)) { errorText.IsVisible = false; dismiss?.Invoke(); }
                else { errorText.Text = err ?? "Invalid plane."; errorText.IsVisible = true; }
                return;
            }
            if (!TryParseVec(originBox.Text, out var origin) ||
                !TryParseVec(normalBox.Text, out var normal) ||
                !TryParseVec(uBox.Text, out var u) ||
                !TryParseVec(vBox.Text, out var v))
            {
                errorText.Text = "Vectors must be three comma-separated finite numbers (e.g. 0, 1, 0).";
                errorText.IsVisible = true;
                return;
            }
            var spec = new SectionPlaneSpec(SectionFrameMode.WorldSection, origin, normal, u, v, offset);
            if (controller.TrySetPlane(spec, out var err2)) { errorText.IsVisible = false; dismiss?.Invoke(); }
            else { errorText.Text = err2 ?? "Invalid orthonormal basis."; errorText.IsVisible = true; }
        };
        panel.Children.Add(applyBtn);

        SyncFieldsFromSpec(controller.PlaneSpec);
        return panel;
    }

    private static Control LabeledRow(string label, Control input)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("118,*"), ColumnSpacing = 6 };
        grid.Children.Add(new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);
        return grid;
    }

    private static string FormatVec(Vec3D v) =>
        string.Create(CultureInfo.InvariantCulture, $"{v.X:G6}, {v.Y:G6}, {v.Z:G6}");

    private static bool TryParseVec(string? text, out Vec3D v)
    {
        v = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) ||
            !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z))
            return false;
        v = new Vec3D(x, y, z);
        return v.IsFinite;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Interlocked.Increment(ref _generation);
        CancelActiveSlice();
        _cache.Clear();
    }
}
