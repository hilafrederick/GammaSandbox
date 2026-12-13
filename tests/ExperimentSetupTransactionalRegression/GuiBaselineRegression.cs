using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using GammaSandbox;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace ExperimentSetupTransactionalRegression;

internal static class GuiBaselineRegression
{
    internal static void Run()
    {
        PausedAcquisition.CheckEmptyPause();
        CheckEdit("ROI background", SetupSection.Acquisition, vm => vm.RoiBackgroundWidthChannels += 3,
            (paused, route) => paused.ExpectRetained(route, recalculate: true));
        CheckEdit("resolution", SetupSection.Detector, vm => vm.CoeffA += 0.01,
            (paused, route) => paused.ExpectRetained(route, broaden: true));
        CheckEdit("increment", SetupSection.Acquisition, vm => vm.TotalEvents = 7_000,
            (paused, route) => paused.ExpectRetained(route));
        CheckEdit("seed", SetupSection.Acquisition, vm => vm.Seed++,
            (paused, route) => paused.ExpectCleared(route));
        CheckEdit("detector preset", SetupSection.Detector, vm => vm.SelectedDetectorPresetId = "nai-2x2",
            (paused, route) => paused.ExpectCleared(route));
        CheckEdit("physics", SetupSection.Physics, vm => vm.CorrelatedGamma = !vm.CorrelatedGamma,
            (paused, route) => paused.ExpectCleared(route), direct => direct.ExpectRetained("direct physics", stale: true));
        CheckInvalidDraft();
        CheckMenuPresets();
        Console.WriteLine("PASS paused acquisition, direct edits, Setup Save/Cancel, invalid text and quick presets.");
    }

    private static void CheckEdit(string name, SetupSection section, Action<MainViewModel> edit,
        Action<PausedAcquisition, string> expected, Action<PausedAcquisition>? direct = null)
    {
        foreach (var route in new[] { "direct", "Cancel", "Save" })
        {
            var vm = new MainViewModel();
            var paused = new PausedAcquisition(vm);
            var original = vm.CreateConfigurationSnapshot();
            string label = route + " " + name;
            if (route == "direct")
            {
                edit(vm);
                Require(original.HasAnyChanges(vm.CreateConfigurationSnapshot()), label + " had no effect");
                if (direct != null) direct(paused);
                else expected(paused, label);
            }
            else
            {
                var dialog = new ExperimentSetupDialog(vm, section);
                bool review = route == "Save" && name is "seed" or "detector preset" or "physics";
                if (review) GuiBaselineCapture.ShowOffscreen(dialog, new(1040, 620));
                edit(dialog.WorkingViewModel);
                var candidate = dialog.WorkingViewModel.CreateConfigurationSnapshot();
                Require(original.HasAnyChanges(candidate), label + " did not edit the working copy");
                paused.ExpectRetained(label + " before click");
                Require(!original.HasAnyChanges(vm.CreateConfigurationSnapshot()), label + " leaked before click");
                dialog.RefreshValidation();
                var impact = dialog.PendingImpact ?? throw new InvalidOperationException(label + " has no valid preview");
                Require(impact.Before == vm.RetainedResults && impact.Changes.Sections.Contains(section),
                    label + " preview used the working copy's result inventory or the wrong section");
                Require(impact.Effect == (name switch
                {
                    "ROI background" => ConfigurationEffect.RecalculateRois,
                    "resolution" => ConfigurationEffect.Rebroaden,
                    "increment" => ConfigurationEffect.NextRequest,
                    _ => ConfigurationEffect.Reset
                }), label + " unexpected prediction: " + impact);
                var button = dialog.FindControl<Button>(route + "Button")!;
                Require(button.IsEnabled, label + " disabled: " + dialog.FindControl<TextBlock>("ValidationStatus")!.Text);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (review) ResultReviewRegression.Respond(dialog, true);
                Require(dialog.IsCommitted == (route == "Save"), label + " commit state");
                if (dialog.IsCommitted)
                {
                    Require(!candidate.HasAnyChanges(vm.CreateConfigurationSnapshot()), label + " result differs from draft");
                    expected(paused, label);
                    ConfigurationImpactRegression.CheckOutcome(vm, impact, label);
                }
                else
                {
                    Require(!original.HasAnyChanges(vm.CreateConfigurationSnapshot()), label + " changed live settings");
                    paused.ExpectRetained(label);
                }
            }
            vm.DisposeSimulationService();
        }
    }

    private static void CheckInvalidDraft()
    {
        var vm = new MainViewModel();
        var paused = new PausedAcquisition(vm);
        var original = vm.CreateConfigurationSnapshot();
        vm.CommitConfigurationFromWorkingCopy(vm.CreateConfigurationWorkingCopy());
        paused.ExpectRetained("unchanged transaction");
        var dialog = new ExperimentSetupDialog(vm, SetupSection.Acquisition);
        dialog.WorkingViewModel.Seed++;
        var seed = dialog.GetLogicalDescendants().OfType<TextBox>().Single(t => Equals(t.Tag, nameof(vm.Seed)));
        seed.Text = "";
        dialog.RefreshValidation();
        var save = dialog.FindControl<Button>("SaveButton")!;
        Require(!save.IsEnabled && dialog.PendingImpact == null,
            "Unparsed seed should block Save and preview even with a valid bound value");
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!dialog.IsCommitted && !original.HasAnyChanges(vm.CreateConfigurationSnapshot()), "Invalid draft committed");
        dialog.FindControl<Button>("CancelButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        paused.ExpectRetained("invalid seed then Cancel");
        vm.DisposeSimulationService();
    }

    private static void CheckMenuPresets()
    {
        var main = new MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        try
        {
            GuiBaselineCapture.ShowOffscreen(main, new(1200, 700));
            var detector = main.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Tag, "nai-2x2"));
            var paused = new PausedAcquisition(vm);
            vm.IsContinuousAcquiring = true;
            detector.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            vm.IsContinuousAcquiring = false;
            paused.ExpectRetained("busy detector shortcut");
            detector.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ResultReviewRegression.Respond(main, true);
            Require(vm.SelectedDetectorPresetId == "nai-2x2", "Detector menu selection failed");
            paused.ExpectCleared("detector menu");

            paused = new PausedAcquisition(vm);
            var source = main.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Tag, "Cs137"));
            source.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ResultReviewRegression.Respond(main, true);
            Require(vm.SelectedNuclide.Id.Equals("Cs137", StringComparison.OrdinalIgnoreCase), "Source menu selection failed");
            paused.ExpectCleared("source menu");
        }
        finally { main.Close(); }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
