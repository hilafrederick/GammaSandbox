using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using static ExperimentSetupTransactionalRegression.ResultReviewRegression;

namespace ExperimentSetupTransactionalRegression;

internal static partial class SetupTemplateUiRegression
{
    internal static void RunWorkflow(string? output = null)
    {
        if (output != null)
        {
            if (Directory.Exists(output)) throw new IOException("Choose a fresh capture directory.");
            Directory.CreateDirectory(output);
        }
        Require(SetupTemplateService.GetDefaultTemplatesDirectory() == Path.Combine(AppContext.BaseDirectory, "config", "templates"),
            "Regression must use portable storage");
        var library = Directory.CreateTempSubdirectory("GammaSandbox-templates-");
        try
        {
            ExerciseFileCommands(library.CreateSubdirectory("files").FullName);
            ExerciseCatalog(library.CreateSubdirectory("catalog").FullName);
            foreach (var mode in new[] { AppAppearanceMode.Light, AppAppearanceMode.Dark })
            foreach (var size in new[] { new Size(1040, 620), new Size(1280, 840) })
            {
                if (output == null && mode == AppAppearanceMode.Dark) continue;
                var root = library.CreateSubdirectory($"{mode}-{size.Width}").FullName;
                ExerciseDraft(root, size, mode, output);
            }
        }
        finally { library.Delete(recursive: true); }
        Console.WriteLine("PASS toolbar, cached manager, scope, disk persistence, review isolation, standoff and fresh file guards.");
    }

    // Substitute only the native picker. Exercise the real modal commands and files.
    private sealed class PickerSetup(MainViewModel live) : ExperimentSetupDialog(live, SetupSection.Detector)
    {
        public IStorageFile? Choice;
        internal override Task<IStorageFile?> PickTemplateInputAsync(Window owner, string title) => Task.FromResult(Choice);
        internal override Task<IStorageFile?> PickTemplateOutputAsync(Window owner, FilePickerSaveOptions options) =>
            Task.FromResult(Choice);
    }

    private static void ExerciseFileCommands(string root)
    {
        var live = new MainViewModel { SelectedEnvironmentPresetIndex = 0 };
        var setup = new PickerSetup(live) { TemplatesDirectoryOverride = Path.Combine(root, "library") };
        var service = new SetupTemplateService();
        GuiBaselineCapture.ShowOffscreen(setup, new(1280, 840));
        WaitUntil(() => !setup.ScanningLibrary, "Initial library scan");
        var draft = setup.WorkingViewModel;
        var before = draft.CreateConfigurationSnapshot();
        try
        {
            var well = live.CreateConfigurationWorkingCopy();
            well.SelectedDetectorPresetId = "nai-well-3x3";
            well.SourceInWell = true;
            well.StandoffDistanceMm = 5;
            draft.StandoffDistanceMm = 5;
            string legacy = Path.Combine(root, "detector.json");
            File.WriteAllText(legacy, well.SaveDetectorConfiguration());
            using var detectorFile = FileAt(legacy);
            setup.Choice = detectorFile;
            Click(setup, "LoadDetectorButton");
            Require(Text(Review(setup), "Details").Contains("In-well placement") && !draft.SourceInWell,
                "Legacy placement not shown before applying");
            Respond(setup, true);
            WaitUntil(() => draft.SourceInWell, "Legacy file must restore source placement in the working copy");
            Require(draft.SelectedDetectorPresetId == "nai-well-3x3" && !live.SourceInWell,
                "Dedicated legacy route did not preserve the well preset or changed live placement");
            draft.SourceInWell = false;
            var scoped = setup.OpenScopedTemplateFileAsync(detectorFile, sharedOnly: false, SetupTemplateScope.Detector);
            Respond(setup, true);
            WaitUntil(() => scoped.IsCompleted, "Scoped conversion did not finish");
            scoped.GetAwaiter().GetResult();
            Require(!draft.SourceInWell, "Scoped legacy conversion must not replace the Source section");

            var destination = Path.Combine(root, "output.gsx.json");
            File.WriteAllText(destination, "");
            using var output = FileAt(destination);
            setup.Choice = output;
            Click(setup, "SaveDetectorButton");
            WaitUntil(() => Text(setup, "ValidationStatus").Contains("Saved legacy"), "Legacy export");
            Require(DetectorConfigurationPersistence.Load(File.ReadAllText(destination)).DetectorPresetId == "nai-well-3x3",
                "Legacy detector writer lost its preset");

            var manager = OpenManager(setup);
            Click(manager, "SaveFile");
            ClickOwnedDialogButton(setup, "Save draft to file", "Save");
            WaitUntil(() => Text(setup, "ValidationStatus").Contains("output.gsx.json") &&
                !Text(setup, "ValidationStatus").Contains("legacy"), "Scoped export");
            var exported = service.LoadFromFile(destination, allowLegacyDetectorJson: false);
            Require(exported.Scope == SetupTemplateScope.Detector && exported.Detector!.Topology == "well_type",
                "File export did not write the active section");
            setup.Choice = null;
            Click(setup, "ImportUserTemplateButton");
            Require(setup.LibraryEntries.Count == 0, "Cancelled import wrote a file");
            setup.Choice = output;
            Click(setup, "ImportUserTemplateButton");
            WaitUntil(() => setup.LibraryEntries.Count == 1, "Import to library");
            string imported = setup.GetSelectedUserTemplate()!.FilePath;
            string copy = Path.Combine(root, "export.gsx.json");
            File.WriteAllText(copy, "");
            using var copyFile = FileAt(copy);
            setup.Choice = copyFile;
            manager = OpenManager(setup);
            Click(manager, "ExportUserTemplateButton");
            WaitUntil(() => setup.TemplateNotice?.Contains("Exported") == true, "Manager export");
            Require(service.Serialize(service.LoadFromFile(copy)) == service.Serialize(service.LoadFromFile(imported)),
                "Manager export differs from selected document");
            Click(manager, "OpenFile");
            ClickOwnedDialogButton(setup, "Open file into draft", "Choose file…");
            Respond(setup, false);
            Click(setup, "CancelButton");
            Require(File.Exists(imported) && File.Exists(destination) && File.Exists(copy) &&
                !live.CreateConfigurationSnapshot().HasAnyChanges(before), "File writes or live state changed on Cancel");
        }
        finally { if (setup.IsVisible) Click(setup, "CancelButton"); }

        IStorageFile FileAt(string path) => setup.StorageProvider.TryGetFileFromPathAsync(path).GetAwaiter().GetResult()!;
    }

