using System;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal enum NativeGeometryStyle
{
    Lit = 0,
    Scientific = 1,
    Wireframe = 2,
    SolidShaded = 3
}

internal readonly record struct NativeGeometryStyleOption(NativeGeometryStyle Style, string Label);

internal static class NativeGeometryStyles
{
    internal static readonly NativeGeometryStyleOption[] Supported =
    [
        new(NativeGeometryStyle.Lit, "Lit"),
        new(NativeGeometryStyle.Scientific, "Scientific"),
        new(NativeGeometryStyle.Wireframe, "Wireframe"),
        new(NativeGeometryStyle.SolidShaded, "Solid shaded")
    ];

    internal static bool IsSupported(NativeGeometryStyle style) =>
        style is NativeGeometryStyle.Lit or NativeGeometryStyle.Scientific or
            NativeGeometryStyle.Wireframe or NativeGeometryStyle.SolidShaded;

    internal static string GetLabel(NativeGeometryStyle style) => style switch
    {
        NativeGeometryStyle.Lit => "Lit",
        NativeGeometryStyle.Scientific => "Scientific",
        NativeGeometryStyle.Wireframe => "Wireframe",
        NativeGeometryStyle.SolidShaded => "Solid shaded",
        _ => style.ToString()
    };
}

internal enum NativeDisplayPart
{
    Hidden, Unknown, Crystal, Housing, Window, Reflector, Optical, Photomultiplier, Well, Dead,
    CopperContact, Matrix, Container, Active, Foil, Lead, Tin, Copper, Room, Bench, Custom
}

internal readonly record struct NativePartPaint(Color Fill, Color Edge, bool Flat = false);

