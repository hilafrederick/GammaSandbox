using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GammaSandbox.Models;

namespace GammaSandbox.Scene;

/// <summary>
/// Shared, UI-framework-independent custom environment object transforms, shape checks,
/// double/float world bounds and base color decisions extracted from EventDisplay3DControl.
/// </summary>
public static class CustomObjectGeometry
{
    public static bool HasEnabledObjects(IEnumerable<EnvironmentCustomObject?>? objects) =>
        objects != null && objects.Any(o => o != null && o.IsEnabled);

    public static RigidTransform3D BuildTransform(
        double xMm, double yMm, double zMm,
        double rotXDeg, double rotYDeg, double rotZDeg)
    {
        var rot = Mat3D.FromIntrinsicZYXDeg(rotXDeg, rotYDeg, rotZDeg);
        return new RigidTransform3D(new Vec3D(xMm, yMm, zMm), rot);
    }

    public static RigidTransform3D BuildTransform(EnvironmentCustomObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return BuildTransform(obj.XMm, obj.YMm, obj.ZMm, obj.RotXDeg, obj.RotYDeg, obj.RotZDeg);
    }

    public static RigidTransform3D BuildTransform(in CustomObjectGeometryInput input) =>
        BuildTransform(
            input.WorldPositionMm.X, input.WorldPositionMm.Y, input.WorldPositionMm.Z,
            input.RotXDeg, input.RotYDeg, input.RotZDeg);

    /// <summary>
    /// Single shared local-to-world row-vector matrix matching Geant4 intrinsic Euler Z-Y-X:
    /// R = Rz(RotZDeg) * Ry(RotYDeg) * Rx(RotXDeg), followed by translation (XMm, YMm, ZMm).
    /// </summary>
    public static Matrix4x4 BuildTransformMatrix(EnvironmentCustomObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return BuildTransform(obj).ToRowVectorMatrix4x4();
    }

    public static Matrix4x4 BuildTransformMatrix(in CustomObjectGeometryInput input) =>
        BuildTransform(in input).ToRowVectorMatrix4x4();

    public static bool HasRenderableShape(EnvironmentCustomObject? obj, out string normalizedShape)
    {
        normalizedShape = string.Empty;
        if (obj == null) return false;

        var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
        return HasRenderableShapeCore(
            obj.Shape,
            obj.XMm, obj.YMm, obj.ZMm,
            obj.RotXDeg, obj.RotYDeg, obj.RotZDeg,
            obj.StartPhiDeg, obj.DeltaPhiDeg,
            obj.RadiusMm,
            obj.InnerRadiusMm, obj.OuterRadiusMm,
            sIn, sOut,
            obj.HeightMm,
            obj.InnerRadiusBottomMm, obj.OuterRadiusBottomMm,
            obj.InnerRadiusTopMm, obj.OuterRadiusTopMm,
            obj.SizeXMm, obj.SizeYMm, obj.SizeZMm,
            obj.OuterSizeXMm, obj.OuterSizeYMm, obj.OuterSizeZMm,
            obj.WallThicknessMm,
            obj.OpenEnds,
            out normalizedShape);
    }

    public static bool HasRenderableShape(in CustomObjectGeometryInput input, out string normalizedShape)
    {
        double sphereOuter = input.OuterRadiusMm > 0.0 ? input.OuterRadiusMm : input.RadiusMm;
        return HasRenderableShapeCore(
            input.NormalizedShape,
            input.WorldPositionMm.X, input.WorldPositionMm.Y, input.WorldPositionMm.Z,
            input.RotXDeg, input.RotYDeg, input.RotZDeg,
            input.StartPhiDeg, input.DeltaPhiDeg,
            input.RadiusMm,
            input.InnerRadiusMm, input.OuterRadiusMm,
            input.InnerRadiusMm, sphereOuter,
            input.HeightMm,
            input.InnerRadiusBottomMm, input.OuterRadiusBottomMm,
            input.InnerRadiusTopMm, input.OuterRadiusTopMm,
            input.SizeXMm, input.SizeYMm, input.SizeZMm,
            input.OuterSizeXMm, input.OuterSizeYMm, input.OuterSizeZMm,
            input.WallThicknessMm,
            input.NormalizedOpenEnds,
            out normalizedShape);
    }

