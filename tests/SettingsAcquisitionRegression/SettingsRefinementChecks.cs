using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

internal static class SettingsRefinementChecks
{
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static string Config(MainViewModel vm) => JsonSerializer.Serialize(vm.CreateSimulationConfig());
    private static Expander Panel(ExperimentSetupDialog dialog, string name) => dialog.GetLogicalDescendants().OfType<Expander>().Distinct().Single(e => e.Name == name + "Disclosure");
    private static void Invoke(ExperimentSetupDialog dialog, string handler) => typeof(ExperimentSetupDialog).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, new object?[] { null, null });

    public static void Run()
    {
        var live = new MainViewModel();
        string initial = Config(live);
        var dialog = new ExperimentSetupDialog(live, SetupSection.Detector);
        var working = dialog.WorkingViewModel;
        var family = dialog.FindControl<ComboBox>("DetectorFamilyComboBox")!;
        var preset = dialog.FindControl<ComboBox>("DetectorPresetComboBox")!;
        foreach (string category in working.DetectorCategories)
        {
            family.SelectedItem = category;
            Dispatcher.UIThread.RunJobs();
            dialog.RefreshValidation();
            Require(working.BrowserDetectorPreset?.Family == category, "Family change retained a detector from another family");
            Require(working.SelectedDetectorPresetChoice != null && preset.SelectedItem is DetectorPresetChoice choice && working.DetectorPresetChoices.Contains(choice), "Family change left a blank or stale preset selector");
            Require(working.CreateSimulationConfig().DetectorPresetId == MainViewModel.Presets.First(p => p.Family == category).Id, "First displayed preset was not applied to the working copy");
            Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Family default cannot save: " + category);
            Require(Config(live) == initial, "Family browsing mutated the live configuration");
            var last = working.DetectorPresetChoices.Last(c => c.Preset != null);
            preset.SelectedItem = last;
            Dispatcher.UIThread.RunJobs();
            Require(working.CreateSimulationConfig().DetectorPresetId == last.Preset!.Id, "Choosing a different displayed preset did not apply it");
        }
        working.DetectorRadiusMm += 0.125;
        Dispatcher.UIThread.RunJobs();
        Require(preset.SelectedItem is DetectorPresetChoice { IsCurrentCustom: true }, "An edited detector is not represented explicitly as custom");
        string edited = Config(working);
        family.SelectedItem = working.DetectorCategory;
        Dispatcher.UIThread.RunJobs();
        Require(Config(working) == edited, "Retaining the same family reset custom edits");
        preset.SelectedItem = null;
        Dispatcher.UIThread.RunJobs();
        Require(preset.SelectedItem is DetectorPresetChoice { IsCurrentCustom: true } && Config(working) == edited, "Clearing the selector left a blank display or lost the valid custom definition");
        var resetChoice = working.DetectorPresetChoices.First(c => c.Preset == working.BrowserDetectorPreset);
        dialog.ShowActivated = dialog.ShowInTaskbar = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Position = new Avalonia.PixelPoint(-20000, -20000);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        preset.SelectedItem = resetChoice;
        Dispatcher.UIThread.RunJobs();
        var review = dialog.OwnedWindows.OfType<ResultReviewDialog>().Single();
        Require(Config(working) == edited, "Choosing a preset discarded the custom definition before approval");
        review.FindControl<Button>("ConfirmButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Require(working.SelectedDetectorPresetId == resetChoice.Preset!.Id && working.SelectedDetectorPresetChoice?.IsCurrentCustom == false, "Explicitly choosing the original preset did not reset custom edits");
        working.DetectorCategory = "Missing family";
        dialog.RefreshValidation();
        Require(working.DetectorPresetChoices.Count == 0 && !dialog.FindControl<Button>("SaveButton")!.IsEnabled, "Empty family silently retained a savable preset");
        Invoke(dialog, "OnCancelClicked");
        Require(Config(live) == initial, "Cancel applied a different detector");

        var save = new ExperimentSetupDialog(live, SetupSection.Detector);
        save.WorkingViewModel.DetectorCategory = DetectorLibrary.Categories[0];
        string expected = Config(save.WorkingViewModel);
        Invoke(save, "OnSaveClicked");
        Require(save.IsCommitted && Config(live) == expected, "Save did not commit the displayed family/preset");

        var preferencesOwner = new MainViewModel();
        var first = new ExperimentSetupDialog(preferencesOwner, SetupSection.Detector);
        Require(!Panel(first, "DetectorPresetSection").IsExpanded && !Panel(first, "DetectorResolutionSection").IsExpanded, "Initial detector disclosure defaults are wrong");
        Panel(first, "DetectorPresetSection").IsExpanded = false;
        Panel(first, "DetectorResolutionSection").IsExpanded = true;
        first.Close();
        var next = new ExperimentSetupDialog(preferencesOwner, SetupSection.Detector);
        Require(!Panel(next, "DetectorPresetSection").IsExpanded && Panel(next, "DetectorResolutionSection").IsExpanded, "Disclosure choices were lost on reopening settings");
        Panel(next, "DetectorResolutionSection").IsExpanded = false;
        var coefficient = next.GetLogicalDescendants().OfType<TextBox>().First(t => t.Tag as string == nameof(MainViewModel.CoeffA));
        coefficient.Text = "";
        next.RefreshValidation();
        Require(Panel(next, "DetectorResolutionSection").IsExpanded && !next.FindControl<Button>("SaveButton")!.IsEnabled, "An invalid collapsed field was not revealed");
        coefficient.Text = next.WorkingViewModel.CoeffA.ToString(CultureInfo.CurrentCulture);
        next.RefreshValidation();
        next.Close();
        var remembered = new ExperimentSetupDialog(preferencesOwner, SetupSection.Detector);
        Require(!Panel(remembered, "DetectorResolutionSection").IsExpanded, "Automatic error reveal overwrote the user's expansion preference");
        Require(!remembered.FindControl<Border>("DetectorDeadLayersSection")!.IsVisible, "NaI displays semiconductor dead-layer controls");
        remembered.WorkingViewModel.SelectedDetectorPresetId = "hpge-bulletized";
        Dispatcher.UIThread.RunJobs();
        Require(remembered.FindControl<Border>("DetectorCoaxialSection")!.IsVisible && !Panel(remembered, "DetectorCoaxialSection").IsExpanded, "New valid topology controls did not retain the collapsed default");
        Require(!remembered.FindControl<StackPanel>("GenericDeadLayerControls")!.IsVisible && remembered.FindControl<StackPanel>("CoaxialDeadLayerControls")!.IsVisible, "Coaxial detector displays generic front/side/rear controls");
        Require(remembered.GetLogicalDescendants().OfType<TextBox>().Distinct().Count(t => t.Tag as string == nameof(MainViewModel.CoaxialOuterDeadLayerMm)) == 1, "Coaxial dead-layer controls were duplicated");
        Require(!remembered.GetLogicalDescendants().OfType<TextBox>().Any(t => t.Tag as string is nameof(MainViewModel.ResolutionMinKeV) or nameof(MainViewModel.ResolutionMaxKeV)), "Reference-range metadata still has prominent editable controls");
        double min = remembered.WorkingViewModel.ResolutionMinKeV, max = remembered.WorkingViewModel.ResolutionMaxKeV;
        remembered.WorkingViewModel.MaxEnergyKeV = 6000;
        Require(remembered.WorkingViewModel.ResolutionMinKeV == min && remembered.WorkingViewModel.ResolutionMaxKeV == max, "MCA energy axis changed reference metadata");
        remembered.Close();

        foreach (var definition in MainViewModel.Presets.Where(p => p.Topology != "coaxial" && !DetectorLibrary.GetMaterial(p.Material).Scintillator))
        {
            var source = new MainViewModel();
            source.SelectedDetectorPresetId = definition.Id;
            source.FrontDeadLayerMm = 0.05; source.SideDeadLayerMm = 0.05; source.RearDeadLayerMm = 0.05;
            var restored = new MainViewModel();
            restored.LoadDetectorConfiguration(source.SaveDetectorConfiguration());
            Require(restored.ShowInactiveDeadLayers && restored.FrontDeadLayerMm == 0.05 && restored.SideDeadLayerMm == 0.05 && restored.RearDeadLayerMm == 0.05, "Supported semiconductor layer values did not round-trip: " + definition.Id);
        }
        var coaxial = new MainViewModel();
        coaxial.SelectedDetectorPresetId = "hpge-bulletized";
        coaxial.CoaxialOuterDeadLayerMm = 0.71; coaxial.CoaxialInnerDeadLayerMm = 0.31;
        var restoredCoaxial = new MainViewModel();
        restoredCoaxial.LoadDetectorConfiguration(coaxial.SaveDetectorConfiguration());
        Require(restoredCoaxial.CoaxialOuterDeadLayerMm == 0.71 && restoredCoaxial.CoaxialInnerDeadLayerMm == 0.31 && !restoredCoaxial.ShowInactiveDeadLayers, "Coaxial layer values were reinterpreted or lost");

        var spectrumOwner = new MainViewModel();
        var spectrum = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata { Channels = 16, MaxEnergyKeV = 3000, Physics = new PhysicsProvenance { Effective = new EffectivePhysicsConfiguration { Geant4Version = "original-spectrum-engine" } } },
            EdepRaw = new long[16]
        }, 0, 0, 0);
        typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentSpectrum))!.SetValue(spectrumOwner, spectrum);
        var physics = new ExperimentSetupDialog(spectrumOwner, SetupSection.Physics);
        physics.WorkingViewModel.Physics = PhysicsConfiguration.Default with { GammaCutMm = .2 };
        var recorded = physics.FindControl<TextBlock>("DisplayedSpectrumPhysicsInfo")!.Text!;
        Require(recorded.Contains("original-spectrum-engine") && recorded.Contains("Unknown") &&
            !recorded.Contains("0.2 mm") && !recorded.Contains("Off"), "Partial metadata inferred cut or process values from the draft or missing fields");
        Require(ReferenceEquals(spectrumOwner.CurrentSpectrum, spectrum) && spectrumOwner.Physics == PhysicsConfiguration.Default, "Editing physics mutated the displayed spectrum or live settings");
        Require(!physics.FindControl<TextBlock>("DisplayedSpectrumPhysicsInfo")!.GetLogicalAncestors().OfType<Expander>().Any(), "The applied physics note still has a disclosure control");
        physics.Close();
        Console.WriteLine("PASS detector family/preset bindings, explicit custom state, Save/Cancel, disclosure defaults/preferences/error reveal, topology-specific layers, reference metadata, and spectrum physics provenance.");
    }
}
