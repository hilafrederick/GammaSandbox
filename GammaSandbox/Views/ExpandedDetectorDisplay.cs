using System;
using System.Numerics;
using Avalonia.Media;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class EventDisplay3DControl
{
    private void BakeExpandedCoaxial(CachedStaticScene scene, MainViewModel vm, Matrix4x4 transform)
    {
        float r = (float)vm.DetectorRadiusMm, h = (float)vm.DetectorLengthMm, t = (float)vm.CoaxialOuterDeadLayerMm;
        var dimensions = CoaxialDisplayDimensions.From(vm);
        float rear = -h / 2, top = h / 2, outerTop = (float)dimensions.OuterCrystalTop;
        float cupR = (float)dimensions.CupRadius, cupBot = (float)dimensions.CupBottomZ, hookBot = (float)dimensions.HookBottomZ;
        var dead = Color.FromArgb(26, 100, 116, 139);
        var cuBase = vm.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(180, 83, 9);
        var copper = Color.FromArgb(65, cuBase.R, cuBase.G, cuBase.B);
        var (active, penKey) = GetCrystalThemeColors(vm);

        void Cylinder(float radius, float z1, float z2, Color color, bool cap = true, bool bottomCap = true) =>
            BakeCylinderFacets(scene, radius, z1, z2, color, null, cap, bottomCap, 32, transform);

        if (ShowHousing)
        {
            BakeCoaxialHousing(scene, vm, transform);
            Cylinder(cupR, cupBot, outerTop, copper, false);
            Cylinder(cupR, hookBot, cupBot, copper);
        }
        if (!ShowCrystal) return;

        float bullet = (float)vm.CoaxialBulletRadiusMm, centerR = r - bullet, centerZ = top - bullet;
        void Profile(float radius, float curve, float boreRadius, Color color)
        {
            Cylinder(radius, rear, centerZ, color, false, false);
            BakeFrustumFacets(scene, boreRadius, radius, rear, rear, color, null, 32, transform);
            float previousR = radius, previousZ = centerZ;
            for (int i = 1; i <= 16; i++)
            {
                double a = i * Math.PI / 32;
                float currentR = centerR + curve * (float)Math.Cos(a), currentZ = centerZ + curve * (float)Math.Sin(a);
                BakeFrustumFacets(scene, previousR, currentR, previousZ, currentZ, color, null, 32, transform);
                previousR = currentR;
                previousZ = currentZ;
            }
            Cylinder(centerR, previousZ, previousZ, color);
        }
        Profile(r + t, bullet + t, (float)vm.CoaxialCoreRadiusMm, dead);
        Profile(r, bullet, (float)(vm.CoaxialCoreRadiusMm + vm.CoaxialInnerDeadLayerMm), active);

        void Bore(float radius, float depth, float round, Color color)
        {
            float apex = rear + depth, chord = apex - round + (float)Math.Sqrt(round * round - radius * radius);
            Cylinder(radius, rear, chord, color, false, false);
            float previousR = radius, previousZ = chord;
            for (int i = 1; i <= 16; i++)
            {
                float currentR = radius * (1 - i / 16f), currentZ = apex - round + (float)Math.Sqrt(round * round - currentR * currentR);
                BakeFrustumFacets(scene, previousR, currentR, previousZ, currentZ, color, null, 24, transform);
                previousR = currentR;
                previousZ = currentZ;
            }
        }
        float inner = (float)vm.CoaxialInnerDeadLayerMm;
        Bore((float)vm.CoaxialCoreRadiusMm + inner, (float)vm.CoaxialCoreDepthMm + inner, (float)vm.CoaxialBoreTipRadiusMm + inner, dead);
        Bore((float)vm.CoaxialCoreRadiusMm, (float)vm.CoaxialCoreDepthMm, (float)vm.CoaxialBoreTipRadiusMm, Color.FromArgb(35, 15, 23, 42));
        Cylinder((float)vm.CoaxialContactPinRadiusMm, rear, rear + (float)vm.CoaxialContactPinLengthMm, copper);
        BakeCylinderFacets(scene, r, rear, centerZ, Color.FromArgb(0, 0, 0, 0), penKey, false, false, 32, transform);
    }

    private void BakeIndependentDetector(CachedStaticScene scene, MainViewModel vm, Matrix4x4 transform)
    {
        float x = (float)(vm.IsRectangular ? vm.WidthMm / 2 : vm.DetectorRadiusMm);
        float y = (float)(vm.IsRectangular ? vm.HeightMm / 2 : vm.DetectorRadiusMm);
        float h = (float)(vm.IsRectangular ? vm.ThicknessMm : vm.DetectorLengthMm);
        float c = (float)vm.CasingThicknessMm, w = (float)(vm.WindowThicknessMm >= 0 ? vm.WindowThicknessMm : c);
        var houseBase = vm.ColorSettings?.HousingColor ?? Color.FromRgb(148, 163, 184);
        var passive = Color.FromArgb(24, houseBase.R, houseBase.G, houseBase.B);
        var dead = Color.FromArgb(22, 100, 116, 139);
        var (active, penKey) = GetCrystalThemeColors(vm);

        void Body(float hx, float hy, float z1, float z2, Color color, PenKey? edge = null, bool cap = true)
        {
            if (vm.IsRectangular) BakeBoxFacets(scene, -hx, hx, -hy, hy, z1, z2, color, edge, transform);
            else BakeCylinderFacets(scene, hx, z1, z2, color, edge, cap, true, 32, transform);
        }
        void Ring(float outer, float inner, float z, Color color) =>
            BakeFrustumFacets(scene, outer, inner, z, z, color, null, 32, transform);

        float well = (float)vm.WellRadiusMm, liner = (float)vm.WellLinerThicknessMm, bottom = h / 2 - (float)vm.WellDepthMm;
        if (ShowHousing)
        {
            Body(x + c, y + c, -h / 2 - c, h / 2 + w, passive, null, !vm.IsWellType);
            if (vm.IsWellType)
            {
                Ring(x + c, well, h / 2 + w, passive);
                BakeCylinderFacets(scene, well, bottom, h / 2 + w, Color.FromArgb(60, 148, 163, 184), null, false, true, 32, transform);
                BakeCylinderFacets(scene, well + liner, bottom - liner, h / 2 + w, passive, null, false, true, 32, transform);
            }
        }
        if (ShowCrystal)
        {
            Body(x, y, -h / 2, h / 2, dead, null, !vm.IsWellType);
            float ax = x - (float)vm.SideDeadLayerMm, ay = y - (float)vm.SideDeadLayerMm;
            float z1 = -h / 2 + (float)vm.RearDeadLayerMm, z2 = h / 2 - (float)vm.FrontDeadLayerMm;
            Body(ax, ay, z1, z2, active, vm.IsRectangular ? penKey : null, !vm.IsWellType);
            if (vm.IsWellType)
            {
                Ring(ax, well + liner + (float)vm.FrontDeadLayerMm, z2, active);
                BakeCylinderFacets(scene, well + liner + (float)vm.FrontDeadLayerMm, bottom - liner - (float)vm.FrontDeadLayerMm, z2, dead, null, false, true, 32, transform);
            }
            if (!vm.IsRectangular)
            {
                BakeCylinderFacets(scene, ax, z1, z2, Color.FromArgb(0, 0, 0, 0), penKey, false, false, 32, transform);
            }
        }
    }
}
