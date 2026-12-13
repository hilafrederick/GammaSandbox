using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;

namespace ExperimentSetupTransactionalRegression;

internal static class EnvironmentMaterialsRegression
{
    private sealed class TestSetup(MainViewModel vm) : ExperimentSetupDialog(vm, SetupSection.Environment)
    {
        internal string? Copied;
        protected override Task CopyMaterialIdAsync(string id)
        {
            Copied = id;
            return Task.CompletedTask;
        }
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Use a new directory for Setup captures.");
            Directory.CreateDirectory(output);
        }
        var original = Application.Current!.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var size in new[] { new Size(1040, 620), new Size(1280, 840) })
            {
                Application.Current.RequestedThemeVariant = theme;
                Exercise(output, theme, size, assignments: true);
                Exercise(output, theme, size, assignments: false);
            }
        }
        finally { Application.Current.RequestedThemeVariant = original; }
        Console.WriteLine("PASS fitted placement, cancellation, generated objects, issue routing, both previews, unchanged transport, assignment links, deletion guards and relative amounts.");
    }

    private static void Exercise(string? output, ThemeVariant theme, Size size, bool assignments)
    {
        var live = new MainViewModel { StandoffDistanceMm = 0.5 };
        live.ColorSettings.ApplyPreset(theme == ThemeVariant.Light ? DisplayThemePreset.DarkObsidian : DisplayThemePreset.LightLaboratory);
        if (!assignments)
        {
            foreach (var obj in new[] { live.AddCustomObject(EnvironmentObjectShapes.Box)!, live.AddCustomObject()! })
            {
                obj.Name = "Shield";
                obj.XMm = obj.Shape == EnvironmentObjectShapes.Box ? 120 : -120;
                obj.YMm = obj.ZMm = 0;
            }
        }
        var liveBefore = live.CreateConfigurationSnapshot();
        var setup = new TestSetup(live) { RequestedThemeVariant = theme };
        GuiBaselineCapture.ShowOffscreen(setup, size);
        var vm = setup.WorkingViewModel;
        T Get<T>(string name) where T : Control => setup.FindControl<T>(name)!;
        var schematic = Get<DetectorSchematicControl>("DialogSchematicPreview");
        var scene = Get<EventDisplay3DControl>("Dialog3DPreview");
        var save = Get<Button>("SaveButton");
        var visibility = Get<CheckBox>("ObjectPreviewCheckBox");
        var selector = Get<ComboBox>("EnvironmentAccessoryComboBox");
        var list = Get<ListBox>("CustomObjectsList");
        bool compact = size.Width == 1040;
        string Status() => Get<TextBlock>("ValidationStatus").Text!;
        string Input() => JsonSerializer.Serialize(vm.CreateSimulationConfig());
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            setup.RefreshValidation();
            setup.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
        void Click(string name)
        {
            var button = Get<Button>(name);
            Check(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, $"Unavailable {name} · {Status()}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        void Toggle(bool visible)
        {
            visibility.IsChecked = visible;
            Click(visibility.Name!);
        }
        void Show(SetupSection section)
        {
            setup.SelectedSection = section;
            Pump();
        }
        void Capture(string name, TopLevel? root = null)
        {
            Pump();
            if (output == null) return;
            root ??= setup;
            root.UpdateLayout();
            var content = (Control)root.Content!;
            if (root == setup) Check(content.Bounds.Size == size, $"Unexpected size for {name}");
            using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
            image.Render(content);
            image.Save(Path.Combine(output, $"{name}-{theme}-{size.Width}x{size.Height}.png"));
        }
        byte[] Pixels(Control control)
        {
            using var image = new RenderTargetBitmap(PixelSize.FromSize(control.Bounds.Size, 1), new Vector(96, 96));
            image.Render(control);
            using var stream = new MemoryStream();
            image.Save(stream);
            return stream.ToArray();
        }
        void Follow(string id, string field)
        {
            Click("ShowErrorsButton");
            var menu = (MenuFlyout)typeof(ExperimentSetupDialog).GetField("_problemList", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(setup)!;
            var issue = menu.Items.OfType<MenuItem>().First(i => i.Tag is ConfigurationIssue q && q.CustomObjectId == id && q.Property == field);
            issue.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
        }
        void Reveal(string name)
        {
            Get<Control>(name).BringIntoView();
            Pump();
        }
        try
        {
            if (assignments)
            {
                var enclosure = Get<ComboBox>("EnvironmentPresetComboBox");
                void SelectEnclosure(string id)
                {
                    enclosure.SelectedItem = enclosure.Items.OfType<EnvironmentPreset>().Single(p => p.Id == id);
                    if (setup.OwnedWindows.Any()) Respond(setup, true);
                    Pump();
                    Check(vm.EnvironmentPresetId == id && Get<Button>("SaveButton").IsEnabled, $"Enclosure {id} · {Status()}");
                }
                void CheckLink(string id, string field, string target)
                {
                    Show(SetupSection.Materials);
                    var before = Input();
                    vm.SelectedMaterialLibraryEntry = vm.FilteredMaterialLibrary.Single(e => e.Id == id);
                    Pump();
                    var button = Get<Button>("MaterialUsesButton");
                    var menu = (MenuFlyout)button.Flyout!;
                    menu.ShowAt(button);
                    Pump();
                    var link = menu.Items.OfType<MenuItem>().Single(i => i.Tag is MaterialAssignment a && a.Field == field);
                    link.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    menu.Hide();
                    Pump();
                    Check(setup.GetLogicalDescendants().OfType<Control>().Any(c => Equals(c.Tag, target) && c.IsFocused) &&
                        Input() == before, $"Wrong assignment destination or modified setup · {field} → {target}");
                }
                var add = Get<Button>("AddObjectButton");
                add.BringIntoView();
                Pump();
                add.Flyout!.ShowAt(add);
                Pump();
                var shapes = ((MenuFlyout)add.Flyout).Items.OfType<MenuItem>().ToArray();
                Check(shapes.Length == 6 && shapes.All(i => i.IsEffectivelyVisible), "Add menu items inaccessible");
                Capture("shapes", TopLevel.GetTopLevel(shapes[0]));
                add.Flyout.Hide();
                SelectEnclosure("lead_brick_cave");
                Check(vm.EnvironmentCustomObjects.Count(o => o.IsPresetObject) >= 18, "Missing cave objects");
                Reveal("CustomObjectsList");
                Capture("generated");
                SelectEnclosure("counting_room");
                Reveal("EnvironmentPresetComboBox");
                Capture("room");
                CheckLink("G4_CONCRETE", nameof(vm.SelectedWallMaterialItem), nameof(vm.SelectedWallMaterialItem));
                SelectEnclosure("lead_shield");
                vm.IsGradedShieldEnabled = true;
                vm.SelectedAtmosphereIndex = 1;
                Reveal("EnvironmentPresetComboBox");
                Capture("liners");
                CheckLink("G4_Cu", nameof(vm.SelectedCopperLinerMaterialItem), nameof(vm.SelectedCopperLinerMaterialItem));
                vm.AddCustomMaterial();
                var stored = vm.SelectedCustomMaterial!;
                vm.MatrixMaterial = stored.Id;
                vm.DeleteCustomMaterial();
                Check(vm.CustomMaterials.Contains(stored), "Inactive assignment lost its definition");
                CheckLink(stored.Id, nameof(vm.SelectedMatrixMaterialItem), nameof(vm.SelectedSourceGeometryIndex));
                vm.SelectedSourceGeometryIndex = 1;
                vm.MatrixMaterial = stored.Id;
                CheckLink(stored.Id, nameof(vm.SelectedMatrixMaterialItem), nameof(vm.SelectedMatrixMaterialItem));
                Click("CancelButton");
                return;
            }

            var obstacle = live.EnvironmentCustomObjects[0];
            var other = live.EnvironmentCustomObjects[1];
            var box = vm.EnvironmentCustomObjects.Single(o => o.Id == obstacle.Id);
            var cylinder = vm.EnvironmentCustomObjects.Single(o => o.Id == other.Id);
            vm.SelectedCustomObject = box;
            Pump();
            Check(!setup.HasUnsavedDraft() && save.IsEnabled, "Initial objects invalid · " + Status());
            Capture("environment");
            Reveal("CustomObjectInspector");
            string transport = Input();
            foreach (bool threeD in new[] { false, true })
            {
                if (compact) Click("SwitchPaneButton");
                Click(threeD ? "Preview3DButton" : "Preview2DButton");
                Control view = threeD ? scene : schematic;
                string suffix = threeD ? "3d" : "2d";
                Check(schematic.ObjectFilter == scene.ObjectFilter && scene.ObjectFilter.IsSelected(box), "Preview selection detached");
                Capture("selected-" + suffix);
                var selected = Pixels(view);
                if (compact) Click("SwitchPaneButton");
                Toggle(false);
                if (compact) Click("SwitchPaneButton");
                Check(!scene.ObjectFilter.Shows(box) && schematic.ObjectFilter == scene.ObjectFilter &&
                    !selected.SequenceEqual(Pixels(view)), "Visibility failed to redraw " + suffix);
                Capture("hidden-" + suffix);
                if (compact) Click("SwitchPaneButton");
                Toggle(true);
                list.SelectedItem = cylinder;
                Pump();
                if (compact) Click("SwitchPaneButton");
                Check(scene.ObjectFilter.IsSelected(cylinder) && !selected.SequenceEqual(Pixels(view)),
                    "Selection failed to move the highlight in " + suffix);
                if (compact) Click("SwitchPaneButton");
                list.SelectedItem = box;
                Pump();
                Check(Input() == transport && !setup.HasUnsavedDraft(), "Visibility or selection changed transport or the draft");
            }
            var enabled = Get<CheckBox>("CustomObjectEnabledCheckBox");
            enabled.IsChecked = false;
            Click(enabled.Name!);
            Check(!box.IsEnabled && !visibility.IsEnabled && !scene.ObjectFilter.Shows(box) && Input() != transport,
                "Disabling did not change the simulated object");
            enabled.IsChecked = true;
            Click(enabled.Name!);
            Check(box.IsEnabled && visibility.IsEnabled && Input() == transport, "Re-enabling changed the experiment");
            Toggle(false);
            box.XMm = 0;
            vm.SelectedCustomObject = cylinder;
            Pump();
            Reveal("CustomObjectsList");
            Check(!save.IsEnabled && list.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                    t.DataContext == box && t.Text?.Contains("issue") == true), "Missing unselected object issue");
            Capture("overlap");
            Follow(box.Id, nameof(MainViewModel.EnvironmentCustomObjects));
            Check(vm.SelectedCustomObject == box && scene.ObjectFilter.IsSelected(box) && scene.ObjectFilter.Shows(box) &&
                setup.GetLogicalDescendants().OfType<TextBox>().Any(t => Equals(t.Tag, "SelectedCustomObject.XMm") && t.IsFocused),
                "Overlap did not reveal the offending ID and X position");
            Capture("position");
            var position = setup.GetLogicalDescendants().OfType<TextBox>().First(t => t.IsFocused);
            var viewport = Get<ScrollViewer>("EditorPane");
            var top = position.TranslatePoint(default, viewport)!.Value.Y;
            Check(top >= -1 && top + position.Bounds.Height <= viewport.Bounds.Height + 1,
                $"Focused X outside viewport · top {top}, height {position.Bounds.Height}, available {viewport.Bounds.Height}");
            if (compact) Click("SwitchPaneButton");
            Click("Preview2DButton");
            Capture("clash-2d");
            Click("Preview3DButton");
            Check(scene.ObjectFilter.IsSelected(box) && scene.ObjectFilter.Shows(box), "Lost the clashing object in 3D");
            Capture("clash-3d");
            Click("Preview2DButton");
            if (compact) Click("SwitchPaneButton");
            double correctedX = obstacle.XMm + 10;
            position.Text = correctedX.ToString();
            Pump();
            Check(box.XMm == correctedX && save.IsEnabled, "Editing X did not resolve the clash");
            Capture("corrected");
            box.MaterialId = "unknown_external_material";
            vm.SelectedCustomObject = cylinder;
            Pump();
            Check(!save.IsEnabled && live.PrepareConfiguration(vm).Impact == null, "Unresolved object material accepted");
            Follow(box.Id, nameof(MainViewModel.SelectedCustomObjectMaterialItem));
            Check(vm.SelectedCustomObject == box && Get<ComboBox>("CustomObjectMaterialComboBox").IsFocused &&
                Get<Border>("UnresolvedCustomObjectMaterialBanner").IsVisible, "Missing material did not reveal the correct picker");
            Capture("unresolved");
            var picker = Get<ComboBox>("CustomObjectMaterialComboBox");
            Check(picker.SelectedItem == null && picker.SelectionBoxItem == null &&
                !picker.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "Lead (Pb)"),
                $"Unresolved material displays a fallback · selected {picker.SelectedIndex}, displayed {picker.SelectionBoxItem}, stored {box.MaterialId}");
            box.MaterialId = obstacle.MaterialId;
            Pump();
            Check(save.IsEnabled, "Corrected placement or material remains invalid · " + Status());

            Show(SetupSection.Materials);
            // A long recipe must scroll independently of the preview and headings.
            vm.DuplicateCustomMaterial();
            var copy = vm.SelectedCustomMaterial!;
            for (int i = 0; i < 10; i++) vm.AddElementToCustomMaterial();
            Pump();
            var scroller = Get<ScrollViewer>("CompositionScroll");
            scroller.ScrollToEnd();
            Capture("long-composition");
            Check(save.IsEnabled && Get<TextBlock>("CompositionPreview").Text!.Contains("%"), "Invalid default element or hidden preview · " + Status());
            Check(scroller.Offset.Y > 0 && scroller.Viewport.Height > 35 && Get<ScrollViewer>("MaterialEditorScroll").Offset.Y == 0,
                $"Long recipe pushed out the totals · {scroller.Offset}, {scroller.Viewport}, {scroller.Extent}");
            Click("DeleteMaterialButton");
            Respond(setup, false);
            Check(vm.CustomMaterials.Contains(copy), "Cancelled delete removed an unused material");
            Click("DeleteMaterialButton");
            Respond(setup, true);
            Check(!vm.CustomMaterials.Contains(copy), "Confirmed delete retained an unused material");
            vm.AddCustomMaterial();
            var material = vm.SelectedCustomMaterial!;
            string id = material.Id = "Fixture_" + Guid.NewGuid().ToString("N");
            material.Name = "Custom shield alloy";
            material.AddElement(new MaterialElementFraction("Cu", 3));
            material.Elements[0].MassFractionPercent = 1;
            box.MaterialId = id;
            cylinder.MaterialId = id;
            vm.WindowMaterial = id;
            Pump();
            var preview = Get<TextBlock>("CompositionPreview");
            Check(save.IsEnabled && preview.Text!.Contains("25%") && preview.Text.Contains("75%") &&
                material.TotalFractionPercent == 4 && live.PrepareConfiguration(vm).Candidate!.CustomMaterials.Single(m => m.Id == id)
                    .Elements[0].MassFractionPercent == 25, "Relative preview differs from validated candidate · " + Status());
            Capture("amounts");
            Click("CopyMaterialIdButton");
            Check(setup.Copied == id, "Incorrect custom ID copied");
            var amount = setup.GetLogicalDescendants().OfType<TextBox>().First(t =>
                t.DataContext == material.Elements[0] && Equals(t.Tag, "MassFractionPercent"));
            amount.Text = "unfinished";
            Pump();
            Check(!save.IsEnabled && !preview.Text!.Contains("25%") && setup.PendingImpact == null, "Invalid text showed stale percentages");
            Capture("invalid");
            amount.Text = "0";
            material.Elements[1].MassFractionPercent = 0;
            Pump();
            Check(!save.IsEnabled && !material.CanNormalize, "Zero total was accepted");
            amount.Text = "1";
            material.Elements[1].MassFractionPercent = 3;
            Pump();
            Check(save.IsEnabled && material.TotalFractionPercent == 4, "Normalizable amounts rejected · " + Status());
            string baseline = Input();
            vm.MaterialSearchText = "g4_water";
            Pump();
            Check(Get<Button>("RevealMaterialButton").IsVisible && vm.SelectedCustomMaterial == material, "Hidden selection not disclosed");
            Capture("filtered");
            Click("RevealMaterialButton");
            vm.SelectedMaterialLibraryEntry = vm.FilteredMaterialLibrary.Single(e => e.Id == "G4_WATER");
            Pump();
            Click("CopyMaterialIdButton");
            Check(!Get<Button>("DuplicateMaterialButton").IsEnabled && !Get<Button>("DeleteMaterialButton").IsEnabled &&
                setup.Copied == "G4_WATER" && Input() == baseline, "Browsing or copying a built-in changed assignments");
            Capture("builtin");
            vm.SelectedCustomMaterial = material;
            Pump();
            var usesButton = Get<Button>("MaterialUsesButton");
            var choices = (MenuFlyout)usesButton.Flyout!;
            choices.ShowAt(usesButton);
            Pump();
            Check(choices.IsOpen && choices.Items.Count == 3, "Assignment menu missing or stale");
            var popup = TopLevel.GetTopLevel(choices.Items.OfType<MenuItem>().First());
            Check(popup != null && popup != setup, "Assignment entries were not mounted in their popup");
            Capture("use-menu", popup);
            choices.Hide();
            Pump();
            Click("DeleteMaterialButton");
            var protection = Review(setup);
            var uses = protection.FindControl<TextBlock>("Details")!.Text!;
            Check(uses.Contains(box.Id) && uses.Contains(cylinder.Id) && uses.Contains("Housing window"), "Missing affected assignments");
            Capture("protected", protection);
            Respond(setup, true);
            Pump();
            Check(setup.SelectedSection == SetupSection.Detector && Input() == baseline && vm.CustomMaterials.Contains(material),
                "Go to use deleted a referenced material or changed assignments");
            Show(SetupSection.Materials);
            if (compact) Click("SwitchPaneButton");
            var links = Get<StackPanel>("ContextDetails").Children.OfType<Button>().ToArray();
            Check(links.Length == 3, "Unexpected number of material links");
            Capture("references");
            links.Single(b => b.Tag is MaterialAssignment a && a.ObjectId == cylinder.Id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Check(vm.SelectedCustomObject == cylinder && setup.SelectedSection == SetupSection.Environment &&
                Get<ComboBox>("CustomObjectMaterialComboBox").IsFocused && Input() == baseline, "Link changed the wrong object or assignment");
            Capture("assignment");

            selector.SelectedIndex = 1;
            var fit = Review(setup);
            Check(fit.FindControl<TextBlock>("Consequence")!.Text!.Contains("0.5 mm →") &&
                fit.FindControl<TextBlock>("Details")!.Text!.Contains("Generated objects") && Input() == baseline,
                "Fit failed to preview standoff or modified draft prematurely");
            Capture("fit", fit);
            Respond(setup, false);
            Pump();
            Check(vm.SelectedEnvironmentAccessoryIndex == 0 && selector.SelectedIndex == 0 && Input() == baseline &&
                vm.SelectedCustomObject == cylinder, "Cancelled fitting changed environment, selection or source placement");
            selector.SelectedIndex = 1;
            Respond(setup, true);
            Pump();
            Check(vm.EnvironmentCustomObjects.Single(o => o.Id == box.Id).FullEquals(box) &&
                vm.EnvironmentCustomObjects.Single(o => o.Id == cylinder.Id).FullEquals(cylinder) &&
                vm.CustomMaterials.Single(m => m.Id == id).TotalFractionPercent == 4 && vm.StandoffDistanceMm > 0.5 &&
                Get<CheckBox>("NarrowBeamApertureCheckBox").IsVisible && save.IsEnabled, "Fit moved a manual object or normalized a draft · " + Status());
            Reveal("EnvironmentAccessoryComboBox");
            Capture("plate");
            var aperture = Get<CheckBox>("NarrowBeamApertureCheckBox");
            aperture.IsChecked = true;
            Click(aperture.Name!);
            var plate = Input();
            Respond(setup, false);
            Pump();
            Check(aperture.IsChecked == false && !vm.NarrowBeamApertureEnabled && Input() == plate, "Cancelled aperture changed fit");
            vm.SelectedCustomObject = vm.FindNarrowBeamAperture();
            Pump();
            enabled.IsChecked = true;
            Click(enabled.Name!);
            Check(!vm.NarrowBeamApertureEnabled && Input() == plate, "Inspector bypassed the aperture review");
            Respond(setup, false);
            Pump();
            Check(enabled.IsChecked == false && Input() == plate, "Inspector cancellation changed the aperture");
            Check(!DetectorLibrary.TryGetMaterial(id, out _), "Draft material entered live registry");
            if (theme == ThemeVariant.Light)
            {
                Click("CancelButton");
                Check(!setup.IsCommitted && !live.CreateConfigurationSnapshot().HasAnyChanges(liveBefore) &&
                    !DetectorLibrary.TryGetMaterial(id, out _), "Cancel changed live state");
            }
            else
            {
                Click("SaveButton");
                Check(setup.IsCommitted && live.EnvironmentCustomObjects.Single(o => o.Id == box.Id).MaterialId == id &&
                    live.EnvironmentCustomObjects.Single(o => o.Id == box.Id).XMm == correctedX &&
                    live.CustomMaterials.Single(m => m.Id == id).Elements[1].MassFractionPercent == 75 &&
                    vm.CustomMaterials.Single(m => m.Id == id).TotalFractionPercent == 4, "Save failed or mutated the draft");
            }
        }
        finally
        {
            if (setup.IsVisible) Get<Button>("CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            live.DisposeSimulationService();
        }
    }
}
