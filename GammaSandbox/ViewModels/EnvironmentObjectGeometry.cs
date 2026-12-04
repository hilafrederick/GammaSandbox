using System;
using System.Collections.Generic;
using System.Linq;
using GammaSandbox.Models;
using GammaSandbox.Views;

namespace GammaSandbox.ViewModels;

/// <summary>
/// 3D geometric decomposition and shell-aware overlap solver for
/// <see cref="EnvironmentCustomObject"/> instances against detector, source/container,
/// active shield shells, counting room structures, and peer custom objects.
/// </summary>
internal static class EnvironmentObjectGeometry
{
    public const double PenetrationEpsilonMm = 1e-3;

    internal readonly record struct Vec3(double X, double Y, double Z)
    {
        public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(double s, Vec3 a) => new(s * a.X, s * a.Y, s * a.Z);
        public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

        public double Dot(Vec3 o) => X * o.X + Y * o.Y + Z * o.Z;
        public Vec3 Cross(Vec3 o) => new(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);
        public double LengthSq => X * X + Y * Y + Z * Z;
        public double Length => Math.Sqrt(LengthSq);
    }

    internal readonly record struct Mat3(
        double M00, double M01, double M02,
        double M10, double M11, double M12,
        double M20, double M21, double M22)
    {
        public static readonly Mat3 Identity = new(
            1, 0, 0,
            0, 1, 0,
            0, 0, 1);

        public Vec3 Col0 => new(M00, M10, M20);
        public Vec3 Col1 => new(M01, M11, M21);
        public Vec3 Col2 => new(M02, M12, M22);

        public Vec3 Transform(Vec3 v) => new(
            M00 * v.X + M01 * v.Y + M02 * v.Z,
            M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);

        public Vec3 TransformTranspose(Vec3 v) => new(
            M00 * v.X + M10 * v.Y + M20 * v.Z,
            M01 * v.X + M11 * v.Y + M21 * v.Z,
            M02 * v.X + M12 * v.Y + M22 * v.Z);

        public static Mat3 Multiply(in Mat3 a, in Mat3 b) => new(
            a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
            a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
            a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
            a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
            a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
            a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
            a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
            a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
            a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22);

        public static Mat3 RotateX(double rad)
        {
            double c = Math.Cos(rad), s = Math.Sin(rad);
            return new(
                1, 0, 0,
                0, c, -s,
                0, s, c);
        }

        public static Mat3 RotateY(double rad)
        {
            double c = Math.Cos(rad), s = Math.Sin(rad);
            return new(
                c, 0, s,
                0, 1, 0,
                -s, 0, c);
        }

        public static Mat3 RotateZ(double rad)
        {
            double c = Math.Cos(rad), s = Math.Sin(rad);
            return new(
                c, -s, 0,
                s, c, 0,
                0, 0, 1);
        }

        /// <summary>
        /// Canonical intrinsic Z-Y-X Euler rotation: R = Rz(rotZ) * Ry(rotY) * Rx(rotX).
        /// </summary>
        public static Mat3 FromIntrinsicZYXDeg(double rotXDeg, double rotYDeg, double rotZDeg)
        {
            const double DegToRad = Math.PI / 180.0;
            var rx = RotateX(rotXDeg * DegToRad);
            var ry = RotateY(rotYDeg * DegToRad);
            var rz = RotateZ(rotZDeg * DegToRad);
            return Multiply(rz, Multiply(ry, rx));
        }

        /// <summary>
        /// Matches Geant4 DetectorConstruction rotation sequence: rotateY(theta), rotateZ(phi).
        /// On column vectors: R = Rz(phi) * Ry(theta).
        /// </summary>
        public static Mat3 FromYThenZDeg(double thetaDeg, double phiDeg)
        {
            const double DegToRad = Math.PI / 180.0;
            return Multiply(RotateZ(phiDeg * DegToRad), RotateY(thetaDeg * DegToRad));
        }
    }

    internal readonly record struct Aabb3(Vec3 Min, Vec3 Max)
    {
        public bool IsValid => Min.X < Max.X && Min.Y < Max.Y && Min.Z < Max.Z;

        public Aabb3 Union(Aabb3 other) => new(
            new Vec3(Math.Min(Min.X, other.Min.X), Math.Min(Min.Y, other.Min.Y), Math.Min(Min.Z, other.Min.Z)),
            new Vec3(Math.Max(Max.X, other.Max.X), Math.Max(Max.Y, other.Max.Y), Math.Max(Max.Z, other.Max.Z)));

        public bool Intersects(in Aabb3 o, double eps, out Aabb3 overlap)
        {
            var min = new Vec3(Math.Max(Min.X, o.Min.X), Math.Max(Min.Y, o.Min.Y), Math.Max(Min.Z, o.Min.Z));
            var max = new Vec3(Math.Min(Max.X, o.Max.X), Math.Min(Max.Y, o.Max.Y), Math.Min(Max.Z, o.Max.Z));
            overlap = new Aabb3(min, max);
            return max.X - min.X > 2.0 * eps &&
                   max.Y - min.Y > 2.0 * eps &&
                   max.Z - min.Z > 2.0 * eps;
        }
    }

    internal abstract record SolidPrimitive(Vec3 Center, Mat3 Rot)
    {
        public abstract double BoundingRadius { get; }
        public abstract Aabb3 WorldAabb { get; }
        public abstract bool IsStrictlyInside(Vec3 worldPoint, double eps);

        protected Aabb3 ComputeAabbFromLocalHalfExtents(Vec3 half)
        {
            double ex = Math.Abs(Rot.M00) * half.X + Math.Abs(Rot.M01) * half.Y + Math.Abs(Rot.M02) * half.Z;
            double ey = Math.Abs(Rot.M10) * half.X + Math.Abs(Rot.M11) * half.Y + Math.Abs(Rot.M12) * half.Z;
            double ez = Math.Abs(Rot.M20) * half.X + Math.Abs(Rot.M21) * half.Y + Math.Abs(Rot.M22) * half.Z;
            var ext = new Vec3(ex, ey, ez);
            return new Aabb3(Center - ext, Center + ext);
        }

        public Vec3 WorldToLocal(Vec3 worldPoint) => Rot.TransformTranspose(worldPoint - Center);
        public Vec3 LocalToWorld(Vec3 localPoint) => Center + Rot.Transform(localPoint);
    }

    internal sealed record OrientedBoxPrimitive(Vec3 Center, Mat3 Rot, Vec3 HalfExtents)
        : SolidPrimitive(Center, Rot)
    {
        public override double BoundingRadius { get; } = HalfExtents.Length;
        public override Aabb3 WorldAabb => ComputeAabbFromLocalHalfExtents(HalfExtents);

        public override bool IsStrictlyInside(Vec3 worldPoint, double eps)
        {
            var p = WorldToLocal(worldPoint);
            return Math.Abs(p.X) < HalfExtents.X - eps &&
                   Math.Abs(p.Y) < HalfExtents.Y - eps &&
                   Math.Abs(p.Z) < HalfExtents.Z - eps;
        }
    }

