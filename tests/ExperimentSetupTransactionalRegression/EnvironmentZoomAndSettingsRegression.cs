using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class EnvironmentZoomAndSettingsRegression
{
    internal static void Run()
    {
        Console.WriteLine("Running EnvironmentZoomAndSettingsRegression...");
        CheckMergedShieldPresetAndToggle();
        CheckPresetObjectCleanup();
        CheckIdealVacuumTemplate();
        CheckCavityHeightAndCountingRoomDimensions();
        CheckGeometryOverlapValidationAndPreviewConsistency();
        CheckSchematicAnd3DZoomOutForLargeRoom();
        Console.WriteLine("EnvironmentZoomAndSettingsRegression passed.");
    }

    private static void CheckMergedShieldPresetAndToggle()
    {
        Require(EnvironmentPresetLibrary.Presets.Take(3).Select(p => p.Id).SequenceEqual(
                new[] { "bare", "lead_shield", "counting_room" }) && EnvironmentPresetLibrary.Presets.Count == 4,
            "The three environment presets must retain their original indices");

        var vm = new MainViewModel();
        vm.SelectedEnvironmentPresetIndex = 1; // Cylindrical lead castle
        Require(vm.EnvironmentPresetId == "lead_shield", "Preset 1 must be lead_shield");
        Require(vm.SelectedEnvironmentPreset.Name == "Lead Shield Castle (Cylindrical, Pb / Sn / Cu)",
            "The lead_shield preset must display the cylindrical castle name");
        Require(vm.IsShieldEnclosure, "lead_shield must enable shield enclosure");
        Require(vm.IsGradedShieldEnabled, "Graded shield must be enabled by default on Lead Shield Castle");
        Require(vm.HasLinerLayers, "HasLinerLayers must be true when graded shield is default-enabled");
        Require(Math.Abs(vm.EnvironmentTinThicknessMm - 1.5) < 1e-4, "Tin liner must default to 1.5 mm");
        Require(Math.Abs(vm.EnvironmentCopperThicknessMm - 1.0) < 1e-4, "Copper liner must default to 1.0 mm");

        // Zeroing both liner thicknesses manually removes active liners & updates mode to ungraded pure Pb
        vm.EnvironmentTinThicknessMm = 0.0;
        vm.EnvironmentCopperThicknessMm = 0.0;
        Require(!vm.HasLinerLayers, "Manual zeroing of Sn and Cu liners must clear HasLinerLayers");
        Require(vm.ShieldEnclosureMode == "lead_castle", "Manual zeroing of Sn and Cu liners must switch ShieldEnclosureMode to lead_castle");

        // Customize liner thicknesses, toggle off, then toggle back on -> remembers custom values
        vm.EnvironmentTinThicknessMm = 2.4;
        vm.EnvironmentCopperThicknessMm = 1.8;
        Require(vm.IsGradedShieldEnabled && vm.HasLinerLayers, "Entering positive liner thicknesses must re-enable graded cave");
        vm.IsGradedShieldEnabled = false;
        Require(!vm.IsGradedShieldEnabled && !vm.HasLinerLayers, "Toggling graded shield off must disable liner layers");
        Require(vm.EnvironmentTinThicknessMm == 0.0 && vm.EnvironmentCopperThicknessMm == 0.0,
            "Toggling graded shield off must clear active Sn/Cu thicknesses sent to worker");

        vm.IsGradedShieldEnabled = true;
        Require(Math.Abs(vm.EnvironmentTinThicknessMm - 2.4) < 1e-4, "Re-enabling graded shield must restore remembered Tin thickness");
        Require(Math.Abs(vm.EnvironmentCopperThicknessMm - 1.8) < 1e-4, "Re-enabling graded shield must restore remembered Copper thickness");

        // Verify ExperimentSetupDialog CheckBox visibility & transactional working copy isolation
        var dialog = new ExperimentSetupDialog(vm, initialTabIndex: 2);
        Require(dialog.WorkingViewModel.IsGradedShieldEnabled, "Working copy must preserve IsGradedShieldEnabled");
        dialog.WorkingViewModel.IsGradedShieldEnabled = false;
        dialog.WorkingViewModel.EnvironmentCavityHeightMm = 520.0;
        Require(vm.IsGradedShieldEnabled && Math.Abs(vm.EnvironmentCavityHeightMm - 350.0) < 1e-4,
            "Live VM must remain isolated before transactional commit");
        vm.CommitConfigurationFromWorkingCopy(dialog.WorkingViewModel);
        Require(!vm.IsGradedShieldEnabled && Math.Abs(vm.EnvironmentCavityHeightMm - 520.0) < 1e-4,
            "Live VM must receive committed graded toggle and cavity height");
        dialog.Close();

        vm.ResetActiveEnvironmentPresetToDefaults();
        Require(vm.IsGradedShieldEnabled && Math.Abs(vm.EnvironmentTinThicknessMm - 1.5) < 1e-4
                && Math.Abs(vm.EnvironmentCopperThicknessMm - 1.0) < 1e-4
                && Math.Abs(vm.EnvironmentCavityHeightMm - 350.0) < 1e-4,
            "Resetting lead_shield must restore default cavity height and re-enable default graded shield");
    }

    private static void CheckPresetObjectCleanup()
    {
        var vm = new MainViewModel();
        int caveIndex = EnvironmentPresetLibrary.ResolvePresetIndex(EnvironmentPresetLibrary.LeadBrickCaveId);
        int plateIndex = EnvironmentAccessoryLibrary.IndexOf(EnvironmentSetupLayout.AttenuationPlate);
        vm.SelectedEnvironmentPresetIndex = caveIndex;
        Require(vm.EnvironmentCustomObjects.Count == 18 && vm.EnvironmentCustomObjects.All(obj => obj.IsPresetObject)
                && vm.EnvironmentPhysicsNote.Contains("Roof brick", StringComparison.Ordinal),
            "The active cave must own its fitted bricks and describe its removable roof");

        var manual = new EnvironmentCustomObject
        {
            Id = "manual-block", Name = "Manual block", Shape = EnvironmentObjectShapes.Box, MaterialId = "G4_Al",
            SizeXMm = 10, SizeYMm = 10, SizeZMm = 10, XMm = 400, ZMm = 100
        };
        vm.EnvironmentCustomObjects.Add(manual);
        var service = new SetupTemplateService();
        var saved = service.Deserialize(service.Serialize(vm.ExportSetupTemplate(SetupTemplateScope.Environment, "Cave with a manual block")));
        var restored = new MainViewModel();
        Require(restored.ApplySetupTemplate(saved).Succeeded && restored.SelectedEnvironmentPresetIndex == caveIndex,
            "The template must restore its preset selection and object ownership");
        Require(restored.ApplyEnvironmentAccessorySelection(plateIndex).Succeeded
                && restored.EnvironmentCustomObjects.Count(obj => obj.IsPresetObject && obj.IsAccessoryObject) == 2
                && restored.EnvironmentCustomObjects.Count(obj => obj.IsPresetObject && !obj.IsAccessoryObject) == 18
                && restored.EnvironmentCustomObjects.Count(obj => !obj.IsPresetObject && obj.FullEquals(manual)) == 1
                && restored.SelectedEnvironmentAccessory.Description.Contains("Narrow-Beam Aperture", StringComparison.Ordinal),
            "Adding a plate must keep the cave and the manual object");

        foreach (int baseIndex in new[] { 0, 1, 2 })
        {
            restored.SelectedEnvironmentPresetIndex = caveIndex;
            Require(restored.EnvironmentCustomObjects.Count(obj => obj.IsPresetObject && !obj.IsAccessoryObject) == 18,
                "Reapplying the cave must fit its bricks around the accessory");
            restored.SelectedEnvironmentPresetIndex = baseIndex;
            double expectedTilt = restored.IsCountingRoom ? 90 : 0;
            Require(restored.SelectedEnvironmentPresetIndex == baseIndex && restored.DetectorTiltThetaDeg == expectedTilt
                    && restored.EnvironmentCustomObjects.Count == 3
                    && restored.EnvironmentCustomObjects.Single(obj => !obj.IsPresetObject).FullEquals(manual)
                    && EnvironmentObjectGeometry.FindOverlaps(restored, EnvironmentGeometrySolver.Compute(restored)).Count == 0,
                "Switching to a catalog enclosure must remove only the bricks and keep the room horizontal or bare/castle upright with a clear fit");
        }
        Require(restored.DisplayEnvironmentPresets.Select(p => p.Id).SequenceEqual(new[] { "bare", "counting_room", EnvironmentPresetLibrary.LeadBrickCaveId, "lead_shield" }),
            "DisplayEnvironmentPresets must group bare and counting room before lead enclosures");
        Require(restored.ApplyEnvironmentAccessorySelection(0).Succeeded && restored.DetectorTiltThetaDeg == 90
                && restored.EnvironmentCustomObjects.Single().FullEquals(manual),
            "Removing the room accessory restores the bench tilt and keeps the manual object");
    }

    private static void CheckIdealVacuumTemplate()
    {
        var vm = new MainViewModel { SurroundingsMode = "vacuum_chamber" };
        var service = new SetupTemplateService();
        var document = service.Deserialize(service.Serialize(vm.ExportSetupTemplate(SetupTemplateScope.Environment, "Ideal Vacuum")));
        var restored = new MainViewModel();
        Require(restored.ApplySetupTemplate(document).Succeeded, "The Ideal Vacuum environment must round-trip");
        var config = restored.CreateEnvironmentConfig();
        Require(config.Preset == "bare" && config.Surroundings == "vacuum_chamber"
                && config.Atmosphere == "vacuum" && restored.AtmosphereDisplayName == "Ideal Vacuum"
                && restored.AvailableSurroundings.Single(s => s.Id == "vacuum_chamber").Name == "Ideal Vacuum",
            "Round-trip must preserve the vacuum IDs while displaying Ideal Vacuum");
    }

    private static void CheckCavityHeightAndCountingRoomDimensions()
    {
        var vm = new MainViewModel();
        vm.SurroundingsMode = "counting_room";
        Require(Math.Abs(vm.EnvironmentTableHeightMm - 750.0) < 1e-4, "Default TableHeightMm must be 750 mm");
        Require(Math.Abs(vm.EnvironmentCeilingHeightM - 3.6) < 1e-4, "Default CeilingHeightM must be 3.6 m");

        double initialRoomDist = vm.EnvironmentRoomDistanceM;
        vm.EnvironmentTableHeightMm = 1100.0;
        vm.EnvironmentCeilingHeightM = 6.5;
        Require(Math.Abs(vm.EnvironmentRoomDistanceM - initialRoomDist) < 1e-4,
            "Table height and ceiling height must remain independent from Wall Distance");
        Require(vm.IsEnvironmentEdited, "Modifying table height or ceiling height must mark environment edited");

        var envCfg = vm.CreateEnvironmentConfig();
        Require(Math.Abs(envCfg.TableHeightMm - 1100.0) < 1e-4, "CreateEnvironmentConfig must serialize TableHeightMm");
        Require(Math.Abs(envCfg.CeilingHeightM - 6.5) < 1e-4, "CreateEnvironmentConfig must serialize CeilingHeightM");

        // Validation rules: table height must exceed benchtop thickness; ceiling must exceed table + detector
        vm.EnvironmentTableHeightMm = 20.0;
        vm.EnvironmentTableThicknessMm = 25.0;
        Require(vm.ValidateConfiguration().Any(i => i.Property == nameof(vm.EnvironmentTableHeightMm)),
            "Table height <= benchtop thickness must fail validation");

        vm.EnvironmentTableHeightMm = 900.0;
        vm.EnvironmentCeilingHeightM = 0.8; // 800 mm <= 900 mm table height
        Require(vm.ValidateConfiguration().Any(i => i.Property == nameof(vm.EnvironmentCeilingHeightM)),
            "Ceiling height <= table height must fail validation");

        vm.ResetActiveEnvironmentPresetToDefaults();
        Require(Math.Abs(vm.EnvironmentTableHeightMm - 750.0) < 1e-4 && Math.Abs(vm.EnvironmentCeilingHeightM - 3.6) < 1e-4,
            "Resetting counting room must restore default table height and ceiling height");
    }

    private static void CheckGeometryOverlapValidationAndPreviewConsistency()
    {
        var liveVm = new MainViewModel();
        liveVm.SelectedEnvironmentPresetIndex = 1; // Lead Shield Castle (Graded default)

        // 1. Entering Cavity Height = 50 mm must NOT be silently clamped to 100 or 166 mm,
        // must fail validation, and must block ExperimentSetupDialog Save.
        var dialog = new ExperimentSetupDialog(liveVm, initialTabIndex: 2);
        dialog.WorkingViewModel.EnvironmentCavityHeightMm = 50.0;
        Require(Math.Abs(dialog.WorkingViewModel.EnvironmentCavityHeightMm - 50.0) < 1e-4,
            "CavityHeightMm must retain entered 50.0 mm without silent clamping");

        var issues = dialog.WorkingViewModel.ValidateConfiguration();
        Require(issues.Any(i => i.Property == nameof(liveVm.EnvironmentCavityHeightMm)),
            "Cavity height 50 mm must trigger an overlap validation issue on EnvironmentCavityHeightMm");

        dialog.RefreshValidation();
        var saveBtn = dialog.FindControl<Button>("SaveButton");
        Require(saveBtn != null && !saveBtn.IsEnabled,
            "Save button must be disabled when shield cavity overlaps the detector/source");

        bool commitBlocked = false;
        try { liveVm.CommitConfigurationFromWorkingCopy(dialog.WorkingViewModel); }
        catch (ArgumentException) { commitBlocked = true; }
        Require(commitBlocked && Math.Abs(liveVm.EnvironmentCavityHeightMm - 350.0) < 1e-4,
            "CommitConfigurationFromWorkingCopy must reject overlapping cavity height and leave live VM intact");

        // Shared bounds must report requested 50 mm + HasShieldOverlap rather than expanding to 166 mm
        var overlapBounds = dialog.WorkingViewModel.ComputeEnvironmentGeometryBounds();
        Require(overlapBounds.HasCavityHeightOverlap && Math.Abs(overlapBounds.RequestedCavityHeightMm - 50.0) < 1e-4,
            $"Preview bounds must honestly reflect 50 mm overlap (requested={overlapBounds.RequestedCavityHeightMm}, overlap={overlapBounds.HasCavityHeightOverlap})");

        // Radial overlap check (30 mm < 3"x3" NaI outer radius + clearance)
        dialog.WorkingViewModel.EnvironmentCavityHeightMm = 350.0;
        dialog.WorkingViewModel.EnvironmentCavityRadiusMm = 30.0;
        Require(dialog.WorkingViewModel.ValidateConfiguration().Any(i => i.Property == nameof(liveVm.EnvironmentCavityRadiusMm)),
            "Cavity radius 30 mm must trigger an overlap validation issue on EnvironmentCavityRadiusMm");

        // Valid custom tight cavity (150 mm >= ~113.3 mm physical span for 3x3 NaI) saves cleanly
        dialog.WorkingViewModel.EnvironmentCavityRadiusMm = 60.0;
        dialog.WorkingViewModel.EnvironmentCavityHeightMm = 150.0;
        dialog.RefreshValidation();
        Require(saveBtn!.IsEnabled, "Valid 60 mm R x 150 mm H cavity must allow Save");
        liveVm.CommitConfigurationFromWorkingCopy(dialog.WorkingViewModel);
        Require(Math.Abs(liveVm.EnvironmentCavityHeightMm - 150.0) < 1e-4,
            "Committed cavity height must stay 150.0 mm cleanly");
        dialog.Close();

        // 2. Counting room collision checks: detector hits ceiling even when ceiling > tableHeight,
        // and wall distance overlaps table/assembly.
        var roomVm = new MainViewModel();
        roomVm.SelectedEnvironmentPresetIndex = 2; // Counting room (table H = 750 mm)
        roomVm.EnvironmentCeilingHeightM = 0.85; // 850 mm > 750 mm table height, but hits 3x3 NaI extending ~111 mm above bench
        Require(roomVm.ValidateConfiguration().Any(i => i.Property == nameof(roomVm.EnvironmentCeilingHeightM)),
            "Ceiling height 0.85 m on 750 mm bench must detect detector-to-ceiling collision");

        roomVm.EnvironmentCeilingHeightM = 3.6;
        roomVm.EnvironmentRoomDistanceM = 0.3; // 300 mm < 420 mm half-width of 800 mm bench
        Require(roomVm.ValidateConfiguration().Any(i => i.Property == nameof(roomVm.EnvironmentRoomDistanceM)),
            "Wall distance 0.3 m with 800 mm bench must trigger wall overlap validation error");
    }

    private static void CheckSchematicAnd3DZoomOutForLargeRoom()
    {
        // 1. Compact bare mode still respects 0.04 (4%) minimum zoom floor
        var bareVm = new MainViewModel();
        var bare2D = new DetectorSchematicControl { DataContext = bareVm };
        Render2D(bare2D, new Size(900, 650));
        Require(Math.Abs(bare2D.GetEffectiveMinimumZoom() - DetectorSchematicControl.MinimumZoom) < 1e-9,
            "Compact bare setup must keep 0.04 minimum zoom floor");

        // 2. Large counting room (Wall Distance = 30 m -> 60 m wide, Ceiling Height = 12 m)
        var roomVm = new MainViewModel();
        roomVm.SelectedEnvironmentPresetIndex = 2;
        roomVm.EnvironmentRoomDistanceM = 30.0;
        roomVm.EnvironmentCeilingHeightM = 12.0;
        roomVm.EnvironmentTableHeightMm = 1200.0;

        var room2D = new DetectorSchematicControl { DataContext = roomVm };
        Render2D(room2D, new Size(900, 650));
        double dynamicMin = room2D.GetEffectiveMinimumZoom();
        Require(dynamicMin < DetectorSchematicControl.MinimumZoom,
            $"Enlarged 30 m room must lower minimum zoom below 0.04, got {dynamicMin}");

        room2D.ZoomAt(new Point(450, 325), 1e-6);
        Require(room2D.ZoomFactor < 0.02,
            $"2D schematic must allow zooming below 2% for 30 m room, got {room2D.ZoomFactor}");
        Require(room2D.ZoomReadout.Contains('%') && !room2D.ZoomReadout.Equals("Zoom: 0%", StringComparison.Ordinal),
            $"Sub-1% ZoomReadout must retain fractional digits, got '{room2D.ZoomReadout}'");
        Render2D(room2D, new Size(900, 650));

        // 3. Verify 3D Event Display scales camera distance & far plane for 30 m room
        var room3D = new EventDisplay3DControl { DataContext = roomVm };
        room3D.ResetView();
        Require(room3D.CameraDistance > 8500f,
            $"3D ResetView on 30 m room must frame outside old 8500 mm cap, got {room3D.CameraDistance}");
        float beforeWheel = room3D.CameraDistance;
        room3D.ZoomByWheelSteps(-25);
        Require(room3D.CameraDistance > beforeWheel * 2.0f && room3D.GetEffectiveFarPlaneDistance() > room3D.CameraDistance,
            $"3D wheel zoom-out and far plane must expand past enlarged room (dist={room3D.CameraDistance}, far={room3D.GetEffectiveFarPlaneDistance()})");

        room3D.Measure(new Size(900, 650));
        room3D.Arrange(new Rect(0, 0, 900, 650));
        using var target = new RenderTargetBitmap(new PixelSize(900, 650), new Vector(96, 96));
        target.Render(room3D);
    }

    private static void Render2D(DetectorSchematicControl control, Size size)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var target = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        target.Render(control);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
