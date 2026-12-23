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
using Avalonia.Controls.Templates;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

internal enum SetupDestination { Section, Templates, LoadDetector, SaveDetector, Objects, Decay, GeometryIssue }

public partial class ExperimentSetupDialog
{
    private readonly List<(Expander Panel, TextBlock Summary, SetupSection Section)> _settingsPanels = new();
    private readonly List<(ConfigurationIssue Issue, Control? Field)> _settingsIssues = new();
    private readonly HashSet<Control> _annotatedFields = new();
    private readonly Dictionary<SetupSection, (TabItem Tab, string Title)> _sectionTabs = new();
    private static readonly ConditionalWeakTable<MainViewModel, Dictionary<string, bool>> DisclosurePreferences = new();
    private bool _changingDisclosureAutomatically;
    private bool _synchronizingDetectorBrowser, _detectorBrowserRefreshQueued, _presentationClosed;
    private bool _synchronizingMaterialLibrary, _materialLibraryRefreshQueued;
    private bool _synchronizingNuclideBrowser, _nuclideBrowserRefreshQueued;
    private sealed record SettingsFieldError(string Message)
    {
        public override string ToString() => Message;
    }

    // Keep Avalonia's binding errors for validation, but present the field-specific
    // correction once instead of showing internal conversion exceptions alongside it.
    public static IDataTemplate EditorErrorTemplate { get; } = new FuncDataTemplate<object>((errors, _) =>
    {
        var messages = (errors as IEnumerable<object>)?.OfType<SettingsFieldError>().Select(e => e.Message);
        string text = string.Join(Environment.NewLine, messages ?? []);
        return new TextBlock { Text = text, IsVisible = text.Length > 0, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    });
    private readonly DispatcherTimer _validationTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private PreparedConfiguration? _preparedConfiguration;
    private string? _impactSummary;
    private string? _reviewNotice;
    private bool _reviewing;
    private bool _editorsValid;
    private readonly List<INotifyPropertyChanged> _previewInputs = new();

    /// <summary>Last validated impact. Null while editing, blocked, or awaiting validation.</summary>
    public ConfigurationImpact? PendingImpact => _editorsValid ? _preparedConfiguration?.Impact : null;

    private void InvalidatePreview()
    {
        _preparedConfiguration = null;
        HideImpact();
        foreach (var input in _previewInputs) input.PropertyChanged -= OnPreviewInputChanged;
        _previewInputs.Clear();
    }

    private void HideImpact()
    {
        _editorsValid = false;
        ImpactStatus.IsVisible = ReviewChangesButton.IsVisible = false;
    }

    private void OnPreviewInputChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MainViewModel && e.PropertyName is nameof(MainViewModel.StatusText)
            or nameof(MainViewModel.SummaryText) or nameof(MainViewModel.ProgressValue)) return;
        if (ReferenceEquals(sender, _workingViewModel)) _reviewNotice = null;
        InvalidatePreview();
    }

    private void WatchPreviewInputs(MainViewModel model)
    {
        // ObservableCollection raises Item[] even on replace/reset. Watch each row too,
        // including unselected objects and materials. Materials relay their element edits.
        void Watch(INotifyPropertyChanged input)
        {
            _previewInputs.Add(input);
            input.PropertyChanged += OnPreviewInputChanged;
        }
        Watch(model);
        Watch(model.ColorSettings);
        Watch(model.SpectrumColors);
        Watch(model.Rois);
        Watch(model.ActiveNuclides);
        Watch(model.DiscreteLines);
        Watch(model.SpectrumBins);
        Watch(model.CustomMaterials);
        Watch(model.EnvironmentCustomObjects);
        foreach (var item in model.ActiveNuclides) Watch(item);
        foreach (var item in model.DiscreteLines) Watch(item);
        foreach (var item in model.SpectrumBins) Watch(item);
        foreach (var item in model.CustomMaterials) Watch(item);
        foreach (var item in model.EnvironmentCustomObjects) Watch(item);
    }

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
            // A preset can replace the entire mixture one row at a time. Keep editor
            // validation immediate but prepare only after the group of edits settles.
            RefreshSettingsValidation(prepare: false);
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
                    UpdateMaterialPresentation();
                    UpdateContext();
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
                {
                    DetectorFamilyComboBox.SetCurrentValue(ComboBox.SelectedItemProperty, _workingViewModel.DetectorCategory);
                    DetectorPresetComboBox.SetCurrentValue(ComboBox.SelectedItemProperty, _workingViewModel.SelectedDetectorPresetChoice);
                }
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
        if (e.AddedItems[0] is DetectorPresetChoice { Preset: { } preset } choice && !Equals(choice, _workingViewModel.SelectedDetectorPresetChoice))
            SelectDetector(preset);
    }

    private void InitializeSettingsPresentation()
    {
        InitializePanes();
        InitializeNavigation();
        var preferences = DisclosurePreferences.GetOrCreateValue(_liveViewModel ?? _workingViewModel);
        void Remember(Expander panel, string key)
        {
            panel.ContentTransition = null;
            panel.IsExpanded = preferences.GetValueOrDefault(key);
            panel.PropertyChanged += (_, e) =>
            {
                if (e.Property == Expander.IsExpandedProperty && !_changingDisclosureAutomatically)
                    preferences[key] = panel.IsExpanded;
            };
        }
        Remember(LineImportPanel, nameof(LineImportPanel));
        Remember(DetectorDetails, nameof(DetectorDetails));
        Remember(ResponsePanel, nameof(ResponsePanel));
        Remember(FamilyDetails, nameof(FamilyDetails));
        Remember(ProcessDetails, nameof(ProcessDetails));
        InitializeChannelPresets();
        foreach (var tab in SetupTabControl.Items.OfType<TabItem>())
        {
            if (!Enum.TryParse<SetupSection>(tab.Name?.Replace("Tab", ""), out var section)) continue;
            _sectionTabs.Add(section, (tab, (string)tab.Header!));
            foreach (var border in tab.GetLogicalDescendants().OfType<Border>().Distinct().Where(b =>
                section == SetupSection.Detector && b.Classes.Contains("settings-section") || b.Classes.Contains("collapsible-source") || b.Classes.Contains("collapsible-settings")).ToArray())
            {
                if (border.Child is not Control content) continue;
                var heading = content.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault();
                if (heading == null) continue;
                // Only section cards whose heading belongs directly to their content, not an inner card.
                if (heading.GetLogicalAncestors().TakeWhile(c => c != content).Any(c => c is Border)) continue;
                var summary = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
                var title = new TextBlock { Text = heading.Text, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
                heading.IsVisible = false;
                var header = new StackPanel { Spacing = 3 };
                header.Children.Add(title); header.Children.Add(summary);
                border.Child = null;
                string key = border.Name ?? throw new InvalidOperationException("Disclosure cards require a stable name.");
                var expander = new Expander { Name = key + "Disclosure", Header = header, Tag = heading.Text, Content = content, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                Remember(expander, key);
                border.Child = expander;
                _settingsPanels.Add((expander, summary, section));
            }
        }
        // Hide the impact immediately. If conversion fails and the user restores the
        // original text, no model input changed and validation can reuse the candidate.
        LiveAcquisition.DataContext = _liveViewModel ?? _workingViewModel;
        AddHandler(TextBox.TextChangingEvent, (_, e) =>
        {
            HideImpact();
            if (e.Source is TextBox { IsFocused: true } editor) RememberUnparsedText(editor);
        }, handledEventsToo: true);
        _validationTimer.Tick += (_, _) => RefreshValidation();
        Opened += (_, _) => { RefreshValidation(); _validationTimer.Start(); };
        Closed += (_, _) => { _validationTimer.Stop(); InvalidatePreview(); };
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

    public void RefreshValidation() => RefreshSettingsValidation(prepare: true);

    private void RefreshSettingsValidation(bool prepare)
    {
        // Remove only our annotations; retain conversion/binding errors owned by Avalonia.
        var previous = _annotatedFields.ToHashSet();
        foreach (var field in _annotatedFields)
        {
            var retained = DataValidationErrors.GetErrors(field)?.Where(e => e is not SettingsFieldError).ToArray();
            DataValidationErrors.SetErrors(field, retained is { Length: > 0 } ? retained : null);
        }
        _annotatedFields.Clear();
        _settingsIssues.Clear();
        _invalidInput = false;
        var controls = SetupTabControl.GetLogicalDescendants().OfType<Control>().Distinct().ToArray();
        RestoreUnparsedInputs(controls);
        void AddIssue(ConfigurationIssue issue)
        {
            bool hiddenNestedIssue =
                (issue.MaterialId != null && !string.Equals(issue.MaterialId, _workingViewModel.SelectedCustomMaterial?.Id, StringComparison.OrdinalIgnoreCase)) ||
                (issue.CustomObjectId != null && !string.Equals(issue.CustomObjectId, _workingViewModel.SelectedCustomObject?.Id, StringComparison.OrdinalIgnoreCase));
            _settingsIssues.Add((issue, hiddenNestedIssue ? null : FindIssueField(issue, controls)));
        }
        // The prepared candidate already passed draft validation. Still inspect the actual
        // editor text on every pass, even when no bound property has changed.
        if (_preparedConfiguration == null)
            foreach (var issue in _workingViewModel.ValidateConfiguration(allowMaterialNormalization: true)) AddIssue(issue);
        foreach (var control in controls.Where(c => c is TextBox or NumericUpDown or ComboBox))
        {
            if (!IsApplicable(control) || control is TextBox { IsReadOnly: true }) continue;
            if (control is ComboBox selector) RestorePhysicsSelection(selector);
            bool invalid = DataValidationErrors.GetHasErrors(control);
            string field = control.Tag as string ?? "Value";
            // An unmounted IncrementEditor already has a bound value, but Avalonia
            // creates its numeric text on first layout. Empty edits still block Save.
            if (control is NumericUpDown numeric &&
                !(numeric == DraftIncrement.BatchIncrementInput && numeric is { IsInitialized: false, Text: null, Value: not null }))
                invalid |= numeric.Value == null || !decimal.TryParse(numeric.Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var entered)
                    || entered < numeric.Minimum || entered > numeric.Maximum
                    || field is "Channels" or "RoiBackgroundWidthChannels" && entered != decimal.Truncate(entered)
                    || field == "BatchIncrementValue" && _workingViewModel.BatchIncrementModeIndex == 0 &&
                        (entered is < 1 or > 1_000_000_000 || entered != decimal.Truncate(entered));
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
                if (field is "CoolingTimeMinutes" or "SourceDiskRadiusMm" or "DetectorRadiusMm" or "DetectorLengthMm" or "ActivityKBq" or "MaxEnergyKeV")
                    invalid |= !TryNumber(text.Text, field is "DetectorRadiusMm" or "DetectorLengthMm" or "ActivityKBq" or "MaxEnergyKeV", out _);
                else if (type == typeof(int))
                    invalid |= !int.TryParse(text.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out _);
                else if (type == typeof(long))
                    invalid |= !long.TryParse(text.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out _);
                else if (type == typeof(double) || type == typeof(decimal))
                    invalid |= !double.TryParse(text.Text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var parsed) || !double.IsFinite(parsed) || field == "MassFractionPercent" && parsed < 0;
            }
            if (!invalid) continue;
            _invalidInput = true;
            if (control is TextBox invalidEditor && InputOwner(invalidEditor) is { } owner)
            {
                RememberUnparsedText(invalidEditor);
                if (_unparsed.TryGetValue((owner, field), out var edit))
                {
                    _settingsIssues.Add((edit.Issue, control));
                    continue;
                }
            }
            var section = FieldSection(control) ?? SelectedSection;
            var materialId = section == SetupSection.Materials ? _workingViewModel.SelectedCustomMaterial?.Id : null;
            var objectId = field.StartsWith("SelectedCustomObject", StringComparison.Ordinal) ? _workingViewModel.SelectedCustomObject?.Id : null;
            if (_settingsIssues.Any(i => ReferenceEquals(i.Field, control))) continue;
            string label = Regex.Replace(field.Split('.').Last(), "(?<=[a-z])([A-Z])", " $1");
            string message = field switch
            {
                "MassFractionPercent" => "Enter a finite mass amount of 0 or more.",
                "CoolingTimeMinutes" => "Enter a finite cooling time of 0 minutes or more.",
                "SourceDiskRadiusMm" => "Enter a finite disk radius of 0 mm or more.",
                "DetectorRadiusMm" or "DetectorLengthMm" => "Enter a positive finite dimension in mm.",
                "ActivityKBq" => "Enter a positive finite activity in kBq.",
                "Channels" => "Enter a whole number from 64 to 32,768.",
                "MaxEnergyKeV" => "Enter a positive finite axis maximum in keV.",
                "RoiBackgroundWidthChannels" => "Enter 1 to 64 whole channels per side.",
                "BatchIncrementValue" => _workingViewModel.BatchIncrementModeIndex == 0
                    ? "Enter 1 to 1,000,000,000 whole histories." : "Enter a positive live time in seconds.",
                _ => $"Enter a valid value for {label}."
            };
            _settingsIssues.Add((new(section, field, message, materialId, objectId), control));
        }
        _editorsValid = _settingsIssues.Count == 0;
        if (!prepare || !CanEditTemplates || _presentationClosed)
        {
            InvalidatePreview();
        }
        else if (_editorsValid && _liveViewModel != null)
        {
            if (_preparedConfiguration == null)
            {
                _preparedConfiguration = _liveViewModel.PrepareValidatedDraft(_workingViewModel);
                _impactSummary = _preparedConfiguration.Impact is { } impact
                    ? ResultReview.Summary(impact, _liveViewModel.AcquisitionState.NextAction) : null;
                WatchPreviewInputs(_workingViewModel);
                WatchPreviewInputs(_liveViewModel);
            }
            foreach (var issue in _preparedConfiguration.Issues) AddIssue(issue);
        }
        var sceneIssue = _settingsIssues.FirstOrDefault(i => i.Issue.Section is SetupSection.Source or
            SetupSection.Detector or SetupSection.Environment or SetupSection.Materials).Issue;
        _draftScene2D?.SetValidationIssue(sceneIssue?.Message);
        _draftScene3D?.SetValidationIssue(sceneIssue?.Message);
        SaveButton.IsEnabled = !_reviewing && CanEditTemplates && _settingsIssues.Count == 0;
        SaveButton.Content = PendingImpact?.LosesResults == true ? "Save…" : "Save";
        ReviewChangesButton.IsEnabled = !_reviewing;
        RefreshTemplateOrigin();
        ReviewChangesButton.IsVisible = PendingImpact != null &&
            (_templateOrigin != null || PendingImpact.Effect != ConfigurationEffect.Unchanged);
        ImpactStatus.IsVisible = PendingImpact != null;
        ImpactStatus.Text = PendingImpact == null ? null : _impactSummary;
        ToolTip.SetTip(ImpactStatus, ImpactStatus.Text);
        UpdateAcquisitionPresentation();
        UpdatePhysicsPresentation();
        UpdateContext();
        UpdateSourcePresentation();
        UpdateDetectorPresentation();
        UpdateEnvironmentPresentation();
        UpdateMaterialPresentation();
        App.BindDynamicResource(ImpactStatus, TextBlock.ForegroundProperty,
            PendingImpact?.LosesResults == true ? "AppDangerTextBrush" : "AppAccentTextBrush");
        SaveDetectorButton.IsEnabled = !_settingsIssues.Any(i => i.Issue.Section is SetupSection.Detector or SetupSection.Materials);
        foreach (var group in _settingsIssues.Where(i => i.Field != null).GroupBy(i => i.Field!))
        {
            var existing = DataValidationErrors.GetErrors(group.Key) ?? Array.Empty<object>();
            DataValidationErrors.SetErrors(group.Key, existing.Concat(group.Select(i => new SettingsFieldError(IssueText(i.Issue, inline: true)))).ToArray());
            _annotatedFields.Add(group.Key);
            if (!previous.Contains(group.Key))
                foreach (var panel in group.Key.GetLogicalAncestors().OfType<Expander>()) RevealDisclosure(panel);
        }
        foreach (var (section, (tab, title)) in _sectionTabs)
        {
            int count = _settingsIssues.Count(i => i.Issue.Section == section);
            tab.Header = count == 0 ? title : $"{title} ({count})";
            AutomationProperties.SetName(tab, count == 0 ? title : $"{title}, {count} blocking errors");
        }
        ShowErrorsButton.IsVisible = _settingsIssues.Count > 0;
        ShowErrorsButton.Content = $"Show errors ({_settingsIssues.Count})";
        bool advisory = _liveViewModel?.HasLateDecayWarning == true && _reviewNotice == null && _templateActionStatus == null;
        ValidationStatus.Text = _settingsIssues.Count == 0
            ? !CanEditTemplates ? "Wait for the current operation to finish before saving."
                : _reviewNotice ?? _templateActionStatus ?? (advisory ? "Timing advisory · " + _liveViewModel!.LateDecayWarningText : "Save applies the draft. Cancel discards it.")
            : "Save blocked · " + IssueText(_settingsIssues.FirstOrDefault(i => i.Issue.Section == SelectedSection).Issue
                ?? _settingsIssues[0].Issue);
        ToolTip.SetTip(ValidationStatus, ValidationStatus.Text);
        App.BindDynamicResource(ValidationStatus, TextBlock.ForegroundProperty,
            _settingsIssues.Count != 0 ? "AppDangerTextBrush" : advisory ? "AppWarningTextBrush" : "AppTextMuted");
        if (CustomObjectsValidationBanner != null && CustomObjectsValidationText != null)
        {
            var customIssues = _settingsIssues
                .Where(i => i.Issue.Section == SetupSection.Environment &&
                            (i.Issue.CustomObjectId != null ||
                             i.Issue.Property == nameof(MainViewModel.EnvironmentCustomObjects) ||
                             i.Issue.Property.StartsWith("SelectedCustomObject", StringComparison.Ordinal)))
                .Select(i => IssueText(i.Issue))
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
            int count = _settingsIssues.Count(i => i.Issue.Section == section && i.Field?.GetLogicalAncestors().Contains(panel) == true);
            string fallback = _workingViewModel.DetectorSummaryBadge;
            string? configuredSummary = ConfiguredPanelSummary(panel);
            summary.Text = (count > 0 ? $"{count} blocking {(count == 1 ? "error" : "errors")} · " : "") + (configuredSummary ?? (values.Length == 0 ? fallback : string.Join(" · ", values)));
            App.BindDynamicResource(summary, TextBlock.ForegroundProperty,
                count > 0 ? "AppDangerTextBrush" : "AppTextMuted");
        }
    }

    private SetupSection? FieldSection(Control field)
    {
        foreach (var tab in field.GetLogicalAncestors().OfType<TabItem>())
            if (tab.Parent == SetupTabControl && Enum.TryParse<SetupSection>(tab.Name?.Replace("Tab", ""), out var section))
                return section;
        return null;
    }

    // Use the stable property tag in the applicable editor, never a duplicate in
    // an inactive mode. Aggregate errors name their correction control here.
    private Control? FindIssueField(ConfigurationIssue issue, IEnumerable<Control> controls)
    {
        var vm = _workingViewModel;
        string tag = issue.Property switch
        {
            nameof(MainViewModel.ResolutionMinKeV) or nameof(MainViewModel.ResolutionMaxKeV) => nameof(MainViewModel.CoeffA),
            nameof(MainViewModel.Physics) => vm.RejectedPhysicsEditor ?? nameof(MainViewModel.EmConstructorIndex),
            nameof(MainViewModel.MatrixFillHeightMm) => vm.IsVial ? nameof(MainViewModel.VialFillVolumeMl) : nameof(MainViewModel.MarinelliVolumeMl),
            nameof(MainViewModel.MarinelliWellDepthMm) => nameof(MainViewModel.MarinelliVolumeMl),
            nameof(MainViewModel.DiscreteLines) => nameof(MainViewModel.NewLineEnergyKeV),
            nameof(MainViewModel.SpectrumBins) => nameof(MainViewModel.SpectrumBinsTextInput),
            nameof(MainViewModel.EnvironmentCustomObjects) => "SelectedCustomObject.XMm",
            nameof(MainViewModel.MaterialCompositionStatus) => nameof(MaterialElementFraction.MassFractionPercent),
            _ => issue.Property
        };
        if (tag == nameof(MainViewModel.SelectedEmissionModeIndex))
            tag = vm.IsRadioactiveDecayMode ? nameof(MainViewModel.ActiveNuclides) :
                vm.IsDiscreteLinesMode ? nameof(MainViewModel.NewLineEnergyKeV) : nameof(MainViewModel.SpectrumBinsTextInput);
        if (tag == nameof(MainViewModel.ActiveNuclides))
            return controls.OfType<CheckBox>().FirstOrDefault(c => c.DataContext is SourceNuclideItem && IsApplicable(c)) ?? (Control)NuclideSearchBox;
        if (tag == nameof(MainViewModel.SelectedDetectorPresetChoice) && !vm.DetectorCategories.Contains(vm.DetectorCategory))
            return DetectorFamilyComboBox;
        var matches = controls.Where(c => Equals(c.Tag, tag) && FieldSection(c) == issue.Section && IsApplicable(c));
        if (tag == nameof(MaterialElementFraction.MassFractionPercent))
            return matches.FirstOrDefault(c => c.DataContext is MaterialElementFraction row &&
                (!double.IsFinite(row.MassFractionPercent) || row.MassFractionPercent < 0)) ?? matches.FirstOrDefault() ?? AddMaterialElementButton;
        if (tag == nameof(MaterialElementFraction.ElementSymbol))
        {
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return matches.FirstOrDefault(c => c.DataContext is MaterialElementFraction row &&
                (PeriodicTable.Find(row.ElementSymbol) == null || !symbols.Add(row.ElementSymbol))) ?? matches.FirstOrDefault() ?? AddMaterialElementButton;
        }
        return matches.FirstOrDefault();
    }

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
            "SourceEmissionSectionDisclosure" => EmissionSummary(),
            "SourceSampleSectionDisclosure" => SampleSummary(),
            "DetectorPresetSectionDisclosure" => $"{vm.DetectorDisplayName} · {vm.CrystalDimensionsLabel}",
            "DetectorHousingSectionDisclosure" => $"{vm.EntranceWindowLabel} window · {vm.EntranceWindowThicknessMm:G6} mm · casing {vm.CasingThicknessMm:G6} mm",
            "DetectorWellSectionDisclosure" => $"Well Ø{2 * vm.WellRadiusMm:G6} × {vm.WellDepthMm:G6} mm deep · liner {vm.WellLinerThicknessMm:G6} mm",
            "DetectorCoaxialSectionDisclosure" => $"Bore Ø{2 * vm.CoaxialCoreRadiusMm:G6} × {vm.CoaxialCoreDepthMm:G6} mm deep · tip radius {vm.CoaxialBoreTipRadiusMm:G6} mm",
            "DetectorPlacementSectionDisclosure" => $"X {vm.DetectorXMm:G6} · Y {vm.DetectorYMm:G6} · Z {vm.DetectorZMm:G6} mm · tilt {vm.DetectorTiltThetaDeg:G6}° · azimuth {vm.DetectorAzimuthPhiDeg:G6}°",
            "DetectorDeadLayersSectionDisclosure" => vm.IsCoaxial
                ? $"Outer: {vm.CoaxialOuterDeadLayerMm:G6} mm · inner: {vm.CoaxialInnerDeadLayerMm:G6} mm"
                : $"Front: {vm.FrontDeadLayerMm:G6} mm · side: {vm.SideDeadLayerMm:G6} mm · rear: {vm.RearDeadLayerMm:G6} mm",
            "DetectorResolutionSectionDisclosure" => ResponseAt662.Text + " · " + vm.ResolutionReferenceRangeText,
            "AdvancedDecaySectionDisclosure" => DecaySummary(),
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

    private string IssueText(ConfigurationIssue issue, bool inline = false)
    {
        // Narrow numeric editors already sit inside the selected object's inspector.
        // Keep the reason there and the identifying name and ID in the problem list.
        string? name = issue.MaterialId != null
            ? _workingViewModel.CustomMaterials.FirstOrDefault(m => m.Id == issue.MaterialId)?.Name
            : issue.CustomObjectId != null
                ? _workingViewModel.EnvironmentCustomObjects.FirstOrDefault(o => o.Id == issue.CustomObjectId)?.Name
                : null;
        if (string.IsNullOrWhiteSpace(name)) return issue.Message;
        string prefix = name + ": ";
        if (inline && issue.Message.StartsWith(prefix, StringComparison.Ordinal))
            return issue.Message[prefix.Length..];
        return name.Length <= 36 ? issue.Message : issue.Message.Replace(name, name[..32] + "…", StringComparison.Ordinal);
    }

    private void OnShowErrorsClicked(object? sender, RoutedEventArgs e)
    {
        RefreshValidation();
        if (_settingsIssues.Count == 0) return;
        _problemList = new MenuFlyout();
        foreach (var (section, (_, title)) in _sectionTabs)
        {
            var group = _settingsIssues.Where(i => i.Issue.Section == section).ToArray();
            if (group.Length == 0) continue;
            _problemList.Items.Add(new MenuItem { Header = $"{title} ({group.Length})", FontWeight = FontWeight.Bold, IsEnabled = false });
            foreach (var entry in group)
            {
                var issue = entry.Issue;
                string id = issue.CustomObjectId ?? issue.MaterialId ?? "";
                string text = id.Length == 0 ? issue.Message : $"{IssueText(issue)}  ·  {id}";
                var item = new MenuItem
                {
                    Tag = issue,
                    Header = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 }
                };
                AutomationProperties.SetName(item, $"{title}, {issue.Message} {id}");
                ToolTip.SetTip(item, new TextBlock { Text = issue.Message, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 });
                item.Click += (_, _) =>
                {
                    _problemList.Hide();
                    ShowSettingsIssue(entry);
                };
                _problemList.Items.Add(item);
            }
        }
        _problemList.ShowAt(ShowErrorsButton);
    }

    internal void NavigateTo(SetupDestination destination)
    {
        if (!CanEditTemplates) return;
        switch (destination)
        {
            case SetupDestination.Templates:
                OnManageUserTemplatesClicked(this, new());
                break;
            case SetupDestination.LoadDetector:
                OnLoadDetectorClicked(this, new());
                break;
            case SetupDestination.SaveDetector:
                OnSaveDetectorClicked(this, new());
                break;
            case SetupDestination.Objects:
                RevealField(_workingViewModel.HasCustomObjects ? CustomObjectsList : AddObjectButton);
                break;
            case SetupDestination.Decay:
                RevealField(AdvancedDecaySection.GetLogicalDescendants().OfType<ComboBox>()
                    .First(box => Equals(box.Tag, nameof(MainViewModel.DecayTimingModeIndex))));
                break;
            case SetupDestination.GeometryIssue:
                if (_workingViewModel.GetGeometryWarningSummary().PrimaryIssue is { } issue)
                    ShowSettingsIssue((issue, null));
                break;
        }
    }

    private void RevealField(Control field)
    {
        ShowEditor();
        foreach (var panel in field.GetLogicalAncestors().OfType<Expander>()) RevealDisclosure(panel);
        Dispatcher.UIThread.Post(() =>
        {
            if (_presentationClosed || !field.IsEffectivelyVisible) return;
            field.UpdateLayout();
            field.BringIntoView();
            field.Focus(NavigationMethod.Tab);
            if (field is ListBox list && (list.SelectedItem ?? list.Items.FirstOrDefault()) is { } selected)
            {
                list.ScrollIntoView(selected);
                list.UpdateLayout();
                list.ContainerFromItem(selected)?.Focus();
            }
            if (field is TextBox search) search.SelectAll();
            // A virtualized list queues its own scroll when the selected object
            // changes. The destination editor must get the final reveal.
            if (field.Tag is string tag && tag.StartsWith("SelectedCustomObject", StringComparison.Ordinal))
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_presentationClosed && field.IsFocused) field.BringIntoView();
                }, DispatcherPriority.Background);
        }, DispatcherPriority.Loaded);
    }

    private void ShowSettingsIssue((ConfigurationIssue Issue, Control? Field) entry)
    {
        ShowEditor();
        var issue = entry.Issue;
        var inputOwner = _unparsed.FirstOrDefault(kv => ReferenceEquals(kv.Value.Issue, issue)).Key.Owner;
        SelectedSection = issue.Section;
        if (issue.CustomObjectId != null)
        {
            var obj = _workingViewModel.EnvironmentCustomObjects.FirstOrDefault(o =>
                string.Equals(o.Id, issue.CustomObjectId, StringComparison.OrdinalIgnoreCase));
            if (obj == null) return;
            SetPreviewVisible(obj.Id, true);
            _workingViewModel.SelectedCustomObject = obj;
            CustomObjectsList.ScrollIntoView(obj);
        }
        if (issue.MaterialId != null)
        {
            var material = _workingViewModel.CustomMaterials.FirstOrDefault(m =>
                string.Equals(m.Id, issue.MaterialId, StringComparison.OrdinalIgnoreCase));
            if (material == null) return;
            if (!_workingViewModel.FilteredMaterialLibrary.Any(e => e.Custom == material))
                _workingViewModel.MaterialSearchText = "";
            _workingViewModel.SelectedCustomMaterial = material;
            if (_workingViewModel.SelectedMaterialLibraryEntry is { } selected) MaterialLibraryList.ScrollIntoView(selected);
        }
        // Allow bindings, shape visibility and composition rows to follow the selected ID.
        Dispatcher.UIThread.Post(() =>
        {
            if (_presentationClosed || SelectedSection != issue.Section) return;
            RefreshValidation();
            UpdateLayout();
            var controls = _sectionTabs[issue.Section].Tab.GetLogicalDescendants().OfType<Control>().Distinct().ToArray();
            Control? field = inputOwner == null ? null : InputFor(controls, inputOwner, issue.Property);
            field ??= entry.Field != null && controls.Contains(entry.Field) && IsApplicable(entry.Field) ? entry.Field :
                FindIssueField(issue, controls);
            field ??= issue.Section switch
            {
                SetupSection.Source => controls.OfType<ComboBox>().First(c => Equals(c.Tag, nameof(MainViewModel.SelectedSourceGeometryIndex))),
                SetupSection.Detector => DetectorFamilyComboBox,
                SetupSection.Environment => issue.CustomObjectId != null ? CustomObjectsList : EnvironmentPresetComboBox,
                SetupSection.Materials => MaterialLibraryList,
                SetupSection.Acquisition => controls.OfType<NumericUpDown>().First(c => Equals(c.Tag, nameof(MainViewModel.BatchIncrementValue))),
                _ => controls.OfType<ComboBox>().First(c => Equals(c.Tag, nameof(MainViewModel.EmConstructorIndex)))
            };
            RevealField(field);
        }, DispatcherPriority.Loaded);
    }
}