    internal sealed record SphereShellPrimitive(
        Vec3 Center,
        Mat3 Rot,
        double InnerR,
        double OuterR,
        double StartPhiDeg,
        double DeltaPhiDeg)
        : SolidPrimitive(Center, Rot)
    {
        public bool IsFullPhi => DeltaPhiDeg >= 360.0 - 1e-6;
        public override double BoundingRadius => OuterR;
        public override Aabb3 WorldAabb => new(
            new Vec3(Center.X - OuterR, Center.Y - OuterR, Center.Z - OuterR),
            new Vec3(Center.X + OuterR, Center.Y + OuterR, Center.Z + OuterR));

        public override bool IsStrictlyInside(Vec3 worldPoint, double eps)
        {
            var p = WorldToLocal(worldPoint);
            double r = p.Length;
            if (r >= OuterR - eps) return false;
            if (InnerR > 0.0 && r <= InnerR + eps) return false;
            if (!IsFullPhi && !IsInsideSector(p.X, p.Y, r > 1e-12, StartPhiDeg, DeltaPhiDeg, eps, Math.Max(OuterR, 1.0)))
                return false;
            return true;
        }
    }

    internal sealed record ConicalShellPrimitive(
        Vec3 Center,
        Mat3 Rot,
        double HalfH,
        double RInBot,
        double ROutBot,
        double RInTop,
        double ROutTop,
        double StartPhiDeg,
        double DeltaPhiDeg)
        : SolidPrimitive(Center, Rot)
    {
        public bool IsFullPhi => DeltaPhiDeg >= 360.0 - 1e-6;
        private readonly double _maxR = Math.Max(ROutBot, ROutTop);
        public double MaxR => _maxR;
        public override double BoundingRadius => Math.Sqrt(_maxR * _maxR + HalfH * HalfH);
        public override Aabb3 WorldAabb
        {
            get
            {
                if (!IsFullPhi) return ComputeAabbFromLocalHalfExtents(new Vec3(_maxR, _maxR, HalfH));

                // A full circular end projects onto each axis by the length of the
                // radial part of that axis. The extrema lie on one of the two ends.
                var radial = new Vec3(
                    Math.Sqrt(Rot.M00 * Rot.M00 + Rot.M01 * Rot.M01),
                    Math.Sqrt(Rot.M10 * Rot.M10 + Rot.M11 * Rot.M11),
                    Math.Sqrt(Rot.M20 * Rot.M20 + Rot.M21 * Rot.M21));
                var lowerCenter = Center - HalfH * Rot.Col2;
                var upperCenter = Center + HalfH * Rot.Col2;
                var lowerExtent = ROutBot * radial;
                var upperExtent = ROutTop * radial;
                return new Aabb3(lowerCenter - lowerExtent, lowerCenter + lowerExtent)
                    .Union(new Aabb3(upperCenter - upperExtent, upperCenter + upperExtent));
            }
        }

        public (double RIn, double ROut) RadiiAtZ(double zLocal)
        {
            double t = HalfH > 0.0 ? Math.Clamp((zLocal + HalfH) / (2.0 * HalfH), 0.0, 1.0) : 0.5;
            double rIn = RInBot + t * (RInTop - RInBot);
            double rOut = ROutBot + t * (ROutTop - ROutBot);
            return (rIn, rOut);
        }

        public override bool IsStrictlyInside(Vec3 worldPoint, double eps)
        {
            var p = WorldToLocal(worldPoint);
            if (Math.Abs(p.Z) >= HalfH - eps) return false;

            var (rIn, rOut) = RadiiAtZ(p.Z);
            // Adjust radial inward clearance along sloped cone normals
            double slopeOut = HalfH > 0.0 ? (ROutTop - ROutBot) / (2.0 * HalfH) : 0.0;
            double radialMarginOut = eps * Math.Sqrt(1.0 + slopeOut * slopeOut);
            double rho = Math.Sqrt(p.X * p.X + p.Y * p.Y);
            if (rho >= rOut - radialMarginOut) return false;

            if (rIn > 0.0)
            {
                double slopeIn = HalfH > 0.0 ? (RInTop - RInBot) / (2.0 * HalfH) : 0.0;
                double radialMarginIn = eps * Math.Sqrt(1.0 + slopeIn * slopeIn);
                if (rho <= rIn + radialMarginIn) return false;
            }

            if (!IsFullPhi && !IsInsideSector(p.X, p.Y, rho > 1e-12, StartPhiDeg, DeltaPhiDeg, eps, Math.Max(rho, 1.0)))
                return false;

            return true;
        }
    }

    private sealed record SolidBody(string Name, IReadOnlyList<SolidPrimitive> Primitives);

    /// <summary>
    /// Detects 3D shell-aware intersections for all enabled <see cref="MainViewModel.EnvironmentCustomObjects"/>
    /// that passed parameter validation, reporting one <see cref="ConfigurationIssue"/> per conflicting interaction.
    /// </summary>
    public static List<ConfigurationIssue> FindOverlaps(MainViewModel vm, EnvironmentGeometryBounds envBounds)
    {
        var issues = new List<ConfigurationIssue>();
        CollectOverlaps(vm, envBounds, issues, overlappingObjects: null);
        return issues;
    }

    internal static void CollectOverlaps(
        MainViewModel vm,
        EnvironmentGeometryBounds envBounds,
        List<ConfigurationIssue> issues,
        HashSet<EnvironmentCustomObject>? overlappingObjects)
    {
        if (vm.EnvironmentCustomObjects == null || vm.EnvironmentCustomObjects.Count == 0)
            return;

        var validEnabledBodies = new List<(EnvironmentCustomObject Obj, int Index, SolidBody Body)>();
        for (int i = 0; i < vm.EnvironmentCustomObjects.Count; i++)
        {
            var obj = vm.EnvironmentCustomObjects[i];
            if (obj == null || !obj.IsEnabled)
                continue;

            // Only perform 3D intersection queries if parameters are valid & finite.
            if (obj.ValidateParameters(knownMaterials: null).Count > 0)
                continue;

            validEnabledBodies.Add((obj, i, BuildCustomObjectBody(obj, i)));
        }

        if (validEnabledBodies.Count == 0)
            return;

        var assemblySolids = BuildDetectorAndSourceObstacles(vm);
        var environmentSolids = BuildEnvironmentObstacles(vm, envBounds);

        foreach (var (obj, idx, body) in validEnabledBodies)
        {
            string displayName = GetDisplayName(obj, idx);

            // (a) Detector & source/container assembly
            foreach (var obstacle in assemblySolids)
            {
                if (BodiesIntersect(body, obstacle))
                {
                    overlappingObjects?.Add(obj);
                    issues.Add(new ConfigurationIssue(
                        SetupSection.Environment,
                        nameof(MainViewModel.EnvironmentCustomObjects),
                        $"Custom object '{displayName}' overlaps {obstacle.Name}.",
                        CustomObjectId: obj.Id));
                }
            }

            // (b) Active shield shells & counting room table / concrete walls
            foreach (var obstacle in environmentSolids)
            {
                if (BodiesIntersect(body, obstacle))
                {
                    overlappingObjects?.Add(obj);
                    issues.Add(new ConfigurationIssue(
                        SetupSection.Environment,
                        nameof(MainViewModel.EnvironmentCustomObjects),
                        $"Custom object '{displayName}' overlaps {obstacle.Name}.",
                        CustomObjectId: obj.Id));
                }
            }
        }

        // (c) Pairs of enabled custom objects
        for (int i = 0; i < validEnabledBodies.Count; i++)
        {
            for (int j = i + 1; j < validEnabledBodies.Count; j++)
            {
                var a = validEnabledBodies[i];
                var b = validEnabledBodies[j];
                if (BodiesIntersect(a.Body, b.Body))
                {
                    overlappingObjects?.Add(a.Obj);
                    overlappingObjects?.Add(b.Obj);
                    issues.Add(new ConfigurationIssue(
                        SetupSection.Environment,
                        nameof(MainViewModel.EnvironmentCustomObjects),
                        $"Custom object '{GetDisplayName(a.Obj, a.Index)}' overlaps '{GetDisplayName(b.Obj, b.Index)}'.",
                        CustomObjectId: a.Obj.Id));
                }
            }
        }
    }

