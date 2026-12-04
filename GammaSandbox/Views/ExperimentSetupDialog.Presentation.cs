using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private readonly List<(Expander Panel, TextBlock Summary, SetupSection Section)> _settingsPanels = new();
    private readonly List<(ConfigurationIssue Issue, Control? Field)> _settingsIssues = new();
    private readonly HashSet<Control> _annotatedFields = new();
    private static readonly ConditionalWeakTable<MainViewModel, Dictionary<string, bool>> DisclosurePreferences = new();
    private bool _changingDisclosureAutomatically;
    private bool _synchronizingDetectorBrowser, _detectorBrowserRefreshQueued, _presentationClosed;
    private bool _synchronizingMaterialLibrary, _materialLibraryRefreshQueued;
    private bool _synchronizingNuclideBrowser, _nuclideBrowserRefreshQueued;
    private sealed record SettingsFieldError(string Message)
    {
        public override string ToString() => Message;
    }
    private readonly DispatcherTimer _validationTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private void InitializeDetectorBrowserSynchronization()
    {
        // Subscribe before assigning DataContext so list replacement/coercion cannot
        // masquerade as a user's preset choice inside a cascading family update.
        _workingViewModel.PropertyChanged += OnDetectorBrowserModelChanged;
        _workingViewModel.PropertyChanged += OnMaterialLibraryModelChanged;
        _workingViewModel.PropertyChanged += OnNuclideBrowserModelChanged;
        _workingViewModel.ActiveNuclides.CollectionChanged += OnWorkingActiveNuclidesChanged;
        Closed += (_, _) =>
        {
            _presentationClosed = true;
            _workingViewModel.PropertyChanged -= OnDetectorBrowserModelChanged;
            _workingViewModel.PropertyChanged -= OnMaterialLibraryModelChanged;
            _workingViewModel.PropertyChanged -= OnNuclideBrowserModelChanged;
            _workingViewModel.ActiveNuclides.CollectionChanged -= OnWorkingActiveNuclidesChanged;
        };
    }

    private void OnWorkingActiveNuclidesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_presentationClosed)
        {
            RefreshValidation();
        }
    }

    private void OnNuclideBrowserModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainViewModel.NuclideCategoryOptions)
            or nameof(MainViewModel.SelectedNuclideCategoryFilter)
            or nameof(MainViewModel.FilteredNuclidePickerEntries)
            or nameof(MainViewModel.SelectedNuclidePickerEntry)))
        {
            return;
        }

        _synchronizingNuclideBrowser = true;
        if (_nuclideBrowserRefreshQueued) return;
        _nuclideBrowserRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (!_presentationClosed)
                {
                    if (NuclideCategoryFilterComboBox != null)
                    {
                        var selectedCategory = _workingViewModel.SelectedNuclideCategoryFilter;
                        NuclideCategoryFilterComboBox.SetCurrentValue(
                            ComboBox.SelectedItemProperty,
                            selectedCategory != null && _workingViewModel.NuclideCategoryOptions.Contains(selectedCategory)
                                ? selectedCategory
                                : null);
                    }

                    if (NuclidePickerList != null)
                    {
                        var selectedNuclide = _workingViewModel.SelectedNuclidePickerEntry;
                        var match = selectedNuclide != null && _workingViewModel.FilteredNuclidePickerEntries.Contains(selectedNuclide)
                            ? selectedNuclide
                            : null;
                        NuclidePickerList.SetCurrentValue(ListBox.SelectedItemProperty, match);
                        if (match != null)
                        {
                            NuclidePickerList.ScrollIntoView(match);
                        }
                    }
                }
            }
            finally
            {
                _synchronizingNuclideBrowser = false;
                _nuclideBrowserRefreshQueued = false;
            }
        });
    }

    private void OnNuclidePickerSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_workingViewModel == null || _synchronizingNuclideBrowser) return;
        if (e.AddedItems.Count == 0)
        {
            OnNuclideBrowserModelChanged(_workingViewModel, new(nameof(MainViewModel.SelectedNuclidePickerEntry)));
            return;
        }

        if (e.AddedItems[0] is NuclidePickerEntry { IsHeader: false } entry &&
            !Equals(entry, _workingViewModel.SelectedNuclidePickerEntry))
        {
            _workingViewModel.SelectedNuclidePickerEntry = entry;
        }
    }

    private void OnMaterialLibraryModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainViewModel.FilteredMaterialLibrary) or nameof(MainViewModel.SelectedMaterialLibraryEntry))) return;
        _synchronizingMaterialLibrary = true;
        if (_materialLibraryRefreshQueued) return;
        _materialLibraryRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (!_presentationClosed)
                {
                    var selected = _workingViewModel.SelectedMaterialLibraryEntry;
                    MaterialLibraryList.SetCurrentValue(ListBox.SelectedItemProperty, _workingViewModel.FilteredMaterialLibrary.Contains(selected!) ? selected : null);
                }
            }
            finally { _synchronizingMaterialLibrary = false; _materialLibraryRefreshQueued = false; }
        });
    }

    private void OnMaterialLibrarySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_workingViewModel == null || _synchronizingMaterialLibrary || e.AddedItems.Count == 0) return;
        if (e.AddedItems[0] is MaterialLibraryEntry { IsHeader: false } entry) _workingViewModel.SelectedMaterialLibraryEntry = entry;
    }

    private void OnMaterialElementSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Removing/rebinding a composition row clears the control's selection. That
        // is presentation state, not an edit to the old or new material definition.
        if (sender is not ComboBox { DataContext: MaterialElementFraction fraction } || e.AddedItems.Count == 0) return;
        if (e.AddedItems[0] is ElementItem element && !Equals(element, fraction.SelectedElement))
            fraction.ElementSymbol = element.Symbol;
    }

    private void OnDetectorBrowserModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainViewModel.DetectorCategory) or nameof(MainViewModel.DetectorPresetChoices) or nameof(MainViewModel.SelectedDetectorPresetChoice))) return;
        _synchronizingDetectorBrowser = true;
        if (_detectorBrowserRefreshQueued) return;
        _detectorBrowserRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (!_presentationClosed)
                    DetectorPresetComboBox.SetCurrentValue(ComboBox.SelectedItemProperty, _workingViewModel.SelectedDetectorPresetChoice);
            }
            finally { _synchronizingDetectorBrowser = false; _detectorBrowserRefreshQueued = false; }
        });
    }

    private void OnDetectorPresetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_workingViewModel == null || _synchronizingDetectorBrowser) return;
        if (e.AddedItems.Count == 0)
        {
            OnDetectorBrowserModelChanged(_workingViewModel, new(nameof(MainViewModel.SelectedDetectorPresetChoice)));
            return;
        }
        if (e.AddedItems[0] is DetectorPresetChoice choice && !Equals(choice, _workingViewModel.SelectedDetectorPresetChoice))
            _workingViewModel.SelectedDetectorPresetChoice = choice;
    }

    private void InitializeSettingsPresentation()
    {
        foreach (var tab in SetupTabControl.Items.OfType<TabItem>())
        {
            if (!Enum.TryParse<SetupSection>(tab.Name?.Replace("Tab", ""), out var section)) continue;
            var preferences = DisclosurePreferences.GetOrCreateValue(_liveViewModel ?? _workingViewModel);
            foreach (var border in tab.GetLogicalDescendants().OfType<Border>().Distinct().Where(b =>
                section == SetupSection.Detector && b.Classes.Contains("settings-section") || b.Classes.Contains("collapsible-source") || b.Classes.Contains("collapsible-settings")).ToArray())
            {
                if (border.Child is not Control content) continue;
                var heading = content.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault();
                if (heading == null) continue;
                // Only section cards whose heading belongs directly to their content, not an inner card.
                if (heading.GetLogicalAncestors().TakeWhile(c => c != content).Any(c => c is Border)) continue;
                var summary = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
                var title = new TextBlock { Text = heading.Text, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
                heading.IsVisible = false;
                var header = new StackPanel { Spacing = 3 };
                header.Children.Add(title); header.Children.Add(summary);
                border.Child = null;
                string key = border.Name ?? throw new InvalidOperationException("Disclosure cards require a stable name.");
                bool expanded = preferences.TryGetValue(key, out var remembered) && remembered;
                var expander = new Expander { Name = key + "Disclosure", Header = header, Tag = heading.Text, Content = content, IsExpanded = expanded, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                border.Child = expander;
                _settingsPanels.Add((expander, summary, section));
                expander.PropertyChanged += (_, e) =>
                {
                    if (e.Property == Expander.IsExpandedProperty && !_changingDisclosureAutomatically) preferences[key] = expander.IsExpanded;
                };
            }
        }
        _validationTimer.Tick += (_, _) => RefreshValidation();
        Opened += (_, _) => { RefreshValidation(); _validationTimer.Start(); };
        Closed += (_, _) => _validationTimer.Stop();
        RefreshValidation();
    }

    // Collapsing a panel or switching tabs must not hide validation. Mode-specific IsVisible/IsEnabled bindings may.
    private static bool IsApplicable(Control control)
    {
        foreach (var ancestor in control.GetLogicalAncestors().OfType<Control>().Prepend(control))
        {
            if (ancestor is TabItem tab)
            {
                if (tab.Parent is TabControl parent && parent.Name != "SetupTabControl" && !ReferenceEquals(parent.SelectedItem, tab)) return false;
                continue;
            }
            if (ancestor is not Expander && ancestor is not Window && (!ancestor.IsVisible || !ancestor.IsEnabled)) return false;
        }
        return true;
    }

    public void RefreshValidation()
    {
        // Remove only our annotations; retain conversion/binding errors owned by Avalonia.
        foreach (var field in _annotatedFields)
        {
            var retained = DataValidationErrors.GetErrors(field)?.Where(e => e is not SettingsFieldError).ToArray();
            DataValidationErrors.SetErrors(field, retained is { Length: > 0 } ? retained : null);
        }
        _annotatedFields.Clear();
        _settingsIssues.Clear();
        var controls = SetupTabControl.GetLogicalDescendants().OfType<Control>().Distinct().ToArray();
        foreach (var issue in _workingViewModel.ValidateConfiguration(allowMaterialNormalization: true))
        {
            bool hiddenNestedIssue =
                (issue.MaterialId != null && issue.MaterialId != _workingViewModel.SelectedCustomMaterial?.Id) ||
                (issue.CustomObjectId != null && !string.Equals(issue.CustomObjectId, _workingViewModel.SelectedCustomObject?.Id, StringComparison.OrdinalIgnoreCase));
            _settingsIssues.Add((issue, hiddenNestedIssue ? null : FindIssueField(issue, controls)));
        }
        foreach (var control in controls.Where(c => c is TextBox or NumericUpDown or ComboBox))
        {
            if (!IsApplicable(control) || control is TextBox { IsReadOnly: true }) continue;
            bool invalid = DataValidationErrors.GetHasErrors(control);
            string field = control.Tag as string ?? "Value";
            if (control is NumericUpDown numeric)
                invalid |= numeric.Value == null || !decimal.TryParse(numeric.Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var entered)
                    || entered < numeric.Minimum || entered > numeric.Maximum;
            if (control is TextBox text && control.Tag is string path)
            {
                object? value = control.DataContext;
                Type? type = null;
                foreach (string part in path.Split('.'))
                {
                    var property = value?.GetType().GetProperty(part);
                    type = property?.PropertyType;
                    value = property?.GetValue(value);
                }
                if (type == typeof(double) || type == typeof(decimal) || type == typeof(int) || type == typeof(long))
                    invalid |= !double.TryParse(text.Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var parsed) || !double.IsFinite(parsed) || field == "MassFractionPercent" && parsed < 0;
            }
            if (!invalid) continue;
            var tab = control.GetLogicalAncestors().OfType<TabItem>().LastOrDefault(t => t.Name?.EndsWith("Tab") == true);
            var section = Enum.TryParse<SetupSection>(tab?.Name?.Replace("Tab", ""), out var found) ? found : SelectedSection;
            _settingsIssues.Add((new(section, field, field == "MassFractionPercent" ? "Enter a finite number ≥ 0." : $"{field}: enter a valid value."), control));
        }
        SaveButton.IsEnabled = CanEditTemplates && _settingsIssues.Count == 0;
        SaveDetectorButton.IsEnabled = !_settingsIssues.Any(i => i.Issue.Section is SetupSection.Detector or SetupSection.Materials);
        foreach (var group in _settingsIssues.Where(i => i.Field != null).GroupBy(i => i.Field!))
        {
            var existing = DataValidationErrors.GetErrors(group.Key) ?? Array.Empty<object>();
            DataValidationErrors.SetErrors(group.Key, existing.Concat(group.Select(i => new SettingsFieldError(i.Issue.Message))).ToArray());
            _annotatedFields.Add(group.Key);
            foreach (var panel in group.Key.GetLogicalAncestors().OfType<Expander>()) RevealDisclosure(panel);
        }
        ShowErrorsButton.IsVisible = _settingsIssues.Count > 0;
        ValidationStatus.Text = _settingsIssues.Count == 0
            ? _templateActionStatus ?? "Changes are buffered. Save commits; Cancel discards."
            : $"{_settingsIssues.Count} problem(s). " + _settingsIssues[0].Issue.Message;
        App.BindDynamicResource(ValidationStatus, TextBlock.ForegroundProperty,
            _settingsIssues.Count == 0 ? "AppTextMuted" : "AppDangerTextBrush");
        if (CustomObjectsValidationBanner != null && CustomObjectsValidationText != null)
        {
            var customIssues = _settingsIssues
                .Where(i => i.Issue.Section == SetupSection.Environment &&
                            (i.Issue.CustomObjectId != null ||
                             i.Issue.Property == nameof(MainViewModel.EnvironmentCustomObjects) ||
                             i.Issue.Property.StartsWith("SelectedCustomObject", StringComparison.Ordinal)))
                .Select(i => i.Issue.Message)
                .Distinct()
                .ToList();
            if (customIssues.Count > 0)
            {
                CustomObjectsValidationBanner.IsVisible = true;
                var shown = customIssues.Take(4).Select(m => "• " + m).ToList();
                if (customIssues.Count > 4)
                    shown.Add($"• (+{customIssues.Count - 4} more; click 'Show errors' below)");
                CustomObjectsValidationText.Text = string.Join(Environment.NewLine, shown);
            }
            else
            {
                CustomObjectsValidationBanner.IsVisible = false;
                CustomObjectsValidationText.Text = string.Empty;
            }
        }
        foreach (var (panel, summary, section) in _settingsPanels)
        {
            var fields = panel.GetLogicalDescendants().OfType<Control>().Distinct().Where(c => c.Tag is string && IsApplicable(c)).ToArray();
            var values = fields.Select(FieldSummary).Where(v => !string.IsNullOrWhiteSpace(v)).Take(4).ToArray();
            int count = _settingsIssues.Count(i => i.Issue.Section == section && (i.Field == null || fields.Contains(i.Field)));
            string fallback = _workingViewModel.DetectorSummaryBadge;
            string? configuredSummary = ConfiguredPanelSummary(panel);
            summary.Text = (count > 0 ? $"⚠ {count} problem(s) · " : "") + (configuredSummary ?? (values.Length == 0 ? fallback : string.Join(" · ", values)));
            App.BindDynamicResource(summary, TextBlock.ForegroundProperty,
                count > 0 ? "AppDangerTextBrush" : "AppTextMuted");
        }
    }

    private Control? FindIssueField(ConfigurationIssue issue, IEnumerable<Control> controls) =>
        issue.Property is nameof(MainViewModel.ResolutionMinKeV) or nameof(MainViewModel.ResolutionMaxKeV)
            ? this.FindControl<TextBlock>("ResolutionReferenceRange") : controls.FirstOrDefault(c => c.Tag as string == issue.Property);

    private void RevealDisclosure(Expander panel)
    {
        _changingDisclosureAutomatically = true;
        try { panel.IsExpanded = true; }
        finally { _changingDisclosureAutomatically = false; }
    }

    private string? ConfiguredPanelSummary(Expander panel)
    {
        var vm = _workingViewModel;
        return panel.Name switch
        {
            "SourceEmissionSectionDisclosure" => (vm.IsRadioactiveDecayMode ? "Radioactive decay" : vm.IsDiscreteLinesMode ? "Independent photons" : "Continuous spectrum") + " · " + vm.SourceSummaryBadge,
            "SourceSampleSectionDisclosure" => $"{(vm.IsPointDisk ? "Point / disk" : vm.IsVial ? "Vial" : "Marinelli")} · standoff {vm.StandoffDistanceMm:G6} mm · encapsulation: {(vm.EncapsulationEnabled ? vm.SelectedEncapsulationPreset?.Name ?? "Custom mount" : "none")}",
            "DetectorPresetSectionDisclosure" => $"{vm.DetectorSummaryBadge} · {vm.CrystalShape}/{vm.Topology}",
            "DetectorDeadLayersSectionDisclosure" => vm.IsCoaxial
                ? $"Outer: {vm.CoaxialOuterDeadLayerMm:G6} mm · inner: {vm.CoaxialInnerDeadLayerMm:G6} mm"
                : $"Front: {vm.FrontDeadLayerMm:G6} mm · side: {vm.SideDeadLayerMm:G6} mm · rear: {vm.RearDeadLayerMm:G6} mm",
            "DetectorResolutionSectionDisclosure" => vm.ResolutionReadoutText + " · " + vm.ResolutionReferenceRangeText,
            "AdvancedDecaySectionDisclosure" => $"{vm.DecayTimingOptions[vm.DecayTimingModeIndex]} · {vm.CoincidenceWindowMicroseconds:G6} µs simulation cutoff",
            _ => null
        };
    }

    private static string? FieldSummary(Control control)
    {
        object? selected = control is ComboBox b ? b.SelectedItem : null;
        string? value = control switch
        {
            TextBox t => t.Text,
            NumericUpDown n => n.Value?.ToString("G6", CultureInfo.CurrentCulture),
            CheckBox check => check.IsChecked == true ? "Enabled" : "Disabled",
            ComboBox => selected is string s ? s : selected?.GetType().GetProperty("DisplayText")?.GetValue(selected)?.ToString()
                ?? selected?.GetType().GetProperty("Name")?.GetValue(selected)?.ToString(),
            _ => null
        };
        if (string.IsNullOrWhiteSpace(value)) return null;
        string label = Regex.Replace((control.Tag as string ?? "").Split('.').Last(), "(?<=[a-z])([A-Z])", " $1");
        if (control is CheckBox { Content: string captionText }) label = captionText;
        if (control.Parent is StackPanel parent)
        {
            int index = parent.Children.IndexOf(control);
            if (index > 0 && parent.Children[index - 1] is TextBlock caption && !string.IsNullOrWhiteSpace(caption.Text) && caption.Text.Length < 60) label = caption.Text.TrimEnd(':');
        }
        return label + ": " + value;
    }

    private void OnShowErrorsClicked(object? sender, RoutedEventArgs e)
    {
        RefreshValidation();
        var menu = new MenuFlyout();
        foreach (var issue in _settingsIssues.ToArray())
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"{issue.Issue.Section}: {issue.Issue.Message}", TextWrapping = TextWrapping.Wrap, MaxWidth = 700 } };
            item.Click += (_, _) => ShowSettingsIssue(issue);
            menu.Items.Add(item);
        }
        menu.ShowAt(ShowErrorsButton);
    }

    private void ShowSettingsIssue((ConfigurationIssue Issue, Control? Field) entry)
    {
        SelectedSection = entry.Issue.Section;
        if (entry.Issue.MaterialId != null)
            _workingViewModel.SelectedCustomMaterial = _workingViewModel.CustomMaterials.FirstOrDefault(m => m.Id == entry.Issue.MaterialId);
        foreach (var panel in _settingsPanels.Where(p => p.Section == entry.Issue.Section && (entry.Field == null || entry.Field.GetLogicalAncestors().Contains(p.Panel)))) RevealDisclosure(panel.Panel);
        Dispatcher.UIThread.Post(() =>
        {
            var field = FindIssueField(entry.Issue, SetupTabControl.GetLogicalDescendants().OfType<Control>()) ?? entry.Field;
            field?.BringIntoView(); field?.Focus();
        }, DispatcherPriority.Loaded);
    }
}
