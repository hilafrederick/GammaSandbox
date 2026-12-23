using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using VM = GammaSandbox.ViewModels.MainViewModel;

namespace GammaSandbox.Views;

// Millimetres in the schematic's X, -Z plane. Dimensions and coordinates in the
// inspector are physical inputs, never measurements of a projected rectangle.
internal readonly record struct PartRegion(Point Center, double Width, double Height, double Angle = 0)
{
    internal Rect Bounds
    {
        get
        {
            double c = Math.Abs(Math.Cos(Angle)), s = Math.Abs(Math.Sin(Angle));
            double w = c * Width + s * Height, h = s * Width + c * Height;
            return new Rect(Center.X - w / 2, Center.Y - h / 2, w, h);
        }
    }

    internal PartRegion Slice(double offsetZ, double width, double height) =>
        new(Center + Matrix.CreateRotation(Angle).Transform(new Point(0, -offsetZ)), width, height, Angle);

    // At true scale a full disc can leave a stratum smaller than a pixel.
    // Inspect a central section without changing either physical axis.
    internal Rect Detail => Height > 0 && Width > Height * 12
        ? (this with { Width = Height * 3 }).Bounds : Bounds;
}

internal sealed record SchematicPart(string Id, string Name, string Dimensions, string Material, string Coordinates,
    SetupSection Section, string Field, PartRegion Region, string? ObjectId = null, bool Enabled = true)
{
    public override string ToString() => Name;
}

internal sealed class SchematicParts
{
    internal readonly List<SchematicPart> Items = [];
    internal PartRegion Detector { get; }
    internal SchematicPart Source => Find("source") ?? new("source", "Source", "", "", "",
        SetupSection.Source, "", default, Enabled: false);
    internal SchematicPart? Find(string? id) =>
        Items.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    internal SchematicParts(SchematicModel2D model, Func<OrientedRegion2D, CoordinateFrame, PartRegion> canvasRegion)
    {
        var detector = model.DetectorBoundsMm;
        if (!detector.IsEmpty)
            Detector = canvasRegion(new(detector.Center, detector.Width, detector.Height),
                model.ActivePlaneSpec.Mode == SectionFrameMode.WorldSection
                    ? CoordinateFrame.WorldRightHandedZUpMm : CoordinateFrame.DetectorLocalMm);
        foreach (var part in model.Parts.OrderBy(p => p.Id != "source"))
            Items.Add(new(part.Id, part.Name, part.DimensionsText, part.MaterialKey,
                part.ProjectionTag is { } tag ? $"{part.CoordinatesText} · {tag}" : part.CoordinatesText,
                part.SetupTarget.Section, part.SetupTarget.PropertyName, canvasRegion(part.Region, part.ReferenceFrame),
                part.ObjectId ?? part.SetupTarget.CustomObjectId, part.IsEnabled && part.IsValid));
    }

    // The editor's -1 sentinel means to use the casing thickness. Resolve it
    // for the schematic without changing either the draft or the bounds solver.
    internal static SourceDisplayDimensions SourceDimensions(VM vm)
    {
        var d = SourceDisplayDimensions.From(vm);
        return vm.IsCoaxial || vm.WindowThicknessMm >= 0 ? d : d with
        {
            FrontWindowZ = vm.CrystalAxialLengthMm / 2 + vm.ReflectorThicknessMm + vm.EntranceWindowThicknessMm
        };
    }

    internal SchematicPart? Locate(ConfigurationIssue issue)
    {
        if (issue.CustomObjectId is { } id) return Find("object/" + id);
        return Items.FirstOrDefault(p => p.Section == issue.Section && p.Field == issue.Property) ??
            Find(issue.Property switch
            {
                nameof(VM.EnvironmentCavityHeightMm) => "cavity",
                nameof(VM.EnvironmentTableHeightMm) or nameof(VM.EnvironmentTableWidthMm) => "bench",
                nameof(VM.EnvironmentCeilingHeightM) => "room",
                nameof(VM.HeightMm) or nameof(VM.ThicknessMm) or nameof(VM.DetectorLengthMm) or nameof(VM.DetectorDensityGcm3) => "crystal",
                nameof(VM.WellDepthMm) => "well",
                nameof(VM.CoaxialCoreDepthMm) or nameof(VM.CoaxialBoreTipRadiusMm) => "bore",
                nameof(VM.MatrixFillHeightMm) or nameof(VM.MarinelliWellDepthMm) => "matrix",
                nameof(VM.EncapsulationBodyDiameterMm) => "source",
                _ => null
            });
    }