    public static double GetBoundingRadiusMm(EnvironmentCustomObject? obj)
    {
        if (obj == null) return 0.0;
        string shape = EnvironmentObjectShapes.Normalize(obj.Shape);
        switch (shape)
        {
            case EnvironmentObjectShapes.Cylinder:
                return Math.Sqrt(Math.Max(0.0, obj.RadiusMm) * Math.Max(0.0, obj.RadiusMm) + 0.25 * Math.Max(0.0, obj.HeightMm) * Math.Max(0.0, obj.HeightMm));
            case EnvironmentObjectShapes.Tube:
                return Math.Sqrt(Math.Max(0.0, obj.OuterRadiusMm) * Math.Max(0.0, obj.OuterRadiusMm) + 0.25 * Math.Max(0.0, obj.HeightMm) * Math.Max(0.0, obj.HeightMm));
            case EnvironmentObjectShapes.Cone:
            {
                double rMax = Math.Max(0.0, Math.Max(obj.OuterRadiusBottomMm, obj.OuterRadiusTopMm));
                return Math.Sqrt(rMax * rMax + 0.25 * Math.Max(0.0, obj.HeightMm) * Math.Max(0.0, obj.HeightMm));
            }
            case EnvironmentObjectShapes.Sphere:
            {
                var (_, sOut) = obj.ResolveEffectiveSphereRadii();
                return Math.Max(0.0, sOut);
            }
            case EnvironmentObjectShapes.Box:
                return 0.5 * Math.Sqrt(
                    Math.Max(0.0, obj.SizeXMm) * Math.Max(0.0, obj.SizeXMm) +
                    Math.Max(0.0, obj.SizeYMm) * Math.Max(0.0, obj.SizeYMm) +
                    Math.Max(0.0, obj.SizeZMm) * Math.Max(0.0, obj.SizeZMm));
            case EnvironmentObjectShapes.HollowBox:
                return 0.5 * Math.Sqrt(
                    Math.Max(0.0, obj.OuterSizeXMm) * Math.Max(0.0, obj.OuterSizeXMm) +
                    Math.Max(0.0, obj.OuterSizeYMm) * Math.Max(0.0, obj.OuterSizeYMm) +
                    Math.Max(0.0, obj.OuterSizeZMm) * Math.Max(0.0, obj.OuterSizeZMm));
            default:
                return 0.0;
        }
    }

    public static bool WouldOverlap(MainViewModel vm, EnvironmentCustomObject candidate)
    {
        if (vm == null || candidate == null || !candidate.IsEnabled)
            return false;
        if (candidate.ValidateParameters(knownMaterials: null).Count > 0)
            return false;

        var candidateBody = BuildCustomObjectBody(candidate, vm.EnvironmentCustomObjects.Count);
        var assemblySolids = BuildDetectorAndSourceObstacles(vm);
        foreach (var obstacle in assemblySolids)
        {
            if (BodiesIntersect(candidateBody, obstacle))
                return true;
        }

        var envBounds = vm.ComputeEnvironmentGeometryBounds();
        var envSolids = BuildEnvironmentObstacles(vm, envBounds);
        foreach (var obstacle in envSolids)
        {
            if (BodiesIntersect(candidateBody, obstacle))
                return true;
        }

        for (int i = 0; i < vm.EnvironmentCustomObjects.Count; i++)
        {
            var existing = vm.EnvironmentCustomObjects[i];
            if (existing == null || !existing.IsEnabled || ReferenceEquals(existing, candidate))
                continue;
            if (existing.ValidateParameters(knownMaterials: null).Count > 0)
                continue;
            if (BodiesIntersect(candidateBody, BuildCustomObjectBody(existing, i)))
                return true;
        }

        return false;
    }

    private static string GetDisplayName(EnvironmentCustomObject obj, int index)
    {
        if (!string.IsNullOrWhiteSpace(obj.Name)) return obj.Name.Trim();
        if (!string.IsNullOrWhiteSpace(obj.Id)) return obj.Id.Trim();
        return $"#{index + 1} ({obj.Shape})";
    }

    private static SolidBody BuildCustomObjectBody(EnvironmentCustomObject obj, int index)
    {
        string label = GetDisplayName(obj, index);
        var center = new Vec3(obj.XMm, obj.YMm, obj.ZMm);
        var rot = Mat3.FromIntrinsicZYXDeg(obj.RotXDeg, obj.RotYDeg, obj.RotZDeg);
        var primitives = new List<SolidPrimitive>();

        string shape = EnvironmentObjectShapes.Normalize(obj.Shape);
        switch (shape)
        {
            case EnvironmentObjectShapes.Cylinder:
                primitives.Add(new ConicalShellPrimitive(
                    center, rot, 0.5 * obj.HeightMm,
                    0.0, obj.RadiusMm, 0.0, obj.RadiusMm,
                    obj.StartPhiDeg, obj.DeltaPhiDeg));
                break;

            case EnvironmentObjectShapes.Tube:
                primitives.Add(new ConicalShellPrimitive(
                    center, rot, 0.5 * obj.HeightMm,
                    obj.InnerRadiusMm, obj.OuterRadiusMm, obj.InnerRadiusMm, obj.OuterRadiusMm,
                    obj.StartPhiDeg, obj.DeltaPhiDeg));
                break;

            case EnvironmentObjectShapes.Cone:
                primitives.Add(new ConicalShellPrimitive(
                    center, rot, 0.5 * obj.HeightMm,
                    obj.InnerRadiusBottomMm, obj.OuterRadiusBottomMm,
                    obj.InnerRadiusTopMm, obj.OuterRadiusTopMm,
                    obj.StartPhiDeg, obj.DeltaPhiDeg));
                break;

            case EnvironmentObjectShapes.Sphere:
                var (sIn, sOut) = obj.ResolveEffectiveSphereRadii();
                primitives.Add(new SphereShellPrimitive(
                    center, rot, sIn, sOut, obj.StartPhiDeg, obj.DeltaPhiDeg));
                break;

            case EnvironmentObjectShapes.Box:
                primitives.Add(new OrientedBoxPrimitive(
                    center, rot, new Vec3(0.5 * obj.SizeXMm, 0.5 * obj.SizeYMm, 0.5 * obj.SizeZMm)));
                break;

            case EnvironmentObjectShapes.HollowBox:
                double hx = 0.5 * obj.OuterSizeXMm;
                double hy = 0.5 * obj.OuterSizeYMm;
                double hz = 0.5 * obj.OuterSizeZMm;
                double t = obj.WallThicknessMm;
                double innerHx = hx - t;
                double innerHy = hy - t;

                void AddLocalWall(Vec3 localOffset, Vec3 half)
                    => primitives.Add(new OrientedBoxPrimitive(center + rot.Transform(localOffset), rot, half));

                // Side X walls
                AddLocalWall(new Vec3(-hx + 0.5 * t, 0, 0), new Vec3(0.5 * t, hy, hz));
                AddLocalWall(new Vec3(+hx - 0.5 * t, 0, 0), new Vec3(0.5 * t, hy, hz));
                // Side Y walls (trimmed inside X walls)
                AddLocalWall(new Vec3(0, -hy + 0.5 * t, 0), new Vec3(innerHx, 0.5 * t, hz));
                AddLocalWall(new Vec3(0, +hy - 0.5 * t, 0), new Vec3(innerHx, 0.5 * t, hz));

                if (EnvironmentObjectOpenEnds.Normalize(obj.OpenEnds) == EnvironmentObjectOpenEnds.None)
                {
                    AddLocalWall(new Vec3(0, 0, -hz + 0.5 * t), new Vec3(innerHx, innerHy, 0.5 * t));
                    AddLocalWall(new Vec3(0, 0, +hz - 0.5 * t), new Vec3(innerHx, innerHy, 0.5 * t));
                }
                break;
        }

        return new SolidBody(label, primitives);
    }

