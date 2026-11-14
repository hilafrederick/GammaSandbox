using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class SetupTemplateUiRegression
{
    internal static void Run()
    {
        Console.WriteLine("Running SetupTemplateUiRegression...");
        CheckTemplateApplyPreviewValidationAndCancelVsSave();
        CheckConflictResolutionAndInvalidApplyNoMutation();
        CheckHeaderLibraryScopeFilteringCrudAndEditLock();
        CheckMainWindowFileMenuAndPickerHelpers();
        Console.WriteLine("SetupTemplateUiRegression passed.");
    }

    private static void CheckTemplateApplyPreviewValidationAndCancelVsSave()
    {
        var liveVm = new MainViewModel();
        liveVm.SelectedEnvironmentPresetIndex = 0; // bare air
        double initialRadiusMm = liveVm.DetectorRadiusMm;
        double initialActivityKBq = liveVm.ActivityKBq;
        int initialEnvIndex = liveVm.SelectedEnvironmentPresetIndex;

        // Build a valid FullSetup template that changes detector, source, environment, and bundles a custom material.
        var donorVm = new MainViewModel();
        var customWindowMat = new CustomMaterialDefinition
        {
            Id = "MAT_STAGE2_CF",
            Name = "Stage2 Carbon Fiber",
            Category = "Structural",
            DensityGcm3 = 1.60
        };
        customWindowMat.Elements.Add(new MaterialElementFraction { ElementSymbol = "C", MassFractionPercent = 90.0 });
        customWindowMat.Elements.Add(new MaterialElementFraction { ElementSymbol = "H", MassFractionPercent = 10.0 });
        donorVm.CustomMaterials.Add(customWindowMat);

        donorVm.DetectorRadiusMm = 44.0;
        donorVm.DetectorLengthMm = 88.0;
        donorVm.WindowMaterial = "MAT_STAGE2_CF";
        donorVm.ActivityKBq = 123.5;
        donorVm.StandoffDistanceMm = 35.0;
        donorVm.SelectedEnvironmentPresetIndex = 1; // Lead Shield Castle
        donorVm.EnvironmentCavityHeightMm = 280.0;
        donorVm.EnvironmentLeadThicknessMm = 90.0;

        SetupTemplateDocument template = donorVm.ExportSetupTemplate(
            SetupTemplateScope.FullSetup,
            "Stage2 Shielded Bench",
            "Full setup verification template");

        // 1. Apply in ExperimentSetupDialog -> verify preview controls, GeometryChanged, MaterialLibrary, ValidationStatus -> Cancel restores cleanly.
        var cancelDialog = new ExperimentSetupDialog(liveVm, SetupSection.Detector);
        VerifyExpectedTemplateControlsPresent(cancelDialog);

        var schematic2D = cancelDialog.FindControl<DetectorSchematicControl>("DialogSchematicPreview");
        var display3D = cancelDialog.FindControl<EventDisplay3DControl>("Dialog3DPreview");
        var saveBtn = cancelDialog.FindControl<Button>("SaveButton");
        var saveDetectorBtn = cancelDialog.FindControl<Button>("SaveDetectorButton");
        var validationStatus = cancelDialog.FindControl<TextBlock>("ValidationStatus");

        Require(schematic2D != null && display3D != null && saveBtn != null && saveDetectorBtn != null && validationStatus != null,
            "ExperimentSetupDialog missing expected preview/validation/detector controls");

        int workingGeometryChangedCount = 0;
        cancelDialog.WorkingViewModel.GeometryChanged += () => workingGeometryChangedCount++;

        RenderControl(schematic2D!, new Size(440, 440));
        RenderControl(display3D!, new Size(440, 440));

        var applyResult = cancelDialog.ApplyTemplateToWorkingCopy(template);
        Require(applyResult.Succeeded, $"Applying valid template in dialog must succeed: {applyResult.ErrorMessage}");
        Require(workingGeometryChangedCount >= 1,
            "Applying geometry-changing template in ExperimentSetupDialog must raise WorkingViewModel.GeometryChanged");
        Require(string.Equals(template.Detector?.WindowMaterial, "MAT_STAGE2_CF", StringComparison.OrdinalIgnoreCase),
            $"Exported template WindowMaterial mismatch: '{template.Detector?.WindowMaterial}'");
        Require(string.Equals(cancelDialog.WorkingViewModel.WindowMaterial, "MAT_STAGE2_CF", StringComparison.OrdinalIgnoreCase),
            $"cancelDialog WorkingViewModel WindowMaterial mismatch after apply: '{cancelDialog.WorkingViewModel.WindowMaterial}'");
        Require(Math.Abs(cancelDialog.WorkingViewModel.DetectorRadiusMm - 44.0) < 1e-4,
            "WorkingViewModel.DetectorRadiusMm must reflect applied template");
        Require(Math.Abs(cancelDialog.WorkingViewModel.ActivityKBq - 123.5) < 1e-4,
            "WorkingViewModel.ActivityKBq must reflect applied template");
        Require(Math.Abs(cancelDialog.WorkingViewModel.EnvironmentCavityHeightMm - 280.0) < 1e-4,
            "WorkingViewModel.EnvironmentCavityHeightMm must reflect applied template");
        Require(cancelDialog.WorkingViewModel.CustomMaterials.Any(m => m.Id == "MAT_STAGE2_CF"),
            "WorkingViewModel.CustomMaterials must contain imported MAT_STAGE2_CF");
        Require(cancelDialog.WorkingViewModel.FilteredMaterialLibrary.Any(e => !e.IsHeader && e.Id == "MAT_STAGE2_CF"),
            "WorkingViewModel.FilteredMaterialLibrary must refresh immediately after template apply");
        Require(saveBtn!.IsEnabled && saveDetectorBtn!.IsEnabled,
            "Valid applied template must enable Save and SaveDetectorButton after RefreshValidation()");

        // Re-render 2D and 3D previews after template application to confirm zero exceptions and live rendering readiness.
        RenderControl(schematic2D!, new Size(440, 440));
        InvokePrivateHandler(cancelDialog, "OnPreview3DModeClicked");
        RenderControl(display3D!, new Size(440, 440));
        InvokePrivateHandler(cancelDialog, "OnPreview2DModeClicked");

        // Live VM must remain untouched before Save.
        Require(Math.Abs(liveVm.DetectorRadiusMm - initialRadiusMm) < 1e-4,
            "Live DetectorRadiusMm must remain isolated while dialog is un-committed");
        Require(Math.Abs(liveVm.ActivityKBq - initialActivityKBq) < 1e-4,
            "Live ActivityKBq must remain isolated while dialog is un-committed");
        Require(liveVm.SelectedEnvironmentPresetIndex == initialEnvIndex,
            "Live SelectedEnvironmentPresetIndex must remain isolated while dialog is un-committed");
        Require(!liveVm.CustomMaterials.Any(m => m.Id == "MAT_STAGE2_CF"),
            "Live CustomMaterials must not change before commit");

        // Cancel must discard buffered template edits cleanly.
        InvokePrivateHandler(cancelDialog, "OnCancelClicked");
        Require(!cancelDialog.IsCommitted, "Canceling ExperimentSetupDialog must set IsCommitted = false");
        Require(Math.Abs(liveVm.DetectorRadiusMm - initialRadiusMm) < 1e-4,
            "Canceling ExperimentSetupDialog must preserve live DetectorRadiusMm");
        Require(Math.Abs(liveVm.ActivityKBq - initialActivityKBq) < 1e-4,
            "Canceling ExperimentSetupDialog must preserve live ActivityKBq");
        Require(liveVm.SelectedEnvironmentPresetIndex == initialEnvIndex,
            "Canceling ExperimentSetupDialog must preserve live SelectedEnvironmentPresetIndex");
        Require(!liveVm.CustomMaterials.Any(m => m.Id == "MAT_STAGE2_CF"),
            "Canceling ExperimentSetupDialog must discard template custom materials");

        // 2. Re-open, apply template, and click Save -> must commit cleanly to liveVm and raise live GeometryChanged.
        var saveDialog = new ExperimentSetupDialog(liveVm, SetupSection.Environment);
        int liveGeometryChangedCount = 0;
        liveVm.GeometryChanged += () => liveGeometryChangedCount++;

        var secondApply = saveDialog.ApplyTemplateToWorkingCopy(template);
        Require(secondApply.Succeeded, $"Applying template on reopened dialog must succeed: {secondApply.ErrorMessage}");
        Require(string.Equals(saveDialog.WorkingViewModel.WindowMaterial, "MAT_STAGE2_CF", StringComparison.OrdinalIgnoreCase),
            $"saveDialog WorkingViewModel WindowMaterial mismatch before save: '{saveDialog.WorkingViewModel.WindowMaterial}'");
        InvokePrivateHandler(saveDialog, "OnSaveClicked");

        Require(saveDialog.IsCommitted, "Saving valid template edits must set IsCommitted = true");
        Require(liveGeometryChangedCount >= 1, "Committing applied template must notify live GeometryChanged");
        Require(Math.Abs(liveVm.DetectorRadiusMm - 44.0) < 1e-4,
            "Committed live DetectorRadiusMm must match applied template");
        Require(Math.Abs(liveVm.ActivityKBq - 123.5) < 1e-4,
            "Committed live ActivityKBq must match applied template");
        Require(Math.Abs(liveVm.EnvironmentCavityHeightMm - 280.0) < 1e-4,
            "Committed live EnvironmentCavityHeightMm must match applied template");
        Require(string.Equals(liveVm.WindowMaterial, "MAT_STAGE2_CF", StringComparison.OrdinalIgnoreCase),
            $"Committed WindowMaterial must match applied template (actual='{liveVm.WindowMaterial}')");
        Require(liveVm.CustomMaterials.Any(m => m.Id == "MAT_STAGE2_CF"),
            "Committed CustomMaterials must include MAT_STAGE2_CF");

        // Legacy detector.json save/load still intact on committed VM.
        string detectorJson = liveVm.SaveDetectorConfiguration();
        var probeVm = new MainViewModel();
        probeVm.LoadDetectorConfiguration(detectorJson);
        Require(Math.Abs(probeVm.DetectorRadiusMm - 44.0) < 1e-4,
            "Legacy detector.json round-trip must continue working alongside setup templates");
    }

    private static void CheckConflictResolutionAndInvalidApplyNoMutation()
    {
        var liveVm = new MainViewModel();
        var workspaceShared = new CustomMaterialDefinition
        {
            Id = "MAT_SHARED_S2",
            Name = "Workspace Epoxy",
            Category = "Plastic",
            DensityGcm3 = 1.25
        };
        workspaceShared.Elements.Add(new MaterialElementFraction { ElementSymbol = "C", MassFractionPercent = 70.0 });
        workspaceShared.Elements.Add(new MaterialElementFraction { ElementSymbol = "H", MassFractionPercent = 30.0 });
        liveVm.CustomMaterials.Add(workspaceShared);

        var donorVm = new MainViewModel();
        var templateShared = new CustomMaterialDefinition
        {
            Id = "MAT_SHARED_S2",
            Name = "Dense Template Epoxy",
            Category = "Plastic",
            DensityGcm3 = 3.40
        };
        templateShared.Elements.Add(new MaterialElementFraction { ElementSymbol = "C", MassFractionPercent = 50.0 });
        templateShared.Elements.Add(new MaterialElementFraction { ElementSymbol = "Pb", MassFractionPercent = 50.0 });
        donorVm.CustomMaterials.Add(templateShared);
        donorVm.WindowMaterial = "MAT_SHARED_S2";
        donorVm.DetectorRadiusMm = 36.5;

        SetupTemplateDocument conflictingFull = donorVm.ExportSetupTemplate(
            SetupTemplateScope.FullSetup,
            "Conflicting Full Template");

        var dialog = new ExperimentSetupDialog(liveVm, SetupSection.Detector);

        // Default Abort on MergeWithWorkspace leaves working copy untouched.
        double beforeRadius = dialog.WorkingViewModel.DetectorRadiusMm;
        var abortRes = dialog.ApplyTemplateToWorkingCopy(conflictingFull, new SetupTemplateApplyOptions
        {
            MaterialMergeMode = TemplateMaterialMergeMode.MergeWithWorkspace
        });
        Require(!abortRes.Succeeded && abortRes.AbortedDueToMaterialConflicts,
            "Conflicting template with Abort must abort cleanly");
        Require(Math.Abs(dialog.WorkingViewModel.DetectorRadiusMm - beforeRadius) < 1e-4,
            "Aborted conflict must not mutate WorkingViewModel");

        // Scoped component template (Detector) also defaults to MergeWithWorkspace + Abort on conflict.
        SetupTemplateDocument conflictingScopedDetector = donorVm.ExportSetupTemplate(
            SetupTemplateScope.Detector,
            "Conflicting Detector Template");
        var scopedAbortRes = dialog.ApplyTemplateToWorkingCopy(conflictingScopedDetector);
        Require(!scopedAbortRes.Succeeded && scopedAbortRes.AbortedDueToMaterialConflicts,
            "Scoped Detector template with conflicting material must default to Abort cleanly");
        Require(Math.Abs(dialog.WorkingViewModel.DetectorRadiusMm - beforeRadius) < 1e-4,
            "Scoped aborted conflict must not mutate WorkingViewModel");

        // Conflict resolution ImportAsCopy + MergeWithWorkspace keeps original MAT_SHARED_S2 and adds a remapped copy.
        var importCopyRes = dialog.ApplyTemplateToWorkingCopy(conflictingFull, new SetupTemplateApplyOptions
        {
            ConflictResolution = MaterialConflictResolution.ImportAsCopy,
            MaterialMergeMode = TemplateMaterialMergeMode.MergeWithWorkspace
        });
        Require(importCopyRes.Succeeded, $"ImportAsCopy conflict resolution must succeed: {importCopyRes.ErrorMessage}");
        Require(importCopyRes.RemappedMaterialIds.TryGetValue("MAT_SHARED_S2", out string? copiedId) &&
                !string.Equals(copiedId, "MAT_SHARED_S2", StringComparison.OrdinalIgnoreCase),
            "ImportAsCopy must assign a distinct material ID");
        Require(Math.Abs(dialog.WorkingViewModel.CustomMaterials.Single(m => m.Id == "MAT_SHARED_S2").DensityGcm3 - 1.25) < 1e-4,
            "Existing workspace MAT_SHARED_S2 density must remain preserved");
        Require(Math.Abs(dialog.WorkingViewModel.CustomMaterials.Single(m => m.Id == copiedId).DensityGcm3 - 3.40) < 1e-4,
            "Copied custom material must preserve template density");
        Require(string.Equals(dialog.WorkingViewModel.WindowMaterial, copiedId, StringComparison.OrdinalIgnoreCase),
            "Imported WindowMaterial reference must rewrite to copied material ID");

        // Invalid template that violates cross-section geometry constraints must fail validation and never mutate WorkingViewModel.
        var invalidDoc = conflictingFull.Clone();
        invalidDoc.Detector!.DetectorRadiusMm = -5.0;
        double radiusBeforeInvalid = dialog.WorkingViewModel.DetectorRadiusMm;
        var invalidRes = dialog.ApplyTemplateToWorkingCopy(invalidDoc, new SetupTemplateApplyOptions
        {
            ConflictResolution = MaterialConflictResolution.KeepExisting,
            MaterialMergeMode = TemplateMaterialMergeMode.MergeWithWorkspace
        });
        Require(!invalidRes.Succeeded, "Negative detector radius template must be rejected");
        Require(Math.Abs(dialog.WorkingViewModel.DetectorRadiusMm - radiusBeforeInvalid) < 1e-4,
            "Failed invalid template apply must leave WorkingViewModel unmutated");

        dialog.Close();
    }

    private static void CheckHeaderLibraryScopeFilteringCrudAndEditLock()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"GammaSandbox_Stage2_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var liveVm = new MainViewModel();
            var dialog = new ExperimentSetupDialog(liveVm, SetupSection.Source)
            {
                TemplatesDirectoryOverride = tempDir
            };
            dialog.RefreshUserTemplates();

            var (fullDoc, _) = dialog.SaveCurrentWorkingTemplateToLibrary(SetupTemplateScope.FullSetup, "Master Full", "All sections");
            var (sourceDoc, _) = dialog.SaveCurrentWorkingTemplateToLibrary(SetupTemplateScope.Source, "Cs Source Only", "Source parameters");
            dialog.WorkingViewModel.DetectorRadiusMm = 41.0;
            var (detectorDoc, _) = dialog.SaveCurrentWorkingTemplateToLibrary(SetupTemplateScope.Detector, "Wide NaI", "Detector geometry");
            dialog.SelectedSection = SetupSection.Environment;
            dialog.WorkingViewModel.SelectedEnvironmentPresetIndex = 1;
            var (envDoc, _) = dialog.SaveCurrentWorkingTemplateToLibrary(SetupTemplateScope.Environment, "Lead Castle", "Shield config");

            // Source tab lists only Full + Source.
            dialog.SelectedSection = SetupSection.Source;
            var sourceVisible = dialog.RefreshUserTemplates();
            Require(sourceVisible.Select(t => t.Id).OrderBy(x => x).SequenceEqual(new[] { fullDoc.Id, sourceDoc.Id }.OrderBy(x => x)),
                "Source tab User Templates dropdown must list only FullSetup + Source templates");

            // Detector tab lists only Full + Detector.
            dialog.SelectedSection = SetupSection.Detector;
            var detectorVisible = dialog.RefreshUserTemplates();
            Require(detectorVisible.Select(t => t.Id).OrderBy(x => x).SequenceEqual(new[] { detectorDoc.Id, fullDoc.Id }.OrderBy(x => x)),
                "Detector tab User Templates dropdown must list only FullSetup + Detector templates");

            // Environment tab lists only Full + Environment.
            dialog.SelectedSection = SetupSection.Environment;
            var envVisible = dialog.RefreshUserTemplates();
            Require(envVisible.Select(t => t.Id).OrderBy(x => x).SequenceEqual(new[] { envDoc.Id, fullDoc.Id }.OrderBy(x => x)),
                "Environment tab User Templates dropdown must list only FullSetup + Environment templates");

            // Rename Detector template and verify dropdown & disk metadata update.
            dialog.SelectedSection = SetupSection.Detector;
            var renamed = dialog.RenameLibraryTemplate(detectorDoc.Id, "Wide NaI v2", "Renamed description");
            Require(renamed.Name == "Wide NaI v2" && renamed.Description == "Renamed description",
                "RenameLibraryTemplate must update name and description");
            Require(dialog.RefreshUserTemplates().Any(t => t.Id == detectorDoc.Id && t.Name == "Wide NaI v2"),
                "Renamed template must appear in RefreshUserTemplates");

            // Delete Detector template and verify removal.
            bool deleted = dialog.DeleteLibraryTemplate(detectorDoc.Id);
            Require(deleted, "DeleteLibraryTemplate must remove saved Detector template");
            Require(!dialog.RefreshUserTemplates().Any(t => t.Id == detectorDoc.Id),
                "Deleted template must no longer appear in RefreshUserTemplates");

            // Verify CanEditParameters == false disables template actions and rejects applies.
            var applyBtn = dialog.FindControl<Button>("ApplyUserTemplateButton")!;
            var saveTplBtn = dialog.FindControl<Button>("SaveUserTemplateButton")!;
            var renameBtn = dialog.FindControl<Button>("RenameUserTemplateButton")!;
            var deleteBtn = dialog.FindControl<Button>("DeleteUserTemplateButton")!;
            var userTemplatesBar = dialog.FindControl<Border>("UserTemplatesBar")!;

            Require(userTemplatesBar.IsEnabled && saveTplBtn.IsEnabled && applyBtn.IsEnabled && renameBtn.IsEnabled && deleteBtn.IsEnabled,
                "Header User Templates controls must be enabled when idle with a selected template");

            liveVm.IsRunning = true;
            Require(!dialog.WorkingViewModel.CanEditParameters,
                "WorkingViewModel.CanEditParameters must mirror liveVm.IsRunning == true");
            Require(!userTemplatesBar.IsEnabled && !saveTplBtn.IsEnabled && !applyBtn.IsEnabled && !renameBtn.IsEnabled && !deleteBtn.IsEnabled,
                "Header User Templates controls must disable while simulation is running");

            double beforeLockedRadius = dialog.WorkingViewModel.DetectorRadiusMm;
            var fullFromLib = new SetupTemplateService().LoadFromLibrary(fullDoc.Id, tempDir);
            var blockedDialogApply = dialog.ApplyTemplateToWorkingCopy(fullFromLib);
            var blockedLiveApply = liveVm.ApplySetupTemplate(fullFromLib);
            Require(!blockedDialogApply.Succeeded && !blockedLiveApply.Succeeded,
                "Both ExperimentSetupDialog and MainViewModel must refuse template application while running");
            Require(Math.Abs(dialog.WorkingViewModel.DetectorRadiusMm - beforeLockedRadius) < 1e-4,
                "Blocked template apply while running must not mutate WorkingViewModel");

            liveVm.IsRunning = false;
            Require(dialog.WorkingViewModel.CanEditParameters && userTemplatesBar.IsEnabled && saveTplBtn.IsEnabled,
                "Header User Templates controls must re-enable after simulation stops");

            dialog.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void CheckMainWindowFileMenuAndPickerHelpers()
    {
        var window = new GammaSandbox.MainWindow();
        var vm = window.DataContext as MainViewModel;
        if (vm == null) throw new Exception("MainWindow.DataContext must be MainViewModel");

        var saveMenuItem = window.FindControl<MenuItem>("SaveSetupTemplateMenuItem");
        var loadMenuItem = window.FindControl<MenuItem>("LoadSetupTemplateMenuItem");
        if (saveMenuItem == null || !string.Equals(saveMenuItem.Header?.ToString(), "Save Setup Template…", StringComparison.Ordinal))
            throw new Exception("MainWindow File menu must contain 'Save Setup Template…'");
        if (loadMenuItem == null || !string.Equals(loadMenuItem.Header?.ToString(), "Load Setup Template…", StringComparison.Ordinal))
            throw new Exception("MainWindow File menu must contain 'Load Setup Template…'");

        Require(saveMenuItem.IsEnabled && loadMenuItem.IsEnabled,
            "File template menu items must be enabled when idle");

        vm.IsRunning = true;
        Require(saveMenuItem.IsEnabled, "Saving setup template read-only export may remain enabled while running");
        Require(!loadMenuItem.IsEnabled, "Loading setup template must disable while simulation is running (CanEditParameters)");
        vm.IsRunning = false;
        Require(loadMenuItem.IsEnabled, "Loading setup template must re-enable after simulation stops");

        var saveOptions = TemplatePromptDialogs.BuildSaveTemplatePickerOptions("Save", "My NaI / Shield:Setup");
        var openOptions = TemplatePromptDialogs.BuildOpenTemplatePickerOptions("Load");
        Require(saveOptions.DefaultExtension == "gsx.json" &&
                (saveOptions.SuggestedFileName?.EndsWith(".gsx.json", StringComparison.OrdinalIgnoreCase) ?? false),
            $"Unexpected suggested template filename: '{saveOptions.SuggestedFileName}'");
        Require(TemplatePromptDialogs.SetupTemplateFileType.Patterns!.SequenceEqual(new[] { "*.gsx.json", "*.json" }),
            "Template file picker filter must include *.gsx.json and *.json");
        Require(!openOptions.AllowMultiple && openOptions.FileTypeFilter!.Count >= 2,
            "Open template picker must restrict to single selection and include template filter");
    }

    private static void VerifyExpectedTemplateControlsPresent(ExperimentSetupDialog dialog)
    {
        string[] buttonNames =
        {
            "ApplyUserTemplateButton",
            "SaveUserTemplateButton",
            "RenameUserTemplateButton",
            "DeleteUserTemplateButton",
            "SaveSourceTemplateButton",
            "LoadSourceTemplateButton",
            "SaveDetectorButton",
            "LoadDetectorButton",
            "SaveDetectorTemplateButton",
            "LoadDetectorTemplateButton",
            "SaveEnvironmentTemplateButton",
            "LoadEnvironmentTemplateButton"
        };

        foreach (string name in buttonNames)
        {
            Require(dialog.FindControl<Button>(name) != null, $"Expected button '{name}' in ExperimentSetupDialog");
        }

        Require(dialog.FindControl<ComboBox>("UserTemplatesComboBox") != null,
            "Expected UserTemplatesComboBox in ExperimentSetupDialog header");
    }

    private static void RenderControl(Control control, Size size)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var target = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        target.Render(control);
    }

    private static void InvokePrivateHandler(ExperimentSetupDialog dialog, string methodName)
    {
        typeof(ExperimentSetupDialog)
            .GetMethod(methodName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(dialog, new object?[] { dialog, new RoutedEventArgs() });
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
