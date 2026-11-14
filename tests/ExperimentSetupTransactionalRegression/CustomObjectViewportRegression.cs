using System;
using System.Numerics;
using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class CustomObjectViewportRegression
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    internal static void Run()
    {
        Console.WriteLine("Running CustomObjectViewportRegression...");
        CheckTransformParity();
        CheckWorldAabbAllShapes();
        Check3DBoundsAndZoomOut();
        Check2DBoundsZoomOutAndProjectionModes();
        CheckRenderAllSixShapes3DAnd2D();
        Console.WriteLine("CustomObjectViewportRegression: Stage 5 custom object 3D/2D transform parity, AABB, zoom bounds, projection modes and rendering passed.");
    }

    private static void CheckTransformParity()
    {
        var cases = new[]
        {
            (rx: 27.5, ry: -43.25, rz: 61.75, tx: -125.5, ty: 340.25, tz: 88.75),
            (rx: 90.0, ry: 45.0, rz: -30.0, tx: 500.0, ty: -210.0, tz: 1234.5),
            (rx: -135.0, ry: 12.5, rz: 175.0, tx: 0.0, ty: 0.0, tz: -420.0)
        };

        var localSamples = new[]
        {
            new EnvironmentObjectGeometry.Vec3(17.3, -29.1, 44.8),
            new EnvironmentObjectGeometry.Vec3(-50.0, 12.0, -33.0),
            new EnvironmentObjectGeometry.Vec3(0.0, 0.0, 100.0),
            new EnvironmentObjectGeometry.Vec3(100.0, 0.0, 0.0),
            new EnvironmentObjectGeometry.Vec3(0.0, 100.0, 0.0)
        };

        foreach (var c in cases)
        {
            var obj = new EnvironmentCustomObject
            {
                Shape = EnvironmentObjectShapes.Box,
                SizeXMm = 20,
                SizeYMm = 20,
                SizeZMm = 20,
                XMm = c.tx,
                YMm = c.ty,
                ZMm = c.tz,
                RotXDeg = c.rx,
                RotYDeg = c.ry,
                RotZDeg = c.rz
            };

            Matrix4x4 m3d = EventDisplay3DControl.BuildCustomObjectTransformMatrix(obj);
            var rGeom = EnvironmentObjectGeometry.Mat3.FromIntrinsicZYXDeg(c.rx, c.ry, c.rz);
            var tVec = new EnvironmentObjectGeometry.Vec3(c.tx, c.ty, c.tz);

            foreach (var p in localSamples)
            {
                Vector3 w3d = Vector3.Transform(new Vector3((float)p.X, (float)p.Y, (float)p.Z), m3d);
                var wGeom = tVec + rGeom.Transform(p);
                var wExplicit = ApplyExplicitIntrinsicZyxAndTranslate(p, c.rx, c.ry, c.rz, c.tx, c.ty, c.tz);

                Require(Math.Abs(w3d.X - wGeom.X) <= 1e-2 &&
                        Math.Abs(w3d.Y - wGeom.Y) <= 1e-2 &&
                        Math.Abs(w3d.Z - wGeom.Z) <= 1e-2,
                    $"BuildCustomObjectTransformMatrix must match Mat3.FromIntrinsicZYXDeg for ({c.rx},{c.ry},{c.rz})");

                Require(Math.Abs(wGeom.X - wExplicit.X) <= 1e-9 &&
                        Math.Abs(wGeom.Y - wExplicit.Y) <= 1e-9 &&
                        Math.Abs(wGeom.Z - wExplicit.Z) <= 1e-9,
                    $"Mat3.FromIntrinsicZYXDeg must match Rz*Ry*Rx explicitly for ({c.rx},{c.ry},{c.rz})");
            }
        }
    }

    private static EnvironmentObjectGeometry.Vec3 ApplyExplicitIntrinsicZyxAndTranslate(
        EnvironmentObjectGeometry.Vec3 p,
        double rxDeg, double ryDeg, double rzDeg,
        double tx, double ty, double tz)
    {
        const double degToRad = Math.PI / 180.0;
        double ax = rxDeg * degToRad, ay = ryDeg * degToRad, az = rzDeg * degToRad;
        // R = Rz * Ry * Rx
        double y1 = Math.Cos(ax) * p.Y - Math.Sin(ax) * p.Z;
        double z1 = Math.Sin(ax) * p.Y + Math.Cos(ax) * p.Z;
        double x1 = p.X;

        double x2 = Math.Cos(ay) * x1 + Math.Sin(ay) * z1;
        double z2 = -Math.Sin(ay) * x1 + Math.Cos(ay) * z1;
        double y2 = y1;

        double x3 = Math.Cos(az) * x2 - Math.Sin(az) * y2;
        double y3 = Math.Sin(az) * x2 + Math.Cos(az) * y2;
        double z3 = z2;

        return new EnvironmentObjectGeometry.Vec3(x3 + tx, y3 + ty, z3 + tz);
    }

    private static void CheckWorldAabbAllShapes()
    {
        // 1. Rotated box
        var box = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 90,
            SizeYMm = 50,
            SizeZMm = 140,
            XMm = 40,
            YMm = -25,
            ZMm = 110,
            RotXDeg = 22,
            RotYDeg = -37,
            RotZDeg = 53
        };
        VerifyAabbMatchesSampledPoints(box, SampleBoxSurfacePoints(90, 50, 140), 0.05, "rotated box");

        // 2. Rotated hollow_box ("none" and "z_ends")
        var hollowNone = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.HollowBox,
            OuterSizeXMm = 120,
            OuterSizeYMm = 80,
            OuterSizeZMm = 160,
            WallThicknessMm = 12,
            OpenEnds = EnvironmentObjectOpenEnds.None,
            XMm = -60,
            YMm = 30,
            ZMm = 80,
            RotXDeg = -18,
            RotYDeg = 41,
            RotZDeg = -29
        };
        VerifyAabbMatchesSampledPoints(hollowNone, SampleBoxSurfacePoints(120, 80, 160), 0.05, "hollow_box (none)");

        var hollowZEnds = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.HollowBox,
            OuterSizeXMm = 120,
            OuterSizeYMm = 80,
            OuterSizeZMm = 160,
            WallThicknessMm = 12,
            OpenEnds = EnvironmentObjectOpenEnds.ZEnds,
            XMm = -60,
            YMm = 30,
            ZMm = 80,
            RotXDeg = -18,
            RotYDeg = 41,
            RotZDeg = -29
        };
        VerifyAabbMatchesSampledPoints(hollowZEnds, SampleBoxSurfacePoints(120, 80, 160), 0.05, "hollow_box (z_ends)");

        // 3. Full and sector cylinder
        var fullCyl = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Cylinder,
            RadiusMm = 45,
            HeightMm = 130,
            StartPhiDeg = 0,
            DeltaPhiDeg = 360,
            XMm = 15,
            YMm = -40,
            ZMm = 95,
            RotXDeg = 31,
            RotYDeg = -24,
            RotZDeg = 47
        };
        VerifyAabbMatchesSampledPoints(fullCyl, SampleConicalSectorPoints(0, 45, 0, 45, 130, 0, 360), 0.05, "full cylinder");

        var sectorCyl = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Cylinder,
            RadiusMm = 55,
            HeightMm = 110,
            StartPhiDeg = 35,
            DeltaPhiDeg = 110,
            XMm = -30,
            YMm = 45,
            ZMm = -70,
            RotXDeg = -21,
            RotYDeg = 38,
            RotZDeg = -64
        };
        VerifyAabbMatchesSampledPoints(sectorCyl, SampleConicalSectorPoints(0, 55, 0, 55, 110, 35, 110), 0.05, "sector cylinder");

        // 4. Sector tube
        var sectorTube = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Tube,
            InnerRadiusMm = 30,
            OuterRadiusMm = 65,
            HeightMm = 120,
            StartPhiDeg = -50,
            DeltaPhiDeg = 140,
            XMm = 75,
            YMm = 20,
            ZMm = -55,
            RotXDeg = -28,
            RotYDeg = 19,
            RotZDeg = 72
        };
        VerifyAabbMatchesSampledPoints(sectorTube, SampleConicalSectorPoints(30, 65, 30, 65, 120, -50, 140), 0.05, "sector tube");

        // 5. Sector cone (hollow tapered frustum)
        var sectorCone = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Cone,
            InnerRadiusBottomMm = 20,
            OuterRadiusBottomMm = 70,
            InnerRadiusTopMm = 10,
            OuterRadiusTopMm = 40,
            HeightMm = 110,
            StartPhiDeg = 20,
            DeltaPhiDeg = 210,
            XMm = -80,
            YMm = -35,
            ZMm = 140,
            RotXDeg = -15,
            RotYDeg = 52,
            RotZDeg = -33
        };
        VerifyAabbMatchesSampledPoints(sectorCone, SampleConicalSectorPoints(20, 70, 10, 40, 110, 20, 210), 0.05, "sector cone");

        // 6. Full sphere, hollow shell sphere, and sector sphere shell
        var fullSphere = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Sphere,
            RadiusMm = 60,
            InnerRadiusMm = 25,
            StartPhiDeg = 0,
            DeltaPhiDeg = 360,
            XMm = 50,
            YMm = -90,
            ZMm = 35,
            RotXDeg = 27,
            RotYDeg = -41,
            RotZDeg = 63
        };
        VerifyAabbMatchesSampledPoints(fullSphere, SampleSphereSectorPoints(25, 60, 0, 360), 0.05, "hollow sphere");

        var sectorSphere = new EnvironmentCustomObject
        {
            Shape = EnvironmentObjectShapes.Sphere,
            RadiusMm = 60,
            InnerRadiusMm = 30,
            StartPhiDeg = 40,
            DeltaPhiDeg = 95,
            XMm = -25,
            YMm = 60,
            ZMm = 105,
            RotXDeg = 33,
            RotYDeg = -17,
            RotZDeg = 51
        };
        VerifyAabbMatchesSampledPoints(sectorSphere, SampleSphereSectorPoints(30, 60, 40, 95), 0.05, "sector sphere");
    }

    private static EnvironmentObjectGeometry.Vec3[] SampleBoxSurfacePoints(double sx, double sy, double sz)
    {
        double hx = 0.5 * sx, hy = 0.5 * sy, hz = 0.5 * sz;
        return new[]
        {
            new EnvironmentObjectGeometry.Vec3(-hx, -hy, -hz),
            new EnvironmentObjectGeometry.Vec3(-hx, -hy, +hz),
            new EnvironmentObjectGeometry.Vec3(-hx, +hy, -hz),
            new EnvironmentObjectGeometry.Vec3(-hx, +hy, +hz),
            new EnvironmentObjectGeometry.Vec3(+hx, -hy, -hz),
            new EnvironmentObjectGeometry.Vec3(+hx, -hy, +hz),
            new EnvironmentObjectGeometry.Vec3(+hx, +hy, -hz),
            new EnvironmentObjectGeometry.Vec3(+hx, +hy, +hz)
        };
    }

    private static EnvironmentObjectGeometry.Vec3[] SampleConicalSectorPoints(
        double rInBot, double rOutBot,
        double rInTop, double rOutTop,
        double height, double startPhiDeg, double deltaPhiDeg)
    {
        const double degToRad = Math.PI / 180.0;
        double hz = 0.5 * height;
        int steps = Math.Max(72, (int)Math.Ceiling(deltaPhiDeg * 2.0)); // 0.5-deg max step
        var pts = new System.Collections.Generic.List<EnvironmentObjectGeometry.Vec3>(steps * 4 + 16);

        void AddRing(double r, double z)
        {
            for (int i = 0; i <= steps; i++)
            {
                double phi = (startPhiDeg + deltaPhiDeg * i / steps) * degToRad;
                pts.Add(new EnvironmentObjectGeometry.Vec3(r * Math.Cos(phi), r * Math.Sin(phi), z));
            }
        }

        AddRing(rInBot, -hz);
        AddRing(rOutBot, -hz);
        AddRing(rInTop, +hz);
        AddRing(rOutTop, +hz);
        return pts.ToArray();
    }

    private static EnvironmentObjectGeometry.Vec3[] SampleSphereSectorPoints(
        double rIn, double rOut, double startPhiDeg, double deltaPhiDeg)
    {
        const double degToRad = Math.PI / 180.0;
        int thetaSteps = 180; // 1 deg -> <= 0.003 mm chord sagitta at R=60
        int phiSteps = Math.Max(72, (int)Math.Ceiling(deltaPhiDeg * 2.0)); // 0.5 deg
        var pts = new System.Collections.Generic.List<EnvironmentObjectGeometry.Vec3>(thetaSteps * phiSteps + 4);
        double[] radii = rIn > 0.0 ? new[] { rIn, rOut } : new[] { 0.0, rOut };

        foreach (double r in radii)
        {
            pts.Add(new EnvironmentObjectGeometry.Vec3(0, 0, r));
            pts.Add(new EnvironmentObjectGeometry.Vec3(0, 0, -r));
            for (int it = 1; it < thetaSteps; it++)
            {
                double theta = Math.PI * it / thetaSteps;
                double sinT = r * Math.Sin(theta);
                double z = r * Math.Cos(theta);
                for (int ip = 0; ip <= phiSteps; ip++)
                {
                    double phi = (startPhiDeg + deltaPhiDeg * ip / phiSteps) * degToRad;
                    pts.Add(new EnvironmentObjectGeometry.Vec3(sinT * Math.Cos(phi), sinT * Math.Sin(phi), z));
                }
            }
        }
        return pts.ToArray();
    }

    private static void VerifyAabbMatchesSampledPoints(
        EnvironmentCustomObject obj,
        EnvironmentObjectGeometry.Vec3[] localPoints,
        double toleranceMm,
        string label)
    {
        bool ok = EventDisplay3DControl.TryComputeCustomObjectWorldAabb(obj, out Vector3 aabbMin, out Vector3 aabbMax);
        Require(ok, $"TryComputeCustomObjectWorldAabb must succeed for {label}");

        var rot = EnvironmentObjectGeometry.Mat3.FromIntrinsicZYXDeg(obj.RotXDeg, obj.RotYDeg, obj.RotZDeg);
        var center = new EnvironmentObjectGeometry.Vec3(obj.XMm, obj.YMm, obj.ZMm);

        double sMinX = double.PositiveInfinity, sMinY = double.PositiveInfinity, sMinZ = double.PositiveInfinity;
        double sMaxX = double.NegativeInfinity, sMaxY = double.NegativeInfinity, sMaxZ = double.NegativeInfinity;
        foreach (var lp in localPoints)
        {
            var wp = center + rot.Transform(lp);
            if (wp.X < sMinX) sMinX = wp.X;
            if (wp.Y < sMinY) sMinY = wp.Y;
            if (wp.Z < sMinZ) sMinZ = wp.Z;
            if (wp.X > sMaxX) sMaxX = wp.X;
            if (wp.Y > sMaxY) sMaxY = wp.Y;
            if (wp.Z > sMaxZ) sMaxZ = wp.Z;
        }

        double err = Math.Max(
            Math.Max(Math.Abs(aabbMin.X - sMinX), Math.Abs(aabbMax.X - sMaxX)),
            Math.Max(
                Math.Max(Math.Abs(aabbMin.Y - sMinY), Math.Abs(aabbMax.Y - sMaxY)),
                Math.Max(Math.Abs(aabbMin.Z - sMinZ), Math.Abs(aabbMax.Z - sMaxZ))));

        Require(err <= toleranceMm,
            $"AABB mismatch for {label}: max err {err:F4} mm > {toleranceMm} mm (computed=[{aabbMin}..{aabbMax}], sampled=[({sMinX:F2},{sMinY:F2},{sMinZ:F2})..({sMaxX:F2},{sMaxY:F2},{sMaxZ:F2})])");
    }

    private static float ReflectSceneRadiusMm(MainViewModel vm)
    {
        var mi = typeof(EventDisplay3DControl).GetMethod("ComputeEnvironment3DBounds", PrivateStatic);
        Require(mi != null, "ComputeEnvironment3DBounds method must exist on EventDisplay3DControl");
        object? bounds = mi!.Invoke(null, new object[] { vm });
        Require(bounds != null, "ComputeEnvironment3DBounds must return non-null");
        var prop = bounds!.GetType().GetProperty("SceneRadiusMm");
        Require(prop != null, "Environment3DBounds must expose SceneRadiusMm");
        return (float)prop!.GetValue(bounds)!;
    }

    private static void Check3DBoundsAndZoomOut()
    {
        var baseVm = new MainViewModel();
        float baseRadius = ReflectSceneRadiusMm(baseVm);
        var c3dBase = new EventDisplay3DControl { DataContext = baseVm };
        c3dBase.ResetView();
        float baseResetDist = c3dBase.CameraDistance;
        float baseMaxDist = c3dBase.GetMaxCameraDistance();
        float baseFar = c3dBase.GetEffectiveFarPlaneDistance();

        // Disabled huge/far object must NOT inflate 3D bounds or zoom limits
        var farObj = new EnvironmentCustomObject
        {
            Name = "Far Shield Wall",
            IsEnabled = false,
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 2000,
            SizeYMm = 1800,
            SizeZMm = 2500,
            XMm = 6500,
            YMm = -400,
            ZMm = 2000,
            RotXDeg = 15,
            RotYDeg = 25,
            RotZDeg = -35
        };
        baseVm.EnvironmentCustomObjects.Add(farObj);
        Require(!EventDisplay3DControl.HasEnabledCustomObjects(baseVm),
            "Disabled custom object must keep HasEnabledCustomObjects false");
        Require(Math.Abs(ReflectSceneRadiusMm(baseVm) - baseRadius) < 1e-3f,
            "Disabled far custom object must not inflate SceneRadiusMm");
        c3dBase.ResetView();
        Require(Math.Abs(c3dBase.CameraDistance - baseResetDist) < 1e-3f,
            "Disabled far custom object must not change ResetView CameraDistance");
        Require(Math.Abs(c3dBase.GetMaxCameraDistance() - baseMaxDist) < 1e-3f,
            "Disabled far custom object must not change GetMaxCameraDistance");
        Require(Math.Abs(c3dBase.GetEffectiveFarPlaneDistance() - baseFar) < 1e-3f,
            "Disabled far custom object must not change GetEffectiveFarPlaneDistance");

        // Enabling it must dynamically expand SceneRadiusMm, ResetView distance, max zoom-out, and far plane
        farObj.IsEnabled = true;
        Require(EventDisplay3DControl.HasEnabledCustomObjects(baseVm),
            "Enabled custom object must set HasEnabledCustomObjects true");
        float expandedRadius = ReflectSceneRadiusMm(baseVm);
        Require(expandedRadius > 6500f && expandedRadius > baseRadius * 5f,
            $"Enabled far custom object must expand SceneRadiusMm beyond 6500 mm, got {expandedRadius}");

        c3dBase.ResetView();
        Require(c3dBase.CameraDistance > 8500f && c3dBase.CameraDistance > expandedRadius * 2.5f,
            $"ResetView CameraDistance must frame large far custom object, got {c3dBase.CameraDistance}");

        float expandedMaxDist = c3dBase.GetMaxCameraDistance();
        Require(expandedMaxDist >= 12000f && expandedMaxDist >= expandedRadius * 5.5f,
            $"GetMaxCameraDistance must expand for large custom object, got {expandedMaxDist}");

        float beforeZoom = c3dBase.CameraDistance;
        c3dBase.ZoomByWheelSteps(-25);
        Require(c3dBase.CameraDistance > beforeZoom * 2.0f,
            $"Wheel zoom-out must zoom far beyond ResetView distance ({beforeZoom} -> {c3dBase.CameraDistance})");
        Require(c3dBase.GetEffectiveFarPlaneDistance() > c3dBase.CameraDistance + expandedRadius,
            $"Effective far plane ({c3dBase.GetEffectiveFarPlaneDistance()}) must exceed camera distance + scene radius");
    }

    private static void Check2DBoundsZoomOutAndProjectionModes()
    {
        // 1. Check in-plane vs dashed 3D projection classification
        var rotYBox = new EnvironmentCustomObject
        {
            Name = "Baffle",
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 60,
            SizeYMm = 80,
            SizeZMm = 120,
            XMm = 90,
            YMm = 0,
            ZMm = 50,
            RotXDeg = 0,
            RotYDeg = 35,
            RotZDeg = 0
        };
        Require(DetectorSchematicControl.IsAlignedInXZPlane(rotYBox, EnvironmentObjectShapes.Box, out _, out _),
            "Y=0 + RotY-tilted box must stay in-plane in 2D XZ schematic");

        var rotYCyl = new EnvironmentCustomObject
        {
            Name = "Sleeve",
            Shape = EnvironmentObjectShapes.Cylinder,
            RadiusMm = 30,
            HeightMm = 90,
            StartPhiDeg = 0,
            DeltaPhiDeg = 360,
            YMm = 0,
            RotXDeg = 0,
            RotYDeg = -25,
            RotZDeg = 40
        };
        Require(DetectorSchematicControl.IsAlignedInXZPlane(rotYCyl, EnvironmentObjectShapes.Cylinder, out _, out _),
            "Full 360 cylinder at Y=0 with RotY tilt must stay in-plane even with RotZ");

        var offAxisBox = new EnvironmentCustomObject
        {
            Name = "UpperBlock",
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 40,
            SizeYMm = 40,
            SizeZMm = 40,
            YMm = 55,
            RotXDeg = 0,
            RotYDeg = 0,
            RotZDeg = 0
        };
        Require(!DetectorSchematicControl.IsAlignedInXZPlane(offAxisBox, EnvironmentObjectShapes.Box, out _, out _),
            "Off-axis Y!=0 box must select dashed projection mode");
        string offAxisTag = DetectorSchematicControl.BuildCustomObject2DProjectionTag(offAxisBox);
        Require(offAxisTag.Contains("proj", StringComparison.Ordinal) && offAxisTag.Contains("Y=55", StringComparison.Ordinal),
            $"Off-axis projection tag must report [proj . Y=55 mm], got '{offAxisTag}'");

        var tilted3DBox = new EnvironmentCustomObject
        {
            Name = "SkewBlock",
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 40,
            SizeYMm = 40,
            SizeZMm = 40,
            YMm = 0,
            RotXDeg = 22,
            RotYDeg = 10,
            RotZDeg = 18
        };
        Require(!DetectorSchematicControl.IsAlignedInXZPlane(tilted3DBox, EnvironmentObjectShapes.Box, out _, out _),
            "3D-rotated box with non-zero RotX/RotZ must select dashed projection mode");
        string tiltedTag = DetectorSchematicControl.BuildCustomObject2DProjectionTag(tilted3DBox);
        Require(tiltedTag.Contains("[3D proj]", StringComparison.Ordinal),
            $"Y=0 3D-rotated tag must report [3D proj], got '{tiltedTag}'");

        var missSectorCyl = new EnvironmentCustomObject
        {
            Name = "SideArc",
            Shape = EnvironmentObjectShapes.Cylinder,
            RadiusMm = 50,
            HeightMm = 80,
            StartPhiDeg = 30,
            DeltaPhiDeg = 60, // Neither 0 deg nor 180 deg crosses y=0 plane
            YMm = 0,
            RotXDeg = 0,
            RotYDeg = 0,
            RotZDeg = 0
        };
        Require(!DetectorSchematicControl.IsAlignedInXZPlane(missSectorCyl, EnvironmentObjectShapes.Cylinder, out bool cr, out bool cl) && !cr && !cl,
            "Partial-phi sector avoiding both 0 and 180 deg must fall back to dashed projection mode");

        // 2. Disabled huge object must NOT lower minimum zoom below 0.04
        var vm = new MainViewModel();
        var bigCustom = new EnvironmentCustomObject
        {
            Name = "Far Beam Dump",
            IsEnabled = false,
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 4000,
            SizeYMm = 1000,
            SizeZMm = 4000,
            XMm = 8000,
            YMm = 0,
            ZMm = -4000
        };
        vm.EnvironmentCustomObjects.Add(bigCustom);

        var schematic = new DetectorSchematicControl { DataContext = vm };
        Render2D(schematic, new Size(900, 650));
        Require(Math.Abs(schematic.GetEffectiveMinimumZoom() - DetectorSchematicControl.MinimumZoom) < 1e-9,
            "Disabled custom objects must preserve 0.04 2D minimum zoom floor");

        // 3. Enabling large far object lowers minimum zoom below 0.04 before repaint and shrinks auto-frame _lastBaseScale below old 0.01 floor
        bigCustom.IsEnabled = true;
        double preRenderMinZoom = schematic.GetEffectiveMinimumZoom();
        Require(preRenderMinZoom < DetectorSchematicControl.MinimumZoom,
            $"Enabling 10 m custom object while compact _lastBaseScale is active must lower 2D minimum zoom below 0.04, got {preRenderMinZoom}");

        schematic.ZoomAt(new Point(450, 325), 1e-6);
        Require(schematic.ZoomFactor < 0.04,
            $"ZoomAt zoom-out must allow ZoomFactor below 0.04, got {schematic.ZoomFactor}");

        // Render and verify adaptive _lastBaseScale drops below the old 0.01 floor for a 100 m custom scene
        schematic.ResetView();
        bigCustom.XMm = 60000;
        Render2D(schematic, new Size(900, 650));

        var baseScaleField = typeof(DetectorSchematicControl).GetField("_lastBaseScale", PrivateInstance);
        Require(baseScaleField != null, "DetectorSchematicControl must track _lastBaseScale");
        double lastBaseScale = (double)baseScaleField!.GetValue(schematic)!;
        Require(lastBaseScale >= 1e-4 && lastBaseScale < 0.01,
            $"2D framing _lastBaseScale must drop below old 0.01 floor for 100 m custom scene, got {lastBaseScale}");

        // Beyond ~25 km offset (~66 km span at 1e-4 baseScale floor), GetEffectiveMinimumZoom() also drops below 0.04 post-render
        bigCustom.XMm = 50_000_000;
        Render2D(schematic, new Size(900, 650));
        double postRenderMinZoom = schematic.GetEffectiveMinimumZoom();
        Require(postRenderMinZoom < DetectorSchematicControl.MinimumZoom,
            $"Ultra-large custom scene past 1e-4 baseScale floor must still lower post-render minimum zoom below 0.04, got {postRenderMinZoom}");
        schematic.ZoomAt(new Point(450, 325), 1e-6);
        Require(schematic.ZoomFactor < 0.04,
            $"Post-render ZoomAt zoom-out past 1e-4 baseScale floor must drop below 0.04, got {schematic.ZoomFactor}");
        Render2D(schematic, new Size(900, 650));
    }

    private static void CheckRenderAllSixShapes3DAnd2D()
    {
        var vm = new MainViewModel();

        // Verify custom color vs material fallback resolution
        Require(EventDisplay3DControl.ResolveCustomObjectBaseColor(new EnvironmentCustomObject { ColorHex = "#22C55E", MaterialId = "G4_Pb" }) == Color.Parse("#22C55E"),
            "Explicit ColorHex must override material color fallback");
        Require(EventDisplay3DControl.ResolveCustomObjectBaseColor(new EnvironmentCustomObject { ColorHex = "", MaterialId = "G4_Cu" }) == Color.Parse("#D97706"),
            "MaterialId G4_Cu fallback color must resolve cleanly");

        // Add all 6 shapes (both in-plane Y=0 and off-axis / 3D-rotated + sector + hollow_box none/z_ends)
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "CylSector",
            Shape = EnvironmentObjectShapes.Cylinder,
            RadiusMm = 32,
            HeightMm = 90,
            StartPhiDeg = 15,
            DeltaPhiDeg = 220,
            XMm = -140,
            YMm = 0,
            ZMm = 40,
            RotYDeg = 18,
            MaterialId = "G4_Cu"
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "TubeOffAxis",
            Shape = EnvironmentObjectShapes.Tube,
            InnerRadiusMm = 35,
            OuterRadiusMm = 55,
            HeightMm = 110,
            StartPhiDeg = -40,
            DeltaPhiDeg = 180,
            XMm = 120,
            YMm = 130,
            ZMm = -30,
            RotXDeg = 15,
            RotYDeg = -20,
            RotZDeg = 30,
            MaterialId = "G4_STAINLESS-STEEL"
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "ConeCollimator",
            Shape = EnvironmentObjectShapes.Cone,
            InnerRadiusBottomMm = 15,
            OuterRadiusBottomMm = 60,
            InnerRadiusTopMm = 5,
            OuterRadiusTopMm = 30,
            HeightMm = 100,
            StartPhiDeg = 0,
            DeltaPhiDeg = 270,
            XMm = 0,
            YMm = 0,
            ZMm = 210,
            MaterialId = "G4_Pb"
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "SphereShell",
            Shape = EnvironmentObjectShapes.Sphere,
            InnerRadiusMm = 20,
            RadiusMm = 45,
            XMm = -90,
            YMm = -95,
            ZMm = 130,
            RotXDeg = 20,
            ColorHex = "#38BDF8"
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "BoxTilted",
            Shape = EnvironmentObjectShapes.Box,
            SizeXMm = 45,
            SizeYMm = 70,
            SizeZMm = 90,
            XMm = 150,
            YMm = 0,
            ZMm = 90,
            RotYDeg = 40,
            MaterialId = "G4_Al"
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "HollowClosed",
            Shape = EnvironmentObjectShapes.HollowBox,
            OuterSizeXMm = 90,
            OuterSizeYMm = 90,
            OuterSizeZMm = 110,
            WallThicknessMm = 10,
            OpenEnds = EnvironmentObjectOpenEnds.None,
            XMm = -180,
            YMm = 110,
            ZMm = -120,
            RotXDeg = 12,
            RotYDeg = -25,
            RotZDeg = 15,
            MaterialId = "G4_CONCRETE"
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Name = "HollowSleeve",
            Shape = EnvironmentObjectShapes.HollowBox,
            OuterSizeXMm = 100,
            OuterSizeYMm = 80,
            OuterSizeZMm = 120,
            WallThicknessMm = 12,
            OpenEnds = EnvironmentObjectOpenEnds.ZEnds,
            XMm = 210,
            YMm = 0,
            ZMm = -110,
            MaterialId = "G4_POLYSTYRENE"
        });

        var view3D = new EventDisplay3DControl { DataContext = vm };
        view3D.ResetView();
        Render3D(view3D, new Size(900, 650));

        // Orthographic + Light theme + disabled toggle render pass
        vm.ColorSettings.ApplyPreset(DisplayThemePreset.LightPublication);
        view3D.ToggleProjection();
        Render3D(view3D, new Size(900, 650));
        view3D.ShowCustomEnvironmentObjects = false;
        Render3D(view3D, new Size(900, 650));

        // 2D Schematic dark & light + overlays + disabled toggle render pass
        var view2D = new DetectorSchematicControl { DataContext = vm, ShowOverlays = true };
        view2D.ResetView();
        Render2D(view2D, new Size(900, 650));

        vm.ColorSettings.ApplyPreset(DisplayThemePreset.DarkObsidian);
        Render2D(view2D, new Size(900, 650));
        view2D.ShowCustomEnvironmentObjects = false;
        Render2D(view2D, new Size(900, 650));
    }

    private static void Render3D(EventDisplay3DControl control, Size size)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var target = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Avalonia.Vector(96, 96));
        target.Render(control);
    }

    private static void Render2D(DetectorSchematicControl control, Size size)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var target = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Avalonia.Vector(96, 96));
        target.Render(control);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
