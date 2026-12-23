using System;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

[Flags]
public enum SceneInvalidationKind
{
    None = 0,
    Camera = 1 << 0,
    Appearance = 1 << 1,
    Selection = 1 << 2,
    Layers = 1 << 3,
    Events = 1 << 4,
    Geometry = 1 << 5,
    MeshDetail = 1 << 6
}

public sealed record SceneInvalidationBatch(
    SceneInvalidationKind Kinds,
    int RawNotificationsMerged,
    int DuplicateNotificationsSuppressed,
    ViewportRenderKeys? LatestKeys)
{
    public bool IsEmpty => Kinds == SceneInvalidationKind.None;
    public bool RequiresGeometryBuild => (Kinds & (SceneInvalidationKind.Geometry | SceneInvalidationKind.MeshDetail)) != 0;
    public bool RequiresEventUpload => (Kinds & SceneInvalidationKind.Events) != 0;
    public bool RequiresRedrawOnly => !IsEmpty && !RequiresGeometryBuild && !RequiresEventUpload;
}

public readonly record struct InvalidationTelemetry(
    int GeometryBuildTriggers,
    int MeshDetailTriggers,
    int EventUpdateTriggers,
    int SelectionOnlyTriggers,
    int AppearanceOnlyTriggers,
    int LayerOnlyTriggers,
    int CameraOnlyTriggers,
    int DuplicateNotificationsCoalesced);

/// <summary>
/// Pure classifier comparing independent cache keys and classifying property notifications
/// without retaining mutable view-model objects.
/// </summary>
public static class SceneChangeClassifier
{
    public static SceneInvalidationKind Classify(ViewportRenderKeys? previous, ViewportRenderKeys current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (previous is null)
        {
            var initial = SceneInvalidationKind.Geometry | SceneInvalidationKind.Camera |
                          SceneInvalidationKind.Appearance | SceneInvalidationKind.Selection |
                          SceneInvalidationKind.Layers;
            if (current.MeshCacheKey is not null)
                initial |= SceneInvalidationKind.MeshDetail;
            if (!current.EventDataKey.IsEmpty)
                initial |= SceneInvalidationKind.Events;
            return initial;
        }

        SceneInvalidationKind kind = SceneInvalidationKind.None;

        if (previous.GeometryDigest != current.GeometryDigest)
            kind |= SceneInvalidationKind.Geometry;

        if (!Equals(previous.MeshCacheKey, current.MeshCacheKey))
        {
            if (previous.GeometryDigest == current.GeometryDigest)
                kind |= SceneInvalidationKind.MeshDetail;
        }

        if (previous.EventDataKey != current.EventDataKey)
            kind |= SceneInvalidationKind.Events;

        if (previous.SelectionKey != current.SelectionKey)
            kind |= SceneInvalidationKind.Selection;

        if (previous.AppearanceKey != current.AppearanceKey)
            kind |= SceneInvalidationKind.Appearance;

        if (previous.LayerKey != current.LayerKey)
            kind |= SceneInvalidationKind.Layers;

        if (previous.CameraKey != current.CameraKey)
            kind |= SceneInvalidationKind.Camera;

        return kind;
    }

    public static bool RequiresGeometryBuild(SceneInvalidationKind kind) =>
        (kind & (SceneInvalidationKind.Geometry | SceneInvalidationKind.MeshDetail)) != 0;

