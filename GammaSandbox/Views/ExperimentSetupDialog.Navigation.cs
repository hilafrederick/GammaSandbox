using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private void InitializeSchematicNavigation()
    {
        var view = DialogSchematicPreview;
        view.InspectionChanged += UpdatePreviewHint;
        var parts = (Flyout)PreviewParts.Flyout!;
        var inspector = (SchematicInspector)parts.Content!;
        inspector.Connect(view, _workingViewModel, NavigateToPart, id =>
        {
            SetPreviewVisible(id, true);
            UpdateEnvironmentPresentation();
        }, parts.Hide);
        parts.Opened += (_, _) => inspector.FocusParts();

        var fits = (MenuFlyout)PreviewFit.Flyout!;
        foreach (var (target, label) in DetectorSchematicControl.FitOptions)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => view.Fit(target);
            if (target == SchematicFit.Selected)
                fits.Opening += (_, _) =>
                {
                    var reason = view.FitUnavailable;
                    item.IsEnabled = reason == null;
                    item.Header = reason == null ? label : $"{label} · {reason}";
                };
            fits.Items.Add(item);
        }
        var layers = (MenuFlyout)PreviewLayers.Flyout!;
        foreach (var (layer, label) in DetectorSchematicControl.LayerOptions)
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.CheckBox };
            item.Click += (_, _) => view.ToggleLayer(layer);
            layers.Opening += (_, _) => item.IsChecked = view.Shows(layer);
            layers.Items.Add(item);
        }
    }

    internal void NavigateToPart(ConfigurationIssue target)
    {
        if (!CanEditTemplates) return;
        PreviewParts.Flyout?.Hide();
        ShowSettingsIssue((target, null));
    }

    // The numbered routes deliberately differ from visual order for Acquisition and Materials.
    internal static readonly IReadOnlyDictionary<Key, SetupSection> SectionShortcuts = new Dictionary<Key, SetupSection>
    {
        [Key.D1] = SetupSection.Source, [Key.D2] = SetupSection.Detector, [Key.D3] = SetupSection.Environment,
        [Key.D4] = SetupSection.Acquisition, [Key.D5] = SetupSection.Materials, [Key.D6] = SetupSection.Physics
    };

    private ExperimentSetupSnapshot _openingDraft = null!;
    private string _openingColors = "";
    private bool _explicitClose, _checkingClose;
    private bool _invalidInput;
    private MenuFlyout? _problemList;

    private string DraftColors() => JsonSerializer.Serialize(new { _workingViewModel.ColorSettings, _workingViewModel.SpectrumColors });

    private void InitializeNavigation()
    {
        _openingDraft = _workingViewModel.CreateConfigurationSnapshot();
        _openingColors = DraftColors();
        AddHandler(KeyDownEvent, OnSetupShortcut, RoutingStrategies.Tunnel);
    }

    // Compare with the opening draft, even if the live acquisition has changed. Picker
    // selection, disclosure, search and camera changes alone don't discard any edits.
    internal bool HasUnsavedDraft()
    {
        RefreshValidation();
        if (_invalidInput || !string.IsNullOrWhiteSpace(LinePaste.Text) || !string.IsNullOrWhiteSpace(BinPaste.Text) ||
            _workingViewModel.PhysicsValidationMessage.Length > 0 || DraftColors() != _openingColors)
            return true;
        var current = _workingViewModel.CreateConfigurationSnapshot();
        // Snapshot comparison serializes material definitions. A non-finite number
        // can reach the draft before the user browses away from its editor.
        if (current.CustomMaterials.Any(m => !double.IsFinite(m.DensityGcm3) ||
            m.Elements.Any(row => !double.IsFinite(row.MassFractionPercent)))) return true;
        var changes = current.CompareConfiguration(_openingDraft);
        return changes.Spectrum || changes.RoiBackground || changes.Resolution || changes.NextRequest ||
            changes.Sections.Contains(SetupSection.Environment) ||
            current.DiscreteLinesTextInput != _openingDraft.DiscreteLinesTextInput ||
            current.SpectrumBinsTextInput != _openingDraft.SpectrumBinsTextInput ||
            current.NewLineEnergyKeV != _openingDraft.NewLineEnergyKeV ||
            current.NewLineIntensity != _openingDraft.NewLineIntensity ||
            current.NewLineDescription != _openingDraft.NewLineDescription;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _explicitClose || _isCommitted || !IsVisible ||
            e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown) return;

        if (_checkingClose || _reviewing || OwnedWindows.Any(w => w.IsVisible) || HandlePopup(dismiss: true))
        {
            e.Cancel = true;
            return;
        }
        if (!HasUnsavedDraft()) return;
        e.Cancel = true;
        _checkingClose = true;
        // Leave Avalonia's closing callback before entering another modal dialog.
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (_presentationClosed) return;
                bool discard = await ResultReviewDialog.ReviewAsync(this, new ResultReview(
                    "Discard setup changes?", "Unsaved edits in this draft will be lost.",
                    "The live experiment, its results and any files already written to disk will stay as they are.",
                    "Discard changes", Editing: true));
                if (_presentationClosed) return;
                if (discard) OnCancelClicked(this, new());
                else RefreshValidation();
            }
            finally { _checkingClose = false; }
        });
    }

    private bool HandlePopup(bool dismiss)
    {
        if (_problemList?.IsOpen == true)
        {
            if (dismiss) _problemList.Hide();
            return true;
        }
        foreach (var control in this.GetVisualDescendants().OfType<Control>())
        {
            if (control is ComboBox { IsDropDownOpen: true } combo)
            {
                if (dismiss) combo.IsDropDownOpen = false;
                return true;
            }
            if (control.ContextMenu is { IsOpen: true } menu)
            {
                if (dismiss) menu.Close();
                return true;
            }
            if (control is Button { Flyout: { IsOpen: true } flyout })
            {
                if (dismiss) flyout.Hide();
                return true;
            }
        }
        return false;
    }

    private void OnSetupShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _checkingClose || _reviewing || e.Source is Visual child && GetTopLevel(child) is PopupRoot)
            return;
        bool escape = e.Key == Key.Escape;
        var key = e.Key is >= Key.NumPad1 and <= Key.NumPad6 ? Key.D1 + (e.Key - Key.NumPad1) : e.Key;
        if (!escape && key != Key.F6 && !(e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
            (key is Key.Tab or Key.F || SectionShortcuts.ContainsKey(key)))) return;
        if (HandlePopup(dismiss: escape))
        {
            e.Handled = true;
            return;
        }
        if (escape) return; // Let the active editor consume Esc before the window does.
        if (e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None)
        {
            SwitchPaneFocus();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift))
        {
            int step = e.KeyModifiers == KeyModifiers.Control ? 1 : -1;
            SelectedTabIndex = (SelectedTabIndex + step + SetupTabControl.ItemCount) % SetupTabControl.ItemCount;
        }
        else if (e.KeyModifiers == KeyModifiers.Control && SectionShortcuts.TryGetValue(key, out var section))
        {
            SelectedSection = section;
        }
        else return;
        ShowEditor();
        (SetupTabControl.SelectedItem as TabItem)?.Focus(NavigationMethod.Tab);
        e.Handled = true;
    }
}
