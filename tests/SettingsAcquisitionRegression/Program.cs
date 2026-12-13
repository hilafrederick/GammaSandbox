using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using GammaSandbox.Views;
using System.Reflection;
using Avalonia.Media.Imaging;

void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
var vm = new MainViewModel();
var errors = vm.ValidateConfiguration();
Require(errors.Count == 0, "Default configuration invalid: " + string.Join("; ", errors.Select(e => e.Message)));
foreach (var preset in MainViewModel.Presets)
{
    vm.SelectedDetectorPresetId = preset.Id;
    Require(vm.ValidateConfiguration().Count == 0, "Built-in preset rejected: " + preset.Id + ": " + string.Join("; ", vm.ValidateConfiguration().Select(e => e.Message)));
}
vm.SelectedDetectorPresetId = "nai-3x3";
var working = vm.CreateConfigurationWorkingCopy();
working.AddCustomMaterial();
Require(!DetectorLibrary.TryGetMaterial(working.SelectedCustomMaterial!.Id, out _), "Buffered material leaked into global registry before Save");
working.CustomMaterials.First().DensityGcm3 = -1;
bool rejected = false;
try { vm.CommitConfigurationFromWorkingCopy(working); } catch (ArgumentException) { rejected = true; }
Require(rejected && vm.CustomMaterials.All(m => m.DensityGcm3 > 0), "Save operation accepted an invalid transaction");
var materialOnly = vm.CreateConfigurationWorkingCopy();
Require(materialOnly.SelectedCustomMaterial != null && materialOnly.CustomMaterials.Contains(materialOnly.SelectedCustomMaterial), "Material editor selected an orphan from before snapshot loading");
materialOnly.SelectedCustomMaterial!.DensityGcm3 = 7.9;
vm.CommitConfigurationFromWorkingCopy(materialOnly);
Require(vm.CustomMaterials[0].DensityGcm3 == 7.9, "Material-only Save was treated as a no-op");
var tinyChange = vm.CreateConfigurationWorkingCopy();
tinyChange.DetectorRadiusMm += 0.0000001;
Require(tinyChange.CreateConfigurationSnapshot().HasSpectrumAffectingChanges(vm.CreateConfigurationSnapshot()), "A physical change was ignored below a display tolerance");
var material = vm.CustomMaterials.First();
material.Elements[0].MassFractionPercent = -1;
Require(vm.ValidateConfiguration().Any(e => e.Section == SetupSection.Materials), "Invalid unselected material saved");
material.AutoNormalize();
Require(material.Elements[0].MassFractionPercent == -1, "Negative composition normalized");
material.Elements[0].MassFractionPercent = 20;
material.AutoNormalize();
Require(material.IsNormalized, "Explicit normalization failed");
material.Elements[0].MassFractionPercent = double.NaN;
Require(!material.IsNormalized && material.ValidationErrors().Any(), "NaN composition accepted");
Console.WriteLine("PASS default settings and material validation.");
// Use the real desktop controls and bindings; no screenshots or native worker are required here.
Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
AppBuilder.Configure<GammaSandbox.App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
var environmentDialog = new ExperimentSetupDialog(new MainViewModel { Threads = 1, TotalEvents = 37_000, Seed = 9863, MaxEnergyKeV = 3400 }, SetupSection.Environment);
var enclosurePicker = environmentDialog.FindControl<ComboBox>("EnvironmentPresetComboBox")!;
var accessoryPicker = environmentDialog.FindControl<ComboBox>("EnvironmentAccessoryComboBox")!;
environmentDialog.WindowStartupLocation = WindowStartupLocation.Manual;
environmentDialog.Position = new PixelPoint(-20_000, -20_000);
environmentDialog.ShowActivated = environmentDialog.ShowInTaskbar = false;
environmentDialog.Show();
void SelectFit(ComboBox selector, int index)
{
    selector.SelectedIndex = index;
    Dispatcher.UIThread.RunJobs();
    var fit = environmentDialog.OwnedWindows.OfType<ResultReviewDialog>().Single();
    fit.FindControl<Button>("ConfirmButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
}
SelectFit(enclosurePicker, 1);
SelectFit(accessoryPicker, 2);
var environmentVm = environmentDialog.WorkingViewModel;
Require(environmentVm.IsCountingRoom && environmentVm.SelectedEnvironmentAccessory.Id == "low-energy-filter"
        && environmentVm.DetectorTiltThetaDeg == 90
        && environmentVm.ValidateConfiguration().Count == 0,
    "The independent settings controls must combine the room horizontally and its filter without overlaps");
Require(environmentVm.Threads == 1 && environmentVm.TotalEvents == 37_000 && environmentVm.Seed == 9863 && environmentVm.MaxEnergyKeV == 3400,
    "Applying either environment control must preserve acquisition settings");
environmentDialog.FindControl<Button>("CancelButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
var dialog = new ExperimentSetupDialog(new MainViewModel(), SetupSection.Physics);
Require(dialog.SelectedSection == SetupSection.Physics, "Physics route selects wrong tab");
foreach (var section in Enum.GetValues<SetupSection>())
{
    dialog.SelectedSection = section;
    Require(dialog.SelectedSection == section, "Named settings route failed: " + section);
}
dialog.SelectedSection = SetupSection.Source;
dialog.RefreshValidation();
Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Valid dialog cannot save: " + dialog.FindControl<TextBlock>("ValidationStatus")!.Text);
var input = dialog.GetLogicalDescendants().OfType<TextBox>().First(t => t.Tag as string == nameof(MainViewModel.DetectorRadiusMm));
input.Text = "";
dialog.RefreshValidation();
Require(!dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Empty numeric input saved its old value");
Require(dialog.PendingImpact == null, "Empty numeric input previewed the previous bound value");
Require(!dialog.FindControl<TextBlock>("ImpactStatus")!.IsVisible &&
        !dialog.FindControl<Button>("ReviewChangesButton")!.IsVisible,
    "Invalid text left a reassuring impact or allowed review");
Require(!dialog.FindControl<Button>("SaveDetectorButton")!.IsEnabled, "Detector export ignored an invalid editor");
foreach (var panel in dialog.GetLogicalDescendants().OfType<Expander>()) panel.IsExpanded = false;
dialog.RefreshValidation();
Require(!dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Collapsing hid a numeric input error");
input.Text = "38.1";
Dispatcher.UIThread.RunJobs();
dialog.RefreshValidation();
Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Corrected numeric input remains invalid: " + dialog.FindControl<TextBlock>("ValidationStatus")!.Text);
Require(dialog.PendingImpact != null, "Correcting numeric text did not restore the normalized preview");
dialog.WorkingViewModel.DetectorRadiusMm = -1;
dialog.RefreshValidation();
Require(!dialog.FindControl<Button>("SaveButton")!.IsEnabled && DataValidationErrors.GetHasErrors(input), "Physical range error missing from its field");
dialog.WorkingViewModel.DetectorRadiusMm = 38.1;
dialog.RefreshValidation();
Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Corrected physical error annotation did not clear");
var inactiveInput = dialog.GetLogicalDescendants().OfType<TextBox>().First(t => t.Tag as string == nameof(MainViewModel.NewLineEnergyKeV));
inactiveInput.Text = "";
dialog.RefreshValidation();
Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Inactive emission-mode fields block Save");
inactiveInput.Text = "661.657";
foreach (var tab in dialog.FindControl<TabControl>("SetupTabControl")!.Items.OfType<TabItem>().Where(t => t.Name is "EnvironmentTab" or "AcquisitionTab" or "PhysicsTab"))
    Require(!tab.GetLogicalDescendants().OfType<Expander>().Any(e => e.Name?.EndsWith("Disclosure") == true && e.Name != "AdvancedDecaySectionDisclosure"), "A simple settings tab still collapses its main sections: " + tab.Name);
Console.WriteLine("PASS named tabs, actual numeric bindings, and validation of collapsed sections.");
SettingsRefinementChecks.Run();
DecayTimingPresentationChecks.Run();
MaterialUsabilityChecks.Run(args.Contains("--render"));
NuclidePickerChecks.Run(args.Contains("--render"));
if (args.Contains("--render"))
{
    string directory = Path.Combine(AppContext.BaseDirectory, "settings-ui");
    Directory.CreateDirectory(directory);
    dialog.Close();
    dialog = new ExperimentSetupDialog(new MainViewModel(), SetupSection.Detector);
    dialog.Width = 1140;
    dialog.Height = 740;
    dialog.ShowActivated = false;
    dialog.ShowInTaskbar = false;
    dialog.WindowStartupLocation = WindowStartupLocation.Manual;
    dialog.Position = new PixelPoint(-20_000, -20_000);
    dialog.Show();
    var initialContent = (Control)dialog.Content!;
    initialContent.Measure(new Size(1140, 740)); initialContent.Arrange(new Rect(0, 0, 1140, 740));
    Dispatcher.UIThread.RunJobs();
    using (var defaults = new RenderTargetBitmap(new PixelSize(1140, 740), new Vector(96, 96)))
    { defaults.Render(initialContent); defaults.Save(Path.Combine(directory, "Detector-default.png")); }
    foreach (var section in Enum.GetValues<SetupSection>())
    {
        dialog.SelectedSection = section;
        dialog.RefreshValidation();
        foreach (var expander in dialog.GetLogicalDescendants().OfType<Expander>()) expander.IsExpanded = true;
        var content = (Control)dialog.Content!;
        content.Measure(new Size(1140, 740)); content.Arrange(new Rect(0, 0, 1140, 740));
        Dispatcher.UIThread.RunJobs();
        using (var bitmap = new RenderTargetBitmap(new PixelSize(1140, 740), new Vector(96, 96)))
        { bitmap.Render(content); bitmap.Save(Path.Combine(directory, section + ".png")); }
        foreach (var expander in dialog.GetLogicalDescendants().OfType<Expander>().Distinct()) expander.IsExpanded = false;
        content.Measure(new Size(1140, 740)); content.Arrange(new Rect(0, 0, 1140, 740));
        Dispatcher.UIThread.RunJobs();
        using var collapsed = new RenderTargetBitmap(new PixelSize(1140, 740), new Vector(96, 96));
        collapsed.Render(content); collapsed.Save(Path.Combine(directory, section + "-collapsed.png"));
    }
    var advancedDecay = dialog.GetLogicalDescendants().OfType<Expander>().Distinct().Single(e => e.Name == "AdvancedDecaySectionDisclosure");
    advancedDecay.IsExpanded = true;
    var physicsContent = (Control)dialog.Content!;
    physicsContent.Measure(new Size(1140, 740)); physicsContent.Arrange(new Rect(0, 0, 1140, 740));
    Dispatcher.UIThread.RunJobs();
    advancedDecay.BringIntoView();
    Dispatcher.UIThread.RunJobs();
    using (var bitmap = new RenderTargetBitmap(new PixelSize(1140, 740), new Vector(96, 96)))
    { bitmap.Render(physicsContent); bitmap.Save(Path.Combine(directory, "Physics-advanced-decay.png")); }
    Console.WriteLine("Rendered settings to " + directory);
    dialog.Close();
}
if (!args.Contains("--native")) return;
SynchronizationContext.SetSynchronizationContext(null);

using var service = new Geant4SimulationService();
var source = new MainViewModel();
source.Threads = 2;
source.Seed = 4321;
source.Channels = 1024;
source.SelectedEmissionModeIndex = 1;
source.DiscreteLines.Clear();
source.DiscreteLines.Add(new DiscreteLineItem(661.657, 1, "Reproducibility fixture"));
SimulationConfig Config(long count, long offset = 0, bool preserve = false)
{
    var c = source.CreateSimulationConfig(4321, count, acquisitionHistoryOffset: offset);
    c.PreservePrngState = preserve;
    return c;
}
void Equal(McaSpectrum a, McaSpectrum b, string label)
{
    Require(a.RawCounts.SequenceEqual(b.RawCounts), label + ": raw spectrum differs");
    Require(a.SmearedCounts.SequenceEqual(b.SmearedCounts), label + ": processed spectrum differs");
    Require(a.ConvolvedCounts.SequenceEqual(b.ConvolvedCounts), label + ": convolution differs");
    Require(a.FractionalConvolvedCounts!.SequenceEqual(b.FractionalConvolvedCounts!), label + ": fractional convolution differs");
    Require(a.TotalSimulatedHistories == b.TotalSimulatedHistories, label + ": history count differs");
    Require(a.LiveTimeSeconds == b.LiveTimeSeconds && a.TotalScoredEvents == b.TotalScoredEvents, label + ": physical totals differ");
    Console.WriteLine("PASS " + label);
}
var whole = await service.RunSimulationAsync(Config(100_000));
Equal(whole, await service.RunSimulationAsync(Config(100_000)), "fresh repeat 100k");
var split = await service.RunSimulationAsync(Config(40_000));
split.Accumulate(await service.RunSimulationAsync(Config(60_000, 40_000, true)));
Equal(whole, split, "40k + 60k vs 100k");
var after3d = await service.RunSimulationAsync(Config(40_000));
var trajectory = Config(10);
trajectory.Seed = 98765; trajectory.RecordTrajectories = true; trajectory.MaxRecordedTrajectories = 10; trajectory.RestorePrngAfterRun = true;
await service.RunSimulationAsync(trajectory);
after3d.Accumulate(await service.RunSimulationAsync(Config(60_000, 40_000, true)));
Equal(whole, after3d, "intervening 3D trajectory run");
source.Threads = 1;
Equal(whole, await service.RunSimulationAsync(Config(100_000)), "one vs two worker threads");
// Drive the actual F5 command, including Stop/Resume, with the real native service.
source.Threads = 2;
source.TotalEvents = 100_000;
bool stopOnce = true;
source.SpectrumUpdated += s =>
{
    if (stopOnce && source.IsRunning && s?.TotalSimulatedHistories >= 20_000)
    { stopOnce = false; source.StopSimulation(); }
};
await source.RunSimulationAsync();
Require(source.CurrentSpectrum?.TotalSimulatedHistories == 20_000, "Stop discarded or overcommitted completed chunks: " + source.StatusText);
Require(source.RunButtonText.Contains("Resume"), "Interrupted request does not offer Resume");
Require(source.AcquisitionSummary.Contains($"{80_000:N0} remaining") &&
    source.AcquisitionSummary.Contains($"{20_000:N0} retained"), "Interrupted command did not explain retained progress");
source.TotalEvents = 7_000;
Require(source.AcquisitionState is { RetainedHistories: 20_000, PendingTargetHistories: 100_000,
    RemainingHistories: 80_000, NextAction: AcquisitionAction.Resume, IncrementHistories: 7_000 },
    "Interrupted native request used the edited increment");
Require(source.GenerateSpectrumCsv().Contains("20000"), "Partial results cannot be exported");
await source.RunTrajectorySimulationAsync();
await source.RunSimulationAsync();
Equal(whole, source.CurrentSpectrum!, "actual F5 Stop + 3D + Resume to original 100k target");
Require(source.AcquisitionState is { NextAction: AcquisitionAction.Add, NextTargetHistories: 107_000,
    PendingTargetHistories: null }, "Completed request did not expose the edited increment");
Require(source.RunButtonText.Contains("Add") && source.AcquisitionSummary.Contains($"{107_000:N0} total"),
    "Run button or next destination did not follow completion");
source.TotalEvents = 100_000;
source.ClearSpectrum();
Require(!source.RunButtonText.Contains("Resume"), "Clear retained an interrupted target");
await source.RunSimulationAsync();
Equal(whole, source.CurrentSpectrum!, "actual Clear + fresh F5 100k");
source.ClearSpectrum();
bool stopDuringChunk = true;
var foregroundService = (Geant4SimulationService)typeof(MainViewModel).GetField("_simulationService", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(source)!;
foregroundService.ProgressChanged += (_, _) =>
{
    if (stopDuringChunk && source.CurrentSpectrum?.TotalSimulatedHistories == 30_000)
    { stopDuringChunk = false; source.StopSimulation(); }
};
await source.RunSimulationAsync();
Require(source.CurrentSpectrum?.TotalSimulatedHistories == 30_000, "Stop during transport did not retain the last committed prefix: " + source.StatusText);
await source.RunSimulationAsync();
Equal(whole, source.CurrentSpectrum!, "native transport cancellation + resumed 100k");
source.Seed++;
Require(source.CurrentSpectrum == null && !source.RunButtonText.Contains("Resume"), "Changed seed retained an incompatible acquisition");
foregroundService.Dispose();

var decay = new MainViewModel { Threads = 2, Seed = 4321, Channels = 1024, TotalEvents = 80_000 };
decay.ActiveNuclides[0].ActivityKBq = 4e-7; // Co-60 inventory about 96k mean histories.
Require(decay.ActiveAcquisitionClock.MaximumHistories is > 80_000 and < 110_000, "Finite-source fixture inventory changed");
var decayWhole = await service.RunSimulationAsync(decay.CreateSimulationConfig(4321, 80_000));
bool stopDecay = true;
decay.SpectrumUpdated += s =>
{
    if (stopDecay && decay.IsRunning && s?.TotalSimulatedHistories == 30_000)
    { stopDecay = false; decay.StopSimulation(); }
};
await decay.RunSimulationAsync();
Require(decay.CurrentSpectrum?.TotalSimulatedHistories == 30_000, "Decay fixture did not pause at the expected checkpoint");
await decay.RunSimulationAsync();
Equal(decayWhole, decay.CurrentSpectrum!, "finite Co-60 inventory: Resume requests remaining target, not another full increment");
((Geant4SimulationService)typeof(MainViewModel).GetField("_simulationService", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(decay)!).Dispose();
