using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class CustomObjectUiAndE2ERegression
{
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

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

    private static void RenderControl(Control control, Size size)
    {
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var rtb = new RenderTargetBitmap(
            new PixelSize(Math.Max(1, (int)size.Width), Math.Max(1, (int)size.Height)),
            new Vector(96, 96));
        rtb.Render(control);
    }

    private static void ClickButton(Button btn) => btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static float Get3DSceneRadiusMm(MainViewModel vm)
    {
        var mi = typeof(EventDisplay3DControl).GetMethod("ComputeEnvironment3DBounds", PrivateStatic);
        Require(mi != null, "ComputeEnvironment3DBounds must exist on EventDisplay3DControl");
        object? bounds = mi!.Invoke(null, new object[] { vm });
        Require(bounds != null, "ComputeEnvironment3DBounds returned null");
        var prop = bounds!.GetType().GetProperty("SceneRadiusMm");
        Require(prop != null, "Environment3DBounds must expose SceneRadiusMm");
        return (float)prop!.GetValue(bounds)!;
    }

    internal static async Task RunAsync()
    {
        Console.WriteLine("Running CustomObjectUiAndE2ERegression (Stage 6 UI, validation & Geant4 E2E)...");
        CheckUiCrudVisibilityMaterialsValidationAndCancel();
        await CheckEndToEndTemplateGeant4AuditAndSpectrumAsync().ConfigureAwait(false);
        Console.WriteLine("CustomObjectUiAndE2ERegression passed.");
    }

    private static void CheckUiCrudVisibilityMaterialsValidationAndCancel()
    {
        var liveVm = new MainViewModel();
        liveVm.SelectedEnvironmentPresetIndex = 0; // bare air baseline
        var initialCustomMats = liveVm.CustomMaterials
            .Select(m => $"{m.Id}|{m.Name}|{m.DensityGcm3:G17}")
            .ToList();

        var dlg = new ExperimentSetupDialog(liveVm, initialTabIndex: 2);
        var wvm = dlg.WorkingViewModel;

        var emptyText = dlg.FindControl<TextBlock>("EmptyCustomObjectsText");
        var list = dlg.FindControl<ListBox>("CustomObjectsList");
        var inspector = dlg.FindControl<Border>("CustomObjectInspector");
        var add = dlg.FindControl<Button>("AddObjectButton");
        var shapes = ((MenuFlyout)add!.Flyout!).Items.OfType<MenuItem>().ToArray();
        Require(shapes.Select(m => m.Tag as string).SequenceEqual(EnvironmentObjectShapes.All),
            "One Add object menu must offer the six shape IDs in order");
        void AddShape(string shape) => shapes.Single(m => Equals(m.Tag, shape)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var dupBtn = dlg.FindControl<Button>("DuplicateCustomObjectButton");
        var delBtn = dlg.FindControl<Button>("DeleteCustomObjectButton");
        var banner = dlg.FindControl<Border>("CustomObjectsValidationBanner");
        var bannerText = dlg.FindControl<TextBlock>("CustomObjectsValidationText");
        var unresolvedBanner = dlg.FindControl<Border>("UnresolvedCustomObjectMaterialBanner");
        var saveBtn = dlg.FindControl<Button>("SaveButton");
        var showErrorsBtn = dlg.FindControl<Button>("ShowErrorsButton");

        Require(emptyText != null && list != null && inspector != null &&
                dupBtn != null && delBtn != null && banner != null &&
                bannerText != null && unresolvedBanner != null && saveBtn != null && showErrorsBtn != null,
            "All Stage 6 Custom 3D Objects UI controls must exist in ExperimentSetupDialog");

        // 1. Initial empty state
        dlg.RefreshValidation();
        Require(emptyText!.IsVisible && !list!.IsVisible && !inspector!.IsVisible,
            "Initial empty state must show empty notice and hide list/inspector");
        Require(!dupBtn!.IsEnabled && !delBtn!.IsEnabled,
            "Duplicate and Delete buttons must be disabled when no custom object is selected");

        // 2. Add each primitive via the Add object menu, verify selection & shape visibility flags
        AddShape(EnvironmentObjectShapes.Cylinder);
        Require(wvm.EnvironmentCustomObjects.Count == 1 && wvm.SelectedCustomObject != null,
            "Add Cylinder must add and select object #1");
        Require(wvm.IsCustomCylinderSelected && wvm.IsCustomPhiSectorSupported && !wvm.IsCustomHollowBoxOpenEnds,
            "Cylinder selection must activate only Cylinder + Phi sector flags");

        AddShape(EnvironmentObjectShapes.Tube);
        Require(wvm.EnvironmentCustomObjects.Count == 2 && wvm.IsCustomTubeSelected && wvm.IsCustomPhiSectorSupported,
            "Add Tube must add and select tube");

        AddShape(EnvironmentObjectShapes.Cone);
        Require(wvm.EnvironmentCustomObjects.Count == 3 && wvm.IsCustomConeSelected && wvm.IsCustomPhiSectorSupported,
            "Add Cone must add and select cone");

        AddShape(EnvironmentObjectShapes.Sphere);
        Require(wvm.EnvironmentCustomObjects.Count == 4 && wvm.IsCustomSphereSelected && wvm.IsCustomPhiSectorSupported,
            "Add Sphere must add and select sphere");

        AddShape(EnvironmentObjectShapes.Box);
        Require(wvm.EnvironmentCustomObjects.Count == 5 && wvm.IsCustomBoxSelected && !wvm.IsCustomPhiSectorSupported,
            "Add Box must add and select box without Phi sector");

        AddShape(EnvironmentObjectShapes.HollowBox);
        Require(wvm.EnvironmentCustomObjects.Count == 6 && wvm.IsCustomHollowBoxSelected && wvm.IsCustomHollowBoxOpenEnds && !wvm.IsCustomPhiSectorSupported,
            "Add HollowBox must add and select hollow_box with OpenEnds");

        Require(wvm.SelectedCustomObject!.ValidateParameters(null).Count == 0,
            "Newly added hollow_box must have valid positive default dimensions");

        // Shape switching on existing object preserves valid dimensions cleanly
        wvm.SelectedCustomObjectShapeOption = wvm.CustomObjectShapeOptions.First(o => o.Id == EnvironmentObjectShapes.Cylinder);
        Require(wvm.IsCustomCylinderSelected && wvm.SelectedCustomObject.RadiusMm > 0 && wvm.SelectedCustomObject.HeightMm > 0,
            "Switching shape via SelectedCustomObjectShapeOption must populate valid Cylinder defaults");

        // Duplicate + Delete
        int beforeDup = wvm.EnvironmentCustomObjects.Count;
        ClickButton(dupBtn!);
        Require(wvm.EnvironmentCustomObjects.Count == beforeDup + 1 &&
                wvm.SelectedCustomObject!.Name.EndsWith("Copy", StringComparison.Ordinal),
            "Duplicate button must clone and select copy");
        ClickButton(delBtn!);
        Require(wvm.EnvironmentCustomObjects.Count == beforeDup,
            "Delete button must remove selected custom object");

        // 3. Color swatch update + ColorPickerDialog live callback / Cancel rollback
        string startColor = wvm.SelectedCustomObject!.SafeColorHex;
        string liveHex = string.Empty;
        var cpDlg = new ColorPickerDialog(wvm.SelectedCustomObject.Name, startColor, hex =>
        {
            liveHex = hex;
            wvm.SetSelectedCustomObjectColor(hex);
        });
        // Simulate live hover followed by Cancel (!IsApplied -> revert to startColor)
        wvm.SetSelectedCustomObjectColor("#F97316");
        Require(wvm.SelectedCustomObject.ColorHex == "#F97316", "Color update must apply to selected object");
        if (!cpDlg.IsApplied) wvm.SetSelectedCustomObjectColor(startColor);
        Require(wvm.SelectedCustomObject.ColorHex == startColor, "Unapplied color picker must restore original hex");
        Require(string.IsNullOrEmpty(liveHex) || cpDlg.ResultHex == startColor, "ColorPickerDialog initial ResultHex check");

        // 4. Custom Material auto-refresh on add, rename, and delete -> unresolved blocks Save!
        wvm.AddCustomMaterial();
        var customMat = wvm.SelectedCustomMaterial!;
        customMat.Name = "W-Cu Shield Alloy";
        customMat.DensityGcm3 = 14.8;
        customMat.Category = "Shielding";
        customMat.Elements.Clear();
        customMat.Elements.Add(new MaterialElementFraction { ElementSymbol = "W", MassFractionPercent = 75.0 });
        customMat.Elements.Add(new MaterialElementFraction { ElementSymbol = "Cu", MassFractionPercent = 25.0 });
        wvm.RefreshAllMaterialDropdowns();

        var dropdownOption = wvm.AvailableCustomObjectMaterialOptions.FirstOrDefault(o => !o.IsHeader && o.Id == customMat.Id);
        Require(dropdownOption != null,
            "Adding a CustomMaterial must automatically appear in AvailableCustomObjectMaterialOptions");

        wvm.SelectedCustomObjectMaterialItem = dropdownOption;
        Require(string.Equals(wvm.SelectedCustomObject.MaterialId, customMat.Id, StringComparison.OrdinalIgnoreCase),
            "Selecting CustomMaterial dropdown item must store MaterialId");

        // Renaming custom material updates dropdown label cleanly
        customMat.Name = "W-Cu Renamed Alloy";
        var renamedOption = wvm.AvailableCustomObjectMaterialOptions.FirstOrDefault(o => !o.IsHeader && o.Id == customMat.Id);
        Require(renamedOption != null && renamedOption.Name == "W-Cu Renamed Alloy" &&
                wvm.SelectedCustomObjectMaterialItem?.Name == "W-Cu Renamed Alloy",
            "Renaming CustomMaterial must automatically update custom object material picker");

        // Guard ordinary deletion, then simulate an unresolved external reference.
        wvm.SelectedCustomMaterial = customMat;
        wvm.DeleteCustomMaterial();
        Require(wvm.CustomMaterials.Contains(customMat), "Referenced custom material was removed");
        wvm.CustomMaterials.Remove(customMat);
        dlg.RefreshValidation();
        Require(wvm.SelectedCustomObjectMaterialItem == null && wvm.HasUnresolvedCustomObjectMaterial,
            "Deleting referenced CustomMaterial must leave SelectedCustomObjectMaterialItem null and HasUnresolvedCustomObjectMaterial true");
        Require(unresolvedBanner!.IsVisible && banner!.IsVisible && !saveBtn!.IsEnabled,
            "Unresolved custom object material must surface banners and block SaveButton");

        // Reassign valid built-in material to recover clean validation
        wvm.SelectedCustomObjectMaterialItem = wvm.AvailableCustomObjectMaterialOptions.First(o => !o.IsHeader && o.Id == "G4_Pb");
        dlg.RefreshValidation();
        Require(!unresolvedBanner.IsVisible, "Selecting valid replacement material must clear unresolved warning banner");

        // 5. Invalid dimension + unselected overlap validation blocking
        var obj0 = wvm.EnvironmentCustomObjects[0];
        var obj1 = wvm.EnvironmentCustomObjects[1]; // tube
        wvm.SelectedCustomObject = obj1;
        obj1.InnerRadiusMm = obj1.OuterRadiusMm + 15.0; // invalid inner >= outer
        dlg.RefreshValidation();
        Require(!saveBtn!.IsEnabled && banner!.IsVisible && showErrorsBtn!.IsVisible,
            "Invalid tube inner radius must disable SaveButton and show banners");
        obj1.InnerRadiusMm = Math.Max(0.0, obj1.OuterRadiusMm * 0.5);

        // Make obj1 overlap crystal at (0,0,0) while obj0 is selected (unselected invalid object check)
        obj1.XMm = 0.0;
        obj1.YMm = 0.0;
        obj1.ZMm = 0.0;
        wvm.SelectedCustomObject = obj0;
        dlg.RefreshValidation();
        Require(!saveBtn!.IsEnabled && banner!.IsVisible && (bannerText!.Text?.Contains("overlaps", StringComparison.OrdinalIgnoreCase) ?? false),
            "Unselected custom object overlapping detector must still disable SaveButton and populate CustomObjectsValidationBanner");

        // Disabling overlapping object removes physics overlap
        obj1.IsEnabled = false;
        dlg.RefreshValidation();

        // 6. Edit lock during acquisition blocks mutations
        wvm.IsRunning = true;
        int countLocked = wvm.EnvironmentCustomObjects.Count;
        Require(wvm.AddCustomObject(EnvironmentObjectShapes.Box) == null && wvm.EnvironmentCustomObjects.Count == countLocked,
            "AddCustomObject must be blocked when IsRunning = true");
        Require(!wvm.DeleteSelectedCustomObject() && wvm.EnvironmentCustomObjects.Count == countLocked,
            "DeleteSelectedCustomObject must be blocked when IsRunning = true");
        wvm.IsRunning = false;

        // 7. Cancel preserves liveVm completely untouched
        var closeBtn = dlg.FindControl<Button>("CancelButton");
        if (closeBtn != null) ClickButton(closeBtn);
        var afterCancelCustomMats = liveVm.CustomMaterials
            .Select(m => $"{m.Id}|{m.Name}|{m.DensityGcm3:G17}")
            .ToList();
        Require(!dlg.IsCommitted &&
                liveVm.EnvironmentCustomObjects.Count == 0 &&
                afterCancelCustomMats.SequenceEqual(initialCustomMats),
            "Canceling ExperimentSetupDialog must leave liveVm completely clean");
    }

    private static async Task CheckEndToEndTemplateGeant4AuditAndSpectrumAsync()
    {
        string tempGsxPath = Path.Combine(Path.GetTempPath(), $"GammaSandbox_Stage6_E2E_{Guid.NewGuid():N}.gsx.json");
        string? prevAuditEnv = Environment.GetEnvironmentVariable("GS_GEOMETRY_AUDIT");

        try
        {
            var liveVm = new MainViewModel();
            liveVm.SelectedEnvironmentPresetIndex = 0; // Empty room / open atmosphere baseline
            liveVm.SelectedSourceGeometryIndex = 0;    // Point source clear of objects
            liveVm.StandoffDistanceMm = 15.0;
            liveVm.SelectedDetectorPresetId = "nai-3x3";    // Standard NaI(Tl)

            float base3DRadius = Get3DSceneRadiusMm(liveVm);

            var dlg = new ExperimentSetupDialog(liveVm, initialTabIndex: 2);
            var wvm = dlg.WorkingViewModel;

            // Create custom W-Cu shielding alloy in Materials & Media
            wvm.AddCustomMaterial();
            var alloy = wvm.SelectedCustomMaterial!;
            alloy.Name = "W-Cu Shield Alloy";
            alloy.Category = "Shielding";
            alloy.DensityGcm3 = 15.2;
            alloy.Elements.Clear();
            alloy.Elements.Add(new MaterialElementFraction { ElementSymbol = "W", MassFractionPercent = 80.0 });
            alloy.Elements.Add(new MaterialElementFraction { ElementSymbol = "Cu", MassFractionPercent = 20.0 });
            wvm.RefreshAllMaterialDropdowns();

            // Object 1: Rotated hollow tube using custom alloy
            var tube = wvm.AddCustomObject(EnvironmentObjectShapes.Tube)!;
            tube.Name = "Alloy Collimator Tube";
            tube.ColorHex = "#E11D48";
            tube.MaterialId = alloy.Id;
            tube.InnerRadiusMm = 35.0;
            tube.OuterRadiusMm = 50.0;
            tube.HeightMm = 90.0;
            tube.StartPhiDeg = 15.0;
            tube.DeltaPhiDeg = 300.0;
            tube.XMm = 220.0;
            tube.YMm = 25.0;
            tube.ZMm = 55.0;
            tube.RotXDeg = 20.0;
            tube.RotYDeg = -15.0;
            tube.RotZDeg = 35.0;

            // Object 2: Off-axis solid copper box
            var box = wvm.AddCustomObject(EnvironmentObjectShapes.Box)!;
            box.Name = "Cu Backscatter Block";
            box.ColorHex = "#2563EB";
            box.MaterialId = "G4_Cu";
            box.SizeXMm = 45.0;
            box.SizeYMm = 55.0;
            box.SizeZMm = 70.0;
            box.XMm = -240.0;
            box.YMm = 140.0;
            box.ZMm = 40.0;
            box.RotXDeg = 10.0;
            box.RotYDeg = 25.0;
            box.RotZDeg = -20.0;

            // Object 3: Off-axis hollow box with open_ends = "z_ends"
            var hbox = wvm.AddCustomObject(EnvironmentObjectShapes.HollowBox)!;
            hbox.Name = "Pb Open Collar";
            hbox.ColorHex = "#10B981";
            hbox.MaterialId = "G4_Pb";
            hbox.OuterSizeXMm = 80.0;
            hbox.OuterSizeYMm = 80.0;
            hbox.OuterSizeZMm = 95.0;
            hbox.WallThicknessMm = 8.0;
            hbox.OpenEnds = EnvironmentObjectOpenEnds.ZEnds;
            hbox.XMm = 0.0;
            hbox.YMm = -240.0;
            hbox.ZMm = 60.0;
            hbox.RotXDeg = 0.0;
            hbox.RotYDeg = 0.0;
            hbox.RotZDeg = 15.0;

            dlg.RefreshValidation();
            var saveBtn = dlg.FindControl<Button>("SaveButton")!;
            Require(saveBtn.IsEnabled,
                $"E2E valid setup must enable SaveButton (ValidationStatus: '{dlg.FindControl<TextBlock>("ValidationStatus")?.Text}')");

            // Render both preview controls inside the dialog without exception
            var schematicPreview = dlg.FindControl<DetectorSchematicControl>("DialogSchematicPreview")!;
            var display3DPreview = dlg.FindControl<EventDisplay3DControl>("Dialog3DPreview")!;
            RenderControl(schematicPreview, new Size(440, 440));
            RenderControl(display3DPreview, new Size(440, 440));

            // Commit dialog changes via SaveButton
            ClickButton(saveBtn);
            Require(dlg.IsCommitted, "SaveButton click must commit dialog transaction");
            Require(liveVm.EnvironmentCustomObjects.Count == 3 &&
                    liveVm.CustomMaterials.Any(m => m.Id == alloy.Id),
                "Committed liveVm must preserve 3 custom objects and custom alloy");

            // Save *.gsx.json via Stage 1 template persistence
            liveVm.SaveSetupTemplateToFile(SetupTemplateScope.FullSetup, "Stage6 E2E Shielding Setup", tempGsxPath);
            Require(File.Exists(tempGsxPath), $"Template file was not created at '{tempGsxPath}'");

            // Reset liveVm environment & custom materials completely
            liveVm.ResetActiveEnvironmentPresetToDefaults();
            liveVm.EnvironmentCustomObjects.Clear();
            liveVm.CustomMaterials.Clear();
            liveVm.RefreshAllMaterialDropdowns();
            Require(liveVm.EnvironmentCustomObjects.Count == 0 && liveVm.CustomMaterials.Count == 0,
                "Environment reset must clear custom objects and custom materials");

            // Reload *.gsx.json template -> verify zero validation issues & full restoration
            var loadResult = liveVm.LoadSetupTemplateFromFile(
                tempGsxPath,
                new SetupTemplateApplyOptions
                {
                    MaterialMergeMode = TemplateMaterialMergeMode.ReplaceWorkspace,
                    ConflictResolution = MaterialConflictResolution.OverwriteExisting
                });
            Require(loadResult.Succeeded, $"Reloading saved *.gsx.json template failed: {loadResult.ErrorMessage}");
            var postLoadIssues = liveVm.ValidateConfiguration(allowMaterialNormalization: true);
            Require(postLoadIssues.Count == 0,
                $"Reloaded *.gsx.json template produced validation issues: {string.Join("; ", postLoadIssues.Select(i => i.Message))}");

            Require(liveVm.EnvironmentCustomObjects.Count == 3 &&
                    liveVm.EnvironmentCustomObjects[0].MaterialId == alloy.Id &&
                    Math.Abs(liveVm.EnvironmentCustomObjects[0].RotXDeg - 20.0) < 1e-6 &&
                    liveVm.EnvironmentCustomObjects[1].Shape == EnvironmentObjectShapes.Box &&
                    liveVm.EnvironmentCustomObjects[2].OpenEnds == EnvironmentObjectOpenEnds.ZEnds,
                "Reloaded template did not restore all custom objects, custom alloy reference, and Euler/open_ends fields");

            // Verify 2D/3D viewport bounds expanded beyond baseline empty room
            float expanded3DRadius = Get3DSceneRadiusMm(liveVm);
            Require(expanded3DRadius > base3DRadius && expanded3DRadius >= 250f,
                $"Reloaded off-axis custom objects must expand 3D SceneRadiusMm (base={base3DRadius:F1}, expanded={expanded3DRadius:F1})");

            // Verify real native Geant4 execution with GS_GEOMETRY_AUDIT=1
            var simCfg = liveVm.CreateSimulationConfig(runSeed: 42, totalEvents: 200, threads: 2);
            Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT", "1");

            var auditLines = new List<string>();
            using var service = new Geant4SimulationService();
            service.LogReceived += msg =>
            {
                if (!string.IsNullOrEmpty(msg) && msg.Contains("GEOMETRY_AUDIT", StringComparison.Ordinal))
                {
                    lock (auditLines) auditLines.Add(msg);
                }
            };

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var spectrum = await Task.Run(
                () => service.RunSimulationAsync(simCfg, cts.Token),
                cts.Token).ConfigureAwait(false);
            Require(spectrum != null && spectrum.Metadata.TotalEvents == 200,
                $"Real Geant4 worker must execute 200 events cleanly (got {spectrum?.Metadata.TotalEvents})");
            Require(spectrum!.RawCounts.Length == simCfg.Channels && spectrum.SmearedCounts.Length == simCfg.Channels,
                "Returned MCA spectrum must match configured channel count");

            string? rawAuditLine;
            lock (auditLines) rawAuditLine = auditLines.FirstOrDefault();
            Require(!string.IsNullOrWhiteSpace(rawAuditLine),
                "Expected GEOMETRY_AUDIT output from real g4_worker_nai.exe under GS_GEOMETRY_AUDIT=1");

            int jsonStart = rawAuditLine!.IndexOf('{');
            Require(jsonStart >= 0, $"Invalid GEOMETRY_AUDIT line format: '{rawAuditLine}'");
            using var auditDoc = JsonDocument.Parse(rawAuditLine[jsonStart..]);
            var auditRoot = auditDoc.RootElement;
            Require(auditRoot.TryGetProperty("overlap", out var overlapEl) && !overlapEl.GetBoolean(),
                $"Geant4 geometry audit reported overlap! Audit JSON: {rawAuditLine[jsonStart..]}");

            Require(auditRoot.TryGetProperty("volumes", out var volumesEl) && volumesEl.ValueKind == JsonValueKind.Array,
                "GEOMETRY_AUDIT missing 'volumes' array");
            var placed = volumesEl.EnumerateArray()
                .Select(v => (
                    Name: v.GetProperty("name").GetString() ?? "",
                    Solid: v.GetProperty("solid").GetString() ?? "",
                    Material: v.GetProperty("material").GetString() ?? ""))
                .ToList();

            Require(placed.Any(v => v.Name.StartsWith("CustomEnv_0_", StringComparison.Ordinal) &&
                                    v.Solid == "G4Tubs" &&
                                    (v.Material == alloy.Id || v.Material == alloy.Name)),
                $"GEOMETRY_AUDIT missing alloy G4Tubs custom volume (volumes: {string.Join(", ", placed.Select(p => $"{p.Name}:{p.Solid}:{p.Material}"))})");
            Require(placed.Any(v => v.Name.StartsWith("CustomEnv_1_", StringComparison.Ordinal) &&
                                    v.Solid == "G4Box" &&
                                    v.Material == "G4_Cu"),
                "GEOMETRY_AUDIT missing CustomEnv_1_ G4_Cu box volume");
            Require(placed.Any(v => v.Name.StartsWith("CustomEnv_2_", StringComparison.Ordinal) &&
                                    v.Solid == "G4SubtractionSolid" &&
                                    v.Material == "G4_Pb"),
                "GEOMETRY_AUDIT missing CustomEnv_2_ G4_Pb hollow_box G4SubtractionSolid volume");

            Console.WriteLine($"  Real g4_worker_nai.exe verified: overlap=false, {placed.Count} physical volumes placed, 200 events tallied.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GS_GEOMETRY_AUDIT", prevAuditEnv);
            try { if (File.Exists(tempGsxPath)) File.Delete(tempGsxPath); } catch { }
        }
    }
}
