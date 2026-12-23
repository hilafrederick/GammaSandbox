using System;
using System.Collections.Generic;
using System.Text.Json;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal enum NativeGeometryStyle { Lit, Scientific, Wireframe }

internal enum NativeDisplayPart
{
    Hidden, Unknown, Crystal, Housing, Window, Reflector, Optical, Photomultiplier, Well, Dead,
    CopperContact, Matrix, Container, Active, Foil, Lead, Tin, Copper, Room, Bench, Custom
}

internal readonly record struct NativePartPaint(Color Fill, Color Edge, bool Flat = false);

internal sealed record NativeGeometryAppearance(EventDisplayColorSettings Palette, NativeGeometryStyle Style,
    bool Crystal, bool Housing, bool Source, bool Enclosure, bool Custom, ObjectPreview ObjectFilter,
    IReadOnlyDictionary<string, EnvironmentCustomObject> Objects, GeometryWarningSummary Warnings)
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
        var colors = part switch
        {
            NativeDisplayPart.Crystal when Crystal => Paint(Palette.CrystalColor, Palette.CrystalFillOpacity, Palette.CrystalOutlineColor),
            NativeDisplayPart.Dead when Housing => Paint(Palette.CrystalColor, 64, Palette.CrystalOutlineColor),
            NativeDisplayPart.Housing when Housing => Paint(Palette.HousingColor, 46),
            NativeDisplayPart.Window when Housing => Paint(Palette.CryostatColor, 52),
            NativeDisplayPart.Reflector when Housing => Paint(Color.FromRgb(219, 228, 240), 34, Palette.HousingColor),
            NativeDisplayPart.Optical when Housing => Paint(Palette.CryostatColor, 84),
            NativeDisplayPart.Photomultiplier when Housing => Paint(Palette.HousingColor, 145),
            NativeDisplayPart.Well when Housing => Paint(Palette.WellCavityColor, 93),
            NativeDisplayPart.CopperContact when Housing => Paint(Palette.ShieldCopperColor, 190),
            NativeDisplayPart.Matrix or NativeDisplayPart.Active when Source => Paint(Palette.SourceActiveColor, 255),
            NativeDisplayPart.Container when Source => Paint(Palette.SourceContainerColor, 50),
            NativeDisplayPart.Foil when Source => Paint(FoilColor(placement.PartId), 144),
            NativeDisplayPart.Lead when Enclosure => Paint(Palette.ShieldLeadColor, 42),
            NativeDisplayPart.Tin when Enclosure => Paint(Palette.ShieldTinColor, 40),
            NativeDisplayPart.Copper when Enclosure => Paint(Palette.ShieldCopperColor, 44),
            NativeDisplayPart.Room when Enclosure => Paint(Color.FromRgb(149, 139, 130), 19),
            NativeDisplayPart.Bench when Enclosure => Paint(Palette.HousingColor, 74),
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
        return Paint(ink, selected ? (byte)105 : (byte)68,
            selected ? (Palette.BackgroundColor.R > 160 ? Colors.DarkCyan : Colors.Cyan) : ink);
    }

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
        return new(Palette.RenderGeometryColor(Color.FromArgb(opacity, fill.R, fill.G, fill.B)),
            Palette.RenderGeometryColor(Color.FromArgb(225, ink.R, ink.G, ink.B)));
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
