using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static GammaSandbox.ViewModels.EnvironmentObjectGeometry;

namespace GammaSandbox.Services;

internal static class EnvironmentSetupFitter
{
    private const double ClearanceMm = EnvironmentGeometrySolver.ShieldClearanceMm;

    // The app checks brick pairs for overlaps. Bound automatic generation for extreme source offsets.
    private const int MaxBrickCourses = 100;

    // The caller supplies an isolated working copy. Apply the insert before fitting its enclosure.
    internal static double? Compose(MainViewModel target, EnvironmentTemplateData? recipe = null)
    {
        var existing = target.EnvironmentCustomObjects.ToArray();
        var manualObjects = existing.Where(obj => !obj.IsPresetObject).ToArray();
        var inserts = new List<EnvironmentCustomObject>();
        double? adjustedStandoff = null;
        if (target.ActiveEnvironmentAccessory is { } layout)
        {
            bool useNewRecipe = recipe?.FitToAssembly == layout;
            var accessory = useNewRecipe ? recipe!.Clone() : target.SelectedEnvironmentAccessory.Template!.Environment!.Clone();
            if (!useNewRecipe) RestoreAccessoryEdits(accessory.CustomObjects, existing);
            adjustedStandoff = Fit(accessory, layout, target);
            if (adjustedStandoff is { } standoff) target.StandoffDistanceMm = standoff;
            inserts.AddRange(accessory.CustomObjects);
        }

        var enclosureObjects = new List<EnvironmentCustomObject>();
        if (target.SelectedEnvironmentPreset.Template?.Environment is { } caveRecipe)
        {
            bool useNewRecipe = recipe?.FitToAssembly == EnvironmentSetupLayout.LeadBrickCave;
            var cave = useNewRecipe ? recipe!.Clone() : caveRecipe.Clone();
            Fit(cave, EnvironmentSetupLayout.LeadBrickCave, target, inserts);
            if (!useNewRecipe) RestoreBrickEdits(cave.CustomObjects, existing);
            enclosureObjects.AddRange(cave.CustomObjects);
        }
        else if (target.IsShieldEnclosure && inserts.Any(obj => obj.IsEnabled))
        {
            ExpandShieldCavity(target, inserts);
        }

        var occupiedIds = manualObjects.Select(obj => obj.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        target.EnvironmentCustomObjects.Clear();
        foreach (var obj in manualObjects) target.EnvironmentCustomObjects.Add(obj);
        foreach (var obj in enclosureObjects) AddPresetObject(obj, isAccessory: false);
        foreach (var obj in inserts) AddPresetObject(obj, isAccessory: true);
        target.IsEnvironmentEdited = target.CheckEnvironmentEdited();
        return adjustedStandoff;

        void AddPresetObject(EnvironmentCustomObject obj, bool isAccessory)
        {
            string baseId = obj.Id;
            for (int suffix = 2; !occupiedIds.Add(obj.Id); suffix++) obj.Id = $"{baseId}_{suffix}";
            obj.IsPresetObject = true;
            obj.IsAccessoryObject = isAccessory;
            target.EnvironmentCustomObjects.Add(obj);
        }
    }

    private static void RestoreAccessoryEdits(List<EnvironmentCustomObject> recipe, EnvironmentCustomObject[] existing)
    {
        for (int i = 0; i < recipe.Count; i++)
        {
            var placement = recipe[i];
            var saved = existing.FirstOrDefault(obj => obj.IsPresetObject && obj.IsAccessoryObject && MatchesRecipeId(obj.Id, placement.Id));
            if (saved == null) continue;

            var edited = saved.Clone();
            edited.Id = placement.Id;
            edited.XMm = placement.XMm;
            edited.YMm = placement.YMm;
            edited.ZMm = placement.ZMm;
            recipe[i] = edited;
        }
    }

    private static void RestoreBrickEdits(List<EnvironmentCustomObject> bricks, EnvironmentCustomObject[] existing)
    {
        var savedBricks = existing.Where(obj => obj.IsPresetObject && !obj.IsAccessoryObject).ToArray();
        foreach (var brick in bricks)
        {
            var saved = savedBricks.FirstOrDefault(obj => MatchesRecipeId(obj.Id, brick.Id));
            if (saved == null) continue;
            brick.IsEnabled = saved.IsEnabled;
            brick.MaterialId = saved.MaterialId;
            brick.ColorHex = saved.ColorHex;
        }
    }

    private static bool MatchesRecipeId(string actual, string recipe) => actual == recipe ||
        (actual.StartsWith(recipe + "_", StringComparison.Ordinal) && int.TryParse(actual.AsSpan(recipe.Length + 1), out _));

    private static void ExpandShieldCavity(MainViewModel target, List<EnvironmentCustomObject> inserts)
    {
        var shield = EnvironmentGeometrySolver.Compute(target);
        var content = GetWorldAssemblyBounds(target);
        foreach (var obj in inserts.Where(obj => obj.IsEnabled)) content = content.Union(GetCustomObjectBounds(obj));
        double x = Math.Max(Math.Abs(content.Min.X), Math.Abs(content.Max.X));
        double y = Math.Max(Math.Abs(content.Min.Y), Math.Abs(content.Max.Y));
        double radius = Math.Sqrt(x * x + y * y) + ClearanceMm;
        double halfHeight = Math.Max(shield.CavityCenterZMm - content.Min.Z, content.Max.Z - shield.CavityCenterZMm);
        target.EnvironmentCavityHeightMm = Math.Max(Math.Max(shield.RequestedCavityHeightMm, shield.MinCavityHeightMm), 2.0 * (halfHeight + ClearanceMm));
        target.EnvironmentCavityRadiusMm = Math.Max(Math.Max(shield.RequestedCavityRadiusMm, shield.MinCavityRadiusMm), radius);
    }

    private static double? Fit(EnvironmentTemplateData environment, EnvironmentSetupLayout layout, MainViewModel target,
        IReadOnlyList<EnvironmentCustomObject>? inserts = null)
    {
        var (detector, source) = GetDetectorLocalAssemblyBounds(target);
        if (!detector.IsValid || !source.IsValid)
            throw new InvalidDataException("The current detector or source has invalid dimensions. Check its geometry before applying the environment setup.");

        var rotation = Mat3.FromYThenZDeg(target.DetectorTiltThetaDeg, target.DetectorAzimuthPhiDeg);
        var origin = new Vec3(target.DetectorXMm, target.DetectorYMm, target.DetectorZMm);
        double? adjustedStandoff = null;
        switch (layout)
        {
            case EnvironmentSetupLayout.LeadBrickCave:
                var assembly = detector.Union(source);
                foreach (var obj in inserts!.Where(obj => obj.IsEnabled))
                {
                    var position = rotation.TransformTranspose(new Vec3(obj.XMm, obj.YMm, obj.ZMm) - origin);
                    var local = obj.Clone();
                    local.XMm = position.X;
                    local.YMm = position.Y;
                    local.ZMm = position.Z;
                    local.RotXDeg = local.RotYDeg = local.RotZDeg = 0;
                    assembly = assembly.Union(GetCustomObjectBounds(local));
                }
                FitBrickCave(environment.CustomObjects, assembly);
                break;
            case EnvironmentSetupLayout.BackscatterBlock:
                var block = RequireObject(environment.CustomObjects, "backscatter_block");
                block.XMm = (source.Min.X + source.Max.X) / 2.0;
                block.YMm = (source.Min.Y + source.Max.Y) / 2.0;
                block.ZMm = Math.Max(detector.Max.Z, source.Max.Z) + 12.0 + block.SizeZMm / 2.0;
                break;
            case EnvironmentSetupLayout.AttenuationPlate:
            case EnvironmentSetupLayout.LowEnergyFilter:
                adjustedStandoff = FitPlate(environment.CustomObjects, layout, target, detector, source);
                break;
            default:
                throw new InvalidDataException($"Unknown environment setup layout '{layout}'.");
        }

        // The recipe uses detector-local positions. Custom objects are sent to the worker in world coordinates.
        foreach (var obj in environment.CustomObjects)
        {
            var world = origin + rotation.Transform(new Vec3(obj.XMm, obj.YMm, obj.ZMm));
            if (!double.IsFinite(world.X) || !double.IsFinite(world.Y) || !double.IsFinite(world.Z))
                throw new InvalidDataException("The current detector or source position is too large to fit the environment setup.");
            obj.XMm = world.X;
            obj.YMm = world.Y;
            obj.ZMm = world.Z;
            obj.RotXDeg = 0;
            obj.RotYDeg = target.DetectorTiltThetaDeg;
            obj.RotZDeg = target.DetectorAzimuthPhiDeg;
        }

        return adjustedStandoff;
    }

    private static double? FitPlate(List<EnvironmentCustomObject> objects, EnvironmentSetupLayout layout,
        MainViewModel target, Aabb3 detector, Aabb3 source)
    {
        bool noFrontGap = target.IsMarinelli || (target.IsWellType && target.SourceInWell);
        bool isFilter = layout == EnvironmentSetupLayout.LowEnergyFilter;
        var plate = RequireObject(objects, isFilter ? "low_energy_filter" : "attenuation_plate");
        var aperture = objects.FirstOrDefault(obj => obj.Id == "attenuation_aperture");
        double windowZ = Math.Max(SourceDisplayDimensions.From(target).FrontWindowZ, detector.Max.Z);
        double plateStart = windowZ + ClearanceMm;
        if (aperture != null)
        {
            aperture.ZMm = plateStart + aperture.HeightMm / 2.0;
            if (aperture.IsEnabled)
                plateStart += aperture.HeightMm + ClearanceMm;
        }

        // Preserve Marinelli seating and in-well sample depth so clashes highlight directly instead of warping standoff.
        if (noFrontGap)
        {
            plate.ZMm = plateStart + plate.SizeZMm / 2.0;
            return null;
        }

        // For a tilted or offset container, Min.Z is its closest face in the detector's frame.
        double requiredSourceFace = plate.IsEnabled ? plateStart + plate.SizeZMm + ClearanceMm
            : aperture?.IsEnabled == true ? plateStart : source.Min.Z;
        double extra = requiredSourceFace - source.Min.Z;
        double sourceNearZ = source.Min.Z + Math.Max(0.0, extra);
        plate.ZMm = isFilter
            ? plateStart + plate.SizeZMm / 2.0
            : sourceNearZ - ClearanceMm - plate.SizeZMm / 2.0;
        return extra > 0.0 ? Math.Max(0.0, target.StandoffDistanceMm) + extra : null;
    }

    private static void FitBrickCave(List<EnvironmentCustomObject> objects, Aabb3 assembly)
    {
        const double cavityHalfWidth = 75.0;
        const double courseHeight = 100.0;
        double usableHalfWidth = cavityHalfWidth - ClearanceMm;
        if (assembly.Max.X - assembly.Min.X > 2 * usableHalfWidth || assembly.Max.Y - assembly.Min.Y > 2 * usableHalfWidth)
            throw new InvalidDataException("The detector, source, and accessory must fit inside the brick cave's 150 × 150 mm cavity. Use smaller components or reduce their lateral offset.");

        double courseCount = Math.Max(2.0, Math.Ceiling((assembly.Max.Z - assembly.Min.Z + 2 * ClearanceMm) / courseHeight));
        if (!double.IsFinite(courseCount) || courseCount > MaxBrickCourses)
            throw new InvalidDataException("The detector and source need a brick cave longer than 10 m. Reduce the source standoff or choose another environment setup.");

        var floor = RequireBrickGroup(objects, "floor_", 5);
        var roof = RequireBrickGroup(objects, "roof_", 5);
        var oddCourse = RequireBrickGroup(objects, "wall_course_1_", 4);
        var evenCourse = RequireBrickGroup(objects, "wall_course_2_", 4);
        double centerX = Math.Clamp(0.0, assembly.Max.X - usableHalfWidth, assembly.Min.X + usableHalfWidth);
        double centerY = Math.Clamp(0.0, assembly.Max.Y - usableHalfWidth, assembly.Min.Y + usableHalfWidth);
        double cavityBottom = assembly.Min.Z + (assembly.Max.Z - assembly.Min.Z - courseCount * courseHeight) / 2.0;

        objects.Clear();
        foreach (var brick in floor)
        {
            brick.ZMm = cavityBottom - brick.SizeZMm / 2.0;
            objects.Add(brick);
        }

        for (int course = 0; course < (int)courseCount; course++)
        {
            foreach (var pattern in course % 2 == 0 ? oddCourse : evenCourse)
            {
                var brick = pattern.Clone();
                int courseNumber = course + 1;
                string side = pattern.Id[(pattern.Id.LastIndexOf('_') + 1)..];
                brick.Id = $"wall_course_{courseNumber}_{side}";
                if (course >= 2)
                    brick.Name = $"Wall course {courseNumber} brick ({side})";
                brick.ZMm = cavityBottom + (course + 0.5) * courseHeight;
                objects.Add(brick);
            }
        }

        foreach (var brick in roof)
        {
            brick.ZMm = cavityBottom + courseCount * courseHeight + brick.SizeZMm / 2.0;
            objects.Add(brick);
        }

        foreach (var brick in objects)
        {
            brick.XMm += centerX;
            brick.YMm += centerY;
        }
    }

    private static EnvironmentCustomObject RequireObject(List<EnvironmentCustomObject> objects, string id) =>
        objects.FirstOrDefault(obj => obj.Id == id) ?? throw new InvalidDataException($"The environment setup is missing '{id}'.");

    private static EnvironmentCustomObject[] RequireBrickGroup(List<EnvironmentCustomObject> objects, string prefix, int count)
    {
        var group = objects.Where(obj => obj.Id.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        return group.Length == count ? group : throw new InvalidDataException($"The brick cave template needs {count} bricks with IDs beginning '{prefix}'.");
    }
}