    internal static (Aabb3 Detector, Aabb3 Source) GetDetectorLocalAssemblyBounds(MainViewModel vm)
    {
        var (detector, source) = BuildDetectorAndSourceBodies(vm, Mat3.Identity, default);
        return (BoundsOf(detector), BoundsOf(source));
    }

    internal static Aabb3 GetWorldAssemblyBounds(MainViewModel vm) => BuildDetectorAndSourceObstacles(vm)
        .Select(BoundsOf).Aggregate((bounds, next) => bounds.Union(next));

    internal static Aabb3 GetCustomObjectBounds(EnvironmentCustomObject obj) => BoundsOf(BuildCustomObjectBody(obj, 0));

    private static Aabb3 BoundsOf(SolidBody body) => body.Primitives
        .Select(primitive => primitive.WorldAabb)
        .DefaultIfEmpty()
        .Aggregate((bounds, next) => bounds.Union(next));

    private static SolidBody[] BuildDetectorAndSourceObstacles(MainViewModel vm)
    {
        var detRot = Mat3.FromYThenZDeg(vm.DetectorTiltThetaDeg, vm.DetectorAzimuthPhiDeg);
        var detPos = new Vec3(vm.DetectorXMm, vm.DetectorYMm, vm.DetectorZMm);
        var (detector, source) = BuildDetectorAndSourceBodies(vm, detRot, detPos);
        return [detector, source];
    }

    private static (SolidBody Detector, SolidBody Source) BuildDetectorAndSourceBodies(MainViewModel vm, Mat3 detRot, Vec3 detPos)
    {
        var srcDims = SourceDisplayDimensions.From(vm);
        Vec3 ToPlacementFrame(Vec3 local) => detPos + detRot.Transform(local);

        double rCryst = vm.IsRectangular
            ? Math.Sqrt(vm.WidthMm * vm.WidthMm + vm.HeightMm * vm.HeightMm) / 2.0
            : Math.Max(5.0, vm.CrystalBoundingRadiusMm);
        double lCryst = vm.IsRectangular ? vm.ThicknessMm : Math.Max(10.0, vm.CrystalAxialLengthMm);
        double tRef = Math.Max(0.0, vm.ReflectorThicknessMm);
        double tCas = Math.Max(0.0, vm.CasingThicknessMm);
        double tLg = vm.IsScintillator ? Math.Max(0.0, vm.LightGuideThicknessMm) : 0.0;
        bool enablePmt = vm.IsScintillator && vm.EnablePmtBackscatter;
        double lPmt = enablePmt ? Math.Max(5.0, vm.PmtLengthMm) : 0.0;

        // 1. Detector solid(s)
        var detPrimitives = new List<SolidPrimitive>();
        double zFrontWinLocal;
        if (vm.IsCoaxial)
        {
            var coax = CoaxialDisplayDimensions.From(vm);
            zFrontWinLocal = coax.FrontWindowZ;
            double hTotal = coax.FrontWindowZ - coax.CryostatBottom;
            double zMid = 0.5 * (coax.CryostatBottom + coax.FrontWindowZ);
            if (hTotal > 0 && coax.CryostatRadius > 0)
            {
                detPrimitives.Add(new ConicalShellPrimitive(
                    ToPlacementFrame(new Vec3(0, 0, zMid)), detRot, 0.5 * hTotal,
                    0, coax.CryostatRadius, 0, coax.CryostatRadius, 0, 360));
            }
        }
        else if (vm.IsRectangular)
        {
            zFrontWinLocal = lCryst / 2.0 + Math.Max(0.0, vm.WindowThicknessMm);
            double hx = Math.Max(0.5, 0.5 * vm.WidthMm + tCas);
            double hy = Math.Max(0.5, 0.5 * vm.HeightMm + tCas);
            double zBoxBot = -lCryst / 2.0 - tCas;
            double zBoxMid = 0.5 * (zBoxBot + zFrontWinLocal);
            double zBoxHalfH = Math.Max(0.5, 0.5 * (zFrontWinLocal - zBoxBot));
            detPrimitives.Add(new OrientedBoxPrimitive(
                ToPlacementFrame(new Vec3(0, 0, zBoxMid)), detRot, new Vec3(hx, hy, zBoxHalfH)));

            if (enablePmt)
            {
                double rRear = rCryst + tRef + tCas;
                double zRearBot = Math.Min(-lCryst / 2.0 - tLg - lPmt - tCas, zBoxBot);
                if (zBoxBot - zRearBot > 0.1 && rRear > 0)
                {
                    detPrimitives.Add(new ConicalShellPrimitive(
                        ToPlacementFrame(new Vec3(0, 0, 0.5 * (zRearBot + zBoxBot))), detRot,
                        0.5 * (zBoxBot - zRearBot), 0, rRear, 0, rRear, 0, 360));
                }
            }
        }
        else
        {
            zFrontWinLocal = srcDims.FrontWindowZ;
            double rDet = rCryst + tRef + tCas;
            double zDetBot = Math.Min(-lCryst / 2.0 - tLg - lPmt - tCas, -lCryst / 2.0 - tRef - tCas);
            if (vm.IsWellType)
            {
                double dWell = Math.Min(lCryst - 5.0, Math.Max(2.0, vm.WellDepthMm));
                double rWell = Math.Clamp(vm.WellRadiusMm, 1.0, Math.Max(1.0, rDet - 0.5));
                double zWellBot = lCryst / 2.0 - dWell;
                if (zFrontWinLocal > zWellBot)
                {
                    detPrimitives.Add(new ConicalShellPrimitive(
                        ToPlacementFrame(new Vec3(0, 0, 0.5 * (zWellBot + zFrontWinLocal))), detRot,
                        0.5 * (zFrontWinLocal - zWellBot), rWell, rDet, rWell, rDet, 0, 360));
                }
                if (zWellBot > zDetBot)
                {
                    detPrimitives.Add(new ConicalShellPrimitive(
                        ToPlacementFrame(new Vec3(0, 0, 0.5 * (zDetBot + zWellBot))), detRot,
                        0.5 * (zWellBot - zDetBot), 0, rDet, 0, rDet, 0, 360));
                }
            }
            else
            {
                double zMid = 0.5 * (zDetBot + zFrontWinLocal);
                double halfH = Math.Max(0.5, 0.5 * (zFrontWinLocal - zDetBot));
                detPrimitives.Add(new ConicalShellPrimitive(
                    ToPlacementFrame(new Vec3(0, 0, zMid)), detRot, halfH, 0, rDet, 0, rDet, 0, 360));
            }
        }

        // 2. Source / Container / Encapsulation solid(s)
        var srcPrimitives = new List<SolidPrimitive>();
        double standoff = Math.Max(0.0, vm.StandoffDistanceMm);
        bool inWell = vm.IsWellType && vm.SourceInWell;
        double dWellSrc = Math.Min(lCryst - 5.0, Math.Max(2.0, vm.WellDepthMm));
        double zSrcBaseLocal = (inWell ? lCryst / 2.0 - dWellSrc : srcDims.FrontWindowZ) + standoff + vm.SourceZMm;
        var srcLocalRot = Mat3.FromYThenZDeg(vm.SourceTiltThetaDeg, vm.SourceAzimuthPhiDeg);
        var srcWorldRot = Mat3.Multiply(detRot, srcLocalRot);

        if (vm.SourceGeometry == "cylinder_vial")
        {
            double h = srcDims.VialHeight;
            double zCenter = zSrcBaseLocal + 0.5 * h;
            srcPrimitives.Add(new ConicalShellPrimitive(
                ToPlacementFrame(new Vec3(vm.SourceXMm, vm.SourceYMm, zCenter)),
                srcWorldRot, 0.5 * h, 0, srcDims.VialRadius, 0, srcDims.VialRadius, 0, 360));
        }
        else if (vm.SourceGeometry == "marinelli")
        {
            double zCavCeil = srcDims.FrontWindowZ + standoff + vm.SourceZMm;
            double zMarBot = zCavCeil - srcDims.MarinelliDepth;
            double zMarTop = zMarBot + srcDims.MarinelliHeight;
            double zMarMid = 0.5 * (zMarBot + zMarTop);
            Vec3 marCenterWorld = ToPlacementFrame(new Vec3(vm.SourceXMm, vm.SourceYMm, zMarMid));

            void AddMarPart(double zLo, double zHi, double rIn, double rOut)
            {
                if (zHi <= zLo + 1e-4 || rOut <= rIn + 1e-4) return;
                double zPartRel = 0.5 * (zLo + zHi) - zMarMid;
                Vec3 partCenter = marCenterWorld + srcWorldRot.Transform(new Vec3(0, 0, zPartRel));
                srcPrimitives.Add(new ConicalShellPrimitive(
                    partCenter, srcWorldRot, 0.5 * (zHi - zLo), rIn, rOut, rIn, rOut, 0, 360));
            }

            AddMarPart(zMarBot, zCavCeil, srcDims.MarinelliCavityRadius, srcDims.MarinelliRadius);
            AddMarPart(zCavCeil, zMarTop, 0.0, srcDims.MarinelliRadius);
        }
        else if (vm.EncapsulationEnabled)
        {
            double h = srcDims.BodyThickness;
            double zCenter = zSrcBaseLocal + 0.5 * h;
            srcPrimitives.Add(new ConicalShellPrimitive(
                ToPlacementFrame(new Vec3(vm.SourceXMm, vm.SourceYMm, zCenter)),
                srcWorldRot, 0.5 * h, 0, srcDims.BodyRadius, 0, srcDims.BodyRadius, 0, 360));
        }
        else
        {
            // Point / disk source plaque
            srcPrimitives.Add(new ConicalShellPrimitive(
                ToPlacementFrame(new Vec3(vm.SourceXMm, vm.SourceYMm, zSrcBaseLocal)),
                srcWorldRot, 0.1, 0, srcDims.DiskRadius, 0, srcDims.DiskRadius, 0, 360));
        }

        return (new SolidBody("the detector assembly", detPrimitives),
            new SolidBody("the source/container assembly", srcPrimitives));
    }

