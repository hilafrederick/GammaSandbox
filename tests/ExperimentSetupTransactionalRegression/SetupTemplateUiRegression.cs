using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static partial class SetupTemplateUiRegression
{
    internal static void Run()
    {
        Console.WriteLine("Running SetupTemplateUiRegression...");
        CheckTemplateApplyPreviewValidationAndCancelVsSave();
        CheckConflictResolutionAndInvalidApplyNoMutation();
        CheckHeaderLibraryScopeFilteringCrudAndEditLock();
        CheckEnvironmentPresetSelector();
        CheckMainWindowEnvironmentPresetsMenu();
        CheckSharedLibraryTemplates();
        CheckSharedFileOpening();
        CheckMainWindowFileMenuAndPickerHelpers();
        RunWorkflow();
        Console.WriteLine("SetupTemplateUiRegression passed.");
    }

    private static void CheckEnvironmentPresetSelector()
    {
        var liveVm = new MainViewModel();
        ConfigureEnvironmentSetupTarget(liveVm, "nai-2x2", "point_disk", tilt: 0);
        var workspaceMaterial = liveVm.CustomMaterials.First().Clone();
        workspaceMaterial.Id = "measurement_workspace_material";
        workspaceMaterial.Name = "Measurement workspace material";
        liveVm.CustomMaterials.Add(workspaceMaterial);
        var liveBefore = liveVm.CreateConfigurationSnapshot();

        var dialog = new ExperimentSetupDialog(liveVm, SetupSection.Environment);
        try
        {
            GuiBaselineCapture.ShowOffscreen(dialog, new Size(1280, 840));
            Dispatcher.UIThread.RunJobs();
            var selector = dialog.FindControl<ComboBox>("EnvironmentPresetComboBox")!;
            var presets = selector.Items.OfType<EnvironmentPreset>().ToArray();
            var accessories = dialog.FindControl<ComboBox>("EnvironmentAccessoryComboBox")!;
            var options = accessories.Items.OfType<EnvironmentAccessoryOption>().ToArray();
            Require(presets.Select(preset => preset.Id).SequenceEqual(new[] { "bare", "counting_room", "lead_brick_cave", "lead_shield" })
                    && options.Select(option => option.Id).SequenceEqual(new[] { "none", "attenuation-plate", "low-energy-filter", "backscatter-block" })
                    && selector.GetLogicalAncestors().OfType<TabItem>().Any(tab => tab.Name == "EnvironmentTab"),
                "The Environment tab must expose four enclosures in UI order and four accessory choices");
            var templatesBar = dialog.FindControl<Border>("UserTemplatesBar")!;
            Require(templatesBar.Child is Grid { RowDefinitions.Count: 1 } && dialog.FindControl<ItemsControl>("MeasurementStartersList") == null,
                "User Templates must have one row and no duplicate environment presets");

            void Select(ComboBox box, int index)
            {
                if (box.SelectedIndex == index) return;
                box.SelectedIndex = index;
                ResultReviewRegression.Respond(dialog, true);
                Require(box.SelectedIndex == index, "Reviewed environment selection was not restored");
            }
            var service = new SetupTemplateService();
            var vm = dialog.WorkingViewModel;
            var choices = new[] { (Selector: selector, Index: 2, Template: presets[2].Template!) }
                .Concat(options.Skip(1).Select((option, index) => (Selector: accessories, Index: index + 1, Template: option.Template!)));
            foreach (var (picker, index, starter) in choices)
            {
                Select(accessories, 0);
                Select(selector, 0);
                vm.StandoffDistanceMm = 0.5;
                var before = vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Before apply");
                Select(picker, index);
                Dispatcher.UIThread.RunJobs();
                string status = dialog.FindControl<TextBlock>("ValidationStatus")!.Text!;
                Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, $"{starter.Name} must produce a valid setup: {status}");
                CheckEnvironmentApply(starter, before, vm, status);
                Require(vm.CustomMaterials.Any(material => material.Id == workspaceMaterial.Id),
                    $"{starter.Name} must preserve workspace materials");
                Require(!liveVm.CreateConfigurationSnapshot().HasAnyChanges(liveBefore),
                    $"{starter.Name} must stay buffered until Save");

                foreach (var obj in vm.EnvironmentCustomObjects)
                {
                    vm.SelectedCustomObject = obj;
                    Require(!vm.HasUnresolvedCustomObjectMaterial && vm.SelectedCustomObjectMaterialItem?.Id == obj.MaterialId,
                        $"{obj.Name} must resolve its material in the editor");
                }

                CheckMeasurementGeometry(starter, vm);
                CheckMeasurementPreviews(starter, vm);

                var exported = vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, starter.Name);
                var restored = new MainViewModel();
                Require(exported.Environment?.FitToAssembly == null
                        && restored.ApplySetupTemplate(service.Deserialize(service.Serialize(exported))).Succeeded
                        && !restored.CreateConfigurationSnapshot().HasGeometryChanges(vm.CreateConfigurationSnapshot())
                        && restored.EnvironmentCustomObjects.Count == vm.EnvironmentCustomObjects.Count
                        && restored.EnvironmentCustomObjects.Zip(vm.EnvironmentCustomObjects).All(pair => pair.First.FullEquals(pair.Second)),
                    $"{starter.Name} must round-trip the entire measurement geometry");
            }

            liveVm.CommitConfigurationFromWorkingCopy(vm);
            Require(!liveVm.CreateConfigurationSnapshot().HasAnyChanges(vm.CreateConfigurationSnapshot()),
                "Saving must commit the fitted geometry and any standoff adjustment together");

            Select(accessories, 1);
            var aperture = dialog.FindControl<CheckBox>("NarrowBeamApertureCheckBox")!;
            double beforeAperture = vm.StandoffDistanceMm;
            aperture.IsChecked = true;
            aperture.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ResultReviewRegression.Respond(dialog, true);
            Require(vm.NarrowBeamApertureEnabled && vm.StandoffDistanceMm > beforeAperture,
                "The narrow-beam option must fit its aperture and increase standoff when necessary");
            const int caveIndex = 2;
            foreach (int destination in new[] { 0, 1, 3 })
            {
                Select(selector, caveIndex);
                Require(vm.EnvironmentCustomObjects.Count(obj => !obj.IsAccessoryObject) >= 18,
                    "Selecting the brick cave must install its fitted bricks around the accessory");
                Select(selector, destination);
                var expectedPreset = presets[destination];
                Require(vm.EnvironmentPresetId == expectedPreset.Id && vm.NarrowBeamApertureEnabled
                        && vm.EnvironmentCustomObjects.Count == 2 && vm.EnvironmentCustomObjects.All(obj => obj.IsAccessoryObject)
                        && (!vm.IsCountingRoom || vm.DetectorTiltThetaDeg == 90)
                        && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
                    "The selector must remove the cave while keeping the aperture and plate clear in each enclosure");
            }
        }
        finally
        {
            Click(dialog, "CancelButton");
        }
    }

    private static void ConfigureEnvironmentSetupTarget(MainViewModel vm, string detector, string sourceGeometry, double tilt)
    {
        vm.SelectedDetectorPresetId = detector;
        vm.SelectedNuclideIndex = vm.Nuclides.ToList().FindIndex(n => n.Id == "Eu152");
        vm.ActivityKBq = 23;
        vm.SourceGeometry = sourceGeometry;
        vm.SourceXMm = 4;
        vm.SourceYMm = -6;
        vm.DetectorXMm = 24;
        vm.DetectorYMm = -13;
        vm.DetectorZMm = 25;
        vm.DetectorTiltThetaDeg = tilt;
        vm.DetectorAzimuthPhiDeg = 71;
        vm.StandoffDistanceMm = 0.5;
        vm.Threads = Math.Min(2, vm.MaxProcessors);
        vm.MaxEnergyKeV = 3500;
        vm.TotalEvents = 37_500;
        vm.Seed = 7630;
        vm.EmConstructorIndex = 1;
    }

    private static void CheckEnvironmentApply(SetupTemplateDocument setup, SetupTemplateDocument before, MainViewModel vm, string status)
    {
        bool adjusted = setup.Id is "attenuation-plate" or "low-energy-filter";
        Require(status.Contains(setup.Name, StringComparison.Ordinal)
                && status.Contains("Source standoff increased", StringComparison.Ordinal) == adjusted,
            $"Applying {setup.Name} must report success and any standoff adjustment: {status}");
        if (adjusted)
        {
            Require(vm.StandoffDistanceMm > before.Source!.StandoffDistanceMm, $"{setup.Name} must clear the tight source gap");
            before.Source.StandoffDistanceMm = vm.StandoffDistanceMm;
        }
        var after = vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "After apply");
        Require(Same(before.Source, after.Source) && Same(before.Detector, after.Detector)
                && Same(before.Physics, after.Physics) && Same(before.Acquisition, after.Acquisition),
            $"{setup.Name} must preserve the source, detector, physics, and acquisition beyond any standoff adjustment");
        bool correctSelection = setup.Environment!.FitToAssembly == EnvironmentSetupLayout.LeadBrickCave
            ? vm.SelectedEnvironmentPreset.Id == EnvironmentPresetLibrary.LeadBrickCaveId
            : vm.SelectedEnvironmentAccessory.Id == setup.Id;
        Require(correctSelection && vm.SelectedThreadOption?.Threads == vm.Threads && vm.EnvironmentCustomObjects.Count > 0
                && vm.EnvironmentCustomObjects.All(obj => obj.IsPresetObject && obj.RotXDeg == 0 && obj.RotYDeg == vm.DetectorTiltThetaDeg
                    && obj.RotZDeg == vm.DetectorAzimuthPhiDeg)
                && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
            $"{setup.Name} must place valid objects in the detector frame with no overlaps");

        static bool Same<T>(T before, T after) => JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(before), JsonSerializer.SerializeToNode(after));
    }

    private static void CheckMeasurementGeometry(SetupTemplateDocument starter, MainViewModel vm)
    {
        if (starter.Id == "lead-brick-cave")
        {
            var bricks = vm.EnvironmentCustomObjects;
            Require(!vm.IsShieldEnclosure && bricks.Count == 18
                    && bricks.All(brick => brick.IsEnabled && brick.Shape == EnvironmentObjectShapes.Box && brick.MaterialId == "G4_Pb"),
                "The cave must use 18 individual lead bricks around the source and detector");
            Require(bricks.Count(brick => brick.Id.StartsWith("floor_", StringComparison.Ordinal) && brick.SizeZMm == 50) == 5
                    && bricks.Count(brick => brick.Name.StartsWith("Roof brick", StringComparison.Ordinal) && brick.SizeZMm == 50) == 5
                    && bricks.Count(brick => brick.Id.StartsWith("wall_course_", StringComparison.Ordinal)
                        && brick.SizeZMm == 100 && Math.Min(brick.SizeXMm, brick.SizeYMm) == 50) == 8,
                "The cave must have 50 mm floor, wall, and removable roof bricks");
            return;
        }

        var target = vm.EnvironmentCustomObjects.Single(obj => obj.IsEnabled);
        var (detectorBounds, sourceBounds) = EnvironmentObjectGeometry.GetDetectorLocalAssemblyBounds(vm);
        var rotation = EnvironmentObjectGeometry.Mat3.FromYThenZDeg(vm.DetectorTiltThetaDeg, vm.DetectorAzimuthPhiDeg);
        var center = rotation.TransformTranspose(new EnvironmentObjectGeometry.Vec3(
            target.XMm - vm.DetectorXMm, target.YMm - vm.DetectorYMm, target.ZMm - vm.DetectorZMm));
        double nearFace = center.Z - target.SizeZMm / 2;
        double farFace = center.Z + target.SizeZMm / 2;
        if (starter.Id == "backscatter-block")
        {
            Require(target.MaterialId == "G4_WATER" && Math.Abs(nearFace - sourceBounds.Max.Z - 12) < 1e-6
                    && Math.Abs(center.X - vm.SourceXMm) < 1e-6 && Math.Abs(center.Y - vm.SourceYMm) < 1e-6,
                "The water phantom must sit behind the offset source with 12 mm of clearance");
            vm.SelectedCustomObject = target;
            foreach (var material in new[] { "G4_PLEXIGLASS", "G4_Al", "G4_Fe", "Custom_StainlessSteel_304", "G4_Cu", "G4_Sn", "G4_Pb", "G4_W", "G4_WATER" })
            {
                vm.SelectedCustomObjectMaterialItem = vm.AvailableCustomObjectMaterialOptions.Single(option => option.Id == material);
                Require(target.MaterialId == material && !vm.HasUnresolvedCustomObjectMaterial,
                    $"Backscatter experiment must support material {material}");
            }
            return;
        }

        Require(nearFace > detectorBounds.Max.Z && farFace < sourceBounds.Min.Z,
            $"{starter.Name} must fit between the entrance window and the source");
    }

    private static void CheckMeasurementPreviews(SetupTemplateDocument starter, MainViewModel vm)
    {
        var schematic = new DetectorSchematicControl { DataContext = vm };
        var eventDisplay = new EventDisplay3DControl { DataContext = vm };
        schematic.ResetView();
        eventDisplay.ResetView();
        var withSchematicObject = RenderMeasurementPreview(schematic);
        var withEventDisplayObject = RenderMeasurementPreview(eventDisplay);

        if (starter.Id == "lead-brick-cave")
        {
            var roof = vm.EnvironmentCustomObjects.Where(obj => obj.Id.StartsWith("roof_", StringComparison.Ordinal)).ToArray();
            foreach (var brick in roof) brick.IsEnabled = false;
            Require(roof.Length == 5 && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
                "The open-top lead brick cave must have zero overlaps");
            Require(!withSchematicObject.SequenceEqual(RenderMeasurementPreview(schematic))
                    && !withEventDisplayObject.SequenceEqual(RenderMeasurementPreview(eventDisplay)),
                "Removing the cave roof must update both previews");
            foreach (var brick in roof) brick.IsEnabled = true;
        }

        schematic.ShowCustomEnvironmentObjects = false;
        eventDisplay.ShowCustomEnvironmentObjects = false;
        Require(!withSchematicObject.SequenceEqual(RenderMeasurementPreview(schematic))
                && !withEventDisplayObject.SequenceEqual(RenderMeasurementPreview(eventDisplay)),
            $"{starter.Name} must change the rendered 2D and 3D previews when its objects are visible");
    }

    private static void CheckMainWindowEnvironmentPresetsMenu()
    {
        var window = new GammaSandbox.MainWindow();
        try
        {
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            GuiBaselineCapture.ShowOffscreen(window, new(1200, 700));
            ConfigureEnvironmentSetupTarget(vm, "hpge-bulletized", "cylinder_vial", tilt: 53);
            var workspaceMaterial = vm.CustomMaterials.First().Clone();
            workspaceMaterial.Id = "measurement_menu_material";
            workspaceMaterial.Name = "Measurement menu material";
            vm.CustomMaterials.Add(workspaceMaterial);

            var menu = window.FindControl<MenuItem>("EnvironmentPresetsMenuItem")!;
            var accessoryMenu = window.FindControl<MenuItem>("EnvironmentAccessoriesMenuItem")!;
            Require(Equals(menu.Header, "_Enclosure") && menu.GetLogicalParent() is MenuItem { Header: "_Environment" }
                    && ReferenceEquals(menu.GetLogicalParent(), accessoryMenu.GetLogicalParent())
                    && window.FindControl<MenuItem>("MeasurementStartersMenuItem") == null,
                "The Environment menu must present separate sibling submenus");
            var items = menu.Items.OfType<MenuItem>().ToArray();
            var insertItems = accessoryMenu.Items.OfType<MenuItem>().ToArray();
            Require(items.Select(item => item.Tag as string).SequenceEqual(new[] { "bare", "counting_room", "lead_brick_cave", "lead_shield" })
                    && insertItems.Select(item => ((EnvironmentAccessoryOption)item.Tag!).Id)
                        .SequenceEqual(new[] { "none", "attenuation-plate", "low-energy-filter", "backscatter-block" }),
                "The two menus must expose the same choices in UI order as the Environment tab");

            vm.IsRunning = true;
            Require(!menu.IsEnabled && !accessoryMenu.IsEnabled && insertItems.All(item => !item.IsEnabled), "Environment actions must disable while running");
            insertItems[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(vm.EnvironmentCustomObjects.Count == 0, "A blocked menu action must leave the live setup unchanged");
            vm.IsRunning = false;
            Require(menu.IsEnabled && accessoryMenu.IsEnabled && insertItems.All(item => item.IsEnabled), "Environment actions must re-enable when idle");

            foreach (var item in insertItems.Skip(1))
            {
                var starter = ((EnvironmentAccessoryOption)item.Tag!).Template!;
                vm.StandoffDistanceMm = 0.5;
                var before = vm.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Before apply");
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                if (window.OwnedWindows.Any())
                {
                    Require(vm.StandoffDistanceMm == 0.5 &&
                        ResultReviewRegression.Review(window).FindControl<TextBlock>("Details")!.Text!.Contains("Source standoff"),
                        "A fitted displacement must be disclosed before publishing the accessory");
                    ResultReviewRegression.Respond(window, true);
                }
                CheckEnvironmentApply(starter, before, vm, vm.StatusText);
                Require(vm.CustomMaterials.Any(material => material.Id == workspaceMaterial.Id),
                    $"The {starter.Name} menu action must preserve workspace materials");
            }

            items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(vm.IsCountingRoom && vm.DetectorTiltThetaDeg == 90 && vm.SelectedEnvironmentAccessory.Id == "backscatter-block"
                    && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
                "The room menu item must fit its retained accessory horizontally on the table without overlaps");
            insertItems[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Require(vm.DetectorTiltThetaDeg == 90 && vm.EnvironmentCustomObjects.Count == 0,
                "Removing the room accessory must preserve the sideways room orientation");
            foreach (int destination in new[] { 0, 3 })
            {
                items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Require(vm.DetectorTiltThetaDeg == 0 && vm.EnvironmentCustomObjects.Count >= 18,
                    "The cave menu item must reset the tilt and install the fitted bricks");
                items[destination].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                string expectedId = (string)items[destination].Tag!;
                Require(vm.EnvironmentPresetId == expectedId && vm.EnvironmentCustomObjects.Count == 0
                        && EnvironmentObjectGeometry.FindOverlaps(vm, EnvironmentGeometrySolver.Compute(vm)).Count == 0,
                    "The menu must cleanly switch from the cave to Bare or Lead Shield Castle");
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static byte[] RenderMeasurementPreview(Control control)
    {
        var size = new Size(800, 600);
        control.Measure(size);
        control.Arrange(new Rect(size));
        using var target = new RenderTargetBitmap(new PixelSize(800, 600), new Vector(96, 96));
        target.Render(control);
        using var stream = new MemoryStream();
        target.Save(stream);
        return stream.ToArray();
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
            var selected = detectorVisible.Single(t => t.Id == detectorDoc.Id);
            var renamed = dialog.RenameLibraryTemplate(selected, "Wide NaI v2", "Renamed description");
            Require(renamed.Name == "Wide NaI v2" && renamed.Description == "Renamed description",
                "RenameLibraryTemplate must update name and description");
            Require(dialog.RefreshUserTemplates().Any(t => t.Id == detectorDoc.Id && t.Name == "Wide NaI v2"),
                "Renamed template must appear in RefreshUserTemplates");

            // Delete Detector template and verify removal.
            dialog.DeleteLibraryTemplate(selected);
            Require(!File.Exists(selected.FilePath), "DeleteLibraryTemplate must remove saved Detector template");
            Require(!dialog.RefreshUserTemplates().Any(t => t.Id == detectorDoc.Id),
                "Deleted template must no longer appear in RefreshUserTemplates");

            // Verify CanEditParameters == false disables template actions and rejects applies.
            var applyBtn = dialog.FindControl<Button>("ApplyUserTemplateButton")!;
            var saveTplBtn = dialog.FindControl<Button>("SaveUserTemplateButton")!;
            var userTemplatesBar = dialog.FindControl<Border>("UserTemplatesBar")!;

            Require(userTemplatesBar.IsEnabled && saveTplBtn.IsEnabled && applyBtn.IsEnabled,
                "Header User Templates controls must be enabled when idle with a selected template");

            liveVm.IsRunning = true;
            Require(!dialog.WorkingViewModel.CanEditParameters,
                "WorkingViewModel.CanEditParameters must mirror liveVm.IsRunning == true");
            Require(!userTemplatesBar.IsEnabled && !saveTplBtn.IsEnabled && !applyBtn.IsEnabled,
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

    private static void CheckSharedLibraryTemplates()
    {
        string root = Path.Combine(Path.GetTempPath(), $"GammaSandbox_SharedTemplates_{Guid.NewGuid():N}");
        var service = new SetupTemplateService();
        var liveVm = new MainViewModel { SelectedEnvironmentPresetIndex = 0 };
        var dialog = new ExperimentSetupDialog(liveVm, SetupSection.Detector) { TemplatesDirectoryOverride = root };
        var donor = dialog.WorkingViewModel;
        try
        {
            // The first file is saved by Experiment Setup. A peer can share the same ID with a locally edited parameter.
            var windowMaterial = new CustomMaterialDefinition("shared_window", "Carbon Window", 1.6, "Structural",
                new[] { new MaterialElementFraction("C", 100) });
            donor.CustomMaterials.Add(windowMaterial);
            donor.DetectorRadiusMm = 37;
            donor.WindowMaterial = windowMaterial.Id;
            var (detector, savedPath) = dialog.SaveCurrentWorkingTemplateToLibrary(
                SetupTemplateScope.Detector, "Shared detector", "Crystal dimensions", "Ada Chen", new[] { "nai", "bench" });
            string firstPath = Path.Combine(root, "first", "detector.json");
            string secondPath = Path.Combine(root, "second", "detector.gsx.json");
            Directory.CreateDirectory(Path.GetDirectoryName(firstPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(secondPath)!);
            File.Move(savedPath, firstPath);
            string firstJson = File.ReadAllText(firstPath);
            var handEdited = JsonNode.Parse(firstJson)!;
            handEdited["Detector"]!["DetectorRadiusMm"] = 42.75;
            File.WriteAllText(secondPath, handEdited.ToJsonString());
            string malformedPath = Path.Combine(root, "second", "broken.json");
            File.WriteAllText(malformedPath, "{ broken");
            dialog.Show();
            WaitUntil(() => !dialog.ScanningLibrary, "Open must scan the library");
            var options = dialog.FindControl<ComboBox>("UserTemplatesComboBox")!;
            var labels = options.Items.Select(option => option!.ToString()!).ToArray();
            Require(labels.Length == 2 && labels.Any(s => s.Contains(Path.GetRelativePath(root, firstPath))) &&
                    labels.Any(s => s.Contains(Path.GetRelativePath(root, secondPath))),
                "Duplicate IDs should show distinct relative paths in the selector");
            var issues = dialog.FindControl<Button>("UserTemplateLibraryIssuesButton")!;
            Require(issues.IsVisible && (string?)issues.Content == "1 library issue",
                "Malformed files should show a non-blocking issue count alongside valid templates");

            var chooser = dialog.RefreshUserTemplates(secondPath);
            var second = chooser.Single(t => t.FilePath == secondPath);
            var manager = OpenManager(dialog);
            Click(manager, "RefreshLibrary");
            WaitUntil(() => !dialog.ScanningLibrary, "Manager refresh");
            Click(manager, "CloseButton");
            Require(dialog.GetSelectedUserTemplate()?.FilePath == secondPath, "Refresh must retain the selected duplicate by path");
            Click(dialog, "ApplyUserTemplateButton");
            ResultReviewRegression.Respond(dialog, true);
            Require(donor.DetectorRadiusMm == 42.75, "Apply must read the selected second file");
            string exportedJson = dialog.ExportLibraryTemplate(dialog.GetSelectedUserTemplate()!);
            Require(JsonNode.DeepEquals(handEdited, JsonNode.Parse(exportedJson)),
                "Export must retain the complete selected Detector document");
            var exported = service.Deserialize(exportedJson);
            Require(exported.Detector?.DetectorRadiusMm == 42.75 && exported.Id == detector.Id &&
                    exported.Author == "Ada Chen" && exported.Description == "Crystal dimensions" &&
                    exported.Tags.SequenceEqual(new[] { "nai", "bench" }) &&
                    exported.CustomMaterials.Single().Id == windowMaterial.Id,
                "Export must use the selected second file and preserve its metadata and bundled material");

            manager = OpenManager(dialog);
            Click(manager, "RenameUserTemplateButton");
            var renamePrompt = manager.OwnedWindows.Single(window => window.Title == "Rename User Template");
            var metadataFields = ((Control)renamePrompt.Content!).GetLogicalDescendants().OfType<TextBox>().ToArray();
            Require(metadataFields.Select(field => field.Text).SequenceEqual(
                    new[] { "Shared detector", "Crystal dimensions", "Ada Chen", "nai, bench" }),
                "Rename prompt must prefill the selected template metadata");
            metadataFields[0].Text = "Shared detector B";
            metadataFields[1].Text = "Hand-edited dimensions";
            metadataFields[2].Text = "Lee Tran";
            metadataFields[3].Text = "lab, alignment, ,lab";
            ClickOwnedDialogButton(manager, "Rename User Template", "Rename");
            Click(manager, "CloseButton");
            Require(dialog.GetSelectedUserTemplate()?.FilePath == secondPath && File.ReadAllText(firstPath) == firstJson,
                "Rename must update and retain selection of the exact nested file");
            var renamed = service.LoadFromFile(secondPath);
            Require(renamed.Id == second.Id && renamed.Author == "Lee Tran" &&
                    renamed.Tags.SequenceEqual(new[] { "lab", "alignment" }) && renamed.Description == "Hand-edited dimensions",
                "Rename must persist edited metadata while retaining ID");

            dialog.RefreshUserTemplates(firstPath);
            Require(dialog.GetSelectedUserTemplate()?.FilePath == firstPath, "The first duplicate should also be selectable by path");
            Click(dialog, "ApplyUserTemplateButton");
            ResultReviewRegression.Respond(dialog, true);
            Require(donor.DetectorRadiusMm == 37, "Apply must read the selected first file");
            Require(service.Deserialize(dialog.ExportLibraryTemplate(dialog.GetSelectedUserTemplate()!)).Detector?.DetectorRadiusMm == 37,
                "Export must read the selected first file");
            var (imported, importedPath) = dialog.ImportLibraryTemplate(exportedJson);
            Require(imported.Id != detector.Id && dialog.GetSelectedUserTemplate()?.FilePath == importedPath &&
                    donor.DetectorRadiusMm == 37,
                "Import must save and select a fresh library copy without applying it");
            Click(dialog, "ApplyUserTemplateButton");
            ResultReviewRegression.Respond(dialog, true);
            Require(donor.DetectorRadiusMm == 42.75, "Hand-edited detector parameter must survive import and apply");
            dialog.RefreshUserTemplates(secondPath);
            manager = OpenManager(dialog);
            Click(manager, "DeleteUserTemplateButton");
            ClickOwnedDialogButton(manager, "Delete User Template", "Cancel");
            Require(File.Exists(secondPath), "Cancelling Delete must retain the selected duplicate");
            Click(manager, "DeleteUserTemplateButton");
            renamed.Description = "New external notes";
            service.SaveToFile(renamed, secondPath);
            ClickOwnedDialogButton(manager, "Delete User Template", "Delete");
            ClickOwnedDialogButton(manager, "Template Library", "OK");
            Require(File.Exists(secondPath) && service.LoadFromFile(secondPath).Description == renamed.Description,
                "A changed file must survive stale deletion confirmation");
            Click(manager, "DeleteUserTemplateButton");
            ClickOwnedDialogButton(manager, "Delete User Template", "Delete");
            Click(manager, "CloseButton");
            Require(!File.Exists(secondPath) && File.ReadAllText(firstPath) == firstJson,
                "Delete must target the selected duplicate path and preserve its peer");
            dialog.RefreshUserTemplates(importedPath);
            File.Delete(importedPath);
            InvokePrivateHandler(dialog, "OnApplyUserTemplateClicked");
            Require(dialog.GetSelectedUserTemplate()?.FilePath == firstPath &&
                    dialog.OwnedWindows.Single().Title == "Apply User Template Failed" && donor.DetectorRadiusMm == 42.75,
                "A missing selected file should report the failure and refresh without applying another file");
            ClickOwnedDialogButton(dialog, "Apply User Template Failed", "OK");
            File.Delete(malformedPath);
            manager = OpenManager(dialog);
            Click(manager, "RefreshLibrary");
            WaitUntil(() => !dialog.ScanningLibrary, "Manager refresh");
            Click(manager, "CloseButton");
            Require(!issues.IsVisible, "Refresh must clear resolved library warnings");

            dialog.SelectedSection = SetupSection.Source;
            var matrixMaterial = new CustomMaterialDefinition("shared_matrix", "Carbon Matrix", 0.9, "Sample",
                new[] { new MaterialElementFraction("C", 100) });
            donor.CustomMaterials.Add(matrixMaterial);
            donor.MatrixMaterial = matrixMaterial.Id;
            donor.StandoffDistanceMm = 32;
            var source = donor.ExportSetupTemplate(SetupTemplateScope.Source, "Shared source", "Source geometry",
                "Ada Chen", new[] { "source" });
            Require(source.CustomMaterials.Single().Id == matrixMaterial.Id,
                "Source template must bundle its referenced matrix material");
            donor.StandoffDistanceMm = 21;
            CheckImportedScope(dialog, source);
            Require(donor.StandoffDistanceMm == 21, "Import must leave working source parameters alone");
            Click(dialog, "ApplyUserTemplateButton");
            ResultReviewRegression.Respond(dialog, true);
            Require(donor.StandoffDistanceMm == 32 && donor.DetectorRadiusMm == 42.75,
                "Source apply must restore the saved source parameter and preserve the detector");

            dialog.SelectedSection = SetupSection.Environment;
            var shieldMaterial = new CustomMaterialDefinition("shared_shield", "Borated Lead", 9.2, "Shielding",
                new[] { new MaterialElementFraction("Pb", 90), new MaterialElementFraction("B", 10) });
            donor.CustomMaterials.Add(shieldMaterial);
            donor.EnvironmentCustomObjects.Add(new EnvironmentCustomObject
            {
                Id = "shared_sleeve",
                Name = "Borated Sleeve",
                Shape = EnvironmentObjectShapes.Tube,
                MaterialId = shieldMaterial.Id,
                InnerRadiusMm = 60,
                OuterRadiusMm = 75,
                HeightMm = 90,
                XMm = 250
            });
            var environment = donor.ExportSetupTemplate(SetupTemplateScope.Environment,
                "Shared environment", "A movable shield", "Ada Chen", new[] { "shielding", "bench" });
            var selectedEnvironment = CheckImportedScope(dialog, environment);
            var tip = ToolTip.GetTip(options) as TextBlock;
            Require(tip?.Text is { } details && details.Contains("Ada Chen") && details.Contains("A movable shield") &&
                    details.Contains("shielding, bench") && details.Contains("Borated Lead"),
                "Selected template tooltip must show attribution, notes, tags, and bundled materials");
            Click(dialog, "CancelButton");

            var localMaterial = new CustomMaterialDefinition(shieldMaterial.Id, "Local Steel", 7.8, "Shielding",
                new[] { new MaterialElementFraction("Fe", 100) });
            liveVm.CustomMaterials.Add(localMaterial);
            int materialCount = liveVm.CustomMaterials.Count;
            double liveRadius = liveVm.DetectorRadiusMm;
            double liveStandoff = liveVm.StandoffDistanceMm;

            foreach (bool save in new[] { false, true })
            {
                var recipient = new ExperimentSetupDialog(liveVm, SetupSection.Environment) { TemplatesDirectoryOverride = root };
                recipient.Show();
                recipient.RefreshUserTemplates(selectedEnvironment.FilePath);
                var selectedDoc = recipient.LoadLibraryTemplate(recipient.GetSelectedUserTemplate()!);
                Require(selectedDoc.Environment?.CustomObjects.Single().Id == "shared_sleeve" &&
                        recipient.WorkingViewModel.AnalyzeTemplateMaterialConflicts(selectedDoc).HasConflicts,
                    "Shared environment should carry its custom object and detect the conflicting workspace material");
                var abort = recipient.ApplyTemplateToWorkingCopy(selectedDoc);
                Require(abort.AbortedDueToMaterialConflicts && recipient.WorkingViewModel.EnvironmentCustomObjects.Count == 0,
                    "Unresolved material conflict must leave the working Environment intact");
                InvokePrivateHandler(recipient, "OnApplyUserTemplateClicked");
                ClickOwnedDialogButton(recipient, "Resolve Custom Material Conflicts", "Cancel");
                Require(recipient.WorkingViewModel.EnvironmentCustomObjects.Count == 0 &&
                        recipient.WorkingViewModel.CustomMaterials.Count == materialCount,
                    "Canceling the material conflict prompt must leave the working setup intact");

                liveVm.IsRunning = true;
                Require(!recipient.ApplyTemplateToWorkingCopy(selectedDoc).Succeeded &&
                        !recipient.FindControl<Button>("ApplyUserTemplateButton")!.IsEnabled,
                    "The live edit lock must block scoped apply");
                liveVm.IsRunning = false;
                InvokePrivateHandler(recipient, "OnApplyUserTemplateClicked");
                ClickOwnedDialogButton(recipient, "Resolve Custom Material Conflicts", "Import Copy");
                var review = ResultReviewRegression.Review(recipient);
                var detailsText = review.FindControl<TextBlock>("Details")!.Text!;
                Require(detailsText.Contains("shared_shield → ") && detailsText.Contains("Borated Sleeve") &&
                        !recipient.WorkingViewModel.EnvironmentCustomObjects.Any() &&
                        recipient.WorkingViewModel.CustomMaterials.Count == materialCount,
                    "Conflict review must disclose rewritten references without mutating the draft");
                ResultReviewRegression.Respond(recipient, true);
                string copyId = recipient.WorkingViewModel.EnvironmentCustomObjects.Single().MaterialId;
                Require(copyId != shieldMaterial.Id &&
                        recipient.WorkingViewModel.CustomMaterials.Single(m => m.Id == copyId).DensityGcm3 == 9.2 &&
                        liveVm.EnvironmentCustomObjects.Count == 0 && liveVm.CustomMaterials.Count == materialCount,
                    "The custom object must reference the copied material in the working setup until Save");

                if (save)
                {
                    liveVm.IsRunning = true;
                    InvokePrivateHandler(recipient, "OnSaveClicked");
                    Require(!recipient.IsCommitted && liveVm.EnvironmentCustomObjects.Count == 0,
                        "Save must respect a live edit lock acquired after apply");
                    liveVm.IsRunning = false;
                }
                InvokePrivateHandler(recipient, save ? "OnSaveClicked" : "OnCancelClicked");
                Require(recipient.IsCommitted == save && liveVm.CustomMaterials.Any(m => m.Id == copyId) == save &&
                        liveVm.EnvironmentCustomObjects.Count == (save ? 1 : 0) &&
                        (!save || liveVm.EnvironmentCustomObjects.Single().MaterialId == copyId) &&
                        liveVm.CustomMaterials.Single(m => m.Id == shieldMaterial.Id).DensityGcm3 == 7.8 &&
                        liveVm.DetectorRadiusMm == liveRadius && liveVm.StandoffDistanceMm == liveStandoff,
                    "Cancel must discard both changes and Save must commit both, preserving unrelated live settings");
            }
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        SetupTemplateSummary CheckImportedScope(ExperimentSetupDialog setup, SetupTemplateDocument document)
        {
            string sharedJson = service.Serialize(document);
            var (saved, path) = setup.ImportLibraryTemplate(sharedJson);
            var selected = setup.GetSelectedUserTemplate()!;
            Require(saved.Scope == document.Scope && selected.FilePath == path &&
                    JsonNode.DeepEquals(JsonNode.Parse(sharedJson), JsonNode.Parse(setup.ExportLibraryTemplate(selected))),
                $"Import and Export Selected must round-trip the complete {document.Scope} library document");
            return selected;
        }
    }

    private static TemplateManagerDialog OpenManager(ExperimentSetupDialog setup)
    {
        Click(setup, "ManageUserTemplatesButton");
        return setup.OwnedWindows.OfType<TemplateManagerDialog>().Single();
    }

    private static void Click(Window owner, string name)
    {
        var button = owner.FindControl<Button>(name)!;
        Require(button.IsEffectivelyEnabled && button.IsVisible, $"Unavailable button {name}");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickOwnedDialogButton(Window owner, string title, string button)
    {
        var prompt = owner.OwnedWindows.Single(window => window.Title == title);
        var control = ((Control)prompt.Content!).GetLogicalDescendants().OfType<Button>()
            .Single(candidate => (string?)candidate.Content == button);
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void CheckSharedFileOpening()
    {
        string root = Path.Combine(Path.GetTempPath(), $"GammaSandbox shared files {Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var service = new SetupTemplateService();
        var donor = new MainViewModel(isWorkingCopy: true) { DetectorRadiusMm = 45 };
        string shared = Path.Combine(root, "Detector Model.GSX.JSON");
        var doc = donor.ExportSetupTemplate(SetupTemplateScope.Detector, "Opened detector");
        service.SaveToFile(doc, shared);
        string legacy = Path.Combine(root, "Legacy detector.json");
        File.WriteAllText(legacy, donor.SaveDetectorConfiguration());
        string malformed = Path.Combine(root, "Malformed.gsx.json");
        File.WriteAllText(malformed, "{ bad");
        string unsupported = Path.Combine(root, "Unsupported.gsx.json");
        var future = JsonNode.Parse(File.ReadAllText(shared))!;
        future["SchemaVersion"] = 250;
        File.WriteAllText(unsupported, future.ToJsonString());
        string wrongSuffix = Path.Combine(root, "Versioned.json");
        File.Copy(shared, wrongSuffix);

        var main = new GammaSandbox.MainWindow();
        var live = (MainViewModel)main.DataContext!;
        try
        {
            main.Show();
            Require(GammaSandbox.Program.GetStartupTemplatePath(new[] { shared }) == shared &&
                    GammaSandbox.Program.GetStartupTemplatePath(Array.Empty<string>()) == null &&
                    GammaSandbox.Program.GetStartupTemplatePath(new[] { "--test-ipc" }) == null &&
                    GammaSandbox.Program.GetStartupTemplatePath(new[] { shared, legacy }) == null &&
                    GammaSandbox.Program.IsIpcTestRequested(new[] { "--test-ipc", shared }),
                "Startup must consume one path as passed by the OS and preserve leading --test-ipc");
            var firstStartup = main.OpenSharedTemplateAtStartupAsync(shared);
            ResultReviewRegression.Respond(main, true);
            Complete(firstStartup);
            Require(live.DetectorRadiusMm == 45, "Startup must apply a versioned file from a path containing spaces");
            live.DetectorRadiusMm = 36;
            foreach (var (path, reason) in new[]
            {
                (Path.Combine(root, "Missing.gsx.json"), "Could not find"),
                (malformed, "Invalid JSON"),
                (unsupported, "Unsupported template schema version 250"),
                (wrongSuffix, "requires a .gsx.json file"),
                (legacy, "File > Open setup file")
            })
            {
                var opening = main.OpenSharedTemplateAtStartupAsync(path);
                VerifyOpenError(main, path, reason);
                Complete(opening);
                Require(live.DetectorRadiusMm == 36, "Invalid startup input must preserve the live setup");
            }

            using var sharedItem = GetStorageFile(main, shared);
            using var legacyItem = GetStorageFile(main, legacy);
            live.IsContinuousAcquiring = true;
            RaiseDrop(main, sharedItem);
            Require(live.DetectorRadiusMm == 36, "Acquisition must block file drop on the main window");
            live.IsContinuousAcquiring = false;
            RaiseDrop(main, sharedItem, legacyItem);
            Require(live.DetectorRadiusMm == 36, "A drop with multiple files must be ignored");
            RaiseDrop(main, legacyItem);
            VerifyOpenError(main, legacy, "File > Open setup file");
            var paused = new PausedAcquisition(live);
            var startup = main.OpenSharedTemplateAtStartupAsync(shared);
            ResultReviewRegression.Respond(main, false);
            Complete(startup);
            paused.ExpectRetained("startup cancellation");
            RaiseDrop(main, sharedItem);
            ResultReviewRegression.Respond(main, false);
            paused.ExpectRetained("main drop cancellation");
            Require(live.DetectorRadiusMm == 36, "Cancelled startup/drop leaked detector edits");
            RaiseDrop(main, sharedItem);
            ResultReviewRegression.Respond(main, true);
            WaitFor(() => live.DetectorRadiusMm == 45);
            Require(live.StatusText.Contains("Opened detector"), "Main window drop must use the interactive load workflow");
            paused.ExpectCleared("main detector drop");
            live.DetectorRadiusMm = 37;
            var openingLegacy = main.OpenSetupTemplateAsync(legacyItem, sharedOnly: false);
            ResultReviewRegression.Respond(main, true);
            Complete(openingLegacy);
            Require(live.DetectorRadiusMm == 45, "File > Open setup file must still accept legacy detector JSON");

            live.DetectorRadiusMm = 38;
            paused = new PausedAcquisition(live);
            var dialog = new ExperimentSetupDialog(live, SetupSection.Detector) { TemplatesDirectoryOverride = Path.Combine(root, "library") };
            dialog.Show();
            try
            {
                live.IsContinuousAcquiring = true;
                RaiseDrop(dialog, sharedItem);
                Require(dialog.WorkingViewModel.DetectorRadiusMm == 38, "The live acquisition lock must block Experiment Setup drops");
                live.IsContinuousAcquiring = false;
                RaiseDrop(dialog, legacyItem);
                VerifyOpenError(dialog, legacy, "File > Open setup file");
                RaiseDrop(dialog, sharedItem);
                ResultReviewRegression.Respond(dialog, false);
                Require(dialog.WorkingViewModel.DetectorRadiusMm == 38, "Cancel must preserve the pre-drop draft");
                RaiseDrop(dialog, sharedItem);
                ResultReviewRegression.Respond(dialog, true);
                WaitFor(() => dialog.WorkingViewModel.DetectorRadiusMm == 45);
                Require(live.DetectorRadiusMm == 38, "A dropped template must apply only to the Experiment Setup working copy");
                paused.ExpectRetained("Setup detector drop");
                dialog.WorkingViewModel.DetectorRadiusMm = 39;
                var wrong = dialog.OpenScopedTemplateFileAsync(sharedItem, sharedOnly: false, SetupTemplateScope.Source);
                VerifyOpenError(dialog, shared, "Expected a Source template");
                Complete(wrong);
                Require(dialog.WorkingViewModel.DetectorRadiusMm == 39, "Wrong scope changed the draft");
                var legacyLoad = dialog.OpenScopedTemplateFileAsync(legacyItem, sharedOnly: false, SetupTemplateScope.Detector);
                ResultReviewRegression.Respond(dialog, true);
                Complete(legacyLoad);
                Require(dialog.WorkingViewModel.DetectorRadiusMm == 45, "The scoped Detector picker must still accept legacy JSON");
                var imported = dialog.ImportLibraryTemplate(File.ReadAllText(legacy));
                Require(imported.SavedDocument.Scope == SetupTemplateScope.Detector &&
                        imported.FilePath.EndsWith(".gsx.json", StringComparison.Ordinal),
                    "Import to Library must still convert legacy detector JSON");
                InvokePrivateHandler(dialog, "OnCancelClicked");
                Require(!dialog.IsCommitted && live.DetectorRadiusMm == 38, "Cancel must discard the dropped template");
                paused.ExpectRetained("Setup detector drop then Cancel");
            }
            finally
            {
                if (dialog.IsVisible) dialog.Close();
            }

            string physicsPath = Path.Combine(root, "Physics.gsx.json");
            donor.CorrelatedGamma = !live.CorrelatedGamma;
            service.SaveToFile(donor.ExportSetupTemplate(SetupTemplateScope.Physics, "Physics change"), physicsPath);
            using var physicsFile = GetStorageFile(main, physicsPath);
            var physicsDialog = new ExperimentSetupDialog(live, SetupSection.Physics);
            GuiBaselineCapture.ShowOffscreen(physicsDialog, new Size(1040, 620));
            var physicsLoad = physicsDialog.OpenScopedTemplateFileAsync(physicsFile, sharedOnly: false, SetupTemplateScope.Physics);
            ResultReviewRegression.Respond(physicsDialog, true);
            Complete(physicsLoad);
            Require(physicsDialog.WorkingViewModel.Physics == donor.Physics && live.Physics != donor.Physics,
                "A scoped physics load must update only the draft");
            paused.ExpectRetained("Setup physics file");
            physicsDialog.RefreshValidation();
            Require(physicsDialog.PendingImpact is { Changes.Physics: true, ClearsSpectrum: true, ClearsPendingTarget: true },
                "Scoped physics file did not forecast a transactional reset");
            InvokePrivateHandler(physicsDialog, "OnSaveClicked");
            ResultReviewRegression.Respond(physicsDialog, true);
            Require(physicsDialog.IsCommitted && live.Physics == donor.Physics, "Setup did not commit the physics file");
            paused.ExpectCleared("Setup physics file then Save");

            live.CorrelatedGamma = !donor.CorrelatedGamma;
            paused = new PausedAcquisition(live);
            var physicsDraft = live.CreateConfigurationWorkingCopy();
            physicsDraft.Physics = donor.Physics;
            var physicsImpact = live.PrepareConfiguration(physicsDraft).Impact!;
            var cancelled = main.OpenSetupTemplateAsync(physicsFile, sharedOnly: false);
            ResultReviewRegression.Respond(main, false);
            Complete(cancelled);
            paused.ExpectRetained("File menu physics cancellation");
            var changedFile = main.OpenSharedTemplateAtStartupAsync(physicsPath);
            ResultReviewRegression.Review(main);
            File.AppendAllText(physicsPath, " ");
            ResultReviewRegression.Respond(main, true);
            Complete(changedFile);
            Require(live.Physics != donor.Physics && live.StatusText.Contains("Reopen"), "An edited file was applied after review");
            paused.ExpectRetained("file changed during review");
            var applying = main.OpenSetupTemplateAsync(physicsFile, sharedOnly: false);
            ResultReviewRegression.Respond(main, true);
            Complete(applying);
            Require(live.Physics == donor.Physics, "File menu did not apply physics");
            paused.ExpectCleared("File menu physics load");
            ConfigurationImpactRegression.CheckOutcome(live, physicsImpact, "File menu physics");

            CheckFileEdit("background", SetupTemplateScope.Acquisition, draft => draft.RoiBackgroundWidthChannels += 3,
                before => before.ExpectRetained("File menu ROI background", recalculate: true));
            CheckFileEdit("resolution", SetupTemplateScope.Detector, draft => draft.CoeffA += 0.01,
                before => before.ExpectRetained("File menu resolution", broaden: true));
            CheckFileEdit("seed", SetupTemplateScope.Acquisition, draft => draft.Seed++,
                before => before.ExpectCleared("File menu seed"));

            void CheckFileEdit(string name, SetupTemplateScope scope, Action<MainViewModel> edit, Action<PausedAcquisition> check)
            {
                var before = new PausedAcquisition(live);
                var draft = live.CreateConfigurationWorkingCopy();
                edit(draft);
                var predicted = live.PrepareConfiguration(draft).Impact!;
                string path = Path.Combine(root, name + ".gsx.json");
                service.SaveToFile(draft.ExportSetupTemplate(scope, name), path);
                using var file = GetStorageFile(main, path);
                var opening = main.OpenSetupTemplateAsync(file, sharedOnly: false);
                var prompt = ResultReviewRegression.Review(main);
                Require(Equals(prompt.FindControl<Button>("ConfirmButton")!.Content, "Apply to current setup"),
                    "File review should identify its live destination");
                ResultReviewRegression.Respond(main, true);
                Complete(opening);
                Require(!live.CreateConfigurationSnapshot().HasAnyChanges(draft.CreateConfigurationSnapshot()),
                    $"File menu {name} load must apply only the intended change");
                check(before);
                ConfigurationImpactRegression.CheckOutcome(live, predicted, "File menu " + name);
            }
        }
        finally
        {
            main.Close();
            Directory.Delete(root, recursive: true);
        }

        static IStorageFile GetStorageFile(Window window, string path)
        {
            var lookup = window.StorageProvider.TryGetFileFromPathAsync(path);
            Complete(lookup);
            return lookup.Result ?? throw new Exception($"Could not find test file {path}");
        }

        static void RaiseDrop(Window window, params IStorageFile[] files)
        {
            Require(DragDrop.GetAllowDrop(window), "Window must accept native drop events");
            // The public event constructor uses IDataObject and adapts it to DataTransfer.
#pragma warning disable CS0618
            var data = new DataObject();
            data.Set(DataFormats.Files, files);
            var args = new DragEventArgs(DragDrop.DropEvent, data, window, default, KeyModifiers.None)
            {
                DragEffects = DragDropEffects.Copy
            };
#pragma warning restore CS0618
            Require(args.DataTransfer.TryGetFiles()?.Length == files.Length, "Synthetic drop must carry every test file");
            window.RaiseEvent(args);
            Require(args.Handled, "Window must handle a routed file drop");
        }

        static void VerifyOpenError(Window window, string path, string reason)
        {
            WaitFor(() => window.OwnedWindows.Any());
            var prompt = window.OwnedWindows.Single();
            var displayed = ((Control)prompt.Content!).GetLogicalDescendants().OfType<TextBlock>()
                .Select(block => block.Text ?? string.Empty).ToArray();
            Require(displayed.Any(value => value.Contains(path)) &&
                    displayed.Any(value => value.Contains(reason, StringComparison.OrdinalIgnoreCase)),
                $"Open error must identify {path} and explain {reason}");
            ClickOwnedDialogButton(window, "Open Setup Template Failed", "OK");
        }

        static void Complete(Task task)
        {
            WaitFor(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        static void WaitFor(Func<bool> condition)
        {
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(5);
            }
            Require(condition(), "Timed out waiting for file-opening workflow");
        }
    }

    private static void CheckMainWindowFileMenuAndPickerHelpers()
    {
        var window = new GammaSandbox.MainWindow();
        var vm = window.DataContext as MainViewModel;
        if (vm == null) throw new Exception("MainWindow.DataContext must be MainViewModel");

        var saveMenuItem = window.FindControl<MenuItem>("SaveSetupTemplateMenuItem");
        var loadMenuItem = window.FindControl<MenuItem>("LoadSetupTemplateMenuItem");
        if (saveMenuItem == null || !string.Equals(saveMenuItem.Header?.ToString(), "Save setup file as… (.gsx.json)", StringComparison.Ordinal))
            throw new Exception("MainWindow File menu must identify committed .gsx.json saves");
        if (loadMenuItem == null || !string.Equals(loadMenuItem.Header?.ToString(), "Open setup file… (.gsx.json)", StringComparison.Ordinal))
            throw new Exception("MainWindow File menu must identify .gsx.json opens");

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
            "ManageUserTemplatesButton",
            "TemplateFilesButton",
            "ImportUserTemplateButton",
            "SaveDetectorButton",
            "LoadDetectorButton"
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