    private static bool HasRenderableShapeCore(
        string? rawShape,
        double xMm, double yMm, double zMm,
        double rotXDeg, double rotYDeg, double rotZDeg,
        double startPhiDeg, double deltaPhiDeg,
        double radiusMm,
        double innerRadiusMm, double outerRadiusMm,
        double sphereInnerMm, double sphereOuterMm,
        double heightMm,
        double innerRadiusBottomMm, double outerRadiusBottomMm,
        double innerRadiusTopMm, double outerRadiusTopMm,
        double sizeXMm, double sizeYMm, double sizeZMm,
        double outerSizeXMm, double outerSizeYMm, double outerSizeZMm,
        double wallThicknessMm,
        string? openEnds,
        out string normalizedShape)
    {
        normalizedShape = string.Empty;
        if (!double.IsFinite(xMm) || !double.IsFinite(yMm) || !double.IsFinite(zMm) ||
            !double.IsFinite(rotXDeg) || !double.IsFinite(rotYDeg) || !double.IsFinite(rotZDeg) ||
            !double.IsFinite(startPhiDeg) || !double.IsFinite(deltaPhiDeg) ||
            deltaPhiDeg <= 0.0 || deltaPhiDeg > 360.0)
        {
            return false;
        }

        normalizedShape = EnvironmentObjectShapes.Normalize(rawShape);
        switch (normalizedShape)
        {
            case EnvironmentObjectShapes.Cylinder:
                return double.IsFinite(radiusMm) && radiusMm > 0.0 &&
                       double.IsFinite(heightMm) && heightMm > 0.0;

            case EnvironmentObjectShapes.Tube:
                return double.IsFinite(innerRadiusMm) && innerRadiusMm >= 0.0 &&
                       double.IsFinite(outerRadiusMm) && outerRadiusMm > innerRadiusMm &&
                       double.IsFinite(heightMm) && heightMm > 0.0;

            case EnvironmentObjectShapes.Cone:
                return double.IsFinite(innerRadiusBottomMm) && innerRadiusBottomMm >= 0.0 &&
                       double.IsFinite(outerRadiusBottomMm) && outerRadiusBottomMm >= 0.0 &&
                       double.IsFinite(innerRadiusTopMm) && innerRadiusTopMm >= 0.0 &&
                       double.IsFinite(outerRadiusTopMm) && outerRadiusTopMm >= 0.0 &&
                       double.IsFinite(heightMm) && heightMm > 0.0 &&
                       (outerRadiusBottomMm > 0.0 || outerRadiusTopMm > 0.0) &&
                       (outerRadiusBottomMm == 0.0 ? innerRadiusBottomMm == 0.0 : innerRadiusBottomMm < outerRadiusBottomMm) &&
                       (outerRadiusTopMm == 0.0 ? innerRadiusTopMm == 0.0 : innerRadiusTopMm < outerRadiusTopMm);

            case EnvironmentObjectShapes.Sphere:
                return double.IsFinite(sphereInnerMm) && sphereInnerMm >= 0.0 &&
                       double.IsFinite(sphereOuterMm) && sphereOuterMm > sphereInnerMm;

            case EnvironmentObjectShapes.Box:
                return double.IsFinite(sizeXMm) && sizeXMm > 0.0 &&
                       double.IsFinite(sizeYMm) && sizeYMm > 0.0 &&
                       double.IsFinite(sizeZMm) && sizeZMm > 0.0;

            case EnvironmentObjectShapes.HollowBox:
                double minHalf = 0.5 * Math.Min(outerSizeXMm, Math.Min(outerSizeYMm, outerSizeZMm));
                return double.IsFinite(outerSizeXMm) && outerSizeXMm > 0.0 &&
                       double.IsFinite(outerSizeYMm) && outerSizeYMm > 0.0 &&
                       double.IsFinite(outerSizeZMm) && outerSizeZMm > 0.0 &&
                       double.IsFinite(wallThicknessMm) && wallThicknessMm > 0.0 &&
                       wallThicknessMm < minHalf &&
                       EnvironmentObjectOpenEnds.IsKnown(openEnds);

            default:
                return false;
        }
    }