    private static List<SolidBody> BuildEnvironmentObstacles(MainViewModel vm, EnvironmentGeometryBounds b)
    {
        var bodies = new List<SolidBody>();

        if (vm.IsShieldEnclosure &&
            double.IsFinite(b.RequestedCavityRadiusMm) && b.RequestedCavityRadiusMm > 0 &&
            double.IsFinite(b.RequestedCavityHeightMm) && b.RequestedCavityHeightMm > 0 &&
            b.ShieldOuterRadiusMm > b.RequestedCavityRadiusMm + 1e-4)
        {
            var shieldPrims = new List<SolidPrimitive>();
            double zMidCav = 0.5 * (b.CavityZBotMm + b.CavityZTopMm);
            double hHalfCav = 0.5 * (b.CavityZTopMm - b.CavityZBotMm);
            if (hHalfCav > 1e-4)
            {
                shieldPrims.Add(new ConicalShellPrimitive(
                    new Vec3(0, 0, zMidCav), Mat3.Identity, hHalfCav,
                    b.RequestedCavityRadiusMm, b.ShieldOuterRadiusMm,
                    b.RequestedCavityRadiusMm, b.ShieldOuterRadiusMm, 0, 360));
            }
            if (b.CavityZBotMm - b.ShieldZBotMm > 1e-4)
            {
                shieldPrims.Add(new ConicalShellPrimitive(
                    new Vec3(0, 0, 0.5 * (b.ShieldZBotMm + b.CavityZBotMm)), Mat3.Identity,
                    0.5 * (b.CavityZBotMm - b.ShieldZBotMm),
                    0, b.ShieldOuterRadiusMm, 0, b.ShieldOuterRadiusMm, 0, 360));
            }
            if (b.ShieldZTopMm - b.CavityZTopMm > 1e-4)
            {
                shieldPrims.Add(new ConicalShellPrimitive(
                    new Vec3(0, 0, 0.5 * (b.CavityZTopMm + b.ShieldZTopMm)), Mat3.Identity,
                    0.5 * (b.ShieldZTopMm - b.CavityZTopMm),
                    0, b.ShieldOuterRadiusMm, 0, b.ShieldOuterRadiusMm, 0, 360));
            }

            if (shieldPrims.Count > 0)
                bodies.Add(new SolidBody("the active shield enclosure", shieldPrims));
        }

        if (vm.IsCountingRoom)
        {
            double tTableHalfH = 0.5 * (b.TableZTopMm - b.TableZBotMm);
            if (tTableHalfH > 1e-4 && b.TableLengthXMm > 1e-4 && b.TableWidthYMm > 1e-4)
            {
                bodies.Add(new SolidBody("the counting room bench", new SolidPrimitive[]
                {
                    new OrientedBoxPrimitive(
                        new Vec3(b.TableCenterXMm, 0, 0.5 * (b.TableZBotMm + b.TableZTopMm)),
                        Mat3.Identity,
                        new Vec3(0.5 * b.TableLengthXMm, 0.5 * b.TableWidthYMm, tTableHalfH))
                }));
            }

            double dRoom = b.RoomWallDistanceMm;
            double tWall = b.RoomWallThicknessMm;
            double roomH = b.RoomCeilingZMm - b.RoomFloorZMm;
            double zRoomMid = 0.5 * (b.RoomFloorZMm + b.RoomCeilingZMm);
            if (dRoom > 1e-4 && tWall > 1e-4 && roomH > 1e-4)
            {
                double outerXY = dRoom + tWall;
                double halfWall = 0.5 * tWall;
                double halfRoomH = 0.5 * roomH;
                bodies.Add(new SolidBody("the counting room walls/floor/ceiling", new SolidPrimitive[]
                {
                    new OrientedBoxPrimitive(new Vec3(0, 0, b.RoomFloorZMm - halfWall), Mat3.Identity, new Vec3(outerXY, outerXY, halfWall)),
                    new OrientedBoxPrimitive(new Vec3(0, 0, b.RoomCeilingZMm + halfWall), Mat3.Identity, new Vec3(outerXY, outerXY, halfWall)),
                    new OrientedBoxPrimitive(new Vec3(-dRoom - halfWall, 0, zRoomMid), Mat3.Identity, new Vec3(halfWall, dRoom, halfRoomH)),
                    new OrientedBoxPrimitive(new Vec3(+dRoom + halfWall, 0, zRoomMid), Mat3.Identity, new Vec3(halfWall, dRoom, halfRoomH)),
                    new OrientedBoxPrimitive(new Vec3(0, -dRoom - halfWall, zRoomMid), Mat3.Identity, new Vec3(outerXY, halfWall, halfRoomH)),
                    new OrientedBoxPrimitive(new Vec3(0, +dRoom + halfWall, zRoomMid), Mat3.Identity, new Vec3(outerXY, halfWall, halfRoomH))
                }));
            }
        }

        return bodies;
    }