    private static void WaitUntil(Func<bool> done, string reason)
    {
        var timer = Stopwatch.StartNew();
        while (!done() && timer.Elapsed.TotalSeconds < 10)
        {
            Dispatcher.UIThread.RunJobs();
            System.Threading.Thread.Sleep(5);
        }
        Require(done(), reason);
    }

    private static void ExerciseCatalog(string root)
    {
        var service = new SetupTemplateService();
        var live = new MainViewModel();
        var setup = new ExperimentSetupDialog(live, SetupSection.Source) { TemplatesDirectoryOverride = root };
        GuiBaselineCapture.ShowOffscreen(setup, new(1280, 840));
        WaitUntil(() => !setup.ScanningLibrary, "Initial library scan");
        try
        {
            var doc = live.ExportSetupTemplate(SetupTemplateScope.Physics, "Physics");
            for (int i = 0; i < 500; i++)
            {
                doc.Name = $"Physics {i:D3}";
                doc.Id = $"physics-{i:D3}";
                service.SaveToFile(doc, Path.Combine(root, $"{i}.gsx.json"));
            }
            setup.SelectedSection = SetupSection.Physics;
            Require(setup.GetSelectedUserTemplate() == null, "A tab change rescanned the directory");
            var manager = OpenManager(setup);
            var rows = manager.FindControl<ListBox>("Entries")!;
            var search = manager.FindControl<TextBox>("Search")!;
            var timer = Stopwatch.StartNew();
            Click(manager, "RefreshLibrary");
            WaitUntil(() => !setup.ScanningLibrary, "Refresh did not finish");
            double scan = timer.Elapsed.TotalMilliseconds;
            Require(rows.ItemCount == 500 && rows.GetRealizedContainers().Count() < 100,
                "The manager must virtualize the large template library");
            timer.Restart();
            search.Text = "pHySiCs 493";
            Dispatcher.UIThread.RunJobs();
            Require(rows.ItemCount == 1 && ((TemplateLibraryEntry)rows.SelectedItem!).Summary.Id == "physics-493",
                "Large library search failed");
            Console.WriteLine($"500 entries including layout · scan {scan:F1} ms, search {timer.Elapsed.TotalMilliseconds:F1} ms");
            Click(manager, "CloseButton");
            setup.SelectedSection = SetupSection.Source;
            Require(Text(setup, "EmptyTemplates").Contains("No matching"), "Empty scope confused with empty library");
            foreach (var scope in Enum.GetValues<SetupTemplateScope>())
                service.SaveToFile(live.ExportSetupTemplate(scope, $"Catalog {scope}"), Path.Combine(root, $"{scope}.gsx.json"));
            var oldScan = setup.ScanLibraryAsync();
            setup.RefreshUserTemplates();
            var cache = setup.LibraryEntries;
            WaitUntil(() => oldScan.IsCompleted, "Overlapping library scan");
            oldScan.GetAwaiter().GetResult();
            Require(ReferenceEquals(cache, setup.LibraryEntries), "Earlier scan replaced the updated library");
            var combo = setup.FindControl<ComboBox>("UserTemplatesComboBox")!;
            foreach (var tab in Enum.GetValues<SetupSection>())
            {
                setup.SelectedSection = tab;
                var entries = combo.Items.OfType<TemplateLibraryEntry>().ToArray();
                Require(ReferenceEquals(cache, setup.LibraryEntries) && entries[0].Summary.Scope == SetupTemplateScope.FullSetup &&
                    entries.Skip(1).All(e => e.Summary.Scope == setup.GetActiveTabScope()) && entries.Length >= 2,
                    $"Wrong scope or rescanned library on {tab}");
                combo.SelectedItem = entries.Last();
                Click(setup, "ApplyUserTemplateButton");
                Require(Text(Review(setup), "Heading").Contains(TemplatePromptDialogs.FormatScopeLabel(setup.GetActiveTabScope())),
                    $"Review omitted actual scope on {tab}");
                Respond(setup, false);
            }

            var draft = setup.WorkingViewModel;
            draft.Seed++;
            setup.SelectedSection = SetupSection.Physics;
            Click(setup, "ApplyUserTemplateButton");
            Require(Text(Review(setup), "Details").Contains("Acquisition & MCA"), "Prior edits missing from live comparison");
            draft.TotalEvents += 100;
            Respond(setup, true);
            Require(draft.TotalEvents == live.TotalEvents + 100 && draft.Seed == live.Seed + 1 &&
                !setup.FindControl<TextBlock>("TemplateOrigin")!.IsVisible, "Concurrent changes survived the guard incorrectly");

            setup.Width = 1040;
            Dispatcher.UIThread.RunJobs();
            setup.UpdateLayout();
            Require(Equals(setup.FindControl<Button>("TemplateFilesButton")!.Content, "More…"),
                "Resizing should expose the compact menu");
            setup.Width = 1280;
            Dispatcher.UIThread.RunJobs();
            setup.UpdateLayout();
            Require(ReferenceEquals(cache, setup.LibraryEntries) && setup.FindControl<Button>("ManageUserTemplatesButton")!.IsVisible,
                "Resizing must restore actions without rescanning");

            // Both file actions are reachable from the manager and start on the active section.
            manager = OpenManager(setup);
            Click(manager, "OpenFile");
            CheckScope("Open file into draft");
            manager = OpenManager(setup);
            Click(manager, "SaveFile");
            CheckScope("Save draft to file");

            void CheckScope(string title)
            {
                var prompt = setup.OwnedWindows.Single();
                var scopes = prompt.GetLogicalDescendants().OfType<ComboBox>().Single();
                Require(prompt.Title == title && scopes.ItemCount == 7 &&
                    scopes.SelectedItem is TemplatePromptDialogs.ScopeOption { Scope: SetupTemplateScope.Physics },
                    $"Scope selector did not default to Physics in {title}");
                ClickOwnedDialogButton(setup, title, "Cancel");
            }
        }
        finally { Click(setup, "CancelButton"); }
    }