    internal SchematicParts(VM vm, SourceDisplayDimensions d, EnvironmentGeometryBounds env)
    {
        double tilt = vm.DetectorTiltThetaDeg * Math.PI / 180;
        var origin = new Point(vm.DetectorXMm, -vm.DetectorZMm);
        double length = vm.CrystalAxialLengthMm;
        double width = vm.IsRectangular ? vm.WidthMm : 2 * vm.DetectorRadiusMm;
        var crystal = new PartRegion(origin, width, length, tilt);
        var coax = vm.IsCoaxial ? CoaxialDisplayDimensions.From(vm) : null;
        double housingWidth = vm.IsRectangular ? width + vm.CasingThicknessMm * 2 : d.DetectorOuterRadius * 2;
        double optical = vm.ShowScintillatorOpticalControls ? vm.OpticalWindowThicknessMm : 0;
        double pmt = vm.ShowScintillatorOpticalControls && vm.EnablePmtBackscatter ? Math.Max(5, vm.PmtLengthMm) : 0;
        double bottom = coax?.CryostatBottom ?? -length / 2 - optical - pmt - vm.CasingThicknessMm;
        Detector = crystal.Slice((d.FrontWindowZ + bottom) / 2, housingWidth, d.FrontWindowZ - bottom);

        bool inWell = vm.IsWellType && vm.SourceInWell;
        double depth = Math.Min(length - 5, Math.Max(2, vm.WellDepthMm));
        double face = inWell ? length / 2 - depth : d.FrontWindowZ;
        double start = face + Math.Max(0, vm.StandoffDistanceMm) + vm.SourceZMm;
        double h = vm.IsVial ? d.VialHeight : vm.IsMarinelli ? d.MarinelliHeight : vm.EncapsulationEnabled ? d.BodyThickness : 0;
        double diameter = 2 * (vm.IsVial ? d.VialRadius : vm.IsMarinelli ? d.MarinelliRadius :
            vm.EncapsulationEnabled ? d.BodyRadius : d.DiskRadius);
        double center = start + h / 2 - (vm.IsMarinelli ? d.MarinelliDepth : 0);
        var source = new PartRegion(origin + Matrix.CreateRotation(tilt).Transform(new Point(vm.SourceXMm, -center)),
            diameter, h, tilt + vm.SourceTiltThetaDeg * Math.PI / 180);
        AddSource(vm, d, source, inWell);
        Items.Add(new("standoff", "Standoff", Mm(vm.StandoffDistanceMm), "",
            $"Detector +Z from {(inWell ? "well floor" : "front window")}, before source offsets",
            SetupSection.Source, nameof(VM.StandoffDistanceMm),
            crystal.Slice(face + vm.StandoffDistanceMm / 2, 0, Math.Max(0, vm.StandoffDistanceMm))));

        string placement = $"World XYZ ({vm.DetectorXMm:G8}, {vm.DetectorYMm:G8}, {vm.DetectorZMm:G8}) mm" +
            $" · tilt {vm.DetectorTiltThetaDeg:G6}° · azimuth {vm.DetectorAzimuthPhiDeg:G6}°";
        void DetectorPart(string id, string name, string size, string material, string field, PartRegion region) =>
            Items.Add(new(id, name, size, material, placement, SetupSection.Detector, field, region));

        DetectorPart("crystal", "Crystal", vm.IsRectangular
            ? $"W × H × T  {width:G8} × {vm.HeightMm:G8} × {length:G8} mm" : Cylinder(width, length),
            vm.DetectorMaterial, vm.IsRectangular ? nameof(VM.WidthMm) : nameof(VM.DetectorRadiusMm), crystal);
        if (coax != null || vm.CasingThicknessMm > 0)
            DetectorPart("housing", vm.IsCoaxial ? "Cryostat" : "Housing", $"Side wall {Mm(coax?.SideThickness ?? vm.CasingThicknessMm)}",
                "G4_Al", nameof(VM.CasingThicknessMm), Detector);
        double window = coax?.WindowThickness ?? vm.EntranceWindowThicknessMm;
        if (window > 0)
            DetectorPart("window", "Entrance window", Mm(window), vm.WindowMaterial, nameof(VM.WindowThicknessMm),
                crystal.Slice(d.FrontWindowZ - window / 2, housingWidth, window));
        double reflector = vm.ReflectorThicknessMm;
        if (vm.ShowScintillatorOpticalControls && reflector > 0)
            DetectorPart("reflector", "Front reflector", Mm(reflector), "MgO", nameof(VM.ReflectorThicknessMm),
                crystal.Slice((length + reflector) / 2, width + 2 * reflector, reflector));
        if (optical > 0)
            DetectorPart("optical", "Optical window", Mm(optical), vm.OpticalWindowMaterial, nameof(VM.OpticalWindowThicknessMm),
                crystal.Slice(-(length + optical) / 2, width + 2 * reflector, optical));
        if (pmt > 0)
            DetectorPart("pmt", "PMT base", $"Length {Mm(pmt)}", "Al / Fe / Ni", nameof(VM.PmtLengthMm),
                crystal.Slice(-(length + pmt) / 2 - optical, width + 2 * reflector, pmt));
        if (vm.IsWellType)
            DetectorPart("well", "Sample well", $"Ø{2 * vm.WellRadiusMm:G8} mm · depth {Mm(vm.WellDepthMm)}",
                $"Liner {vm.WellLinerMaterial} · {Mm(vm.WellLinerThicknessMm)}", nameof(VM.WellRadiusMm),
                crystal.Slice((length - depth) / 2, 2 * vm.WellRadiusMm, depth));
        if (vm.IsCoaxial)
        {
            DetectorPart("bore", "Rear bore", $"Ø{2 * vm.CoaxialCoreRadiusMm:G8} mm · depth {Mm(vm.CoaxialCoreDepthMm)}",
                "Vacuum", nameof(VM.CoaxialCoreRadiusMm),
                crystal.Slice((vm.CoaxialCoreDepthMm - length) / 2, 2 * vm.CoaxialCoreRadiusMm, vm.CoaxialCoreDepthMm));
            if (vm.CoaxialOuterDeadLayerMm > 0)
                DetectorPart("outer", "Front dead layer", Mm(vm.CoaxialOuterDeadLayerMm), vm.DetectorMaterial,
                    nameof(VM.CoaxialOuterDeadLayerMm), crystal.Slice((length + vm.CoaxialOuterDeadLayerMm) / 2,
                        2 * coax!.OuterRadius, vm.CoaxialOuterDeadLayerMm));
        }
        if (vm.UsesIndependentGeometry && vm.FrontDeadLayerMm > 0)
            DetectorPart("dead", "Front dead layer", Mm(vm.FrontDeadLayerMm), vm.DetectorMaterial, nameof(VM.FrontDeadLayerMm),
                crystal.Slice((length - vm.FrontDeadLayerMm) / 2, width, vm.FrontDeadLayerMm));
        AddEnvironment(vm, env);
    }