    private static bool BodiesIntersect(SolidBody a, SolidBody b)
    {
        for (int i = 0; i < a.Primitives.Count; i++)
        {
            for (int j = 0; j < b.Primitives.Count; j++)
            {
                if (PrimitivesIntersect(a.Primitives[i], b.Primitives[j], PenetrationEpsilonMm))
                    return true;
            }
        }
        return false;
    }

    internal static bool PrimitivesIntersect(SolidPrimitive a, SolidPrimitive b, double eps = PenetrationEpsilonMm)
    {
        double sumR = a.BoundingRadius + b.BoundingRadius - eps;
        if (sumR <= 0 || (b.Center - a.Center).LengthSq >= sumR * sumR)
            return false;

        if (!a.WorldAabb.Intersects(b.WorldAabb, eps, out Aabb3 overlapAabb))
            return false;

        return (a, b) switch
        {
            (OrientedBoxPrimitive ba, OrientedBoxPrimitive bb) => ObbIntersectsObb(ba, bb, eps),
            (OrientedBoxPrimitive box, SphereShellPrimitive sph) => ObbIntersectsSphere(box, sph, overlapAabb, eps),
            (SphereShellPrimitive sph, OrientedBoxPrimitive box) => ObbIntersectsSphere(box, sph, overlapAabb, eps),
            (SphereShellPrimitive sa, SphereShellPrimitive sb) => SphereIntersectsSphere(sa, sb, overlapAabb, eps),
            _ => GeneralPrimitivesIntersect(a, b, overlapAabb, eps)
        };
    }

