using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private sealed record UserTemplateOption(SetupTemplateSummary Summary, string? DisambiguatingPath)
    {
        public override string ToString()
        {
            string scope = TemplatePromptDialogs.FormatScopeLabel(Summary.Scope);
            string materials = Summary.CustomMaterialCount > 0
                ? $" · {Summary.CustomMaterialCount} custom mat"
                : string.Empty;
            string path = DisambiguatingPath == null ? string.Empty : $" ({DisambiguatingPath})";
            return $"{Summary.Name} [{scope}]{materials}{path}";
        }
    }

    private readonly SetupTemplateService _templateService = new();
    private IReadOnlyList<SetupTemplateLibraryIssue> _userTemplateLibraryIssues = Array.Empty<SetupTemplateLibraryIssue>();
    private bool _templateSupportInitialized;
    private bool _isRefreshingUserTemplates;
    private string? _templateActionStatus;

    internal string? TemplatesDirectoryOverride { get; set; }
    private string TemplatesDirectory => TemplatesDirectoryOverride ?? SetupTemplateService.GetDefaultTemplatesDirectory();

    private bool CanEditTemplates =>
        _workingViewModel.CanEditParameters && (_liveViewModel?.CanEditParameters ?? true);

    private void InitializeTemplateSupport()
    {
        if (_templateSupportInitialized) return;
        _templateSupportInitialized = true;

        TemplatePromptDialogs.RegisterTemplateDropTarget(this, () => CanEditTemplates,
            file => OpenScopedTemplateFileAsync(file, sharedOnly: true));
        _workingViewModel.PropertyChanged += OnWorkingModelTemplateLockChanged;
        if (_liveViewModel != null)
        {
            _liveViewModel.PropertyChanged += OnLiveModelTemplateLockChanged;
            SyncLiveEditLockState();
        }

        Opened += OnTemplateSupportOpened;
        Closed += OnTemplateSupportClosed;
        RefreshUserTemplates();
    }

    private void OnTemplateSupportOpened(object? sender, EventArgs e) => RefreshUserTemplates();

    private void OnTemplateSupportClosed(object? sender, EventArgs e)
    {
        _workingViewModel.PropertyChanged -= OnWorkingModelTemplateLockChanged;
        if (_liveViewModel != null)
        {
            _liveViewModel.PropertyChanged -= OnLiveModelTemplateLockChanged;
        }
        Opened -= OnTemplateSupportOpened;
        Closed -= OnTemplateSupportClosed;
    }

    private void OnLiveModelTemplateLockChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsRunning)
            or nameof(MainViewModel.IsContinuousAcquiring)
            or nameof(MainViewModel.IsTracingTrajectories)
            or nameof(MainViewModel.CanEditParameters))
        {
            SyncLiveEditLockState();
        }
    }

    private void OnWorkingModelTemplateLockChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsRunning)
            or nameof(MainViewModel.IsContinuousAcquiring)
            or nameof(MainViewModel.IsTracingTrajectories)
            or nameof(MainViewModel.CanEditParameters))
        {
            UpdateUserTemplateActionStates();
        }
    }

    private void SyncLiveEditLockState()
    {
        if (_liveViewModel != null)
        {
            _workingViewModel.IsRunning = _liveViewModel.IsRunning;
            _workingViewModel.IsContinuousAcquiring = _liveViewModel.IsContinuousAcquiring;
            _workingViewModel.IsTracingTrajectories = _liveViewModel.IsTracingTrajectories;
        }

        UpdateUserTemplateActionStates();
    }

    internal SetupTemplateScope GetActiveTabScope() => SelectedSection switch
    {
        SetupSection.Source => SetupTemplateScope.Source,
        SetupSection.Detector => SetupTemplateScope.Detector,
        SetupSection.Environment => SetupTemplateScope.Environment,
        SetupSection.Materials => SetupTemplateScope.Materials,
        SetupSection.Acquisition => SetupTemplateScope.Acquisition,
        SetupSection.Physics => SetupTemplateScope.Physics,
        _ => SetupTemplateScope.FullSetup
    };

    internal IReadOnlyList<SetupTemplateSummary> RefreshUserTemplates(string? selectFilePath = null)
    {
        SetupTemplateScope activeScope = GetActiveTabScope();
        if (UserTemplatesScopeText != null)
        {
            UserTemplatesScopeText.Text = $"(Full Setup + {TemplatePromptDialogs.FormatScopeLabel(activeScope)})";
        }

        string? previousPath = selectFilePath ?? GetSelectedUserTemplate()?.FilePath;
        var listing = _templateService.ScanLibrary(TemplatesDirectory);
        _userTemplateLibraryIssues = listing.Issues;
        int issueCount = _userTemplateLibraryIssues.Count;
        UserTemplateLibraryIssuesButton.IsVisible = issueCount > 0;
        UserTemplateLibraryIssuesButton.Content = $"{issueCount} library {(issueCount == 1 ? "issue" : "issues")}";

        var matching = listing.Templates
            .Where(t => t.Scope == SetupTemplateScope.FullSetup || t.Scope == activeScope)
            .ToArray();
        var duplicateIds = listing.Templates.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (UserTemplatesComboBox != null)
        {
            _isRefreshingUserTemplates = true;
            try
            {
                var items = matching.Select(t => new UserTemplateOption(t, duplicateIds.Contains(t.Id)
                    ? Path.GetRelativePath(TemplatesDirectory, t.FilePath)
                    : null)).ToArray();
                UserTemplatesComboBox.ItemsSource = items;
                UserTemplatesComboBox.SelectedItem = items.FirstOrDefault(o =>
                    SetupTemplateService.LibraryPathComparer.Equals(o.Summary.FilePath, previousPath)) ?? items.FirstOrDefault();
            }
            finally
            {
                _isRefreshingUserTemplates = false;
            }
        }

        UpdateUserTemplateActionStates();
        return matching;
    }

    internal SetupTemplateApplyResult ApplyTemplateToWorkingCopy(
        SetupTemplateDocument template,
        SetupTemplateApplyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(template);

        if (!CanEditTemplates)
        {
            return new SetupTemplateApplyResult
            {
                Succeeded = false,
                ErrorMessage = "Cannot apply a setup template while a simulation or acquisition is running."
            };
        }

        var workingOptions = options == null
            ? new SetupTemplateApplyOptions { CommitChanges = false }
            : new SetupTemplateApplyOptions
            {
                MaterialMergeMode = options.MaterialMergeMode,
                ConflictResolution = options.ConflictResolution,
                PerMaterialResolutions = new Dictionary<string, MaterialConflictResolution>(
                    options.PerMaterialResolutions,
                    StringComparer.OrdinalIgnoreCase),
                ConflictResolver = options.ConflictResolver,
                AutoNormalizeMaterials = options.AutoNormalizeMaterials,
                ValidateResult = options.ValidateResult,
                CommitChanges = false
            };

        SetupTemplateApplyResult result = _workingViewModel.ApplySetupTemplate(template, workingOptions);
        if (result.Succeeded)
        {
            SyncAfterTemplateApplied();
        }

        return result;
    }

    internal void SyncAfterTemplateApplied()
    {
        RefreshValidation();
        DialogSchematicPreview?.InvalidateVisual();
        Dialog3DPreview?.InvalidateVisual();
    }

    internal (SetupTemplateDocument SavedDocument, string FilePath) SaveCurrentWorkingTemplateToLibrary(
        SetupTemplateScope scope,
        string name,
        string? description = null,
        string? author = null,
        IEnumerable<string>? tags = null)
    {
        var saved = _workingViewModel.SaveSetupTemplateToLibrary(
            scope,
            name,
            description,
            author,
            tags,
            TemplatesDirectory);
        RefreshUserTemplates(saved.FilePath);
        return saved;
    }

    internal SetupTemplateDocument RenameLibraryTemplate(
        SetupTemplateSummary selected,
        string newName,
        string? newDescription = null,
        string? author = null,
        IEnumerable<string>? tags = null)
    {
        var updated = _templateService.RenameLibraryFile(
            selected.FilePath,
            newName,
            newDescription,
            author,
            tags,
            TemplatesDirectory);
        RefreshUserTemplates(selected.FilePath);
        return updated;
    }

    internal void DeleteLibraryTemplate(SetupTemplateSummary selected)
    {
        _templateService.DeleteLibraryFile(selected.FilePath, TemplatesDirectory);
        RefreshUserTemplates();
    }

    internal SetupTemplateDocument LoadLibraryTemplate(SetupTemplateSummary selected)
        => _templateService.LoadLibraryFile(selected.FilePath, TemplatesDirectory);

    internal string ExportLibraryTemplate(SetupTemplateSummary selected)
        => _templateService.Serialize(LoadLibraryTemplate(selected));

    internal (SetupTemplateDocument SavedDocument, string FilePath) ImportLibraryTemplate(string json)
    {
        var saved = _templateService.ImportToLibrary(json, TemplatesDirectory);
        RefreshUserTemplates(saved.FilePath);
        return saved;
    }

    internal SetupTemplateSummary? GetSelectedUserTemplate() =>
        (UserTemplatesComboBox?.SelectedItem as UserTemplateOption)?.Summary;

    private void UpdateUserTemplateActionStates()
    {
        bool canEdit = CanEditTemplates;
        var selected = GetSelectedUserTemplate();
        bool hasSelection = selected != null;

        if (UserTemplatesBar != null) UserTemplatesBar.IsEnabled = canEdit;
        if (UserTemplatesComboBox != null)
        {
            ToolTip.SetTip(UserTemplatesComboBox, selected == null ? null : new TextBlock
            {
                MaxWidth = 460,
                TextWrapping = TextWrapping.Wrap,
                Text = FormatTemplateDetails(selected)
            });
        }
        if (SaveUserTemplateButton != null) SaveUserTemplateButton.IsEnabled = canEdit;
        if (ApplyUserTemplateButton != null) ApplyUserTemplateButton.IsEnabled = canEdit && hasSelection;
        if (RenameUserTemplateButton != null) RenameUserTemplateButton.IsEnabled = canEdit && hasSelection;
        if (DeleteUserTemplateButton != null) DeleteUserTemplateButton.IsEnabled = canEdit && hasSelection;
        if (ExportUserTemplateButton != null) ExportUserTemplateButton.IsEnabled = canEdit && hasSelection;
        SaveButton.IsEnabled = canEdit && _settingsIssues.Count == 0;
    }

    private string FormatTemplateDetails(SetupTemplateSummary selected)
    {
        var details = new List<string> { Path.GetRelativePath(TemplatesDirectory, selected.FilePath) };
        if (!string.IsNullOrWhiteSpace(selected.Author))
            details.Add($"Author: {selected.Author}");
        if (!string.IsNullOrWhiteSpace(selected.Description))
            details.Add(selected.Description);
        if (selected.Tags.Count > 0)
            details.Add($"Tags: {string.Join(", ", selected.Tags)}");
        details.Add(selected.CustomMaterialCount > 0
            ? $"Bundled materials: {string.Join(", ", selected.CustomMaterialNames)}"
            : "Bundled materials: none");
        return string.Join(Environment.NewLine, details);
    }

    private void OnSetupTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, SetupTabControl) || !_templateSupportInitialized) return;
        RefreshUserTemplates();
    }

    private void OnUserTemplateSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingUserTemplates) return;
        UpdateUserTemplateActionStates();
    }

    private void OnRefreshUserTemplatesClicked(object? sender, RoutedEventArgs e) => RefreshUserTemplates();

    private async void OnShowUserTemplateLibraryIssuesClicked(object? sender, RoutedEventArgs e)
    {
        string details = string.Join(Environment.NewLine + Environment.NewLine,
            _userTemplateLibraryIssues.Select(issue => $"{issue.FilePath}{Environment.NewLine}{issue.Reason}"));
        await TemplatePromptDialogs.ShowMessageDialogAsync(
            this, "User Template Library Issues", "Some library entries could not be loaded", details);
    }

    private async void OnOpenUserTemplatesFolderClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Directory.CreateDirectory(TemplatesDirectory);
            if (!await Launcher.LaunchDirectoryInfoAsync(folder))
                throw new IOException($"Could not open '{folder.FullName}'.");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this, "Open Folder Failed", "Could not open the template library folder", ex.Message, isError: true);
        }
    }

    private string BuildSuggestedTemplateName(SetupTemplateScope scope) => scope switch
    {
        SetupTemplateScope.Source => $"{_workingViewModel.SourceSummaryBadge} Source",
        SetupTemplateScope.Detector => $"{_workingViewModel.DetectorSummaryBadge} Detector",
        SetupTemplateScope.Environment => $"{_workingViewModel.ShieldingSummaryBadge} Environment",
        SetupTemplateScope.Materials => "Custom Materials",
        _ => $"{_workingViewModel.SourceSummaryBadge} + {_workingViewModel.DetectorSummaryBadge}"
    };

    private void UpdateValidationBannerAfterTemplateAction(string actionText)
    {
        if (_settingsIssues.Count == 0 && ValidationStatus != null)
        {
            _templateActionStatus = actionText;
            ValidationStatus.Text = _templateActionStatus;
            App.BindDynamicResource(ValidationStatus, TextBlock.ForegroundProperty, "AppTextMuted");
        }
    }

    private async void OnApplyUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        if (GetSelectedUserTemplate() is not { } selected) return;

        try
        {
            SetupTemplateDocument doc = LoadLibraryTemplate(selected);
            await ApplyTemplateInteractivelyToWorkingCopyAsync(doc);
        }
        catch (Exception ex)
        {
            RefreshUserTemplates();
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Apply User Template Failed",
                $"Could not apply \"{selected.Name}\"",
                ex.Message,
                isError: true);
        }
    }

    private async void OnImportUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        IStorageFile? file = null;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(
                TemplatePromptDialogs.BuildOpenTemplatePickerOptions("Import Template to Library"));
            if (files.Count == 0 || !CanEditTemplates) return;
            file = files[0];
            string json = await TemplatePromptDialogs.ReadStorageFileUtf8Async(file);
            if (!CanEditTemplates) return;
            var (saved, _) = ImportLibraryTemplate(json);
            string scope = TemplatePromptDialogs.FormatScopeLabel(saved.Scope);
            UpdateValidationBannerAfterTemplateAction($"Imported {scope} template \"{saved.Name}\" to User Templates.");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this, "Import Template Failed", $"Could not import \"{file?.Name ?? "template"}\"", ex.Message, isError: true);
        }
    }

    private async void OnExportUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates || GetSelectedUserTemplate() is not { } selected) return;

        try
        {
            string json = ExportLibraryTemplate(selected);
            var file = await StorageProvider.SaveFilePickerAsync(
                TemplatePromptDialogs.BuildSaveTemplatePickerOptions("Export Selected Template", selected.Name));
            if (file == null) return;

            await TemplatePromptDialogs.WriteStorageFileUtf8Async(file, json);
            UpdateValidationBannerAfterTemplateAction($"Exported template \"{selected.Name}\" to {file.Name}.");
        }
        catch (Exception ex)
        {
            RefreshUserTemplates();
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this, "Export Template Failed", $"Could not export \"{selected.Name}\"", ex.Message, isError: true);
        }
    }

    private async void OnSaveCurrentAsTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;

        SetupTemplateScope defaultScope = GetActiveTabScope();
        var metadata = await TemplatePromptDialogs.ShowSaveTemplateMetadataDialogAsync(
            this,
            defaultScope: defaultScope,
            allowScopeSelection: true,
            title: "Save Current as Template",
            initialName: BuildSuggestedTemplateName(defaultScope));
        if (metadata == null || !CanEditTemplates) return;

        try
        {
            var (savedDoc, _) = SaveCurrentWorkingTemplateToLibrary(
                metadata.Scope,
                metadata.Name,
                metadata.Description,
                metadata.Author,
                metadata.Tags);
            UpdateValidationBannerAfterTemplateAction(
                $"Saved {TemplatePromptDialogs.FormatScopeLabel(savedDoc.Scope)} template \"{savedDoc.Name}\" to User Templates.");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Save Template Failed",
                "Could not save template to local library",
                ex.Message,
                isError: true);
        }
    }

    private async void OnRenameUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        if (GetSelectedUserTemplate() is not { } selected) return;

        var metadata = await TemplatePromptDialogs.ShowRenameTemplateDialogAsync(this, selected);
        if (metadata == null || !CanEditTemplates) return;

        try
        {
            var updated = RenameLibraryTemplate(selected, metadata.Name, metadata.Description, metadata.Author, metadata.Tags);
            UpdateValidationBannerAfterTemplateAction($"Renamed template to \"{updated.Name}\".");
        }
        catch (Exception ex)
        {
            RefreshUserTemplates();
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Rename Template Failed",
                $"Could not rename \"{selected.Name}\"",
                ex.Message,
                isError: true);
        }
    }

    private async void OnDeleteUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        if (GetSelectedUserTemplate() is not { } selected) return;

        bool confirmed = await TemplatePromptDialogs.ShowConfirmDeleteDialogAsync(this, selected);
        if (!confirmed || !CanEditTemplates) return;

        try
        {
            DeleteLibraryTemplate(selected);
            UpdateValidationBannerAfterTemplateAction($"Deleted user template \"{selected.Name}\".");
        }
        catch (Exception ex)
        {
            RefreshUserTemplates();
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Delete Template Failed",
                $"Could not delete \"{selected.Name}\"",
                ex.Message,
                isError: true);
        }
    }

    private async Task SaveScopedTemplateFileAsync(SetupTemplateScope scope)
    {
        string scopeLabel = TemplatePromptDialogs.FormatScopeLabel(scope);
        var metadata = await TemplatePromptDialogs.ShowSaveTemplateMetadataDialogAsync(
            this,
            defaultScope: scope,
            allowScopeSelection: false,
            title: $"Save {scopeLabel} Template",
            initialName: BuildSuggestedTemplateName(scope));
        if (metadata == null) return;

        try
        {
            SetupTemplateDocument doc = _workingViewModel.ExportSetupTemplate(
                scope,
                metadata.Name,
                metadata.Description,
                metadata.Author,
                metadata.Tags);
            string json = _templateService.Serialize(doc);

            var file = await StorageProvider.SaveFilePickerAsync(
                TemplatePromptDialogs.BuildSaveTemplatePickerOptions($"Save {scopeLabel} Template", metadata.Name));
            if (file == null) return;

            await TemplatePromptDialogs.WriteStorageFileUtf8Async(file, json);
            UpdateValidationBannerAfterTemplateAction($"Saved {scopeLabel} template \"{doc.Name}\" to: {file.Name}");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                $"Save {scopeLabel} Template Failed",
                $"Could not save {scopeLabel.ToLowerInvariant()} template",
                ex.Message,
                isError: true);
        }
    }

    private async Task LoadScopedTemplateFileAsync(SetupTemplateScope expectedScope)
    {
        if (!CanEditTemplates) return;
        string scopeLabel = TemplatePromptDialogs.FormatScopeLabel(expectedScope);

        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(
                TemplatePromptDialogs.BuildOpenTemplatePickerOptions($"Load {scopeLabel} Template"));
            if (files.Count > 0)
                await OpenScopedTemplateFileAsync(files[0], sharedOnly: false, expectedScope);
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                $"Load {scopeLabel} Template Failed",
                $"Could not load {scopeLabel.ToLowerInvariant()} template",
                ex.Message,
                isError: true);
        }
    }

    internal Task OpenScopedTemplateFileAsync(IStorageFile file, bool sharedOnly, SetupTemplateScope? expectedScope = null)
        => TemplatePromptDialogs.OpenTemplateFileInteractivelyAsync(
            this, _templateService, TemplatePromptDialogs.GetTemplateFileLabel(file),
            () => TemplatePromptDialogs.ReadStorageFileUtf8Async(file),
            ApplyTemplateInteractivelyToWorkingCopyAsync, sharedOnly, expectedScope);

    private async void OnEnvironmentPresetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel == null || !CanEditTemplates || _workingViewModel.IsApplyingBulkUpdate
            || !ReferenceEquals(e.Source, EnvironmentPresetComboBox)) return;

        if (EnvironmentPresetComboBox.SelectedItem is EnvironmentPreset preset)
        {
            int canonicalIndex = EnvironmentPresetLibrary.ResolvePresetIndex(preset.Id);
            if (canonicalIndex >= 0 && canonicalIndex != _workingViewModel.SelectedEnvironmentPresetIndex)
                await ApplyEnvironmentPresetAsync(canonicalIndex);
        }
    }

    private async void OnResetEnvironmentPresetClicked(object? sender, RoutedEventArgs e)
    {
        if (CanEditTemplates)
            await ApplyEnvironmentPresetAsync(_workingViewModel.SelectedEnvironmentPresetIndex, reset: true);
    }

    private async void OnEnvironmentAccessorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ViewModel == null || !CanEditTemplates || _workingViewModel.IsApplyingBulkUpdate
            || !ReferenceEquals(e.Source, EnvironmentAccessoryComboBox)) return;

        int index = EnvironmentAccessoryComboBox.SelectedIndex;
        if (index < 0 || index == _workingViewModel.SelectedEnvironmentAccessoryIndex) return;
        var option = _workingViewModel.EnvironmentAccessories[index];
        await CompleteEnvironmentSelectionAsync(option.Name, _workingViewModel.ApplyEnvironmentAccessorySelection(index), isAccessory: true);
    }

    private async void OnNarrowBeamApertureClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        bool enabled = NarrowBeamApertureCheckBox.IsChecked == true;
        string name = enabled ? "Narrow-Beam Aperture" : "Attenuation Plate without Aperture";
        await CompleteEnvironmentSelectionAsync(name, _workingViewModel.ApplyNarrowBeamAperture(enabled), isAccessory: true);
    }

    private async Task ApplyEnvironmentPresetAsync(int index, bool reset = false)
    {
        var preset = _workingViewModel.EnvironmentPresets[index];
        await CompleteEnvironmentSelectionAsync(preset.Name, _workingViewModel.ApplyEnvironmentPresetSelection(index, reset));
    }

    private async Task CompleteEnvironmentSelectionAsync(string name, SetupTemplateApplyResult result, bool isAccessory = false)
    {
        if (result.Succeeded)
            SyncAfterTemplateApplied();
        else
        {
            EnvironmentPresetComboBox.SetCurrentValue(ComboBox.SelectedIndexProperty, _workingViewModel.SelectedDisplayEnvironmentPresetIndex);
            EnvironmentAccessoryComboBox.SetCurrentValue(ComboBox.SelectedIndexProperty, _workingViewModel.SelectedEnvironmentAccessoryIndex);
            NarrowBeamApertureCheckBox.SetCurrentValue(CheckBox.IsCheckedProperty, _workingViewModel.NarrowBeamApertureEnabled);
        }

        string? status = await TemplatePromptDialogs.ReportEnvironmentSelectionAsync(this, name, result, isWorkingCopy: true, isAccessory);
        if (status != null) UpdateValidationBannerAfterTemplateAction(status);
    }

    private async Task ApplyTemplateInteractivelyToWorkingCopyAsync(SetupTemplateDocument document)
    {
        var outcome = await TemplatePromptDialogs.ApplyTemplateInteractivelyAsync(
            this, _workingViewModel, document, applyExecutor: ApplyTemplateToWorkingCopy, commitChanges: false);
        UpdateTemplateApplyStatus(document, outcome);
    }

    private void UpdateTemplateApplyStatus(SetupTemplateDocument document, TemplateApplyWorkflowOutcome outcome)
    {
        if (outcome.Succeeded && outcome.ApplyResult != null)
        {
            UpdateValidationBannerAfterTemplateAction(
                TemplatePromptDialogs.SummarizeApplyStatus(document, outcome.ApplyResult, isWorkingCopy: true));
        }
    }

    private async void OnSaveSourceTemplateClicked(object? sender, RoutedEventArgs e)
        => await SaveScopedTemplateFileAsync(SetupTemplateScope.Source);

    private async void OnLoadSourceTemplateClicked(object? sender, RoutedEventArgs e)
        => await LoadScopedTemplateFileAsync(SetupTemplateScope.Source);

    private async void OnSaveDetectorTemplateClicked(object? sender, RoutedEventArgs e)
        => await SaveScopedTemplateFileAsync(SetupTemplateScope.Detector);

    private async void OnLoadDetectorTemplateClicked(object? sender, RoutedEventArgs e)
        => await LoadScopedTemplateFileAsync(SetupTemplateScope.Detector);

    private async void OnSaveEnvironmentTemplateClicked(object? sender, RoutedEventArgs e)
        => await SaveScopedTemplateFileAsync(SetupTemplateScope.Environment);

    private async void OnLoadEnvironmentTemplateClicked(object? sender, RoutedEventArgs e)
        => await LoadScopedTemplateFileAsync(SetupTemplateScope.Environment);
}
