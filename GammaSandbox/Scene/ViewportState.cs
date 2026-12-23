using System;
using System.Collections.Immutable;
using System.Linq;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

public enum ViewportKind
{
    View3D,
    Schematic2D
}

/// <summary>
/// Identifies one of the four independent viewport hosts (Main 3D, Main 2D, Setup Draft 3D, Setup Draft 2D).
/// </summary>
public readonly record struct ViewportHostId(SceneScopeId Scope, ViewportKind Kind, string Name)
{
    public static ViewportHostId Main3D(SceneScopeId scope) => new(scope, ViewportKind.View3D, "EventDisplay3D");
    public static ViewportHostId Main2D(SceneScopeId scope) => new(scope, ViewportKind.Schematic2D, "DetectorSchematic");
    public static ViewportHostId SetupDraft3D(SceneScopeId scope) => new(scope, ViewportKind.View3D, "Dialog3DPreview");
    public static ViewportHostId SetupDraft2D(SceneScopeId scope) => new(scope, ViewportKind.Schematic2D, "DialogSchematicPreview");
}

[Flags]
public enum SchematicLayerFlags
{
    None = 0,
    Dimensions = 1,
    Labels = 2,
    Materials = 4,
    Grid = 8,
    Environment = 16,
    All = Dimensions | Labels | Materials | Grid | Environment
}

public enum SectionFrameMode
{
    DetectorSchematic,
    WorldSection
}

public sealed record SectionPlaneSpec(
    SectionFrameMode Mode,
    Vec3D OriginMm,
    Vec3D Normal,
    Vec3D AxisU,
    Vec3D AxisV,
    double SignedOffsetMm)
{
    public static SectionPlaneSpec DefaultDetectorXZ { get; } = new(
        Mode: SectionFrameMode.DetectorSchematic,
        OriginMm: Vec3D.Zero,
        Normal: Vec3D.UnitY,
        AxisU: Vec3D.UnitX,
        AxisV: Vec3D.UnitZ,
        SignedOffsetMm: 0.0);
}

public readonly record struct CameraCacheKey(string Value);
public readonly record struct SelectionCacheKey(string Value);
public readonly record struct AppearanceCacheKey(string Value);
public readonly record struct LayerCacheKey(string Value);

public sealed record Camera3DState(
    float YawRad,
    float PitchRad,
    float DistanceMm,
    Vec3D PanOffsetMm,
    bool IsOrthographic,
    double ViewportWidthDip,
    double ViewportHeightDip,
    double FramebufferScale)
{
    public static Camera3DState Default { get; } = new(
        YawRad: (float)(45.0 * Math.PI / 180.0),
        PitchRad: (float)(28.0 * Math.PI / 180.0),
        DistanceMm: 320.0f,
        PanOffsetMm: Vec3D.Zero,
        IsOrthographic: false,
        ViewportWidthDip: 1200.0,
        ViewportHeightDip: 760.0,
        FramebufferScale: 1.0);

    public CameraCacheKey ComputeKey()
    {
        using var w = new CanonicalByteWriter("CAMERA_3D", SceneContractVersions.SceneContractVersion);
        w.WriteSingle(YawRad, nameof(YawRad));
        w.WriteSingle(PitchRad, nameof(PitchRad));
        w.WriteSingle(DistanceMm, nameof(DistanceMm));
        w.WriteVec3D(PanOffsetMm, nameof(PanOffsetMm));
        w.WriteBool(IsOrthographic);
        w.WriteDouble(ViewportWidthDip, nameof(ViewportWidthDip));
        w.WriteDouble(ViewportHeightDip, nameof(ViewportHeightDip));
        w.WriteDouble(FramebufferScale, nameof(FramebufferScale));
        return new CameraCacheKey(w.ComputeSha256Hex());
    }
}

