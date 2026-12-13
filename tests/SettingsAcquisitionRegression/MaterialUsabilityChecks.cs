using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

internal static class MaterialUsabilityChecks
{
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static string Config(MainViewModel vm) => JsonSerializer.Serialize(vm.CreateSimulationConfig());
    private static void Invoke(ExperimentSetupDialog d, string name) => typeof(ExperimentSetupDialog).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(d, new object?[] { null, null });

    public static void Run(bool render = false)
    {
        var live = new MainViewModel();
        string original = Config(live);
        var dialog = new ExperimentSetupDialog(live, SetupSection.Materials)
        { Width = 1140, Height = 740, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-20_000, -20_000) };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        Require(dialog.FindControl<Border>("MaterialLibrarySection")!.Child is Grid && !dialog.FindControl<TabItem>("MaterialsTab")!.GetLogicalDescendants().OfType<Expander>().Any(), "Material library is still collapsible");
        var work = dialog.WorkingViewModel;
        string compositionBeforeBrowsing = JsonSerializer.Serialize(work.CustomMaterials);
        var library = dialog.FindControl<ListBox>("MaterialLibraryList")!;
        foreach (var entry in work.FilteredMaterialLibrary.Where(e => !e.IsHeader).Reverse().Concat(work.FilteredMaterialLibrary.Where(e => !e.IsHeader)).ToArray())
        {
            library.SelectedItem = entry;
            Dispatcher.UIThread.RunJobs();
            var root = (Control)dialog.Content!; root.Measure(new Size(1140, 740)); root.Arrange(new Rect(0, 0, 1140, 740)); Dispatcher.UIThread.RunJobs();
            dialog.RefreshValidation();
            Require(JsonSerializer.Serialize(work.CustomMaterials) == compositionBeforeBrowsing, "Browsing a material changed stored element symbols or fractions: " + entry.Name);
            Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Selecting a valid material created validation errors: " + entry.Name + ": " + dialog.FindControl<TextBlock>("ValidationStatus")!.Text);
            foreach (var picker in dialog.GetLogicalDescendants().OfType<ComboBox>().Distinct().Where(c => c.Tag as string == "ElementSymbol" && c.DataContext is MaterialElementFraction))
                Require(picker.SelectedItem is ElementItem element && element.Symbol == ((MaterialElementFraction)picker.DataContext!).ElementSymbol, "Element picker is blank or disagrees with its material: " + entry.Name);
        }
        library.SelectedItem = work.FilteredMaterialLibrary.First(e => e.Custom?.Id == "Custom_StainlessSteel_304");
        Dispatcher.UIThread.RunJobs();
        var material = work.SelectedCustomMaterial!;
        var elementPicker = dialog.GetLogicalDescendants().OfType<ComboBox>().First(c => c.Tag as string == "ElementSymbol" && ReferenceEquals(c.DataContext, material.Elements[0]));
        elementPicker.SelectedItem = PeriodicTable.Find("C");
        Dispatcher.UIThread.RunJobs();
        Require(material.Elements[0].ElementSymbol == "C" && Equals(elementPicker.SelectedItem, material.Elements[0].SelectedElement), "Choosing an element did not update the intended composition row");
        elementPicker.SelectedItem = PeriodicTable.Find("Fe");
        Dispatcher.UIThread.RunJobs();
        Require(JsonSerializer.Serialize(work.CustomMaterials) == compositionBeforeBrowsing, "Restoring an element affected other composition rows");
        material.Elements[0].MassFractionPercent = 1;
        Dispatcher.UIThread.RunJobs(); dialog.RefreshValidation();
        Require(material.TotalFractionPercent == 31 && Math.Abs(material.Elements[0].EffectiveMassFractionPercent!.Value - 100.0 / 31) < 1e-12, "Composition preview is wrong or draft amounts were rewritten");
        Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled && work.MaterialCompositionStatus.Contains("scaled proportionally"), "A normalizable composition still blocks Save");
        Require(!dialog.GetLogicalDescendants().OfType<TextBox>().Where(t => t.Tag as string == "MassFractionPercent").Any(DataValidationErrors.GetHasErrors), "Composition-total warning was attached to a fraction cell");
        Require(Config(live) == original, "Editing draft composition changed live settings");
        var amountInput = dialog.GetLogicalDescendants().OfType<TextBox>().First(t => t.Tag as string == "MassFractionPercent");
        foreach (string invalidText in new[] { "", "not a number", "-1" })
        {
            amountInput.Text = invalidText;
            Dispatcher.UIThread.RunJobs(); dialog.RefreshValidation();
            Require(!dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Invalid amount text kept Save enabled: " + invalidText);
            var root = (Control)dialog.Content!; root.Measure(new Size(1140, 740)); root.Arrange(new Rect(0, 0, 1140, 740)); Dispatcher.UIThread.RunJobs();
            Require(amountInput.Parent is Control row && row.Bounds.Height < 100, "An amount error expanded its row into a tall warning column");
            amountInput.Text = "1";
            Dispatcher.UIThread.RunJobs(); dialog.RefreshValidation();
        }
        Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled && material.Elements[0].MassFractionPercent == 1, "Correcting invalid amount text did not restore the normalizable draft");
        if (render)
        {
            library.SelectedItem = work.FilteredMaterialLibrary.First(e => e.Custom?.Id == "Custom_Soil_Sediment");
            Dispatcher.UIThread.RunJobs(); dialog.RefreshValidation();
            var soilContent = (Control)dialog.Content!;
            soilContent.Measure(new Size(1140, 740)); soilContent.Arrange(new Rect(0, 0, 1140, 740)); Dispatcher.UIThread.RunJobs();
            string soilDirectory = Path.Combine(AppContext.BaseDirectory, "settings-ui"); Directory.CreateDirectory(soilDirectory);
            using (var soilImage = new RenderTargetBitmap(new PixelSize(1140, 740), new Vector(96, 96)))
            { soilImage.Render(soilContent); soilImage.Save(Path.Combine(soilDirectory, "Materials-soil-selection.png")); }
            library.SelectedItem = work.FilteredMaterialLibrary.First(e => e.Custom?.Id == "Custom_StainlessSteel_304");
            Dispatcher.UIThread.RunJobs(); dialog.RefreshValidation();
            var content = (Control)dialog.Content!;
            content.Measure(new Size(1140, 740)); content.Arrange(new Rect(0, 0, 1140, 740)); Dispatcher.UIThread.RunJobs();
            string directory = Path.Combine(AppContext.BaseDirectory, "settings-ui"); Directory.CreateDirectory(directory);
            using var bitmap = new RenderTargetBitmap(new PixelSize(1140, 740), new Vector(96, 96));
            bitmap.Render(content); bitmap.Save(Path.Combine(directory, "Materials-normalization-preview.png"));
        }
        Invoke(dialog, "OnCancelClicked");
        Require(Config(live) == original, "Cancel retained automatic normalization or draft edits");

        var save = new ExperimentSetupDialog(live, SetupSection.Materials);
        var draft = save.WorkingViewModel.SelectedCustomMaterial!;
        draft.Elements[0].MassFractionPercent = 1;
        Invoke(save, "OnSaveClicked");
        Require(save.IsCommitted && draft.Elements[0].MassFractionPercent == 1, "Save rewrote the draft or failed to commit");
        var stored = live.CustomMaterials[0];
        Require(stored.IsNormalized && Math.Abs(stored.Elements[0].MassFractionPercent - 100.0 / 31) < 1e-12, "Saved material was not normalized");
        var reopened = new ExperimentSetupDialog(live, SetupSection.Materials);
        Require(reopened.WorkingViewModel.SelectedCustomMaterial!.Elements[0].MassFractionPercent == stored.Elements[0].MassFractionPercent, "Reopened material did not display the stored percentages");
        string beforeNoOp = Config(live);
        Invoke(reopened, "OnSaveClicked");
        Require(Config(live) == beforeNoOp, "A no-op Save renormalized already-normalized values");

        foreach (double invalid in new[] { -1.0, double.NaN, double.PositiveInfinity })
        {
            var bad = live.CreateConfigurationWorkingCopy();
            bad.CustomMaterials[0].Elements[0].MassFractionPercent = invalid;
            Require(bad.ValidateConfiguration(allowMaterialNormalization: true).Any(e => e.Section == SetupSection.Materials), "Invalid amount accepted for automatic normalization");
        }
        var zero = live.CreateConfigurationWorkingCopy();
        foreach (var element in zero.CustomMaterials[0].Elements) element.MassFractionPercent = 0;
        Require(zero.ValidateConfiguration(true).Any(e => e.Section == SetupSection.Materials), "All-zero composition accepted");
        bool rejected = false;
        try { live.CommitConfigurationFromWorkingCopy(zero); } catch (ArgumentException) { rejected = true; }
        Require(rejected && Config(live) == beforeNoOp, "Invalid composition partially committed");

        var browser = new ExperimentSetupDialog(live, SetupSection.Materials);
        var vm = browser.WorkingViewModel;
        Require(vm.FilteredMaterialLibrary.Any(e => e.Custom != null) && vm.FilteredMaterialLibrary.Any(e => e.Builtin != null), "Library does not combine custom and built-in materials");
        vm.MaterialSearchText = "g4_water";
        Require(vm.FilteredMaterialLibrary.Count(e => !e.IsHeader) == 1 && vm.FilteredMaterialLibrary.Any(e => e.Builtin?.Id == "G4_WATER"), "Identifier search failed");
        vm.MaterialSearchText = "H₂O";
        Require(vm.FilteredMaterialLibrary.Any(e => e.Builtin?.Id == "G4_WATER"), "Formula search failed");
        vm.MaterialSearchText = "Iron";
        Require(vm.FilteredMaterialLibrary.Any(e => e.Custom?.Id == stored.Id), "Custom element search failed");
        vm.MaterialSearchText = "";
        string assignments = Config(vm);
        vm.SelectedMaterialLibraryEntry = vm.FilteredMaterialLibrary.First(e => e.Builtin?.Id == "G4_WATER");
        Dispatcher.UIThread.RunJobs(); browser.RefreshValidation();
        Require(vm.IsBuiltinMaterialSelected && !vm.IsCustomMaterialSelected && !browser.FindControl<Grid>("CustomMaterialEditor")!.IsVisible, "Built-in selection did not show read-only details");
        Require(!browser.FindControl<StackPanel>("BuiltinMaterialDetails")!.GetLogicalDescendants().Any(c => c is TextBox or NumericUpDown), "Built-in reference offers an editable composition");
        Require(Config(vm) == assignments, "Browsing built-in materials changed physical assignments");
        vm.MaterialSearchText = "No matching materials anywhere";
        Dispatcher.UIThread.RunJobs();
        Require(vm.HasNoMaterialMatches && vm.SelectedBuiltinMaterial?.Id == "G4_WATER" && Config(vm) == assignments, "Filtering silently changed the selected detail or assignments");
        vm.MaterialSearchText = "";
        vm.SelectedMaterialLibraryEntry = vm.FilteredMaterialLibrary.First(e => e.Custom != null);
        Require(vm.IsCustomMaterialSelected && !vm.IsBuiltinMaterialSelected, "Custom editor cannot be restored");
        Require(!browser.GetLogicalDescendants().OfType<Slider>().Any() && !browser.GetLogicalDescendants().OfType<NumericUpDown>().Any(n => n.Tag as string == "Threads"), "Settings retained a duplicate CPU thread editor");
        Require(browser.FindControl<TabItem>("SourceTab")!.Header!.ToString()!.Contains("Source") && !browser.FindControl<TabItem>("SourceTab")!.Header!.ToString()!.Contains("Geometry"), "Source tab was not renamed");
        var defaults = new ExperimentSetupDialog(new MainViewModel(), SetupSection.Source);
        Require(defaults.GetLogicalDescendants().OfType<Expander>().Distinct().All(e => !e.IsExpanded), "Fresh session settings panels are not collapsed by default");
        defaults.Close();
        int threads = vm.Threads;
        Invoke(browser, "OnSaveClicked");
        Require(live.Threads == threads, "Removing the thread editor changed the saved thread value");
        Console.WriteLine("PASS normalization preview/save/cancel/no-op behavior, invalid compositions, unified material search, read-only built-ins, browsing isolation, collapse defaults and thread preservation.");
    }
}
