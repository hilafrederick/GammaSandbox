using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;
using static ExperimentSetupTransactionalRegression.GuiConsistencyRegression;

namespace ExperimentSetupTransactionalRegression;

internal static class ShellRegression
{
    private sealed class Shell : MainWindow
    {
        public string? Copied;
        internal override ExperimentSetupDialog CreateSetupDialog(SetupSection section) =>
            new PickerSetup((MainViewModel)DataContext!, section);
        protected override Task CopySummaryAsync(string summary)
        {
            Copied = summary;
            return Task.CompletedTask;
        }

        protected override Task ShowSetupDialogAsync(ExperimentSetupDialog dialog)
        {
            dialog.Width = Width == 1200 ? 1040 : 1280;
            dialog.Height = Width == 1200 ? 620 : 840;
            dialog.ShowInTaskbar = false;
            return base.ShowSetupDialogAsync(dialog);
        }
    }

    private sealed class PickerSetup(MainViewModel vm, SetupSection section) : ExperimentSetupDialog(vm, section)
    {
        internal string? PickerTitle;
        internal override Task<IStorageFile?> PickTemplateInputAsync(Window owner, string title)
        {
            PickerTitle = title;
            return Task.FromResult<IStorageFile?>(null);
        }
        internal override Task<IStorageFile?> PickTemplateOutputAsync(Window owner, FilePickerSaveOptions options)
        {
            PickerTitle = options.Title;
            return Task.FromResult<IStorageFile?>(null);
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Control control)
    {
        control.RaiseEvent(new RoutedEventArgs(control is MenuItem ? MenuItem.ClickEvent : Button.ClickEvent));
        Pump();
    }

    private static MenuItem[] Items(MenuItem parent) => parent.Items.OfType<MenuItem>().ToArray();
    private static MenuItem Child(MenuItem parent, string label) =>
        Items(parent).Single(c => ((string)c.Header!).Split(" · ")[0] == label);

