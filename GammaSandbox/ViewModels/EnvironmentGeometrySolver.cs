using System;
using GammaSandbox.Views;

namespace GammaSandbox.ViewModels
{
    /// <summary>
    /// Shared geometric envelope and overlap/clearance bounds computed directly from
    /// physical detector, source, shield cavity, and counting room parameters.
    /// Used consistently by ConfigurationValidation, 2D Schematic, and 3D Event Display.
    /// </summary>
    public readonly record struct EnvironmentGeometryBounds(
        double DetectorOuterRadiusMm,
        double ContentRadialExtentMm,
        double ContentZMinMm,
        double ContentZMaxMm,
        double CavityCenterZMm,
        double ShieldClearanceMm,
        double MinCavityRadiusMm,
        double MinCavityHeightMm,
        double RequestedCavityRadiusMm,
        double RequestedCavityHeightMm,
        double CavityZBotMm,
        double CavityZTopMm,
        double LinerCuMm,
        double LinerSnMm,
        double LeadThicknessMm,
        double ShieldOuterRadiusMm,
        double ShieldZBotMm,
        double ShieldZTopMm,
        bool HasCavityRadiusOverlap,
        bool HasCavityHeightOverlap,
        double TableCenterXMm,
        double TableLengthXMm,
        double TableWidthYMm,
        double TableZBotMm,
        double TableZTopMm,
        double RoomFloorZMm,
        double RoomCeilingZMm,
        double RoomWallDistanceMm,
        double RoomWallThicknessMm,
        double MinTableWidthMm,
        double MinRoomWallDistanceMm,
        double MinCeilingHeightMm,
        bool HasTableHeightOverlap,
        bool HasTableWidthOverlap,
        bool HasRoomWallOverlap,
        bool HasRoomCeilingOverlap)
    {
        public bool HasShieldOverlap => HasCavityRadiusOverlap || HasCavityHeightOverlap;
        public bool HasCountingRoomOverlap => HasTableHeightOverlap || HasTableWidthOverlap || HasRoomWallOverlap || HasRoomCeilingOverlap;
    }

    internal static class EnvironmentGeometrySolver
    {
        public const double ShieldClearanceMm = 1.0;
        public const double TableToRoomClearanceMm = 20.0;
        public const double AssemblyToCeilingClearanceMm = 20.0;