    public static bool TryComputeWorldBounds(EnvironmentCustomObject? obj, out BoundingBox3D bounds)
    {
        bounds = BoundingBox3D.Empty;
        if (!HasRenderableShape(obj, out string shape)) return false;

        var (sIn, sOut) = obj!.ResolveEffectiveSphereRadii();
        return TryComputeWorldBoundsCore(
            shape,
            obj.XMm, obj.YMm, obj.ZMm,
            obj.RotXDeg, obj.RotYDeg, obj.RotZDeg,
            obj.StartPhiDeg, obj.DeltaPhiDeg,
            obj.RadiusMm,
            obj.InnerRadiusMm, obj.OuterRadiusMm,
            sIn, sOut,
            obj.HeightMm,
            obj.InnerRadiusBottomMm, obj.OuterRadiusBottomMm,
            obj.InnerRadiusTopMm, obj.OuterRadiusTopMm,
            obj.SizeXMm, obj.SizeYMm, obj.SizeZMm,
            obj.OuterSizeXMm, obj.OuterSizeYMm, obj.OuterSizeZMm,
            out bounds);
    }

    public static bool TryComputeWorldBounds(in CustomObjectGeometryInput input, out BoundingBox3D bounds)
    {
        bounds = BoundingBox3D.Empty;
        if (!HasRenderableShape(in input, out string shape)) return false;

        double sOut = input.OuterRadiusMm > 0.0 ? input.OuterRadiusMm : input.RadiusMm;
        return TryComputeWorldBoundsCore(
            shape,
            input.WorldPositionMm.X, input.WorldPositionMm.Y, input.WorldPositionMm.Z,
            input.RotXDeg, input.RotYDeg, input.RotZDeg,
            input.StartPhiDeg, input.DeltaPhiDeg,
            input.RadiusMm,
            input.InnerRadiusMm, input.OuterRadiusMm,
            input.InnerRadiusMm, sOut,
            input.HeightMm,
            input.InnerRadiusBottomMm, input.OuterRadiusBottomMm,
            input.InnerRadiusTopMm, input.OuterRadiusTopMm,
            input.SizeXMm, input.SizeYMm, input.SizeZMm,
            input.OuterSizeXMm, input.OuterSizeYMm, input.OuterSizeZMm,
            out bounds);
    }

    public static bool TryComputeWorldAabb(EnvironmentCustomObject? obj, out Vector3 min, out Vector3 max)
    {
        if (!TryComputeWorldBounds(obj, out var bounds))
        {
            min = Vector3.Zero;
            max = Vector3.Zero;
            return false;
        }
        min = bounds.MinMm.ToVector3();
        max = bounds.MaxMm.ToVector3();
        return true;
    }

    public static bool IsAlignedInXZPlane(
        double yMm, double rotXDeg, double rotZDeg,
        string normalizedShape, double startPhiDeg, double deltaPhiDeg,
        out bool coverRightHalf, out bool coverLeftHalf)
    {
        coverRightHalf = true;
        coverLeftHalf = true;
        if (Math.Abs(yMm) > 1e-4 || Math.Abs(rotXDeg) > 1e-4) return false;

        bool isBoxType = normalizedShape is EnvironmentObjectShapes.Box or EnvironmentObjectShapes.HollowBox;
        bool isPartialPhi = deltaPhiDeg < 360.0 - 1e-4;
        if ((isBoxType || isPartialPhi) && Math.Abs(rotZDeg) > 1e-4) return false;

        if (isPartialPhi)
        {
            coverRightHalf = IsAngleInSectorDeg(0.0, startPhiDeg, deltaPhiDeg);
            coverLeftHalf = IsAngleInSectorDeg(180.0, startPhiDeg, deltaPhiDeg);
            if (!coverRightHalf && !coverLeftHalf) return false;
        }
        return true;
    }