    internal static void Run(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Use a fresh directory for shell captures");
            Directory.CreateDirectory(output);
        }
        var fit = WindowSettingsService.FitToArea(new(-1366, 40, 1366, 728), 1.5, new(1920, 1080), new(-100, 600), new(1200, 700));
        Check(fit.Size == fit.Minimum && fit.Size.Width < 920 && fit.Size.Height < 490 &&
            fit.Position.X >= -1366 && fit.Position.X + (fit.Size.Width + 16) * 1.5 <= 0 &&
            fit.Position.Y >= 40 && fit.Position.Y + (fit.Size.Height + 40) * 1.5 <= 768, "Scaled restore outside monitor");
        foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
        foreach (bool minimum in new[] { true, false })
        {
            bool exercise = minimum && mode == AppAppearanceMode.Light;
            if (!exercise && output == null) continue;
            var window = new Shell();
            var vm = (MainViewModel)window.DataContext!;
            vm.StopEngineWarmupAsync().GetAwaiter().GetResult();
            vm.AppearanceMode = mode;
            var size = minimum ? new Size(1200, 700) : new Size(1400, 880);
            try
            {
                GuiBaselineCapture.ShowOffscreen(window, size);
                T Get<T>(string name) where T : Control => window.FindControl<T>(name)!;
                MenuItem Root(string id) => Get<MenuItem>(id + "Menu");
                var menu = Get<Menu>("MainMenuBar");
                var tabs = Get<TabControl>("MainTabControl");
                var view = Root("View");
                var source = Root("Source");
                var detector = Root("Detector");
                var acquisition = Root("Acquisition");
                var well = Items(source).Single(m => Equals(m.Tag, "well"));
                Check(menu.Items.OfType<MenuItem>().Select(m => m.Header).SequenceEqual(new[]
                    { "_File", "_Source", "_Detector", "_Environment", "_Acquisition", "_Physics", "_View", "_Help" }), "Top-level menus");
                Check(tabs.Items.OfType<TabItem>().Select(AutomationProperties.GetName).SequenceEqual(new[]
                    { "MCA Spectrum", "3D Events & Geometry", "2D Schematic", "Worker Logs" }), "Workspace labels");
                Check(tabs.Items.OfType<TabItem>().All(tab => ((Control)tab.Header!).GetLogicalDescendants().OfType<PathIcon>().Count() == 1),
                    "Every workspace needs one vector icon");
                void Capture(TopLevel root, string name)
                {
                    if (output == null) return;
                    Pump();
                    root.UpdateLayout();
                    var content = (Control)root.Content!;
                    using var image = new RenderTargetBitmap(PixelSize.FromSize(content.Bounds.Size, 1), new Vector(96, 96));
                    image.Render(content);
                    image.Save(Path.Combine(output, $"{name}-{mode}-{size.Width}x{size.Height}.png"));
                }
                void Popup(string name, params MenuItem[] path)
                {
                    if (output == null) return;
                    foreach (var m in path) { m.Open(); Pump(); }
                    var top = TopLevel.GetTopLevel(Items(path[^1]).First(m => m.IsVisible));
                    Check(top != null && top != window, $"No actual menu popup for {name}");
                    Capture(top!, name);
                    foreach (var m in path.Reverse()) m.Close();
                    menu.Close();
                    Pump();
                }
                var families = Child(detector, "Presets");
                var presets = Items(families).SelectMany(Items).ToArray();
                Check(Items(families).Select(f => f.Header).SequenceEqual(vm.DetectorPresets.Select(p => p.Family).Distinct()) &&
                    presets.Select(p => (string)p.Tag!).Order().SequenceEqual(vm.DetectorPresets.Select(p => p.Id).Order()) &&
                    presets.Single(p => p.IsChecked).Tag as string == vm.SelectedDetectorPresetId, "Detector coverage or initial selection");
                void CheckIds(string label, string[] ids) => Check(Items(Child(source, label)).Where(i => i.Tag != null)
                    .Select(i => (string)i.Tag!).SequenceEqual(ids), "Missing, duplicate or wrong IDs in " + label);
                CheckIds("Single nuclide", ["Cs137", "Co60", "Na22", "Na24", "Bi207", "Ba133", "Am241", "Eu152"]);
                CheckIds("Decay mixtures", vm.CocktailPresets.Select(p => p.Id).ToArray());
                CheckIds("Independent photon lines", vm.DiscreteLinePresets.Select(p => p.Id).ToArray());
                CheckIds("Continuous spectrum", vm.SpectrumBinPresets.Select(p => p.Id).ToArray());
                Check(!well.IsEnabled, "Well placement enabled on a non-well detector");
                Check(Items(Get<MenuItem>("EnvironmentPresetsMenuItem")).Select(i => i.Tag).SequenceEqual(vm.DisplayEnvironmentPresets.Select(p => p.Id)),
                    "Enclosures diverged from Setup");
                Console.WriteLine($"Catalogs · {presets.Length} detectors in {Items(families).Length} families, " +
                    $"{vm.CocktailPresets.Count} mixtures, {vm.DiscreteLinePresets.Count} line sets, {vm.SpectrumBinPresets.Count} binned. " +
                    $"Fallbacks {PresetCatalogs.Diagnostics.Count}.");
                Capture(window, "idle");
                Popup("file", Root("File"));
                Popup("source", source);
                Popup("singles", source, Child(source, "Single nuclide"));
                Popup("mixtures", source, Child(source, "Decay mixtures"));
                Popup("lines", source, Child(source, "Independent photon lines"));
                Popup("families", detector, families);
                Popup("hpge", detector, families, Child(families, "HPGe Detectors"));
                Popup("environment", Root("Environment"));
                Popup("help", Root("Help"));
                Popup("view-mca", view, Child(view, "MCA"));
                Popup("appearance", view, Child(view, "Appearance"), Child(Child(view, "Appearance"), "Application"));

                Click(Child(detector, "Browse all detectors…"));
                var browse = window.OwnedWindows.Single();
                var search = browse.GetLogicalDescendants().OfType<TextBox>().Single();
                var list = browse.GetLogicalDescendants().OfType<ListBox>().Single();
                search.Text = "no-matching-entry";
                Pump();
                Check(list.ItemCount == 0 && !browse.GetLogicalDescendants().OfType<Button>().Single(b => b.IsDefault).IsEnabled,
                    "No matches still offers Select");
                search.Text = "czt-20";
                Pump();
                Check(list.ItemCount == 1, "Stable ID search");
                list.Focus();
                Press(browse, Key.F, RawInputModifiers.Control);
                Check(search.IsFocused, "Catalog Ctrl+F");
                Capture(browse, "browse");
                browse.Close();
                Pump();
                var paused = new PausedAcquisition(vm);
                Capture(window, "paused");
                var detailsButton = Get<Button>("StatusDetailsButton");
                var details = (Flyout)detailsButton.Flyout!;
                double footerHeight = detailsButton.Bounds.Height;
                vm.StatusText = "Completed increment.\n" + new string('x', 180) + " End of status.";
                details.ShowAt(detailsButton);
                Pump();
                Check(detailsButton.Bounds.Height == footerHeight, "Multiline status resized the footer");
                var card = (Control)details.Content!;
                Check(card.GetLogicalDescendants().OfType<SelectableTextBlock>().Single().Text == vm.StatusText,
                    "Status details lost the end of the message");
                Capture(TopLevel.GetTopLevel(card)!, "details");
                details.Hide();
                Pump();
                vm.StatusText = "Ready to simulate";
                var appearance = Child(view, "Appearance");
                var app = Child(appearance, "Application");
                Click(Child(app, "Follow spectrum"));
                Check(vm.AppearanceMode == AppAppearanceMode.FollowSpectrum, "Spectrum-linked application theme");
                Click(Child(app, mode.ToString()));
                foreach (bool spectrum in new[] { true, false })
                {
                    Click(Child(appearance, spectrum ? "Spectrum colors…" : "Geometry colors…"));
                    var palette = (Flyout)typeof(MainWindow).GetField("_palette",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
                    var picker = (Control)palette.Content!;
                    Check(palette.IsOpen && ReferenceEquals(picker.DataContext, vm) &&
                        (spectrum ? picker is SpectrumThemePickerControl : picker is ColorThemePickerControl),
                        "View did not open the shared palette editor");
                    Capture(TopLevel.GetTopLevel(picker)!, spectrum ? "spectrum-colors" : "geometry-colors");
                    palette.Hide();
                    Pump();
                }
                paused.ExpectRetained("appearance and details");
                Check(Child(acquisition, "Resume MCA").IsEnabled, "Paused menu did not offer Resume");
                Popup("paused-acquisition", acquisition);
                Click(Items(Child(source, "Continuous spectrum")).First());
                var review = Review(window);
                Check(review.FindControl<TextBlock>("Details")!.Text!.Contains("Continuous spectrum"), "Missing binned mode change");
                Capture(review, "binned-review");
                Respond(window, false);
                paused.ExpectRetained("binned cancellation");
                var before = vm.CreateConfigurationSnapshot();
                var mca = Child(view, "MCA");
                var columns = Child(mca, "Columns");
                Click(Child(columns, "Analysis"));
                Check(Child(columns, "Analysis").IsChecked && Get<Button>("ColumnPresetButton").Content!.ToString()!.Contains("Analysis"),
                    "View and analysis pane disagree on columns");
                Click(Child(mca, "Select peak"));
                Check(Get<ToggleButton>("SelectPeakButton").IsChecked == true, "View did not enable peak selection");
                Click(Child(mca, "Select peak"));
                Click(Child(mca, "Analysis pane"));
                Check(!Get<Border>("McaBottomPane").IsVisible, "View did not collapse analysis");
                Click(Child(view, "Restore layout"));
                Check(Get<Border>("McaBottomPane").IsVisible && !before.HasAnyChanges(vm.CreateConfigurationSnapshot()),
                    "Restore changed settings or palettes");
                Check(Child(columns, "Analysis").IsChecked, "Restore layout changed column preference");
                Click(Child(columns, "Compact"));
                paused.ExpectRetained("restore");
                var workspaces = Child(view, "Workspace");
                for (int i = 0; i < 4; ++i)
                {
                    Click(Items(workspaces)[i]);
                    Check(tabs.SelectedIndex == i && Items(workspaces).Single(m => m.IsChecked) == Items(workspaces)[i] &&
                        Items(view).Skip(1).Take(4).Single(m => m.IsVisible) == Items(view)[i + 1], "Context menu visibility");
                    if (i == 1)
                    {
                        var projection = Child(Child(view, "3D"), "Orthographic projection");
                        bool old = Get<EventDisplay3DControl>("EventDisplay3D").IsOrthographic;
                        Click(projection);
                        Check(projection.IsChecked != old && Get<ViewportHudDock>("ViewportDock3D").IsOrthographic != old, "Projection parity");
                        Popup("view-events", view, Child(view, "3D"));
                    }
                    if (i == 2) Click(Child(Child(view, "2D"), "Reset view"));
                    vm.IsContinuousAcquiring = true;
                    Pump();
                    var stop = Get<Button>("GlobalStopButton");
                    Check(stop.IsEffectivelyVisible && stop.IsEffectivelyEnabled && stop.TranslatePoint(new Point(), window)!.Value.X >
                        ((TabItem)tabs.Items[3]!).TranslatePoint(new Point(((TabItem)tabs.Items[3]!).Bounds.Width, 0), window)!.Value.X,
                        "Stop obscured a workspace tab");
                    if (i == 3)
                    {
                        foreach (var line in new[] { "Starting the engine", "Calibration complete", "First chunk retained" })
                            vm.WorkerLog.Receive(line);
                        Pump();
                        var rows = Get<ListBox>("LogRows");
                        rows.Focus();
                        Press(window, Key.F, RawInputModifiers.Control);
                        var find = Get<TextBox>("LogSearch");
                        Check(find.IsFocused, "Logs Ctrl+F");
                        find.Text = "calibration";
                        Press(window, Key.Enter);
                        Check(Get<TextBox>("LogTextBox").SelectedText == "Calibration", "Logs search");
                        Capture(window, "logs-running");
                        var logMenu = Child(view, "Logs");
                        Click(Child(logMenu, "Wrap"));
                        Check(Get<TextBox>("LogTextBox").TextWrapping == Avalonia.Media.TextWrapping.NoWrap, "Log wrap ignored");
                        Click(Child(logMenu, "Fixed dark console"));
                        Click(Child(logMenu, "Follow latest"));
                        vm.WorkerLog.Receive("Next chunk");
                        Pump();
                        var log = Get<TextBox>("LogTextBox");
                        Check(log.SelectedText == "Calibration", "Follow stole the current selection");
                        Capture(window, "console");
                        log.ClearSelection();
                        find.Focus();
                        find.Clear();
                        for (int line = 0; line < 100; line++) vm.WorkerLog.Receive("Worker progress report");
                        Pump();
                        var scroller = rows.GetVisualDescendants().OfType<ScrollViewer>().First();
                        Check(scroller.Offset.Y > 0 && scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2,
                            $"Follow latest failed at {scroller.Offset.Y} with {scroller.Viewport.Height} of {scroller.Extent.Height} visible");
                        Popup("running-acquisition", acquisition);
                        Check(!Items(Root("Physics")).First().IsEnabled && Items(Root("Physics")).Last().IsEnabled,
                            "Applied metadata and settings lock");
                        Click(Items(Root("Physics")).Last());
                        var physics = window.OwnedWindows.Single();
                        Capture(physics, "applied");
                        physics.Close();
                        Pump();
                    }
                    if (i % 2 == 0) Click(stop); else Click(Child(acquisition, "Stop"));
                    Check(!vm.IsContinuousAcquiring && !stop.IsVisible, "Stop failed on " + i);
                }
                paused.ExpectRetained("workspace navigation");
                Click(Child(acquisition, "Clear spectrum…"));
                Check(tabs.SelectedIndex == 0, "Hidden MCA action");
                Respond(window, false);
                paused.ExpectRetained("menu Clear cancellation");
                Click(Child(Child(Root("Help"), "Diagnostics"), "Copy build information"));
                Check(window.Copied?.Contains(AppVersion.Informational) == true && window.Copied.Contains("Unknown"), "Build details");
                if (exercise) CheckNavigation(window, vm);
                vm.StatusText = "Streaming";
                window.MinWidth = 840;
                window.MinHeight = 460;
                window.Width = 960;
                window.Height = 540;
                vm.IsContinuousAcquiring = true;
                Pump();
                Capture(window, "compact-960x540");
                if (exercise)
                {
                    var badge = Get<Button>("McaGeometryWarningBadge");
                    var progress = Get<ProgressBar>("McaProgress");
                    Check(badge.IsEffectivelyVisible && progress.IsEffectivelyVisible &&
                        badge.TranslatePoint(default, window)!.Value.Y >= progress.TranslatePoint(new Point(0, progress.Bounds.Height), window)!.Value.Y,
                        "Geometry warning obscured MCA progress");
                }
                Check(Get<Button>("GlobalStopButton").TranslatePoint(new Point(), window)!.Value.X is > 0 and < 900,
                    "Offscreen Stop in compact mode");
                vm.IsContinuousAcquiring = false;
                Pump();
                Check(Get<Button>("CompactDisplayButton").IsEffectivelyVisible && Get<Border>("McaSeriesToolbar").IsVisible &&
                    !Get<StackPanel>("InlineOverlays").IsVisible && Get<ToggleButton>("SelectPeakButton").IsEffectivelyVisible,
                    "Compact mode lost the series controls or overlay menu");
                var overflow = (MenuFlyout)Get<Button>("CompactDisplayButton").Flyout!;
                overflow.ShowAt(Get<Button>("CompactDisplayButton"));
                Pump();
                var overlays = overflow.Items.OfType<MenuItem>().ToArray();
                var expected = overlays.Single(i => Equals(i.Header, "Expected lines"));
                bool wasVisible = vm.ShowExpectedLines;
                Check(overlays.Length == 3 && expected.IsChecked == wasVisible, "Overlay check marks");
                Click(expected);
                overflow.Hide();
                Check(vm.ShowExpectedLines != wasVisible && Get<Button>("CompactDisplayButton").Content!.ToString()!
                    .Contains($"({overlays.Count(i => i.IsChecked)})"), "Overlay command or count was stale");
                window.Width = size.Width;
                window.Height = size.Height;
                Pump();
                Check(!Get<Button>("CompactDisplayButton").IsVisible && Get<Border>("McaSeriesToolbar").IsVisible,
                    "Series toolbar did not return after resize");
            }
            finally { window.Close(); }
        }
        Console.WriteLine("PASS shell catalogs, command routes, review isolation, View, focus, compact bounds and busy locks.");
    }

