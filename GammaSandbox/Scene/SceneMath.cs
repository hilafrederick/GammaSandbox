using System;
using System.Globalization;
using System.Numerics;

namespace GammaSandbox.Scene;

public enum LengthUnit
{
    Millimeter
}

public enum AngleUnit
{
    Degree,
    Radian
}

public enum EnergyUnit
{
    KeV
}

public enum CoordinateFrame
{
    WorldRightHandedZUpMm,
    DetectorLocalMm,
    SourceLocalMm,
    SchematicXZPlaneMm
}

public sealed record SceneCoordinateConvention(
    LengthUnit LengthUnit,
    AngleUnit AngleUnit,
    EnergyUnit EnergyUnit,
    CoordinateFrame WorldFrame,
    string Handedness,
    string UpAxis,
    string WireTransformConvention,
    string DetectorRotationConvention,
    string CustomObjectRotationConvention)
{
    public static SceneCoordinateConvention Canonical { get; } = new(
        LengthUnit: LengthUnit.Millimeter,
        AngleUnit: AngleUnit.Degree,
        EnergyUnit: EnergyUnit.KeV,
        WorldFrame: CoordinateFrame.WorldRightHandedZUpMm,
        Handedness: "RightHanded",
        UpAxis: "+Z",
        WireTransformConvention: "p_parent = R * p_local + t",
        DetectorRotationConvention: "Rz(phi_deg) * Ry(theta_deg)",
        CustomObjectRotationConvention: "Rz(rot_z_deg) * Ry(rot_y_deg) * Rx(rot_x_deg)");
}

