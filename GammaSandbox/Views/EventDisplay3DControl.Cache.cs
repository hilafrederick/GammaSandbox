using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using SkiaSharp;

namespace GammaSandbox.Views;

public partial class EventDisplay3DControl
{
    private readonly record struct PenKey(uint Argb, double Thickness, bool Dashed);
    private readonly record struct TextCacheKey(string Text, double FontSize, uint Argb, bool Bold);
    private readonly record struct TrigSample(float Cos, float Sin, float CosMid, float SinMid);

    private static readonly Typeface s_hudTypefaceRegular =
        new("Segoe UI, -apple-system, Roboto, sans-serif", FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface s_hudTypefaceBold =
        new("Segoe UI, -apple-system, Roboto, sans-serif", FontStyle.Normal, FontWeight.SemiBold);

    private static readonly object s_trigLock = new();
    private static readonly Dictionary<int, TrigSample[]> s_trigTables = new();

    private readonly Dictionary<uint, SolidColorBrush> _brushCache = new();
    private readonly Dictionary<PenKey, Pen> _penCache = new();
    private readonly Dictionary<TextCacheKey, FormattedText> _textCache = new();

    private readonly object _renderOpLock = new();
    private readonly List<RenderFacet> _backFacets = new(256);
    private readonly List<RenderFacet> _frontFacets = new(256);
    private readonly List<Point> _polyScreenBuffer = new(512);
    private readonly Dictionary<long, (Point ScreenPt, double EdepKeV)> _hitCellsScratch = new(256);
    private readonly HashSet<long> _sourceCellsScratch = new(64);

    private SKPath? _skFacetPath;
    private SKPath? _skTrackPath;
    private SKPaint? _skFillPaint;
    private SKPaint? _skAuxStrokePaint;
    private readonly Dictionary<PenKey, SKPaint> _skPenCache = new();
    private readonly SKPoint[] _skPoly3 = new SKPoint[3];
    private readonly SKPoint[] _skPoly4 = new SKPoint[4];
    private readonly Dictionary<int, SKPoint[]> _skPolyByLen = new();

    private CachedStaticScene? _cachedScene;
    private CachedTrajectoryScene? _cachedTrajectories;
    private bool _geometryDirty = true;
    private bool _trajectoriesDirty = true;

    private static TrigSample[] GetTrigTable(int segments)
    {
        lock (s_trigLock)
        {
            if (s_trigTables.TryGetValue(segments, out var existing))
                return existing;

            var table = new TrigSample[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                double a1 = (2.0 * Math.PI * i) / segments;
                double a2 = (2.0 * Math.PI * (i + 1)) / segments;
                double aMid = (a1 + a2) * 0.5;
                table[i] = new TrigSample(
                    (float)Math.Cos(a1),
                    (float)Math.Sin(a1),
                    (float)Math.Cos(aMid),
                    (float)Math.Sin(aMid));
            }
            s_trigTables[segments] = table;
            return table;
        }
    }

    private static uint ColorToKey(Color c) =>
        ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    private SolidColorBrush GetCachedBrush(Color color)
    {
        uint key = ColorToKey(color);
        if (_brushCache.TryGetValue(key, out var cached))
            return cached;
        if (_brushCache.Count >= 2048)
            _brushCache.Clear();
        var brush = new SolidColorBrush(color);
        _brushCache[key] = brush;
        return brush;
    }

    private Pen GetCachedPen(Color color, double thickness, bool dashed = false)
    {
        var key = new PenKey(ColorToKey(color), thickness, dashed);
        if (_penCache.TryGetValue(key, out var cached))
            return cached;
        if (_penCache.Count >= 512)
            _penCache.Clear();
        var pen = dashed
            ? new Pen(GetCachedBrush(color), thickness, dashStyle: DashStyle.Dash)
            : new Pen(GetCachedBrush(color), thickness);
        _penCache[key] = pen;
        return pen;
    }

    private Pen GetCachedPen(PenKey key)
    {
        if (_penCache.TryGetValue(key, out var cached))
            return cached;
        var color = Color.FromArgb(
            (byte)(key.Argb >> 24),
            (byte)(key.Argb >> 16),
            (byte)(key.Argb >> 8),
            (byte)key.Argb);
        return GetCachedPen(color, key.Thickness, key.Dashed);
    }

    private PenKey MakePalettePenKey(MainViewModel? vm, Color color, double thickness, bool dashed = false)
    {
        var resolved = vm?.ColorSettings.RenderGeometryColor(color) ?? color;
        return new PenKey(ColorToKey(resolved), thickness, dashed);
    }

    private PenKey MakeParticlePenKey(MainViewModel? vm, Color color, double thickness, bool dashed = false)
    {
        var resolved = vm?.ColorSettings.RenderColor(color) ?? color;
        return new PenKey(ColorToKey(resolved), thickness, dashed);
    }

    private struct RenderFacet
    {
        public Point P0, P1, P2, P3;
        public int PolyStart;
        public int PolyCount;
        public float Depth;
        public uint FillArgb;
        public PenKey? EdgePenKey;
        public byte PointCount;
    }

    private sealed class RenderFacetDepthComparer : IComparer<RenderFacet>
    {
        public static readonly RenderFacetDepthComparer Instance = new();
        public int Compare(RenderFacet a, RenderFacet b) => b.Depth.CompareTo(a.Depth);
    }

    private struct CachedWorldFacet
    {
        public Vector3 V0, V1, V2, V3;
        public int PolyStart;
        public int PolyCount;
        public Vector3 Centroid;
        public Vector3 Normal;
        public Color BaseColor;
        public PenKey? EdgePenKey;
        public float FrontAmbient;
        public float FrontDiffuse;
        public float BackAmbient;
        public float BackDiffuse;
        public byte PointCount;
        public bool FlipBackNormalForLight;
    }

    private readonly record struct CachedWorldSegment(Vector3 A, Vector3 B, PenKey Pen, byte Section);

    private readonly record struct CachedDynamicCylinderContour(
        float Radius,
        float ZBottom,
        float ZTop,
        PenKey Pen,
        Matrix4x4 Transform,
        Matrix4x4 InvTransform,
        bool HasTransform,
        byte Section);

    private readonly record struct CachedDynamicConicalContour(
        float ROutBot,
        float ROutTop,
        float ZBot,
        float ZTop,
        PenKey Pen,
        Matrix4x4 Transform,
        Matrix4x4 InvTransform,
        byte Section);

    private readonly record struct CachedCountingWall(
        int FacetStart,
        int FacetCount,
        float Threshold,
        sbyte Axis,
        sbyte Sign);

    private readonly record struct CustomObjSnapshot(
        bool IsEnabled,
        string Shape,
        string MaterialId,
        string ColorHex,
        string OpenEnds,
        double XMm, double YMm, double ZMm,
        double RotXDeg, double RotYDeg, double RotZDeg,
        double RadiusMm, double InnerRadiusMm, double OuterRadiusMm, double HeightMm,
        double InnerRadiusBottomMm, double OuterRadiusBottomMm,
        double InnerRadiusTopMm, double OuterRadiusTopMm,
        double SizeXMm, double SizeYMm, double SizeZMm,
        double OuterSizeXMm, double OuterSizeYMm, double OuterSizeZMm,
        double WallThicknessMm, double StartPhiDeg, double DeltaPhiDeg)
    {
        public static CustomObjSnapshot From(EnvironmentCustomObject o) => new(
            o.IsEnabled, o.Shape, o.MaterialId, o.ColorHex, o.OpenEnds,
            o.XMm, o.YMm, o.ZMm, o.RotXDeg, o.RotYDeg, o.RotZDeg,
            o.RadiusMm, o.InnerRadiusMm, o.OuterRadiusMm, o.HeightMm,
            o.InnerRadiusBottomMm, o.OuterRadiusBottomMm,
            o.InnerRadiusTopMm, o.OuterRadiusTopMm,
            o.SizeXMm, o.SizeYMm, o.SizeZMm,
            o.OuterSizeXMm, o.OuterSizeYMm, o.OuterSizeZMm,
            o.WallThicknessMm, o.StartPhiDeg, o.DeltaPhiDeg);
    }

    private sealed class CachedStaticScene
    {
        public MainViewModel? ViewModelRef;
        public bool ShowCrystal;
        public bool ShowHousing;
        public bool ShowSource;
        public bool ShowShieldControl;
        public bool ShowShieldVm;
        public bool ShowCustomEnvironmentObjects;

        public string PresetId = string.Empty;
        public string Topology = string.Empty;
        public string CrystalShape = string.Empty;
        public bool IsRectangular;
        public bool UsesIndependentGeometry;
        public bool UsesExpandedCoaxial;
        public bool IsScintillator;
        public bool IsWellType;
        public bool IsCoaxial;
        public double CrystalBoundingRadiusMm;
        public double CrystalAxialLengthMm;
        public double DetectorRadiusMm;
        public double DetectorLengthMm;
        public double WidthMm;
        public double HeightMm;
        public double ThicknessMm;
        public double ReflectorThicknessMm;
        public double CasingThicknessMm;
        public double WindowThicknessMm;
        public string WindowMaterial = string.Empty;
        public double LightGuideThicknessMm;
        public string OpticalWindowMaterial = string.Empty;
        public bool EnablePmtBackscatter;
        public double PmtLengthMm;
        public double WellRadiusMm;
        public double WellDepthMm;
        public double WellLinerThicknessMm;
        public double CoaxialCoreRadiusMm;
        public double CoaxialCoreDepthMm;
        public double CoaxialBulletRadiusMm;
        public double CoaxialBoreTipRadiusMm;
        public double CoaxialContactPinRadiusMm;
        public double CoaxialContactPinLengthMm;
        public double CoaxialOuterDeadLayerMm;
        public double CoaxialInnerDeadLayerMm;
        public double CoaxialCopperCupThicknessMm;
        public double CoaxialCopperCupLengthMm;
        public double CoaxialCopperCupBottomMm;
        public double SideDeadLayerMm;
        public double FrontDeadLayerMm;
        public double RearDeadLayerMm;
        public double DetectorXMm;
        public double DetectorYMm;
        public double DetectorZMm;
        public double DetectorTiltThetaDeg;
        public double DetectorAzimuthPhiDeg;

        public string SourceGeometry = string.Empty;
        public bool SourceInWell;
        public double StandoffDistanceMm;
        public double SourceDiskRadiusMm;
        public double SourceXMm;
        public double SourceYMm;
        public double SourceZMm;
        public double SourceTiltThetaDeg;
        public double SourceAzimuthPhiDeg;
        public double VialOuterRadiusMm;
        public double VialHeightMm;
        public double ContainerWallMm;
        public double MatrixFillHeightMm;
        public double MarinelliAnnularGapMm;
        public double MarinelliWellDepthMm;
        public double MarinelliOuterRadiusMm;
        public double MarinelliTotalHeightMm;
        public bool EncapsulationEnabled;
        public bool EncapsulationInverted;
        public bool IsCompositeFoilSource;
        public double EncapsulationBodyDiameterMm;
        public double EncapsulationBodyThicknessMm;
        public double EncapsulationWellDiameterMm;
        public double EncapsulationActiveDiameterMm;
        public double EncapsulationActiveThicknessMm;
        public double EncapsulationWindowThicknessMm;
        public double EncapsulationBackingThicknessMm;

        public bool IsShieldEnclosure;
        public bool IsCountingRoom;
        public EnvironmentGeometryBounds EnvGeometryBounds;

        public DisplayThemePreset ColorPreset;
        public bool ColorMonochrome;
        public bool ColorNeutralGeometry;
        public byte CrystalFillOpacity;
        public double CrystalOutlineThickness;
        public string BackgroundColorHex = string.Empty;
        public string CrystalColorHex = string.Empty;
        public string HousingColorHex = string.Empty;
        public string CryostatColorHex = string.Empty;
        public string ShieldLeadColorHex = string.Empty;
        public string ShieldCopperColorHex = string.Empty;
        public string ShieldTinColorHex = string.Empty;
        public string SourceContainerColorHex = string.Empty;
        public string SourceActiveColorHex = string.Empty;
        public string WellCavityColorHex = string.Empty;

        public readonly List<CustomObjSnapshot> CustomObjects = new();

        public Environment3DBounds EnvBounds;
        public float EffectiveSceneRadiusMm;
        public float ZCenter;
        public float GridFloorZ;
        public bool HasDiskCenter;
        public Vector3 DiskCenterWorld;
        public Color DiskCenterColor;

        public readonly List<CachedWorldFacet> WorldFacets = new(256);
        public readonly List<Vector3> PolyVerts = new(512);
        public readonly List<CachedWorldFacet> WallFacets = new(24);
        public readonly List<CachedCountingWall> CountingWalls = new(4);
        public readonly List<CachedWorldSegment> WireSegments = new(512);
        public readonly List<CachedDynamicCylinderContour> DynamicCylinders = new(16);
        public readonly List<CachedDynamicConicalContour> DynamicCones = new(8);

        public void ClearOutputs()
        {
            WorldFacets.Clear();
            PolyVerts.Clear();
            WallFacets.Clear();
            CountingWalls.Clear();
            WireSegments.Clear();
            DynamicCylinders.Clear();
            DynamicCones.Clear();
            HasDiskCenter = false;
        }

        public bool Matches(
            MainViewModel? vm,
            bool showCrystal,
            bool showHousing,
            bool showSource,
            bool showShieldControl,
            bool showCustomObjects)
        {
            if (!ReferenceEquals(ViewModelRef, vm) ||
                ShowCrystal != showCrystal ||
                ShowHousing != showHousing ||
                ShowSource != showSource ||
                ShowShieldControl != showShieldControl ||
                ShowCustomEnvironmentObjects != showCustomObjects)
                return false;

            if (vm == null) return true;
            if (ShowShieldVm != vm.ShowShieldEnclosure) return false;

            if (PresetId != vm.SelectedDetectorPresetId ||
                Topology != vm.Topology ||
                CrystalShape != vm.CrystalShape ||
                IsRectangular != vm.IsRectangular ||
                UsesIndependentGeometry != vm.UsesIndependentGeometry ||
                UsesExpandedCoaxial != vm.UsesExpandedCoaxial ||
                IsScintillator != vm.IsScintillator ||
                IsWellType != vm.IsWellType ||
                IsCoaxial != vm.IsCoaxial ||
                CrystalBoundingRadiusMm != vm.CrystalBoundingRadiusMm ||
                CrystalAxialLengthMm != vm.CrystalAxialLengthMm ||
                DetectorRadiusMm != vm.DetectorRadiusMm ||
                DetectorLengthMm != vm.DetectorLengthMm ||
                WidthMm != vm.WidthMm ||
                HeightMm != vm.HeightMm ||
                ThicknessMm != vm.ThicknessMm ||
                ReflectorThicknessMm != vm.ReflectorThicknessMm ||
                CasingThicknessMm != vm.CasingThicknessMm ||
                WindowThicknessMm != vm.WindowThicknessMm ||
                WindowMaterial != vm.WindowMaterial ||
                LightGuideThicknessMm != vm.OpticalWindowThicknessMm ||
                OpticalWindowMaterial != vm.OpticalWindowMaterial ||
                EnablePmtBackscatter != vm.EnablePmtBackscatter ||
                PmtLengthMm != vm.PmtLengthMm ||
                WellRadiusMm != vm.WellRadiusMm ||
                WellDepthMm != vm.WellDepthMm ||
                WellLinerThicknessMm != vm.WellLinerThicknessMm ||
                CoaxialCoreRadiusMm != vm.CoaxialCoreRadiusMm ||
                CoaxialCoreDepthMm != vm.CoaxialCoreDepthMm ||
                CoaxialBulletRadiusMm != vm.CoaxialBulletRadiusMm ||
                CoaxialBoreTipRadiusMm != vm.CoaxialBoreTipRadiusMm ||
                CoaxialContactPinRadiusMm != vm.CoaxialContactPinRadiusMm ||
                CoaxialContactPinLengthMm != vm.CoaxialContactPinLengthMm ||
                CoaxialOuterDeadLayerMm != vm.CoaxialOuterDeadLayerMm ||
                CoaxialInnerDeadLayerMm != vm.CoaxialInnerDeadLayerMm ||
                CoaxialCopperCupThicknessMm != vm.CoaxialCopperCupThicknessMm ||
                CoaxialCopperCupLengthMm != vm.CoaxialCopperCupLengthMm ||
                CoaxialCopperCupBottomMm != vm.CoaxialCopperCupBottomMm ||
                SideDeadLayerMm != vm.SideDeadLayerMm ||
                FrontDeadLayerMm != vm.FrontDeadLayerMm ||
                RearDeadLayerMm != vm.RearDeadLayerMm ||
                DetectorXMm != vm.DetectorXMm ||
                DetectorYMm != vm.DetectorYMm ||
                DetectorZMm != vm.DetectorZMm ||
                DetectorTiltThetaDeg != vm.DetectorTiltThetaDeg ||
                DetectorAzimuthPhiDeg != vm.DetectorAzimuthPhiDeg)
                return false;

            if (SourceGeometry != vm.SourceGeometry ||
                SourceInWell != vm.SourceInWell ||
                StandoffDistanceMm != vm.StandoffDistanceMm ||
                SourceDiskRadiusMm != vm.SourceDiskRadiusMm ||
                SourceXMm != vm.SourceXMm ||
                SourceYMm != vm.SourceYMm ||
                SourceZMm != vm.SourceZMm ||
                SourceTiltThetaDeg != vm.SourceTiltThetaDeg ||
                SourceAzimuthPhiDeg != vm.SourceAzimuthPhiDeg ||
                VialOuterRadiusMm != vm.VialOuterRadiusMm ||
                VialHeightMm != vm.VialHeightMm ||
                ContainerWallMm != vm.ContainerWallMm ||
                MatrixFillHeightMm != vm.MatrixFillHeightMm ||
                MarinelliAnnularGapMm != vm.MarinelliAnnularGapMm ||
                MarinelliWellDepthMm != vm.MarinelliWellDepthMm ||
                MarinelliOuterRadiusMm != vm.MarinelliOuterRadiusMm ||
                MarinelliTotalHeightMm != vm.MarinelliTotalHeightMm ||
                EncapsulationEnabled != vm.EncapsulationEnabled ||
                EncapsulationInverted != vm.EncapsulationInverted ||
                IsCompositeFoilSource != vm.IsCompositeFoilSource ||
                EncapsulationBodyDiameterMm != vm.EncapsulationBodyDiameterMm ||
                EncapsulationBodyThicknessMm != vm.EncapsulationBodyThicknessMm ||
                EncapsulationWellDiameterMm != vm.EncapsulationWellDiameterMm ||
                EncapsulationActiveDiameterMm != vm.EncapsulationActiveDiameterMm ||
                EncapsulationActiveThicknessMm != vm.EncapsulationActiveThicknessMm ||
                EncapsulationWindowThicknessMm != vm.EncapsulationWindowThicknessMm ||
                EncapsulationBackingThicknessMm != vm.EncapsulationBackingThicknessMm)
                return false;

            if (IsShieldEnclosure != vm.IsShieldEnclosure ||
                IsCountingRoom != vm.IsCountingRoom)
                return false;

            var cs = vm.ColorSettings;
            if (ColorPreset != cs.Preset ||
                ColorMonochrome != cs.IsMonochrome ||
                ColorNeutralGeometry != cs.UsesNeutralGeometry ||
                CrystalFillOpacity != cs.CrystalFillOpacity ||
                CrystalOutlineThickness != cs.CrystalOutlineThickness ||
                BackgroundColorHex != cs.BackgroundColorHex ||
                CrystalColorHex != cs.CrystalColorHex ||
                HousingColorHex != cs.HousingColorHex ||
                CryostatColorHex != cs.CryostatColorHex ||
                ShieldLeadColorHex != cs.ShieldLeadColorHex ||
                ShieldCopperColorHex != cs.ShieldCopperColorHex ||
                ShieldTinColorHex != cs.ShieldTinColorHex ||
                SourceContainerColorHex != cs.SourceContainerColorHex ||
                SourceActiveColorHex != cs.SourceActiveColorHex ||
                WellCavityColorHex != cs.WellCavityColorHex)
                return false;

            if (EnvGeometryBounds != vm.ComputeEnvironmentGeometryBounds())
                return false;

            var customList = vm.EnvironmentCustomObjects;
            if (CustomObjects.Count != customList.Count) return false;
            for (int i = 0; i < customList.Count; i++)
            {
                var cur = customList[i];
                if (cur == null)
                {
                    if (CustomObjects[i].IsEnabled) return false;
                    continue;
                }
                if (CustomObjects[i] != CustomObjSnapshot.From(cur))
                    return false;
            }
            return true;
        }

        public void CaptureSignature(
            MainViewModel? vm,
            bool showCrystal,
            bool showHousing,
            bool showSource,
            bool showShieldControl,
            bool showCustomObjects)
        {
            ViewModelRef = vm;
            ShowCrystal = showCrystal;
            ShowHousing = showHousing;
            ShowSource = showSource;
            ShowShieldControl = showShieldControl;
            ShowCustomEnvironmentObjects = showCustomObjects;

            if (vm == null) return;

            ShowShieldVm = vm.ShowShieldEnclosure;
            PresetId = vm.SelectedDetectorPresetId;
            Topology = vm.Topology;
            CrystalShape = vm.CrystalShape;
            IsRectangular = vm.IsRectangular;
            UsesIndependentGeometry = vm.UsesIndependentGeometry;
            UsesExpandedCoaxial = vm.UsesExpandedCoaxial;
            IsScintillator = vm.IsScintillator;
            IsWellType = vm.IsWellType;
            IsCoaxial = vm.IsCoaxial;
            CrystalBoundingRadiusMm = vm.CrystalBoundingRadiusMm;
            CrystalAxialLengthMm = vm.CrystalAxialLengthMm;
            DetectorRadiusMm = vm.DetectorRadiusMm;
            DetectorLengthMm = vm.DetectorLengthMm;
            WidthMm = vm.WidthMm;
            HeightMm = vm.HeightMm;
            ThicknessMm = vm.ThicknessMm;
            ReflectorThicknessMm = vm.ReflectorThicknessMm;
            CasingThicknessMm = vm.CasingThicknessMm;
            WindowThicknessMm = vm.WindowThicknessMm;
            WindowMaterial = vm.WindowMaterial;
            LightGuideThicknessMm = vm.OpticalWindowThicknessMm;
            OpticalWindowMaterial = vm.OpticalWindowMaterial;
            EnablePmtBackscatter = vm.EnablePmtBackscatter;
            PmtLengthMm = vm.PmtLengthMm;
            WellRadiusMm = vm.WellRadiusMm;
            WellDepthMm = vm.WellDepthMm;
            WellLinerThicknessMm = vm.WellLinerThicknessMm;
            CoaxialCoreRadiusMm = vm.CoaxialCoreRadiusMm;
            CoaxialCoreDepthMm = vm.CoaxialCoreDepthMm;
            CoaxialBulletRadiusMm = vm.CoaxialBulletRadiusMm;
            CoaxialBoreTipRadiusMm = vm.CoaxialBoreTipRadiusMm;
            CoaxialContactPinRadiusMm = vm.CoaxialContactPinRadiusMm;
            CoaxialContactPinLengthMm = vm.CoaxialContactPinLengthMm;
            CoaxialOuterDeadLayerMm = vm.CoaxialOuterDeadLayerMm;
            CoaxialInnerDeadLayerMm = vm.CoaxialInnerDeadLayerMm;
            CoaxialCopperCupThicknessMm = vm.CoaxialCopperCupThicknessMm;
            CoaxialCopperCupLengthMm = vm.CoaxialCopperCupLengthMm;
            CoaxialCopperCupBottomMm = vm.CoaxialCopperCupBottomMm;
            SideDeadLayerMm = vm.SideDeadLayerMm;
            FrontDeadLayerMm = vm.FrontDeadLayerMm;
            RearDeadLayerMm = vm.RearDeadLayerMm;
            DetectorXMm = vm.DetectorXMm;
            DetectorYMm = vm.DetectorYMm;
            DetectorZMm = vm.DetectorZMm;
            DetectorTiltThetaDeg = vm.DetectorTiltThetaDeg;
            DetectorAzimuthPhiDeg = vm.DetectorAzimuthPhiDeg;

            SourceGeometry = vm.SourceGeometry;
            SourceInWell = vm.SourceInWell;
            StandoffDistanceMm = vm.StandoffDistanceMm;
            SourceDiskRadiusMm = vm.SourceDiskRadiusMm;
            SourceXMm = vm.SourceXMm;
            SourceYMm = vm.SourceYMm;
            SourceZMm = vm.SourceZMm;
            SourceTiltThetaDeg = vm.SourceTiltThetaDeg;
            SourceAzimuthPhiDeg = vm.SourceAzimuthPhiDeg;
            VialOuterRadiusMm = vm.VialOuterRadiusMm;
            VialHeightMm = vm.VialHeightMm;
            ContainerWallMm = vm.ContainerWallMm;
            MatrixFillHeightMm = vm.MatrixFillHeightMm;
            MarinelliAnnularGapMm = vm.MarinelliAnnularGapMm;
            MarinelliWellDepthMm = vm.MarinelliWellDepthMm;
            MarinelliOuterRadiusMm = vm.MarinelliOuterRadiusMm;
            MarinelliTotalHeightMm = vm.MarinelliTotalHeightMm;
            EncapsulationEnabled = vm.EncapsulationEnabled;
            EncapsulationInverted = vm.EncapsulationInverted;
            IsCompositeFoilSource = vm.IsCompositeFoilSource;
            EncapsulationBodyDiameterMm = vm.EncapsulationBodyDiameterMm;
            EncapsulationBodyThicknessMm = vm.EncapsulationBodyThicknessMm;
            EncapsulationWellDiameterMm = vm.EncapsulationWellDiameterMm;
            EncapsulationActiveDiameterMm = vm.EncapsulationActiveDiameterMm;
            EncapsulationActiveThicknessMm = vm.EncapsulationActiveThicknessMm;
            EncapsulationWindowThicknessMm = vm.EncapsulationWindowThicknessMm;
            EncapsulationBackingThicknessMm = vm.EncapsulationBackingThicknessMm;

            IsShieldEnclosure = vm.IsShieldEnclosure;
            IsCountingRoom = vm.IsCountingRoom;
            EnvGeometryBounds = vm.ComputeEnvironmentGeometryBounds();

            var cs = vm.ColorSettings;
            ColorPreset = cs.Preset;
            ColorMonochrome = cs.IsMonochrome;
            ColorNeutralGeometry = cs.UsesNeutralGeometry;
            CrystalFillOpacity = cs.CrystalFillOpacity;
            CrystalOutlineThickness = cs.CrystalOutlineThickness;
            BackgroundColorHex = cs.BackgroundColorHex;
            CrystalColorHex = cs.CrystalColorHex;
            HousingColorHex = cs.HousingColorHex;
            CryostatColorHex = cs.CryostatColorHex;
            ShieldLeadColorHex = cs.ShieldLeadColorHex;
            ShieldCopperColorHex = cs.ShieldCopperColorHex;
            ShieldTinColorHex = cs.ShieldTinColorHex;
            SourceContainerColorHex = cs.SourceContainerColorHex;
            SourceActiveColorHex = cs.SourceActiveColorHex;
            WellCavityColorHex = cs.WellCavityColorHex;

            CustomObjects.Clear();
            foreach (var cur in vm.EnvironmentCustomObjects)
                CustomObjects.Add(cur == null ? default : CustomObjSnapshot.From(cur));
        }
    }

    private enum ParticleKind : byte
    {
        Gamma = 0,
        Electron = 1,
        Positron = 2,
        AlphaOrIon = 3
    }

    private readonly record struct CachedTrackSpan(int PointStart, int PointCount, ParticleKind Kind);
    private readonly record struct CachedHit(Vector3 Pos, float EdepKeV, ParticleKind Kind);

    private sealed class CachedTrajectoryScene
    {
        public MainViewModel? ViewModelRef;
        public int RawEventCount;
        public int DisplayedEventCount;
        public bool ShowAllTrajectories;
        public bool FilterInteractingOnly;
        public EventTrajectory? SelectedEvent;
        public EventTrajectory? FirstDisplayedEvent;
        public EventTrajectory? LastDisplayedEvent;
        public int TotalRawTracks;

        public readonly List<Vector3> PolyPoints = new(4096);
        public readonly List<CachedTrackSpan> TrackSpans = new(1024);
        public readonly List<CachedHit> Hits = new(512);
        public readonly List<Vector3> SourcePoints = new(64);

        public bool Matches(MainViewModel vm)
        {
            if (!ReferenceEquals(ViewModelRef, vm)) return false;
            int rawCount = vm.RawTrajectories.Count;
            int dispCount = vm.Trajectories.Count;
            if (RawEventCount != rawCount ||
                DisplayedEventCount != dispCount ||
                ShowAllTrajectories != vm.ShowAllTrajectories ||
                FilterInteractingOnly != vm.FilterInteractingOnly ||
                !ReferenceEquals(SelectedEvent, vm.SelectedTrajectoryEvent))
                return false;

            if (dispCount > 0)
            {
                if (!ReferenceEquals(FirstDisplayedEvent, vm.Trajectories[0]) ||
                    !ReferenceEquals(LastDisplayedEvent, vm.Trajectories[dispCount - 1]))
                    return false;
            }
            return true;
        }

        public void Rebuild(MainViewModel vm)
        {
            ViewModelRef = vm;
            RawEventCount = vm.RawTrajectories.Count;
            DisplayedEventCount = vm.Trajectories.Count;
            ShowAllTrajectories = vm.ShowAllTrajectories;
            FilterInteractingOnly = vm.FilterInteractingOnly;
            SelectedEvent = vm.SelectedTrajectoryEvent;
            FirstDisplayedEvent = DisplayedEventCount > 0 ? vm.Trajectories[0] : null;
            LastDisplayedEvent = DisplayedEventCount > 0 ? vm.Trajectories[DisplayedEventCount - 1] : null;

            int totalRawTracks = 0;
            for (int i = 0; i < RawEventCount; i++)
                totalRawTracks += vm.RawTrajectories[i].Tracks.Count;
            TotalRawTracks = totalRawTracks;

            PolyPoints.Clear();
            TrackSpans.Clear();
            Hits.Clear();
            SourcePoints.Clear();

            if (DisplayedEventCount == 0) return;

            var uniqueSources = new HashSet<Vector3>();
            IEnumerable<EventTrajectory> eventsToDraw = (ShowAllTrajectories || SelectedEvent == null)
                ? vm.Trajectories.Where(t => !t.IsAllEvents)
                : new[] { SelectedEvent };

            foreach (var evt in eventsToDraw)
            {
                var tracks = evt.Tracks;
                for (int t = 0; t < tracks.Count; t++)
                {
                    var trk = tracks[t];
                    if (trk.Steps == null || trk.Steps.Count == 0) continue;
                    if (IsNeutrino(trk.Particle)) continue;

                    if (trk.ParentId == 0)
                    {
                        var stp0 = trk.Steps[0];
                        var srcPt = new Vector3((float)stp0.X, (float)stp0.Y, (float)stp0.Z);
                        if (uniqueSources.Add(srcPt))
                            SourcePoints.Add(srcPt);
                    }

                    if (trk.Steps.Count < 2) continue;
                    if (!TryClassifyParticle(trk.Particle, out var kind)) continue;

                    int startIdx = PolyPoints.Count;
                    var steps = trk.Steps;
                    var s0 = steps[0];
                    var lastKept = new Vector3((float)s0.X, (float)s0.Y, (float)s0.Z);
                    PolyPoints.Add(lastKept);
                    if (s0.EdepKeV >= 0.1)
                        Hits.Add(new CachedHit(lastKept, (float)s0.EdepKeV, kind));

                    int lastIndex = steps.Count - 1;
                    for (int s = 1; s < steps.Count; s++)
                    {
                        var stp = steps[s];
                        var cur = new Vector3((float)stp.X, (float)stp.Y, (float)stp.Z);
                        if (stp.EdepKeV >= 0.1)
                            Hits.Add(new CachedHit(cur, (float)stp.EdepKeV, kind));

                        // Collapse ultra-dense Geant4 steps (< 1e-4 mm) in world space while preserving endpoints.
                        if (s == lastIndex || Vector3.DistanceSquared(lastKept, cur) >= 1e-8f)
                        {
                            PolyPoints.Add(cur);
                            lastKept = cur;
                        }
                    }

                    int addedCount = PolyPoints.Count - startIdx;
                    if (addedCount == 1)
                    {
                        PolyPoints.Add(lastKept);
                        addedCount = 2;
                    }
                    TrackSpans.Add(new CachedTrackSpan(startIdx, addedCount, kind));
                }
            }
        }

        private static bool IsNeutrino(string particle)
        {
            return particle == "anti_nu_e" || particle == "nu_e" ||
                   particle == "anti_nu_mu" || particle == "nu_mu" ||
                   particle == "anti_nu_tau" || particle == "nu_tau" ||
                   particle.StartsWith("nu_", StringComparison.Ordinal) ||
                   particle.StartsWith("anti_nu_", StringComparison.Ordinal) ||
                   particle.EndsWith("_nu", StringComparison.Ordinal) ||
                   particle.Contains("neutrino", StringComparison.Ordinal);
        }

        private static bool TryClassifyParticle(string particle, out ParticleKind kind)
        {
            switch (particle)
            {
                case "gamma": kind = ParticleKind.Gamma; return true;
                case "e-": kind = ParticleKind.Electron; return true;
                case "e+": kind = ParticleKind.Positron; return true;
                case "alpha":
                case "GenericIon":
                    kind = ParticleKind.AlphaOrIon;
                    return true;
                default:
                    if (particle.StartsWith("GenericIon", StringComparison.Ordinal) ||
                        (particle.Length >= 2 && char.IsUpper(particle[0]) && particle.Any(char.IsDigit)))
                    {
                        kind = ParticleKind.AlphaOrIon;
                        return true;
                    }
                    kind = default;
                    return false;
            }
        }
    }

    private CachedStaticScene EnsureStaticScene(MainViewModel? vm)
    {
        if (_cachedScene != null && !_geometryDirty &&
            _cachedScene.Matches(vm, ShowCrystal, ShowHousing, ShowSource, ShowShieldEnclosure, ShowCustomEnvironmentObjects))
        {
            return _cachedScene;
        }

        // Allocate a fresh scene snapshot so async compositor render ops never observe partial mutations.
        var nextScene = new CachedStaticScene();
        nextScene.CaptureSignature(vm, ShowCrystal, ShowHousing, ShowSource, ShowShieldEnclosure, ShowCustomEnvironmentObjects);
        BuildStaticScene(nextScene, vm);
        _cachedScene = nextScene;
        _geometryDirty = false;
        return nextScene;
    }

    private void BuildStaticScene(CachedStaticScene scene, MainViewModel? vm)
    {
        scene.ClearOutputs();

        double rCryst = vm?.IsRectangular == true
            ? Math.Sqrt(vm.WidthMm * vm.WidthMm + vm.HeightMm * vm.HeightMm) / 2
            : vm != null ? Math.Max(5.0, vm.CrystalBoundingRadiusMm) : 38.1;
        double lCryst = vm?.IsRectangular == true
            ? vm.ThicknessMm
            : vm != null ? Math.Max(10.0, vm.CrystalAxialLengthMm) : 76.2;
        double tRef = vm != null ? Math.Max(0.0, vm.ReflectorThicknessMm) : 0.5;
        double tCas = vm != null ? Math.Max(0.0, vm.CasingThicknessMm) : 0.8;
        double tWin = vm != null ? (vm.WindowThicknessMm > 0.0 ? vm.WindowThicknessMm : tCas) : 0.8;
        double tLg = (vm != null && vm.IsScintillator) ? Math.Max(0.0, vm.OpticalWindowThicknessMm) : 0.0;
        double standoff = vm != null ? Math.Max(0.0, vm.StandoffDistanceMm) : 10.0;
        string topology = vm?.Topology ?? "solid_cylinder";
        bool isWell = topology == "well_type" || (vm?.IsWellType ?? false);
        bool isCoax = topology == "coaxial" || (vm?.IsCoaxial ?? false);
        double rWell = vm != null ? Math.Min(rCryst - 2.0, Math.Max(2.0, vm.WellRadiusMm)) : 8.5;
        double dWell = vm != null ? Math.Min(lCryst - 5.0, Math.Max(2.0, vm.WellDepthMm)) : 39.0;
        double rCore = vm != null ? Math.Min(rCryst - 3.0, Math.Max(2.0, vm.CoaxialCoreRadiusMm)) : 5.0;
        double dCore = vm != null ? Math.Min(lCryst - 5.0, Math.Max(5.0, vm.CoaxialCoreDepthMm)) : 50.0;

        float detX = (float)(vm?.DetectorXMm ?? 0.0);
        float detY = (float)(vm?.DetectorYMm ?? 0.0);
        float detZ = (float)(vm?.DetectorZMm ?? 0.0);

        bool inWell = vm != null && isWell && vm.SourceInWell;
        double bottomGap = standoff;
        double frontWindowZ = vm != null ? SourceDisplayDimensions.From(vm).FrontWindowZ : lCryst / 2.0 + tRef + tWin;
        double sourceZ = detZ + frontWindowZ + standoff + (vm?.SourceZMm ?? 0.0);
        if (inWell)
        {
            double zCavBot = detZ + (lCryst / 2.0) - dWell;
            double zContBase = zCavBot + bottomGap + (vm?.SourceZMm ?? 0.0);
            double hCont = (vm?.SourceGeometry == "cylinder_vial") ? Math.Max(5.0, vm?.VialHeightMm ?? 20.0) : 2.0;
            sourceZ = zContBase + hCont / 2.0;
        }
        float zCenter = (float)((detZ + sourceZ) / 2.0);
        if (vm?.UsesExpandedCoaxial == true)
        {
            double rear = vm.DetectorLengthMm / 2 + vm.CoaxialOuterDeadLayerMm - 105 - 3 - 25 - vm.CasingThicknessMm;
            zCenter = (float)((detZ + rear + sourceZ) / 2);
        }

        Environment3DBounds env = vm != null ? ComputeEnvironment3DBounds(vm) : default;
        scene.EnvBounds = env;
        scene.EffectiveSceneRadiusMm = vm != null ? env.SceneRadiusMm : 500.0f;
        scene.ZCenter = zCenter;
        scene.GridFloorZ = (float)(detZ - lCryst / 2.0 - tLg - 25.0);

        float thetaDet = (float)((vm?.DetectorTiltThetaDeg ?? 0.0) * Math.PI / 180.0);
        float phiDet = (float)((vm?.DetectorAzimuthPhiDeg ?? 0.0) * Math.PI / 180.0);
        Matrix4x4 detRotMatrix = (Math.Abs(thetaDet) > 1e-4f || Math.Abs(phiDet) > 1e-4f)
            ? Matrix4x4.CreateRotationY(thetaDet) * Matrix4x4.CreateRotationZ(phiDet)
            : Matrix4x4.Identity;
        Matrix4x4 detTransform = detRotMatrix * Matrix4x4.CreateTranslation(detX, detY, detZ);

        if (vm?.UsesIndependentGeometry == true)
            BakeIndependentDetector(scene, vm, detTransform);
        if (vm?.UsesExpandedCoaxial == true)
            BakeExpandedCoaxial(scene, vm, detTransform);

        // Housing / Casing & Light Guide
        if (ShowHousing && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
        {
            if (isCoax)
            {
                var coaxial = CoaxialDisplayDimensions.From(vm!);
                float rCuOuter = (float)coaxial.CupRadius;
                float zCupTop = (float)coaxial.OuterCrystalTop;
                float zCupBot = (float)coaxial.CupBottomZ;
                float zHookBot = (float)coaxial.HookBottomZ;
                BakeCoaxialHousing(scene, vm!, detTransform);

                var cuBase = vm?.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(180, 83, 9);
                var cuColor = Color.FromArgb(70, cuBase.R, cuBase.G, cuBase.B);
                BakeCylinderFacets(scene, rCuOuter, zCupBot, zCupTop, cuColor, null, false, false, 28, detTransform);
                BakeCylinderFacets(scene, rCuOuter, zHookBot, zCupBot, cuColor, null, true, false, 24, detTransform);
            }
            else
            {
                var casingBase = vm?.ColorSettings?.HousingColor ?? Color.FromRgb(148, 163, 184);
                var casingColor = Color.FromArgb(20, casingBase.R, casingBase.G, casingBase.B);
                float rCas = (float)(rCryst + tRef + tCas);
                bool enablePmt = vm?.EnablePmtBackscatter ?? true;
                float lPmt = (float)(enablePmt ? Math.Max(5.0, vm?.PmtLengthMm ?? 20.0) : 0.0);
                float zCasBot = (float)(-lCryst / 2.0 - tLg - (enablePmt ? lPmt : 0.0) - tCas);
                float zCasTop = (float)(lCryst / 2.0 + tRef + tWin);
                BakeCylinderFacets(scene, rCas, zCasBot, zCasTop, casingColor, null, true, true, 28, detTransform);

                if (tLg > 0.001)
                {
                    var lgColor = Color.FromArgb(48, 56, 189, 248);
                    float rLg = (float)(rCryst + tRef);
                    float zLgTop = (float)(-lCryst / 2.0);
                    float zLgBot = (float)(zLgTop - tLg);
                    BakeCylinderFacets(scene, rLg, zLgBot, zLgTop, lgColor, null, true, true, 24, detTransform);
                }

                if (enablePmt && lPmt > 0.1f)
                {
                    var pmtColor = Color.FromArgb(36, 30, 41, 59);
                    float rPmt = (float)(rCryst + tRef);
                    float zPmtTop = (float)(-lCryst / 2.0 - tLg);
                    float zPmtBot = (float)(zPmtTop - lPmt);
                    BakeCylinderFacets(scene, rPmt, zPmtBot, zPmtTop, pmtColor, null, false, true, 24, detTransform);
                }
            }
        }

        // Active Detector Crystal
        if (ShowCrystal && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
        {
            var (crystalColor, _) = GetCrystalThemeColors(vm);
            float r = (float)rCryst;
            float zBot = (float)(-lCryst / 2.0);
            float zTop = (float)(lCryst / 2.0);

            if (isCoax)
            {
                double rBullet = Math.Min(vm?.CoaxialBulletRadiusMm ?? 8.0, Math.Min(rCryst * 0.45, lCryst * 0.45));
                double rBoreTip = Math.Max(rCore, vm?.CoaxialBoreTipRadiusMm ?? 5.0);
                double rPin = Math.Min(rCore - 0.1, Math.Max(0.1, vm?.CoaxialContactPinRadiusMm ?? 1.2));
                double lPinMax = (dCore - rBoreTip) + Math.Sqrt(Math.Max(0.0, rBoreTip * rBoreTip - rPin * rPin));
                double lPin = Math.Min(Math.Max(0.5, vm?.CoaxialContactPinLengthMm ?? 20.0), Math.Max(0.5, lPinMax - 0.01));

                if (rBullet > 0.5)
                {
                    float zShoulderBot = (float)(zTop - rBullet);
                    BakeCylinderFacets(scene, r, zBot, zShoulderBot, crystalColor, null, false, true, 32, detTransform);

                    int shoulderSteps = 4;
                    float prevR = r;
                    float prevZ = zShoulderBot;
                    for (int k = 1; k <= shoulderSteps; k++)
                    {
                        double theta = (Math.PI / 2.0) * (k / (double)shoulderSteps);
                        float curR = (float)((r - rBullet) + rBullet * Math.Cos(theta));
                        float curZ = (float)((zTop - rBullet) + rBullet * Math.Sin(theta));
                        BakeFrustumFacets(scene, prevR, curR, prevZ, curZ, crystalColor, null, 32, detTransform);
                        prevR = curR;
                        prevZ = curZ;
                    }

                    BakeCylinderFacets(scene, (float)(r - rBullet), zTop, zTop, crystalColor, null, true, false, 32, detTransform);
                }
                else
                {
                    BakeCylinderFacets(scene, r, zBot, zTop, crystalColor, null, true, true, 32, detTransform);
                }

                float rc = (float)rCore;
                float rRound = (float)Math.Max(rCore, rBoreTip);
                float d = (float)Math.Sqrt(Math.Max(0.0, rRound * rRound - rCore * rCore));
                float hCap = rRound - d;
                float zcChord = (float)(zBot + dCore - hCap);
                float zcApex = (float)(zBot + dCore);
                float zcCenter = zcApex - rRound;
                var boreBase = vm?.ColorSettings?.CrystalColor ?? Color.FromRgb(192, 132, 252);
                var coaxColor = Color.FromArgb(32, boreBase.R, boreBase.G, boreBase.B);

                BakeCylinderFacets(scene, rc, zBot, zcChord, coaxColor, null, false, false, 24, detTransform);

                double thetaChord = Math.Atan2(d, rCore);
                int tipSteps = 3;
                float prevTipR = rc;
                float prevTipZ = zcChord;
                for (int k = 1; k <= tipSteps; k++)
                {
                    double alpha = thetaChord + (Math.PI / 2.0 - thetaChord) * (k / (double)tipSteps);
                    float curTipR = (float)(rRound * Math.Cos(alpha));
                    float curTipZ = (float)(zcCenter + rRound * Math.Sin(alpha));
                    BakeFrustumFacets(scene, prevTipR, curTipR, prevTipZ, curTipZ, coaxColor, null, 24, detTransform);
                    prevTipR = curTipR;
                    prevTipZ = curTipZ;
                }

                var pinBase = vm?.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(234, 88, 12);
                var cuColor = Color.FromArgb(220, pinBase.R, pinBase.G, pinBase.B);
                BakeCylinderFacets(scene, (float)rPin, zBot, (float)(zBot + lPin), cuColor, null, true, false, 20, detTransform);
            }
            else
            {
                BakeCylinderFacets(scene, r, zBot, zTop, crystalColor, null, !isWell, true, 32, detTransform);
                if (isWell)
                {
                    float rw = (float)rWell;
                    float zwBot = (float)(zTop - dWell);
                    var wellBase = vm?.ColorSettings?.WellCavityColor ?? Color.FromRgb(251, 191, 36);
                    var wellColor = Color.FromArgb(30, wellBase.R, wellBase.G, wellBase.B);
                    BakeCylinderFacets(scene, rw, zwBot, zTop, wellColor, null, false, true, 24, detTransform);
                }
            }
        }

        // Source Facets
        if (ShowSource && vm != null)
        {
            var dimensions = SourceDisplayDimensions.From(vm);
            string geom = vm.SourceGeometry;
            float thetaSrc = (float)(vm.SourceTiltThetaDeg * Math.PI / 180.0);
            float phiSrc = (float)(vm.SourceAzimuthPhiDeg * Math.PI / 180.0);
            Matrix4x4 srcRotMatrix = (Math.Abs(thetaSrc) > 1e-4f || Math.Abs(phiSrc) > 1e-4f)
                ? Matrix4x4.CreateRotationY(thetaSrc) * Matrix4x4.CreateRotationZ(phiSrc)
                : Matrix4x4.Identity;

            float srcX = (float)vm.SourceXMm;
            float srcY = (float)vm.SourceYMm;
            float srcZOffset = (float)vm.SourceZMm;

            if (geom == "cylinder_vial")
            {
                float zBase = (float)(inWell ? ((lCryst / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
                float hVial = (float)dimensions.VialHeight;
                float rVial = (float)dimensions.VialRadius;
                float hFill = (float)dimensions.FillHeight;
                Matrix4x4 vialTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hVial * 0.5f) * detTransform;

                var containerColor = vm.ColorSettings.SourceContainerColor;
                var vialColor = Color.FromArgb(45, containerColor.R, containerColor.G, containerColor.B);
                BakeCylinderFacets(scene, rVial, -hVial * 0.5f, hVial * 0.5f, vialColor, null, true, true, 24, vialTransform);

                var sampleColor = vm.ColorSettings.SourceActiveColor;
                var liquidColor = Color.FromArgb(45, sampleColor.R, sampleColor.G, sampleColor.B);
                BakeCylinderFacets(scene, rVial - (float)dimensions.Wall, -hVial * 0.5f + (float)dimensions.Wall,
                    -hVial * 0.5f + (float)dimensions.Wall + hFill, liquidColor, null, true, true, 24, vialTransform);
            }
            else if (geom == "marinelli")
            {
                float zBase = (float)(frontWindowZ - dimensions.MarinelliDepth + standoff + srcZOffset);
                float hMar = (float)dimensions.MarinelliHeight;
                float rMar = (float)dimensions.MarinelliRadius;
                float rWellMar = (float)dimensions.MarinelliCavityRadius;
                float hWellMar = (float)dimensions.MarinelliDepth;
                Matrix4x4 marTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hMar * 0.5f) * detTransform;

                var containerColor = vm.ColorSettings.SourceContainerColor;
                var marColor = Color.FromArgb(40, containerColor.R, containerColor.G, containerColor.B);
                BakeCylinderFacets(scene, rMar, -hMar * 0.5f, hMar * 0.5f, marColor, null, true, true, 28, marTransform);
                BakeCylinderFacets(scene, rWellMar, -hMar * 0.5f, -hMar * 0.5f + hWellMar, marColor, null, false, true, 24, marTransform);
            }
            else
            {
                float zBase = (float)(inWell ? ((lCryst / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));

                if (vm.IsCompositeFoilSource)
                {
                    float height = (float)dimensions.BodyThickness;
                    var flip = vm.EncapsulationInverted ? Matrix4x4.CreateRotationY(MathF.PI) : Matrix4x4.Identity;
                    var transform = flip * srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + height / 2) * detTransform;
                    float upper = height / 2;
                    for (int i = 0; i < TypeMFoilDisk.Layers.Count; i++)
                    {
                        var layer = TypeMFoilDisk.Layers[i];
                        float lower = upper - (float)layer.ThicknessMm;
                        var color = i switch
                        {
                            0 => Color.Parse("#64748B"), 1 => Color.Parse("#B7791F"),
                            2 => Color.Parse("#4C83AA"), _ => Color.Parse("#528D78")
                        };
                        var edgeKey = MakePalettePenKey(vm, color, 0.8);
                        BakeCylinderFacets(scene, (float)dimensions.BodyRadius, lower, upper,
                            Color.FromArgb(85, color.R, color.G, color.B), edgeKey, true, true, 48, transform);
                        upper = lower;
                    }
                    float activeZ = -height / 2 + (float)TypeMFoilDisk.ActivePlaneFromFrontMm;
                    var active = vm.ColorSettings.SourceActiveColor;
                    BakeCylinderFacets(scene, (float)dimensions.ActiveRadius, activeZ, activeZ,
                        Color.FromArgb(220, active.R, active.G, active.B), null, true, false, 32, transform);
                }
                else if (vm.EncapsulationEnabled)
                {
                    float rBody = (float)dimensions.BodyRadius;
                    float hBody = (float)dimensions.BodyThickness;
                    float rWellCoin = (float)dimensions.InsertRadius;
                    float rAct = (float)dimensions.ActiveRadius;
                    float hAct = (float)dimensions.ActiveThickness;
                    float hWin = (float)dimensions.WindowThickness;
                    float hBack = (float)dimensions.BackingThickness;

                    Matrix4x4 invertRot = vm.EncapsulationInverted ? Matrix4x4.CreateRotationY((float)Math.PI) : Matrix4x4.Identity;
                    Matrix4x4 coinTransform = invertRot * srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase + hBody * 0.5f) * detTransform;

                    var containerColor = vm.ColorSettings.SourceContainerColor;
                    var bodyColor = Color.FromArgb(55, containerColor.R, containerColor.G, containerColor.B);
                    BakeCylinderFacets(scene, rBody, -hBody * 0.5f, hBody * 0.5f, bodyColor, null, true, true, 28, coinTransform);

                    var plugColor = Color.FromArgb(60, 217, 119, 6);
                    float zPlugBot = -hBody * 0.5f + hWin;
                    float zPlugTop = hBody * 0.5f - hBack;
                    if (zPlugTop > zPlugBot)
                        BakeCylinderFacets(scene, rWellCoin, zPlugBot, zPlugTop, plugColor, null, false, false, 24, coinTransform);

                    var actBase = vm?.ColorSettings?.SourceActiveColor ?? Color.FromRgb(239, 68, 68);
                    var actColor = Color.FromArgb(220, actBase.R, actBase.G, actBase.B);
                    float zActCenter = -hBody * 0.5f + hWin + hAct * 0.5f;
                    BakeCylinderFacets(scene, rAct, zActCenter - hAct * 0.5f, zActCenter + hAct * 0.5f, actColor, null, true, true, 24, coinTransform);

                    if (hBack > 0.01f)
                    {
                        var backColor = Color.FromArgb(70, 71, 85, 105);
                        BakeCylinderFacets(scene, rWellCoin, hBody * 0.5f - hBack, hBody * 0.5f, backColor, null, true, false, 24, coinTransform);
                    }
                }
                else
                {
                    float rDisk = (float)dimensions.DiskRadius;
                    Matrix4x4 diskTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBase) * detTransform;
                    var diskBase = vm?.ColorSettings?.SourceActiveColor ?? Color.FromRgb(239, 68, 68);
                    var diskColor = Color.FromArgb(200, diskBase.R, diskBase.G, diskBase.B);
                    BakeCylinderFacets(scene, rDisk, 0, 0, diskColor, null, true, true, 24, diskTransform);
                }
            }
        }

        // Environmental Enclosure & Counting Room
        bool showShield = (vm?.ShowShieldEnclosure ?? ShowShieldEnclosure) && ShowShieldEnclosure;
        if (showShield && vm != null && (vm.IsShieldEnclosure || vm.IsCountingRoom))
        {
            if (vm.IsShieldEnclosure)
            {
                float curR = env.RCav;
                float curZBot = env.ZCavBot;
                float curZTop = env.ZCavTop;

                if (env.TCu <= 0.01f && env.TSn <= 0.01f)
                {
                    var cavityColor = Color.FromArgb(20, 100, 116, 139);
                    BakeCylinderFacets(scene, env.RCav, env.ZCavBot, env.ZCavTop, cavityColor, null, true, true, 28);
                }
                if (env.TCu > 0.01f)
                {
                    float rCuOut = curR + env.VisCu;
                    float zCuBot = curZBot - env.VisCu;
                    float zCuTop = curZTop + env.VisCu;
                    var cuBase = vm.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(217, 119, 6);
                    var cuColor = Color.FromArgb(28, cuBase.R, cuBase.G, cuBase.B);
                    BakeCylinderFacets(scene, rCuOut, zCuBot, zCuTop, cuColor, null, true, true, 28);
                    curR = rCuOut;
                    curZBot = zCuBot;
                    curZTop = zCuTop;
                }
                if (env.TSn > 0.01f)
                {
                    float rSnOut = curR + env.VisSn;
                    float zSnBot = curZBot - env.VisSn;
                    float zSnTop = curZTop + env.VisSn;
                    var snBase = vm.ColorSettings?.ShieldTinColor ?? Color.FromRgb(203, 213, 225);
                    var snColor = Color.FromArgb(24, snBase.R, snBase.G, snBase.B);
                    BakeCylinderFacets(scene, rSnOut, zSnBot, zSnTop, snColor, null, true, true, 28);
                    curR = rSnOut;
                    curZBot = zSnBot;
                    curZTop = zSnTop;
                }
                if (env.TPb > 0.01f)
                {
                    float rPbOut = curR + env.TPb;
                    float zPbBot = curZBot - env.TPb;
                    float zPbTop = curZTop + env.TPb;
                    var pbBase = vm.ColorSettings?.ShieldLeadColor ?? Color.FromRgb(51, 65, 85);
                    var pbColor = Color.FromArgb(26, pbBase.R, pbBase.G, pbBase.B);
                    BakeCylinderFacets(scene, rPbOut, zPbBot, zPbTop, pbColor, null, true, true, 32);
                }
            }

            if (vm.IsCountingRoom)
                BakeCountingRoomFacets(scene, env);
        }

        if (showShield && vm != null && ShowCustomEnvironmentObjects && HasEnabledCustomObjects(vm))
            BakeCustomEnvironmentObjectsFacets(scene, vm);

        // Bake contours in exact original layer order
        BakeContours(scene, vm, env, detTransform, rCryst, lCryst, tRef, tCas, tWin, tLg, isWell, isCoax, rWell, dWell, rCore, dCore, showShield, frontWindowZ, standoff, inWell, bottomGap);
    }

    private void BakeContours(
        CachedStaticScene scene, MainViewModel? vm, Environment3DBounds env, Matrix4x4 detTransform,
        double rCryst, double lCryst, double tRef, double tCas, double tWin, double tLg,
        bool isWell, bool isCoax, double rWell, double dWell, double rCore, double dCore,
        bool showShield, double frontWindowZ, double standoff, bool inWell, double bottomGap)
    {
        // Section 0: Housing
        if (ShowHousing && vm?.IsCoaxial == true)
        {
            var coaxial = CoaxialDisplayDimensions.From(vm);
            var shellColor = vm.ColorSettings.HousingColor;
            var shellRimKey = MakePalettePenKey(vm, Color.FromArgb(100, shellColor.R, shellColor.G, shellColor.B), 0.85);
            BakeCylinderContours(scene, (float)coaxial.CryostatRadius,
                (float)coaxial.CryostatBottom, (float)coaxial.VacuumTop, shellRimKey, detTransform, 96, 0);
            var winColor = vm.ColorSettings.CryostatColor;
            var winRimKey = MakePalettePenKey(vm, Color.FromArgb(120, winColor.R, winColor.G, winColor.B), 0.95);
            BakeCylinderContours(scene, (float)coaxial.CryostatRadius,
                (float)coaxial.VacuumTop, (float)coaxial.FrontWindowZ, winRimKey, detTransform, 96, 0);
        }
        else if (ShowHousing && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
        {
            float rCas = (float)(rCryst + tRef + tCas);
            bool enablePmt = vm?.EnablePmtBackscatter ?? true;
            float lPmt = (float)(enablePmt ? Math.Max(5.0, vm?.PmtLengthMm ?? 20.0) : 0.0);
            float zCasBot = (float)(-lCryst / 2.0 - tLg - (enablePmt ? lPmt : 0.0) - tCas);
            float zCasTop = (float)(lCryst / 2.0 + tRef + tWin);
            var casingKey = MakePalettePenKey(vm, Color.FromArgb(120, 148, 163, 184), 1.2, dashed: true);
            BakeCylinderContours(scene, rCas, zCasBot, zCasTop, casingKey, detTransform, 36, 0);

            if (!isCoax)
            {
                if (tLg > 0.001)
                {
                    var lgKey = MakePalettePenKey(vm, Color.FromArgb(140, 56, 189, 248), 1.2);
                    float rLg = (float)(rCryst + tRef);
                    float zLgTop = (float)(-lCryst / 2.0);
                    BakeCylinderContours(scene, rLg, (float)(zLgTop - tLg), zLgTop, lgKey, detTransform, 36, 0);
                }
                if (enablePmt && lPmt > 0.1f)
                {
                    var pmtKey = MakePalettePenKey(vm, Color.FromArgb(120, 100, 116, 139), 1.2);
                    float rPmt = (float)(rCryst + tRef);
                    float zPmtTop = (float)(-lCryst / 2.0 - tLg);
                    BakeCylinderContours(scene, rPmt, (float)(zPmtTop - lPmt), zPmtTop, pmtKey, detTransform, 36, 0);
                }
            }
        }

        // Section 1: Crystal
        if (ShowCrystal && vm?.UsesIndependentGeometry != true && vm?.UsesExpandedCoaxial != true)
        {
            var (_, crystalPenKey) = GetCrystalThemeColors(vm);
            float r = (float)rCryst;
            float zBot = (float)(-lCryst / 2.0);
            float zTop = (float)(lCryst / 2.0);

            if (isWell)
            {
                BakeCylinderContours(scene, r, zBot, zTop, crystalPenKey, detTransform, 36, 1);
                var wellKey = MakePalettePenKey(vm, vm?.ColorSettings.WellCavityColor ?? Color.Parse("#F59E0B"), 1.6);
                BakeCylinderContours(scene, (float)rWell, (float)(zTop - dWell), zTop, wellKey, detTransform, 36, 1);
            }
            else if (isCoax)
            {
                double rBullet = Math.Min(vm?.CoaxialBulletRadiusMm ?? 8.0, Math.Min(rCryst * 0.45, lCryst * 0.45));
                double rBoreTip = Math.Max(rCore, vm?.CoaxialBoreTipRadiusMm ?? 5.0);
                double rPin = Math.Min(rCore - 0.1, Math.Max(0.1, vm?.CoaxialContactPinRadiusMm ?? 1.2));
                double lPinMax = (dCore - rBoreTip) + Math.Sqrt(Math.Max(0.0, rBoreTip * rBoreTip - rPin * rPin));
                double lPin = Math.Min(Math.Max(0.5, vm?.CoaxialContactPinLengthMm ?? 20.0), Math.Max(0.5, lPinMax - 0.01));

                float zShoulderBot = (float)(zTop - rBullet);
                BakeCylinderContours(scene, r, zBot, zShoulderBot, crystalPenKey, detTransform, 36, 1);

                if (rBullet > 0.5)
                {
                    var bulletKey = MakePalettePenKey(vm, Color.FromArgb(180, 192, 132, 252), 1.2, dashed: true);
                    Bake3DCircle(scene, new Vector3(0, 0, zTop), (float)(r - rBullet), bulletKey, 36, detTransform, 1);
                    Bake3DCircle(scene, new Vector3(0, 0, (float)(zTop - rBullet * 0.5)), (float)(r - rBullet * 0.29), bulletKey, 36, detTransform, 1);
                    Bake3DCircle(scene, new Vector3(0, 0, zShoulderBot), r, bulletKey, 36, detTransform, 1);
                }

                float rc = (float)rCore;
                float rRound = (float)Math.Max(rCore, rBoreTip);
                float d = (float)Math.Sqrt(Math.Max(0.0, rRound * rRound - rCore * rCore));
                float hCap = rRound - d;
                float zcChord = (float)(zBot + dCore - hCap);
                float zcApex = (float)(zBot + dCore);

                var coaxKey = MakePalettePenKey(vm, Color.Parse("#A855F7"), 1.6);
                BakeCylinderContours(scene, rc, zBot, zcChord, coaxKey, detTransform, 36, 1);
                Bake3DCircle(scene, new Vector3(0, 0, zcApex), 0.5f, coaxKey, 36, detTransform, 1);

                var cuKey = MakePalettePenKey(vm, Color.Parse("#EA580C"), 1.4);
                BakeCylinderContours(scene, (float)rPin, zBot, (float)(zBot + lPin), cuKey, detTransform, 36, 1);
            }
            else
            {
                BakeCylinderContours(scene, r, zBot, zTop, crystalPenKey, detTransform, 36, 1);
            }
        }

        // Section 2: Environment Enclosure Contours
        if (showShield && vm != null && (vm.IsShieldEnclosure || vm.IsCountingRoom))
        {
            if (vm.IsShieldEnclosure)
            {
                var overlapKey = MakePalettePenKey(vm, Color.FromArgb(215, 239, 68, 68), 1.8, dashed: true);
                if (env.TCu <= 0.01f && env.TSn <= 0.01f)
                {
                    var cavityKey = env.HasShieldOverlap
                        ? overlapKey
                        : MakePalettePenKey(vm, Color.FromArgb(145, 148, 163, 184), 1.2, dashed: true);
                    BakeCylinderContours(scene, env.RCav, env.ZCavBot, env.ZCavTop, cavityKey, null, 36, 2);
                }
                else
                {
                    if (env.TCu > 0.01f)
                    {
                        var cuBase = vm.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(217, 119, 6);
                        var cuKey = env.HasShieldOverlap
                            ? overlapKey
                            : MakePalettePenKey(vm, Color.FromArgb(140, cuBase.R, cuBase.G, cuBase.B), 1.2, dashed: true);
                        BakeCylinderContours(scene, env.RCav + env.VisCu, env.ZCavBot - env.VisCu, env.ZCavTop + env.VisCu, cuKey, null, 36, 2);
                    }
                    if (env.TSn > 0.01f)
                    {
                        var snBase = vm.ColorSettings?.ShieldTinColor ?? Color.FromRgb(203, 213, 225);
                        var snKey = MakePalettePenKey(vm, Color.FromArgb(130, snBase.R, snBase.G, snBase.B), 1.2, dashed: true);
                        BakeCylinderContours(scene, env.RCav + env.VisCu + env.VisSn, env.ZCavBot - env.VisCu - env.VisSn, env.ZCavTop + env.VisCu + env.VisSn, snKey, null, 36, 2);
                    }
                }

                var pbBase = vm.ColorSettings?.ShieldLeadColor ?? Color.FromRgb(100, 116, 139);
                var leadKey = env.HasShieldOverlap
                    ? overlapKey
                    : MakePalettePenKey(vm, Color.FromArgb(120, pbBase.R, pbBase.G, pbBase.B), 1.2, dashed: true);
                BakeCylinderContours(scene, env.RShieldOuter, env.ZShieldBot, env.ZShieldTop, leadKey, null, 36, 2);
            }

            if (vm.IsCountingRoom)
                BakeCountingRoomWireframe(scene, vm, env);
        }

        // Section 3: Custom Environment Objects Wireframes
        if (showShield && vm != null && ShowCustomEnvironmentObjects && HasEnabledCustomObjects(vm))
            BakeCustomEnvironmentObjectsWireframes(scene, vm);

        // Section 4: Source Contours & Markers
        if (ShowSource && vm != null)
            BakeSourceContoursAndMarkers(scene, vm, detTransform);
    }

    private (Color fillColor, PenKey contourPenKey) GetCrystalThemeColors(MainViewModel? vm)
    {
        var settings = vm?.ColorSettings;
        if (settings != null)
        {
            var baseColor = settings.CrystalColor;
            var fill = Color.FromArgb(settings.CrystalFillOpacity, baseColor.R, baseColor.G, baseColor.B);
            return (fill, MakePalettePenKey(vm, settings.CrystalOutlineColor, settings.CrystalOutlineThickness));
        }
        var fallbackColor = Color.Parse(EventDisplayColorSettings.DefaultCrystalHex);
        return (Color.FromArgb(40, fallbackColor.R, fallbackColor.G, fallbackColor.B),
            MakePalettePenKey(vm, fallbackColor, 1.8));
    }

    private void BakeCoaxialHousing(CachedStaticScene scene, MainViewModel vm, Matrix4x4 transform)
    {
        var dimensions = CoaxialDisplayDimensions.From(vm);
        var shellColor = vm.ColorSettings.HousingColor;
        var shellFill = Color.FromArgb(22, shellColor.R, shellColor.G, shellColor.B);
        BakeCylinderFacets(scene, (float)dimensions.CryostatRadius,
            (float)dimensions.CryostatBottom, (float)dimensions.VacuumTop,
            shellFill, null, false, true, 64, transform);
        var winColor = vm.ColorSettings.CryostatColor;
        var winFill = Color.FromArgb(34, winColor.R, winColor.G, winColor.B);
        BakeCylinderFacets(scene, (float)dimensions.CryostatRadius,
            (float)dimensions.VacuumTop, (float)dimensions.FrontWindowZ,
            winFill, null, true, true, 64, transform);
    }

    private static void BakeFrustumFacets(
        CachedStaticScene scene,
        float rBottom, float rTop,
        float zBottom, float zTop,
        Color baseColor,
        PenKey? edgePenKey = null,
        int segments = 28,
        Matrix4x4? transform = null)
    {
        float dr = rTop - rBottom;
        float dz = zTop - zBottom;
        float slantLen = (float)Math.Sqrt(dr * dr + dz * dz);
        float nRadial = slantLen > 1e-4f ? dz / slantLen : 1.0f;
        float nZ = slantLen > 1e-4f ? -dr / slantLen : 0.0f;
        var trig = GetTrigTable(segments);
        bool hasTx = transform.HasValue;
        Matrix4x4 tx = hasTx ? transform!.Value : default;

        for (int i = 0; i < segments; i++)
        {
            var t1 = trig[i];
            var t2 = trig[i + 1];

            var v0 = new Vector3(rBottom * t1.Cos, rBottom * t1.Sin, zBottom);
            var v1 = new Vector3(rBottom * t2.Cos, rBottom * t2.Sin, zBottom);
            var v2 = new Vector3(rTop * t2.Cos, rTop * t2.Sin, zTop);
            var v3 = new Vector3(rTop * t1.Cos, rTop * t1.Sin, zTop);

            float rMid = (rBottom + rTop) * 0.5f;
            var centroid = new Vector3(rMid * t1.CosMid, rMid * t1.SinMid, (zBottom + zTop) * 0.5f);
            var normal = new Vector3(t1.CosMid * nRadial, t1.SinMid * nRadial, nZ);

            if (hasTx)
            {
                v0 = Vector3.Transform(v0, tx);
                v1 = Vector3.Transform(v1, tx);
                v2 = Vector3.Transform(v2, tx);
                v3 = Vector3.Transform(v3, tx);
                centroid = Vector3.Transform(centroid, tx);
                normal = Vector3.Normalize(Vector3.TransformNormal(normal, tx));
            }

            scene.WorldFacets.Add(new CachedWorldFacet
            {
                V0 = v0, V1 = v1, V2 = v2, V3 = v3,
                Centroid = centroid, Normal = normal,
                BaseColor = baseColor, EdgePenKey = edgePenKey,
                FrontAmbient = 0.75f, FrontDiffuse = 0.35f,
                BackAmbient = 0.60f, BackDiffuse = 0.25f,
                PointCount = 4, FlipBackNormalForLight = true
            });
        }
    }

    private static void BakeCylinderFacets(
        CachedStaticScene scene,
        float radius, float zBottom, float zTop,
        Color baseColor,
        PenKey? edgePenKey = null,
        bool includeTopCap = true,
        bool includeBottomCap = true,
        int segments = 28,
        Matrix4x4? transform = null)
    {
        var trig = GetTrigTable(segments);
        bool hasTx = transform.HasValue;
        Matrix4x4 tx = hasTx ? transform!.Value : default;

        for (int i = 0; i < segments; i++)
        {
            var t1 = trig[i];
            var t2 = trig[i + 1];

            var v0 = new Vector3(radius * t1.Cos, radius * t1.Sin, zBottom);
            var v1 = new Vector3(radius * t2.Cos, radius * t2.Sin, zBottom);
            var v2 = new Vector3(radius * t2.Cos, radius * t2.Sin, zTop);
            var v3 = new Vector3(radius * t1.Cos, radius * t1.Sin, zTop);

            var centroid = new Vector3(radius * t1.CosMid, radius * t1.SinMid, (zBottom + zTop) * 0.5f);
            var normal = new Vector3(t1.CosMid, t1.SinMid, 0.0f);

            if (hasTx)
            {
                v0 = Vector3.Transform(v0, tx);
                v1 = Vector3.Transform(v1, tx);
                v2 = Vector3.Transform(v2, tx);
                v3 = Vector3.Transform(v3, tx);
                centroid = Vector3.Transform(centroid, tx);
                normal = Vector3.Normalize(Vector3.TransformNormal(normal, tx));
            }

            scene.WorldFacets.Add(new CachedWorldFacet
            {
                V0 = v0, V1 = v1, V2 = v2, V3 = v3,
                Centroid = centroid, Normal = normal,
                BaseColor = baseColor, EdgePenKey = edgePenKey,
                FrontAmbient = 0.75f, FrontDiffuse = 0.35f,
                BackAmbient = 0.60f, BackDiffuse = 0.25f,
                PointCount = 4, FlipBackNormalForLight = true
            });
        }

        if (includeTopCap)
            BakeCylinderCap(scene, radius, zTop, Vector3.UnitZ, baseColor, edgePenKey, segments, hasTx, tx, 0.85f, 0.25f, 0.70f);

        if (includeBottomCap)
            BakeCylinderCap(scene, radius, zBottom, -Vector3.UnitZ, baseColor, edgePenKey, segments, hasTx, tx, 0.80f, 0.20f, 0.65f);
    }

    private static void BakeCylinderCap(
        CachedStaticScene scene,
        float radius, float z, Vector3 localNormal,
        Color baseColor, PenKey? edgePenKey,
        int segments, bool hasTx, Matrix4x4 tx,
        float frontAmb, float frontDiff, float backShade)
    {
        var trig = GetTrigTable(segments);
        var center = new Vector3(0, 0, z);
        var normal = localNormal;
        if (hasTx)
        {
            center = Vector3.Transform(center, tx);
            normal = Vector3.Normalize(Vector3.TransformNormal(normal, tx));
        }

        int polyStart = scene.PolyVerts.Count;
        for (int i = 0; i < segments; i++)
        {
            var v = new Vector3(radius * trig[i].Cos, radius * trig[i].Sin, z);
            if (hasTx) v = Vector3.Transform(v, tx);
            scene.PolyVerts.Add(v);
        }

        scene.WorldFacets.Add(new CachedWorldFacet
        {
            PolyStart = polyStart,
            PolyCount = segments,
            Centroid = center,
            Normal = normal,
            BaseColor = baseColor,
            EdgePenKey = edgePenKey,
            FrontAmbient = frontAmb,
            FrontDiffuse = frontDiff,
            BackAmbient = backShade,
            BackDiffuse = 0.0f,
            PointCount = (byte)Math.Min(255, segments),
            FlipBackNormalForLight = false
        });
    }

    private static void BakeBoxFacets(
        CachedStaticScene scene,
        float minX, float maxX,
        float minY, float maxY,
        float minZ, float maxZ,
        Color baseColor,
        PenKey? edgePenKey = null,
        Matrix4x4? transform = null,
        List<CachedWorldFacet>? targetList = null)
    {
        targetList ??= scene.WorldFacets;
        bool hasTx = transform.HasValue;
        Matrix4x4 tx = hasTx ? transform!.Value : default;

        void AddFace(Vector3 l0, Vector3 l1, Vector3 l2, Vector3 l3, Vector3 ln)
        {
            var v0 = hasTx ? Vector3.Transform(l0, tx) : l0;
            var v1 = hasTx ? Vector3.Transform(l1, tx) : l1;
            var v2 = hasTx ? Vector3.Transform(l2, tx) : l2;
            var v3 = hasTx ? Vector3.Transform(l3, tx) : l3;
            var normal = hasTx ? Vector3.Normalize(Vector3.TransformNormal(ln, tx)) : ln;
            var centroid = (v0 + v1 + v2 + v3) * 0.25f;

            targetList.Add(new CachedWorldFacet
            {
                V0 = v0, V1 = v1, V2 = v2, V3 = v3,
                Centroid = centroid, Normal = normal,
                BaseColor = baseColor, EdgePenKey = edgePenKey,
                FrontAmbient = 0.75f, FrontDiffuse = 0.35f,
                BackAmbient = 0.60f, BackDiffuse = 0.25f,
                PointCount = 4, FlipBackNormalForLight = true
            });
        }

        AddFace(new(minX, minY, maxZ), new(maxX, minY, maxZ), new(maxX, maxY, maxZ), new(minX, maxY, maxZ), Vector3.UnitZ);
        AddFace(new(minX, maxY, minZ), new(maxX, maxY, minZ), new(maxX, minY, minZ), new(minX, minY, minZ), -Vector3.UnitZ);
        AddFace(new(minX, maxY, minZ), new(maxX, maxY, minZ), new(maxX, maxY, maxZ), new(minX, maxY, maxZ), Vector3.UnitY);
        AddFace(new(maxX, minY, minZ), new(minX, minY, minZ), new(minX, minY, maxZ), new(maxX, minY, maxZ), -Vector3.UnitY);
        AddFace(new(maxX, minY, minZ), new(maxX, maxY, minZ), new(maxX, maxY, maxZ), new(maxX, minY, maxZ), Vector3.UnitX);
        AddFace(new(minX, maxY, minZ), new(minX, minY, minZ), new(minX, minY, maxZ), new(minX, maxY, maxZ), -Vector3.UnitX);
    }

    private static void BakeCountingRoomFacets(CachedStaticScene scene, Environment3DBounds env)
    {
        float dRoom = env.DRoom;
        float tWall = env.TWall;
        float zFloor = env.ZFloor;
        float zCeiling = env.ZCeiling;

        var tableColor = Color.FromArgb(55, 100, 116, 139);
        BakeBoxFacets(scene, env.XTableMin, env.XTableMax, env.YTableMin, env.YTableMax, env.ZTableBot, env.ZTableTop, tableColor);

        if (env.ZTableBot > zFloor + 1.0f)
        {
            float legSize = 32.0f;
            var legColor = Color.FromArgb(48, 71, 85, 105);
            BakeBoxFacets(scene, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legColor);
            BakeBoxFacets(scene, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legColor);
            BakeBoxFacets(scene, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legColor);
            BakeBoxFacets(scene, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legColor);
        }

        var concreteFloorColor = Color.FromArgb(42, 120, 113, 108);
        BakeBoxFacets(scene, -dRoom - tWall, dRoom + tWall, -dRoom - tWall, dRoom + tWall, zFloor - tWall, zFloor, concreteFloorColor);

        var wallColor = Color.FromArgb(32, 120, 113, 108);
        void AddWall(float minX, float maxX, float minY, float maxY, float minZ, float maxZ, sbyte axis, sbyte sign)
        {
            int start = scene.WallFacets.Count;
            BakeBoxFacets(scene, minX, maxX, minY, maxY, minZ, maxZ, wallColor, null, null, scene.WallFacets);
            scene.CountingWalls.Add(new CachedCountingWall(start, scene.WallFacets.Count - start, -0.05f * dRoom, axis, sign));
        }

        AddWall(-dRoom - tWall, -dRoom, -dRoom, dRoom, zFloor, zCeiling, 0, +1);
        AddWall(dRoom, dRoom + tWall, -dRoom, dRoom, zFloor, zCeiling, 0, -1);
        AddWall(-dRoom - tWall, dRoom + tWall, -dRoom - tWall, -dRoom, zFloor, zCeiling, 1, +1);
        AddWall(-dRoom - tWall, dRoom + tWall, dRoom, dRoom + tWall, zFloor, zCeiling, 1, -1);
    }

    private static void EmitWorldPolygon(
        CachedStaticScene scene,
        Vector3 v0, Vector3 v1, Vector3 v2, Vector3? v3,
        Vector3 localCentroid, Vector3 localNormal,
        Color baseColor, Matrix4x4 transform,
        float frontAmbient = 0.75f, float frontDiffuse = 0.35f)
    {
        scene.WorldFacets.Add(new CachedWorldFacet
        {
            V0 = Vector3.Transform(v0, transform),
            V1 = Vector3.Transform(v1, transform),
            V2 = Vector3.Transform(v2, transform),
            V3 = v3.HasValue ? Vector3.Transform(v3.Value, transform) : default,
            Centroid = Vector3.Transform(localCentroid, transform),
            Normal = Vector3.Normalize(Vector3.TransformNormal(localNormal, transform)),
            BaseColor = baseColor,
            FrontAmbient = frontAmbient,
            FrontDiffuse = frontDiffuse,
            BackAmbient = 0.60f,
            BackDiffuse = 0.25f,
            PointCount = (byte)(v3.HasValue ? 4 : 3),
            FlipBackNormalForLight = true
        });
    }

    private static void BakeCustomEnvironmentObjectsFacets(CachedStaticScene scene, MainViewModel vm)
    {
        var overlapping = vm.GetGeometryWarningSummary().OverlappingCustomObjects;
        foreach (var obj in vm.EnvironmentCustomObjects)
        {
            if (obj == null || !obj.IsEnabled || !HasRenderableShape(obj, out string shape)) continue;

            bool isOverlap = overlapping.Contains(obj);
            Matrix4x4 transform = BuildCustomObjectTransformMatrix(obj);
            Color raw = ResolveCustomObjectBaseColor(obj);
            byte fillAlpha = isOverlap ? (byte)115 : (raw.A < 255 ? raw.A : (byte)85);
            Color fillColor = isOverlap
                ? Color.FromArgb(fillAlpha, 239, 68, 68)
                : Color.FromArgb(fillAlpha, raw.R, raw.G, raw.B);

            switch (shape)
            {
                case EnvironmentObjectShapes.Cylinder:
                    BakeConicalShellFacets(scene, 0.0f, (float)obj.RadiusMm, 0.0f, (float)obj.RadiusMm,
                        -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                        obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                    break;
                case EnvironmentObjectShapes.Tube:
                    BakeConicalShellFacets(scene, (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                        (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                        -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                        obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                    break;
                case EnvironmentObjectShapes.Cone:
                    BakeConicalShellFacets(scene, (float)obj.InnerRadiusBottomMm, (float)obj.OuterRadiusBottomMm,
                        (float)obj.InnerRadiusTopMm, (float)obj.OuterRadiusTopMm,
                        -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                        obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                    break;
                case EnvironmentObjectShapes.Sphere:
                    var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                    BakeSphereShellFacets(scene, (float)sIn, (float)sOut,
                        obj.StartPhiDeg, obj.DeltaPhiDeg, fillColor, transform);
                    break;
                case EnvironmentObjectShapes.Box:
                    float hx = (float)(0.5 * obj.SizeXMm);
                    float hy = (float)(0.5 * obj.SizeYMm);
                    float hz = (float)(0.5 * obj.SizeZMm);
                    BakeBoxFacets(scene, -hx, hx, -hy, hy, -hz, hz, fillColor, null, transform);
                    break;
                case EnvironmentObjectShapes.HollowBox:
                    BakeHollowBoxFacets(scene, obj, fillColor, transform);
                    break;
            }
        }
    }

    private static void BakeConicalShellFacets(
        CachedStaticScene scene,
        float rInBot, float rOutBot, float rInTop, float rOutTop,
        float zBot, float zTop,
        double startPhiDeg, double deltaPhiDeg,
        Color baseColor, Matrix4x4 transform)
    {
        bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
        int segments = isFullPhi ? 32 : Math.Max(4, (int)Math.Ceiling(32.0 * deltaPhiDeg / 360.0));
        const double DegToRad = Math.PI / 180.0;
        double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
        double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

        float dz = zTop - zBot;
        float drOut = rOutTop - rOutBot;
        float slantOut = MathF.Sqrt(drOut * drOut + dz * dz);
        float nOutR = slantOut > 1e-4f ? dz / slantOut : 1.0f;
        float nOutZ = slantOut > 1e-4f ? -drOut / slantOut : 0.0f;

        float drIn = rInTop - rInBot;
        float slantIn = MathF.Sqrt(drIn * drIn + dz * dz);
        float nInR = slantIn > 1e-4f ? -dz / slantIn : -1.0f;
        float nInZ = slantIn > 1e-4f ? drIn / slantIn : 0.0f;

        Color innerColor = Color.FromArgb((byte)Math.Max(28, baseColor.A * 2 / 3), baseColor.R, baseColor.G, baseColor.B);

        for (int i = 0; i < segments; i++)
        {
            double a1 = sPhi + (dPhi * i) / segments;
            double a2 = sPhi + (dPhi * (i + 1)) / segments;
            double aMid = 0.5 * (a1 + a2);
            float c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
            float c2 = (float)Math.Cos(a2), s2 = (float)Math.Sin(a2);
            float cMid = (float)Math.Cos(aMid), sMid = (float)Math.Sin(aMid);

            if (rOutBot > 1e-4f && rOutTop > 1e-4f)
            {
                var centroid = new Vector3(0.5f * (rOutBot + rOutTop) * cMid, 0.5f * (rOutBot + rOutTop) * sMid, 0.5f * (zBot + zTop));
                EmitWorldPolygon(scene,
                    new(rOutBot * c1, rOutBot * s1, zBot), new(rOutBot * c2, rOutBot * s2, zBot),
                    new(rOutTop * c2, rOutTop * s2, zTop), new(rOutTop * c1, rOutTop * s1, zTop),
                    centroid, new Vector3(cMid * nOutR, sMid * nOutR, nOutZ), baseColor, transform);
            }
            else if (rOutBot > 1e-4f)
            {
                var centroid = new Vector3((2.0f / 3.0f) * rOutBot * cMid, (2.0f / 3.0f) * rOutBot * sMid, zBot + dz / 3.0f);
                EmitWorldPolygon(scene,
                    new(rOutBot * c1, rOutBot * s1, zBot), new(rOutBot * c2, rOutBot * s2, zBot),
                    new(0.0f, 0.0f, zTop), null,
                    centroid, new Vector3(cMid * nOutR, sMid * nOutR, nOutZ), baseColor, transform);
            }
            else if (rOutTop > 1e-4f)
            {
                var centroid = new Vector3((2.0f / 3.0f) * rOutTop * cMid, (2.0f / 3.0f) * rOutTop * sMid, zBot + (2.0f * dz) / 3.0f);
                EmitWorldPolygon(scene,
                    new(0.0f, 0.0f, zBot), new(rOutTop * c2, rOutTop * s2, zTop),
                    new(rOutTop * c1, rOutTop * s1, zTop), null,
                    centroid, new Vector3(cMid * nOutR, sMid * nOutR, nOutZ), baseColor, transform);
            }

            if (rInBot > 1e-4f && rInTop > 1e-4f)
            {
                var centroid = new Vector3(0.5f * (rInBot + rInTop) * cMid, 0.5f * (rInBot + rInTop) * sMid, 0.5f * (zBot + zTop));
                EmitWorldPolygon(scene,
                    new(rInBot * c2, rInBot * s2, zBot), new(rInBot * c1, rInBot * s1, zBot),
                    new(rInTop * c1, rInTop * s1, zTop), new(rInTop * c2, rInTop * s2, zTop),
                    centroid, new Vector3(cMid * nInR, sMid * nInR, nInZ), innerColor, transform);
            }
            else if (rInBot > 1e-4f)
            {
                var centroid = new Vector3((2.0f / 3.0f) * rInBot * cMid, (2.0f / 3.0f) * rInBot * sMid, zBot + dz / 3.0f);
                EmitWorldPolygon(scene,
                    new(rInBot * c2, rInBot * s2, zBot), new(rInBot * c1, rInBot * s1, zBot),
                    new(0.0f, 0.0f, zTop), null,
                    centroid, new Vector3(cMid * nInR, sMid * nInR, nInZ), innerColor, transform);
            }
            else if (rInTop > 1e-4f)
            {
                var centroid = new Vector3((2.0f / 3.0f) * rInTop * cMid, (2.0f / 3.0f) * rInTop * sMid, zBot + (2.0f * dz) / 3.0f);
                EmitWorldPolygon(scene,
                    new(0.0f, 0.0f, zBot), new(rInTop * c1, rInTop * s1, zTop),
                    new(rInTop * c2, rInTop * s2, zTop), null,
                    centroid, new Vector3(cMid * nInR, sMid * nInR, nInZ), innerColor, transform);
            }

            if (rOutTop > rInTop + 1e-4f)
            {
                float rTopMid = 0.5f * (rInTop + rOutTop);
                if (rInTop > 1e-4f)
                    EmitWorldPolygon(scene,
                        new(rInTop * c1, rInTop * s1, zTop), new(rOutTop * c1, rOutTop * s1, zTop),
                        new(rOutTop * c2, rOutTop * s2, zTop), new(rInTop * c2, rInTop * s2, zTop),
                        new Vector3(rTopMid * cMid, rTopMid * sMid, zTop), Vector3.UnitZ, baseColor, transform, 0.85f, 0.25f);
                else
                    EmitWorldPolygon(scene,
                        new(0.0f, 0.0f, zTop), new(rOutTop * c1, rOutTop * s1, zTop),
                        new(rOutTop * c2, rOutTop * s2, zTop), null,
                        new Vector3(rTopMid * cMid, rTopMid * sMid, zTop), Vector3.UnitZ, baseColor, transform, 0.85f, 0.25f);
            }

            if (rOutBot > rInBot + 1e-4f)
            {
                float rBotMid = 0.5f * (rInBot + rOutBot);
                if (rInBot > 1e-4f)
                    EmitWorldPolygon(scene,
                        new(rInBot * c2, rInBot * s2, zBot), new(rOutBot * c2, rOutBot * s2, zBot),
                        new(rOutBot * c1, rOutBot * s1, zBot), new(rInBot * c1, rInBot * s1, zBot),
                        new Vector3(rBotMid * cMid, rBotMid * sMid, zBot), -Vector3.UnitZ, baseColor, transform, 0.80f, 0.20f);
                else
                    EmitWorldPolygon(scene,
                        new(0.0f, 0.0f, zBot), new(rOutBot * c2, rOutBot * s2, zBot),
                        new(rOutBot * c1, rOutBot * s1, zBot), null,
                        new Vector3(rBotMid * cMid, rBotMid * sMid, zBot), -Vector3.UnitZ, baseColor, transform, 0.80f, 0.20f);
            }
        }

        if (!isFullPhi)
        {
            void EmitSectorWall(double phi, float normalSign)
            {
                float cp = (float)Math.Cos(phi);
                float sp = (float)Math.Sin(phi);
                Span<Vector3> rawVerts = stackalloc Vector3[4]
                {
                    new(rInBot * cp, rInBot * sp, zBot),
                    new(rOutBot * cp, rOutBot * sp, zBot),
                    new(rOutTop * cp, rOutTop * sp, zTop),
                    new(rInTop * cp, rInTop * sp, zTop)
                };
                Span<Vector3> unique = stackalloc Vector3[4];
                int count = 0;
                for (int k = 0; k < 4; k++)
                {
                    var v = rawVerts[k];
                    if (count == 0 || Vector3.DistanceSquared(unique[count - 1], v) > 1e-6f)
                        unique[count++] = v;
                }
                if (count > 2 && Vector3.DistanceSquared(unique[0], unique[count - 1]) <= 1e-6f)
                    count--;
                if (count < 3) return;

                Vector3 c = Vector3.Zero;
                for (int k = 0; k < count; k++) c += unique[k];
                c /= count;
                Vector3 norm = new(-sp * normalSign, cp * normalSign, 0.0f);
                EmitWorldPolygon(scene, unique[0], unique[1], unique[2], count == 4 ? unique[3] : null, c, norm, baseColor, transform);
            }

            EmitSectorWall(sPhi, -1.0f);
            EmitSectorWall(sPhi + dPhi, +1.0f);
        }
    }

    private static void BakeSphereShellFacets(
        CachedStaticScene scene,
        float rIn, float rOut,
        double startPhiDeg, double deltaPhiDeg,
        Color baseColor, Matrix4x4 transform)
    {
        bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
        int latSteps = 12;
        int lonSteps = isFullPhi ? 24 : Math.Max(4, (int)Math.Ceiling(24.0 * deltaPhiDeg / 360.0));
        const double DegToRad = Math.PI / 180.0;
        double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
        double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

        void AddShell(float radius, bool inwardNormal, Color color)
        {
            for (int i = 0; i < latSteps; i++)
            {
                double t1 = (Math.PI * i) / latSteps;
                double t2 = (Math.PI * (i + 1)) / latSteps;
                double tMid = 0.5 * (t1 + t2);
                float sin1 = (float)Math.Sin(t1), cos1 = (float)Math.Cos(t1);
                float sin2 = (float)Math.Sin(t2), cos2 = (float)Math.Cos(t2);
                float sinM = (float)Math.Sin(tMid), cosM = (float)Math.Cos(tMid);

                for (int j = 0; j < lonSteps; j++)
                {
                    double p1 = sPhi + (dPhi * j) / lonSteps;
                    double p2 = sPhi + (dPhi * (j + 1)) / lonSteps;
                    double pMid = 0.5 * (p1 + p2);
                    float c1 = (float)Math.Cos(p1), s1 = (float)Math.Sin(p1);
                    float c2 = (float)Math.Cos(p2), s2 = (float)Math.Sin(p2);
                    float cM = (float)Math.Cos(pMid), sM = (float)Math.Sin(pMid);

                    var nMid = new Vector3(sinM * cM, sinM * sM, cosM);
                    if (inwardNormal) nMid = -nMid;

                    if (i == 0)
                    {
                        var v0 = new Vector3(0.0f, 0.0f, radius);
                        var v1 = new Vector3(radius * sin2 * c1, radius * sin2 * s1, radius * cos2);
                        var v2 = new Vector3(radius * sin2 * c2, radius * sin2 * s2, radius * cos2);
                        EmitWorldPolygon(scene, v0, v1, v2, null, (v0 + v1 + v2) / 3f, nMid, color, transform);
                    }
                    else if (i == latSteps - 1)
                    {
                        var v0 = new Vector3(radius * sin1 * c1, radius * sin1 * s1, radius * cos1);
                        var v1 = new Vector3(0.0f, 0.0f, -radius);
                        var v2 = new Vector3(radius * sin1 * c2, radius * sin1 * s2, radius * cos1);
                        EmitWorldPolygon(scene, v0, v1, v2, null, (v0 + v1 + v2) / 3f, nMid, color, transform);
                    }
                    else
                    {
                        var v0 = new Vector3(radius * sin1 * c1, radius * sin1 * s1, radius * cos1);
                        var v1 = new Vector3(radius * sin2 * c1, radius * sin2 * s1, radius * cos2);
                        var v2 = new Vector3(radius * sin2 * c2, radius * sin2 * s2, radius * cos2);
                        var v3 = new Vector3(radius * sin1 * c2, radius * sin1 * s2, radius * cos1);
                        EmitWorldPolygon(scene, v0, v1, v2, v3, (v0 + v1 + v2 + v3) * 0.25f, nMid, color, transform);
                    }
                }
            }
        }

        AddShell(rOut, false, baseColor);
        if (rIn > 1e-4f)
        {
            Color innerColor = Color.FromArgb((byte)Math.Max(28, baseColor.A * 2 / 3), baseColor.R, baseColor.G, baseColor.B);
            AddShell(rIn, true, innerColor);
        }

        if (!isFullPhi)
        {
            void AddMeridionalCut(double phi, float normalSign)
            {
                float cp = (float)Math.Cos(phi);
                float sp = (float)Math.Sin(phi);
                Vector3 norm = new(-sp * normalSign, cp * normalSign, 0.0f);
                for (int i = 0; i < latSteps; i++)
                {
                    double t1 = (Math.PI * i) / latSteps;
                    double t2 = (Math.PI * (i + 1)) / latSteps;
                    float sin1 = (float)Math.Sin(t1), cos1 = (float)Math.Cos(t1);
                    float sin2 = (float)Math.Sin(t2), cos2 = (float)Math.Cos(t2);
                    Vector3 o1 = new(rOut * sin1 * cp, rOut * sin1 * sp, rOut * cos1);
                    Vector3 o2 = new(rOut * sin2 * cp, rOut * sin2 * sp, rOut * cos2);
                    if (rIn > 1e-4f)
                    {
                        var i1 = new Vector3(rIn * sin1 * cp, rIn * sin1 * sp, rIn * cos1);
                        var i2 = new Vector3(rIn * sin2 * cp, rIn * sin2 * sp, rIn * cos2);
                        EmitWorldPolygon(scene, i1, o1, o2, i2, (i1 + o1 + o2 + i2) * 0.25f, norm, baseColor, transform);
                    }
                    else
                    {
                        EmitWorldPolygon(scene, Vector3.Zero, o1, o2, null, (o1 + o2) / 3f, norm, baseColor, transform);
                    }
                }
            }

            AddMeridionalCut(sPhi, -1.0f);
            AddMeridionalCut(sPhi + dPhi, +1.0f);
        }
    }

    private static void BakeHollowBoxFacets(
        CachedStaticScene scene,
        EnvironmentCustomObject obj,
        Color baseColor, Matrix4x4 transform)
    {
        float hx = (float)(0.5 * obj.OuterSizeXMm);
        float hy = (float)(0.5 * obj.OuterSizeYMm);
        float hz = (float)(0.5 * obj.OuterSizeZMm);
        float t = (float)obj.WallThicknessMm;
        float ihx = hx - t;
        float ihy = hy - t;
        bool openZ = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.ZEnds;
        float ihz = openZ ? hz : hz - t;

        void EmitQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 norm, Color col) =>
            EmitWorldPolygon(scene, a, b, c, d, 0.25f * (a + b + c + d), norm, col, transform);

        EmitQuad(new(-hx, hy, -hz), new(-hx, -hy, -hz), new(-hx, -hy, hz), new(-hx, hy, hz), -Vector3.UnitX, baseColor);
        EmitQuad(new(hx, -hy, -hz), new(hx, hy, -hz), new(hx, hy, hz), new(hx, -hy, hz), Vector3.UnitX, baseColor);
        EmitQuad(new(-hx, -hy, -hz), new(hx, -hy, -hz), new(hx, -hy, hz), new(-hx, -hy, hz), -Vector3.UnitY, baseColor);
        EmitQuad(new(hx, hy, -hz), new(-hx, hy, -hz), new(-hx, hy, hz), new(hx, hy, hz), Vector3.UnitY, baseColor);

        Color innerColor = Color.FromArgb((byte)Math.Max(28, baseColor.A * 2 / 3), baseColor.R, baseColor.G, baseColor.B);
        EmitQuad(new(-ihx, -ihy, -ihz), new(-ihx, ihy, -ihz), new(-ihx, ihy, ihz), new(-ihx, -ihy, ihz), Vector3.UnitX, innerColor);
        EmitQuad(new(ihx, ihy, -ihz), new(ihx, -ihy, -ihz), new(ihx, -ihy, ihz), new(ihx, ihy, ihz), -Vector3.UnitX, innerColor);
        EmitQuad(new(ihx, -ihy, -ihz), new(-ihx, -ihy, -ihz), new(-ihx, -ihy, ihz), new(ihx, -ihy, ihz), Vector3.UnitY, innerColor);
        EmitQuad(new(-ihx, ihy, -ihz), new(ihx, ihy, -ihz), new(ihx, ihy, ihz), new(-ihx, ihy, ihz), -Vector3.UnitY, innerColor);

        if (openZ)
        {
            void EmitEndFrame(float zVal, Vector3 norm)
            {
                EmitQuad(new(-hx, -hy, zVal), new(-ihx, -hy, zVal), new(-ihx, hy, zVal), new(-hx, hy, zVal), norm, baseColor);
                EmitQuad(new(ihx, -hy, zVal), new(hx, -hy, zVal), new(hx, hy, zVal), new(ihx, hy, zVal), norm, baseColor);
                EmitQuad(new(-ihx, -hy, zVal), new(ihx, -hy, zVal), new(ihx, -ihy, zVal), new(-ihx, -ihy, zVal), norm, baseColor);
                EmitQuad(new(-ihx, ihy, zVal), new(ihx, ihy, zVal), new(ihx, hy, zVal), new(-ihx, hy, zVal), norm, baseColor);
            }
            EmitEndFrame(+hz, Vector3.UnitZ);
            EmitEndFrame(-hz, -Vector3.UnitZ);
        }
        else
        {
            EmitQuad(new(-hx, -hy, hz), new(hx, -hy, hz), new(hx, hy, hz), new(-hx, hy, hz), Vector3.UnitZ, baseColor);
            EmitQuad(new(-hx, hy, -hz), new(hx, hy, -hz), new(hx, -hy, -hz), new(-hx, -hy, -hz), -Vector3.UnitZ, baseColor);
            EmitQuad(new(-ihx, ihy, ihz), new(ihx, ihy, ihz), new(ihx, -ihy, ihz), new(-ihx, -ihy, ihz), -Vector3.UnitZ, innerColor);
            EmitQuad(new(-ihx, -ihy, -ihz), new(ihx, -ihy, -ihz), new(ihx, ihy, -ihz), new(-ihx, ihy, -ihz), Vector3.UnitZ, innerColor);
        }
    }

    private static void Bake3DCircle(
        CachedStaticScene scene, Vector3 center, float radius, PenKey pen,
        int segments, Matrix4x4? transform, byte section)
    {
        var trig = GetTrigTable(segments);
        bool hasTx = transform.HasValue;
        Matrix4x4 tx = hasTx ? transform!.Value : default;
        Vector3 prev = default;
        for (int i = 0; i <= segments; i++)
        {
            var pt = new Vector3(center.X + radius * trig[i].Cos, center.Y + radius * trig[i].Sin, center.Z);
            if (hasTx) pt = Vector3.Transform(pt, tx);
            if (i > 0) scene.WireSegments.Add(new CachedWorldSegment(prev, pt, pen, section));
            prev = pt;
        }
    }

    private static void Bake3DArc(
        CachedStaticScene scene, Vector3 center, float radius, double startPhiRad, double deltaPhiRad,
        PenKey pen, int segments, Matrix4x4 transform, byte section)
    {
        if (radius <= 1e-4f) return;
        Vector3 prev = default;
        for (int i = 0; i <= segments; i++)
        {
            double a = startPhiRad + (deltaPhiRad * i) / segments;
            var curr = Vector3.Transform(new Vector3(center.X + radius * (float)Math.Cos(a),
                center.Y + radius * (float)Math.Sin(a), center.Z), transform);
            if (i > 0) scene.WireSegments.Add(new CachedWorldSegment(prev, curr, pen, section));
            prev = curr;
        }
    }

    private static void BakeCylinderContours(
        CachedStaticScene scene, float radius, float zBottom, float zTop,
        PenKey pen, Matrix4x4? transform, int segments, byte section)
    {
        Bake3DCircle(scene, new Vector3(0, 0, zTop), radius, pen, segments, transform, section);
        Bake3DCircle(scene, new Vector3(0, 0, zBottom), radius, pen, segments, transform, section);
        bool hasTx = transform.HasValue;
        Matrix4x4 tx = hasTx ? transform!.Value : Matrix4x4.Identity;
        Matrix4x4 inv = Matrix4x4.Identity;
        if (hasTx) Matrix4x4.Invert(tx, out inv);
        scene.DynamicCylinders.Add(new CachedDynamicCylinderContour(radius, zBottom, zTop, pen, tx, inv, hasTx, section));
    }

    private static void BakeBoxWireframe(
        CachedStaticScene scene,
        float minX, float maxX, float minY, float maxY, float minZ, float maxZ,
        PenKey pen, Matrix4x4? transform, byte section)
    {
        Span<Vector3> v = stackalloc Vector3[8]
        {
            new(minX, minY, minZ), new(maxX, minY, minZ), new(maxX, maxY, minZ), new(minX, maxY, minZ),
            new(minX, minY, maxZ), new(maxX, minY, maxZ), new(maxX, maxY, maxZ), new(minX, maxY, maxZ)
        };
        if (transform.HasValue)
        {
            var tx = transform.Value;
            for (int i = 0; i < 8; i++) v[i] = Vector3.Transform(v[i], tx);
        }
        ReadOnlySpan<(int, int)> edges = stackalloc (int, int)[12]
        {
            (0, 1), (1, 2), (2, 3), (3, 0),
            (4, 5), (5, 6), (6, 7), (7, 4),
            (0, 4), (1, 5), (2, 6), (3, 7)
        };
        for (int i = 0; i < 12; i++)
            scene.WireSegments.Add(new CachedWorldSegment(v[edges[i].Item1], v[edges[i].Item2], pen, section));
    }

    private void BakeCountingRoomWireframe(CachedStaticScene scene, MainViewModel vm, Environment3DBounds env)
    {
        float dRoom = env.DRoom;
        float tWall = env.TWall;
        float zFloor = env.ZFloor;
        float zCeiling = env.ZCeiling;

        var tablePen = env.HasTableOverlap
            ? MakePalettePenKey(vm, Color.FromArgb(235, 239, 68, 68), 1.8)
            : MakePalettePenKey(vm, Color.FromArgb(160, 148, 163, 184), 1.2);
        BakeBoxWireframe(scene, env.XTableMin, env.XTableMax, env.YTableMin, env.YTableMax, env.ZTableBot, env.ZTableTop, tablePen, null, 2);

        if (env.ZTableBot > zFloor + 1.0f)
        {
            float legSize = 32.0f;
            var legPen = MakePalettePenKey(vm, Color.FromArgb(120, 148, 163, 184), 1.0);
            BakeBoxWireframe(scene, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legPen, null, 2);
            BakeBoxWireframe(scene, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMin + 20.0f, env.YTableMin + 20.0f + legSize, zFloor, env.ZTableBot, legPen, null, 2);
            BakeBoxWireframe(scene, env.XTableMin + 20.0f, env.XTableMin + 20.0f + legSize, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legPen, null, 2);
            BakeBoxWireframe(scene, env.XTableMax - 20.0f - legSize, env.XTableMax - 20.0f, env.YTableMax - 20.0f - legSize, env.YTableMax - 20.0f, zFloor, env.ZTableBot, legPen, null, 2);
        }

        var floorPen = MakePalettePenKey(vm, Color.FromArgb(140, 168, 162, 158), 1.2);
        BakeBoxWireframe(scene, -dRoom - tWall, dRoom + tWall, -dRoom - tWall, dRoom + tWall, zFloor - tWall, zFloor, floorPen, null, 2);

        float seamStep = 600.0f;
        while ((2.0f * dRoom) / seamStep > 20.0f) seamStep *= 2.0f;
        var seamPen = MakePalettePenKey(vm, Color.FromArgb(45, 168, 162, 158), 1.0, dashed: true);
        for (float g = -dRoom + seamStep; g < dRoom; g += seamStep)
        {
            scene.WireSegments.Add(new CachedWorldSegment(new Vector3(g, -dRoom, zFloor), new Vector3(g, dRoom, zFloor), seamPen, 2));
            scene.WireSegments.Add(new CachedWorldSegment(new Vector3(-dRoom, g, zFloor), new Vector3(dRoom, g, zFloor), seamPen, 2));
        }

        var framePen = (env.HasRoomWallOverlap || env.HasRoomCeilingOverlap)
            ? MakePalettePenKey(vm, Color.FromArgb(220, 239, 68, 68), 1.6, dashed: true)
            : MakePalettePenKey(vm, Color.FromArgb(75, 148, 163, 184), 1.0, dashed: true);
        Vector3 cSW_bot = new(-dRoom, -dRoom, zFloor), cSW_top = new(-dRoom, -dRoom, zCeiling);
        Vector3 cSE_bot = new(dRoom, -dRoom, zFloor), cSE_top = new(dRoom, -dRoom, zCeiling);
        Vector3 cNE_bot = new(dRoom, dRoom, zFloor), cNE_top = new(dRoom, dRoom, zCeiling);
        Vector3 cNW_bot = new(-dRoom, dRoom, zFloor), cNW_top = new(-dRoom, dRoom, zCeiling);

        scene.WireSegments.Add(new CachedWorldSegment(cSW_bot, cSW_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cSE_bot, cSE_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cNE_bot, cNE_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cNW_bot, cNW_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cSW_top, cSE_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cSE_top, cNE_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cNE_top, cNW_top, framePen, 2));
        scene.WireSegments.Add(new CachedWorldSegment(cNW_top, cSW_top, framePen, 2));
    }

    private void BakeCustomEnvironmentObjectsWireframes(CachedStaticScene scene, MainViewModel vm)
    {
        var overlapping = vm.GetGeometryWarningSummary().OverlappingCustomObjects;
        foreach (var obj in vm.EnvironmentCustomObjects)
        {
            if (obj == null || !obj.IsEnabled || !HasRenderableShape(obj, out string shape)) continue;

            bool isOverlap = overlapping.Contains(obj);
            Matrix4x4 transform = BuildCustomObjectTransformMatrix(obj);
            Color raw = ResolveCustomObjectBaseColor(obj);
            var edgePen = isOverlap
                ? MakePalettePenKey(vm, Color.FromArgb(240, 239, 68, 68), 2.0)
                : MakePalettePenKey(vm, Color.FromArgb(205, raw.R, raw.G, raw.B), 1.3);
            var innerPen = isOverlap
                ? MakePalettePenKey(vm, Color.FromArgb(180, 239, 68, 68), 1.3, dashed: true)
                : MakePalettePenKey(vm, Color.FromArgb(145, raw.R, raw.G, raw.B), 1.0, dashed: true);

            switch (shape)
            {
                case EnvironmentObjectShapes.Cylinder:
                    BakeConicalShellContours(scene, 0.0f, (float)obj.RadiusMm, 0.0f, (float)obj.RadiusMm,
                        -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                        obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                    break;
                case EnvironmentObjectShapes.Tube:
                    BakeConicalShellContours(scene, (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                        (float)obj.InnerRadiusMm, (float)obj.OuterRadiusMm,
                        -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                        obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                    break;
                case EnvironmentObjectShapes.Cone:
                    BakeConicalShellContours(scene, (float)obj.InnerRadiusBottomMm, (float)obj.OuterRadiusBottomMm,
                        (float)obj.InnerRadiusTopMm, (float)obj.OuterRadiusTopMm,
                        -(float)(0.5 * obj.HeightMm), (float)(0.5 * obj.HeightMm),
                        obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                    break;
                case EnvironmentObjectShapes.Sphere:
                    var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                    BakeSphereShellContours(scene, (float)sIn, (float)sOut, obj.StartPhiDeg, obj.DeltaPhiDeg, edgePen, innerPen, transform);
                    break;
                case EnvironmentObjectShapes.Box:
                    float hx = (float)(0.5 * obj.SizeXMm);
                    float hy = (float)(0.5 * obj.SizeYMm);
                    float hz = (float)(0.5 * obj.SizeZMm);
                    BakeBoxWireframe(scene, -hx, hx, -hy, hy, -hz, hz, edgePen, transform, 3);
                    break;
                case EnvironmentObjectShapes.HollowBox:
                    float ohx = (float)(0.5 * obj.OuterSizeXMm);
                    float ohy = (float)(0.5 * obj.OuterSizeYMm);
                    float ohz = (float)(0.5 * obj.OuterSizeZMm);
                    float t = (float)obj.WallThicknessMm;
                    bool openZ = EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.ZEnds;
                    float ihz = openZ ? ohz : ohz - t;
                    BakeBoxWireframe(scene, -ohx, ohx, -ohy, ohy, -ohz, ohz, edgePen, transform, 3);
                    BakeBoxWireframe(scene, -(ohx - t), ohx - t, -(ohy - t), ohy - t, -ihz, ihz, openZ ? edgePen : innerPen, transform, 3);
                    break;
            }
        }
    }

    private static void BakeConicalShellContours(
        CachedStaticScene scene,
        float rInBot, float rOutBot, float rInTop, float rOutTop,
        float zBot, float zTop,
        double startPhiDeg, double deltaPhiDeg,
        PenKey edgePen, PenKey innerPen, Matrix4x4 transform)
    {
        bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
        int segments = isFullPhi ? 36 : Math.Max(6, (int)Math.Ceiling(36.0 * deltaPhiDeg / 360.0));
        const double DegToRad = Math.PI / 180.0;
        double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
        double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

        Bake3DArc(scene, new Vector3(0, 0, zTop), rOutTop, sPhi, dPhi, edgePen, segments, transform, 3);
        Bake3DArc(scene, new Vector3(0, 0, zBot), rOutBot, sPhi, dPhi, edgePen, segments, transform, 3);
        Bake3DArc(scene, new Vector3(0, 0, zTop), rInTop, sPhi, dPhi, innerPen, segments, transform, 3);
        Bake3DArc(scene, new Vector3(0, 0, zBot), rInBot, sPhi, dPhi, innerPen, segments, transform, 3);

        if (isFullPhi)
        {
            Matrix4x4.Invert(transform, out var inv);
            scene.DynamicCones.Add(new CachedDynamicConicalContour(rOutBot, rOutTop, zBot, zTop, edgePen, transform, inv, 3));
        }
        else
        {
            void AddWorldSeg(Vector3 l1, Vector3 l2, PenKey p) =>
                scene.WireSegments.Add(new CachedWorldSegment(Vector3.Transform(l1, transform), Vector3.Transform(l2, transform), p, 3));

            void BakeCutBoundary(double phi)
            {
                float c = (float)Math.Cos(phi);
                float s = (float)Math.Sin(phi);
                AddWorldSeg(new(rOutBot * c, rOutBot * s, zBot), new(rOutTop * c, rOutTop * s, zTop), edgePen);
                if (rOutTop > rInTop + 1e-4f)
                    AddWorldSeg(new(rInTop * c, rInTop * s, zTop), new(rOutTop * c, rOutTop * s, zTop), edgePen);
                if (rOutBot > rInBot + 1e-4f)
                    AddWorldSeg(new(rInBot * c, rInBot * s, zBot), new(rOutBot * c, rOutBot * s, zBot), edgePen);
                if (rInBot > 1e-4f || rInTop > 1e-4f)
                    AddWorldSeg(new(rInBot * c, rInBot * s, zBot), new(rInTop * c, rInTop * s, zTop), innerPen);
            }
            BakeCutBoundary(sPhi);
            BakeCutBoundary(sPhi + dPhi);
        }
    }

    private static void BakeSphereShellContours(
        CachedStaticScene scene, float rIn, float rOut,
        double startPhiDeg, double deltaPhiDeg,
        PenKey edgePen, PenKey innerPen, Matrix4x4 transform)
    {
        bool isFullPhi = deltaPhiDeg >= 360.0 - 1e-4;
        int segments = isFullPhi ? 36 : Math.Max(6, (int)Math.Ceiling(36.0 * deltaPhiDeg / 360.0));
        const double DegToRad = Math.PI / 180.0;
        double sPhi = isFullPhi ? 0.0 : startPhiDeg * DegToRad;
        double dPhi = isFullPhi ? 2.0 * Math.PI : deltaPhiDeg * DegToRad;

        Bake3DArc(scene, Vector3.Zero, rOut, sPhi, dPhi, edgePen, segments, transform, 3);

        void BakeMeridianArc(float r, double phi, PenKey p)
        {
            if (r <= 1e-4f) return;
            float cp = (float)Math.Cos(phi), sp = (float)Math.Sin(phi);
            Vector3 prev = default;
            for (int i = 0; i <= 18; i++)
            {
                double t = (Math.PI * i) / 18;
                float sinT = (float)Math.Sin(t), cosT = (float)Math.Cos(t);
                var curr = Vector3.Transform(new Vector3(r * sinT * cp, r * sinT * sp, r * cosT), transform);
                if (i > 0) scene.WireSegments.Add(new CachedWorldSegment(prev, curr, p, 3));
                prev = curr;
            }
        }

        if (isFullPhi)
        {
            Matrix4x4 rx90 = Matrix4x4.CreateRotationX(MathF.PI * 0.5f) * transform;
            Matrix4x4 ry90 = Matrix4x4.CreateRotationY(MathF.PI * 0.5f) * transform;
            Bake3DArc(scene, Vector3.Zero, rOut, 0.0, 2.0 * Math.PI, edgePen, 36, rx90, 3);
            Bake3DArc(scene, Vector3.Zero, rOut, 0.0, 2.0 * Math.PI, edgePen, 36, ry90, 3);
            if (rIn > 1e-4f)
            {
                Bake3DArc(scene, Vector3.Zero, rIn, 0.0, 2.0 * Math.PI, innerPen, 28, transform, 3);
                Bake3DArc(scene, Vector3.Zero, rIn, 0.0, 2.0 * Math.PI, innerPen, 28, rx90, 3);
            }
        }
        else
        {
            BakeMeridianArc(rOut, sPhi, edgePen);
            BakeMeridianArc(rOut, sPhi + dPhi, edgePen);
            if (rIn > 1e-4f)
            {
                Bake3DArc(scene, Vector3.Zero, rIn, sPhi, dPhi, innerPen, segments, transform, 3);
                BakeMeridianArc(rIn, sPhi, innerPen);
                BakeMeridianArc(rIn, sPhi + dPhi, innerPen);
            }
        }
    }

    private void BakeSourceContoursAndMarkers(CachedStaticScene scene, MainViewModel vm, Matrix4x4 detTransform)
    {
        var dimensions = SourceDisplayDimensions.From(vm);
        double frontWindowZ = dimensions.FrontWindowZ;
        string geom = vm.SourceGeometry;
        double standoff = Math.Max(0.0, vm.StandoffDistanceMm);
        bool inWell = vm.IsWellType && vm.SourceInWell;
        double dWell = Math.Min(vm.CrystalAxialLengthMm - 5.0, Math.Max(2.0, vm.WellDepthMm));
        double bottomGap = standoff;

        float srcX = (float)vm.SourceXMm;
        float srcY = (float)vm.SourceYMm;
        float srcZOffset = (float)vm.SourceZMm;
        float thetaSrc = (float)(vm.SourceTiltThetaDeg * Math.PI / 180.0);
        float phiSrc = (float)(vm.SourceAzimuthPhiDeg * Math.PI / 180.0);
        Matrix4x4 srcRotMatrix = (Math.Abs(thetaSrc) > 1e-4f || Math.Abs(phiSrc) > 1e-4f)
            ? Matrix4x4.CreateRotationY(thetaSrc) * Matrix4x4.CreateRotationZ(phiSrc)
            : Matrix4x4.Identity;

        if (geom == "point_disk" && !vm.EncapsulationEnabled)
        {
            float zDiskLocal = (float)(inWell ? ((vm.CrystalAxialLengthMm / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
            float rDisk = (float)dimensions.DiskRadius;
            Matrix4x4 diskTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zDiskLocal) * detTransform;
            var diskKey = MakePalettePenKey(vm, vm.ColorSettings.SourceActiveColor, 1.5);

            Bake3DCircle(scene, Vector3.Zero, rDisk, diskKey, 36, diskTransform, 4);
            var p1 = Vector3.Transform(new Vector3(-rDisk, 0, 0), diskTransform);
            var p2 = Vector3.Transform(new Vector3(rDisk, 0, 0), diskTransform);
            var p3 = Vector3.Transform(new Vector3(0, -rDisk, 0), diskTransform);
            var p4 = Vector3.Transform(new Vector3(0, rDisk, 0), diskTransform);
            scene.WireSegments.Add(new CachedWorldSegment(p1, p2, diskKey, 4));
            scene.WireSegments.Add(new CachedWorldSegment(p3, p4, diskKey, 4));

            scene.HasDiskCenter = true;
            scene.DiskCenterWorld = Vector3.Transform(Vector3.Zero, diskTransform);
            scene.DiskCenterColor = vm.ColorSettings.SourceActiveColor;
        }
        else if (geom == "cylinder_vial")
        {
            float zBaseLocal = (float)(inWell ? ((vm.CrystalAxialLengthMm / 2.0) - dWell + bottomGap + srcZOffset) : (frontWindowZ + standoff + srcZOffset));
            float hVial = (float)dimensions.VialHeight;
            float rVial = (float)dimensions.VialRadius;
            float hFill = (float)dimensions.FillHeight;
            Matrix4x4 vialTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBaseLocal + hVial * 0.5f) * detTransform;

            var vialKey = MakePalettePenKey(vm, vm.ColorSettings.SourceContainerColor, 1.6);
            BakeCylinderContours(scene, rVial, -hVial * 0.5f, hVial * 0.5f, vialKey, vialTransform, 36, 4);

            var fillKey = MakePalettePenKey(vm, Color.FromArgb(180, 52, 211, 153), 1.4, dashed: true);
            Bake3DCircle(scene, new Vector3(0, 0, -hVial * 0.5f + (float)dimensions.Wall + hFill),
                rVial - (float)dimensions.Wall, fillKey, 36, vialTransform, 4);
        }
        else if (geom == "marinelli")
        {
            float zBaseLocal = (float)(frontWindowZ - dimensions.MarinelliDepth + standoff + srcZOffset);
            float hMar = (float)dimensions.MarinelliHeight;
            float rMar = (float)dimensions.MarinelliRadius;
            float rWellMar = (float)dimensions.MarinelliCavityRadius;
            float hWellMar = (float)dimensions.MarinelliDepth;
            Matrix4x4 marTransform = srcRotMatrix * Matrix4x4.CreateTranslation(srcX, srcY, zBaseLocal + hMar * 0.5f) * detTransform;

            var marKey = MakePalettePenKey(vm, vm.ColorSettings.SourceContainerColor, 1.6);
            BakeCylinderContours(scene, rMar, -hMar * 0.5f, hMar * 0.5f, marKey, marTransform, 36, 4);
            BakeCylinderContours(scene, rWellMar, -hMar * 0.5f, -hMar * 0.5f + hWellMar, marKey, marTransform, 36, 4);
        }
    }

    private CachedTrajectoryScene? EnsureTrajectoryScene(MainViewModel? vm)
    {
        if (IsPureGeometryPreview || vm == null || vm.Trajectories.Count == 0)
            return null;

        if (_cachedTrajectories != null && !_trajectoriesDirty && _cachedTrajectories.Matches(vm))
            return _cachedTrajectories;

        var nextTraj = new CachedTrajectoryScene();
        nextTraj.Rebuild(vm);
        _cachedTrajectories = nextTraj;
        _trajectoriesDirty = false;
        return nextTraj;
    }

    private readonly record struct FrameSceneOptions(
        bool ShowGridFloor,
        SKColor GridColor,
        bool IsPureGeometryPreview,
        bool ShowGammas,
        bool ShowElectrons,
        bool ShowPositrons,
        bool ShowAlphas,
        bool ShowHits,
        bool ShowSourcePoints,
        EventDisplayColorSettings? ColorSettings,
        double GammaThickness,
        double ElectronThickness,
        double PositronThickness,
        double AlphaThickness,
        SKColor GammaColor,
        SKColor ElectronColor,
        SKColor PositronColor,
        SKColor AlphaColor,
        SKColor HitFillColor,
        SKColor HitRingColor,
        SKColor HitMajorRingColor,
        SKColor SourceFillColor,
        SKColor SourceRingColor,
        SKColor SourceCrossColor,
        SKColor DiskCenterColor);

    private static SKColor ToSkColor(Color c) => new(c.R, c.G, c.B, c.A);

    private FrameSceneOptions CaptureFrameSceneOptions(MainViewModel? vm, CachedStaticScene scene)
    {
        var cs = vm?.ColorSettings;
        Color ResolveGeo(Color c) => cs?.RenderGeometryColor(c) ?? c;
        Color ResolvePart(Color c) => cs?.RenderColor(c) ?? c;

        var gridRaw = cs?.GridFloorColor ?? Color.Parse(EventDisplayColorSettings.DefaultGridHex);
        var gammaRaw = cs?.GammaTrackColor ?? Color.Parse("#22C55E");
        var electronRaw = cs?.ElectronTrackColor ?? Color.Parse("#EF4444");
        var positronRaw = cs?.PositronTrackColor ?? Color.Parse("#38BDF8");
        var alphaRaw = cs?.AlphaTrackColor ?? Color.Parse("#F59E0B");
        var hitRaw = cs?.HitMarkerColor ?? Color.Parse("#FBBF24");
        var srcRaw = cs?.SourcePointColor ?? Color.Parse("#E879F9");

        return new FrameSceneOptions(
            ShowGridFloor: ShowGridFloor,
            GridColor: ToSkColor(ResolveGeo(gridRaw)),
            IsPureGeometryPreview: IsPureGeometryPreview,
            ShowGammas: vm?.ShowGammas ?? ShowGammas,
            ShowElectrons: vm?.ShowElectrons ?? ShowElectrons,
            ShowPositrons: vm?.ShowPositrons ?? ShowPositrons,
            ShowAlphas: vm?.ShowAlphas ?? ShowAlphas,
            ShowHits: vm?.ShowHits ?? ShowHits,
            ShowSourcePoints: vm?.ShowSourcePoints ?? ShowSourcePoints,
            ColorSettings: cs,
            GammaThickness: cs?.GammaTrackThickness ?? 2.0,
            ElectronThickness: cs?.ElectronTrackThickness ?? 1.8,
            PositronThickness: cs?.PositronTrackThickness ?? 1.8,
            AlphaThickness: cs?.AlphaTrackThickness ?? 2.4,
            GammaColor: ToSkColor(ResolvePart(gammaRaw)),
            ElectronColor: ToSkColor(ResolvePart(electronRaw)),
            PositronColor: ToSkColor(ResolvePart(positronRaw)),
            AlphaColor: ToSkColor(ResolvePart(alphaRaw)),
            HitFillColor: ToSkColor(ResolvePart(hitRaw)),
            HitRingColor: ToSkColor(ResolvePart(Color.FromArgb(180, hitRaw.R, hitRaw.G, hitRaw.B))),
            HitMajorRingColor: ToSkColor(ResolvePart(Color.FromArgb(220, hitRaw.R, hitRaw.G, hitRaw.B))),
            SourceFillColor: ToSkColor(ResolvePart(srcRaw)),
            SourceRingColor: ToSkColor(ResolvePart(Color.FromArgb(200, srcRaw.R, srcRaw.G, srcRaw.B))),
            SourceCrossColor: ToSkColor(ResolvePart(srcRaw)),
            DiskCenterColor: ToSkColor(ResolveGeo(scene.DiskCenterColor)));
    }

    private sealed class Scene3DDrawOperation : ICustomDrawOperation
    {
        private readonly EventDisplay3DControl _owner;
        private readonly CachedStaticScene _scene;
        private readonly CachedTrajectoryScene? _trajectories;
        private readonly CameraProjection _cam;
        private readonly double _width;
        private readonly double _height;
        private readonly FrameSceneOptions _options;

        public Scene3DDrawOperation(
            EventDisplay3DControl owner,
            CachedStaticScene scene,
            CachedTrajectoryScene? trajectories,
            CameraProjection cam,
            double width,
            double height,
            in FrameSceneOptions options)
        {
            _owner = owner;
            _scene = scene;
            _trajectories = trajectories;
            _cam = cam;
            _width = width;
            _height = height;
            _options = options;
        }

        public Rect Bounds => new(0, 0, _width, _height);
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature leaseFeature)
                return;

            using var lease = leaseFeature.Lease();
            _owner.RenderSceneSkia(lease.SkCanvas, _scene, _trajectories, _cam, in _options);
        }
    }

    private void DisposeSkiaResources()
    {
        lock (_renderOpLock)
        {
            _skFacetPath?.Dispose();
            _skFacetPath = null;
            _skTrackPath?.Dispose();
            _skTrackPath = null;
            _skFillPaint?.Dispose();
            _skFillPaint = null;
            _skAuxStrokePaint?.Dispose();
            _skAuxStrokePaint = null;
            foreach (var p in _skPenCache.Values)
            {
                p.PathEffect?.Dispose();
                p.Dispose();
            }
            _skPenCache.Clear();
        }
    }

    private SKPaint GetSkiaStrokePaint(PenKey key)
    {
        if (_skPenCache.TryGetValue(key, out var cached))
            return cached;

        if (_skPenCache.Count >= 512)
        {
            foreach (var p in _skPenCache.Values)
            {
                p.PathEffect?.Dispose();
                p.Dispose();
            }
            _skPenCache.Clear();
        }

        var paint = new SKPaint
        {
            Color = new SKColor(key.Argb),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = (float)key.Thickness,
            StrokeCap = SKStrokeCap.Butt,
            StrokeJoin = SKStrokeJoin.Miter
        };
        if (key.Dashed)
        {
            float dash = MathF.Max(0.5f, (float)(2.0 * key.Thickness));
            float phase = (float)(DashStyle.Dash.Offset * key.Thickness);
            paint.PathEffect = SKPathEffect.CreateDash(new[] { dash, dash }, phase);
        }
        _skPenCache[key] = paint;
        return paint;
    }

    private void RenderSceneSkia(
        SKCanvas canvas,
        CachedStaticScene scene,
        CachedTrajectoryScene? trajScene,
        CameraProjection cam,
        in FrameSceneOptions opts)
    {
        lock (_renderOpLock)
        {
            _skFacetPath ??= new SKPath { FillType = SKPathFillType.Winding };
            _skTrackPath ??= new SKPath { FillType = SKPathFillType.Winding };
            _skFillPaint ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
            _skAuxStrokePaint ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Butt };

            // 3. Spatial Ground Grid Floor
            if (opts.ShowGridFloor)
            {
                RenderGridFloorSkia(canvas, cam, scene.GridFloorZ, opts.GridColor);
            }

            // 4. Project & shade cached facets for current view
            ProjectCachedFacets(scene, cam, opts.ColorSettings);

            // 5. Painter's Algorithm Phase 1: Draw BACK-FACING Facets (Farthest first)
            _backFacets.Sort(RenderFacetDepthComparer.Instance);
            var backSpan = CollectionsMarshal.AsSpan(_backFacets);
            for (int i = 0; i < backSpan.Length; i++)
            {
                DrawFacetSkia(canvas, in backSpan[i]);
            }

            // 6. Painter's Algorithm Phase 2: Draw Particle Trajectories & Hits
            // (Physically enclosed inside volume: drawn in front of back faces and behind front faces!)
            if (!opts.IsPureGeometryPreview && trajScene != null)
            {
                RenderTrajectoriesSkia(canvas, cam, trajScene, in opts);
            }

            // 7. Painter's Algorithm Phase 3: Draw FRONT-FACING Facets (Farthest first)
            _frontFacets.Sort(RenderFacetDepthComparer.Instance);
            var frontSpan = CollectionsMarshal.AsSpan(_frontFacets);
            for (int i = 0; i < frontSpan.Length; i++)
            {
                DrawFacetSkia(canvas, in frontSpan[i]);
            }

            // 8. Draw Crisp Geometric Perimeter Contours & Silhouettes
            RenderCachedContoursSkia(canvas, scene, cam, opts.DiskCenterColor);
        }
    }

    private void RenderGridFloorSkia(SKCanvas canvas, CameraProjection cam, float floorZ, SKColor gridColor)
    {
        var paint = _skAuxStrokePaint!;
        paint.Color = gridColor;
        paint.StrokeWidth = 1.0f;
        paint.PathEffect = null;

        const float extent = 140.0f;
        const float step = 20.0f;

        for (float x = -extent; x <= extent; x += step)
        {
            if (cam.Project(new Vector3(x, -extent, floorZ), out Point p1, out _) &&
                cam.Project(new Vector3(x, extent, floorZ), out Point p2, out _))
            {
                canvas.DrawLine((float)p1.X, (float)p1.Y, (float)p2.X, (float)p2.Y, paint);
            }
        }

        for (float y = -extent; y <= extent; y += step)
        {
            if (cam.Project(new Vector3(-extent, y, floorZ), out Point p1, out _) &&
                cam.Project(new Vector3(extent, y, floorZ), out Point p2, out _))
            {
                canvas.DrawLine((float)p1.X, (float)p1.Y, (float)p2.X, (float)p2.Y, paint);
            }
        }
    }

    private void ProjectCachedFacets(CachedStaticScene scene, CameraProjection cam, EventDisplayColorSettings? colorSettings)
    {
        _backFacets.Clear();
        _frontFacets.Clear();
        _polyScreenBuffer.Clear();

        Vector3 viewDir = Vector3.Normalize(cam.CameraTarget - cam.CameraPos);
        Vector3 lightDir = Vector3.Normalize(new Vector3(-0.6f, -0.7f, 0.9f));

        ProjectWorldFacetList(scene.WorldFacets, scene.PolyVerts, cam, viewDir, lightDir, colorSettings);

        if (scene.CountingWalls.Count > 0)
        {
            Vector3 toCam = cam.CameraPos - cam.CameraTarget;
            float dRoom = scene.EnvBounds.DRoom;
            var wallSpan = CollectionsMarshal.AsSpan(scene.WallFacets);
            for (int w = 0; w < scene.CountingWalls.Count; w++)
            {
                var wall = scene.CountingWalls[w];
                float comp = wall.Axis == 0 ? toCam.X : toCam.Y;
                bool visible = wall.Sign > 0 ? comp > -0.05f * dRoom : comp < 0.05f * dRoom;
                if (!visible) continue;

                int end = wall.FacetStart + wall.FacetCount;
                for (int i = wall.FacetStart; i < end; i++)
                {
                    ProjectSingleFacet(in wallSpan[i], scene.PolyVerts, cam, viewDir, lightDir, colorSettings);
                }
            }
        }
    }

    private void ProjectWorldFacetList(
        List<CachedWorldFacet> facets, List<Vector3> polyVerts,
        CameraProjection cam, Vector3 viewDir, Vector3 lightDir, EventDisplayColorSettings? colorSettings)
    {
        var facetSpan = CollectionsMarshal.AsSpan(facets);
        for (int i = 0; i < facetSpan.Length; i++)
        {
            ProjectSingleFacet(in facetSpan[i], polyVerts, cam, viewDir, lightDir, colorSettings);
        }
    }

    private void ProjectSingleFacet(
        in CachedWorldFacet f, List<Vector3> polyVerts,
        CameraProjection cam, Vector3 viewDir, Vector3 lightDir, EventDisplayColorSettings? colorSettings)
    {
        bool isFront = Vector3.Dot(f.Normal, cam.CameraPos - f.Centroid) > 0.0f;
        float depth = Vector3.Dot(f.Centroid - cam.CameraPos, viewDir);

        RenderFacet rf = default;
        if (f.PointCount == 4)
        {
            if (!cam.Project(f.V0, out rf.P0, out _) ||
                !cam.Project(f.V1, out rf.P1, out _) ||
                !cam.Project(f.V2, out rf.P2, out _) ||
                !cam.Project(f.V3, out rf.P3, out _))
                return;
            rf.PointCount = 4;
        }
        else if (f.PointCount == 3)
        {
            if (!cam.Project(f.V0, out rf.P0, out _) ||
                !cam.Project(f.V1, out rf.P1, out _) ||
                !cam.Project(f.V2, out rf.P2, out _))
                return;
            rf.PointCount = 3;
        }
        else
        {
            int start = _polyScreenBuffer.Count;
            int count = f.PolyCount;
            for (int k = 0; k < count; k++)
            {
                if (!cam.Project(polyVerts[f.PolyStart + k], out Point pt, out _))
                {
                    _polyScreenBuffer.RemoveRange(start, _polyScreenBuffer.Count - start);
                    return;
                }
                _polyScreenBuffer.Add(pt);
            }
            rf.PolyStart = start;
            rf.PolyCount = count;
            rf.PointCount = f.PointCount;
        }

        Vector3 shadeNorm = (isFront || !f.FlipBackNormalForLight) ? f.Normal : -f.Normal;
        float dotL = Math.Max(0.0f, Vector3.Dot(shadeNorm, lightDir));
        float shade = isFront ? (f.FrontAmbient + f.FrontDiffuse * dotL) : (f.BackAmbient + f.BackDiffuse * dotL);

        byte r = (byte)Math.Clamp((int)(f.BaseColor.R * shade), 0, 255);
        byte g = (byte)Math.Clamp((int)(f.BaseColor.G * shade), 0, 255);
        byte b = (byte)Math.Clamp((int)(f.BaseColor.B * shade), 0, 255);

        Color shaded = Color.FromArgb(f.BaseColor.A, r, g, b);
        Color resolved = colorSettings?.RenderGeometryColor(shaded) ?? shaded;
        rf.Depth = depth;
        rf.FillArgb = ColorToKey(resolved);
        rf.EdgePenKey = f.EdgePenKey;

        if (isFront) _frontFacets.Add(rf);
        else _backFacets.Add(rf);
    }

    private void DrawFacetSkia(SKCanvas canvas, in RenderFacet facet)
    {
        if (facet.PointCount < 3) return;

        var path = _skFacetPath!;
        path.Rewind();
        if (facet.PointCount == 3)
        {
            _skPoly3[0] = new SKPoint((float)facet.P0.X, (float)facet.P0.Y);
            _skPoly3[1] = new SKPoint((float)facet.P1.X, (float)facet.P1.Y);
            _skPoly3[2] = new SKPoint((float)facet.P2.X, (float)facet.P2.Y);
            path.AddPoly(_skPoly3, close: true);
        }
        else if (facet.PointCount == 4)
        {
            _skPoly4[0] = new SKPoint((float)facet.P0.X, (float)facet.P0.Y);
            _skPoly4[1] = new SKPoint((float)facet.P1.X, (float)facet.P1.Y);
            _skPoly4[2] = new SKPoint((float)facet.P2.X, (float)facet.P2.Y);
            _skPoly4[3] = new SKPoint((float)facet.P3.X, (float)facet.P3.Y);
            path.AddPoly(_skPoly4, close: true);
        }
        else
        {
            int count = facet.PolyCount;
            if (!_skPolyByLen.TryGetValue(count, out var polyBuf))
            {
                polyBuf = new SKPoint[count];
                _skPolyByLen[count] = polyBuf;
            }
            for (int i = 0; i < count; i++)
            {
                Point pt = _polyScreenBuffer[facet.PolyStart + i];
                polyBuf[i] = new SKPoint((float)pt.X, (float)pt.Y);
            }
            path.AddPoly(polyBuf, close: true);
        }

        _skFillPaint!.Color = new SKColor(facet.FillArgb);
        canvas.DrawPath(path, _skFillPaint);

        if (facet.EdgePenKey.HasValue)
            canvas.DrawPath(path, GetSkiaStrokePaint(facet.EdgePenKey.Value));
    }

    private void RenderCachedContoursSkia(SKCanvas canvas, CachedStaticScene scene, CameraProjection cam, SKColor diskCenterColor)
    {
        var wire = scene.WireSegments;
        for (int i = 0; i < wire.Count; i++)
        {
            var seg = wire[i];
            if (cam.ProjectSegment(seg.A, seg.B, out Point p1, out Point p2))
                canvas.DrawLine((float)p1.X, (float)p1.Y, (float)p2.X, (float)p2.Y, GetSkiaStrokePaint(seg.Pen));
        }

        var dynCyl = scene.DynamicCylinders;
        for (int i = 0; i < dynCyl.Count; i++)
        {
            var cyl = dynCyl[i];
            DrawDynamicSilhouettePair(canvas, cam, cyl.Transform, cyl.InvTransform, cyl.HasTransform,
                cyl.Radius, cyl.Radius, cyl.ZBottom, cyl.ZTop, GetSkiaStrokePaint(cyl.Pen));
        }

        var dynCon = scene.DynamicCones;
        for (int i = 0; i < dynCon.Count; i++)
        {
            var con = dynCon[i];
            DrawDynamicSilhouettePair(canvas, cam, con.Transform, con.InvTransform, hasTransform: true,
                con.ROutBot, con.ROutTop, con.ZBot, con.ZTop, GetSkiaStrokePaint(con.Pen));
        }

        if (scene.HasDiskCenter && cam.Project(scene.DiskCenterWorld, out Point pCenter, out _))
        {
            _skFillPaint!.Color = diskCenterColor;
            canvas.DrawCircle((float)pCenter.X, (float)pCenter.Y, 4.0f, _skFillPaint);
        }
    }

    private static void DrawDynamicSilhouettePair(
        SKCanvas canvas,
        CameraProjection cam,
        Matrix4x4 transform,
        Matrix4x4 invTransform,
        bool hasTransform,
        float rBot,
        float rTop,
        float zBot,
        float zTop,
        SKPaint paint)
    {
        Vector3 localCam = hasTransform ? Vector3.Transform(cam.CameraPos, invTransform) : cam.CameraPos;
        float distXY = MathF.Sqrt(localCam.X * localCam.X + localCam.Y * localCam.Y);
        if (distXY <= 0.001f) return;

        float tx = -localCam.Y / distXY;
        float ty = localCam.X / distXY;
        var pL1 = new Vector3(-tx * rBot, -ty * rBot, zBot);
        var pL2 = new Vector3(-tx * rTop, -ty * rTop, zTop);
        var pR1 = new Vector3(tx * rBot, ty * rBot, zBot);
        var pR2 = new Vector3(tx * rTop, ty * rTop, zTop);
        if (hasTransform)
        {
            pL1 = Vector3.Transform(pL1, transform);
            pL2 = Vector3.Transform(pL2, transform);
            pR1 = Vector3.Transform(pR1, transform);
            pR2 = Vector3.Transform(pR2, transform);
        }

        if (cam.ProjectSegment(pL1, pL2, out Point sL1, out Point sL2))
            canvas.DrawLine((float)sL1.X, (float)sL1.Y, (float)sL2.X, (float)sL2.Y, paint);
        if (cam.ProjectSegment(pR1, pR2, out Point sR1, out Point sR2))
            canvas.DrawLine((float)sR1.X, (float)sR1.Y, (float)sR2.X, (float)sR2.Y, paint);
    }

    private void RenderTrajectoriesSkia(SKCanvas canvas, CameraProjection cam, CachedTrajectoryScene trajScene, in FrameSceneOptions opts)
    {
        Span<bool> enabled = stackalloc bool[4]
        {
            opts.ShowGammas,
            opts.ShowElectrons,
            opts.ShowPositrons,
            opts.ShowAlphas
        };
        Span<double> thicknesses = stackalloc double[4]
        {
            opts.GammaThickness,
            opts.ElectronThickness,
            opts.PositronThickness,
            opts.AlphaThickness
        };
        Span<SKColor> speciesColors = stackalloc SKColor[4]
        {
            opts.GammaColor,
            opts.ElectronColor,
            opts.PositronColor,
            opts.AlphaColor
        };

        var trackPath = _skTrackPath!;
        var fillPaint = _skFillPaint!;
        var pts = CollectionsMarshal.AsSpan(trajScene.PolyPoints);
        var spans = CollectionsMarshal.AsSpan(trajScene.TrackSpans);

        // Emit tracks in natural (event, track) order via a single reused SKPath per track:
        // avoids StreamGeometry allocations while keeping Skia scanline bounds small and matching layer order.
        for (int t = 0; t < spans.Length; t++)
        {
            var span = spans[t];
            int kindIdx = (int)span.Kind;
            if (!enabled[kindIdx]) continue;
            int start = span.PointStart;
            int count = span.PointCount;
            if (count < 2) continue;

            double thickness = thicknesses[kindIdx];
            trackPath.Rewind();

            Vector4 prevClip = cam.TransformToClip(pts[start]);
            bool prevInside = cam.TryProjectInsideClip(prevClip, out Point prevScreen);
            Vector4 anchorClip = prevClip;
            Point anchorScreen = prevScreen;
            bool hasAnchor = prevInside;
            bool emittedAny = false;
            Point firstInsideScreen = prevScreen;

            int end = start + count;
            for (int s = start + 1; s < end; s++)
            {
                Vector4 currClip = cam.TransformToClip(pts[s]);
                bool currInside = cam.TryProjectInsideClip(currClip, out Point currScreen);
                bool isLast = s == end - 1;

                if (prevInside && currInside)
                {
                    // Collapse sub-pixel intermediate vertices while retaining endpoints.
                    if (hasAnchor && !isLast &&
                        Math.Abs(currScreen.X - anchorScreen.X) < 0.35 &&
                        Math.Abs(currScreen.Y - anchorScreen.Y) < 0.35)
                    {
                        prevClip = currClip;
                        prevScreen = currScreen;
                        continue;
                    }

                    Point segStart = hasAnchor ? anchorScreen : prevScreen;
                    if (AppendTrackQuad(trackPath, segStart, currScreen, thickness))
                        emittedAny = true;
                    anchorScreen = currScreen;
                    anchorClip = currClip;
                    hasAnchor = true;
                }
                else
                {
                    Vector4 clipStart = hasAnchor ? anchorClip : prevClip;
                    if (cam.ProjectClipSegment(clipStart, currClip, out Point segStart, out Point segEnd) &&
                        AppendTrackQuad(trackPath, segStart, segEnd, thickness))
                    {
                        emittedAny = true;
                    }

                    if (currInside)
                    {
                        anchorScreen = currScreen;
                        anchorClip = currClip;
                        hasAnchor = true;
                    }
                    else
                    {
                        hasAnchor = false;
                    }
                }

                prevClip = currClip;
                prevScreen = currScreen;
                prevInside = currInside;
            }

            if (!emittedAny && prevInside &&
                AppendTrackQuad(trackPath, firstInsideScreen, prevScreen, thickness))
            {
                emittedAny = true;
            }

            if (emittedAny)
            {
                fillPaint.Color = speciesColors[kindIdx];
                canvas.DrawPath(trackPath, fillPaint);
            }
        }

        // Decimated energy deposition hit markers
        if (opts.ShowHits && trajScene.Hits.Count > 0)
        {
            _hitCellsScratch.Clear();
            var hits = CollectionsMarshal.AsSpan(trajScene.Hits);
            for (int i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                if (!enabled[(int)hit.Kind]) continue;
                if (cam.Project(hit.Pos, out Point currScreen, out _) && cam.IsOnScreen(currScreen))
                {
                    int cellX = (int)(currScreen.X / 6.0);
                    int cellY = (int)(currScreen.Y / 6.0);
                    long cellKey = ((long)cellX << 32) | (uint)cellY;
                    if (!_hitCellsScratch.TryGetValue(cellKey, out var existing) || hit.EdepKeV > existing.EdepKeV)
                        _hitCellsScratch[cellKey] = (currScreen, hit.EdepKeV);
                }
            }

            if (_hitCellsScratch.Count > 0)
            {
                var ringPaint = _skAuxStrokePaint!;
                ringPaint.PathEffect = null;

                foreach (var hit in _hitCellsScratch.Values)
                {
                    float x = (float)hit.ScreenPt.X;
                    float y = (float)hit.ScreenPt.Y;
                    float radius = (float)Math.Clamp(3.0 + Math.Sqrt(hit.EdepKeV) * 0.20, 3.0, 10.0);
                    fillPaint.Color = opts.HitFillColor;
                    canvas.DrawCircle(x, y, radius, fillPaint);

                    bool major = hit.EdepKeV >= 15.0;
                    ringPaint.Color = major ? opts.HitMajorRingColor : opts.HitRingColor;
                    ringPaint.StrokeWidth = major ? 1.5f : 1.2f;
                    canvas.DrawCircle(x, y, radius + (major ? 2.5f : 1.8f), ringPaint);
                }
            }
        }

        // Source emission point markers
        if (opts.ShowSourcePoints && trajScene.SourcePoints.Count > 0)
        {
            _sourceCellsScratch.Clear();
            var srcs = CollectionsMarshal.AsSpan(trajScene.SourcePoints);
            var strokePaint = _skAuxStrokePaint!;
            strokePaint.PathEffect = null;
            strokePaint.StrokeWidth = 1.2f;

            for (int i = 0; i < srcs.Length; i++)
            {
                if (cam.Project(srcs[i], out Point srcPt, out _) && cam.IsOnScreen(srcPt))
                {
                    int cellX = (int)(srcPt.X / 4.0);
                    int cellY = (int)(srcPt.Y / 4.0);
                    long key = ((long)cellX << 32) | (uint)cellY;
                    if (_sourceCellsScratch.Add(key))
                    {
                        float x = (float)srcPt.X;
                        float y = (float)srcPt.Y;
                        fillPaint.Color = opts.SourceFillColor;
                        canvas.DrawCircle(x, y, 3.0f, fillPaint);

                        strokePaint.Color = opts.SourceRingColor;
                        canvas.DrawCircle(x, y, 5.5f, strokePaint);

                        strokePaint.Color = opts.SourceCrossColor;
                        canvas.DrawLine(x - 4.5f, y, x + 4.5f, y, strokePaint);
                        canvas.DrawLine(x, y - 4.5f, x, y + 4.5f, strokePaint);
                    }
                }
            }
        }
    }

    private bool AppendTrackQuad(SKPath path, Point start, Point end, double thickness)
    {
        if (!ParticleTrackGeometry.TryGetQuad(start, end, thickness, out var p0, out var p1, out var p2, out var p3))
            return false;

        _skPoly4[0] = new SKPoint((float)p0.X, (float)p0.Y);
        _skPoly4[1] = new SKPoint((float)p1.X, (float)p1.Y);
        _skPoly4[2] = new SKPoint((float)p2.X, (float)p2.Y);
        _skPoly4[3] = new SKPoint((float)p3.X, (float)p3.Y);
        path.AddPoly(_skPoly4, close: true);
        return true;
    }
}
