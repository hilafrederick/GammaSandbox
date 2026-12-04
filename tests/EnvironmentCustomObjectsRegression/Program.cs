using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace EnvironmentCustomObjectsRegression;

internal static class Program
{
    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }

    private static void RequireClose(double expected, double actual, string label, double tol = 1e-6)
    {
        if (Math.Abs(expected - actual) > tol)
            throw new InvalidOperationException($"ASSERTION FAILED ({label}): expected {expected}, got {actual}");
    }

    private static MainViewModel CreateBareVm()
    {
        var vm = new MainViewModel(isWorkingCopy: true);
        // Set clean bare open-atmosphere environment so tests isolate custom-object behavior
        vm.SelectedEnvironmentPresetIndex = 0;
        vm.ShieldEnclosureMode = "none";
        vm.SurroundingsMode = "open_atmosphere";
        return vm;
    }

    private static EnvironmentCustomObject MakeCollimatorTube(
        string id = "collimator_1",
        string name = "Pb Sleeve",
        double rIn = 48.0,
        double rOut = 60.0,
        double height = 100.0,
        double z = 0.0,
        string material = "G4_Pb") => new()
    {
        Id = id,
        Name = name,
        IsEnabled = true,
        ColorHex = "#3B82F6",
        Shape = EnvironmentObjectShapes.Tube,
        MaterialId = material,
        InnerRadiusMm = rIn,
        OuterRadiusMm = rOut,
        HeightMm = height,
        StartPhiDeg = 0.0,
        DeltaPhiDeg = 360.0,
        XMm = 0.0,
        YMm = 0.0,
        ZMm = z
    };

    private static void TestDimensionAndMaterialInvariants()
    {
        Console.WriteLine("1. Testing shape dimension & material invariants...");
        var vm = CreateBareVm();

        var customAlloy = new CustomMaterialDefinition(
            "Custom_Test_Alloy",
            "Test Alloy",
            8.5,
            "Shielding",
            new[] { new MaterialElementFraction("W", 80.0), new MaterialElementFraction("Cu", 20.0) });
        vm.CustomMaterials.Add(customAlloy);

        // Valid instances across all 6 shapes
        var validObjects = new List<EnvironmentCustomObject>
        {
            new() { Id = "c1", Shape = "cylinder", RadiusMm = 12, HeightMm = 20, MaterialId = "G4_Pb", ZMm = 200 },
            new() { Id = "t1", Shape = "tube", InnerRadiusMm = 15, OuterRadiusMm = 22, HeightMm = 30, StartPhiDeg = 30, DeltaPhiDeg = 180, MaterialId = "G4_W", XMm = 200 },
            new() { Id = "k1", Shape = "cone", InnerRadiusBottomMm = 5, OuterRadiusBottomMm = 15, InnerRadiusTopMm = 10, OuterRadiusTopMm = 25, HeightMm = 35, MaterialId = "G4_Cu", YMm = 200 },
            new() { Id = "k2_pointed", Shape = "cone", InnerRadiusBottomMm = 0, OuterRadiusBottomMm = 12, InnerRadiusTopMm = 0, OuterRadiusTopMm = 0, HeightMm = 25, MaterialId = "G4_Fe", XMm = -200, YMm = 200 },
            new() { Id = "s1_solid", Shape = "sphere", RadiusMm = 14, MaterialId = "G4_Al", YMm = -200 },
            new() { Id = "s2_hollow", Shape = "sphere", InnerRadiusMm = 10, OuterRadiusMm = 18, MaterialId = customAlloy.Id, XMm = 200, YMm = -200 },
            new() { Id = "b1", Shape = "box", SizeXMm = 20, SizeYMm = 30, SizeZMm = 40, MaterialId = "G4_CONCRETE", XMm = -200 },
            new() { Id = "hb1", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 50, OuterSizeZMm = 60, WallThicknessMm = 5, OpenEnds = "z_ends", MaterialId = "G4_POLYETHYLENE", XMm = -200, YMm = -200 },
            new() { Id = "hb2", Shape = "hollow_box", OuterSizeXMm = 40, OuterSizeYMm = 40, OuterSizeZMm = 40, WallThicknessMm = 4, OpenEnds = "none", MaterialId = customAlloy.Name, ZMm = -250 }
        };

        foreach (var obj in validObjects)
        {
            vm.EnvironmentCustomObjects.Clear();
            vm.EnvironmentCustomObjects.Add(obj.Clone());
            var issues = vm.ValidateConfiguration();
            Require(issues.Count == 0,
                $"Expected valid '{obj.Id}' ({obj.Shape}) to pass validation, got: {string.Join("; ", issues.Select(i => i.Message))}");
        }

        // Invalid cases
        var invalidCases = new (string Label, Action<EnvironmentCustomObject> Mutate)[]
        {
            ("unknown shape", o => o.Shape = "torus"),
            ("cylinder non-positive radius", o => { o.Shape = "cylinder"; o.RadiusMm = 0; o.HeightMm = 10; }),
            ("cylinder non-positive height", o => { o.Shape = "cylinder"; o.RadiusMm = 10; o.HeightMm = -5; }),
            ("tube inner >= outer", o => { o.Shape = "tube"; o.InnerRadiusMm = 20; o.OuterRadiusMm = 20; o.HeightMm = 10; }),
            ("cone inner > outer top", o => { o.Shape = "cone"; o.OuterRadiusBottomMm = 10; o.OuterRadiusTopMm = 8; o.InnerRadiusTopMm = 9; o.HeightMm = 10; }),
            ("cone zero both outers", o => { o.Shape = "cone"; o.OuterRadiusBottomMm = 0; o.OuterRadiusTopMm = 0; o.HeightMm = 10; }),
            ("sphere inner >= outer", o => { o.Shape = "sphere"; o.InnerRadiusMm = 15; o.OuterRadiusMm = 10; }),
            ("box negative size", o => { o.Shape = "box"; o.SizeXMm = 10; o.SizeYMm = -1; o.SizeZMm = 10; }),
            ("hollow_box wall >= min(Outer)/2", o => { o.Shape = "hollow_box"; o.OuterSizeXMm = 40; o.OuterSizeYMm = 20; o.OuterSizeZMm = 40; o.WallThicknessMm = 10; }),
            ("hollow_box bad open_ends", o => { o.Shape = "hollow_box"; o.OuterSizeXMm = 40; o.OuterSizeYMm = 40; o.OuterSizeZMm = 40; o.WallThicknessMm = 5; o.OpenEnds = "x_ends"; }),
            ("deltaPhi == 0", o => { o.Shape = "cylinder"; o.RadiusMm = 10; o.HeightMm = 10; o.DeltaPhiDeg = 0; }),
            ("deltaPhi > 360", o => { o.Shape = "cylinder"; o.RadiusMm = 10; o.HeightMm = 10; o.DeltaPhiDeg = 365; }),
            ("non-finite XMm", o => { o.Shape = "cylinder"; o.RadiusMm = 10; o.HeightMm = 10; o.XMm = double.NaN; }),
            ("non-finite RotZDeg", o => { o.Shape = "cylinder"; o.RadiusMm = 10; o.HeightMm = 10; o.RotZDeg = double.PositiveInfinity; }),
            ("unknown MaterialId", o => { o.Shape = "cylinder"; o.RadiusMm = 10; o.HeightMm = 10; o.MaterialId = "Unobtanium_99"; })
        };

        foreach (var (label, mutate) in invalidCases)
        {
            vm.EnvironmentCustomObjects.Clear();
            var obj = new EnvironmentCustomObject { Id = "bad", MaterialId = "G4_Pb", ZMm = 200 };
            mutate(obj);
            vm.EnvironmentCustomObjects.Add(obj);
            var issues = vm.ValidateConfiguration();
            Require(issues.Any(i => i.Section == SetupSection.Environment),
                $"Expected invalid case '{label}' to produce an Environment ConfigurationIssue.");
        }
    }

    private static void TestDirtyTrackingAndCosmeticEdits()
    {
        Console.WriteLine("2. Testing snapshot dirty-tracking (cosmetic vs physics/geometry)...");
        var live = CreateBareVm();
        live.EnvironmentCustomObjects.Add(MakeCollimatorTube("c1", "Original Name", rIn: 55, rOut: 65, height: 80, z: 0));

        // Ensure baseline clean snapshot
        var baseline = live.CreateConfigurationSnapshot();
        var wc = live.CreateConfigurationWorkingCopy();

        // 2a. Cosmetic edits on enabled object (Name, ColorHex) must NOT trigger HasGeometryChanges or HasSpectrumAffectingChanges
        wc.EnvironmentCustomObjects[0].Name = "Renamed Lead Sleeve";
        wc.EnvironmentCustomObjects[0].ColorHex = "#EC4899";
        var cosmeticSnap = wc.CreateConfigurationSnapshot();
        Require(!cosmeticSnap.HasGeometryChanges(baseline), "Cosmetic Name/ColorHex edit must NOT set HasGeometryChanges");
        Require(!cosmeticSnap.HasSpectrumAffectingChanges(baseline), "Cosmetic Name/ColorHex edit must NOT set HasSpectrumAffectingChanges");
        Require(cosmeticSnap.HasAnyChanges(baseline), "Cosmetic Name/ColorHex edit MUST set HasAnyChanges so Settings Apply persists it");

        // Commit cosmetic edit and verify preservation on live VM AND preservation of CurrentSpectrum
        var mockSpectrum = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata { Channels = 512, MaxEnergyKeV = 1000, TotalEvents = 100, ElapsedSeconds = 0.1 },
            EdepRaw = new long[512],
            EdepSmeared = new long[512]
        }, 0, 0, 0);
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentSpectrum))!.SetValue(live, mockSpectrum);

        live.CommitConfigurationFromWorkingCopy(wc);
        Require(live.EnvironmentCustomObjects[0].Name == "Renamed Lead Sleeve", "Committed Name update must persist");
        Require(live.EnvironmentCustomObjects[0].ColorHex == "#EC4899", "Committed ColorHex update must persist");
        Require(ReferenceEquals(live.CurrentSpectrum, mockSpectrum), "Cosmetic edit commit must NOT clear CurrentSpectrum");
        baseline = live.CreateConfigurationSnapshot();

        // 2b. Adding/editing a disabled object must NOT trigger HasGeometryChanges
        wc = live.CreateConfigurationWorkingCopy();
        wc.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "disabled_draft",
            Name = "Disabled Draft",
            IsEnabled = false,
            Shape = "box",
            SizeXMm = 20,
            SizeYMm = 20,
            SizeZMm = 20,
            MaterialId = "G4_Al",
            XMm = 180
        });
        var disabledSnap = wc.CreateConfigurationSnapshot();
        Require(!disabledSnap.HasGeometryChanges(baseline), "Adding disabled custom object must NOT trigger HasGeometryChanges");
        Require(!disabledSnap.HasSpectrumAffectingChanges(baseline), "Adding disabled custom object must NOT trigger HasSpectrumAffectingChanges");
        Require(disabledSnap.HasAnyChanges(baseline), "Adding disabled custom object MUST set HasAnyChanges");

        // 2c. Geometry/material/transform/enable changes on enabled object MUST trigger both flags
        (string Label, Action<EnvironmentCustomObject> Mutate)[] physicsEdits =
        {
            ("dimension OuterRadiusMm", o => o.OuterRadiusMm = 70),
            ("position ZMm", o => o.ZMm = 5),
            ("rotation RotXDeg", o => o.RotXDeg = 12),
            ("material MaterialId", o => o.MaterialId = "G4_Cu"),
            ("shape Shape", o => { o.Shape = "box"; o.SizeXMm = 10; o.SizeYMm = 10; o.SizeZMm = 10; }),
            ("enabled toggle", o => o.IsEnabled = false)
        };

        foreach (var (label, mutate) in physicsEdits)
        {
            var wcEdit = live.CreateConfigurationWorkingCopy();
            mutate(wcEdit.EnvironmentCustomObjects[0]);
            var snap = wcEdit.CreateConfigurationSnapshot();
            Require(snap.HasGeometryChanges(baseline), $"Physics edit '{label}' MUST trigger HasGeometryChanges");
            Require(snap.HasSpectrumAffectingChanges(baseline), $"Physics edit '{label}' MUST trigger HasSpectrumAffectingChanges");
        }
    }

    private static void TestCanonicalEulerZYXContract()
    {
        Console.WriteLine("3. Testing canonical intrinsic Euler Z-Y-X transform contract...");
        // Intrinsic Z-Y-X: R = Rz(rotZ) * Ry(rotY) * Rx(rotX)
        // Rotate (0, 0, 1) by rotX = 90 -> (0, -1, 0), rotY = 0 -> (0, -1, 0), rotZ = 90 -> (1, 0, 0)
        var rot = EnvironmentObjectGeometry.Mat3.FromIntrinsicZYXDeg(90.0, 0.0, 90.0);
        var rotatedZAxis = rot.Transform(new EnvironmentObjectGeometry.Vec3(0, 0, 1));
        RequireClose(1.0, rotatedZAxis.X, "ZYX rotated +Z X");
        RequireClose(0.0, rotatedZAxis.Y, "ZYX rotated +Z Y");
        RequireClose(0.0, rotatedZAxis.Z, "ZYX rotated +Z Z");
    }

    private static void TestShellAwareOverlapDetection()
    {
        Console.WriteLine("4. Testing shell-aware 3D overlap detection (hollow sleeves vs solids, shield, table, room, pairs)...");
        var vm = CreateBareVm();
        var bounds = vm.ComputeEnvironmentGeometryBounds();
        double detR = bounds.DetectorOuterRadiusMm;

        // 4a. Hollow tube around detector (clear bore) -> ALLOWED
        vm.EnvironmentCustomObjects.Add(MakeCollimatorTube(
            "collimator_ok", "Detector Collimator",
            rIn: detR + 2.0, rOut: detR + 12.0, height: 120.0, z: 0.0));
        Require(vm.ValidateConfiguration().Count == 0,
            "Hollow tube surrounding detector with r_in > r_det must NOT trigger overlap.");

        // 4b. Tube inner wall intersects detector housing -> FLAGGED
        vm.EnvironmentCustomObjects[0].InnerRadiusMm = detR - 3.0;
        var detHitIssues = vm.ValidateConfiguration();
        Require(detHitIssues.Any(i => i.Section == SetupSection.Environment && i.Message.Contains("overlaps", StringComparison.OrdinalIgnoreCase)),
            "Tube whose inner wall penetrates detector MUST trigger an overlap issue.");

        // 4c. Disabling conflicting tube clears overlap immediately
        vm.EnvironmentCustomObjects[0].IsEnabled = false;
        Require(vm.ValidateConfiguration().Count == 0,
            "Disabled custom object must not trigger overlap errors.");
        vm.EnvironmentCustomObjects.Clear();

        // 4d. Hollow box open along Z (z_ends) surrounding detector & source -> ALLOWED;
        // closed (none) with endcap cutting source/detector -> FLAGGED!
        var hollowSleeveBox = new EnvironmentCustomObject
        {
            Id = "hb_sleeve",
            Name = "Square Shield Tunnel",
            Shape = EnvironmentObjectShapes.HollowBox,
            MaterialId = "G4_Pb",
            OuterSizeXMm = 2.0 * (detR + 25.0),
            OuterSizeYMm = 2.0 * (detR + 25.0),
            OuterSizeZMm = 200.0,
            WallThicknessMm = 15.0,
            OpenEnds = EnvironmentObjectOpenEnds.ZEnds,
            ZMm = 0.0
        };
        vm.EnvironmentCustomObjects.Add(hollowSleeveBox);
        Require(vm.ValidateConfiguration().Count == 0,
            "Open-Z hollow_box around detector/source assembly must NOT false-overlap.");

        // Shrink OuterSizeX so X walls intrude on detector
        hollowSleeveBox.OuterSizeXMm = 2.0 * (detR + 5.0);
        Require(vm.ValidateConfiguration().Any(i => i.Section == SetupSection.Environment),
            "Hollow_box whose X walls intersect detector MUST be flagged.");

        // Restore wide X/Y, close Z ends across detector height so Z endcap cuts detector/source
        hollowSleeveBox.OuterSizeXMm = 2.0 * (detR + 25.0);
        hollowSleeveBox.OuterSizeZMm = 60.0;
        hollowSleeveBox.OpenEnds = EnvironmentObjectOpenEnds.None;
        Require(vm.ValidateConfiguration().Any(i => i.Section == SetupSection.Environment),
            "Closed hollow_box whose Z endcaps intersect detector/source MUST be flagged.");
        vm.EnvironmentCustomObjects.Clear();

        // 4e. Hollow cone collimator around small source disk -> ALLOWED; offset into source -> FLAGGED
        double frontZ = bounds.ContentZMaxMm;
        var hollowCone = new EnvironmentCustomObject
        {
            Id = "cone_col",
            Name = "Tapered Collimator",
            Shape = EnvironmentObjectShapes.Cone,
            MaterialId = "G4_W",
            InnerRadiusBottomMm = 10.0,
            OuterRadiusBottomMm = 25.0,
            InnerRadiusTopMm = 12.0,
            OuterRadiusTopMm = 28.0,
            HeightMm = 30.0,
            ZMm = frontZ + 10.0
        };
        vm.EnvironmentCustomObjects.Add(hollowCone);
        Require(vm.ValidateConfiguration().Count == 0,
            "Hollow cone collimator around centered point/disk source (r=2.5 mm) must be allowed.");

        hollowCone.XMm = 17.0; // Moves cone wall (r in [10,25]) onto origin disk!
        Require(vm.ValidateConfiguration().Any(i => i.Section == SetupSection.Environment),
            "Offset hollow cone whose wall intersects source disk MUST be flagged.");
        vm.EnvironmentCustomObjects.Clear();

        // 4f. Hollow sphere around enclosed detector/source inside empty interior -> ALLOWED
        double enclosureInnerR = Math.Max(bounds.ContentRadialExtentMm, Math.Max(Math.Abs(bounds.ContentZMinMm), Math.Abs(bounds.ContentZMaxMm))) + 15.0;
        var hollowSphere = new EnvironmentCustomObject
        {
            Id = "sph_shell",
            Name = "Spherical Shell",
            Shape = EnvironmentObjectShapes.Sphere,
            MaterialId = "G4_Al",
            InnerRadiusMm = enclosureInnerR,
            OuterRadiusMm = enclosureInnerR + 10.0
        };
        vm.EnvironmentCustomObjects.Add(hollowSphere);
        Require(vm.ValidateConfiguration().Count == 0,
            "Hollow sphere with inner radius larger than enclosed assembly must NOT false-overlap.");

        // 4g. Thin box intersecting spherical shell wall vs staying strictly inside cavity
        var innerSmallBox = new EnvironmentCustomObject
        {
            Id = "small_far_box",
            Name = "Small Offset Plate",
            Shape = EnvironmentObjectShapes.Box,
            MaterialId = "G4_Cu",
            SizeXMm = 10,
            SizeYMm = 10,
            SizeZMm = 10,
            XMm = enclosureInnerR - 8.0, // Fits strictly between x in [in-13, in-3] < in? Wait: at Y=det? Avoid det at origin by moving Z high inside sphere!
            ZMm = enclosureInnerR - 12.0
        };
        vm.EnvironmentCustomObjects.Add(innerSmallBox);
        // Check corner distance from origin <= enclosureInnerR: sqrt((in-8)^2 + ...) could exceed -> keep along Z axis!
        innerSmallBox.XMm = 0;
        innerSmallBox.ZMm = enclosureInnerR - 8.0; // box spans z in [in-13, in-3], X/Y ±5 -> max corner < innerR if innerR > 50!
        if (Math.Sqrt(2 * 25 + Math.Pow(enclosureInnerR - 3.0, 2)) < enclosureInnerR - 0.5)
        {
            Require(vm.ValidateConfiguration().Count == 0,
                "Small box strictly inside hollow sphere cavity must be allowed.");
        }
        innerSmallBox.ZMm = enclosureInnerR + 2.0; // Intersects sphere shell wall!
        Require(vm.ValidateConfiguration().Any(i => i.Section == SetupSection.Environment),
            "Box intersecting hollow sphere shell wall MUST be flagged.");
        vm.EnvironmentCustomObjects.Clear();

        // 4h. Shield enclosure shell checks: inside cavity ALLOWED, hitting shield barrel FLAGGED, outside shield ALLOWED
        vm.SelectedEnvironmentPresetIndex = 1; // Lead Shield / Castle
        vm.ShieldEnclosureMode = "lead_castle";
        vm.EnvironmentLeadThicknessMm = 50.0;
        vm.EnvironmentCavityRadiusMm = 110.0;
        vm.EnvironmentCavityHeightMm = 340.0;
        var shieldBounds = vm.ComputeEnvironmentGeometryBounds();
        Require(vm.IsShieldEnclosure && !shieldBounds.HasShieldOverlap, "Shield preset test baseline must be valid");

        // Place small ring inside cavity outside detector
        var insideCavityRing = MakeCollimatorTube(
            "inner_ring", "Cavity Ring",
            rIn: detR + 3.0, rOut: Math.Min(detR + 12.0, shieldBounds.RequestedCavityRadiusMm - 3.0),
            height: 60.0, z: 0.0);
        vm.EnvironmentCustomObjects.Add(insideCavityRing);
        Require(vm.ValidateConfiguration().Count == 0,
            "Tube inside shield cavity clearing both detector and shield wall must be allowed.");

        // Expand tube outer radius into shield barrel [110, 160]
        insideCavityRing.OuterRadiusMm = shieldBounds.RequestedCavityRadiusMm + 10.0;
        Require(vm.ValidateConfiguration().Any(i => i.Message.Contains("shield enclosure", StringComparison.OrdinalIgnoreCase)),
            "Custom object intersecting active shield barrel MUST be flagged.");

        // Place large sleeve strictly OUTSIDE shield outer radius
        insideCavityRing.InnerRadiusMm = shieldBounds.ShieldOuterRadiusMm + 5.0;
        insideCavityRing.OuterRadiusMm = shieldBounds.ShieldOuterRadiusMm + 20.0;
        Require(vm.ValidateConfiguration().Count == 0,
            "Hollow sleeve outside active shield outer radius must be allowed.");
        vm.EnvironmentCustomObjects.Clear();

        // 4i. Counting room table & walls check
        vm.SelectedEnvironmentPresetIndex = 0;
        vm.ShieldEnclosureMode = "none";
        vm.SurroundingsMode = "counting_room";
        vm.EnvironmentTableThicknessMm = 25.0;
        vm.EnvironmentTableWidthMm = 800.0;
        vm.EnvironmentTableHeightMm = 750.0;
        vm.EnvironmentRoomDistanceM = 1.8;
        vm.EnvironmentCeilingHeightM = 3.6;
        vm.EnvironmentWallThicknessMm = 150.0;
        var roomBounds = vm.ComputeEnvironmentGeometryBounds();

        // Small box intersecting table benchtop
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "table_hit",
            Name = "Bench Intruder",
            Shape = EnvironmentObjectShapes.Box,
            MaterialId = "G4_Pb",
            SizeXMm = 40,
            SizeYMm = 40,
            SizeZMm = 20,
            XMm = 250.0,
            ZMm = 0.5 * (roomBounds.TableZBotMm + roomBounds.TableZTopMm)
        });
        Require(vm.ValidateConfiguration().Any(i => i.Message.Contains("bench", StringComparison.OrdinalIgnoreCase)),
            "Box intersecting counting room table MUST be flagged.");

        // Move box safely onto top of table (flush contact allowed!)
        vm.EnvironmentCustomObjects[0].ZMm = roomBounds.TableZTopMm + 10.0;
        Require(vm.ValidateConfiguration().Count == 0,
            "Box resting flush on top of counting room bench must be allowed.");

        // Move box into +X room concrete wall
        vm.EnvironmentCustomObjects[0].XMm = roomBounds.RoomWallDistanceMm + 20.0;
        Require(vm.ValidateConfiguration().Any(i => i.Message.Contains("walls", StringComparison.OrdinalIgnoreCase)),
            "Box intersecting counting room concrete wall MUST be flagged.");
        vm.EnvironmentCustomObjects.Clear();

        // 4j. Pair of rotated boxes / thin rod intersecting thin wall
        vm.SurroundingsMode = "open_atmosphere";
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "box_a",
            Name = "Slab A",
            Shape = EnvironmentObjectShapes.Box,
            MaterialId = "G4_Pb",
            SizeXMm = 80,
            SizeYMm = 80,
            SizeZMm = 2,
            XMm = 200,
            RotYDeg = 45
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "rod_b",
            Name = "Cylinder B",
            Shape = EnvironmentObjectShapes.Cylinder,
            MaterialId = "G4_Al",
            RadiusMm = 5,
            HeightMm = 60,
            XMm = 200,
            RotXDeg = 90 // pierces rotated thin plate!
        });
        Require(vm.ValidateConfiguration().Any(i => i.Message.Contains("Slab A", StringComparison.Ordinal) && i.Message.Contains("Cylinder B", StringComparison.Ordinal)),
            "Cylinder piercing a thin rotated box plate MUST be flagged as pairwise overlap.");
        vm.EnvironmentCustomObjects.Clear();

        // 4k. Sectored tube (180 deg) with block in empty missing half vs solid arc
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "half_arc",
            Name = "Half Arc Tube",
            Shape = EnvironmentObjectShapes.Tube,
            MaterialId = "G4_Pb",
            InnerRadiusMm = 80,
            OuterRadiusMm = 110,
            HeightMm = 60,
            StartPhiDeg = 0,
            DeltaPhiDeg = 180 // +Y half (y > 0)
        });
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "gap_block",
            Name = "Gap Block",
            Shape = EnvironmentObjectShapes.Box,
            MaterialId = "G4_Al",
            SizeXMm = 10,
            SizeYMm = 10,
            SizeZMm = 20,
            XMm = 0,
            YMm = -95 // -Y half is open!
        });
        Require(vm.ValidateConfiguration().Count == 0,
            "Box inside the open 180 deg cutout of a sectored tube must be allowed.");
        vm.EnvironmentCustomObjects[1].YMm = 95; // Move into +Y solid arc!
        Require(vm.ValidateConfiguration().Any(i => i.Message.Contains("Half Arc Tube", StringComparison.Ordinal) && i.Message.Contains("Gap Block", StringComparison.Ordinal)),
            "Box inside the solid arc of a sectored tube MUST be flagged.");
        vm.EnvironmentCustomObjects.Clear();

        // 4l. Marinelli beaker source + coaxial outer sleeve
        vm.SourceGeometry = "marinelli";
        var marBounds = vm.ComputeEnvironmentGeometryBounds();
        double marOuter = GammaSandbox.Views.SourceDisplayDimensions.From(vm).MarinelliRadius;
        vm.EnvironmentCustomObjects.Add(MakeCollimatorTube(
            "mar_sleeve", "Marinelli Sleeve",
            rIn: marOuter + 3.0, rOut: marOuter + 13.0, height: 120.0, z: 0.0));
        Require(vm.ValidateConfiguration().Count == 0,
            "Sleeve strictly outside Marinelli outer radius must be allowed.");
        vm.EnvironmentCustomObjects[0].InnerRadiusMm = marOuter - 4.0;
        Require(vm.ValidateConfiguration().Any(i => i.Message.Contains("source/container", StringComparison.OrdinalIgnoreCase)),
            "Sleeve intersecting Marinelli wall MUST be flagged.");
    }

    private static void TestIpcPayloadContract()
    {
        Console.WriteLine("5. Testing Geant4 JSON IPC contract (environment.custom_objects)...");
        var vm = CreateBareVm();
        vm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "obj_ipc_1",
            Name = "Test Brick",
            IsEnabled = true,
            ColorHex = "#123456",
            Shape = "HOLLOW_BOX",
            MaterialId = "G4_Pb",
            RadiusMm = 1,
            InnerRadiusMm = 2,
            OuterRadiusMm = 3,
            HeightMm = 4,
            StartPhiDeg = 10,
            DeltaPhiDeg = 270,
            InnerRadiusBottomMm = 5,
            OuterRadiusBottomMm = 6,
            InnerRadiusTopMm = 7,
            OuterRadiusTopMm = 8,
            SizeXMm = 9,
            SizeYMm = 10,
            SizeZMm = 11,
            OuterSizeXMm = 100,
            OuterSizeYMm = 110,
            OuterSizeZMm = 120,
            WallThicknessMm = 12,
            OpenEnds = "Z_ENDS",
            XMm = 15,
            YMm = -20,
            ZMm = 35,
            RotXDeg = 5,
            RotYDeg = 10,
            RotZDeg = 15
        });

        var simConfig = vm.CreateSimulationConfig(runSeed: 1, totalEvents: 100, recordTrajectories: false, maxTrajectories: 0);
        string json = JsonSerializer.Serialize(new { environment = Geant4SimulationService.BuildEnvironmentPayload(simConfig) });
        using var doc = JsonDocument.Parse(json);
        var envEl = doc.RootElement.GetProperty("environment");
        Require(envEl.TryGetProperty("custom_objects", out var customObjsEl) && customObjsEl.ValueKind == JsonValueKind.Array,
            "IPC payload must contain environment.custom_objects array.");
        Require(customObjsEl.GetArrayLength() == 1, "Expected 1 custom object in IPC payload.");

        var item = customObjsEl[0];
        string[] expectedKeys =
        {
            "id", "name", "enabled", "shape", "material",
            "radius_mm", "inner_radius_mm", "outer_radius_mm", "height_mm",
            "start_phi_deg", "delta_phi_deg",
            "inner_radius_bottom_mm", "outer_radius_bottom_mm", "inner_radius_top_mm", "outer_radius_top_mm",
            "size_x_mm", "size_y_mm", "size_z_mm",
            "outer_size_x_mm", "outer_size_y_mm", "outer_size_z_mm", "wall_thickness_mm", "open_ends",
            "x_mm", "y_mm", "z_mm", "rot_x_deg", "rot_y_deg", "rot_z_deg"
        };

        foreach (string key in expectedKeys)
        {
            Require(item.TryGetProperty(key, out _), $"Missing snake_case key '{key}' in environment.custom_objects item.");
        }
        Require(!item.TryGetProperty("color_hex", out _), "UI-only color_hex should not be emitted in worker IPC environment.custom_objects.");
        Require(item.GetProperty("shape").GetString() == "hollow_box", "Shape should be normalized lowercase in IPC.");
        Require(item.GetProperty("open_ends").GetString() == "z_ends", "OpenEnds should be normalized lowercase in IPC.");
        RequireClose(100.0, item.GetProperty("outer_size_x_mm").GetDouble(), "outer_size_x_mm");
        RequireClose(15.0, item.GetProperty("rot_z_deg").GetDouble(), "rot_z_deg");
    }

    private static void TestTemplateRoundTripAndCustomMaterialRemapping()
    {
        Console.WriteLine("6. Testing Stage 1 template persistence & custom material dependency remapping...");
        var sourceVm = CreateBareVm();
        var customShieldMat = new CustomMaterialDefinition(
            "Custom_BoroLead",
            "Borated Lead Composite",
            9.2,
            "Shielding",
            new[] { new MaterialElementFraction("Pb", 90.0), new MaterialElementFraction("B", 10.0) });
        sourceVm.CustomMaterials.Add(customShieldMat);
        sourceVm.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
        {
            Id = "tpl_col_1",
            Name = "Borated Sleeve",
            Shape = "tube",
            MaterialId = customShieldMat.Id,
            InnerRadiusMm = 60,
            OuterRadiusMm = 75,
            HeightMm = 90,
            ColorHex = "#10B981"
        });

        var svc = new SetupTemplateService();
        var doc = svc.CreateFromSnapshot(
            sourceVm.CreateConfigurationSnapshot(),
            SetupTemplateScope.Environment,
            "Custom Object Environment");

        Require(doc.CustomMaterials.Any(m => m.Id == customShieldMat.Id),
            "Environment-scoped template must auto-bundle CustomMaterial referenced by EnvironmentCustomObject.");

        string json = svc.Serialize(doc);
        var loaded = svc.Deserialize(json);
        Require(loaded.Environment?.CustomObjects.Count == 1, "Round-tripped template must preserve CustomObjects.");
        Require(loaded.Environment!.CustomObjects[0].ColorHex == "#10B981", "Round-tripped template must preserve ColorHex.");

        // Apply onto a target VM that already has a conflicting custom material with the same ID -> ImportAsCopy remap!
        var targetVm = CreateBareVm();
        var conflictingMat = new CustomMaterialDefinition(
            customShieldMat.Id,
            "Conflicting Local Alloy",
            4.5,
            "Shielding",
            new[] { new MaterialElementFraction("Fe", 100.0) });
        targetVm.CustomMaterials.Add(conflictingMat);

        var targetBaseSnap = targetVm.CreateConfigurationSnapshot();
        var analysis = svc.AnalyzeMaterialConflicts(targetVm.CustomMaterials, loaded);
        Require(analysis.Conflicts.Count == 1, "Conflicting custom material referenced by EnvironmentCustomObject must be detected.");

        var (applyResult, merged) = svc.ApplyToSnapshot(
            targetBaseSnap,
            loaded,
            new SetupTemplateApplyOptions
            {
                ConflictResolution = MaterialConflictResolution.ImportAsCopy
            });
        Require(applyResult.Succeeded && merged != null, "ImportAsCopy ApplyToSnapshot must succeed.");
        targetVm.ApplyConfigurationSnapshot(merged!);

        Require(targetVm.EnvironmentCustomObjects.Count == 1, "Merged target must receive CustomObjects.");
        string remappedMatId = targetVm.EnvironmentCustomObjects[0].MaterialId;
        Require(!string.Equals(remappedMatId, customShieldMat.Id, StringComparison.Ordinal),
            $"ImportAsCopy must remap EnvironmentCustomObject.MaterialId away from conflicting '{customShieldMat.Id}'.");
        Require(targetVm.CustomMaterials.Any(m => m.Id == remappedMatId && m.Name.Contains(customShieldMat.Name, StringComparison.Ordinal)),
            "Remapped MaterialId must point to the newly imported custom material copy.");
        Require(targetVm.ValidateConfiguration().Count == 0, "Merged target configuration with remapped material must validate cleanly.");
    }

    private static void TestComposedEnclosureClearance()
    {
        var vm = CreateBareVm();
        int blockIndex = EnvironmentAccessoryLibrary.IndexOf(EnvironmentSetupLayout.BackscatterBlock);
        vm.StandoffDistanceMm = 70;
        vm.SelectedEnvironmentPresetIndex = 3;
        Require(vm.DetectorTiltThetaDeg == 0 && vm.EnvironmentCustomObjects.Count == 18, "The upright cave starts with two courses");
        var firstRoof = vm.EnvironmentCustomObjects.First(obj => obj.Id.StartsWith("roof_", StringComparison.Ordinal));
        firstRoof.IsEnabled = false;
        var applied = vm.ApplyEnvironmentAccessorySelection(blockIndex);
        Require(applied.Succeeded && vm.StandoffDistanceMm == 70 && vm.EnvironmentCustomObjects.Count(obj => !obj.IsAccessoryObject) > 18
            && vm.EnvironmentCustomObjects.Single(obj => obj.Id == firstRoof.Id).IsEnabled == false,
            $"The block must add a course and preserve the roof edit without moving the source: {applied.ErrorMessage}");
        Require(EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
            "The block and refitted cave must have zero overlaps");

        vm.StandoffDistanceMm = 220;
        vm.SelectedEnvironmentPresetIndex = 1;
        Require(vm.IsShieldEnclosure && vm.EnvironmentCavityHeightMm > 350 && vm.EnvironmentCustomObjects.Single().IsAccessoryObject
            && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
            "Switching to the cylindrical castle must extend its cavity and retain the block without bricks or overlaps");

        vm.SelectedEnvironmentPresetIndex = 2;
        var block = vm.EnvironmentCustomObjects.Single();
        var room = EnvironmentGeometrySolver.Compute(vm);
        Require(vm.IsCountingRoom && vm.DetectorTiltThetaDeg == 90 && EnvironmentObjectGeometry.GetCustomObjectBounds(block).Min.Z > room.TableZTopMm
            && EnvironmentObjectGeometry.FindOverlaps(vm, room).Count == 0,
            "A horizontal room with a backscatter block must lower the bench below the block with zero overlaps");

        int plateIndex = EnvironmentAccessoryLibrary.IndexOf(EnvironmentSetupLayout.AttenuationPlate);
        Require(vm.ApplyEnvironmentAccessorySelection(plateIndex).Succeeded && vm.DetectorTiltThetaDeg == 90
                && vm.ApplyNarrowBeamAperture(true).Succeeded && vm.DetectorTiltThetaDeg == 90,
            "Applying an attenuation plate and narrow-beam aperture in Counting Room must keep horizontal alignment");
        var plateRoom = EnvironmentGeometrySolver.Compute(vm);
        Require(vm.EnvironmentCustomObjects.All(obj => EnvironmentObjectGeometry.GetCustomObjectBounds(obj).Min.Z > plateRoom.TableZTopMm)
                && EnvironmentObjectGeometry.FindOverlaps(vm, plateRoom).Count == 0,
            "A horizontal room with plate and aperture must keep the bench clear beneath both objects");

        int filterIndex = EnvironmentAccessoryLibrary.IndexOf(EnvironmentSetupLayout.LowEnergyFilter);
        Require(vm.ApplyEnvironmentAccessorySelection(filterIndex).Succeeded && vm.DetectorTiltThetaDeg == 90
                && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
            "A horizontal room with low-energy filter must fit without overlaps");

        Require(vm.ApplyEnvironmentAccessorySelection(0).Succeeded && vm.DetectorTiltThetaDeg == 90 && vm.EnvironmentCustomObjects.Count == 0,
            "Removing the room accessory must keep the room orientation and clear its object");
        vm.SelectedEnvironmentPresetIndex = 0;
        Require(vm.DetectorTiltThetaDeg == 0, "Bare must reset the room tilt");
    }

    private static void Main()
    {
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();

        TestDimensionAndMaterialInvariants();
        TestDirtyTrackingAndCosmeticEdits();
        TestCanonicalEulerZYXContract();
        TestShellAwareOverlapDetection();
        TestIpcPayloadContract();
        TestTemplateRoundTripAndCustomMaterialRemapping();

        TestComposedEnclosureClearance();
        Console.WriteLine("PASS: EnvironmentCustomObjectsRegression passed, including composed enclosure clearance.");
    }
}