internal sealed record NativeGeometryAppearance(EventDisplayColorSettings Palette, NativeGeometryStyle Style,
    bool Crystal, bool Housing, bool Source, bool Enclosure, bool Custom, ObjectPreview ObjectFilter,
    IReadOnlyDictionary<string, EnvironmentCustomObject> Objects, GeometryWarningSummary Warnings,
    double SurfaceFillOpacity = 1.0)
{
    internal static NativeDisplayPart Classify(NativeGeometryPlacement placement)
    {
        if (!placement.Descriptor.TryGetProperty("role", out var field) || field.ValueKind != JsonValueKind.String)
            return NativeDisplayPart.Unknown;
        string? role = field.GetString();
        if (role is "world" or "envelope" or "void")
            return NativeDisplayPart.Hidden;
        if (role is not ("solid" or "sensitive" or "container" or "sample" or "inactive"))
            return NativeDisplayPart.Unknown;
        if (placement.PartId.StartsWith("foil/", StringComparison.Ordinal)) return NativeDisplayPart.Foil;
        if (placement.PartId.StartsWith("object/", StringComparison.Ordinal)) return NativeDisplayPart.Custom;
        return placement.PartId switch
        {
            "crystal" => NativeDisplayPart.Crystal,
            "housing" => NativeDisplayPart.Housing,
            "window" => NativeDisplayPart.Window,
            "reflector" => NativeDisplayPart.Reflector,
            "optical" => NativeDisplayPart.Optical,
            "pmt" => NativeDisplayPart.Photomultiplier,
            "well" or "native/LinerTube_Phys" or "native/LinerBot_Phys" => NativeDisplayPart.Well,
            "dead" => NativeDisplayPart.Dead,
            "native/HPGe_CuCup_Mantle_Phys" or "native/HPGe_CuCup_Hook_Phys" or "native/ContactPin_Phys" =>
                NativeDisplayPart.CopperContact,
            "matrix" => NativeDisplayPart.Matrix,
            "source" or "cover" or "backing" or "plug" => NativeDisplayPart.Container,
            "active" => NativeDisplayPart.Active,
            "room" => NativeDisplayPart.Room,
            "bench" => NativeDisplayPart.Bench,
            "native/LeadShield_Barrel_Phys" or "native/LeadShield_Bot_Phys" or "native/LeadShield_Top_Phys" => NativeDisplayPart.Lead,
            "native/SnLiner_Barrel_Phys" or "native/SnLiner_Bot_Phys" or "native/SnLiner_Top_Phys" => NativeDisplayPart.Tin,
            "native/CuLiner_Barrel_Phys" or "native/CuLiner_Bot_Phys" or "native/CuLiner_Top_Phys" => NativeDisplayPart.Copper,
            _ => NativeDisplayPart.Unknown
        };
    }

    internal static string? UnsupportedReason(NativeGeometryScene scene)
    {
        foreach (var placement in scene.Placements)
        {
            var part = Classify(placement);
            if (part == NativeDisplayPart.Hidden) continue;
            if (part == NativeDisplayPart.Unknown)
                return $"Unsupported GPU part {placement.PartId} ({placement.Id}).";
            if (!placement.MeshId.HasValue)
                return $"Native mesh unavailable for {placement.PartId} ({placement.Id}).";
        }
        foreach (var placement in scene.Placements)
            if (placement.PartId == "crystal") return null;
        return "The native scene has no sensitive crystal placement.";
    }

    internal NativePartPaint? Paint(NativeGeometryPlacement placement, NativeDisplayPart part)
    {
        bool solid = Style == NativeGeometryStyle.SolidShaded;
        var colors = part switch
        {
            NativeDisplayPart.Crystal when Crystal => solid
                ? PaintSolid(Palette.CrystalColor, Palette.CrystalOutlineColor)
                : Paint(Palette.CrystalColor, Palette.CrystalFillOpacity, Palette.CrystalOutlineColor),
            NativeDisplayPart.Dead when Housing => solid
                ? PaintSolid(DimColor(Palette.CrystalColor, 0.72), Palette.CrystalOutlineColor)
                : Paint(Palette.CrystalColor, 64, Palette.CrystalOutlineColor),
            NativeDisplayPart.Housing when Housing => solid
                ? PaintSolid(Palette.HousingColor)
                : Paint(Palette.HousingColor, 46),
            NativeDisplayPart.Window when Housing => solid
                ? PaintSolid(Palette.CryostatColor)
                : Paint(Palette.CryostatColor, 52),
            NativeDisplayPart.Reflector when Housing => solid
                ? PaintSolid(Color.FromRgb(219, 228, 240))
                : Paint(Color.FromRgb(219, 228, 240), 34, Palette.HousingColor),
            NativeDisplayPart.Optical when Housing => solid
                ? PaintSolid(Palette.CryostatColor)
                : Paint(Palette.CryostatColor, 84),
            NativeDisplayPart.Photomultiplier when Housing => solid
                ? PaintSolid(Palette.HousingColor)
                : Paint(Palette.HousingColor, 145),
            NativeDisplayPart.Well when Housing => solid
                ? PaintSolid(Palette.WellCavityColor)
                : Paint(Palette.WellCavityColor, 93),
            NativeDisplayPart.CopperContact when Housing => solid
                ? PaintSolid(Palette.ShieldCopperColor)
                : Paint(Palette.ShieldCopperColor, 190),
            NativeDisplayPart.Matrix or NativeDisplayPart.Active when Source => solid
                ? PaintSolid(Palette.SourceActiveColor)
                : Paint(Palette.SourceActiveColor, 255),
            NativeDisplayPart.Container when Source => Paint(Palette.SourceContainerColor, solid ? (byte)68 : (byte)50),
            NativeDisplayPart.Foil when Source => Paint(FoilColor(placement.PartId), 144),
            NativeDisplayPart.Lead when Enclosure => Paint(Palette.ShieldLeadColor, 42),
            NativeDisplayPart.Tin when Enclosure => Paint(Palette.ShieldTinColor, 40),
            NativeDisplayPart.Copper when Enclosure => Paint(Palette.ShieldCopperColor, 44),
            NativeDisplayPart.Room when Enclosure => Paint(Color.FromRgb(149, 139, 130), 19),
            NativeDisplayPart.Bench when Enclosure => solid
                ? PaintSolid(Palette.HousingColor)
                : Paint(Palette.HousingColor, 74),
            NativeDisplayPart.Custom when Custom => PaintObject(placement.PartId[7..]),
            _ => null
        };
        return colors;
    }

    private NativePartPaint? PaintObject(string id)
    {
        if (!Objects.TryGetValue(id, out var obj) || !ObjectFilter.Shows(obj)) return null;
        var ink = ResolveCustomObjectColor(obj);
        var selected = ObjectFilter.IsSelected(obj);
        if (Warnings.OverlappingCustomObjects.Contains(obj))
            // The shared warning ink commutes across intersecting warning surfaces.
            return Paint(Color.FromRgb(239, 68, 68), 105) with { Flat = true };
        var selectionEdge = Palette.BackgroundColor.R > 160 ? Colors.DarkCyan : Colors.Cyan;
        if (Style == NativeGeometryStyle.SolidShaded)
            return PaintSolid(ink, selected ? selectionEdge : null);
        return Paint(ink, selected ? (byte)105 : (byte)68, selected ? selectionEdge : ink);
    }

    internal static System.Numerics.Vector3 ComputeSolidLampWorld(System.Numerics.Vector3 back)
    {
        var backDir = back.LengthSquared() > 1e-8f
            ? System.Numerics.Vector3.Normalize(back)
            : System.Numerics.Vector3.UnitZ;
        var right = MathF.Abs(backDir.Z) < 0.99f
            ? System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitZ, backDir))
            : System.Numerics.Vector3.UnitX;
        var up = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(backDir, right));
        return System.Numerics.Vector3.Normalize(-0.42f * right + 0.52f * up + 0.74f * backDir);
    }

    private NativePartPaint PaintSolid(Color fill, Color? edge = null) =>
        Paint(fill, 255, edge ?? SolidEdgeColor(fill));

    private static Color SolidEdgeColor(Color fill)
    {
        double luminance = 0.2126 * fill.R + 0.7152 * fill.G + 0.0722 * fill.B;
        if (luminance < 95.0)
            return Color.FromRgb((byte)Math.Min(255, fill.R + 55), (byte)Math.Min(255, fill.G + 55), (byte)Math.Min(255, fill.B + 55));
        return DimColor(fill, 0.48);
    }

    private static Color DimColor(Color color, double factor) =>
        Color.FromRgb(
            (byte)Math.Clamp((int)Math.Round(color.R * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(color.G * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(color.B * factor), 0, 255));

    internal static Color ResolveCustomObjectColor(EnvironmentCustomObject obj)
    {
        if (!string.IsNullOrWhiteSpace(obj.ColorHex) && Color.TryParse(obj.ColorHex.Trim(), out Color parsed))
            return parsed;
        var argb = CustomObjectGeometry.ResolveBaseColorArgb(obj.ColorHex, obj.MaterialId);
        return Color.FromArgb(argb.A, argb.R, argb.G, argb.B);
    }

    private NativePartPaint Paint(Color fill, byte opacity, Color? edge = null)
    {
        var ink = edge ?? fill;
        byte effectiveAlpha = EffectiveFillAlpha(opacity);
        return new(Palette.RenderGeometryColor(Color.FromArgb(effectiveAlpha, fill.R, fill.G, fill.B)),
            Palette.RenderGeometryColor(Color.FromArgb(225, ink.R, ink.G, ink.B)));
    }

    private byte EffectiveFillAlpha(byte opacity)
    {
        double scale = double.IsFinite(SurfaceFillOpacity) ? Math.Clamp(SurfaceFillOpacity, 0.0, 1.0) : 1.0;
        if (scale >= 1.0) return opacity;
        if (scale <= 0.0) return 0;
        return (byte)Math.Clamp((int)Math.Round(opacity * scale), 0, 255);
    }

    private static Color FoilColor(string part) => part[5..].ToLowerInvariant() switch
    {
        "g4_pt" => Color.FromRgb(169, 180, 195),
        "g4_kapton" => Color.FromRgb(223, 145, 54),
        "g4_al" => Color.FromRgb(105, 162, 190),
        "g4_mylar" => Color.FromRgb(89, 182, 128),
        _ => Color.FromRgb(191, 154, 201)
    };
}
