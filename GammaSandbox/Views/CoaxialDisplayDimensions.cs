using System;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

// The native coaxial inputs describe the active Ge base cylinder. The mantle
// and front dead layer extend outside it; standoff starts at the cryostat window.
internal sealed record CoaxialDisplayDimensions
{
    public double OuterRadius { get; init; }
    public double OuterCrystalTop { get; init; }
    public double CopperThickness { get; init; }
    public double CupLength { get; init; }
    public double CupBottom { get; init; }
    public double CupRadius => OuterRadius + CopperThickness;
    public double CupBottomZ => OuterCrystalTop - CupLength;
    public double HookBottomZ => CupBottomZ - CupBottom;
    public double VacuumRadius => CupRadius + 6.2;
    public double VacuumTop => OuterCrystalTop + 6.5;
    public double VacuumBottom => HookBottomZ - 25;
    public double SideThickness { get; init; }
    public double WindowThickness { get; init; }
    public double CryostatRadius => VacuumRadius + SideThickness;
    public double FrontWindowZ => VacuumTop + WindowThickness;
    public double CryostatBottom => VacuumBottom - SideThickness;

    public static CoaxialDisplayDimensions From(MainViewModel vm) => new()
    {
        OuterRadius = vm.CrystalBoundingRadiusMm + Math.Max(0, vm.CoaxialOuterDeadLayerMm),
        OuterCrystalTop = vm.CrystalAxialLengthMm / 2 + Math.Max(0, vm.CoaxialOuterDeadLayerMm),
        CopperThickness = vm.CoaxialCopperCupThicknessMm > .001 ? vm.CoaxialCopperCupThicknessMm : .8,
        CupLength = vm.CoaxialCopperCupLengthMm > .001 ? vm.CoaxialCopperCupLengthMm : Math.Max(vm.CrystalAxialLengthMm + 35, 105),
        CupBottom = vm.CoaxialCopperCupBottomMm > .001 ? vm.CoaxialCopperCupBottomMm : 3,
        SideThickness = Math.Max(.1, vm.CasingThicknessMm),
        WindowThickness = Math.Max(.1, vm.WindowThicknessMm < 0 ? Math.Max(0, vm.CasingThicknessMm) : vm.WindowThicknessMm)
    };
}
