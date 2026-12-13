using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

// Only the two Setup previews share this filter. Geometry bounds, validation and
// the worker still see every enabled object, even when an outline is hidden.
internal sealed record ObjectPreview(string? SelectedId, ImmutableHashSet<string> Hidden)
{
    public static readonly ObjectPreview Default = new(null, ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase));
    public bool IsSelected(EnvironmentCustomObject obj) => string.Equals(SelectedId, obj.Id, StringComparison.OrdinalIgnoreCase);
    public bool Shows(EnvironmentCustomObject obj) => obj.IsEnabled && !Hidden.Contains(obj.Id);
}

public partial class ExperimentSetupDialog
{
    private ObjectPreview _objectPreview = ObjectPreview.Default;

    private async void OnObjectEnabledClicked(object? sender, RoutedEventArgs e)
    {
        var vm = _workingViewModel;
        if (!CanEditTemplates || vm.SelectedCustomObject is not { } obj) return;
        bool enabled = CustomObjectEnabledCheckBox.IsChecked == true;
        if (vm.IsAttenuationPlateSelected && obj == vm.FindNarrowBeamAperture())
        {
            CustomObjectEnabledCheckBox.SetCurrentValue(CheckBox.IsCheckedProperty, obj.IsEnabled);
            await ReviewApertureAsync(enabled);
        }
        else obj.IsEnabled = enabled;
    }

    private Task ReviewApertureAsync(bool enabled)
    {
        string name = enabled ? "Narrow-beam aperture" : "Attenuation plate without aperture";
        return CompleteEnvironmentSelectionAsync(name, vm => vm.ApplyNarrowBeamAperture(enabled), isAccessory: true);
    }

    private void OnObjectVisibilityClicked(object? sender, RoutedEventArgs e)
    {
        if (_workingViewModel.SelectedCustomObject is not { IsEnabled: true } obj) return;
        SetPreviewVisible(obj.Id, ObjectPreviewCheckBox.IsChecked == true);
        UpdateEnvironmentPresentation();
    }

    private void SetPreviewVisible(string id, bool show)
    {
        var hidden = _objectPreview.Hidden;
        _objectPreview = _objectPreview with { Hidden = show ? hidden.Remove(id) : hidden.Add(id) };
    }

    private void UpdateEnvironmentPresentation()
    {
        var vm = _workingViewModel;
        if (vm.IsApplyingBulkUpdate) return;
        var objects = vm.EnvironmentCustomObjects;
        var selected = vm.SelectedCustomObject;
        if (_objectPreview.Hidden.Count > 0 && !_objectPreview.Hidden.IsSubsetOf(objects.Select(o => o.Id)))
            _objectPreview = _objectPreview with { Hidden = _objectPreview.Hidden.Intersect(objects.Select(o => o.Id)) };
        var id = SelectedSection == SetupSection.Environment ? selected?.Id : null;
        if (_objectPreview.SelectedId != id) _objectPreview = _objectPreview with { SelectedId = id };
        if (!ReferenceEquals(Dialog3DPreview.ObjectFilter, _objectPreview))
        {
            var previous = DialogSchematicPreview.ObjectFilter.SelectedId;
            DialogSchematicPreview.ObjectFilter = _objectPreview;
            if (id != previous && (id != null || DialogSchematicPreview.SelectedPart?.ObjectId == previous))
                DialogSchematicPreview.SelectPart(id == null ? null : "object/" + id);
            Dialog3DPreview.ObjectFilter = _objectPreview;
            DialogSchematicPreview.InvalidateVisual();
            Dialog3DPreview.InvalidateVisual();
        }

        int generated = objects.Count(o => o.IsPresetObject);
        GeneratedObjectCount.Text = $"{generated} generated  ·  {objects.Count - generated} user-created";
        string state = vm.IsEnvironmentEdited ? "Modified" : vm.IsCustomEnvironmentPreset ? "Custom" : "Preset";
        EnclosureSummary.Text = $"{state}  ·  {vm.SelectedEnvironmentPreset.Name}  ·  " +
            (vm.SelectedAtmosphereIndex == 0 ? "Air" : "Ideal vacuum");
        var inserts = objects.Where(o => o.IsPresetObject && o.IsAccessoryObject)
            .Select(o => o.Name + (o.IsEnabled ? "" : " (disabled)"));
        AccessorySummary.Text = $"Source standoff {vm.StandoffDistanceMm:G8} mm" +
            (inserts.Any() ? "  ·  Generated  " + string.Join(", ", inserts) : "");
        // Avalonia can retain the previous index across an ItemsSource refresh
        // even when the new object's stored ID cannot be resolved.
        if (CustomObjectMaterialComboBox.SelectedItem is MaterialDropdownItem choice && choice.Id != selected?.MaterialId && vm.HasUnresolvedCustomObjectMaterial)
            CustomObjectMaterialComboBox.SetCurrentValue(ComboBox.SelectedIndexProperty, -1);
        ObjectPreviewCheckBox.IsEnabled = selected?.IsEnabled == true;
        ObjectPreviewCheckBox.IsChecked = selected != null && _objectPreview.Shows(selected);
        ObjectIdentity.Text = selected == null ? "" : $"{Origin(selected)}  ·  {selected.Id}  ·  {PreviewStatus(selected)}";
        UpdatePreviewHint();
        foreach (var text in CustomObjectsList.GetVisualDescendants().OfType<TextBlock>())
            if (text.Classes.Contains("object-state") || text.Classes.Contains("object-issue")) UpdateObjectRow(text);
    }

