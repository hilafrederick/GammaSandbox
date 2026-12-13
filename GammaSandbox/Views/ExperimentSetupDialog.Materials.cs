using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private static SectionPreview MaterialReferences(MainViewModel draft)
    {
        var entry = draft.SelectedMaterialLibraryEntry;
        if (entry == null) return new("Used by", new ContextRow("Selection", "Select a material in the library."));
        var rows = new List<ContextRow> { new(entry.Name, entry.Id) };
        foreach (var use in draft.MaterialUses(entry))
            rows.Add(new(use.Section.ToString(), use.Caption, use));
        if (rows.Count == 1) rows.Add(new("Draft assignments", "No references in this draft."));
        else rows.Add(new("Assignment links", "Inactive assignments stay in the draft. Links open the relevant editor without changing its mode."));
        return new("Used by", rows.ToArray());
    }

    private void UpdateMaterialPresentation()
    {
        var draft = _workingViewModel;
        if (SelectedSection != SetupSection.Materials || draft.IsApplyingBulkUpdate) return;
        var entry = draft.SelectedMaterialLibraryEntry;
        var uses = entry == null ? Array.Empty<MaterialAssignment>() : draft.MaterialUses(entry).ToArray();
        UpdateMaterialUseMenu(uses);
        CopyMaterialIdButton.IsEnabled = entry != null;
        MaterialUsesButton.Content = $"Used by ({uses.Length})";
        MaterialUsesButton.IsEnabled = uses.Length > 0;
        if (entry?.Custom is not { } material) return;

        // Conversion errors may leave the previous numeric value in the row.
        // Don't present percentages derived from that value as a valid preview.
        bool invalid = _settingsIssues.Any(i => i.Issue.MaterialId == material.Id &&
            i.Issue.Property is nameof(MaterialElementFraction.MassFractionPercent) or
                nameof(MainViewModel.MaterialCompositionStatus) or nameof(MaterialElementFraction.ElementSymbol));
        MaterialCompositionRows.Classes.Set("invalid-amount", invalid);
        MaterialCompositionStatus.IsVisible = !invalid || !material.CanNormalize;
        CompositionPreview.Text = invalid ? "Correct the composition to preview percentages." :
            "On save  " + string.Join("  ·  ", material.Elements.Take(3).Select(row => row.ElementSymbol + " " + row.EffectiveMassFractionText)) +
            (material.Elements.Count > 3 ? $"  ·  +{material.Elements.Count - 3} more" : "");
    }

    private void UpdateMaterialUseMenu(MaterialAssignment[] uses)
    {
        // Also available in a single pane and when geometry is pinned.
        var menu = (MenuFlyout)MaterialUsesButton.Flyout!;
        if (menu.Items.OfType<MenuItem>().Select(item => item.Tag).SequenceEqual(uses)) return;
        menu.Items.Clear();
        foreach (var use in uses)
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = use.Caption, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 390 },
                Tag = use
            };
            item.Click += OnGoToMaterialUse;
            menu.Items.Add(item);
        }
    }

    private void OnGoToMaterialUse(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: MaterialAssignment use }) GoToMaterialUse(use);
    }

    private void GoToMaterialUse(MaterialAssignment use)
    {
        var draft = _workingViewModel;
        if (draft.SelectedMaterialLibraryEntry is not { } entry || !draft.MaterialUses(entry).Contains(use)) return;
        ShowEditor();
        SelectedSection = use.Section;
        if (use.ObjectId != null)
        {
            var obj = draft.EnvironmentCustomObjects.FirstOrDefault(o => o.Id == use.ObjectId);
            if (obj == null) return;
            draft.SelectedCustomObject = obj;
            CustomObjectsList.ScrollIntoView(obj);
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (_presentationClosed || SelectedSection != use.Section) return;
            UpdateLayout();
            var controls = _sectionTabs[use.Section].Tab.GetLogicalDescendants().OfType<Control>().Distinct();
            Control? Find(string field) => controls.FirstOrDefault(c => Equals(c.Tag, field) && IsApplicable(c));
            var editor = Find(use.Field);
            if (editor == null)
            {
                // A preset or inactive mode can hide a picker. Reveal its parent
                // choice, leaving the experiment and stored assignment intact.
                editor = use.Section switch
                {
                    SetupSection.Source when use.Field.StartsWith("SelectedEncapsulation", StringComparison.Ordinal) && draft.IsPointDisk =>
                        Find(nameof(MainViewModel.SelectedEncapsulationPresetIndex)),
                    SetupSection.Source => Find(nameof(MainViewModel.SelectedSourceGeometryIndex)),
                    SetupSection.Detector => DetectorFamilyComboBox,
                    SetupSection.Environment when draft.IsShieldEnclosure && use.Field is
                        nameof(MainViewModel.SelectedTinLinerMaterialItem) or nameof(MainViewModel.SelectedCopperLinerMaterialItem) =>
                        Find(nameof(MainViewModel.IsGradedShieldEnabled)),
                    _ => EnvironmentPresetComboBox
                };
                ReportTemplateAction($"{use.Label} is hidden by the current mode or preset. Its assignment is unchanged.");
            }
            if (editor != null) RevealField(editor);
        }, DispatcherPriority.Loaded);
    }

    private async void OnDeleteCustomMaterialClicked(object? sender, RoutedEventArgs e)
    {
        var draft = _workingViewModel;
        if (!CanEditTemplates || _reviewing || draft.SelectedMaterialLibraryEntry is not { Custom: not null } entry) return;
        var uses = draft.MaterialUses(entry).OrderByDescending(u => u.Active).ToArray();
        if (uses.Length > 0)
        {
            if (await ResultReviewDialog.ReviewAsync(this, new("Material in use",
                $"{entry.Id} cannot be deleted. Reassign these uses first.",
                string.Join("\n", uses.Select(u => u.Caption)), "Go to use", Editing: true, Destructive: false)))
                GoToMaterialUse(uses[0]);
            return;
        }
        if (await ResultReviewDialog.ReviewAsync(this, new("Delete custom material?",
                $"{entry.Name}\n{entry.Id}", "This removes the definition from the draft.", "Delete", Editing: true)) &&
            CanEditTemplates && ReferenceEquals(entry, draft.SelectedMaterialLibraryEntry))
            draft.DeleteCustomMaterial();
    }

    protected virtual Task CopyMaterialIdAsync(string id) =>
        Clipboard?.SetTextAsync(id) ?? throw new InvalidOperationException("Clipboard unavailable.");

    private async void OnCopyMaterialId(object? sender, RoutedEventArgs e)
    {
        if (_workingViewModel.SelectedMaterialLibraryEntry is not { } entry) return;
        try
        {
            await CopyMaterialIdAsync(entry.Id);
            ReportTemplateAction($"Copied material ID  {entry.Id}");
        }
        catch (Exception error) { ReportTemplateAction($"Could not copy the material ID. {error.Message}"); }
    }

    private void OnRevealMaterial(object? sender, RoutedEventArgs e)
    {
        _workingViewModel.MaterialSearchText = "";
        if (_workingViewModel.SelectedMaterialLibraryEntry is { } entry)
            MaterialLibraryList.ScrollIntoView(entry);
        RevealField(MaterialLibraryList);
    }

    private void OnNavigateToMaterialsClicked(object? sender, RoutedEventArgs e)
    {
        var draft = _workingViewModel;
        if (sender is Button { Parent: Grid grid } &&
            grid.Children.OfType<ComboBox>().FirstOrDefault()?.SelectedItem is MaterialDropdownItem choice)
        {
            draft.MaterialSearchText = "";
            if (draft.FilteredMaterialLibrary.FirstOrDefault(item => item.Id == choice.Id) is { } match)
                draft.SelectedMaterialLibraryEntry = match;
        }
        SelectedSection = SetupSection.Materials;
        RevealField(MaterialLibraryList);
    }
}
