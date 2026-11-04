using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

internal static class DecayTimingPresentationChecks
{
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static string Config(MainViewModel vm) => JsonSerializer.Serialize(vm.CreateSimulationConfig());

    public static void Run()
    {
        var live = new MainViewModel();
        string original = Config(live);
        var dialog = new ExperimentSetupDialog(live, SetupSection.Physics);
        var work = dialog.WorkingViewModel;
        var advanced = dialog.GetLogicalDescendants().OfType<Expander>().Single(e => e.Name == "AdvancedDecaySectionDisclosure");
        var label = dialog.FindControl<TextBlock>("DecayTimingCutoffLabel")!;
        var cutoff = advanced.GetLogicalDescendants().OfType<NumericUpDown>().Single(n => n.Tag as string == nameof(MainViewModel.CoincidenceWindowMicroseconds));
        var policy = advanced.GetLogicalDescendants().OfType<ComboBox>().Single(c => c.Tag as string == nameof(MainViewModel.DecayTimingModeIndex));
        Require(!advanced.IsExpanded && advanced.GetLogicalAncestors().Contains(dialog.FindControl<TabItem>("PhysicsTab")!), "Advanced decay handling is not initially collapsed under Physics");
        Require(!dialog.FindControl<TabItem>("AcquisitionTab")!.GetLogicalDescendants().OfType<Control>().Any(c => c.Tag as string is nameof(MainViewModel.DecayTimingModeIndex) or nameof(MainViewModel.CoincidenceWindowMicroseconds)), "Decay controls remain duplicated in Acquisition");
        Require(work.DecayTimingModeIndex == 0 && cutoff.Value == 10 && label.Text == "Decay-event energy-deposition cutoff (µs):", "Default timing policy, cutoff or local label changed");
        Require(Config(work) == original, "Opening the relocated controls changed native configuration");

        // The label follows the effective policy, including automatic changes caused by the source.
        work.SelectedNuclideIndex = work.Nuclides.ToList().FindIndex(n => n.Id == "Cs137");
        Dispatcher.UIThread.RunJobs();
        Require(label.Text == "Daughter mean-lifetime cutoff (µs):" && dialog.FindControl<TextBlock>("EventTimingSummary")!.Text!.Contains("not a strict energy-deposition time gate"), "Automatic legacy policy has local-gate wording");
        policy.SelectedIndex = (int)DecayTimingMode.LocalDecayBlock;
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        Require(!dialog.FindControl<Button>("SaveButton")!.IsEnabled && advanced.IsExpanded && work.ValidateConfiguration().Any(i => i.Section == SetupSection.Physics && i.Property == nameof(MainViewModel.DecayTimingModeIndex)), "An incompatible timing policy did not reveal and identify its Physics control");
        policy.SelectedIndex = (int)DecayTimingMode.Automatic;
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        advanced.IsExpanded = false;
        work.SelectedEmissionMode = SourceEmissionMode.DiscreteLines;
        Dispatcher.UIThread.RunJobs();
        Require(label.Text == "Decay-event energy-deposition cutoff (µs):", "Changing emission mode did not refresh the effective-policy label");
        policy.SelectedIndex = (int)DecayTimingMode.LegacyDelayedResponse;
        Dispatcher.UIThread.RunJobs();
        Require(label.Text == "Daughter mean-lifetime cutoff (µs):", "Explicit legacy policy did not refresh its label");
        policy.SelectedIndex = (int)DecayTimingMode.Automatic;
        Dispatcher.UIThread.RunJobs();
        Require(dialog.FindControl<TextBlock>("EventTimingSummary")!.Text!.Contains("not recorded as separate pulses"), "Local timing help omits the late-deposit limitation");

        // A collapsed or inactive tab cannot hide an invalid editor or allow Save.
        dialog.SelectedSection = SetupSection.Acquisition;
        cutoff.Text = "";
        dialog.RefreshValidation();
        Require(!dialog.FindControl<Button>("SaveButton")!.IsEnabled && advanced.IsExpanded, "A hidden invalid timing editor did not block Save and reveal its panel");
        var issues = (System.Collections.IEnumerable)typeof(ExperimentSetupDialog).GetField("_settingsIssues", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;
        Require(issues.Cast<object>().Any(item => item.GetType().GetField("Item1")!.GetValue(item) is ConfigurationIssue { Section: SetupSection.Physics, Property: nameof(MainViewModel.CoincidenceWindowMicroseconds) }), "Timing editor errors do not belong to Physics");
        cutoff.Text = "25";
        Dispatcher.UIThread.RunJobs();
        dialog.RefreshValidation();
        Require(dialog.FindControl<Button>("SaveButton")!.IsEnabled && work.CreateSimulationConfig().CoincidenceWindowSeconds == 25e-6, "Corrected timing value cannot save or changed its native units");
        Require(Config(live) == original, "Editing advanced timing changed live configuration before Save");
        typeof(ExperimentSetupDialog).GetMethod("OnCancelClicked", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, new object?[] { null, null });
        Require(Config(live) == original, "Cancel changed the live timing configuration");
        Console.WriteLine("PASS advanced Physics timing placement, effective-policy labels, default/configuration preservation, hidden-field validation, units, and Cancel.");
    }
}
