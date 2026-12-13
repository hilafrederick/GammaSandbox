using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private bool _choosingDetector;

    private void OnResetDetectorPresetClicked(object? sender, RoutedEventArgs e)
    {
        if (_workingViewModel.BrowserDetectorPreset is { } preset) SelectDetector(preset);
    }

    private void OnDetectorFamilyChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_workingViewModel == null || _synchronizingDetectorBrowser || _choosingDetector) return;
        if (DetectorFamilyComboBox.SelectedItem is string family && family != _workingViewModel.DetectorCategory &&
            MainViewModel.Presets.FirstOrDefault(p => p.Family == family) is { } first)
            SelectDetector(first);
        else if (DetectorFamilyComboBox.SelectedItem == null)
            OnDetectorBrowserModelChanged(this, new(nameof(MainViewModel.DetectorCategory)));
    }

    private async void SelectDetector(DetectorPreset preset)
    {
        var vm = _workingViewModel;
        if (_choosingDetector || !vm.CanEditParameters) return;
        _choosingDetector = true;
        try
        {
            RefreshValidation();
            if (vm.SelectedDetectorPresetId == "custom" || _settingsIssues.Any(i => i.Issue.Section == SetupSection.Detector))
            {
                // Restore both one-way selectors before showing the modal. Cancel
                // needs no rollback and cannot discard unconverted editor text.
                DetectorFamilyComboBox.SetCurrentValue(ComboBox.SelectedItemProperty, vm.DetectorCategory);
                DetectorPresetComboBox.SetCurrentValue(ComboBox.SelectedItemProperty, vm.SelectedDetectorPresetChoice);
                var proposed = vm.CreateConfigurationWorkingCopy();
                proposed.SelectedDetectorPresetId = preset.Id;
                if (!await ResultReviewDialog.ReviewAsync(this, new("Replace the draft detector?",
                    $"{preset.Family} · {preset.Name}\n{proposed.CrystalDimensionsLabel}",
                    ReplacementDetails(proposed), "Load preset", Editing: true))) return;
            }
            if (!CanEditTemplates) return;
            vm.SelectedDetectorPresetId = preset.Id;
            FinishDetectorChange();
        }
        finally { _choosingDetector = false; }
    }

    private async void OnCompareDetector(object? sender, RoutedEventArgs e)
    {
        var vm = _workingViewModel;
        if (vm.BrowserDetectorPreset is not { } preset) return;
        RefreshValidation();
        var reference = vm.CreateConfigurationWorkingCopy();
        reference.SelectedDetectorPresetId = preset.Id;
        string changes = DetectorChanges(reference, vm, includePlacement: false);
        await ResultReviewDialog.ReviewAsync(this, new("Compare with preset",
            $"{preset.Name}\nPreset → draft · changed model fields",
            InputWarning() + (changes.Length == 0 ? "Model values match the preset." : changes),
            "", Editing: true));
    }

    private async void OnRevertDetector(object? sender, RoutedEventArgs e)
    {
        RefreshValidation();
        var vm = _workingViewModel;
        var proposed = vm.CreateConfigurationWorkingCopy();
        proposed.RevertDraftDetector(_openingDraft);
        if (!await ResultReviewDialog.ReviewAsync(this, new("Revert this section?",
            $"Restore the detector and its placement from when Setup opened.\n{proposed.DetectorDisplayName} · {proposed.CrystalDimensionsLabel}",
            ReplacementDetails(proposed), "Revert detector", Editing: true))) return;
        if (!CanEditTemplates) return;
        vm.RevertDraftDetector(_openingDraft);
        FinishDetectorChange();
    }

    private string InputWarning() => _settingsIssues.Any(i => i.Issue.Section == SetupSection.Detector)
        ? "Check detector inputs. The comparison uses the last parsed values. Replacement discards unfinished edits.\n\n" : "";

    private string ReplacementDetails(MainViewModel proposed)
    {
        var vm = _workingViewModel;
        string changes = DetectorChanges(vm, proposed, includePlacement: true);
        var dependent = new List<string>();
        static string Placement(bool inside) => inside ? "inside well" : "external";
        if (vm.SourceInWell != proposed.SourceInWell)
            dependent.Add($"Sample placement   {Placement(vm.SourceInWell)} → {Placement(proposed.SourceInWell)}");
        if (vm.StandoffDistanceMm != proposed.StandoffDistanceMm)
            dependent.Add($"Standoff   {vm.StandoffDistanceMm} → {proposed.StandoffDistanceMm} mm");
        return InputWarning() + (dependent.Count == 0 ? "Source placement settings stay unchanged." : string.Join("\n", dependent))
            + (changes.Length == 0 ? "" : "\n\nDraft → proposed\n" + changes);
    }

    private void FinishDetectorChange()
    {
        // A binding need not notify when the replacement value equals the last
        // parsed number. Clear rejected text only in the replaced section.
        foreach (var box in DetectorTab.GetLogicalDescendants().OfType<TextBox>().Distinct())
            if (box.Tag is string tag && typeof(MainViewModel).GetProperty(tag)?.GetValue(_workingViewModel) is double value)
                box.SetCurrentValue(TextBox.TextProperty, value.ToString("R"));
        RefreshValidation();
    }

    private static string DetectorChanges(MainViewModel a, MainViewModel b, bool includePlacement)
    {
        var rows = new List<string>();
        void Change<T>(string field, T from, T to, string unit = " mm")
        {
            if (!EqualityComparer<T>.Default.Equals(from, to)) rows.Add($"{field}   {from} → {to}{unit}");
        }
        static string Shape(MainViewModel vm) => vm.IsRectangular ? "Rectangular" :
            vm.IsCoaxial ? "Coaxial cylinder" : vm.IsWellType ? "Well cylinder" : "Solid cylinder";
        Change("Crystal", Shape(a), Shape(b), "");
        Change("Crystal material", a.SelectedDetectorMaterialItem?.Name, b.SelectedDetectorMaterialItem?.Name, "");
        Change("Density", a.DetectorDensityGcm3, b.DetectorDensityGcm3, " g/cm³");
        if (a.IsRectangular || b.IsRectangular)
        {
            Change("Width", a.WidthMm, b.WidthMm);
            Change("Height", a.HeightMm, b.HeightMm);
            Change("Thickness", a.ThicknessMm, b.ThicknessMm);
        }
        if (!a.IsRectangular || !b.IsRectangular)
        {
            Change("Radius", a.DetectorRadiusMm, b.DetectorRadiusMm);
            Change("Length", a.DetectorLengthMm, b.DetectorLengthMm);
        }
        Change("Casing", a.CasingThicknessMm, b.CasingThicknessMm);
        Change("Window", a.EntranceWindowLabel, b.EntranceWindowLabel, "");
        Change("Window thickness", a.WindowThicknessMm < 0 ? "use casing" : $"{a.WindowThicknessMm} mm",
            b.WindowThicknessMm < 0 ? "use casing" : $"{b.WindowThicknessMm} mm", "");
        if (a.ShowScintillatorOpticalControls || b.ShowScintillatorOpticalControls)
        {
            Change("Reflector", a.ReflectorThicknessMm, b.ReflectorThicknessMm);
            Change("Rear window", a.SelectedOpticalWindowMaterialItem?.Name, b.SelectedOpticalWindowMaterialItem?.Name, "");
            Change("Rear window thickness", a.OpticalWindowThicknessMm, b.OpticalWindowThicknessMm);
            Change("Light guide", a.LightGuideThicknessMm, b.LightGuideThicknessMm);
            Change("PMT backscatter", a.EnablePmtBackscatter, b.EnablePmtBackscatter, "");
            Change("PMT length", a.PmtLengthMm, b.PmtLengthMm);
            Change("PMT density", a.PmtDensityGcm3, b.PmtDensityGcm3, " g/cm³");
        }
        if (a.IsWellType || b.IsWellType)
        {
            Change("Well radius", a.WellRadiusMm, b.WellRadiusMm);
            Change("Well depth", a.WellDepthMm, b.WellDepthMm);
            Change("Liner thickness", a.WellLinerThicknessMm, b.WellLinerThicknessMm);
            Change("Liner", a.SelectedWellLinerMaterialItem?.Name, b.SelectedWellLinerMaterialItem?.Name, "");
        }
        if (a.IsCoaxial || b.IsCoaxial)
        {
            Change("Bore radius", a.CoaxialCoreRadiusMm, b.CoaxialCoreRadiusMm);
            Change("Bore depth", a.CoaxialCoreDepthMm, b.CoaxialCoreDepthMm);
            Change("Bore tip radius", a.CoaxialBoreTipRadiusMm, b.CoaxialBoreTipRadiusMm);
            Change("Bullet radius", a.CoaxialBulletRadiusMm, b.CoaxialBulletRadiusMm);
            Change("Pin radius", a.CoaxialContactPinRadiusMm, b.CoaxialContactPinRadiusMm);
            Change("Pin length", a.CoaxialContactPinLengthMm, b.CoaxialContactPinLengthMm);
            Change("Outer dead layer", a.CoaxialOuterDeadLayerMm, b.CoaxialOuterDeadLayerMm);
            Change("Inner dead layer", a.CoaxialInnerDeadLayerMm, b.CoaxialInnerDeadLayerMm);
            Change("Cup thickness", a.CoaxialCopperCupThicknessMm, b.CoaxialCopperCupThicknessMm);
            Change("Cup length", a.CoaxialCopperCupLengthMm, b.CoaxialCopperCupLengthMm);
            Change("Cup bottom", a.CoaxialCopperCupBottomMm, b.CoaxialCopperCupBottomMm);
        }
        if (a.ShowInactiveDeadLayers || b.ShowInactiveDeadLayers)
        {
            Change("Front dead layer", a.FrontDeadLayerMm, b.FrontDeadLayerMm);
            Change("Side dead layer", a.SideDeadLayerMm, b.SideDeadLayerMm);
            Change("Rear dead layer", a.RearDeadLayerMm, b.RearDeadLayerMm);
        }
        if (includePlacement)
        {
            Change("Detector X", a.DetectorXMm, b.DetectorXMm);
            Change("Detector Y", a.DetectorYMm, b.DetectorYMm);
            Change("Detector Z", a.DetectorZMm, b.DetectorZMm);
            Change("Tilt", a.DetectorTiltThetaDeg, b.DetectorTiltThetaDeg, "°");
            Change("Azimuth", a.DetectorAzimuthPhiDeg, b.DetectorAzimuthPhiDeg, "°");
        }
        Change("Coefficient a", a.CoeffA, b.CoeffA, " MeV");
        Change("Coefficient b", a.CoeffB, b.CoeffB, " √MeV");
        Change("Coefficient c", a.CoeffC, b.CoeffC, " MeV⁻¹");
        Change("Reference minimum", a.ResolutionMinKeV, b.ResolutionMinKeV, " keV");
        Change("Reference maximum", a.ResolutionMaxKeV, b.ResolutionMaxKeV, " keV");
        return string.Join("\n", rows);
    }

    private void UpdateDetectorPresentation()
    {
        var vm = _workingViewModel;
        RestoreDetectorPreset.IsVisible = CompareDetector.IsVisible = vm.SelectedDetectorPresetId == "custom" && vm.BrowserDetectorPreset != null;
        bool axisInvalid = _settingsIssues.Any(i => i.Issue.Property == nameof(vm.MaxEnergyKeV));
        ResolutionAxis.Text = axisInvalid ? "Check the axis maximum in Acquisition & MCA."
            : $"MCA axis maximum · {vm.MaxEnergyKeV:G8} keV   (Acquisition & MCA)";
        bool invalid = axisInvalid || _settingsIssues.Any(i => i.Issue.Property is "CoeffA" or "CoeffB" or "CoeffC"
            or "ResolutionMinKeV" or "ResolutionMaxKeV") || vm.ResolutionValidationMessage.StartsWith("Invalid response", StringComparison.Ordinal);
        ResponseAt662.Text = invalid ? "Check response inputs" : $"FWHM at 661.657 keV · {vm.FwhmKeV662:F2} keV ({vm.ResolutionPct662:F2}%)";
        ResponseStatus.Text = invalid ? "Preview unavailable. Correct the response or axis inputs."
            : vm.MaxEnergyKeV > vm.ResolutionMaxKeV
                ? "Extrapolation above the reference range uses the same formula. The reference range does not limit recorded energies."
                : "The reference range describes the response model. The MCA axis sets the recorded energy range.";
        if (!ResponsePanel.IsExpanded || invalid)
        {
            ResponseSamples.Text = invalid ? "No valid response to display." : "";
            return;
        }
        double reference = vm.BrowserDetectorPreset?.ReferenceEnergyKeV ?? 661.657;
        var samples = new[] { vm.ResolutionMinKeV, reference, 661.657, vm.ResolutionMaxKeV, vm.MaxEnergyKeV };
        ResponseSamples.Text = string.Join("\n", samples.Distinct().Order().Select(energy =>
        {
            var width = McaSpectrum.CalculateFwhmKeV(energy, vm.CoeffA, vm.CoeffB, vm.CoeffC);
            string label = energy == vm.MaxEnergyKeV ? " · MCA maximum" : "";
            if (energy == reference) label += " · preset reference";
            if (energy > vm.ResolutionMaxKeV || energy < vm.ResolutionMinKeV) label += " · extrapolated";
            string value = double.IsFinite(width) && width > 0 ? $"{width:G6} keV FWHM" : "invalid width";
            return $"{energy:G8} keV   →   {value}{label}";
        }));
    }
}