    private static string Text(Window owner, string name) => owner.FindControl<TextBlock>(name)!.Text ?? "";

    private static void ExerciseDraft(string root, Size size, AppAppearanceMode mode, string? output)
    {
        bool narrow = size.Width == 1040;
        var live = new MainViewModel { AppearanceMode = mode, SelectedEnvironmentPresetIndex = 0 };
        ConfigureEnvironmentSetupTarget(live, "nai-2x2", "point_disk", 0);
        var paused = new PausedAcquisition(live);
        var original = live.CreateConfigurationSnapshot();
        var service = new SetupTemplateService();
        var setup = new ExperimentSetupDialog(live, SetupSection.Physics) { TemplatesDirectoryOverride = root };
        var draft = setup.WorkingViewModel;
        var donor = live.CreateConfigurationWorkingCopy();
        donor.DetectorRadiusMm += 2;
        donor.StandoffDistanceMm = 32;
        donor.CorrelatedGamma = !donor.CorrelatedGamma;
        donor.Seed++;
        var document = donor.ExportSetupTemplate(SetupTemplateScope.FullSetup, "Laboratory reference • " + new string('W', 90),
            "Matched detector and source geometry", "A. Reyes", ["bench", "calibration"]);
        string path = Path.Combine(root, "reference.gsx.json");
        GuiBaselineCapture.ShowOffscreen(setup, size);
        WaitUntil(() => !setup.ScanningLibrary, "Empty library scan");
        try
        {
            var files = setup.FindControl<Button>("TemplateFilesButton")!;
            var menu = (MenuFlyout)files.Flyout!;
            Require(Text(setup, "EmptyTemplates").Contains("empty") &&
                !setup.FindControl<Button>("ApplyUserTemplateButton")!.IsVisible && Equals(files.Content, narrow ? "More…" : "Files…"),
                "Incorrect empty state or breakpoint");
            Capture(setup, "empty");
            menu.ShowAt(files);
            Dispatcher.UIThread.RunJobs();
            var actions = menu.Items.OfType<MenuItem>().Where(item => item.IsVisible).ToArray();
            Require(actions.Length == (narrow ? 5 : 2), "File actions lost on resize");
            Capture(TopLevel.GetTopLevel(actions[0])!, "files");
            menu.Hide();
            if (narrow)
            {
                actions.Single(item => item.Name == "MoreSaveTemplate").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            else Click(setup, "SaveUserTemplateButton");
            var metadata = setup.OwnedWindows.Single();
            Require(metadata.Title == "Save draft to library" &&
                metadata.GetLogicalDescendants().OfType<ComboBox>().Single().SelectedItem is
                    TemplatePromptDialogs.ScopeOption { Scope: SetupTemplateScope.Physics }, "Save draft default scope");
            Capture(metadata, "save");
            ClickOwnedDialogButton(setup, metadata.Title!, "Save");
            string saved = setup.GetSelectedUserTemplate()!.FilePath;

            service.SaveToFile(document, path);
            File.WriteAllText(Path.Combine(root, "corrupt.json"), "{");
            setup.RefreshUserTemplates(path);
            Capture(setup, "available");
            if (narrow)
            {
                actions.Single(item => item.Name == "MoreManageTemplates").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            else Click(setup, "ManageUserTemplatesButton");
            var manager = setup.OwnedWindows.OfType<TemplateManagerDialog>().Single();
            if (narrow) { manager.Width = manager.MinWidth; manager.Height = manager.MinHeight; }
            var search = manager.FindControl<TextBox>("Search")!;
            var rows = manager.FindControl<ListBox>("Entries")!;
            var filter = manager.FindControl<ComboBox>("Filter")!;
            foreach (string query in new[] { "reyes", "matched detector", "Bench", "reference.gsx.json" })
            {
                search.Text = query;
                Dispatcher.UIThread.RunJobs();
                Require(rows.ItemCount == 1 && ((TemplateLibraryEntry)rows.SelectedItem!).Summary.FilePath == path,
                    "Search missed " + query);
            }
            filter.SelectedItem = filter.Items.OfType<TemplatePromptDialogs.ScopeOption>().Single(o => o.Scope == SetupTemplateScope.Physics);
            Require(rows.ItemCount == 0 && !manager.FindControl<Button>("ReviewButton")!.IsEnabled, "Filter kept a hidden selection");
            search.Text = "";
            filter.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            rows.SelectedIndex = 0;
            Capture(manager, "manager");
            live.IsTracingTrajectories = true;
            Require(!manager.FindControl<Button>("ReviewButton")!.IsEnabled &&
                !manager.FindControl<Button>("DeleteUserTemplateButton")!.IsEffectivelyEnabled, "Manager ignored busy lock");
            live.IsTracingTrajectories = false;
            Click(manager, "ReviewButton");
            var prompt = Review(setup);
            Require(Text(prompt, "Details").Contains("Changed sections  ·  Source, Detector, Acquisition & MCA, Physics") &&
                    Text(prompt, "Consequence").Contains($"{100_000:N0}") &&
                    Equals(prompt.FindControl<Button>("ConfirmButton")!.Content, "Use in draft") &&
                    !prompt.FindControl<Button>("ExportButton")!.IsVisible,
                "Full setup review from Physics omitted replacements or confused Save with use in draft. " + Text(prompt, "Details"));
            Capture(prompt, "review");
            Respond(setup, false);
            Require(!draft.CreateConfigurationSnapshot().HasAnyChanges(original), "Cancelled preview changed the draft");

            if (output != null)
            {
                var main = new GammaSandbox.MainWindow();
                var experiment = (MainViewModel)main.DataContext!;
                experiment.StopEngineWarmupAsync().GetAwaiter().GetResult();
                experiment.AppearanceMode = mode;
                try
                {
                    GuiBaselineCapture.ShowOffscreen(main, narrow ? new(1200, 700) : new(1400, 880));
                    var previous = new PausedAcquisition(experiment);
                    var opening = main.OpenSharedTemplateAtStartupAsync(path);
                    var liveReview = Review(main);
                    Require(Equals(liveReview.FindControl<Button>("ConfirmButton")!.Content, "Apply to current setup")
                        && liveReview.FindControl<Button>("ExportButton")!.IsVisible, "Live review lost export or destination");
                    Capture(liveReview, "live");
                    Respond(main, false);
                    WaitUntil(() => opening.IsCompleted, "Live review cancellation");
                    opening.GetAwaiter().GetResult();
                    previous.ExpectRetained("live template review");
                }
                finally { main.Close(); }
            }

            Click(setup, "ApplyUserTemplateButton");
            document.Source!.StandoffDistanceMm = 35;
            service.SaveToFile(document, path);
            Respond(setup, true);
            Require(draft.StandoffDistanceMm == original.StandoffDistanceMm && Text(setup, "ValidationStatus").Contains("changed"),
                "Edited library file applied after review");
            Click(setup, "ApplyUserTemplateButton");
            live.IsRunning = true;
            live.IsRunning = false;
            Respond(setup, true);
            Require(draft.StandoffDistanceMm == original.StandoffDistanceMm, "Busy transition failed to invalidate the preview");

            setup.SelectedSection = SetupSection.Acquisition;
            var seed = setup.GetLogicalDescendants().OfType<TextBox>().Distinct().Single(t => Equals(t.Tag, nameof(MainViewModel.Seed)));
            Click(setup, "ApplyUserTemplateButton");
            Review(setup);
            seed.Text = "";
            Respond(setup, true);
            Require(seed.Text == "" && draft.Seed == original.Seed, "Review failed to recheck editor text");
            setup.RefreshValidation();
            Click(setup, "ApplyUserTemplateButton");
            Require(!setup.OwnedWindows.Any() && seed.Text == "" && draft.Seed == original.Seed && setup.PendingImpact == null,
                "Invalid editor text must survive attempted template use");
            seed.Text = original.Seed.ToString();
            setup.RefreshValidation();

            setup.SelectedSection = SetupSection.Environment;
            var accessory = draft.EnvironmentAccessories.Single(a => a.Id == "attenuation-plate").Template!;
            var imported = setup.ImportLibraryTemplate(service.Serialize(accessory));
            Click(setup, "ApplyUserTemplateButton");
            var fit = Review(setup);
            Require(Text(fit, "Details").Contains("Fitted for clearance") && draft.StandoffDistanceMm == original.StandoffDistanceMm,
                "No fitted standoff before applying the template");
            Capture(fit, "fitted");
            Respond(setup, false);
            Require(!draft.CreateConfigurationSnapshot().HasAnyChanges(original), "Cancelled fit affected draft geometry");

            setup.SelectedSection = SetupSection.Detector;
            var incoming = donor.CustomMaterials[0];
            string sharedId = incoming.Id;
            incoming.Name = "Carbon composite";
            incoming.DensityGcm3 = 1.65;
            incoming.Elements.Clear();
            incoming.Elements.Add(new MaterialElementFraction("C", 25));
            incoming.Elements.Add(new MaterialElementFraction("H", 75));
            donor.WindowMaterial = sharedId;
            var conflict = donor.ExportSetupTemplate(SetupTemplateScope.Detector, "Composite window");
            conflict.CustomMaterials.Single().Elements[0].MassFractionPercent = 1;
            conflict.CustomMaterials.Single().Elements[1].MassFractionPercent = 3;
            var conflictingFile = setup.ImportLibraryTemplate(service.Serialize(conflict));
            Click(setup, "ApplyUserTemplateButton");
            var conflictPrompt = setup.OwnedWindows.Single();
            Require(conflictPrompt.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(sharedId) == true),
                "Conflict prompt omitted the affected material ID");
            ClickOwnedDialogButton(setup, "Resolve Custom Material Conflicts", "Cancel");
            Dispatcher.UIThread.RunJobs();
            Require(!setup.OwnedWindows.Any() && !draft.CreateConfigurationSnapshot().HasAnyChanges(original)
                && live.WindowMaterial == original.WindowMaterial, "Cancelling the conflict changed a material or assignment");
            foreach (var (choice, expected) in new[] { ("Keep Existing", "Keep existing"), ("Overwrite", "Overwrite"),
                         ("Import Copy", "Imported copy") })
            {
                Click(setup, "ApplyUserTemplateButton");
                if (choice == "Import Copy") Capture(setup.OwnedWindows.Single(), "conflict");
                ClickOwnedDialogButton(setup, "Resolve Custom Material Conflicts", choice);
                var resolved = Review(setup);
                var details = Text(resolved, "Details");
                Require(details.Contains(expected) && details.Contains(sharedId) &&
                    details.Contains("C 25, H 75 wt%") == (choice != "Keep Existing"),
                    $"Review ignored {choice} or normalization. {details}");
                if (choice != "Import Copy") { Respond(setup, false); continue; }
                Require(details.Contains("(Detector window)") && !draft.CreateConfigurationSnapshot().HasAnyChanges(original),
                    "Import Copy must disclose affected assignments without touching the draft");
                Capture(resolved, "copy");
                Respond(setup, true);
                Require(draft.WindowMaterial != sharedId && draft.CustomMaterials.Single(m => m.Id == draft.WindowMaterial).IsNormalized &&
                    !DetectorLibrary.TryGetMaterial(draft.WindowMaterial, out _) && live.WindowMaterial == original.WindowMaterial,
                    "Applying copy to draft leaked its registry entry or failed to normalize");
            }
            setup.SelectedSection = SetupSection.Physics;
            setup.RefreshUserTemplates(path);
            Click(setup, "ApplyUserTemplateButton");
            Respond(setup, true);
            Require(draft.StandoffDistanceMm == 35 && setup.PendingImpact?.ClearsSpectrum == true &&
                Text(setup, "TemplateOrigin").StartsWith("Based on Full Setup") &&
                !live.CreateConfigurationSnapshot().HasAnyChanges(original), "Draft use changed live state or lost attribution");
            File.Delete(path);
            setup.RefreshUserTemplates();
            draft.Seed++;
            setup.RefreshValidation();
            Require(Text(setup, "TemplateOrigin").StartsWith("Modified") && draft.StandoffDistanceMm == 35,
                "Origin did not survive an external deletion and a later edit");
            Capture(setup, "modified");
            Click(setup, "ReviewChangesButton");
            Respond(setup, false);
            Click(setup, "CancelButton");
            paused.ExpectRetained("full draft then cancel");
            Require(File.Exists(saved) && File.Exists(imported.FilePath) && File.Exists(conflictingFile.FilePath) && !live.CreateConfigurationSnapshot().HasAnyChanges(original),
                "Cancel should keep disk writes and discard draft changes");
        }
        finally { if (setup.IsVisible) Click(setup, "CancelButton"); }

        void Capture(TopLevel top, string state)
        {
            Dispatcher.UIThread.RunJobs();
            top.UpdateLayout();
            var content = (Control)top.Content!;
            var bounds = content.Bounds.Size;
            Require(bounds.Width > 0 && bounds.Height > 0, "Empty " + state);
            if (top is Window window)
            {
                Require(window.ActualThemeVariant == (mode == AppAppearanceMode.Dark ? ThemeVariant.Dark : ThemeVariant.Light),
                    $"Wrong theme for {state}");
                foreach (var button in window.GetLogicalDescendants().OfType<Button>().Where(b =>
                    b.IsEffectivelyVisible && (b.GetLogicalAncestors().Contains(setup.FindControl<Border>("UserTemplatesBar")) ||
                    window is TemplateManagerDialog or ResultReviewDialog)))
                {
                    var offset = button.TranslatePoint(new Point(), content)!.Value;
                    Require(button.Bounds.Width > 0 && new Rect(bounds).Inflate(.01).Contains(new Rect(offset, button.Bounds.Size)),
                        $"{button.Name} clipped in {state} at {offset} / {bounds}");
                }
            }
            if (output == null) return;
            using var image = new RenderTargetBitmap(PixelSize.FromSize(bounds, 1), new Vector(96, 96));
            image.Render(content);
            image.Save(Path.Combine(output, $"{state}-{mode}-{size.Width}x{size.Height}.png"));
        }
    }
}
