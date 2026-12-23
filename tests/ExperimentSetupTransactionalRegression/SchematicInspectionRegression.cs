using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Scene;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class SchematicInspectionRegression
{
    private sealed class Shell : MainWindow
    {
        protected override Task ShowSetupDialogAsync(ExperimentSetupDialog dialog)
        {
            dialog.Width = Width == 1200 ? 1040 : 1280;
            dialog.Height = Width == 1200 ? 620 : 840;
            dialog.ShowInTaskbar = false;
            return base.ShowSetupDialogAsync(dialog);
        }
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static void Click(Control button)
    {
        Check(button.IsEnabled, "Disabled " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(button is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
        Pump();
    }

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Use a fresh capture destination.");
            Directory.CreateDirectory(output);
        }
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        foreach (var size in new[] { new Size(1200, 700), new Size(1400, 880) })
        {
            var window = new Shell();
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = mode;
            vm.ColorSettings.ApplyPreset(mode == AppAppearanceMode.Light ?
                DisplayThemePreset.CyberSlate : DisplayThemePreset.LightPublication);
            try
            {
                GuiBaselineCapture.ShowOffscreen(window, size);
                Exercise(window, vm, output);
                Console.WriteLine($"PASS schematic {mode} {size} · fits, layers, keyboard, exact editors, cancellation, clash and transport");
            }
            finally
            {
                foreach (var setup in window.OwnedWindows.OfType<ExperimentSetupDialog>().ToList())
                    Click(setup.FindControl<Button>("CancelButton")!);
                window.Close();
            }
        }
    }

    private static void Exercise(Shell window, MainViewModel vm, string? output)
    {
        var tabs = window.FindControl<TabControl>("MainTabControl")!;
        tabs.SelectedIndex = 2;
        Pump();
        var dock = window.FindControl<ViewportHudDock>("ViewportDock2D")!;
        var view = window.FindControl<DetectorSchematicControl>("DetectorSchematic")!;
        var inspector = window.FindControl<SchematicInspector>("SchematicInspector")!;
        var list = inspector.FindControl<ListBox>("PartList")!;
        Button ButtonIn(string name) => inspector.FindControl<Button>(name)!;
        var viewMenu = window.FindControl<MenuItem>("ViewMenu")!;
        MenuItem Command(string label) => viewMenu.GetLogicalDescendants().OfType<MenuItem>()
            .Single(m => (m.Header?.ToString() ?? "").Split(" · ")[0] == label);
        MenuItem[] DockMenu(string name) => ((MenuFlyout)dock.FindControl<Button>(name)!.Flyout!).Items.OfType<MenuItem>().ToArray();
        void Select(string id)
        {
            list.SelectedItem = list.Items.OfType<SchematicPart>().Single(p => p.Id == id);
            Pump();
            Check(view.SelectedPart?.Id == id, "Selection did not follow " + id);
        }
        string Input() => JsonSerializer.Serialize(vm.CreateSimulationConfig());
        double Value(string field) => (double)typeof(DetectorSchematicControl)
            .GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
        (double X, double Y, double Scale) Camera() => (Value("_lastCx"), Value("_lastCy"), Value("_lastScale"));
        void CheckCenter(PartRegion part, bool entire = false)
        {
            var (x, y, scale) = Camera();
            var center = part.Center * scale + new Point(x, y);
            Check(Math.Abs(center.X - view.Bounds.Width/2) < 0.01 &&
                Math.Abs(center.Y - view.Bounds.Height/2) <= 32, $"Incorrect framing {center}, {view.Bounds}");
            if (entire)
                Check(part.Bounds.Width * scale < view.Bounds.Width && part.Bounds.Height * scale < view.Bounds.Height,
                    "Part outside viewport");
        }
        void Capture(string name, TopLevel? root = null)
        {
            Pump();
            root ??= window;
            root.UpdateLayout();
            var content = (Control)root.Content!;
            using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
            image.Render(content);
            if (output != null)
                image.Save(Path.Combine(output, $"{name}-{vm.AppearanceMode}-{window.Width}x{window.Height}.png"));
            if (root != window) return;
            Check(view.Bounds.Width > 0 && view.LastNavigationHudBounds.Width > 0 &&
                dock.Bounds.Left > 0 && dock.Bounds.Right < view.LastNavigationHudBounds.Left, "Dock overlaps scale");
            for (int i = 0; i < view.AnnotationBounds.Count; i++)
            {
                var rect = view.AnnotationBounds[i];
                Check(new Rect(view.Bounds.Size).Contains(rect) && !rect.Intersects(dock.Bounds) &&
                    !rect.Intersects(view.LastNavigationHudBounds) && !rect.Intersects(view.LastFoilCardBounds) &&
                    !view.AnnotationBounds.Skip(i + 1).Any(r => r.Intersects(rect)), "Annotation collision");
            }
        }
        ExperimentSetupDialog Open(string button, SetupSection section, string field)
        {
            Click(ButtonIn(button));
            var setup = window.OwnedWindows.OfType<ExperimentSetupDialog>().Single();
            setup.UpdateLayout();
            Pump();
            var focus = setup.GetLogicalDescendants().OfType<Control>().FirstOrDefault(c => c.IsFocused);
            Check(setup.SelectedSection == section && setup.GetLogicalDescendants().OfType<Control>()
                .Any(c => c.IsFocused && Equals(c.Tag, field)), $"Expected {section} {field}, got {setup.SelectedSection} {focus?.Tag}");
            return setup;
        }

        Capture("overview");
        if (view.UseVectorRenderer)
        {
            var worldPlane = SectionPlaneSpec.DefaultDetectorXZ with { Mode = SectionFrameMode.WorldSection };
            Check(window.MeshOverlay2D.TrySetPlane(worldPlane, out var planeError), $"Cannot open World section: {planeError}");
            Capture("world-parts-heading");
            var header = inspector.FindControl<StackPanel>("PartsHeader")!;
            var frame = inspector.FindControl<TextBlock>("PartsFrameName")!;
            Check(frame.Text == "World section" && frame.TextLayout.Width <= frame.Bounds.Width + 0.5 &&
                frame.TextLayout.Height <= frame.Bounds.Height + 0.5 &&
                header.Bounds.Right <= ButtonIn("Deselect").Bounds.Left &&
                ButtonIn("Deselect").Bounds.Right <= ButtonIn("Legend").Bounds.Left,
                $"The World section heading or its buttons overlap: {header.Bounds}, text {frame.TextLayout.Width}×{frame.TextLayout.Height}");
            Check(window.MeshOverlay2D.TrySetPlane(SectionPlaneSpec.DefaultDetectorXZ, out _), "Cannot restore the detector schematic");
            Pump();
        }
        var legend = ButtonIn("Legend");
        legend.Flyout!.ShowAt(legend);
        Pump();
        var rows = inspector.FindControl<StackPanel>("LegendRows")!;
        Check(rows.Children.Count > 3, "Missing material key");
        Capture("legend", TopLevel.GetTopLevel(rows)!);
        legend.Flyout.Hide();
        Pump();
        Check(!ButtonIn("FitPart").IsEnabled && !ButtonIn("EditPart").IsEnabled, "No part selection should disable actions");
        Check(DockMenu("BtnFit").Length == 4 && DockMenu("BtnLayers").Length == 5, "Incomplete schematic dock");
        foreach (var name in new[] { "BtnFit", "BtnLayers" })
        {
            var button = dock.FindControl<Button>(name)!;
            button.Flyout!.ShowAt(button);
            Pump();
            var menu = DockMenu(name);
            Check(name == "BtnFit" ? !menu.Last().IsEnabled : menu.All(item => item.IsChecked), "Wrong initial flyout state");
            Capture(name, TopLevel.GetTopLevel(menu.First())!);
            button.Flyout.Hide();
            Pump();
        }
        vm.SelectedEncapsulationPresetIndex = vm.EncapsulationPresets.ToList().FindIndex(p => p.Id == TypeMFoilDisk.PresetId);
        vm.SourceXMm = 3;
        vm.SourceZMm = 2;
        vm.DetectorXMm = -8;
        vm.DetectorZMm = 6;
        vm.EncapsulationInverted = true;
        Pump();
        var paused = new PausedAcquisition(vm);
        string original = Input();
        Click(Command("Parts"));
        Select("foil/G4_KAPTON");
        inspector.FocusParts();
        GuiConsistencyRegression.Press(window, Key.Down);
        var foilSize = inspector.FindControl<TextBlock>("PartSize")!.Text;
        var selectedFoil = view.SelectedPart;
        const string nativeAluminumPrefix = "FoilDisk_G4_Al_";
        bool aluminum = selectedFoil?.Material == "G4_Al";
        if (selectedFoil?.Material.StartsWith(nativeAluminumPrefix, StringComparison.Ordinal) == true)
            aluminum = double.TryParse(selectedFoil.Material.AsSpan(nativeAluminumPrefix.Length),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double density)
                && Math.Abs(density - 2.6989) < 1e-7;
        Check(selectedFoil?.Id == "foil/G4_Al" && aluminum && foilSize?.Contains("25.4 µm", StringComparison.Ordinal) == true,
            $"Keyboard missed the aluminum layer or its physical dimension. Selected {selectedFoil?.Id}, material '{selectedFoil?.Material}', size '{foilSize}'.");
        Click(Command("Fit source"));
        Capture("foil");
        CheckCenter(view.Parts!.Source.Region);
        Click(DockMenu("BtnFit")[3]);
        Capture("aluminum");
        CheckCenter(view.SelectedPart!.Region);
        Check(view.ZoomFactor > 10 && view.LastFoilCardBounds.Width > 0, "Selected foil fit missed its true-scale readout");
        double front = SourceDisplayDimensions.From(vm).FrontWindowZ + vm.StandoffDistanceMm + vm.SourceZMm + vm.DetectorZMm;
        Check(Math.Abs(-view.SelectedPart.Region.Center.Y - front - (.3698 - .254 - .0254/2)) < 1e-7, "Wrong inverted foil face");
        var camera = Camera();
        var source = Open("EditPart", SetupSection.Source, nameof(vm.SelectedEncapsulationPresetIndex));
        Capture("foil-editor", source);
        var preview = source.FindControl<DetectorSchematicControl>("DialogSchematicPreview")!;
        if (window.Width == 1200) Click(source.FindControl<Button>("SwitchPaneButton")!);
        Capture("preview-toolbar", source);
        var previewTools = source.FindControl<Border>("DraftSchematicTools")!;
        var schematicButtons = new[] { "DraftVectorSchematicToggle", "DraftCompareMesh2DToggle", "DraftCompareMesh2DPlaneButton" }
            .Select(name => source.FindControl<Control>(name)!).ToArray();
        var rightEdge = 0.0;
        foreach (var button in schematicButtons)
        {
            var position = button.TranslatePoint(default, previewTools)!.Value;
            Check(button.IsEffectivelyVisible && button.Bounds.Height == schematicButtons[0].Bounds.Height &&
                position.Y == schematicButtons[0].TranslatePoint(default, previewTools)!.Value.Y &&
                position.X >= rightEdge && position.X + button.Bounds.Width <= previewTools.Bounds.Width,
                $"{button.Name} overlaps another 2D preview control or has inconsistent height");
            rightEdge = position.X + button.Bounds.Width;
        }
        Click(source.FindControl<RadioButton>("Preview3DButton")!);
        Check(!previewTools.IsVisible && source.FindControl<Button>("PreviewColors")!.IsEffectivelyVisible,
            "3D preview shows 2D tools or hides appearance controls");
        Click(source.FindControl<RadioButton>("Preview2DButton")!);
        Check(previewTools.IsEffectivelyVisible, "Returning to 2D did not restore the schematic controls");
        var partsButton = source.FindControl<Button>("PreviewParts")!;
        partsButton.Flyout!.ShowAt(partsButton);
        Pump();
        var picker = (SchematicInspector)((Flyout)partsButton.Flyout).Content!;
        var options = picker.FindControl<ListBox>("PartList")!;
        options.SelectedItem = options.Items.OfType<SchematicPart>().Single(p => p.Id == "foil/G4_Al");
        Pump();
        Capture("preview-parts", TopLevel.GetTopLevel(picker)!);
        Click(picker.FindControl<Button>("FitPart")!);
        Capture("preview-fit", source);
        Check(preview.SelectedPart?.Id == "foil/G4_Al" && preview.ZoomFactor > 10 &&
            !source.HasUnsavedDraft(), "Preview navigation changed the draft or missed the foil");
        var previewFits = (MenuFlyout)source.FindControl<Button>("PreviewFit")!.Flyout!;
        var previewLayers = (MenuFlyout)source.FindControl<Button>("PreviewLayers")!.Flyout!;
        Click(previewLayers.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Grid")));
        Click(previewFits.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Fit detector")));
        Capture("preview-detector", source);
        Check(view.Shows(SchematicLayer.Grid) && !preview.Shows(SchematicLayer.Grid) &&
            preview.ZoomFactor < 10 && !source.HasUnsavedDraft(), "Draft camera or grid leaked");
        Click(source.FindControl<Button>("CancelButton")!);
        Capture("returned");
        Check(tabs.SelectedIndex == 2 && Camera() == camera && view.SelectedPart?.Id == "foil/G4_Al",
            $"Cancel · tab {tabs.SelectedIndex}, part {view.SelectedPart?.Id}, camera {camera} → {Camera()}");

        foreach (var item in DockMenu("BtnLayers")) Click(item);
        Capture("no-layers");
        Check(view.AnnotationBounds.Count == 0 && view.LastFoilCardBounds == default &&
            DetectorSchematicControl.LayerOptions.All(o => !view.Shows(o.Layer) && !Command(o.Label).IsChecked),
            "Dock and View layers disagree");
        foreach (var (_, label) in DetectorSchematicControl.LayerOptions) Click(Command(label));
        Check(Input() == original && vm.ShowShieldEnclosure, "View changes reached simulation or 3D");
        paused.ExpectRetained("schematic presentation");
        vm.IsRunning = true;
        Pump();
        Check(!ButtonIn("EditPart").IsEnabled && ButtonIn("FitPart").IsEnabled, "Editing and view locks disagree");
        vm.IsRunning = false;
        Pump();
        Click(dock.FindControl<Button>("BtnResetView")!);
        Capture("reset");
        Check(view.ZoomFactor == 1, "Dock reset changed default framing");
        vm.SelectedEncapsulationPresetIndex = 0;
        vm.SelectedEnvironmentPresetIndex = 2;
        vm.EnvironmentRoomDistanceM = 30;
        vm.EnvironmentCeilingHeightM = 12;
        vm.DetectorTiltThetaDeg = 90;
        vm.SourceTiltThetaDeg = 17;
        Pump();
        Check(view.SelectedPart == null, "Removed layer kept stale selection");
        Click(DockMenu("BtnFit")[0]);
        Capture("room");
        Check(view.Parts!.Find("room")!.Region.Width * Camera().Scale < view.Bounds.Width && view.ZoomFactor < .04,
            "Fit all missed room bounds");
        Click(Command("Fit detector"));
        Capture("detector");
        CheckCenter(view.Parts.Detector, true);
        Select("window");
        Click(ButtonIn("FitPart"));
        Capture("window");
        CheckCenter(view.SelectedPart!.Region);
        var detector = Open("EditPart", SetupSection.Detector, nameof(vm.WindowThicknessMm));
        Capture("window-editor", detector);
        Click(detector.FindControl<Button>("CancelButton")!);

        vm.SelectedEnvironmentPresetIndex = 1;
        vm.DetectorTiltThetaDeg = 90;
        Pump();
        Click(Command("Fit all"));
        Capture("shield");
        var box = vm.AddCustomObject(EnvironmentObjectShapes.Box)!;
        var other = vm.AddCustomObject()!;
        box.Name = other.Name = "Support";
        other.XMm = -300;
        box.XMm = vm.DetectorXMm + 120;
        box.YMm = vm.DetectorYMm;
        box.ZMm = vm.DetectorZMm;
        Pump();
        Click(Command("Fit all"));
        Capture("adjacent");
        var (x, y, scale) = Camera();
        var bounds = view.Parts.Find("object/" + box.Id)!.Region.Bounds;
        var outline = new Rect(bounds.TopLeft * scale + new Point(x, y), bounds.Size * scale);
        Check(new Rect(view.Bounds.Size).Contains(outline), "Fit all missed the adjacent object");
        Check(!view.AnnotationBounds.Any(outline.Intersects), "An annotation obscures the adjacent object");
        box.XMm = vm.DetectorXMm;
        vm.SelectedCustomObject = other;
        Pump();
        var issues = inspector.FindControl<ComboBox>("Issues")!;
        issues.SelectedItem = issues.Items.OfType<ConfigurationIssue>().First(i => i.CustomObjectId == box.Id);
        string clash = Input();
        Click(Command("Environment outlines"));
        Capture("hidden");
        Click(ButtonIn("LocateIssue"));
        Capture("clash");
        Check(view.Shows(SchematicLayer.Environment) && view.SelectedPart?.ObjectId == box.Id &&
            vm.SelectedCustomObject == other && Input() == clash, "Locate changed simulation or picked the wrong object");
        CheckCenter(view.SelectedPart!.Region, true);
        var env = Open("EditIssue", SetupSection.Environment, "SelectedCustomObject.XMm");
        Check(env.WorkingViewModel.SelectedCustomObject?.Id == box.Id, "Wrong duplicate object selected");
        Capture("clash-editor", env);
        if (window.Width == 1200) Click(env.FindControl<Button>("SwitchPaneButton")!);
        env.FindControl<CheckBox>("PinGeometry")!.IsChecked = true;
        Capture("preview-shield", env);
        env.WorkingViewModel.SelectedCustomObject!.XMm = 300;
        env.RefreshValidation();
        env.SelectedSection = SetupSection.Acquisition;
        if (window.Width == 1200) Click(env.FindControl<Button>("SwitchPaneButton")!);
        Capture("pinned", env);
        Check(!env.WorkingViewModel.HasGeometryWarning && env.FindControl<DetectorSchematicControl>("DialogSchematicPreview")!.IsEffectivelyVisible,
            "Correcting the object or pinning the schematic failed");
        Click(env.FindControl<Button>("CancelButton")!);
        Capture("clash-return");
        Check(Input() == clash && vm.SelectedCustomObject == other && view.SelectedPart?.ObjectId == box.Id, "Cancel altered the live object");
        box.IsEnabled = false;
        Pump();
        Check(!ButtonIn("FitPart").IsEnabled && view.SelectedPart?.Id == "object/" + box.Id && !vm.HasGeometryWarning,
            "Disabled object still offers fit or leaves a stale clash");
        Click(ButtonIn("Deselect"));
        vm.WindowThicknessMm = -1;
        Pump();
        var fallbackWindow = view.Parts!.Find("window");
        Check(fallbackWindow is not null && Math.Abs(fallbackWindow.Region.Height - vm.CasingThicknessMm) < 1e-6,
            $"Window fallback was {fallbackWindow?.Region.Height:G17} mm, expected {vm.CasingThicknessMm:G17} mm");
        vm.WindowThicknessMm = -2;
        Pump();
        Check(vm.GetGeometryWarningSummary().PrimaryIssue is { Section: SetupSection.Detector, Property: "" } unknown &&
            view.Parts.Locate(unknown) == null && Equals(ButtonIn("LocateIssue").Content, "Go to section"),
            "Generic layer failure should not single out the crystal");
        vm.WindowThicknessMm = 0.8;
        Pump();
        Check(!inspector.FindControl<StackPanel>("Problems")!.IsVisible, "Corrected warning is still visible");
    }
}