public sealed record Camera2DState(
    double PanXDip,
    double PanYDip,
    double ZoomFactor,
    double ViewportWidthDip,
    double ViewportHeightDip,
    double FramebufferScale,
    SectionPlaneSpec SectionPlane)
{
    public static Camera2DState Default { get; } = new(
        PanXDip: 0.0,
        PanYDip: 0.0,
        ZoomFactor: 1.0,
        ViewportWidthDip: 1200.0,
        ViewportHeightDip: 760.0,
        FramebufferScale: 1.0,
        SectionPlane: SectionPlaneSpec.DefaultDetectorXZ);

    public CameraCacheKey ComputeKey()
    {
        using var w = new CanonicalByteWriter("CAMERA_2D", SceneContractVersions.SceneContractVersion);
        w.WriteDouble(PanXDip, nameof(PanXDip));
        w.WriteDouble(PanYDip, nameof(PanYDip));
        w.WriteDouble(ZoomFactor, nameof(ZoomFactor));
        w.WriteDouble(ViewportWidthDip, nameof(ViewportWidthDip));
        w.WriteDouble(ViewportHeightDip, nameof(ViewportHeightDip));
        w.WriteDouble(FramebufferScale, nameof(FramebufferScale));
        w.WriteInt32((int)SectionPlane.Mode);
        w.WriteVec3D(SectionPlane.OriginMm, nameof(SectionPlane.OriginMm));
        w.WriteVec3D(SectionPlane.Normal, nameof(SectionPlane.Normal));
        w.WriteVec3D(SectionPlane.AxisU, nameof(SectionPlane.AxisU));
        w.WriteVec3D(SectionPlane.AxisV, nameof(SectionPlane.AxisV));
        w.WriteDouble(SectionPlane.SignedOffsetMm, nameof(SectionPlane.SignedOffsetMm));
        return new CameraCacheKey(w.ComputeSha256Hex());
    }
}

public sealed record ViewportSelectionState(
    string? SelectedPartKey,
    string? SelectedCustomObjectId,
    EventSelectionKey? SelectedEvent,
    ImmutableHashSet<string> HiddenCustomObjectIds)
{
    public static ViewportSelectionState Empty { get; } = new(
        SelectedPartKey: null,
        SelectedCustomObjectId: null,
        SelectedEvent: null,
        HiddenCustomObjectIds: ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase));

    public bool IsCustomObjectHidden(string? objectId) =>
        !string.IsNullOrWhiteSpace(objectId) && HiddenCustomObjectIds.Contains(objectId);

    public SelectionCacheKey ComputeKey()
    {
        using var w = new CanonicalByteWriter("SELECTION", SceneContractVersions.SceneContractVersion);
        w.WriteString(SelectedPartKey?.Trim());
        w.WriteString(SelectedCustomObjectId?.Trim());
        w.WriteBool(SelectedEvent is not null);
        if (SelectedEvent is { } ev)
        {
            w.WriteBool(ev.IsAllEvents);
            w.WriteString(ev.BatchId);
            w.WriteBool(ev.DisplayEventId.HasValue);
            if (ev.DisplayEventId.HasValue) w.WriteInt64(ev.DisplayEventId.Value);
            w.WriteBool(ev.NativeEventId.HasValue);
            if (ev.NativeEventId.HasValue) w.WriteInt64(ev.NativeEventId.Value);
            w.WriteBool(ev.SelectedTrackId.HasValue);
            if (ev.SelectedTrackId.HasValue) w.WriteInt32(ev.SelectedTrackId.Value);
        }
        var hiddenSorted = HiddenCustomObjectIds
            .Select(id => id.Trim().ToUpperInvariant())
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        w.WriteInt32(hiddenSorted.Length);
        foreach (string id in hiddenSorted)
            w.WriteString(id);

        return new SelectionCacheKey(w.ComputeSha256Hex());
    }
}