    private static string Mm(double n) => n is > 0 and < 1 ? $"{n * 1000:G8} µm" : $"{n:G8} mm";
    private static string Cylinder(double diameter, double length) => $"Ø{diameter:G8} mm × {Mm(length)}";

    private void AddSource(VM vm, SourceDisplayDimensions d, PartRegion source, bool inWell)
    {
        string frame = $"Detector-relative XYZ offsets ({vm.SourceXMm:G8}, {vm.SourceYMm:G8}, {vm.SourceZMm:G8}) mm" +
            $" · tilt {vm.SourceTiltThetaDeg:G6}° · azimuth {vm.SourceAzimuthPhiDeg:G6}°" +
            $"\nStandoff {Mm(vm.StandoffDistanceMm)} from {(inWell ? "well floor" : "front window")}";
        void Add(string id, string name, string size, string material, string field, PartRegion shape, string note = "") =>
            Items.Add(new(id, name, size, material, frame + note, SetupSection.Source, field, shape));
        string preset = nameof(VM.SelectedEncapsulationPresetIndex);
        string label = DetectorSchematicControl.SourceLabel(vm);
        if (vm.IsVial || vm.IsMarinelli)
        {
            Add("source", vm.IsVial ? "Vial" : "Marinelli", Cylinder(source.Width, source.Height) + $" · wall {Mm(d.Wall)}",
                vm.ContainerWallMaterial, vm.IsVial ? nameof(VM.VialDiameterMm) : nameof(VM.MarinelliVolumeMl), source);
            double fill = vm.IsVial ? d.FillHeight : Math.Max(1, vm.MatrixFillHeightMm);
            Add("matrix", label + " · sample", $"Fill {Mm(fill)} · {vm.SampleVolumeMl:G8} mL", vm.MatrixMaterial,
                vm.IsVial ? nameof(VM.VialFillVolumeMl) : nameof(VM.MarinelliVolumeMl),
                source.Slice((fill - source.Height) / 2 + d.Wall, source.Width - 2 * d.Wall, fill));
            return;
        }
        if (!vm.EncapsulationEnabled)
        {
            Add("source", label + " · emission disc", $"Ø{source.Width:G8} mm · zero thickness", "",
                nameof(VM.SourceDiskRadiusMm), source);
            return;
        }
        string CapsuleField(string field) => vm.IsCustomEncapsulation ? field : preset;
        string orientation = vm.EncapsulationInverted ? "\nInverted stack" : "";
        Add("source", label + (vm.IsCompositeFoilSource ? " · foil disc" : " · capsule"),
            Cylinder(source.Width, source.Height), vm.IsCompositeFoilSource ? "Composite foil" : vm.EncapsulationBodyMaterial,
            CapsuleField(nameof(VM.EncapsulationBodyDiameterMm)), source, orientation);

        PartRegion Layer(double fromFront, double width, double thickness) =>
            source.Slice((fromFront + thickness / 2 - source.Height / 2) * (vm.EncapsulationInverted ? -1 : 1), width, thickness);
        if (vm.IsCompositeFoilSource)
        {
            double z = source.Height;
            foreach (var layer in TypeMFoilDisk.Layers)
            {
                z -= layer.ThicknessMm;
                Add("foil/" + layer.Material, layer.Name, $"{Mm(layer.ThicknessMm)} thick · Ø{source.Width:G8} mm",
                    layer.Material, preset, Layer(z, source.Width, layer.ThicknessMm),
                    orientation + "\nFixed by the foil preset");
            }
            Add("active", "Emission plane", $"Ø{2*d.ActiveRadius:G8} mm · zero thickness", "", preset,
                Layer(TypeMFoilDisk.ActivePlaneFromFrontMm, 2*d.ActiveRadius, 0),
                orientation + $"\n{Mm(TypeMFoilDisk.ActivePlaneFromFrontMm)} from the foil front");
            return;
        }
        if (d.WindowThickness > 0)
            Add("cover", "Capsule window", Mm(d.WindowThickness), vm.EncapsulationWindowMaterial,
                CapsuleField(nameof(VM.EncapsulationWindowThicknessMm)), Layer(0, 2*d.InsertRadius, d.WindowThickness));
        Add("active", "Active deposit", Cylinder(2*d.ActiveRadius, d.ActiveThickness), vm.EncapsulationPlugMaterial,
            CapsuleField(nameof(VM.EncapsulationActiveThicknessMm)), Layer(d.WindowThickness, 2*d.ActiveRadius, d.ActiveThickness));
        double plug = source.Height - d.BackingThickness - d.WindowThickness - d.ActiveThickness;
        if (plug > 1e-8)
            Add("plug", "Capsule plug", Mm(plug), vm.EncapsulationPlugMaterial, CapsuleField(nameof(VM.SelectedEncapsulationPlugMaterialItem)),
                Layer(d.WindowThickness + d.ActiveThickness, 2*d.InsertRadius, plug));
        if (d.BackingThickness > 0)
            Add("backing", "Capsule backing", Mm(d.BackingThickness), vm.EncapsulationBackingMaterial,
                CapsuleField(nameof(VM.EncapsulationBackingThicknessMm)), Layer(source.Height - d.BackingThickness, 2*d.InsertRadius, d.BackingThickness));
    }

