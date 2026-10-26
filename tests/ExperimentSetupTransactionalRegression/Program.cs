using System;
using System.Linq;
using System.Reflection;
using Avalonia;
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

        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();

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
        dialog2.WorkingViewModel.DetectorRadiusMm = 88.8;
        var onSaveMethod = typeof(ExperimentSetupDialog).GetMethod("OnSaveClicked", BindingFlags.NonPublic | BindingFlags.Instance)!;
        onSaveMethod.Invoke(dialog2, new object?[] { null, null });
        Require(dialog2.IsCommitted, "Dialog IsCommitted must be true after Save");
        Require(Math.Abs(liveVm.DetectorRadiusMm - 88.8) < 1e-4, "liveVm must be committed to 88.8 after dialog Save");

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("All ExperimentSetupTransactionalRegression tests passed successfully!");
        Console.ResetColor();
    }
}