/// <summary>
/// Immutable snapshot of viewport palette, line widths and custom-object cosmetic metadata.
/// Changing any field alters AppearanceCacheKey only, never GeometryRequestDigest.
/// </summary>
public sealed record ViewportAppearanceState(
    DisplayThemePreset ThemePreset,
    bool IsMonochrome,
    bool UsesNeutralGeometry,
    byte CrystalFillOpacity,
    double CrystalOutlineThickness,
    string BackgroundColorHex,
    string GridFloorColorHex,
    string CrystalColorHex,
    string HousingColorHex,
    string CryostatColorHex,
    string ShieldLeadColorHex,
    string ShieldCopperColorHex,
    string ShieldTinColorHex,
    string SourceContainerColorHex,
    string SourceActiveColorHex,
    string WellCavityColorHex,
    string GammaTrackColorHex,
    string ElectronTrackColorHex,
    string PositronTrackColorHex,
    string AlphaTrackColorHex,
    string HitMarkerColorHex,
    string SourcePointColorHex,
    double GammaTrackThickness,
    double ElectronTrackThickness,
    double PositronTrackThickness,
    double AlphaTrackThickness,
    string SourceDisplayLabel,
    ImmutableDictionary<string, string> CustomObjectColorHexById,
    ImmutableDictionary<string, string> CustomObjectDisplayNameById)
{
    public AppearanceCacheKey ComputeKey()
    {
        using var w = new CanonicalByteWriter("APPEARANCE", SceneContractVersions.SceneContractVersion);
        w.WriteInt32((int)ThemePreset);
        w.WriteBool(IsMonochrome);
        w.WriteBool(UsesNeutralGeometry);
        w.WriteByte(CrystalFillOpacity);
        w.WriteDouble(CrystalOutlineThickness, nameof(CrystalOutlineThickness));
        w.WriteString(BackgroundColorHex);
        w.WriteString(GridFloorColorHex);
        w.WriteString(CrystalColorHex);
        w.WriteString(HousingColorHex);
        w.WriteString(CryostatColorHex);
        w.WriteString(ShieldLeadColorHex);
        w.WriteString(ShieldCopperColorHex);
        w.WriteString(ShieldTinColorHex);
        w.WriteString(SourceContainerColorHex);
        w.WriteString(SourceActiveColorHex);
        w.WriteString(WellCavityColorHex);
        w.WriteString(GammaTrackColorHex);
        w.WriteString(ElectronTrackColorHex);
        w.WriteString(PositronTrackColorHex);
        w.WriteString(AlphaTrackColorHex);
        w.WriteString(HitMarkerColorHex);
        w.WriteString(SourcePointColorHex);
        w.WriteDouble(GammaTrackThickness, nameof(GammaTrackThickness));
        w.WriteDouble(ElectronTrackThickness, nameof(ElectronTrackThickness));
        w.WriteDouble(PositronTrackThickness, nameof(PositronTrackThickness));
        w.WriteDouble(AlphaTrackThickness, nameof(AlphaTrackThickness));
        w.WriteString(SourceDisplayLabel);

        var colorKeys = CustomObjectColorHexById.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        w.WriteInt32(colorKeys.Length);
        foreach (var k in colorKeys)
        {
            w.WriteString(k);
            w.WriteString(CustomObjectColorHexById[k]);
        }

        var nameKeys = CustomObjectDisplayNameById.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray();
        w.WriteInt32(nameKeys.Length);
        foreach (var k in nameKeys)
        {
            w.WriteString(k);
            w.WriteString(CustomObjectDisplayNameById[k]);
        }

        return new AppearanceCacheKey(w.ComputeSha256Hex());
    }
}