        public static EnvironmentGeometryBounds Compute(MainViewModel vm)
        {
            var srcDims = SourceDisplayDimensions.From(vm);

            double rCryst = vm.IsRectangular
                ? Math.Sqrt(vm.WidthMm * vm.WidthMm + vm.HeightMm * vm.HeightMm) / 2.0
                : Math.Max(5.0, vm.CrystalBoundingRadiusMm);
            double lCryst = vm.IsRectangular ? vm.ThicknessMm : Math.Max(10.0, vm.CrystalAxialLengthMm);
            double tRef = Math.Max(0.0, vm.ReflectorThicknessMm);
            double tCas = Math.Max(0.0, vm.CasingThicknessMm);
            double tLg = vm.IsScintillator ? Math.Max(0.0, vm.OpticalWindowThicknessMm) : 0.0;
            bool enablePmt = vm.IsScintillator && vm.EnablePmtBackscatter;
            double lPmt = enablePmt ? Math.Max(5.0, vm.PmtLengthMm) : 0.0;

            double rDetLocal;
            double zDetBotLocal;
            double zFrontWinLocal;
            if (vm.IsCoaxial)
            {
                var coax = CoaxialDisplayDimensions.From(vm);
                rDetLocal = coax.CryostatRadius;
                zDetBotLocal = coax.CryostatBottom;
                zFrontWinLocal = coax.FrontWindowZ;
            }
            else
            {
                rDetLocal = rCryst + tRef + tCas;
                zDetBotLocal = Math.Min(-lCryst / 2.0 - tLg - lPmt - tCas, -lCryst / 2.0 - tRef - tCas);
                zFrontWinLocal = srcDims.FrontWindowZ;
            }

            double standoff = Math.Max(0.0, vm.StandoffDistanceMm);
            bool inWell = vm.IsWellType && vm.SourceInWell;
            double dWell = Math.Min(lCryst - 5.0, Math.Max(2.0, vm.WellDepthMm));

            double rSrcLocal;
            double zSrcBotLocal;
            double zSrcTopLocal;
            if (vm.SourceGeometry == "cylinder_vial")
            {
                rSrcLocal = srcDims.VialRadius;
                zSrcBotLocal = (inWell ? (zFrontWinLocal - dWell + standoff) : (zFrontWinLocal + standoff)) + vm.SourceZMm;
                zSrcTopLocal = zSrcBotLocal + srcDims.VialHeight;
            }
            else if (vm.SourceGeometry == "marinelli")
            {
                rSrcLocal = Math.Max(rDetLocal + 10.0, srcDims.MarinelliRadius);
                double zMarCeil = zFrontWinLocal + standoff + vm.SourceZMm;
                zSrcBotLocal = zMarCeil - srcDims.MarinelliDepth;
                zSrcTopLocal = zSrcBotLocal + srcDims.MarinelliHeight;
            }
            else if (vm.EncapsulationEnabled)
            {
                rSrcLocal = srcDims.BodyRadius;
                zSrcBotLocal = (inWell ? (zFrontWinLocal - dWell + standoff) : (zFrontWinLocal + standoff)) + vm.SourceZMm;
                zSrcTopLocal = zSrcBotLocal + srcDims.BodyThickness;
            }
            else
            {
                rSrcLocal = srcDims.DiskRadius;
                zSrcBotLocal = (inWell ? (zFrontWinLocal - dWell + standoff) : (zFrontWinLocal + standoff)) + vm.SourceZMm;
                zSrcTopLocal = zSrcBotLocal;
            }

            // Local shield reference center matches DetectorConstruction::ComputeEnvironmentBounds().
            double zLocalMin = Math.Min(zDetBotLocal, zSrcBotLocal);
            double zLocalMax = Math.Max(zFrontWinLocal, zSrcTopLocal);
            double cavityCenterZ = 0.5 * (zLocalMin + zLocalMax);

            // Transform both detector and source bounding cylinders to world coordinates
            // so detector tilt and position shifts are accounted for in overlap checks.
            double detTiltRad = vm.DetectorTiltThetaDeg * Math.PI / 180.0;
            double sinT = Math.Sin(detTiltRad);
            double cosT = Math.Cos(detTiltRad);
            double detX = vm.DetectorXMm;
            double detY = vm.DetectorYMm;
            double detZ = vm.DetectorZMm;

            double rWorldMax = 0.0;
            double zWorldMin = double.PositiveInfinity;
            double zWorldMax = double.NegativeInfinity;

            void AccumulateCylinder(double cx, double cy, double r, double z0, double z1)
            {
                const int samples = 16;
                double[] zs = { z0, z1 };
                foreach (double lz in zs)
                {
                    for (int i = 0; i < samples; i++)
                    {
                        double angle = (2.0 * Math.PI * i) / samples;
                        double lx = cx + r * Math.Cos(angle);
                        double ly = cy + r * Math.Sin(angle);
                        double wx = detX + lx * cosT + lz * sinT;
                        double wy = detY + ly;
                        double wz = detZ - lx * sinT + lz * cosT;
                        double rho = Math.Sqrt(wx * wx + wy * wy);
                        if (rho > rWorldMax) rWorldMax = rho;
                        if (wz < zWorldMin) zWorldMin = wz;
                        if (wz > zWorldMax) zWorldMax = wz;
                    }
                }
            }

            AccumulateCylinder(0.0, 0.0, rDetLocal, zDetBotLocal, zFrontWinLocal);
            AccumulateCylinder(vm.SourceXMm, vm.SourceYMm, rSrcLocal, zSrcBotLocal, zSrcTopLocal);

            double minCavityRadius = Math.Max(1.0, rWorldMax + ShieldClearanceMm);
            double halfSpanDown = cavityCenterZ - (zWorldMin - ShieldClearanceMm);
            double halfSpanUp = (zWorldMax + ShieldClearanceMm) - cavityCenterZ;
            double minCavityHeight = Math.Max(2.0, 2.0 * Math.Max(halfSpanDown, halfSpanUp));

            bool isShield = vm.IsShieldEnclosure;
            double reqRCav = vm.EnvironmentCavityRadiusMm;
            double reqHCav = vm.EnvironmentCavityHeightMm;
            double rCav = isShield ? Math.Max(0.0, reqRCav) : minCavityRadius;
            double hCav = isShield ? Math.Max(0.0, reqHCav) : minCavityHeight;
            double zCavBot = cavityCenterZ - 0.5 * hCav;
            double zCavTop = cavityCenterZ + 0.5 * hCav;

            double tCu = isShield ? Math.Max(0.0, vm.EnvironmentCopperThicknessMm) : 0.0;
            double tSn = isShield ? Math.Max(0.0, vm.EnvironmentTinThicknessMm) : 0.0;
            double tPb = isShield ? Math.Max(0.0, vm.EnvironmentLeadThicknessMm) : 0.0;
            double tShell = tCu + tSn + tPb;

            double rShieldOuter = rCav + tShell;
            double zShieldBot = zCavBot - tShell;
            double zShieldTop = zCavTop + tShell;

            bool hasCavityRadiusOverlap = isShield && (!double.IsFinite(reqRCav) || reqRCav < minCavityRadius);
            bool hasCavityHeightOverlap = isShield && (!double.IsFinite(reqHCav) || reqHCav < minCavityHeight);

            // Counting Room & Bench geometry (honest requested values for validation & preview)
            bool isRoom = vm.IsCountingRoom;
            double tTable = vm.EnvironmentTableThicknessMm;
            double wTable = vm.EnvironmentTableWidthMm;
            double tableHeight = vm.EnvironmentTableHeightMm;
            double roomDistMm = vm.EnvironmentRoomDistanceM * 1000.0;
            double ceilingHeightMm = vm.EnvironmentCeilingHeightM * 1000.0;
            double wallThickMm = vm.EnvironmentWallThicknessMm;

            bool isLyingDown = Math.Abs(detTiltRad - Math.PI / 2.0) < 0.25;
            double tableCenterX = 0.0;
            double tableLengthX = Math.Max(0.0, wTable);
            double tableWidthY = Math.Max(0.0, wTable);
            double zTableTop;
            double zContentTop = Math.Max(zWorldMax, isShield ? zShieldTop : zWorldMax);

            bool hasAccessoryBounds = false;
            double accMinX = 0.0, accMaxX = 0.0;
            double accMinY = 0.0, accMaxY = 0.0;
            double accMinZ = 0.0, accMaxZ = 0.0;
            if (vm.EnvironmentCustomObjects != null)
            {
                foreach (var obj in vm.EnvironmentCustomObjects)
                {
                    if (obj is not { IsEnabled: true, IsPresetObject: true, IsAccessoryObject: true }) continue;
                    var bounds = EnvironmentObjectGeometry.GetCustomObjectBounds(obj);
                    if (!hasAccessoryBounds)
                    {
                        hasAccessoryBounds = true;
                        accMinX = bounds.Min.X;
                        accMaxX = bounds.Max.X;
                        accMinY = bounds.Min.Y;
                        accMaxY = bounds.Max.Y;
                        accMinZ = bounds.Min.Z;
                        accMaxZ = bounds.Max.Z;
                    }
                    else
                    {
                        accMinX = Math.Min(accMinX, bounds.Min.X);
                        accMaxX = Math.Max(accMaxX, bounds.Max.X);
                        accMinY = Math.Min(accMinY, bounds.Min.Y);
                        accMaxY = Math.Max(accMaxY, bounds.Max.Y);
                        accMinZ = Math.Min(accMinZ, bounds.Min.Z);
                        accMaxZ = Math.Max(accMaxZ, bounds.Max.Z);
                    }
                }
            }

            if (isShield)
            {
                zTableTop = zShieldBot - 1.0;
            }
            else if (isLyingDown)
            {
                zTableTop = zWorldMin - 2.0;
                tableCenterX = lCryst * 0.25 + Math.Max(0.0, standoff) * 0.5;
            }
            else
            {
                zTableTop = zWorldMin - 2.0;
            }

            if (!isShield && hasAccessoryBounds)
            {
                zTableTop = Math.Min(zTableTop, accMinZ - 2.0);
                zContentTop = Math.Max(zContentTop, accMaxZ);
            }

            double zTableBot = zTableTop - Math.Max(0.0, tTable);
            double zFloor = zTableTop - Math.Max(0.0, tableHeight);
            double zCeiling = zFloor + Math.Max(0.0, ceilingHeightMm);

            double minTableWidth = isShield
                ? 2.0 * rShieldOuter
                : (isLyingDown ? Math.Max(2.0 * rWorldMax, lCryst + Math.Max(0.0, standoff)) : 2.0 * rWorldMax);

            double effectiveTableLengthX = isShield ? Math.Max(tableLengthX, 2.0 * rShieldOuter + 100.0) : tableLengthX;
            double effectiveTableWidthY = isShield ? Math.Max(tableWidthY, 2.0 * rShieldOuter + 100.0) : tableWidthY;
            if (!isShield && isLyingDown)
            {
                effectiveTableLengthX = Math.Max(tableLengthX, lCryst + Math.Max(0.0, standoff) + 300.0);
            }
            if (!isShield && hasAccessoryBounds)
            {
                double xLo = Math.Min(tableCenterX - 0.5 * effectiveTableLengthX, accMinX - 50.0);
                double xHi = Math.Max(tableCenterX + 0.5 * effectiveTableLengthX, accMaxX + 50.0);
                tableCenterX = 0.5 * (xLo + xHi);
                effectiveTableLengthX = xHi - xLo;
                double halfY = Math.Max(Math.Abs(accMinY), Math.Abs(accMaxY)) + 50.0;
                effectiveTableWidthY = Math.Max(effectiveTableWidthY, 2.0 * halfY);
            }

            double minHalfX = Math.Abs(tableCenterX) + effectiveTableLengthX / 2.0 + TableToRoomClearanceMm;
            double minHalfY = effectiveTableWidthY / 2.0 + TableToRoomClearanceMm;
            double accRadialOuter = (!isShield && hasAccessoryBounds)
                ? Math.Max(Math.Max(Math.Abs(accMinX), Math.Abs(accMaxX)), Math.Max(Math.Abs(accMinY), Math.Abs(accMaxY)))
                : 0.0;
            double radialContentOuter = Math.Max(isShield ? Math.Max(rShieldOuter, rWorldMax) : rWorldMax, accRadialOuter);
            double minRoomWallDist = Math.Max(Math.Max(minHalfX, minHalfY), radialContentOuter + TableToRoomClearanceMm);
            double minCeilingHeight = (zContentTop - zFloor) + AssemblyToCeilingClearanceMm;

            bool hasTableHeightOverlap = vm.SurroundingsMode != "open_atmosphere" &&
                (!double.IsFinite(tableHeight) || !double.IsFinite(tTable) || tableHeight <= tTable);
            bool hasTableWidthOverlap = isRoom && (!double.IsFinite(wTable) || wTable < minTableWidth);
            bool hasRoomWallOverlap = isRoom && (!double.IsFinite(roomDistMm) || roomDistMm < minRoomWallDist);
            bool hasRoomCeilingOverlap = isRoom && (!double.IsFinite(ceilingHeightMm) || ceilingHeightMm < minCeilingHeight);

            return new EnvironmentGeometryBounds(
                DetectorOuterRadiusMm: rDetLocal,
                ContentRadialExtentMm: rWorldMax,
                ContentZMinMm: zWorldMin,
                ContentZMaxMm: zWorldMax,
                CavityCenterZMm: cavityCenterZ,
                ShieldClearanceMm: ShieldClearanceMm,
                MinCavityRadiusMm: minCavityRadius,
                MinCavityHeightMm: minCavityHeight,
                RequestedCavityRadiusMm: rCav,
                RequestedCavityHeightMm: hCav,
                CavityZBotMm: zCavBot,
                CavityZTopMm: zCavTop,
                LinerCuMm: tCu,
                LinerSnMm: tSn,
                LeadThicknessMm: tPb,
                ShieldOuterRadiusMm: rShieldOuter,
                ShieldZBotMm: zShieldBot,
                ShieldZTopMm: zShieldTop,
                HasCavityRadiusOverlap: hasCavityRadiusOverlap,
                HasCavityHeightOverlap: hasCavityHeightOverlap,
                TableCenterXMm: tableCenterX,
                TableLengthXMm: effectiveTableLengthX,
                TableWidthYMm: effectiveTableWidthY,
                TableZBotMm: zTableBot,
                TableZTopMm: zTableTop,
                RoomFloorZMm: zFloor,
                RoomCeilingZMm: zCeiling,
                RoomWallDistanceMm: Math.Max(0.0, roomDistMm),
                RoomWallThicknessMm: Math.Max(0.0, wallThickMm),
                MinTableWidthMm: minTableWidth,
                MinRoomWallDistanceMm: minRoomWallDist,
                MinCeilingHeightMm: minCeilingHeight,
                HasTableHeightOverlap: hasTableHeightOverlap,
                HasTableWidthOverlap: hasTableWidthOverlap,
                HasRoomWallOverlap: hasRoomWallOverlap,
                HasRoomCeilingOverlap: hasRoomCeilingOverlap);
        }
    }
}