public readonly record struct ColorArgb(byte A, byte R, byte G, byte B)
{
    public static ColorArgb FromRgb(byte r, byte g, byte b) => new(255, r, g, b);

    public uint PackedArgb => ((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B;

    public string ToHexRgb() => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    public string ToHexArgb() => A == 255
        ? ToHexRgb()
        : string.Create(CultureInfo.InvariantCulture, $"#{A:X2}{R:X2}{G:X2}{B:X2}");

    public static bool TryParseHex(string? text, out ColorArgb color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        ReadOnlySpan<char> span = text.AsSpan().Trim();
        if (span.Length == 0 || span[0] != '#') return false;
        span = span[1..];

        if (span.Length == 3)
        {
            if (!TryHexNibble(span[0], out byte r) ||
                !TryHexNibble(span[1], out byte g) ||
                !TryHexNibble(span[2], out byte b))
                return false;
            color = new ColorArgb(255, (byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
            return true;
        }
        if (span.Length == 4)
        {
            if (!TryHexNibble(span[0], out byte a) ||
                !TryHexNibble(span[1], out byte r) ||
                !TryHexNibble(span[2], out byte g) ||
                !TryHexNibble(span[3], out byte b))
                return false;
            color = new ColorArgb((byte)(a * 17), (byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
            return true;
        }
        if (span.Length == 6)
        {
            if (!byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
                !byte.TryParse(span.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
                !byte.TryParse(span.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                return false;
            color = new ColorArgb(255, r, g, b);
            return true;
        }
        if (span.Length == 8)
        {
            if (!byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) ||
                !byte.TryParse(span.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
                !byte.TryParse(span.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
                !byte.TryParse(span.Slice(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                return false;
            color = new ColorArgb(a, r, g, b);
            return true;
        }

        return false;
    }

    private static bool TryHexNibble(char c, out byte value)
    {
        if (c is >= '0' and <= '9') { value = (byte)(c - '0'); return true; }
        if (c is >= 'a' and <= 'f') { value = (byte)(c - 'a' + 10); return true; }
        if (c is >= 'A' and <= 'F') { value = (byte)(c - 'A' + 10); return true; }
        value = 0;
        return false;
    }
}

/// <summary>
/// Double-precision right-handed 3D vector in millimetres (or dimensionless unit direction).
/// </summary>
public readonly record struct Vec3D(double X, double Y, double Z)
{
    public static readonly Vec3D Zero = new(0.0, 0.0, 0.0);
    public static readonly Vec3D UnitX = new(1.0, 0.0, 0.0);
    public static readonly Vec3D UnitY = new(0.0, 1.0, 0.0);
    public static readonly Vec3D UnitZ = new(0.0, 0.0, 1.0);

    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    public double LengthSquared => X * X + Y * Y + Z * Z;
    public double Length => Math.Sqrt(LengthSquared);

    public Vec3D NormalizeZero() => new(X == 0.0 ? 0.0 : X, Y == 0.0 ? 0.0 : Y, Z == 0.0 ? 0.0 : Z);

    public Vec3D Normalized()
    {
        double len = Length;
        if (len <= 0.0 || !double.IsFinite(len)) return Zero;
        return new Vec3D(X / len, Y / len, Z / len).NormalizeZero();
    }

    public double Dot(Vec3D other) => X * other.X + Y * other.Y + Z * other.Z;

    public Vec3D Cross(Vec3D other) => new(
        Y * other.Z - Z * other.Y,
        Z * other.X - X * other.Z,
        X * other.Y - Y * other.X);

    public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);

    public static Vec3D operator +(Vec3D a, Vec3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3D operator -(Vec3D a, Vec3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3D operator -(Vec3D a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3D operator *(double s, Vec3D a) => new(s * a.X, s * a.Y, s * a.Z);
    public static Vec3D operator *(Vec3D a, double s) => new(a.X * s, a.Y * s, a.Z * s);
}

/// <summary>
/// Double-precision 3x3 column-vector rotation matrix matching CLHEP/Geant4 active rotations.
/// </summary>
public readonly record struct Mat3D(
    double M00, double M01, double M02,
    double M10, double M11, double M12,
    double M20, double M21, double M22)
{
    public const double DegToRad = Math.PI / 180.0;

    public static readonly Mat3D Identity = new(
        1.0, 0.0, 0.0,
        0.0, 1.0, 0.0,
        0.0, 0.0, 1.0);

    public Vec3D Col0 => new(M00, M10, M20);
    public Vec3D Col1 => new(M01, M11, M21);
    public Vec3D Col2 => new(M02, M12, M22);

    public Vec3D Transform(Vec3D v) => new(
        M00 * v.X + M01 * v.Y + M02 * v.Z,
        M10 * v.X + M11 * v.Y + M12 * v.Z,
        M20 * v.X + M21 * v.Y + M22 * v.Z);

    public Vec3D TransformTranspose(Vec3D v) => new(
        M00 * v.X + M10 * v.Y + M20 * v.Z,
        M01 * v.X + M11 * v.Y + M21 * v.Z,
        M02 * v.X + M12 * v.Y + M22 * v.Z);

    public Mat3D Transpose() => new(
        M00, M10, M20,
        M01, M11, M21,
        M02, M12, M22);

    public static Mat3D Multiply(in Mat3D a, in Mat3D b) => new(
        a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
        a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
        a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
        a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
        a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
        a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
        a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
        a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
        a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22);

    public static Mat3D RotateX(double radians)
    {
        double c = Math.Cos(radians);
        double s = Math.Sin(radians);
        return new(
            1.0, 0.0, 0.0,
            0.0, c, -s,
            0.0, s, c);
    }

    public static Mat3D RotateY(double radians)
    {
        double c = Math.Cos(radians);
        double s = Math.Sin(radians);
        return new(
            c, 0.0, s,
            0.0, 1.0, 0.0,
            -s, 0.0, c);
    }

    public static Mat3D RotateZ(double radians)
    {
        double c = Math.Cos(radians);
        double s = Math.Sin(radians);
        return new(
            c, -s, 0.0,
            s, c, 0.0,
            0.0, 0.0, 1.0);
    }

    /// <summary>
    /// Canonical intrinsic Z-Y-X Euler rotation matching Geant4 custom object placement:
    /// R = Rz(rotZDeg) * Ry(rotYDeg) * Rx(rotXDeg).
    /// </summary>
    public static Mat3D FromIntrinsicZYXDeg(double rotXDeg, double rotYDeg, double rotZDeg)
    {
        var rx = RotateX(rotXDeg * DegToRad);
        var ry = RotateY(rotYDeg * DegToRad);
        var rz = RotateZ(rotZDeg * DegToRad);
        return Multiply(rz, Multiply(ry, rx));
    }

    /// <summary>
    /// Matches Geant4 DetectorConstruction/PrimaryGeneratorAction rotation sequence:
    /// rotateY(thetaDeg) then rotateZ(phiDeg), i.e. R = Rz(phiDeg) * Ry(thetaDeg).
    /// </summary>
    public static Mat3D FromYThenZDeg(double thetaDeg, double phiDeg)
    {
        if (Math.Abs(thetaDeg) <= 1e-12 && Math.Abs(phiDeg) <= 1e-12)
            return Identity;
        return Multiply(RotateZ(phiDeg * DegToRad), RotateY(thetaDeg * DegToRad));
    }

    /// <summary>
    /// Converts this active column-vector rotation and translation into a System.Numerics row-vector Matrix4x4.
    /// </summary>
    public Matrix4x4 ToRowVectorMatrix4x4(Vec3D translationMm) => new(
        (float)M00, (float)M10, (float)M20, 0.0f,
        (float)M01, (float)M11, (float)M21, 0.0f,
        (float)M02, (float)M12, (float)M22, 0.0f,
        (float)translationMm.X, (float)translationMm.Y, (float)translationMm.Z, 1.0f);
}

/// <summary>
/// Active local-to-parent rigid transform in double precision: p_parent = Rotation * p_local + TranslationMm.
/// </summary>
public readonly record struct RigidTransform3D(Vec3D TranslationMm, Mat3D Rotation)
{
    public static readonly RigidTransform3D Identity = new(Vec3D.Zero, Mat3D.Identity);

    public Vec3D TransformPoint(Vec3D localPointMm) => TranslationMm + Rotation.Transform(localPointMm);

    public Vec3D TransformDirection(Vec3D localDirection) => Rotation.Transform(localDirection);

    public Vec3D InverseTransformPoint(Vec3D parentPointMm) => Rotation.TransformTranspose(parentPointMm - TranslationMm);

    /// <summary>
    /// Composes parent-of-child: p_root = parent.TransformPoint(child.TransformPoint(p_local)).
    /// </summary>
    public static RigidTransform3D Compose(in RigidTransform3D parent, in RigidTransform3D child) => new(
        parent.TranslationMm + parent.Rotation.Transform(child.TranslationMm),
        Mat3D.Multiply(parent.Rotation, child.Rotation));

    public Matrix4x4 ToRowVectorMatrix4x4() => Rotation.ToRowVectorMatrix4x4(TranslationMm);
}

/// <summary>
/// Double-precision 3D axis-aligned bounding box in millimetres.
/// </summary>
public readonly record struct BoundingBox3D(Vec3D MinMm, Vec3D MaxMm)
{
    public static readonly BoundingBox3D Empty = new(
        new Vec3D(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity),
        new Vec3D(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity));

    public bool IsEmpty => MinMm.X > MaxMm.X || MinMm.Y > MaxMm.Y || MinMm.Z > MaxMm.Z;

    public Vec3D CenterMm => IsEmpty ? Vec3D.Zero : new(
        0.5 * (MinMm.X + MaxMm.X),
        0.5 * (MinMm.Y + MaxMm.Y),
        0.5 * (MinMm.Z + MaxMm.Z));

    public Vec3D SizeMm => IsEmpty ? Vec3D.Zero : new(
        MaxMm.X - MinMm.X,
        MaxMm.Y - MinMm.Y,
        MaxMm.Z - MinMm.Z);

    public BoundingBox3D Union(BoundingBox3D other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return new BoundingBox3D(
            new Vec3D(Math.Min(MinMm.X, other.MinMm.X), Math.Min(MinMm.Y, other.MinMm.Y), Math.Min(MinMm.Z, other.MinMm.Z)),
            new Vec3D(Math.Max(MaxMm.X, other.MaxMm.X), Math.Max(MaxMm.Y, other.MaxMm.Y), Math.Max(MaxMm.Z, other.MaxMm.Z)));
    }

    public static BoundingBox3D FromOrientedBox(in RigidTransform3D transform, Vec3D halfExtentsMm)
    {
        var r = transform.Rotation;
        double ex = Math.Abs(r.M00) * halfExtentsMm.X + Math.Abs(r.M01) * halfExtentsMm.Y + Math.Abs(r.M02) * halfExtentsMm.Z;
        double ey = Math.Abs(r.M10) * halfExtentsMm.X + Math.Abs(r.M11) * halfExtentsMm.Y + Math.Abs(r.M12) * halfExtentsMm.Z;
        double ez = Math.Abs(r.M20) * halfExtentsMm.X + Math.Abs(r.M21) * halfExtentsMm.Y + Math.Abs(r.M22) * halfExtentsMm.Z;
        var ext = new Vec3D(ex, ey, ez);
        return new BoundingBox3D(transform.TranslationMm - ext, transform.TranslationMm + ext);
    }

    public static BoundingBox3D FromOrientedCylinder(in RigidTransform3D transform, double radiusMm, double zLocalMinMm, double zLocalMaxMm)
    {
        double r = Math.Max(0.0, radiusMm);
        double zLo = Math.Min(zLocalMinMm, zLocalMaxMm);
        double zHi = Math.Max(zLocalMinMm, zLocalMaxMm);
        var rot = transform.Rotation;
        var radial = new Vec3D(
            Math.Sqrt(rot.M00 * rot.M00 + rot.M01 * rot.M01),
            Math.Sqrt(rot.M10 * rot.M10 + rot.M11 * rot.M11),
            Math.Sqrt(rot.M20 * rot.M20 + rot.M21 * rot.M21));
        var lowerCenter = transform.TransformPoint(new Vec3D(0.0, 0.0, zLo));
        var upperCenter = transform.TransformPoint(new Vec3D(0.0, 0.0, zHi));
        var ext = r * radial;
        return new BoundingBox3D(lowerCenter - ext, lowerCenter + ext)
            .Union(new BoundingBox3D(upperCenter - ext, upperCenter + ext));
    }
}