    /// <summary>
    /// Classifies a single UI/VM property change into its minimal invalidation category.
    /// Acquisition progress, random seeds, MCA tally parameters and resolution coefficients return None.
    /// </summary>
    public static SceneInvalidationKind ClassifyPropertyName(
        string? propertyName,
        bool isFromColorSettings = false,
        bool isFromCustomObject = false,
        bool isCustomObjectEnabled = true)
    {
        if (isFromColorSettings)
            return SceneInvalidationKind.Appearance;

        if (isFromCustomObject)
        {
            if (string.IsNullOrEmpty(propertyName))
                return isCustomObjectEnabled ? SceneInvalidationKind.Geometry | SceneInvalidationKind.Appearance : SceneInvalidationKind.Appearance;
            if (EnvironmentCustomObject.IsCosmeticPropertyName(propertyName) || propertyName == nameof(EnvironmentCustomObject.SafeColorHex))
                return SceneInvalidationKind.Appearance;
            if (propertyName == nameof(EnvironmentCustomObject.IsEnabled))
                return SceneInvalidationKind.Geometry;
            return isCustomObjectEnabled ? SceneInvalidationKind.Geometry : SceneInvalidationKind.None;
        }

        if (string.IsNullOrWhiteSpace(propertyName))
            return SceneInvalidationKind.None;

        return propertyName switch
        {
            // Explicitly non-visual acquisition, seed, MCA, resolution & status properties
            "Seed" or "TotalEvents" or "Threads" or "Channels" or "MaxEnergyKeV" or
            "ProgressValue" or "StatusText" or "IsRunning" or "IsContinuousAcquiring" or
            "IsTracingTrajectories" or "IsEngineInitializing" or "ElapsedSeconds" or
            "CoeffA" or "CoeffB" or "CoeffC" or "ResolutionMinKeV" or "ResolutionMaxKeV" or
            "BatchIncrementUsesTime" or "RequestedBatchTime" or "EffectiveEmissionRate" or
            "RoiBackgroundWidthChannels" or "ActivityKBq" or "CoolingTimeMinutes" or "LiveTimeSeconds" =>
                SceneInvalidationKind.None,

            // Appearance-only properties
            "ColorSettings" or "AppearanceMode" or "SelectedAppearanceModeIndex" or "SourceSummaryBadge" =>
                SceneInvalidationKind.Appearance,

            // Selection-only properties
            "SelectedTrajectoryEvent" or "SelectedTrack" or "SelectedCustomObject" or "SelectedPart" =>
                SceneInvalidationKind.Selection,

            // Layer & visibility filter properties
            "ShowGammas" or "ShowElectrons" or "ShowPositrons" or "ShowAlphas" or
            "ShowHits" or "ShowSourcePoints" or "FilterInteractingOnly" or
            "ShowShieldEnclosure" or "ShowCustomEnvironmentObjects" =>
                SceneInvalidationKind.Layers,

            // Event data changes
            "RawTrajectories" or "Trajectories" =>
                SceneInvalidationKind.Events,

            // Camera-only properties
            "IsOrthographic" or "CameraDistance" or "ZoomFactor" =>
                SceneInvalidationKind.Camera,

            // Geometry / material / placement / atmosphere changes
            var p when p.StartsWith("Detector", StringComparison.Ordinal) ||
                       p.StartsWith("Coaxial", StringComparison.Ordinal) ||
                       p.StartsWith("Well", StringComparison.Ordinal) ||
                       p.StartsWith("Source", StringComparison.Ordinal) ||
                       p.StartsWith("Vial", StringComparison.Ordinal) ||
                       p.StartsWith("Marinelli", StringComparison.Ordinal) ||
                       p.StartsWith("Matrix", StringComparison.Ordinal) ||
                       p.StartsWith("Encapsulation", StringComparison.Ordinal) ||
                       p.StartsWith("Environment", StringComparison.Ordinal) ||
                       p is "Topology" or "CrystalShape" or "WidthMm" or "HeightMm" or "ThicknessMm" or
                            "FrontDeadLayerMm" or "SideDeadLayerMm" or "RearDeadLayerMm" or
                            "ReflectorThicknessMm" or "CasingThicknessMm" or "WindowThicknessMm" or "WindowMaterial" or
                            "LightGuideThicknessMm" or "OpticalWindowThicknessMm" or "OpticalWindowMaterial" or
                            "EnablePmtBackscatter" or "PmtLengthMm" or "PmtDensityGcm3" or
                            "StandoffDistanceMm" or "ContainerWallMm" or "ContainerWallMaterial" or
                            "ShieldEnclosureMode" or "SurroundingsMode" or "SelectedAtmosphereIndex" or
                            "IsVacuumAtmosphere" or "IsGradedShieldEnabled" or "CustomMaterials" =>
                SceneInvalidationKind.Geometry,

            _ => SceneInvalidationKind.None
        };
    }
}

