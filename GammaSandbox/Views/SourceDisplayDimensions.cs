using System;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

// Shared millimetre dimensions for both renderers, following DetectorConstruction.cc.
// Screen-space markers and strokes are deliberately kept out of this physical model.
internal sealed record SourceDisplayDimensions
{
    public double FrontWindowZ { get; init; }
    public double DetectorOuterRadius { get; init; }
    public double DiskRadius { get; init; }
    public double Wall { get; init; }
    public double VialRadius { get; init; }
    public double VialHeight { get; init; }
    public double FillHeight { get; init; }
    public double MarinelliCavityRadius { get; init; }
    public double MarinelliRadius { get; init; }
    public double MarinelliDepth { get; init; }
    public double MarinelliHeight { get; init; }
    public double BodyRadius { get; init; }
    public double BodyThickness { get; init; }
    public double InsertRadius { get; init; }
    public double ActiveRadius { get; init; }
    public double ActiveThickness { get; init; }
    public double WindowThickness { get; init; }
    public double BackingThickness { get; init; }

    public static SourceDisplayDimensions From(MainViewModel vm)
    {
        double diskRadius = vm.SourceDiskRadiusMm > 0 ? vm.SourceDiskRadiusMm : 2.5;
        if (vm.IsWellType && vm.SourceInWell)
            diskRadius = Math.Max(0.5, Math.Min(diskRadius, Math.Max(1, vm.WellRadiusMm) - 0.5));
        double wall = Math.Max(0.5, vm.ContainerWallMm);
        double vialRadius = Math.Max(wall + 1, vm.VialOuterRadiusMm);
        if (vm.IsWellType && vm.SourceInWell && vialRadius >= vm.WellRadiusMm)
            vialRadius = Math.Max(wall + 0.5, vm.WellRadiusMm - 0.2);
        double vialHeight = Math.Max(2 * wall + 2, vm.VialHeightMm);
        double outer = vm.CrystalBoundingRadiusMm + vm.ReflectorThicknessMm + vm.CasingThicknessMm;
        double front = vm.CrystalAxialLengthMm / 2 + vm.ReflectorThicknessMm + vm.WindowThicknessMm;
        if (vm.IsCoaxial)
        {
            outer = vm.CrystalBoundingRadiusMm + Math.Max(0, vm.CoaxialOuterDeadLayerMm) + 0.8 + 6.2 + vm.CasingThicknessMm;
            front = vm.CrystalAxialLengthMm / 2 + Math.Max(0, vm.CoaxialOuterDeadLayerMm)
                + (vm.UsesExpandedCoaxial ? 0 : 0.06) + 6.5
                + (vm.WindowThicknessMm > 0.001 ? vm.WindowThicknessMm : 0.9);
        }
        double cavity = outer + Math.Max(0.5, vm.MarinelliAnnularGapMm);
        double depth = Math.Max(10, vm.MarinelliWellDepthMm);
        double bodyRadius = Math.Max(1, vm.EncapsulationBodyDiameterMm / 2);
        double insertRadius = Math.Max(0.5, Math.Min(bodyRadius - 0.2, vm.EncapsulationWellDiameterMm / 2));
        double active = Math.Max(0.01, vm.EncapsulationActiveThicknessMm);
        double window = Math.Max(0, vm.EncapsulationWindowThicknessMm);
        double backing = Math.Max(0, vm.EncapsulationBackingThicknessMm);
        double body = Math.Max(0.5, vm.EncapsulationBodyThicknessMm);
        if (window + active + backing > body) body = window + active + backing + 0.1;
        if (vm.IsCompositeFoilSource)
        {
            body = GammaSandbox.Models.TypeMFoilDisk.ThicknessMm;
            active = 0;
            window = GammaSandbox.Models.TypeMFoilDisk.ActivePlaneFromFrontMm;
            backing = body - window;
            insertRadius = bodyRadius;
        }
        return new SourceDisplayDimensions
        {
            FrontWindowZ = front, DetectorOuterRadius = outer, DiskRadius = diskRadius, Wall = wall,
            VialRadius = vialRadius, VialHeight = vialHeight,
            FillHeight = Math.Min(vialHeight - 2 * wall, Math.Max(1, vm.MatrixFillHeightMm)),
            MarinelliCavityRadius = cavity, MarinelliDepth = depth,
            MarinelliRadius = Math.Max(cavity + 2 * wall + 5, vm.MarinelliOuterRadiusMm),
            MarinelliHeight = Math.Max(depth + 15, vm.MarinelliTotalHeightMm),
            BodyRadius = bodyRadius, BodyThickness = body, InsertRadius = insertRadius,
            ActiveRadius = vm.IsCompositeFoilSource ? vm.EncapsulationActiveDiameterMm / 2
                : Math.Max(0.2, Math.Min(insertRadius - 0.1, vm.EncapsulationActiveDiameterMm / 2)),
            ActiveThickness = active, WindowThickness = window, BackingThickness = backing
        };
    }
}