    public static ColorArgb ResolveBaseColorArgb(string? colorHex, string? materialId)
    {
        if (ColorArgb.TryParseHex(colorHex, out var parsed))
            return parsed;

        string mat = (materialId ?? string.Empty).ToUpperInvariant();
        if (mat.Contains("CU", StringComparison.Ordinal) || mat.Contains("COPPER", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0xD9, 0x77, 0x06);
        if (mat.Contains("SN", StringComparison.Ordinal) || mat.Contains("TIN", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0xCB, 0xD5, 0xE1);
        if (mat.Contains("PB", StringComparison.Ordinal) || mat.Contains("LEAD", StringComparison.Ordinal) || mat.Contains("BI", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0x47, 0x55, 0x69);
        if (mat.Contains("W", StringComparison.Ordinal) || mat.Contains("TUNGSTEN", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0x52, 0x52, 0x5B);
        if (mat.Contains("AL", StringComparison.Ordinal) || mat.Contains("ALUMIN", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0x94, 0xA3, 0xB8);
        if (mat.Contains("STEEL", StringComparison.Ordinal) || mat.Contains("FE", StringComparison.Ordinal) || mat.Contains("IRON", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0x64, 0x74, 0x8B);
        if (mat.Contains("AU", StringComparison.Ordinal) || mat.Contains("GOLD", StringComparison.Ordinal) || mat.Contains("BRASS", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0xCA, 0x8A, 0x04);
        if (mat.Contains("POLY", StringComparison.Ordinal) || mat.Contains("PLEXI", StringComparison.Ordinal) ||
            mat.Contains("ACRYL", StringComparison.Ordinal) || mat.Contains("TEFLON", StringComparison.Ordinal) ||
            mat.Contains("WATER", StringComparison.Ordinal) || mat.Contains("MYLAR", StringComparison.Ordinal) ||
            mat.Contains("KAPTON", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0x38, 0xBD, 0xF8);
        if (mat.Contains("CONCRETE", StringComparison.Ordinal))
            return ColorArgb.FromRgb(0x78, 0x71, 0x6C);

        return ColorArgb.FromRgb(0x64, 0x74, 0x8B);
    }

    public static string ResolveBaseColorHex(string? colorHex, string? materialId) =>
        ResolveBaseColorArgb(colorHex, materialId).ToHexArgb();

    private static bool TryComputeWorldBoundsCore(
        string shape,
        double xMm, double yMm, double zMm,
        double rotXDeg, double rotYDeg, double rotZDeg,
        double startPhiDeg, double deltaPhiDeg,
        double radiusMm,
        double innerRadiusMm, double outerRadiusMm,
        double sphereInnerMm, double sphereOuterMm,
        double heightMm,
        double innerRadiusBottomMm, double outerRadiusBottomMm,
        double innerRadiusTopMm, double outerRadiusTopMm,
        double sizeXMm, double sizeYMm, double sizeZMm,
        double outerSizeXMm, double outerSizeYMm, double outerSizeZMm,
        out BoundingBox3D bounds)
    {
        var r = Mat3D.FromIntrinsicZYXDeg(rotXDeg, rotYDeg, rotZDeg);

        (double MinV, double MaxV) AxisRange(double ax, double ay, double az)
        {
            switch (shape)
            {
                case EnvironmentObjectShapes.Cylinder:
                    return ComputeConicalSectorAxisRange(ax, ay, az,
                        0.0, radiusMm, 0.0, radiusMm,
                        0.5 * heightMm, startPhiDeg, deltaPhiDeg);

                case EnvironmentObjectShapes.Tube:
                    return ComputeConicalSectorAxisRange(ax, ay, az,
                        innerRadiusMm, outerRadiusMm, innerRadiusMm, outerRadiusMm,
                        0.5 * heightMm, startPhiDeg, deltaPhiDeg);

                case EnvironmentObjectShapes.Cone:
                    return ComputeConicalSectorAxisRange(ax, ay, az,
                        innerRadiusBottomMm, outerRadiusBottomMm,
                        innerRadiusTopMm, outerRadiusTopMm,
                        0.5 * heightMm, startPhiDeg, deltaPhiDeg);

                case EnvironmentObjectShapes.Sphere:
                    return ComputeSphereSectorAxisRange(ax, ay, az, sphereInnerMm, sphereOuterMm, startPhiDeg, deltaPhiDeg);

                case EnvironmentObjectShapes.Box:
                {
                    double delta = 0.5 * (Math.Abs(ax) * sizeXMm + Math.Abs(ay) * sizeYMm + Math.Abs(az) * sizeZMm);
                    return (-delta, delta);
                }

                case EnvironmentObjectShapes.HollowBox:
                {
                    double delta = 0.5 * (Math.Abs(ax) * outerSizeXMm + Math.Abs(ay) * outerSizeYMm + Math.Abs(az) * outerSizeZMm);
                    return (-delta, delta);
                }

                default:
                    return (0.0, 0.0);
            }
        }

        var (rxMin, rxMax) = AxisRange(r.M00, r.M01, r.M02);
        var (ryMin, ryMax) = AxisRange(r.M10, r.M11, r.M12);
        var (rzMin, rzMax) = AxisRange(r.M20, r.M21, r.M22);

        bounds = new BoundingBox3D(
            new Vec3D(xMm + rxMin, yMm + ryMin, zMm + rzMin).NormalizeZero(),
            new Vec3D(xMm + rxMax, yMm + ryMax, zMm + rzMax).NormalizeZero());
        return true;
    }

    private static (double MinP, double MaxP) ComputePhiArcProjectionRange(double ax, double ay, double startPhiDeg, double deltaPhiDeg)
    {
        double rho = Math.Sqrt(ax * ax + ay * ay);
        if (rho <= 1e-12) return (0.0, 0.0);
        if (deltaPhiDeg >= 360.0 - 1e-6) return (-rho, rho);

        const double TwoPi = 2.0 * Math.PI;
        double s = startPhiDeg * Mat3D.DegToRad;
        double d = deltaPhiDeg * Mat3D.DegToRad;
        double e = s + d;

        double Eval(double phi) => ax * Math.Cos(phi) + ay * Math.Sin(phi);
        double minVal = Math.Min(Eval(s), Eval(e));
        double maxVal = Math.Max(Eval(s), Eval(e));

        void CheckCritical(double phiCrit)
        {
            double k = Math.Ceiling((s - phiCrit) / TwoPi);
            double cand = phiCrit + k * TwoPi;
            if (cand >= s - 1e-12 && cand <= e + 1e-12)
            {
                double v = Eval(cand);
                if (v < minVal) minVal = v;
                if (v > maxVal) maxVal = v;
            }
        }

        double phiPos = Math.Atan2(ay, ax);
        CheckCritical(phiPos);
        CheckCritical(phiPos + Math.PI);
        return (minVal, maxVal);
    }

    private static (double MinV, double MaxV) ComputeAnnularDiskAxisRange(
        double ax, double ay, double rIn, double rOut, double startPhiDeg, double deltaPhiDeg)
    {
        var (minP, maxP) = ComputePhiArcProjectionRange(ax, ay, startPhiDeg, deltaPhiDeg);
        double v0 = rIn * minP;
        double v1 = rIn * maxP;
        double v2 = rOut * minP;
        double v3 = rOut * maxP;
        return (Math.Min(Math.Min(v0, v1), Math.Min(v2, v3)),
                Math.Max(Math.Max(v0, v1), Math.Max(v2, v3)));
    }

    private static (double MinV, double MaxV) ComputeConicalSectorAxisRange(
        double ax, double ay, double az,
        double rInBot, double rOutBot, double rInTop, double rOutTop,
        double halfH, double startPhiDeg, double deltaPhiDeg)
    {
        var (bMin, bMax) = ComputeAnnularDiskAxisRange(ax, ay, rInBot, rOutBot, startPhiDeg, deltaPhiDeg);
        var (tMin, tMax) = ComputeAnnularDiskAxisRange(ax, ay, rInTop, rOutTop, startPhiDeg, deltaPhiDeg);
        double zBotOff = -halfH * az;
        double zTopOff = +halfH * az;
        return (Math.Min(bMin + zBotOff, tMin + zTopOff),
                Math.Max(bMax + zBotOff, tMax + zTopOff));
    }

    private static (double MinV, double MaxV) ComputeSphereSectorAxisRange(
        double ax, double ay, double az,
        double rIn, double rOut, double startPhiDeg, double deltaPhiDeg)
    {
        if (deltaPhiDeg >= 360.0 - 1e-6)
            return (-rOut, rOut);

        var (minP, maxP) = ComputePhiArcProjectionRange(ax, ay, startPhiDeg, deltaPhiDeg);
        double absAz = Math.Abs(az);
        double qMax = maxP >= 0.0 ? Math.Sqrt(maxP * maxP + az * az) : absAz;
        double qMin = minP <= 0.0 ? -Math.Sqrt(minP * minP + az * az) : -absAz;
        double v0 = rIn * qMin;
        double v1 = rIn * qMax;
        double v2 = rOut * qMin;
        double v3 = rOut * qMax;
        return (Math.Min(Math.Min(v0, v1), Math.Min(v2, v3)),
                Math.Max(Math.Max(v0, v1), Math.Max(v2, v3)));
    }

    private static bool IsAngleInSectorDeg(double angleDeg, double startPhiDeg, double deltaPhiDeg)
    {
        if (deltaPhiDeg >= 360.0 - 1e-4) return true;
        double diff = ((angleDeg - startPhiDeg) % 360.0 + 360.0) % 360.0;
        return diff <= deltaPhiDeg + 1e-4 || Math.Abs(diff - 360.0) <= 1e-4;
    }
}
