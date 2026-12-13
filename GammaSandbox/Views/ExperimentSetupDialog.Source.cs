using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private bool InvalidEmissionInput => _settingsIssues.Any(i =>
        i.Issue.Property is "ActivityKBq" or "CoolingTimeMinutes" or "PhotonParentActivityKBq"
            or "SelectedEmissionModeIndex" or "DiscreteLines" or "SpectrumBins" or "EffectiveEmissionRate");

    private string EmissionSummary()
    {
        var vm = _workingViewModel;
        string invalid = "check inputs";
        if (!vm.IsRadioactiveDecayMode)
        {
            string mode = vm.IsDiscreteLinesMode
                ? $"Discrete lines · {vm.DiscreteLines.Count} independent lines"
                : $"Binned spectrum · {vm.SpectrumBins.Count} bins";
            string rate = InvalidEmissionInput ? invalid : $"{vm.EffectiveEmissionRate:G8} photons/s";
            return $"{mode} · {(vm.IsParentPhotonNormalization ? "parent-equivalent" : "relative weights")} · {rate}";
        }
        var active = vm.ActiveNuclides.Where(n => n.IsEnabled).ToArray();
        string name = active.Length == 1 ? active[0].Nuclide.Name : $"{active.Length} enabled";
        string activity = InvalidEmissionInput ? invalid : $"{vm.TotalCocktailActivityKBq:G6} kBq after {vm.CoolingTimeMinutes:G6} min";
        return $"Decay mixture · {name} · {activity}";
    }

    private string SampleSummary()
    {
        var vm = _workingViewModel;
        string sample = vm.IsPointDisk
            ? vm.EncapsulationEnabled ? vm.SelectedEncapsulationPreset?.Name ?? "Custom mount" : "Bare point / disk"
            : vm.ContainerPresets.ElementAtOrDefault(vm.SelectedContainerPresetIndex)?.Name ?? vm.ContainerSummaryBadge;
        string origin = vm.SourceInWell && vm.IsWellType ? "well floor" : "entrance window";
        string distance = _settingsIssues.Any(i => i.Issue.Property == nameof(vm.StandoffDistanceMm))
            ? "check standoff" : $"standoff {vm.StandoffDistanceMm:G6} mm from {origin}";
        return $"{sample} · {distance}";
    }

    private void UpdateSourcePresentation()
    {
        var vm = _workingViewModel;
        string face = vm.IsVial ? "vial base" : vm.IsMarinelli ? "cavity ceiling"
            : vm.EncapsulationEnabled ? "capsule front face" : "emission plane";
        string origin = vm.SourceInWell && vm.IsWellType ? "well floor" : "outer face of the entrance window";
        StandoffReference.Text = $"Standoff runs from the {origin} to the {face} along the detector axis. ΔZ adds to that position before tilt.";
        if (!vm.IsRadioactiveDecayMode) return;
        var active = vm.ActiveNuclides.Where(n => n.IsEnabled).ToList();
        EnabledCount.Text = $"{active.Count} of {vm.ActiveNuclides.Count} enabled";
        MixtureTotals.Text = InvalidEmissionInput ? "Check the activity and cooling time."
            : $"Entered {active.Sum(n => n.ActivityKBq):G6} kBq  →  {vm.TotalCocktailActivityKBq:G6} kBq after cooling";
        MixtureSupport.Text = string.Join(" · ", active.GroupBy(n => n.Support?.ParentNuclideId)
            .Select(g => g.Key == null ? $"{g.Count()} independent" : $"{g.Count()} supported by {g.Key}"));
    }

    private void OnMixturePresetsClicked(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        foreach (var preset in _workingViewModel.CocktailPresets)
        {
            var item = new MenuItem { Header = preset.Name };
            item.Click += async (_, _) => await ReviewMixtureAsync(preset.Name, vm => vm.ApplyCocktailPresetById(preset.Id));
            menu.Items.Add(item);
        }
        menu.ShowAt(MixturePresetButton);
    }

    private async void OnReplaceNuclideClicked(object? sender, RoutedEventArgs e)
    {
        if (_workingViewModel.SelectedNuclidePickerEntry?.Nuclide is { } nuclide)
            await ReviewMixtureAsync(nuclide.Name, vm => vm.SelectedNuclide = nuclide);
    }

    private async Task ReviewMixtureAsync(string name, Action<MainViewModel> replace)
    {
        var vm = _workingViewModel;
        var proposed = vm.CreateConfigurationWorkingCopy();
        replace(proposed);
        string rows = string.Join("\n", proposed.ActiveNuclides.Select(n =>
            $"{n.Nuclide.Name}   ·   {n.ActivityKBq:G8} kBq   ·   " +
            (n.Support == null ? "independent" : $"supported by {n.Support.ParentNuclideId}")));
        if (await ResultReviewDialog.ReviewAsync(this, new("Replace the mixture?",
            $"{name} will replace all {vm.ActiveNuclides.Count} draft components, including disabled rows.",
            rows + AxisChange(proposed.MaxEnergyKeV), "Replace mixture", Editing: true)) && CanEditTemplates)
        {
            replace(vm);
            RefreshValidation();
            ActiveNuclidesCard.BringIntoView();
        }
    }

    private string AxisChange(double maximum) => maximum == _workingViewModel.MaxEnergyKeV
        ? "" : $"\n\nMCA maximum   {_workingViewModel.MaxEnergyKeV:G10} → {maximum:G10} keV";

    private async void OnApplyDiscreteLinesFromTextClicked(object? sender, RoutedEventArgs e) =>
        await ReviewPasteAsync(LinePaste, false);

    private async void OnApplySpectrumBinsFromTextClicked(object? sender, RoutedEventArgs e) =>
        await ReviewPasteAsync(BinPaste, true);

    private async Task ReviewPasteAsync(TextBox editor, bool binned)
    {
        var vm = _workingViewModel;
        string? text = editor.Text;
        var paste = new PhotonPaste(text, binned, vm.MaxEnergyKeV);
        string kind = binned ? "bins" : "lines";
        int count = binned ? vm.SpectrumBins.Count : vm.DiscreteLines.Count;
        bool valid = paste.Errors.Count == 0;
        string summary = $"{paste.Rows.Count} parsed · replaces all {count} draft {kind}.";
        string normalization = "Relative weights · direct photon rate";
        if (!binned && vm.CurrentPhotonSource is { } photon)
        {
            try
            {
                photon.Validate(paste.Lines);
                normalization = $"Yield per parent decay · {vm.PhotonNormalizationOptions[vm.PhotonNormalizationIndex]}";
            }
            catch (ArgumentException)
            {
                normalization += ". Replacing the evaluated lines removes parent normalization.";
            }
        }
        string details = valid ? normalization + AxisChange(paste.AxisMaximum) : string.Join("\n", paste.Errors);
        if (paste.Rows.Count > 0)
            details += "\n\n" + (binned ? "Line   ·   bounds (keV)   ·   relative weight" : "Line   ·   energy (keV)   ·   intensity   ·   label")
                + "\n" + string.Join("\n", paste.Rows);
        bool approved = await ResultReviewDialog.ReviewAsync(this, new($"Preview {kind}",
            valid ? summary : $"{paste.Rows.Count} parsed · correct all errors before replacing {count} draft {kind}.",
            details, valid ? $"Replace {kind}" : "", Editing: true));
        if (!approved || !valid || !CanEditTemplates || editor.Text != text || binned != vm.IsHistogramSpectrumMode) return;
        vm.ApplyPhotonPaste(paste);
        editor.Text = "";
        RefreshValidation();
    }

    private void OnFitSourceClicked(object? sender, RoutedEventArgs e)
    {
        SelectGeometry(false);
        SwitchPaneFocus();
        DialogSchematicPreview.FitSource();
    }
}