    private string PreviewStatus(EnvironmentCustomObject obj) => !obj.IsEnabled ? "Disabled in simulation and preview" :
        _objectPreview.Shows(obj) ? "Highlighted" : "Hidden in preview only";

    private void UpdatePreviewHint()
    {
        if (DialogSchematicPreview.IsVisible)
        {
            var view = DialogSchematicPreview;
            PreviewHint.Text = view.SelectedPart is { } part
                ? $"{part.Name} · {view.FitUnavailable ?? part.Dimensions}" : "Drag to pan. Scroll to zoom.";
        }
        else
        {
            PreviewHint.Text = _objectPreview.SelectedId is { } id && _workingViewModel.SelectedCustomObject is { } selected
                ? $"{PreviewStatus(selected)}  ·  {selected.Name}  ·  {id}" : "Drag to pan or orbit. Scroll to zoom.";
        }
        ToolTip.SetTip(PreviewHint, PreviewHint.Text);
    }

    private static string Origin(EnvironmentCustomObject obj) => !obj.IsPresetObject ? "User" :
        obj.IsAccessoryObject ? "Generated accessory" : "Generated enclosure";

    // List rows are recycled as the brick cave scrolls. Update freshly bound
    // rows as well as the realized rows visited by the validation pass.
    private void OnObjectRowChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock text) UpdateObjectRow(text);
    }

    private void UpdateObjectRow(TextBlock text)
    {
        if (text.DataContext is not EnvironmentCustomObject obj) return;
        if (text.Classes.Contains("object-state"))
            text.Text = Origin(obj) + "  ·  " + (!obj.IsEnabled ? "Disabled" :
                _objectPreview.Shows(obj) ? "Enabled" : "Enabled · hidden");
        else
        {
            int count = _settingsIssues.Count(i => string.Equals(i.Issue.CustomObjectId, obj.Id, StringComparison.OrdinalIgnoreCase));
            text.Text = count == 0 ? "" : count == 1 ? "1 issue" : $"{count} issues";
        }
    }

    private void RestoreEnvironmentSelectors()
    {
        var vm = _workingViewModel;
        EnvironmentPresetComboBox.SetCurrentValue(ComboBox.SelectedIndexProperty, vm.SelectedDisplayEnvironmentPresetIndex);
        EnvironmentAccessoryComboBox.SetCurrentValue(ComboBox.SelectedIndexProperty, vm.SelectedEnvironmentAccessoryIndex);
        NarrowBeamApertureCheckBox.SetCurrentValue(CheckBox.IsCheckedProperty, vm.NarrowBeamApertureEnabled);
    }

    private async Task CompleteEnvironmentSelectionAsync(string name,
        Func<MainViewModel, SetupTemplateApplyResult> apply, bool isAccessory = false)
    {
        if (_reviewing) return;
        var draft = _workingViewModel;
        _reviewing = true;
        try
        {
            RestoreEnvironmentSelectors();
            RefreshValidation();
            // Applying a snapshot rebinds repeated editors. Never lose rejected
            // text. A geometry clash, however, can be fixed by changing the fit.
            if (!CanFitEnvironment()) return;
            var candidate = draft.CreateConfigurationWorkingCopy();
            var result = apply(candidate);
            if (result.Succeeded)
            {
                var warnings = candidate.GetGeometryWarningSummary();
                var generated = candidate.EnvironmentCustomObjects.Where(o => o.IsPresetObject).ToArray();
                bool fit = isAccessory || generated.Length != 0 || draft.EnvironmentCustomObjects.Any(o => o.IsPresetObject)
                    || draft.StandoffDistanceMm != candidate.StandoffDistanceMm
                    || draft.DetectorTiltThetaDeg != candidate.DetectorTiltThetaDeg || warnings.HasGeometryWarning;
                if (fit)
                {
                    var current = draft.CaptureReviewGuard();
                    var details = new List<string>();
                    if (warnings.HasGeometryWarning)
                    {
                        details.Add("Resolve these geometry issues in the draft before Save.");
                        details.AddRange(warnings.Messages);
                    }
                    if (draft.DetectorTiltThetaDeg != candidate.DetectorTiltThetaDeg)
                        details.Add($"Detector tilt  {draft.DetectorTiltThetaDeg:G8}° → {candidate.DetectorTiltThetaDeg:G8}°");
                    if (candidate.IsShieldEnclosure)
                        details.Add($"Cavity radius × height  {draft.EnvironmentCavityRadiusMm:G8} × {draft.EnvironmentCavityHeightMm:G8} → " +
                            $"{candidate.EnvironmentCavityRadiusMm:G8} × {candidate.EnvironmentCavityHeightMm:G8} mm");
                    details.Add($"Generated objects  {draft.EnvironmentCustomObjects.Count(o => o.IsPresetObject)} → {generated.Length}");
                    foreach (var obj in generated.OrderByDescending(o => o.IsAccessoryObject))
                        details.Add($"{obj.Name}  ·  {obj.MaterialId}  ·  {(obj.IsEnabled ? $"({obj.XMm:G6}, {obj.YMm:G6}, {obj.ZMm:G6}) mm" : "disabled")}");
                    if (!await ResultReviewDialog.ReviewAsync(this, new("Review environment fit",
                        $"{name}\nSource standoff  {draft.StandoffDistanceMm:G8} mm → {candidate.StandoffDistanceMm:G8} mm",
                        string.Join("\n", details), "Use in draft", Editing: true, Destructive: false))) return;
                    RefreshValidation();
                    if (!CanEditTemplates || !current() || !CanFitEnvironment())
                    {
                        ReportTemplateAction("The draft changed. Review the fit again.");
                        return;
                    }
                }
                draft.ApplyConfigurationSnapshot(candidate.CreateConfigurationSnapshot());
                draft.NotifyGeometryChanged();
                SyncAfterTemplateApplied();
            }
            string? status = await TemplatePromptDialogs.ReportEnvironmentSelectionAsync(this, name, result, isWorkingCopy: true, isAccessory);
            if (status != null) ReportTemplateAction(status);
        }
        finally
        {
            RestoreEnvironmentSelectors();
            _reviewing = false;
            if (!_presentationClosed) RefreshValidation();
        }
    }

    private bool CanFitEnvironment()
    {
        if (_settingsIssues.Count == 0) return true;
        var geometry = _workingViewModel.GetGeometryWarningSummary().Messages;
        var blocker = _settingsIssues.FirstOrDefault(i => !geometry.Contains(i.Issue.Message));
        if (blocker.Issue == null) return true;
        ShowSettingsIssue(blocker);
        return false;
    }
}