/// <summary>
/// Thread-safe invalidation coalescer that merges bursts of notifications, deduplicates unchanged
/// key snapshots (preventing redundant geometry rebuilds), and tracks telemetry counters.
/// </summary>
public sealed class SceneInvalidationCoalescer
{
    private readonly object _sync = new();
    private ViewportRenderKeys? _committedKeys;
    private ViewportRenderKeys? _pendingKeys;
    private SceneInvalidationKind _pendingKinds;
    private int _pendingRawCount;
    private int _pendingSuppressedCount;

    private int _geometryBuildTriggers;
    private int _meshDetailTriggers;
    private int _eventUpdateTriggers;
    private int _selectionOnlyTriggers;
    private int _appearanceOnlyTriggers;
    private int _layerOnlyTriggers;
    private int _cameraOnlyTriggers;
    private int _duplicatesCoalesced;

    public SceneInvalidationKind NotifyKeys(ViewportRenderKeys nextKeys)
    {
        ArgumentNullException.ThrowIfNull(nextKeys);
        lock (_sync)
        {
            var baseline = _pendingKeys ?? _committedKeys;
            var delta = SceneChangeClassifier.Classify(baseline, nextKeys);
            _pendingRawCount++;

            if (delta == SceneInvalidationKind.None)
            {
                _pendingSuppressedCount++;
                _duplicatesCoalesced++;
                return SceneInvalidationKind.None;
            }

            _pendingKinds |= delta;
            _pendingKeys = nextKeys;
            return delta;
        }
    }

    public SceneInvalidationBatch Flush()
    {
        lock (_sync)
        {
            if (_pendingKinds == SceneInvalidationKind.None)
            {
                var empty = new SceneInvalidationBatch(
                    SceneInvalidationKind.None,
                    _pendingRawCount,
                    _pendingSuppressedCount,
                    _committedKeys);
                _pendingRawCount = 0;
                _pendingSuppressedCount = 0;
                return empty;
            }

            // Re-evaluate against committed keys so A -> B -> A within one coalescing window cancels cleanly.
            var effective = _pendingKeys is not null
                ? SceneChangeClassifier.Classify(_committedKeys, _pendingKeys)
                : _pendingKinds;

            if (_pendingKeys is not null)
                _committedKeys = _pendingKeys;

            if (effective == SceneInvalidationKind.None)
            {
                _duplicatesCoalesced++;
            }
            else
            {
                if ((effective & SceneInvalidationKind.Geometry) != 0) _geometryBuildTriggers++;
                else if ((effective & SceneInvalidationKind.MeshDetail) != 0) _meshDetailTriggers++;
                if ((effective & SceneInvalidationKind.Events) != 0) _eventUpdateTriggers++;
                if (effective == SceneInvalidationKind.Selection) _selectionOnlyTriggers++;
                else if (effective == SceneInvalidationKind.Appearance) _appearanceOnlyTriggers++;
                else if (effective == SceneInvalidationKind.Layers) _layerOnlyTriggers++;
                else if (effective == SceneInvalidationKind.Camera) _cameraOnlyTriggers++;
            }

            var batch = new SceneInvalidationBatch(
                effective,
                _pendingRawCount,
                _pendingSuppressedCount,
                _committedKeys);

            _pendingKinds = SceneInvalidationKind.None;
            _pendingKeys = null;
            _pendingRawCount = 0;
            _pendingSuppressedCount = 0;
            return batch;
        }
    }

    public InvalidationTelemetry GetTelemetry()
    {
        lock (_sync)
        {
            return new InvalidationTelemetry(
                _geometryBuildTriggers,
                _meshDetailTriggers,
                _eventUpdateTriggers,
                _selectionOnlyTriggers,
                _appearanceOnlyTriggers,
                _layerOnlyTriggers,
                _cameraOnlyTriggers,
                _duplicatesCoalesced);
        }
    }
}
