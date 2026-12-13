using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.GuiConsistencyRegression;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;

namespace ExperimentSetupTransactionalRegression;

internal static class SetupFrameworkRegression
{
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static T Get<T>(Window window, string name) where T : Control => window.FindControl<T>(name)!;
    private static void Click(Window window, string name)
    {
        var button = Get<Button>(window, name);
        Check(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, $"Can't use {name}");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    private static TextBox Field(ExperimentSetupDialog window, string tag) =>
        window.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(c => Equals(c.Tag, tag));
    private static Expander Panel(ExperimentSetupDialog window, string name) =>
        (Expander)Get<Border>(window, name).Child!;

    private static void Visible(Control control, Visual root)
    {
        var point = control.TranslatePoint(default, root);
        Check(control.IsEffectivelyVisible && control.Bounds is { Width: > 0, Height: > 0 } && point != null &&
            new Rect(root.Bounds.Size).Inflate(1).Contains(new Rect(point.Value, control.Bounds.Size)),
            $"{control.Name ?? control.Tag?.ToString()} outside {root.Bounds.Size} at {point} ({control.Bounds.Size})");
    }

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Choose a fresh Setup capture directory.");
            Directory.CreateDirectory(output);
        }
        var original = Application.Current!.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var size in new[] { new Size(1040, 620), new Size(1280, 840) })
            {
                var vm = new MainViewModel();
                var paused = new PausedAcquisition(vm);
                vm.ColorSettings.ApplyPreset(theme == ThemeVariant.Light ? DisplayThemePreset.DarkObsidian : DisplayThemePreset.LightLaboratory);
                var initial = vm.CreateConfigurationSnapshot();
                Application.Current.RequestedThemeVariant = theme;
                bool narrow = size.Width == 1040;
                var setup = Open();
                ExperimentSetupDialog Open()
                {
                    var window = new ExperimentSetupDialog(vm) { RequestedThemeVariant = theme };
                    GuiBaselineCapture.ShowOffscreen(window, size);
                    return window;
                }

                T Control<T>(string name) where T : Control => Get<T>(setup, name);
                void Capture(string state, TopLevel? root = null)
                {
                    Pump();
                    root ??= setup;
                    root.UpdateLayout();
                    var content = (Control)root.Content!;
                    if (root == setup)
                    {
                        Check(root.ClientSize == content.Bounds.Size, "Capture size changed");
                        foreach (var name in new[] { "SaveButton", "CancelButton", "SwitchPaneButton", "TemplateFilesButton",
                            "ValidationStatus", "ShowErrorsButton", "ReviewChangesButton" })
                            if (Control<Control>(name).IsVisible) Visible(Control<Control>(name), content);
                        foreach (var tab in Control<TabControl>("SetupTabControl").Items.Cast<TabItem>()) Visible(tab, content);
                    }
                    if (output == null) return;
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
                    image.Render(content);
                    image.Save(Path.Combine(output, $"{state}-{theme}-{size.Width}x{size.Height}.png"));
                }

                void Show(SetupSection section)
                {
                    setup.SelectedSection = section;
                    setup.RefreshValidation();
                    Pump();
                }

                try
                {
                    var draft = setup.WorkingViewModel;
                    var editor = Control<ScrollViewer>("EditorPane");
                    var preview = Control<Grid>("ContextPane");
                    var pin = Control<CheckBox>("PinGeometry");
                    var geometry = Control<Border>("GeometryPreviewPane");
                    var tabs = Control<TabControl>("SetupTabControl");
                    var split = Control<Grid>("SetupPanes");
                    var button = Control<Button>("SwitchPaneButton");
                    Check(!setup.HasUnsavedDraft(), "A new draft is dirty");
                    Check(tabs.Bounds.Width > editor.Bounds.Width || narrow, "Tabs constrained to editor width");
                    foreach (var section in Enum.GetValues<SetupSection>())
                    {
                        Show(section);
                        Check(editor.IsVisible && preview.IsVisible != narrow && editor.Bounds.Width >= 720,
                            $"Wrong editor layout for {section}");
                        Check(Control<Avalonia.Controls.Presenters.ContentPresenter>("EditorContent").Child ==
                            ((TabItem)tabs.SelectedItem!).Content, "Wrong editor mounted");
                        Capture(section.ToString());
                        if (narrow) Click(setup, "SwitchPaneButton");
                        Visible(preview, setup);
                        Check(preview.IsVisible && editor.IsVisible != narrow &&
                            geometry.IsVisible == (section is SetupSection.Source or SetupSection.Detector or SetupSection.Environment),
                            $"Wrong preview for {section}");
                        if (!geometry.IsVisible)
                            Check(Control<StackPanel>("ContextDetails").Children.Count >= 2, "Missing context details");
                        if (narrow)
                        {
                            Check(Equals(button.Content, "Back to editor"), "Missing compact return route");
                            Capture(section + "-preview");
                            Click(setup, "SwitchPaneButton");
                        }
                    }

                    Show(SetupSection.Detector);
                    var panel = Panel(setup, "DetectorResolutionSection");
                    panel.IsExpanded = true;
                    Pump();
                    var coefficient = Field(setup, nameof(draft.CoeffA));
                    coefficient.BringIntoView();
                    Check(coefficient.Focus(), "Could not focus coefficient");
                    Press(setup, Key.F6);
                    Check(pin.IsKeyboardFocusWithin && preview.IsVisible, "F6 did not reach preview");
                    Press(setup, Key.F6);
                    Check(coefficient.IsFocused && editor.IsVisible, "F6 lost the editor");
                    panel.IsExpanded = false;
                    if (!narrow)
                    {
                        var splitter = Control<GridSplitter>("PreviewSplitter");
                        Check(splitter.Focus(), "Splitter can't be focused");
                        double before = preview.Bounds.Width;
                        Press(setup, Key.Left);
                        Check(preview.Bounds.Width > before, "Keyboard could not resize the pane");
                        split.ColumnDefinitions[2].Width = new GridLength(480);
                        Pump();
                        Click(setup, "SwitchPaneButton");
                        Check(!preview.IsVisible && !Control<GridSplitter>("PreviewSplitter").IsVisible, "Hide kept split");
                        Capture("hidden");
                    }
                    Click(setup, "SwitchPaneButton");
                    Check(narrow || preview.Bounds.Width + preview.Margin.Left == 480, "Split width lost");
                    var two = Control<DetectorSchematicControl>("DialogSchematicPreview");
                    var three = Control<EventDisplay3DControl>("Dialog3DPreview");
                    two.ZoomAt(new Point(100, 100), 1.7);
                    double zoom = two.ZoomFactor;
                    Click(setup, "Preview3DButton");
                    three.ZoomByWheelSteps(2);
                    float distance = three.CameraDistance;
                    Click(setup, "Preview2DButton");
                    Click(setup, "Preview3DButton");
                    pin.IsChecked = true;
                    Show(SetupSection.Physics);
                    if (narrow) Click(setup, "SwitchPaneButton");
                    Check(geometry.IsVisible && three.IsEffectivelyVisible && three.CameraDistance == distance &&
                        zoom != 1 && two.ZoomFactor == zoom, "Camera lost on mode, section or pin change");
                    Capture("pinned");
                    if (narrow) Click(setup, "SwitchPaneButton");
                    Control<Button>("CancelButton").Focus();
                    foreach (var (key, section) in new[] { (Key.D4, SetupSection.Acquisition), (Key.D1, SetupSection.Source),
                        (Key.D2, SetupSection.Detector), (Key.D6, SetupSection.Physics), (Key.D3, SetupSection.Environment),
                        (Key.D5, SetupSection.Materials) })
                    {
                        Press(setup, key, RawInputModifiers.Control);
                        Check(section == setup.SelectedSection, $"Setup route {key} failed");
                    }
                    Press(setup, Key.Tab, RawInputModifiers.Control);
                    Check(setup.SelectedSection == SetupSection.Acquisition, "Ctrl+Tab did not use visual order");
                    Press(setup, Key.Tab, RawInputModifiers.Control | RawInputModifiers.Shift);
                    Check(setup.SelectedSection == SetupSection.Materials, "Ctrl+Shift+Tab did not go back");
                    draft.SelectedMaterialLibraryEntry = draft.FilteredMaterialLibrary.Last(e => e.Builtin != null);
                    draft.MaterialSearchText = "search";
                    draft.SelectedNuclidePickerEntry = draft.FilteredNuclidePickerEntries.Last(e => !e.IsHeader);
                    draft.Seed++;
                    draft.Seed--;
                    Check(!setup.HasUnsavedDraft(), "Browsing, a reverted edit or pane changes dirtied Setup");
                    setup.Close();
                    Pump();
                    Check(!setup.IsVisible, "Clean close asked about presentation changes");
                    setup = Open();
                    draft = setup.WorkingViewModel;
                    Check(Control<CheckBox>("PinGeometry").IsChecked == true && Control<RadioButton>("Preview3DButton").IsChecked == true &&
                        (narrow || Control<Grid>("SetupPanes").ColumnDefinitions[2].Width.Value == 480), "Lost session pane preferences");
                    Control<CheckBox>("PinGeometry").IsChecked = false;
                    Capture("reopened");

                    Show(SetupSection.Acquisition);
                    var seed = Field(setup, nameof(vm.Seed));
                    seed.Text = "1.5";
                    Check(setup.HasUnsavedDraft() && setup.PendingImpact == null && !Control<Button>("SaveButton").IsEnabled,
                        "Fractional seed previewed or closed as clean");
                    var combo = setup.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c => Equals(c.Tag, nameof(vm.BatchIncrementModeIndex)));
                    combo.Focus();
                    combo.IsDropDownOpen = true;
                    Pump();
                    Press(setup, Key.Escape);
                    Check(!combo.IsDropDownOpen && setup.IsVisible && !setup.OwnedWindows.Any(), "Esc passed through dropdown");
                    var files = Control<Button>("TemplateFilesButton");
                    files.Flyout!.ShowAt(files);
                    Pump();
                    setup.Close();
                    Pump();
                    Check(!files.Flyout.IsOpen && setup.IsVisible && !setup.OwnedWindows.Any(), "Close passed through template flyout");
                    seed.Focus();
                    Press(setup, Key.Escape);
                    var review = Review(setup);
                    Check(Equals(Get<Button>(review, "BackButton").Content, "Keep editing") &&
                          Equals(Get<Button>(review, "ConfirmButton").Content, "Discard changes"), "Wrong discard options");
                    Capture("discard", review);
                    Respond(setup, false);
                    Check(seed.Text == "1.5" && setup.IsVisible && !setup.IsCommitted, "Keep editing lost invalid input");
                    seed.Text = vm.Seed.ToString();
                    setup.RefreshValidation();
                    Check(!setup.HasUnsavedDraft(), "Corrected input still dirty");
                    draft.Seed++;
                    setup.RefreshValidation();
                    Capture("changed");
                    Click(setup, "ReviewChangesButton");
                    Respond(setup, false);
                    Check(draft.Seed != vm.Seed && setup.IsVisible, "Review cancellation changed draft or live state");

                    var object1 = draft.AddCustomObject(EnvironmentObjectShapes.Tube)!;
                    object1.HeightMm = -1;
                    object1.Name = "Test tube " + new string('T', 105);
                    draft.AddCustomObject(EnvironmentObjectShapes.Cylinder);
                    var material = draft.CustomMaterials.First();
                    material.Name = "Reference sample " + new string('M', 115);
                    material.DensityGcm3 = -1;
                    draft.SelectedMaterialLibraryEntry = draft.FilteredMaterialLibrary.Last(e => e.Builtin != null);
                    draft.MaterialSearchText = "not found";
                    Field(setup, nameof(draft.CoeffA)).Text = "";
                    setup.RefreshValidation();
                    panel = Panel(setup, "DetectorResolutionSection");
                    panel.IsExpanded = false;
                    Show(SetupSection.Detector);
                    Check(!panel.IsExpanded && !Control<Button>("SaveButton").IsEnabled && setup.PendingImpact == null &&
                        Control<TabItem>("DetectorTab").Header!.ToString()!.Contains("(1)") &&
                        Control<TabItem>("EnvironmentTab").Header!.ToString()!.Contains('(') &&
                        Control<TabItem>("MaterialsTab").Header!.ToString()!.Contains('('), "Missing collapsed problems or tab counts");
                    Capture("collapsed-errors");
                    if (narrow) Click(setup, "SwitchPaneButton");
                    MenuItem[] Problems()
                    {
                        Click(setup, "ShowErrorsButton");
                        var menu = (MenuFlyout)typeof(ExperimentSetupDialog).GetField("_problemList",
                            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(setup)!;
                        return menu.Items.Cast<MenuItem>().ToArray();
                    }
                    var errors = Problems();
                    Check(errors.Count(i => !i.IsEnabled) == 3, "Wrong number of problem groups");
                    Capture("problems", TopLevel.GetTopLevel(errors[0])!);
                    void Follow(MenuItem item)
                    {
                        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        Pump();
                        Check(Control<ScrollViewer>("EditorPane").IsVisible, "Issue left preview in front of editor");
                    }
                    Follow(errors.Single(item => item.Tag is ConfigurationIssue { Property: nameof(MainViewModel.CoeffA) }));
                    coefficient = Field(setup, nameof(draft.CoeffA));
                    Check(panel.IsExpanded && coefficient.IsFocused, "Collapsed issue did not reveal and focus");
                    Visible(coefficient, setup);
                    Capture("revealed");
                    Check(!coefficient.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                        t.IsEffectivelyVisible && t.Text?.Contains("Exception") == true), "Exposed a binding exception");
                    Check(coefficient.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                        t.IsEffectivelyVisible && t.Text?.Contains("Enter a valid value") == true), "No inline field correction");
                    Follow(Problems().First(i => i.Tag is ConfigurationIssue { Property: "SelectedCustomObject.HeightMm" } issue &&
                        issue.CustomObjectId == object1.Id));
                    var height = setup.GetLogicalDescendants().OfType<TextBox>().Distinct()
                        .Single(c => Equals(c.Tag, "SelectedCustomObject.HeightMm") && c.IsEffectivelyVisible);
                    Check(draft.SelectedCustomObject == object1 && height.IsFocused && draft.IsCustomTubeSelected,
                        "The wrong object or duplicate shape editor received focus");
                    Visible(height, setup);
                    Capture("object");
                    Follow(Problems().Single(i => i.Tag is ConfigurationIssue { Property: "SelectedCustomMaterial.DensityGcm3" } issue &&
                        issue.MaterialId == material.Id));
                    var density = Field(setup, "SelectedCustomMaterial.DensityGcm3");
                    Check(draft.SelectedCustomMaterial == material && density.IsFocused && draft.MaterialSearchText == "",
                        "Hidden material was not selected and focused");
                    Visible(density, setup);
                    Capture("material");
                    setup.Close();
                    Pump();
                    Respond(setup, true);
                    Check(!setup.IsVisible && !setup.IsCommitted, "Discard changes did not cancel Setup");
                    setup = Open();
                    Check(!Panel(setup, "DetectorResolutionSection").IsExpanded, "Automatic reveal overwrote user preference");
                    Show(SetupSection.Materials);
                    var materials = setup.WorkingViewModel;
                    var selected = materials.SelectedCustomMaterial!;
                    var amount = setup.GetLogicalDescendants().OfType<TextBox>().First(t =>
                        Equals(t.Tag, "MassFractionPercent") && ReferenceEquals(t.DataContext, selected.Elements[1]));
                    string originalAmount = amount.Text!;
                    amount.Text = "unfinished";
                    setup.RefreshValidation();
                    Show(SetupSection.Source);
                    Check(setup.HasUnsavedDraft() && setup.PendingImpact == null, "Tab change dropped unparsed composition text");
                    Show(SetupSection.Materials);
                    materials.SelectedCustomMaterial = materials.CustomMaterials.Last();
                    Pump();
                    Check(setup.HasUnsavedDraft() && setup.PendingImpact == null, "Browsing dropped unparsed composition text");
                    Follow(Problems().Single(i => i.Tag is ConfigurationIssue { Property: "MassFractionPercent" } issue &&
                        issue.MaterialId == selected.Id));
                    amount = setup.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t =>
                        Equals(t.Tag, "MassFractionPercent") && ReferenceEquals(t.DataContext, selected.Elements[1]));
                    Check(amount.IsFocused && amount.Text == "unfinished", "Wrong unparsed composition row restored");
                    amount.Text = originalAmount;
                    Check(!setup.HasUnsavedDraft(), "Correcting unparsed composition text left a dirty draft");
                    double densityBefore = selected.DensityGcm3;
                    selected.DensityGcm3 = double.NaN;
                    materials.SelectedCustomMaterial = materials.CustomMaterials.Last();
                    Pump();
                    Check(setup.HasUnsavedDraft() && setup.PendingImpact == null, "An invalid unselected definition escaped close protection");
                    selected.DensityGcm3 = densityBefore;
                    Check(!setup.HasUnsavedDraft(), "A restored density left the draft dirty");
                    Show(SetupSection.Environment);
                    var cylinder = materials.AddCustomObject()!;
                    var radius = Field(setup, "SelectedCustomObject.RadiusMm");
                    var previousRadius = radius.Text;
                    radius.Focus();
                    radius.Text = "unfinished";
                    setup.RefreshValidation();
                    var second = materials.AddCustomObject()!;
                    Pump();
                    Check(radius.Text != "unfinished" && setup.PendingImpact == null,
                        $"Unparsed radius followed the new object · text {radius.Text}, selected {materials.SelectedCustomObject?.Id}, " +
                        $"radius {second.RadiusMm}, status {Control<TextBlock>("ValidationStatus").Text}");
                    Follow(Problems().Single(i => i.Tag is ConfigurationIssue { Property: "SelectedCustomObject.RadiusMm" } issue &&
                        issue.CustomObjectId == cylinder.Id));
                    Check(radius.Text == "unfinished" && radius.IsFocused && materials.SelectedCustomObject == cylinder,
                        "The previous object's invalid input was lost");
                    radius.Text = previousRadius;
                    setup.RefreshValidation();
                    materials.DeleteSelectedCustomObject();
                    materials.DeleteSelectedCustomObject();
                    // Removing enabled objects still changes the existing environment
                    // provenance. Match the actual transaction's impact before closing.
                    Check(materials.IsEnvironmentEdited && setup.HasUnsavedDraft() && setup.PendingImpact?.LosesResults == true,
                        "Edited environment provenance disagrees with the Save decision");
                    Click(setup, "CancelButton");
                    setup = Open();
                    var physics = setup.WorkingViewModel;
                    var beforePhysics = physics.CreateConfigurationSnapshot();
                    physics.EmConstructorIndex = (int)EmConstructor.StandardOption1;
                    physics.RayleighOverrideIndex = (int)ProcessOverride.Enabled;
                    setup.RefreshValidation();
                    Follow(Problems().Single(i => i.Tag is ConfigurationIssue { Section: SetupSection.Physics }));
                    Check(setup.GetLogicalDescendants().OfType<ComboBox>().Any(c => Equals(c.Tag, nameof(vm.RayleighOverrideIndex))
                        && c.IsKeyboardFocusWithin), "Rejected physics input did not focus its editor");
                    physics.ResetPhysicsDefaults();
                    setup.RefreshValidation();
                    Check(!beforePhysics.HasAnyChanges(physics.CreateConfigurationSnapshot()) && !setup.HasUnsavedDraft() &&
                        physics.PhysicsValidationMessage == "" && Control<Button>("SaveButton").IsEnabled,
                        $"Reverted physics still invalid · {Control<TextBlock>("ValidationStatus").Text}");
                    setup.WorkingViewModel.ColorSettings.GammaTrackColorHex = "#987654";
                    Check(setup.HasUnsavedDraft(), "Edited palette was not protected");
                    Click(setup, "CancelButton");
                    Check(!setup.IsVisible && !setup.OwnedWindows.Any() && vm.ColorSettings.GammaTrackColorHex != "#987654",
                        "Explicit Cancel prompted or applied palette");
                    if (!narrow)
                    {
                        setup = Open();
                        setup.Width = 1200;
                        Click(setup, "Preview2DButton");
                        Capture("minimum-split-1200");
                        Check(Control<ScrollViewer>("EditorPane").Bounds.Width == 720 &&
                            Control<Grid>("ContextPane").IsVisible, "Minimum split did not leave room for the editor");
                        setup.MinWidth = 680;
                        setup.MinHeight = 480;
                        setup.Width = 680;
                        setup.Height = 480;
                        Show(SetupSection.Materials);
                        Check(Control<ScrollViewer>("EditorPane").ScrollBarMaximum.X > 0, "Reduced screen has no horizontal access");
                        Capture("reduced-680x480");
                        Click(setup, "SwitchPaneButton");
                        Capture("reduced-preview-680x480");
                        setup.Width = size.Width;
                        setup.Height = size.Height;
                        Pump();
                        Check(Control<Grid>("ContextPane").IsVisible && Control<ScrollViewer>("EditorPane").IsVisible &&
                            Control<Grid>("SetupPanes").ColumnDefinitions[2].Width.Value == 480, "Resize did not restore split");
                        Click(setup, "CancelButton");
                    }
                    Check(!initial.HasAnyChanges(vm.CreateConfigurationSnapshot()), "Draft edits escaped Setup");
                    paused.ExpectRetained("Setup framework");
                }
                finally { if (setup.IsVisible && !setup.OwnedWindows.Any()) Click(setup, "CancelButton"); }
            }
        }
        finally { Application.Current.RequestedThemeVariant = original; }
        Console.WriteLine("PASS Setup panes, camera retention, section routing, grouped errors, focus, dirty close, Cancel and paused state.");
    }
}