public sealed record ViewportLayerState(
    bool ShowCrystal,
    bool ShowHousing,
    bool ShowSource,
    bool ShowGridFloor,
    bool ShowShieldEnclosure,
    bool ShowCustomEnvironmentObjects,
    bool ShowGammas,
    bool ShowElectrons,
    bool ShowPositrons,
    bool ShowAlphas,
    bool ShowHits,
    bool ShowSourcePoints,
    bool FilterInteractingOnly,
    bool IsPureGeometryPreview,
    SchematicLayerFlags SchematicLayers,
    bool ShowOverlays,
    bool CompareWithGeant4Mesh)
{
    public static ViewportLayerState DefaultMain3D { get; } = new(
        ShowCrystal: true,
        ShowHousing: true,
        ShowSource: true,
        ShowGridFloor: true,
        ShowShieldEnclosure: true,
        ShowCustomEnvironmentObjects: true,
        ShowGammas: true,
        ShowElectrons: true,
        ShowPositrons: true,
        ShowAlphas: true,
        ShowHits: true,
        ShowSourcePoints: true,
        FilterInteractingOnly: false,
        IsPureGeometryPreview: false,
        SchematicLayers: SchematicLayerFlags.All,
        ShowOverlays: true,
        CompareWithGeant4Mesh: false);

    public static ViewportLayerState DefaultSetupDraft3D { get; } = DefaultMain3D with
    {
        ShowGammas = false,
        ShowElectrons = false,
        ShowPositrons = false,
        ShowAlphas = false,
        ShowHits = false,
        ShowSourcePoints = true,
        IsPureGeometryPreview = true,
        ShowOverlays = false
    };

    public static ViewportLayerState DefaultMain2D { get; } = DefaultMain3D;

    public static ViewportLayerState DefaultSetupDraft2D { get; } = DefaultMain2D with
    {
        ShowOverlays = false
    };

    public LayerCacheKey ComputeKey()
    {
        using var w = new CanonicalByteWriter("LAYERS", SceneContractVersions.SceneContractVersion);
        w.WriteBool(ShowCrystal);
        w.WriteBool(ShowHousing);
        w.WriteBool(ShowSource);
        w.WriteBool(ShowGridFloor);
        w.WriteBool(ShowShieldEnclosure);
        w.WriteBool(ShowCustomEnvironmentObjects);
        w.WriteBool(ShowGammas);
        w.WriteBool(ShowElectrons);
        w.WriteBool(ShowPositrons);
        w.WriteBool(ShowAlphas);
        w.WriteBool(ShowHits);
        w.WriteBool(ShowSourcePoints);
        w.WriteBool(FilterInteractingOnly);
        w.WriteBool(IsPureGeometryPreview);
        w.WriteInt32((int)SchematicLayers);
        w.WriteBool(ShowOverlays);
        w.WriteBool(CompareWithGeant4Mesh);
        return new LayerCacheKey(w.ComputeSha256Hex());
    }
}

/// <summary>
/// Independent cache key bundle for one viewport frame, enabling exact invalidation classification.
/// </summary>
public sealed record ViewportRenderKeys(
    GeometryRequestDigest GeometryDigest,
    GeometryMeshCacheKey? MeshCacheKey,
    EventDataCacheKey EventDataKey,
    SelectionCacheKey SelectionKey,
    AppearanceCacheKey AppearanceKey,
    LayerCacheKey LayerKey,
    CameraCacheKey CameraKey);

/// <summary>
/// Per-viewport immutable render-frame state decoupled from physical geometry snapshots.
/// </summary>
public sealed record ViewportFrameState(
    ViewportHostId Host,
    Camera3DState? Camera3D,
    Camera2DState? Camera2D,
    ViewportSelectionState Selection,
    ViewportAppearanceState Appearance,
    ViewportLayerState Layers)
{
    public CameraCacheKey ComputeCameraKey() =>
        Host.Kind == ViewportKind.View3D
            ? (Camera3D ?? Camera3DState.Default).ComputeKey()
            : (Camera2D ?? Camera2DState.Default).ComputeKey();

    public ViewportRenderKeys ComputeKeys(
        GeometryRequestDigest geometryDigest,
        GeometryMeshCacheKey? meshCacheKey,
        EventDataCacheKey eventDataKey) => new(
        GeometryDigest: geometryDigest,
        MeshCacheKey: meshCacheKey,
        EventDataKey: eventDataKey,
        SelectionKey: Selection.ComputeKey(),
        AppearanceKey: Appearance.ComputeKey(),
        LayerKey: Layers.ComputeKey(),
        CameraKey: ComputeCameraKey());
}
