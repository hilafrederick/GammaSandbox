using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class Program
{
    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {message}");
            Console.ResetColor();
            Environment.Exit(1);
        }
    }

    private static void SetMockSpectrum(MainViewModel vm, double maxEnergyKeV = 3000.0)
    {
        var mock = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata
            {
                Channels = 1024,
                MaxEnergyKeV = maxEnergyKeV,
                TotalEvents = 10000,
                ElapsedSeconds = 1.0
            },
            EdepRaw = new long[1024],
            EdepSmeared = new long[1024]
        }, 0, 0, 0);

        typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentSpectrum))!.SetValue(vm, mock);
    }

    private static void Main(string[] args)
    {
        Console.WriteLine("Starting ExperimentSetupTransactionalRegression tests...");

        // Use portable window state and template discovery in the test output.
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        // Offscreen bitmap comparisons and classic scene-cache assertions need the
        // Compatibility viewport. The native frames have separate SceneContract tests.
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GS_3D_BACKEND")))
            Environment.SetEnvironmentVariable("GS_3D_BACKEND", "classic");
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        if (args is ["--gui-stage7", var displayOutput]) { ReleaseLayoutRegression.Run(displayOutput); return; }
        if (args is ["--gui-stage7-native", var resumeOutput]) { EventInspectionRegression.RunNative(resumeOutput); return; }
        if (args is ["--gui-soak", var soakOutput]) { GuiBaselineCapture.Run(soakOutput, 100); return; }
        if (args is ["--gui-stage5b", var eventOutput]) { EventInspectionRegression.Run(eventOutput); return; }
        if (args is ["--events"]) { EventInspectionRegression.Run(); return; }
        if (args is ["--gui-stage5b-native"]) { EventInspectionRegression.RunNative(); return; }
        if (args is ["--gui-stage5a", var schematicOutput]) { SchematicInspectionRegression.Run(schematicOutput); return; }
        if (args is ["--schematic"]) { SchematicInspectionRegression.Run(); return; }
        if (args is ["--gui-stage4d", var physicsOutput]) { AcquisitionPhysicsRegression.Run(physicsOutput); return; }
        if (args is ["--acquisition-physics"]) { AcquisitionPhysicsRegression.Run(); return; }
        if (args is ["--gui-stage4c", var environmentOutput]) { EnvironmentMaterialsRegression.Run(environmentOutput); return; }
        if (args is ["--environment-materials"]) { EnvironmentMaterialsRegression.Run(); return; }
        if (args is ["--gui-stage4b", var editorOutput]) { SourceDetectorRegression.Run(editorOutput); return; }
        if (args is ["--source-detector"]) { SourceDetectorRegression.Run(); return; }
        if (args is ["--gui-stage4a", var setupOutput]) { SetupFrameworkRegression.Run(setupOutput); return; }
        if (args is ["--setup-framework"]) { SetupFrameworkRegression.Run(); return; }
        if (args is ["--gui-stage3b", var mcaOutput]) { McaWorkspaceRegression.Run(mcaOutput); return; }
        if (args is ["--mca"]) { McaWorkspaceRegression.Run(); return; }
        if (args is ["--gui-stage3a", var shellOutput]) { ShellRegression.Run(shellOutput); return; }
        if (args is ["--shell"]) { ShellRegression.Run(); return; }
        if (args is ["--gui-stage2c", var destination]) { SetupTemplateUiRegression.RunWorkflow(destination); return; }
        if (args is ["--templates"]) { SetupTemplateUiRegression.Run(); return; }
        if (args.Contains("--efficiency")) { EfficiencyReportingRegression.Run(); return; }
        if (args is ["--gui-stage2b-native"]) { ResultReviewRegression.RunNative(); return; }
        if (args is ["--gui-stage2b", var captures])
        {
            ResultReviewRegression.Run(captures);
            return;
        }
        if (args is ["--gui-stage1", var output])
        {
            GuiConsistencyRegression.Run(output);
            return;
        }
        GuiBaselineRegression.Run();
        ConfigurationImpactRegression.Run();
        if (args is ["--gui-baseline", var directory])
        {
            GuiBaselineCapture.Run(directory);
            return;
        }
        GuiConsistencyRegression.Run();
        ResultReviewRegression.Run();
        ShellRegression.Run();
        McaWorkspaceRegression.Run();
        SetupFrameworkRegression.Run();
        SourceDetectorRegression.Run();
        EnvironmentMaterialsRegression.Run();
        AcquisitionPhysicsRegression.Run();
        SchematicInspectionRegression.Run();
        EventInspectionRegression.Run();

        var liveVm = new MainViewModel();

        // 1. Initial State & Setup Mock Spectrum
        SetMockSpectrum(liveVm);
        Require(liveVm.CurrentSpectrum != null, "Initial mock spectrum must be assigned to liveVm");

        double initialRadius = liveVm.DetectorRadiusMm;
        string initialMaterial = liveVm.DetectorMaterial;
        int initialSourceGeom = liveVm.SelectedSourceGeometryIndex;
        int initialNuclidesCount = liveVm.ActiveNuclides.Count;
        int initialLinesCount = liveVm.DiscreteLines.Count;
        int initialChannels = liveVm.Channels;
        double initialMaxEnergy = liveVm.MaxEnergyKeV;
        var initialPhysics = liveVm.Physics;
        double initialCoeffA = liveVm.CoeffA;

        int liveGeometryChangedCount = 0;
        liveVm.GeometryChanged += () => liveGeometryChangedCount++;

        // 2. Test Buffered Working Copy Isolation
        Console.WriteLine("Test 1: Buffered Working Copy Isolation during editing...");
        var workingCopy = liveVm.CreateConfigurationWorkingCopy();
        Require(workingCopy.IsWorkingCopy, "Working copy must have IsWorkingCopy set to true");
        Require(workingCopy != liveVm, "Working copy must be a distinct instance from liveVm");

        // Mutate multiple properties across tabs on the working copy
        workingCopy.DetectorRadiusMm = 65.4;
        workingCopy.DetectorLengthMm = 90.0;
        workingCopy.DetectorMaterial = "G4_CESIUM_IODIDE";
        workingCopy.SelectedSourceGeometryIndex = 1; // Cylinder vial
        workingCopy.VialDiameterMm = 30.0;
        workingCopy.SelectedCocktailPresetIndex = 0; // Cs-137 + Co-60
        workingCopy.NewLineEnergyKeV = 1173.2;
        workingCopy.NewLineIntensity = 1.0;
        workingCopy.AddDiscreteLine();
        workingCopy.Channels = 4096;
        workingCopy.MaxEnergyKeV = 2000.0;
        workingCopy.EmConstructorIndex = 1; // Standard EM Option 2
        workingCopy.EnvironmentLeadThicknessMm = 75.0;

        // Verify that liveVm was NOT mutated at all during buffered editing
        Require(Math.Abs(liveVm.DetectorRadiusMm - initialRadius) < 1e-4,
            $"liveVm.DetectorRadiusMm must remain {initialRadius}, got {liveVm.DetectorRadiusMm}");
        Require(liveVm.DetectorMaterial == initialMaterial,
            $"liveVm.DetectorMaterial must remain {initialMaterial}, got {liveVm.DetectorMaterial}");
        Require(liveVm.SelectedSourceGeometryIndex == initialSourceGeom,
            $"liveVm.SelectedSourceGeometryIndex must remain {initialSourceGeom}, got {liveVm.SelectedSourceGeometryIndex}");
        Require(liveVm.ActiveNuclides.Count == initialNuclidesCount,
            $"liveVm.ActiveNuclides.Count must remain {initialNuclidesCount}, got {liveVm.ActiveNuclides.Count}");
        Require(liveVm.DiscreteLines.Count == initialLinesCount,
            $"liveVm.DiscreteLines.Count must remain {initialLinesCount}, got {liveVm.DiscreteLines.Count}");
        Require(liveVm.Channels == initialChannels,
            $"liveVm.Channels must remain {initialChannels}, got {liveVm.Channels}");
        Require(Math.Abs(liveVm.MaxEnergyKeV - initialMaxEnergy) < 1e-4,
            $"liveVm.MaxEnergyKeV must remain {initialMaxEnergy}, got {liveVm.MaxEnergyKeV}");
        Require(liveVm.Physics == initialPhysics,
            $"liveVm.Physics must remain unchanged");
        Require(liveVm.CurrentSpectrum != null,
            "Active spectrum on liveVm must NOT be cleared while modifying buffered working copy!");
        Require(liveGeometryChangedCount == 0,
            $"GeometryChanged must NOT fire on liveVm during buffered edits, fired {liveGeometryChangedCount} times");

        // 3. Test Cancel Workflow (Discarding working copy)
        Console.WriteLine("Test 2: Cancel Workflow (discarding working copy)...");
        workingCopy = null;

        Require(Math.Abs(liveVm.DetectorRadiusMm - initialRadius) < 1e-4, "liveVm.DetectorRadiusMm intact after Cancel");
        Require(liveVm.CurrentSpectrum != null, "liveVm.CurrentSpectrum intact after Cancel");
        Require(liveGeometryChangedCount == 0, "GeometryChanged count is still 0 after Cancel");

        // 4. Test Save Workflow (Committing modifications in a single coordinated transaction)
        Console.WriteLine("Test 3: Save Workflow (coordinated commit transaction)...");
        var workingCopy2 = liveVm.CreateConfigurationWorkingCopy();
        workingCopy2.DetectorRadiusMm = 55.0;
        workingCopy2.DetectorLengthMm = 80.0;
        workingCopy2.SelectedCocktailPresetIndex = 0; // Cs-137 + Co-60 (2 components)

        liveGeometryChangedCount = 0;
        liveVm.CommitConfigurationFromWorkingCopy(workingCopy2);

        Require(Math.Abs(liveVm.DetectorRadiusMm - 55.0) < 1e-4,
            $"liveVm.DetectorRadiusMm must be committed to 55.0, got {liveVm.DetectorRadiusMm}");
        Require(Math.Abs(liveVm.DetectorLengthMm - 80.0) < 1e-4,
            $"liveVm.DetectorLengthMm must be committed to 80.0, got {liveVm.DetectorLengthMm}");
        Require(liveVm.ActiveNuclides.Count == 2,
            $"liveVm.ActiveNuclides.Count must be committed to 2, got {liveVm.ActiveNuclides.Count}");
        Require(liveGeometryChangedCount == 1,
            $"GeometryChanged must fire exactly ONCE on commit transaction, fired {liveGeometryChangedCount} times");
        Require(liveVm.CurrentSpectrum == null,
            "Active spectrum must be invalidated cleanly once upon save of modified geometry/source");

        // 5. Test No-Op Save (Nothing changed)
        Console.WriteLine("Test 4: No-Op Save (no unneeded invalidations)...");
        SetMockSpectrum(liveVm);
        Require(liveVm.CurrentSpectrum != null, "Mock spectrum assigned for no-op test");

        var workingCopy3 = liveVm.CreateConfigurationWorkingCopy();
        liveGeometryChangedCount = 0;

        liveVm.CommitConfigurationFromWorkingCopy(workingCopy3);

        Require(liveVm.CurrentSpectrum != null, "CurrentSpectrum must NOT be invalidated for a no-op save!");
        Require(liveGeometryChangedCount == 0, "GeometryChanged must NOT fire for a no-op save!");

        // 6. Test Resolution-Only Save (Rebroadening without clearing)
        Console.WriteLine("Test 5: Resolution-Only Save (rebroadening without clearing)...");
        SetMockSpectrum(liveVm);
        Require(liveVm.CurrentSpectrum != null, "Mock spectrum assigned for resolution test");

        var workingCopy4 = liveVm.CreateConfigurationWorkingCopy();
        workingCopy4.CoeffA = 3.5;
        liveGeometryChangedCount = 0;

        liveVm.CommitConfigurationFromWorkingCopy(workingCopy4);

        Require(Math.Abs(liveVm.CoeffA - 3.5) < 1e-4, $"CoeffA must be committed to 3.5, got {liveVm.CoeffA}");
        Require(liveVm.CurrentSpectrum != null, "CurrentSpectrum must NOT be cleared when only resolution changes!");
        Require(liveGeometryChangedCount == 0, "GeometryChanged must NOT fire when only resolution changes!");

        // 7. Test ExperimentSetupDialog integration & headless state
        Console.WriteLine("Test 6: ExperimentSetupDialog transactional wiring...");
        var dialog = new ExperimentSetupDialog(liveVm, initialTabIndex: 1);
        Require(dialog.WorkingViewModel != null, "Dialog must have a WorkingViewModel");
        Require(dialog.WorkingViewModel!.IsWorkingCopy, "Dialog WorkingViewModel must be a working copy");
        Require(dialog.WorkingViewModel != liveVm, "Dialog WorkingViewModel must not be the liveVm");
        Require(dialog.DataContext == dialog.WorkingViewModel, "Dialog DataContext must be the WorkingViewModel");
        Require(!dialog.IsCommitted, "Dialog IsCommitted must be false initially");

        dialog.WorkingViewModel.DetectorRadiusMm = 77.7;
        Require(Math.Abs(liveVm.DetectorRadiusMm - 55.0) < 1e-4, "liveVm must not change while editing in dialog");

        // Simulate Cancel via OnCancelClicked
        var onCancelMethod = typeof(ExperimentSetupDialog).GetMethod("OnCancelClicked", BindingFlags.NonPublic | BindingFlags.Instance)!;
        onCancelMethod.Invoke(dialog, new object?[] { null, null });
        Require(!dialog.IsCommitted, "Dialog IsCommitted must remain false after Cancel");
        Require(Math.Abs(liveVm.DetectorRadiusMm - 55.0) < 1e-4, "liveVm must remain 55.0 after dialog Cancel");

        // Test Dialog Save via OnSaveClicked
        var dialog2 = new ExperimentSetupDialog(liveVm, initialTabIndex: 0);
        GuiBaselineCapture.ShowOffscreen(dialog2, new(1040, 620));
        dialog2.WorkingViewModel.DetectorRadiusMm = 88.8;
        var onSaveMethod = typeof(ExperimentSetupDialog).GetMethod("OnSaveClicked", BindingFlags.NonPublic | BindingFlags.Instance)!;
        onSaveMethod.Invoke(dialog2, new object?[] { null, null });
        ResultReviewRegression.Respond(dialog2, true);
        Require(dialog2.IsCommitted, "Dialog IsCommitted must be true after Save");
        Require(Math.Abs(liveVm.DetectorRadiusMm - 88.8) < 1e-4, "liveVm must be committed to 88.8 after dialog Save");

        // 8. Test Environment Geometry Customization & Reset
        Console.WriteLine("Test 7: Environment Geometry Customization & Reset...");
        var envVm = new MainViewModel();
        // Select Counting Room preset (index 2)
        envVm.SelectedEnvironmentPresetIndex = 2;
        Require(envVm.EnvironmentPresetId == "counting_room", "Active preset must be counting_room");
        Require(!envVm.IsEnvironmentEdited, "IsEnvironmentEdited must initially be false for counting_room");
        Require(!envVm.IsCustomEnvironment, "IsCustomEnvironment must initially be false for counting_room");
        Require(Math.Abs(envVm.EnvironmentTableThicknessMm - 25.0) < 1e-4, "Default TableThicknessMm must be 25.0");

        // Freely edit table thickness
        envVm.EnvironmentTableThicknessMm = 45.0;
        Require(Math.Abs(envVm.EnvironmentTableThicknessMm - 45.0) < 1e-4, "TableThicknessMm must be editable to 45.0");
        Require(envVm.IsEnvironmentEdited, "IsEnvironmentEdited must be true after customizing TableThicknessMm");
        Require(envVm.IsCustomEnvironment, "IsCustomEnvironment must be true after customizing TableThicknessMm");

        // Reset to default
        envVm.ResetActiveEnvironmentPresetToDefaults();
        Require(Math.Abs(envVm.EnvironmentTableThicknessMm - 25.0) < 1e-4, "TableThicknessMm must be restored to 25.0");
        Require(!envVm.IsEnvironmentEdited, "IsEnvironmentEdited must be false after reset");
        Require(!envVm.IsCustomEnvironment, "IsCustomEnvironment must be false after reset");

        // Select Standard Lead Castle preset (index 1)
        envVm.SelectedEnvironmentPresetIndex = 1;
        Require(envVm.EnvironmentPresetId == "lead_shield", "Active preset must be lead_shield");
        Require(Math.Abs(envVm.EnvironmentCavityRadiusMm - 100.0) < 1e-4, "Default CavityRadiusMm must be 100.0");
        Require(!envVm.IsEnvironmentEdited, "IsEnvironmentEdited must be false for lead_shield");

        // Freely edit cavity radius
        envVm.EnvironmentCavityRadiusMm = 150.0;
        Require(Math.Abs(envVm.EnvironmentCavityRadiusMm - 150.0) < 1e-4, "CavityRadiusMm must be editable to 150.0");
        Require(envVm.IsEnvironmentEdited, "IsEnvironmentEdited must be true after customizing CavityRadiusMm");

        // Reset to default
        envVm.ResetActiveEnvironmentPresetToDefaults();
        Require(Math.Abs(envVm.EnvironmentCavityRadiusMm - 100.0) < 1e-4, "CavityRadiusMm must be restored to 100.0");
        Require(!envVm.IsEnvironmentEdited, "IsEnvironmentEdited must be false after reset");

        // 9. Test Detector Customization & Reset to Default
        Console.WriteLine("Test 8: Detector Customization & Reset to Default...");
        var detVm = new MainViewModel();
        detVm.ApplyPreset(0); // 3x3 NaI
        double defaultDetRadius = detVm.DetectorRadiusMm;
        double defaultDetCoeffA = detVm.CoeffA;
        double defaultDetCoeffB = detVm.CoeffB;
        double defaultDetCoeffC = detVm.CoeffC;
        string defaultBadge = detVm.DetectorSummaryBadge;
        string defaultPresetId = detVm.SelectedDetectorPresetId;

        Require(defaultPresetId == "nai-3x3", "Initial preset ID must be nai-3x3");

        // Tweak detector radius and resolution coefficients
        detVm.DetectorRadiusMm = 50.0;
        detVm.CoeffA = 0.0123;
        Require(detVm.SelectedDetectorPresetId == "custom", "SelectedDetectorPresetId must be 'custom' after edit");
        Require(detVm.DetectorSummaryBadge.StartsWith("Custom"), "Badge must reflect custom detector after edit");

        // Reset to default
        detVm.ResetActiveDetectorPresetToDefaults();
        Require(Math.Abs(detVm.DetectorRadiusMm - defaultDetRadius) < 1e-4, "DetectorRadiusMm must be restored");
        Require(Math.Abs(detVm.CoeffA - defaultDetCoeffA) < 1e-4, "CoeffA must be restored");
        Require(Math.Abs(detVm.CoeffB - defaultDetCoeffB) < 1e-4, "CoeffB must be restored");
        Require(Math.Abs(detVm.CoeffC - defaultDetCoeffC) < 1e-4, "CoeffC must be restored");
        Require(detVm.SelectedDetectorPresetId == defaultPresetId, "SelectedDetectorPresetId must revert to nai-3x3");
        Require(detVm.DetectorSummaryBadge == defaultBadge, "DetectorSummaryBadge must revert to template badge");

        // 10. Test Dialog Reset Buttons via Event Handlers
        Console.WriteLine("Test 9: Dialog Reset Buttons via Event Handlers...");
        var dialog3 = new ExperimentSetupDialog(liveVm, initialTabIndex: 2); // Environment tab
        dialog3.WorkingViewModel.SelectedEnvironmentPresetIndex = 2; // Counting room
        dialog3.WorkingViewModel.EnvironmentTableThicknessMm = 60.0;
        Require(dialog3.WorkingViewModel.IsEnvironmentEdited, "Working copy environment must be edited");

        var onResetEnvMethod = typeof(ExperimentSetupDialog).GetMethod("OnResetEnvironmentPresetClicked", BindingFlags.NonPublic | BindingFlags.Instance)!;
        onResetEnvMethod.Invoke(dialog3, new object?[] { null, null });
        Require(Math.Abs(dialog3.WorkingViewModel.EnvironmentTableThicknessMm - 25.0) < 1e-4, "Table thickness must revert via dialog reset button");
        Require(!dialog3.WorkingViewModel.IsEnvironmentEdited, "IsEnvironmentEdited must revert to false via dialog reset button");

        double factoryRadius = MainViewModel.Presets[dialog3.WorkingViewModel.SelectedPresetIndex].RadiusMm;
        dialog3.WorkingViewModel.DetectorRadiusMm = 95.0;
        dialog3.SelectedSection = SetupSection.Detector;
        GuiBaselineCapture.ShowOffscreen(dialog3, new(1280, 840));
        var reset = dialog3.FindControl<Button>("RestoreDetectorPreset")!;
        Require(reset.IsEffectivelyVisible, "Custom detector must offer to restore its preset");
        reset.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Require(dialog3.WorkingViewModel.DetectorRadiusMm == 95, "Unreviewed reset changed the detector");
        ResultReviewRegression.Respond(dialog3, true);
        Require(Math.Abs(dialog3.WorkingViewModel.DetectorRadiusMm - factoryRadius) < 1e-4, "Detector radius must revert to factory radius via dialog reset button");
        dialog3.FindControl<Button>("CancelButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        // 11. Test Well-Type Topology & Automatic Well Insertion Behavior
        Console.WriteLine("Test 10: Well-Type Topology & Automatic Well Insertion Behavior...");
        var wellVm = new MainViewModel();
        Require(!wellVm.IsWellType, "Default detector should not be well_type");
        Require(!wellVm.SourceInWell, "Default SourceInWell should be false");
        Require(!wellVm.CanBeInWell, "Default CanBeInWell should be false");

        // 10a. Manual dropdown selection of well_type topology
        wellVm.Topology = "well_type";
        Require(wellVm.IsWellType, "IsWellType should be true after setting Topology to well_type");
        Require(wellVm.CanBeInWell, "CanBeInWell should be true for well_type and point_disk geometry");
        Require(wellVm.SourceInWell, "SourceInWell should automatically default to true when Topology is well_type");

        // 10b. Switching topology back to solid_cylinder clears SourceInWell
        wellVm.Topology = "solid_cylinder";
        Require(!wellVm.SourceInWell, "SourceInWell must become false when leaving well_type topology");

        // 10c. Well preset selection automatically sets SourceInWell
        int wellPresetIndex = MainViewModel.Presets.FindIndex(p => p.Topology == "well_type");
        Require(wellPresetIndex >= 0, "Well-type preset must exist in presets library");
        wellVm.SelectedPresetIndex = wellPresetIndex;
        Require(wellVm.IsWellType, "IsWellType must be true for well preset");
        Require(wellVm.SourceInWell, "SourceInWell must default to true when well preset is selected");

        // 10d. Switching geometry to Marinelli forces SourceInWell false
        wellVm.SelectedSourceGeometryIndex = 2; // Marinelli
        Require(wellVm.IsMarinelli, "IsMarinelli should be true");
        Require(!wellVm.CanBeInWell, "CanBeInWell should be false when Marinelli");
        Require(!wellVm.SourceInWell, "SourceInWell must be false when Marinelli");

        // 10e. Switching geometry to Cylinder Vial
        wellVm.SelectedSourceGeometryIndex = 1; // Cylinder vial
        Require(wellVm.IsVial, "IsVial should be true");
        Require(wellVm.CanBeInWell, "CanBeInWell should be true for vial on well detector");
        wellVm.SourceInWell = true;

        // 10f. Vial exceeding well opening detection & warning note
        wellVm.WellRadiusMm = 8.5; // opening diameter = 17.0 mm
        wellVm.VialDiameterMm = 24.0; // outer radius = 12.0 mm (12.0 >= 8.5)
        Require(wellVm.IsVialExceedingWell, "IsVialExceedingWell must be true when VialOuterRadiusMm >= WellRadiusMm");
        Require(wellVm.VialWellWarningNote.Contains("24 mm") && wellVm.VialWellWarningNote.Contains("17 mm"),
            $"Warning note must contain diameters, got: {wellVm.VialWellWarningNote}");

        // Fit vial inside well
        wellVm.VialDiameterMm = 15.0; // outer radius = 7.5 mm (< 8.5 mm)
        Require(!wellVm.IsVialExceedingWell, "IsVialExceedingWell must be false when VialOuterRadiusMm < WellRadiusMm");

        // Transactional commit and rollback preserves well properties
        var wellWorking = wellVm.CreateConfigurationWorkingCopy();
        wellWorking.VialDiameterMm = 22.0;
        Require(wellWorking.IsVialExceedingWell, "Working copy must reflect exceeding well");
        Require(!wellVm.IsVialExceedingWell, "Live VM must remain unchanged before commit");

        wellVm.CommitConfigurationFromWorkingCopy(wellWorking);
        Require(wellVm.IsVialExceedingWell, "Live VM must reflect exceeding well after commit");

        // 11. Color Settings & Live Preview Integration
        Console.WriteLine("Test 11: ColorSettings Palette & Dialog Preview Integration...");
        var colorVm = new MainViewModel();
        Require(colorVm.ColorSettings.Preset == DisplayThemePreset.Geant4Classic, "Default preset must be Geant4Classic");
        Require(colorVm.ColorSettings.GammaTrackColorHex == "#00FF00", "Default gamma color must be classic bright green");

        // Apply High-Contrast preset
        colorVm.ColorSettings.Preset = DisplayThemePreset.HighContrastLab;
        Require(colorVm.ColorSettings.GammaTrackColorHex == "#00FF66", "HighContrastLab gamma color must be #00FF66");
        Require(colorVm.ColorSettings.BackgroundColorHex == "#000000", "HighContrastLab background color must be #000000");

        // Custom hex assignment switches preset to Custom
        colorVm.ColorSettings.GammaTrackColorHex = "#FF00AA";
        Require(colorVm.ColorSettings.Preset == DisplayThemePreset.Custom, "Preset should change to Custom when color manually assigned");
        Require(colorVm.ColorSettings.GammaTrackColor.R == 0xFF, "GammaTrackColor R byte must match #FF");

        // Reset to Defaults
        colorVm.ColorSettings.ResetToDefaults();
        Require(colorVm.ColorSettings.Preset == DisplayThemePreset.Geant4Classic, "ResetToDefaults must restore Geant4Classic");

        // Working copy isolation for colors
        var workingColorVm = colorVm.CreateConfigurationWorkingCopy();
        workingColorVm.ColorSettings.Preset = DisplayThemePreset.HighContrastLab;
        Require(colorVm.ColorSettings.Preset == DisplayThemePreset.Geant4Classic, "Live VM colors must remain isolated from working copy");
        colorVm.CommitConfigurationFromWorkingCopy(workingColorVm);
        Require(colorVm.ColorSettings.Preset == DisplayThemePreset.HighContrastLab, "Live VM must reflect committed color settings");
        colorVm.ColorSettings.Preset = DisplayThemePreset.Geant4Classic;
        Require(colorVm.ColorSettings.GammaTrackColorHex == "#00FF00", "Geant4Classic gamma must be green (neutral charge 0)");
        Require(colorVm.ColorSettings.ElectronTrackColorHex == "#FF0000", "Geant4Classic electron must be red (negative charge -1)");
        Require(colorVm.ColorSettings.PositronTrackColorHex == "#0000FF", "Geant4Classic positron must be blue (positive charge +1)");
        Require(colorVm.ColorSettings.BackgroundColorHex == "#000000", "Geant4Classic background must be black");

        // Verify newly added aesthetic presets
        colorVm.ColorSettings.Preset = DisplayThemePreset.SynthwaveNeon;
        Require(colorVm.ColorSettings.BackgroundColorHex == "#0A0718", "SynthwaveNeon background must be #0A0718");
        Require(colorVm.ColorSettings.HitMarkerColorHex == "#FFFFFF", "SynthwaveNeon hit spark must be #FFFFFF");

        colorVm.ColorSettings.Preset = DisplayThemePreset.TechnicalBlueprint;
        Require(colorVm.ColorSettings.BackgroundColorHex == "#0B192C", "TechnicalBlueprint background must be #0B192C");
        Require(colorVm.ColorSettings.CrystalColorHex == "#38BDF8", "TechnicalBlueprint crystal must be ice cyan");

        colorVm.ColorSettings.Preset = DisplayThemePreset.DarkObsidian;
        Require(colorVm.ColorSettings.BackgroundColorHex == "#121113", "DarkObsidian background must be #121113");
        Require(colorVm.ColorSettings.AvailablePresets.Count == 15, "PresetOptions must include Carbon Neutral and Instrument Panel alongside all existing themes");

        // ExperimentSetupDialog preview controls
        var setupDialog = new ExperimentSetupDialog(colorVm);
        var schematicPreview = setupDialog.FindControl<DetectorSchematicControl>("DialogSchematicPreview");
        var threeDPreview = setupDialog.FindControl<EventDisplay3DControl>("Dialog3DPreview");
        Require(schematicPreview != null, "DialogSchematicPreview must exist in dialog");
        Require(threeDPreview != null, "Dialog3DPreview must exist in dialog");
        Require(schematicPreview!.IsVisible, "2D schematic preview must be visible by default");
        Require(!threeDPreview!.IsVisible, "3D preview must be hidden by default");
        Require(threeDPreview.IsPureGeometryPreview, "3D preview in dialog must have IsPureGeometryPreview = true");

        // 12. Visual tree attachment lifecycle & removal of UseMaterialAutoCrystalColor
        Console.WriteLine("Test 12: Visual Tree Tab Switching & Auto-Crystal Removal...");
        Require(typeof(EventDisplayColorSettings).GetProperty("UseMaterialAutoCrystalColor") == null,
            "UseMaterialAutoCrystalColor must be completely removed");

        var eventDisplay3DAttach = typeof(EventDisplay3DControl).GetMethod("OnAttachedToVisualTree",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var eventDisplay3DDetach = typeof(EventDisplay3DControl).GetMethod("OnDetachedFromVisualTree",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Require(eventDisplay3DAttach?.DeclaringType == typeof(EventDisplay3DControl),
            "EventDisplay3DControl must override OnAttachedToVisualTree to restore subscriptions on tab switch");
        Require(eventDisplay3DDetach?.DeclaringType == typeof(EventDisplay3DControl),
            "EventDisplay3DControl must override OnDetachedFromVisualTree to unsubscribe on tab switch");

        var schematicAttach = typeof(DetectorSchematicControl).GetMethod("OnAttachedToVisualTree",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var schematicDetach = typeof(DetectorSchematicControl).GetMethod("OnDetachedFromVisualTree",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Require(schematicAttach?.DeclaringType == typeof(DetectorSchematicControl),
            "DetectorSchematicControl must override OnAttachedToVisualTree");
        Require(schematicDetach?.DeclaringType == typeof(DetectorSchematicControl),
            "DetectorSchematicControl must override OnDetachedFromVisualTree");

        // 13. Particle Line Thicknesses & Gradient Map Dialog
        Console.WriteLine("Test 13: Particle Line Thicknesses & ColorPickerDialog...");
        var thickVm = new MainViewModel();
        Require(Math.Abs(thickVm.ColorSettings.GammaTrackThickness - 2.0) < 0.01, "Default GammaTrackThickness must be 2.0");
        Require(Math.Abs(thickVm.ColorSettings.ElectronTrackThickness - 1.8) < 0.01, "Default ElectronTrackThickness must be 1.8");
        Require(Math.Abs(thickVm.ColorSettings.PositronTrackThickness - 1.8) < 0.01, "Default PositronTrackThickness must be 1.8");
        Require(Math.Abs(thickVm.ColorSettings.AlphaTrackThickness - 2.4) < 0.01, "Default AlphaTrackThickness must be 2.4");

        thickVm.ColorSettings.GammaTrackThickness = 4.2;
        Require(Math.Abs(thickVm.ColorSettings.GammaTrackThickness - 4.2) < 0.01, "GammaTrackThickness must update to 4.2");
        Require(thickVm.ColorSettings.Preset == DisplayThemePreset.Custom, "Preset should change to Custom when thickness modified");

        // Clamping checks
        thickVm.ColorSettings.GammaTrackThickness = 0.1;
        Require(thickVm.ColorSettings.GammaTrackThickness >= 0.5, "Thickness should clamp to minimum 0.5");
        thickVm.ColorSettings.GammaTrackThickness = 15.0;
        Require(thickVm.ColorSettings.GammaTrackThickness <= 8.0, "Thickness should clamp to maximum 8.0");

        // Working copy transaction for thicknesses
        var thickWorking = thickVm.CreateConfigurationWorkingCopy();
        thickWorking.ColorSettings.ElectronTrackThickness = 3.5;
        Require(Math.Abs(thickVm.ColorSettings.ElectronTrackThickness - 1.8) < 0.01, "Live VM thickness must remain isolated");
        thickVm.CommitConfigurationFromWorkingCopy(thickWorking);
        Require(Math.Abs(thickVm.ColorSettings.ElectronTrackThickness - 3.5) < 0.01, "Live VM must reflect committed thickness");

        // ColorPickerDialog instantiation and live callback
        string liveReportedHex = "";
        var pickerDialog = new ColorPickerDialog("Gamma Test", "#22C55E", hex => liveReportedHex = hex);
        Require(pickerDialog.ResultHex == "#22C55E", "Dialog ResultHex must initialize to initialHex");

        // 14. Test 3D Perspective vs. Orthographic Toggle and Light Theme Adaptation
        Console.WriteLine("Test 14: 3D Projection Toggle and Light Theme Adaptation...");
        var display3D = new EventDisplay3DControl();
        Require(!display3D.IsOrthographic, "IsOrthographic must default to false (Perspective mode)");
        display3D.ToggleProjection();
        Require(display3D.IsOrthographic, "IsOrthographic must be true after ToggleProjection()");
        display3D.ToggleProjection();
        Require(!display3D.IsOrthographic, "IsOrthographic must be false after toggling again");

        var schematic2D = new DetectorSchematicControl();
        schematic2D.ResetView();

        var lightTheme = new EventDisplayColorSettings();
        lightTheme.ApplyPreset(DisplayThemePreset.LightPublication);
        Require(lightTheme.BackgroundColorHex == "#F8FAFC", "LightPublication background must be #F8FAFC");
        var bg = lightTheme.BackgroundColor;
        double lum = (bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114);
        Require(lum > 130, $"LightPublication luminance must be > 130 for light mode detection, got {lum:F1}");

        ViewportRegression.Run();
        FoilSourceRegression.Run();
        SchematicMicroZoomRegression.Run();
        DarkThemeRegression.Run();
        ViewportHudLayoutRegression.Run();
        SpectrumThemeRegression.Run();
        CoaxialSourceRegression.Run();
        EfficiencyReportingRegression.Run();
        EnvironmentZoomAndSettingsRegression.Run();
        SetupTemplateUiRegression.Run();
        CustomObjectViewportRegression.Run();
        CustomObjectUiAndE2ERegression.RunAsync().GetAwaiter().GetResult();

        // 15. Test PhysicsTab CorrelatedGamma toggle, working-copy isolation, Reset, Save/Cancel, and IPC serialization
        Console.WriteLine("Test 15: PhysicsTab CorrelatedGamma toggle & transaction...");
        {
            var corrLiveVm = new MainViewModel();
            Require(corrLiveVm.CorrelatedGamma && corrLiveVm.Physics.CorrelatedGamma, "CorrelatedGamma must default to true");

            var corrDialog = new ExperimentSetupDialog(corrLiveVm, SetupSection.Physics);
            var corrCheck = corrDialog.FindControl<CheckBox>("CorrelatedGammaCheckBox");
            Require(corrCheck != null, "CorrelatedGammaCheckBox control must exist in PhysicsTab");
            Require(corrCheck!.IsChecked == true, "CorrelatedGammaCheckBox must initialize checked");

            corrCheck.IsChecked = false;
            Require(!corrDialog.WorkingViewModel.CorrelatedGamma && !corrDialog.WorkingViewModel.Physics.CorrelatedGamma,
                "Unchecking CorrelatedGammaCheckBox must update working PhysicsConfiguration");
            Require(corrDialog.WorkingViewModel.Physics.IsExperimental,
                "Disabling CorrelatedGamma must mark working PhysicsConfiguration experimental");
            Require(corrLiveVm.CorrelatedGamma && corrLiveVm.Physics.CorrelatedGamma,
                "Editing CorrelatedGamma in dialog must not mutate live VM before Save");
            Require(corrDialog.WorkingViewModel.CreateConfigurationSnapshot().HasSpectrumAffectingChanges(corrLiveVm.CreateConfigurationSnapshot()),
                "CorrelatedGamma edit must invalidate spectrum compatibility");

            var onResetPhysics = typeof(ExperimentSetupDialog).GetMethod("OnResetPhysicsClicked", BindingFlags.NonPublic | BindingFlags.Instance)!;
            onResetPhysics.Invoke(corrDialog, new object?[] { null, null });
            Require(corrCheck.IsChecked == true && corrDialog.WorkingViewModel.CorrelatedGamma,
                "Reset to Defaults button must restore CorrelatedGamma=true");

            corrCheck.IsChecked = false;
            corrDialog.Close();
            Require(corrLiveVm.CorrelatedGamma, "Closing dialog (Cancel) must keep live CorrelatedGamma=true");

            var saveDialog = new ExperimentSetupDialog(corrLiveVm, SetupSection.Physics);
            var saveCheck = saveDialog.FindControl<CheckBox>("CorrelatedGammaCheckBox")!;
            saveCheck.IsChecked = false;
            corrLiveVm.CommitConfigurationFromWorkingCopy(saveDialog.WorkingViewModel);
            saveDialog.Close();
            Require(!corrLiveVm.CorrelatedGamma && !corrLiveVm.CreateSimulationConfig().Physics.CorrelatedGamma,
                "Saving dialog must commit CorrelatedGamma=false to live VM and SimulationConfig");

            var snapJson = System.Text.Json.JsonSerializer.Serialize(corrLiveVm.CreateConfigurationSnapshot());
            var roundTripped = System.Text.Json.JsonSerializer.Deserialize<ExperimentSetupSnapshot>(snapJson)!;
            Require(!roundTripped.Physics.CorrelatedGamma, "ExperimentSetupSnapshot JSON round trip must preserve CorrelatedGamma=false");
            var restoredVm = new MainViewModel();
            restoredVm.ApplyConfigurationSnapshot(roundTripped);
            Require(!restoredVm.CorrelatedGamma, "ApplyConfigurationSnapshot must restore CorrelatedGamma=false");
        }

        // 16. Test OpticalWindowMaterial UI ComboBox, HasGeometryChanges parity, transaction commit/cancel, and Snapshot round-trip
        Console.WriteLine("Test 16: OpticalWindowMaterial dialog binding & transaction parity...");
        {
            var optLiveVm = new MainViewModel();
            optLiveVm.SelectedDetectorPresetId = "nai-3x3";
            Require(optLiveVm.OpticalWindowMaterial == "G4_Pyrex_Glass", "nai-3x3 must initialize with G4_Pyrex_Glass");

            var optDialog = new ExperimentSetupDialog(optLiveVm, SetupSection.Detector);
            var optCombo = optDialog.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(c => Equals(c.Tag, "SelectedOpticalWindowMaterialItem"));
            Require(optCombo != null, "ExperimentSetupDialog Detector tab must expose SelectedOpticalWindowMaterialItem ComboBox");
            Require(optDialog.WorkingViewModel.SelectedOpticalWindowMaterialItem?.Id == "G4_Pyrex_Glass", "Working SelectedOpticalWindowMaterialItem should default to G4_Pyrex_Glass");

            var quartzOption = optDialog.WorkingViewModel.AvailableOpticalWindowMaterialOptions.First(o => !o.IsHeader && o.Id == "G4_SILICON_DIOXIDE");
            optCombo!.SelectedItem = quartzOption;
            Require(optDialog.WorkingViewModel.OpticalWindowMaterial == "G4_SILICON_DIOXIDE", "Selecting ComboBox option must update working OpticalWindowMaterial");
            Require(optDialog.WorkingViewModel.SelectedOpticalWindowMaterialItem?.Id == "G4_SILICON_DIOXIDE", "SelectedOpticalWindowMaterialItem must reflect G4_SILICON_DIOXIDE");
            Require(optLiveVm.OpticalWindowMaterial == "G4_Pyrex_Glass", "Editing OpticalWindowMaterial in dialog must not mutate live VM before Save");
            var liveSnap = optLiveVm.CreateConfigurationSnapshot();
            var workSnap = optDialog.WorkingViewModel.CreateConfigurationSnapshot();
            Require(workSnap.HasGeometryChanges(liveSnap), "Changing OpticalWindowMaterial must set HasGeometryChanges=true");
            Require(workSnap.HasSpectrumAffectingChanges(liveSnap), "Changing OpticalWindowMaterial must invalidate spectrum compatibility");

            optDialog.Close();
            Require(optLiveVm.OpticalWindowMaterial == "G4_Pyrex_Glass", "Cancelling dialog must leave live OpticalWindowMaterial unchanged");

            var saveOptDialog = new ExperimentSetupDialog(optLiveVm, SetupSection.Detector);
            saveOptDialog.WorkingViewModel.OpticalWindowMaterial = "G4_PLEXIGLASS";
            optLiveVm.CommitConfigurationFromWorkingCopy(saveOptDialog.WorkingViewModel);
            saveOptDialog.Close();
            Require(optLiveVm.OpticalWindowMaterial == "G4_PLEXIGLASS" && optLiveVm.CreateSimulationConfig().Scintillator.OpticalWindowMaterial == "G4_PLEXIGLASS",
                "Committing dialog must propagate OpticalWindowMaterial to live VM and SimulationConfig");
        }

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("All ExperimentSetupTransactionalRegression tests passed successfully!");
        Console.ResetColor();
    }
}