    private void AddEnvironment(VM vm, EnvironmentGeometryBounds e)
    {
        void Add(string id, string name, string dimensions, string material, string field,
            double x, double width, double bottom, double top) =>
            Items.Add(new(id, name, dimensions, material, $"World X {x:G8} mm · Z {bottom:G8} to {top:G8} mm",
                SetupSection.Environment, field, new(new(x, -(top + bottom)/2), width, top - bottom)));
        if (vm.IsShieldEnclosure)
        {
            double r = e.RequestedCavityRadiusMm;
            Add("cavity", "Shield cavity", Cylinder(2*r, e.RequestedCavityHeightMm), vm.AtmosphereDisplayName,
                nameof(VM.EnvironmentCavityRadiusMm), 0, 2*r, e.CavityZBotMm, e.CavityZTopMm);
            double t = 0;
            void Shell(string id, string name, double thickness, string material, string field)
            {
                if (thickness <= 0) return;
                t += thickness;
                Add(id, name, Mm(thickness), material, field, 0, 2*(r+t), e.CavityZBotMm-t, e.CavityZTopMm+t);
            }
            Shell("inner", "Inner liner", e.LinerCuMm, vm.EnvironmentCopperLinerMaterial, nameof(VM.EnvironmentCopperThicknessMm));
            Shell("liner", "Intermediate liner", e.LinerSnMm, vm.EnvironmentTinLinerMaterial, nameof(VM.EnvironmentTinThicknessMm));
            Shell("shield", "Shield", e.LeadThicknessMm, vm.EnvironmentShieldMaterial, nameof(VM.EnvironmentLeadThicknessMm));
        }
        if (vm.IsCountingRoom)
        {
            Add("bench", "Bench", $"{e.TableLengthXMm:G8} × {e.TableWidthYMm:G8} × {vm.EnvironmentTableThicknessMm:G8} mm",
                vm.EnvironmentTableMaterial, nameof(VM.EnvironmentTableThicknessMm), e.TableCenterXMm, e.TableLengthXMm,
                e.TableZBotMm, e.TableZTopMm);
            double t = e.RoomWallThicknessMm;
            Add("room", "Counting room", $"Wall at ±{e.RoomWallDistanceMm/1000:G8} m · {Mm(t)} thick",
                vm.EnvironmentWallMaterial, nameof(VM.EnvironmentRoomDistanceM), 0, 2*(e.RoomWallDistanceMm+t),
                e.RoomFloorZMm-t, e.RoomCeilingZMm+t);
        }
        foreach (var obj in vm.EnvironmentCustomObjects)
        {
            if (obj == null) continue;
            bool valid = EventDisplay3DControl.TryComputeCustomObjectWorldAabb(obj, out var lo, out var hi);
            var shape = EnvironmentObjectShapes.Normalize(obj.Shape);
            string size = shape switch
            {
                EnvironmentObjectShapes.Box => $"{obj.SizeXMm:G8} × {obj.SizeYMm:G8} × {obj.SizeZMm:G8} mm",
                EnvironmentObjectShapes.HollowBox => $"Outer {obj.OuterSizeXMm:G8} × {obj.OuterSizeYMm:G8} × {obj.OuterSizeZMm:G8} mm · wall {Mm(obj.WallThicknessMm)}",
                EnvironmentObjectShapes.Cylinder => $"R {obj.RadiusMm:G8} × H {obj.HeightMm:G8} mm",
                EnvironmentObjectShapes.Cone => $"R inner/outer {obj.InnerRadiusBottomMm:G8}/{obj.OuterRadiusBottomMm:G8} to {obj.InnerRadiusTopMm:G8}/{obj.OuterRadiusTopMm:G8} mm · H {Mm(obj.HeightMm)}",
                EnvironmentObjectShapes.Tube => $"R inner/outer {obj.InnerRadiusMm:G8}/{obj.OuterRadiusMm:G8} mm · H {Mm(obj.HeightMm)}",
                EnvironmentObjectShapes.Sphere => $"R inner/outer {obj.InnerRadiusMm:G8}/{obj.OuterRadiusMm:G8} mm",
                _ => "Unknown shape"
            };
            string view = DetectorSchematicControl.IsAlignedInXZPlane(obj, shape, out _, out _) ? "section" : "projection";
            string state = !obj.IsEnabled ? " · disabled" : !valid ? " · invalid" : "";
            string name = string.IsNullOrWhiteSpace(obj.Name) ? obj.Id : obj.Name;
            Items.Add(new("object/" + obj.Id, name + state, $"{shape.Replace('_', ' ')} · {size}", obj.MaterialId,
                $"World XYZ ({obj.XMm:G8}, {obj.YMm:G8}, {obj.ZMm:G8}) mm · {view}\nRotation XYZ ({obj.RotXDeg:G6}, {obj.RotYDeg:G6}, {obj.RotZDeg:G6})°\n{obj.Id}",
                SetupSection.Environment, "SelectedCustomObject.XMm",
                new(new((lo.X + hi.X)/2, -(lo.Z + hi.Z)/2), hi.X - lo.X, hi.Z - lo.Z), obj.Id, obj.IsEnabled && valid));
        }
    }
}