    private static void CheckNavigation(MainWindow window, MainViewModel vm)
    {
        var menu = window.FindControl<Menu>("MainMenuBar")!;
        MenuItem ByTag(string id) => menu.GetLogicalDescendants().OfType<MenuItem>().Single(i => Equals(i.Tag, id));
        void Cancel(ExperimentSetupDialog setup) => Click(setup.FindControl<Button>("CancelButton")!);
        Click(window.FindControl<MenuItem>("TemplatesMenuItem")!);
        var setup = window.OwnedWindows.OfType<ExperimentSetupDialog>().Single();
        var manager = setup.OwnedWindows.OfType<TemplateManagerDialog>().Single();
        manager.Close();
        Pump();
        Cancel(setup);
        var files = Child(window.FindControl<MenuItem>("DetectorMenu")!, "Detector files");
        foreach (string action in new[] { "Open", "Save" })
        {
            Click(Child(files, action + " legacy detector JSON…"));
            setup = window.OwnedWindows.OfType<ExperimentSetupDialog>().Single();
            Check(setup.SelectedSection == SetupSection.Detector && ((PickerSetup)setup).PickerTitle == action + " legacy detector JSON",
                "Wrong legacy picker route " + action);
            Cancel(setup);
        }
        Click(window.FindControl<Button>("SetupButton")!);
        setup = window.OwnedWindows.OfType<ExperimentSetupDialog>().Single();
        Check(setup.SelectedSection == SetupSection.Detector, "Setup button lost the last editor");
        foreach (var (section, search) in new[] { (SetupSection.Source, "NuclideSearchBox"), (SetupSection.Materials, "MaterialSearchBox") })
        {
            setup.SelectedSection = section;
            Pump();
            setup.FindControl<Button>("CancelButton")!.Focus();
            Press(setup, Key.F, RawInputModifiers.Control);
            Check(setup.FindControl<TextBox>(search)!.IsFocused, "Search focus lost in " + section);
        }
        Cancel(setup);
        Click(Child(window.FindControl<MenuItem>("PhysicsMenu")!, "Advanced decay handling…"));
        setup = window.OwnedWindows.OfType<ExperimentSetupDialog>().Single();
        Check(setup.SelectedSection == SetupSection.Physics && setup.GetLogicalDescendants().OfType<ComboBox>().Distinct()
            .Single(c => Equals(c.Tag, nameof(vm.DecayTimingModeIndex))).IsKeyboardFocusWithin, "Advanced decay handling focus");
        Cancel(setup);
        Click(ByTag("xray_100kvp"));
        Respond(window, true);
        Check(vm.IsHistogramSpectrumMode && vm.SpectrumBins.Count == vm.SpectrumBinPresets.Single(b => b.Id == "xray_100kvp").Bins.Count,
            "Binned preset did not populate");
        Click(ByTag("Cs137"));
        Check(Review(window).FindControl<TextBlock>("Details")!.Text!.Contains("Radioactive decay") && vm.IsHistogramSpectrumMode,
            "Mode changed before confirmation");
        Respond(window, false);
        Click(ByTag("nai-well-3x3"));
        Check(Review(window).FindControl<TextBlock>("Details")!.Text!.Contains("In-well placement") && !vm.SourceInWell,
            "Detector applied automatic placement before review");
        Respond(window, true);
        Check(vm.CanBeInWell && ByTag("well").IsEnabled, "Well eligibility failed");
        vm.DetectorRadiusMm += 0.1;
        var detector = window.FindControl<MenuItem>("DetectorMenu")!;
        detector.Open();
        Pump();
        Check(Items(detector).Any(i => Equals(i.Header, "Presets · Custom")), "Edited definition still labeled preset");
        menu.Close();
        Click(ByTag("nai-3x3"));
        Respond(window, true);
        vm.StandoffDistanceMm = 0.5;
        var plate = menu.GetLogicalDescendants().OfType<MenuItem>().Single(i => i.Tag is EnvironmentAccessoryOption { Id: "attenuation-plate" });
        Click(plate);
        Check(Review(window).FindControl<TextBlock>("Details")!.Text!.Contains("Source standoff") && vm.StandoffDistanceMm == 0.5,
            "Unreviewed fitted source displacement");
        Respond(window, false);
        Check(!vm.IsAttenuationPlateSelected && vm.StandoffDistanceMm == 0.5, "Fitted source escaped Cancel");
        Click(plate);
        Respond(window, true);
        var aperture = window.FindControl<MenuItem>("ApertureMenuItem")!;
        bool wasEnabled = vm.NarrowBeamApertureEnabled;
        Click(aperture);
        if (window.OwnedWindows.Any()) Respond(window, true);
        Check(aperture.IsVisible && vm.NarrowBeamApertureEnabled != wasEnabled, "Aperture route");
        Click(ByTag("marinelli"));
        Check(vm.HasGeometryWarning, "Expected a geometry clash");
        Click(window.FindControl<Button>("FooterGeometryWarningBadge")!);
        setup = window.OwnedWindows.OfType<ExperimentSetupDialog>().Single();
        Check(setup.SelectedSection == SetupSection.Environment &&
            setup.WorkingViewModel.GetGeometryWarningSummary().OverlappingCustomObjects.Contains(setup.WorkingViewModel.SelectedCustomObject!) &&
            setup.FindControl<ListBox>("CustomObjectsList")!.SelectedItem == setup.WorkingViewModel.SelectedCustomObject &&
            setup.GetLogicalDescendants().OfType<TextBox>().Any(t => Equals(t.Tag, "SelectedCustomObject.XMm") && t.IsFocused),
            "Geometry link did not select the clashing object and focus its position editor");
        Cancel(setup);
    }
}