    private static bool ObbIntersectsObb(OrientedBoxPrimitive a, OrientedBoxPrimitive b, double eps)
    {
        var d = b.Center - a.Center;
        Vec3[] axesA = { a.Rot.Col0, a.Rot.Col1, a.Rot.Col2 };
        Vec3[] axesB = { b.Rot.Col0, b.Rot.Col1, b.Rot.Col2 };
        double[] extA = { a.HalfExtents.X, a.HalfExtents.Y, a.HalfExtents.Z };
        double[] extB = { b.HalfExtents.X, b.HalfExtents.Y, b.HalfExtents.Z };

        // 3 axes of A
        for (int i = 0; i < 3; i++)
        {
            double rB = 0.0;
            for (int j = 0; j < 3; j++)
                rB += Math.Abs(axesA[i].Dot(axesB[j])) * extB[j];
            if (Math.Abs(d.Dot(axesA[i])) >= extA[i] + rB - eps)
                return false;
        }

        // 3 axes of B
        for (int j = 0; j < 3; j++)
        {
            double rA = 0.0;
            for (int i = 0; i < 3; i++)
                rA += Math.Abs(axesA[i].Dot(axesB[j])) * extA[i];
            if (Math.Abs(d.Dot(axesB[j])) >= rA + extB[j] - eps)
                return false;
        }

        // 9 cross-product axes
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                var axis = axesA[i].Cross(axesB[j]);
                double lenSq = axis.LengthSq;
                if (lenSq < 1e-12) continue;
                double invLen = 1.0 / Math.Sqrt(lenSq);
                axis = axis * invLen;

                double rA = 0.0, rB = 0.0;
                for (int k = 0; k < 3; k++)
                {
                    rA += Math.Abs(axis.Dot(axesA[k])) * extA[k];
                    rB += Math.Abs(axis.Dot(axesB[k])) * extB[k];
                }
                if (Math.Abs(d.Dot(axis)) >= rA + rB - eps)
                    return false;
            }
        }

        return true;
    }

    private static bool ObbIntersectsSphere(OrientedBoxPrimitive box, SphereShellPrimitive sph, in Aabb3 overlapAabb, double eps)
    {
        if (!sph.IsFullPhi)
            return GeneralPrimitivesIntersect(box, sph, overlapAabb, eps);

        var cLocal = box.WorldToLocal(sph.Center);
        var h = box.HalfExtents;
        var clamped = new Vec3(
            Math.Clamp(cLocal.X, -h.X, h.X),
            Math.Clamp(cLocal.Y, -h.Y, h.Y),
            Math.Clamp(cLocal.Z, -h.Z, h.Z));
        double minDist = (cLocal - clamped).Length;
        if (minDist >= sph.OuterR - eps)
            return false;

        if (sph.InnerR <= 0.0)
            return true;

        var farCorner = new Vec3(
            cLocal.X >= 0 ? -h.X : h.X,
            cLocal.Y >= 0 ? -h.Y : h.Y,
            cLocal.Z >= 0 ? -h.Z : h.Z);
        double maxDist = (cLocal - farCorner).Length;
        return maxDist > sph.InnerR + eps;
    }

    private static bool SphereIntersectsSphere(SphereShellPrimitive a, SphereShellPrimitive b, in Aabb3 overlapAabb, double eps)
    {
        if (!a.IsFullPhi || !b.IsFullPhi)
            return GeneralPrimitivesIntersect(a, b, overlapAabb, eps);

        double d = (b.Center - a.Center).Length;
        if (d >= a.OuterR + b.OuterR - eps) return false;
        if (a.InnerR > 0.0 && d + b.OuterR <= a.InnerR + eps) return false;
        if (b.InnerR > 0.0 && d + a.OuterR <= b.InnerR + eps) return false;
        return true;
    }

    /// <summary>
    /// Constructive overlap test: every true result requires an explicit 3D witness point
    /// strictly inside both solids' physical walls (zero false positives for hollow shells),
    /// combining segment-to-OBB analytical slab clipping, dense wall-shell surface/mid-layer
    /// ring sampling, and an overlap-AABB interior grid.
    /// </summary>
    private static bool GeneralPrimitivesIntersect(SolidPrimitive a, SolidPrimitive b, in Aabb3 overlapAabb, double eps)
    {
        // 1. Segment-vs-OBB slab clipping catches thin plates/walls pierced by cylinder/tube/cone generators
        if (b is OrientedBoxPrimitive boxB && AnyPrimitiveSegmentEntersBox(a, boxB, eps))
            return true;
        if (a is OrientedBoxPrimitive boxA && AnyPrimitiveSegmentEntersBox(b, boxA, eps))
            return true;

        // 2. Shell/surface & mid-wall sample points from A tested against B, and vice versa
        if (SamplePointsHitPartner(a, b, overlapAabb, eps))
            return true;
        if (SamplePointsHitPartner(b, a, overlapAabb, eps))
            return true;
        if (a is OrientedBoxPrimitive oboxA && AnyBoxEdgeSamplesHitPartner(oboxA, b, eps))
            return true;
        if (b is OrientedBoxPrimitive oboxB && AnyBoxEdgeSamplesHitPartner(oboxB, a, eps))
            return true;

        // 3. Adaptive 3D grid over the shared world intersection AABB
        const int GridN = 11;
        double dx = (overlapAabb.Max.X - overlapAabb.Min.X) / GridN;
        double dy = (overlapAabb.Max.Y - overlapAabb.Min.Y) / GridN;
        double dz = (overlapAabb.Max.Z - overlapAabb.Min.Z) / GridN;

        for (int ix = 0; ix < GridN; ix++)
        {
            double wx = overlapAabb.Min.X + (ix + 0.5) * dx;
            for (int iy = 0; iy < GridN; iy++)
            {
                double wy = overlapAabb.Min.Y + (iy + 0.5) * dy;
                for (int iz = 0; iz < GridN; iz++)
                {
                    var pt = new Vec3(wx, wy, overlapAabb.Min.Z + (iz + 0.5) * dz);
                    if (a.IsStrictlyInside(pt, eps) && b.IsStrictlyInside(pt, eps))
                        return true;
                }
            }
        }

        return false;
    }

    private static bool AnyPrimitiveSegmentEntersBox(SolidPrimitive prim, OrientedBoxPrimitive box, double eps)
    {
        if (prim is ConicalShellPrimitive cone)
        {
            const double DegToRad = Math.PI / 180.0;
            const int AngleSteps = 24;
            double zSpan = Math.Max(0.0, cone.HalfH - 2.0 * eps);
            if (zSpan <= 0.0) return false;
            double z0 = -zSpan;
            double z1 = +zSpan;
            var (rIn0, rOut0) = cone.RadiiAtZ(z0);
            var (rIn1, rOut1) = cone.RadiiAtZ(z1);

            bool TestRadiusPair(double r0, double r1, double phiRad)
            {
                double c = Math.Cos(phiRad), s = Math.Sin(phiRad);
                var w0 = cone.LocalToWorld(new Vec3(r0 * c, r0 * s, z0));
                var w1 = cone.LocalToWorld(new Vec3(r1 * c, r1 * s, z1));
                return TryClipSegmentMidpointToBox(w0, w1, box, eps, out var midWorld) &&
                       cone.IsStrictlyInside(midWorld, eps);
            }

            if (rIn0 <= 0.0 && rIn1 <= 0.0 && cone.IsFullPhi)
            {
                var axisW0 = cone.LocalToWorld(new Vec3(0, 0, z0));
                var axisW1 = cone.LocalToWorld(new Vec3(0, 0, z1));
                if (TryClipSegmentMidpointToBox(axisW0, axisW1, box, eps, out var axisMid) &&
                    cone.IsStrictlyInside(axisMid, eps))
                    return true;
            }

            for (int k = 0; k < AngleSteps; k++)
            {
                double frac = cone.IsFullPhi ? (double)k / AngleSteps : (k + 0.5) / AngleSteps;
                double phiDeg = cone.StartPhiDeg + frac * cone.DeltaPhiDeg;
                double phiRad = phiDeg * DegToRad;

                double[] rFracs = { 0.15, 0.50, 0.85 };
                foreach (double rf in rFracs)
                {
                    double r0 = rIn0 + rf * Math.Max(0.0, rOut0 - rIn0);
                    double r1 = rIn1 + rf * Math.Max(0.0, rOut1 - rIn1);
                    if ((r0 > eps || r1 > eps) && TestRadiusPair(r0, r1, phiRad))
                        return true;
                }
            }
        }
        return false;
    }

    private static bool AnyBoxEdgeSamplesHitPartner(OrientedBoxPrimitive box, SolidPrimitive partner, double eps)
    {
        double inset = 1.5 * eps;
        double hx = box.HalfExtents.X - inset;
        double hy = box.HalfExtents.Y - inset;
        double hz = box.HalfExtents.Z - inset;
        if (hx <= 0 || hy <= 0 || hz <= 0) return false;

        const int EdgeSteps = 32;
        bool TestEdge(Vec3 l0, Vec3 l1)
        {
            for (int i = 0; i <= EdgeSteps; i++)
            {
                double t = (double)i / EdgeSteps;
                var pt = box.LocalToWorld(l0 + t * (l1 - l0));
                if (box.IsStrictlyInside(pt, eps) && partner.IsStrictlyInside(pt, eps))
                    return true;
            }
            return false;
        }

        // 4 X-parallel, 4 Y-parallel, 4 Z-parallel edges slightly inset inside the box
        foreach (double sy in new[] { -hy, +hy })
        foreach (double sz in new[] { -hz, +hz })
            if (TestEdge(new Vec3(-hx, sy, sz), new Vec3(+hx, sy, sz))) return true;

        foreach (double sx in new[] { -hx, +hx })
        foreach (double sz in new[] { -hz, +hz })
            if (TestEdge(new Vec3(sx, -hy, sz), new Vec3(sx, +hy, sz))) return true;

        foreach (double sx in new[] { -hx, +hx })
        foreach (double sy in new[] { -hy, +hy })
            if (TestEdge(new Vec3(sx, sy, -hz), new Vec3(sx, sy, +hz))) return true;

        return false;
    }

    private static bool TryClipSegmentMidpointToBox(Vec3 w0, Vec3 w1, OrientedBoxPrimitive box, double eps, out Vec3 midWorld)
    {
        var p0 = box.WorldToLocal(w0);
        var p1 = box.WorldToLocal(w1);
        var dir = p1 - p0;
        double hx = box.HalfExtents.X - eps;
        double hy = box.HalfExtents.Y - eps;
        double hz = box.HalfExtents.Z - eps;
        if (hx <= 0 || hy <= 0 || hz <= 0)
        {
            midWorld = default;
            return false;
        }

        double tMin = 0.0;
        double tMax = 1.0;

        static bool ClipAxis(double origin, double delta, double limit, ref double t0, ref double t1)
        {
            if (Math.Abs(delta) < 1e-12)
                return Math.Abs(origin) < limit;
            double inv = 1.0 / delta;
            double a = (-limit - origin) * inv;
            double b = (limit - origin) * inv;
            if (a > b) (a, b) = (b, a);
            t0 = Math.Max(t0, a);
            t1 = Math.Min(t1, b);
            return t0 < t1;
        }

        if (ClipAxis(p0.X, dir.X, hx, ref tMin, ref tMax) &&
            ClipAxis(p0.Y, dir.Y, hy, ref tMin, ref tMax) &&
            ClipAxis(p0.Z, dir.Z, hz, ref tMin, ref tMax) &&
            tMax - tMin > 1e-7)
        {
            double tMid = 0.5 * (tMin + tMax);
            midWorld = w0 + tMid * (w1 - w0);
            return box.IsStrictlyInside(midWorld, eps);
        }

        midWorld = default;
        return false;
    }

    private static bool SamplePointsHitPartner(SolidPrimitive source, SolidPrimitive partner, in Aabb3 overlapAabb, double eps)
    {
        switch (source)
        {
            case ConicalShellPrimitive cone:
                const int ZSteps = 15;
                const int PhiSteps = 24;
                const double DegToRad = Math.PI / 180.0;

                double zSpan = Math.Max(0.0, cone.HalfH - 2.0 * eps);
                if (zSpan <= 0.0) return false;
                double[] rFracs = { 0.05, 0.25, 0.50, 0.75, 0.95 };

                for (int iz = 0; iz < ZSteps; iz++)
                {
                    double zFrac = ZSteps == 1 ? 0.5 : (double)iz / (ZSteps - 1);
                    double z = -zSpan + 2.0 * zSpan * zFrac;
                    var (rIn, rOut) = cone.RadiiAtZ(z);
                    double thick = rOut - rIn;
                    if (thick <= 2.0 * eps) continue;

                    double rSafeIn = rIn > 0.0 ? rIn + 1.5 * eps : 0.0;
                    double rSafeOut = rOut - 1.5 * eps;
                    if (rSafeOut <= rSafeIn) continue;

                    if (rIn <= 0.0 && cone.IsFullPhi)
                    {
                        var centerPt = cone.LocalToWorld(new Vec3(0, 0, z));
                        if (cone.IsStrictlyInside(centerPt, eps) && partner.IsStrictlyInside(centerPt, eps))
                            return true;
                    }

                    foreach (double rf in rFracs)
                    {
                        double r = rSafeIn + rf * (rSafeOut - rSafeIn);
                        for (int ip = 0; ip < PhiSteps; ip++)
                        {
                            double phiFrac = cone.IsFullPhi ? (double)ip / PhiSteps : (ip + 0.5) / PhiSteps;
                            double phi = (cone.StartPhiDeg + phiFrac * cone.DeltaPhiDeg) * DegToRad;
                            var pt = cone.LocalToWorld(new Vec3(r * Math.Cos(phi), r * Math.Sin(phi), z));
                            if (cone.IsStrictlyInside(pt, eps) && partner.IsStrictlyInside(pt, eps))
                                return true;
                        }
                    }
                }
                return false;

            case OrientedBoxPrimitive box:
                // Clip world overlap AABB corners into box local bounds so huge walls/tables
                // sample densely ONLY inside the actual overlap region!
                var localMin = new Vec3(-box.HalfExtents.X + eps, -box.HalfExtents.Y + eps, -box.HalfExtents.Z + eps);
                var localMax = new Vec3(+box.HalfExtents.X - eps, +box.HalfExtents.Y - eps, +box.HalfExtents.Z - eps);
                if (localMin.X >= localMax.X || localMin.Y >= localMax.Y || localMin.Z >= localMax.Z)
                    return false;

                var clippedMin = new Vec3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
                var clippedMax = new Vec3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
                for (int cx = 0; cx <= 1; cx++)
                for (int cy = 0; cy <= 1; cy++)
                for (int cz = 0; cz <= 1; cz++)
                {
                    var cornerW = new Vec3(
                        cx == 0 ? overlapAabb.Min.X : overlapAabb.Max.X,
                        cy == 0 ? overlapAabb.Min.Y : overlapAabb.Max.Y,
                        cz == 0 ? overlapAabb.Min.Z : overlapAabb.Max.Z);
                    var cornerL = box.WorldToLocal(cornerW);
                    clippedMin = new Vec3(Math.Min(clippedMin.X, cornerL.X), Math.Min(clippedMin.Y, cornerL.Y), Math.Min(clippedMin.Z, cornerL.Z));
                    clippedMax = new Vec3(Math.Max(clippedMax.X, cornerL.X), Math.Max(clippedMax.Y, cornerL.Y), Math.Max(clippedMax.Z, cornerL.Z));
                }

                double lx0 = Math.Max(localMin.X, clippedMin.X);
                double ly0 = Math.Max(localMin.Y, clippedMin.Y);
                double lz0 = Math.Max(localMin.Z, clippedMin.Z);
                double lx1 = Math.Min(localMax.X, clippedMax.X);
                double ly1 = Math.Min(localMax.Y, clippedMax.Y);
                double lz1 = Math.Min(localMax.Z, clippedMax.Z);
                if (lx0 > lx1 || ly0 > ly1 || lz0 > lz1)
                    return false;

                const int BoxGrid = 7;
                for (int ix = 0; ix < BoxGrid; ix++)
                {
                    double fx = BoxGrid == 1 ? 0.5 : (double)ix / (BoxGrid - 1);
                    double lx = lx0 + fx * (lx1 - lx0);
                    for (int iy = 0; iy < BoxGrid; iy++)
                    {
                        double fy = BoxGrid == 1 ? 0.5 : (double)iy / (BoxGrid - 1);
                        double ly = ly0 + fy * (ly1 - ly0);
                        for (int iz = 0; iz < BoxGrid; iz++)
                        {
                            double fz = BoxGrid == 1 ? 0.5 : (double)iz / (BoxGrid - 1);
                            double lz = lz0 + fz * (lz1 - lz0);
                            var pt = box.LocalToWorld(new Vec3(lx, ly, lz));
                            if (box.IsStrictlyInside(pt, eps) && partner.IsStrictlyInside(pt, eps))
                                return true;
                        }
                    }
                }
                return false;

            case SphereShellPrimitive sph:
                const int ThetaSteps = 10;
                const int PhiSphSteps = 18;
                const double DegToRadS = Math.PI / 180.0;
                double rSIn = sph.InnerR > 0 ? sph.InnerR + 1.5 * eps : 0.0;
                double rSOut = sph.OuterR - 1.5 * eps;
                if (rSOut <= rSIn) return false;

                foreach (double rf in new[] { 0.05, 0.5, 0.95 })
                {
                    double r = rSIn + rf * (rSOut - rSIn);
                    for (int it = 0; it < ThetaSteps; it++)
                    {
                        double theta = Math.PI * (it + 0.5) / ThetaSteps;
                        double sinT = Math.Sin(theta), cosT = Math.Cos(theta);
                        for (int ip = 0; ip < PhiSphSteps; ip++)
                        {
                            double phiFrac = sph.IsFullPhi ? (double)ip / PhiSphSteps : (ip + 0.5) / PhiSphSteps;
                            double phi = (sph.StartPhiDeg + phiFrac * sph.DeltaPhiDeg) * DegToRadS;
                            var pt = sph.LocalToWorld(new Vec3(r * sinT * Math.Cos(phi), r * sinT * Math.Sin(phi), r * cosT));
                            if (sph.IsStrictlyInside(pt, eps) && partner.IsStrictlyInside(pt, eps))
                                return true;
                        }
                    }
                }
                return false;

            default:
                return false;
        }
    }

    private static bool IsInsideSector(double x, double y, bool hasXY, double startPhiDeg, double deltaPhiDeg, double eps, double radialScale)
    {
        if (!hasXY)
        {
            // Points exactly on the local Z symmetry axis are only interior to a full-360° solid.
            return false;
        }

        double angleDeg = Math.Atan2(y, x) * (180.0 / Math.PI);
        double relDeg = ((angleDeg - startPhiDeg) % 360.0 + 360.0) % 360.0;
        double angularEpsDeg = Math.Atan2(eps, Math.Max(radialScale, eps)) * (180.0 / Math.PI);
        return relDeg > angularEpsDeg && relDeg < deltaPhiDeg - angularEpsDeg;
    }
}
