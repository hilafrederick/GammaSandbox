using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class ExperimentSetupDialog
{
    private sealed record UserTemplateOption(SetupTemplateSummary Summary)
    {
        public override string ToString()
        {
            string scope = TemplatePromptDialogs.FormatScopeLabel(Summary.Scope);
            string materials = Summary.CustomMaterialCount > 0
                ? $" · {Summary.CustomMaterialCount} custom mat"
                : string.Empty;
            return $"{Summary.Name} [{scope}]{materials}";
        }
    }

    private readonly SetupTemplateService _templateService = new();
    private readonly List<UserTemplateOption> _userTemplateOptions = new();
    private bool _templateSupportInitialized;
    private bool _isRefreshingUserTemplates;

    internal string? TemplatesDirectoryOverride { get; set; }

    private bool CanEditTemplates =>
        _workingViewModel.CanEditParameters && (_liveViewModel?.CanEditParameters ?? true);

    private void InitializeTemplateSupport()
    {
        if (_templateSupportInitialized) return;
        _templateSupportInitialized = true;

        _workingViewModel.PropertyChanged += OnWorkingModelTemplateLockChanged;
        if (_liveViewModel != null)
        {
            _liveViewModel.PropertyChanged += OnLiveModelTemplateLockChanged;
            SyncLiveEditLockState();
        }

        Closed += OnTemplateSupportClosed;
        RefreshUserTemplates();
    }

    private void OnTemplateSupportClosed(object? sender, EventArgs e)
    {
        _workingViewModel.PropertyChanged -= OnWorkingModelTemplateLockChanged;
        if (_liveViewModel != null)
        {
            _liveViewModel.PropertyChanged -= OnLiveModelTemplateLockChanged;
        }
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

    internal IReadOnlyList<SetupTemplateSummary> RefreshUserTemplates(string? selectTemplateId = null)
    {
        SetupTemplateScope activeScope = GetActiveTabScope();
        if (UserTemplatesScopeText != null)
        {
            UserTemplatesScopeText.Text = $"(Full Setup + {TemplatePromptDialogs.FormatScopeLabel(activeScope)})";
        }

        string? previousSelectedId = selectTemplateId ?? GetSelectedUserTemplate()?.Id;
        IReadOnlyList<SetupTemplateSummary> all = _templateService.ListTemplates(
            scopeFilter: null,
            templatesDirectory: TemplatesDirectoryOverride);

        var matching = all
            .Where(t => t.Scope == SetupTemplateScope.FullSetup || t.Scope == activeScope)
            .ToArray();

        _userTemplateOptions.Clear();
        foreach (var summary in matching)
        {
            _userTemplateOptions.Add(new UserTemplateOption(summary));
        }

        if (UserTemplatesComboBox != null)
        {
            _isRefreshingUserTemplates = true;
            try
            {
                var snapshotItems = _userTemplateOptions.ToArray();
                UserTemplatesComboBox.ItemsSource = snapshotItems;

                UserTemplateOption? match = !string.IsNullOrWhiteSpace(previousSelectedId)
                    ? snapshotItems.FirstOrDefault(o => string.Equals(o.Summary.Id, previousSelectedId, StringComparison.OrdinalIgnoreCase))
                    : null;
                UserTemplatesComboBox.SelectedItem = match ?? snapshotItems.FirstOrDefault();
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
        string? description = null)
    {
        var saved = _workingViewModel.SaveSetupTemplateToLibrary(
            scope,
            name,
            description,
            templatesDirectory: TemplatesDirectoryOverride);
        RefreshUserTemplates(selectTemplateId: saved.SavedDocument.Id);
        return saved;
    }

    internal SetupTemplateDocument RenameLibraryTemplate(
        string templateId,
        string newName,
        string? newDescription = null)
    {
        var updated = _templateService.RenameInLibrary(
            templateId,
            newName,
            newDescription,
            TemplatesDirectoryOverride);
        RefreshUserTemplates(selectTemplateId: updated.Id);
        return updated;
    }

    internal bool DeleteLibraryTemplate(string templateId)
    {
        bool deleted = _templateService.DeleteFromLibrary(templateId, TemplatesDirectoryOverride);
        RefreshUserTemplates();
        return deleted;
    }

    private SetupTemplateSummary? GetSelectedUserTemplate() =>
        (UserTemplatesComboBox?.SelectedItem as UserTemplateOption)?.Summary;

    private void UpdateUserTemplateActionStates()
    {
        bool canEdit = CanEditTemplates;
        bool hasSelection = GetSelectedUserTemplate() != null;

        if (UserTemplatesBar != null) UserTemplatesBar.IsEnabled = canEdit;
        if (UserTemplatesComboBox != null) UserTemplatesComboBox.IsEnabled = canEdit;
        if (SaveUserTemplateButton != null) SaveUserTemplateButton.IsEnabled = canEdit;
        if (ApplyUserTemplateButton != null) ApplyUserTemplateButton.IsEnabled = canEdit && hasSelection;
        if (RenameUserTemplateButton != null) RenameUserTemplateButton.IsEnabled = canEdit && hasSelection;
        if (DeleteUserTemplateButton != null) DeleteUserTemplateButton.IsEnabled = canEdit && hasSelection;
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
            ValidationStatus.Text = actionText;
            ValidationStatus.Foreground = Brushes.DimGray;
        }
    }

    private async void OnApplyUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        if (GetSelectedUserTemplate() is not { } selected) return;

        try
        {
            SetupTemplateDocument doc = _templateService.LoadFromLibrary(selected.Id, TemplatesDirectoryOverride);
            var outcome = await TemplatePromptDialogs.ApplyTemplateInteractivelyAsync(
                this,
                _workingViewModel,
                doc,
                applyExecutor: ApplyTemplateToWorkingCopy,
                commitChanges: false);

            if (outcome.Succeeded && outcome.ApplyResult != null)
            {
                UpdateValidationBannerAfterTemplateAction(
                    TemplatePromptDialogs.SummarizeApplyStatus(doc, outcome.ApplyResult, isWorkingCopy: true));
            }
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Apply User Template Failed",
                $"Could not apply \"{selected.Name}\"",
                ex.Message,
                isError: true);
            RefreshUserTemplates();
        }
    }

    private async void OnSaveCurrentAsTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;

        SetupTemplateScope defaultScope = SetupTemplateScope.FullSetup;
        var metadata = await TemplatePromptDialogs.ShowSaveTemplateMetadataDialogAsync(
            this,
            defaultScope: defaultScope,
            allowScopeSelection: true,
            title: "Save Current as Template",
            initialName: BuildSuggestedTemplateName(defaultScope));
        if (metadata == null) return;

        try
        {
            var (savedDoc, _) = SaveCurrentWorkingTemplateToLibrary(
                metadata.Scope,
                metadata.Name,
                metadata.Description);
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
        if (metadata == null) return;

        try
        {
            var updated = RenameLibraryTemplate(selected.Id, metadata.Name, metadata.Description);
            UpdateValidationBannerAfterTemplateAction($"Renamed template to \"{updated.Name}\".");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Rename Template Failed",
                $"Could not rename \"{selected.Name}\"",
                ex.Message,
                isError: true);
            RefreshUserTemplates();
        }
    }

    private async void OnDeleteUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        if (GetSelectedUserTemplate() is not { } selected) return;

        bool confirmed = await TemplatePromptDialogs.ShowConfirmDeleteDialogAsync(this, selected);
        if (!confirmed) return;

        try
        {
            DeleteLibraryTemplate(selected.Id);
            UpdateValidationBannerAfterTemplateAction($"Deleted user template \"{selected.Name}\".");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(
                this,
                "Delete Template Failed",
                $"Could not delete \"{selected.Name}\"",
                ex.Message,
                isError: true);
            RefreshUserTemplates();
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
                metadata.Description);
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
            if (files.Count == 0) return;

            SetupTemplateDocument doc;
            try
            {
                string json = await TemplatePromptDialogs.ReadStorageFileUtf8Async(files[0]);
                doc = _templateService.Deserialize(
                    json,
                    allowLegacyDetectorJson: expectedScope == SetupTemplateScope.Detector);
            }
            catch (Exception parseEx)
            {
                await TemplatePromptDialogs.ShowMessageDialogAsync(
                    this,
                    $"Invalid {scopeLabel} Template",
                    $"Could not read \"{files[0].Name}\"",
                    parseEx.Message,
                    isError: true);
                return;
            }

            if (doc.Scope != expectedScope)
            {
                await TemplatePromptDialogs.ShowMessageDialogAsync(
                    this,
                    "Template Scope Mismatch",
                    $"Expected a {scopeLabel} template",
                    $"\"{doc.Name}\" has scope \"{TemplatePromptDialogs.FormatScopeLabel(doc.Scope)}\". Use the header User Templates bar or File -> Load Setup Template… for templates with a different scope.",
                    isError: true);
                return;
            }

            var outcome = await TemplatePromptDialogs.ApplyTemplateInteractivelyAsync(
                this,
                _workingViewModel,
                doc,
                applyExecutor: ApplyTemplateToWorkingCopy,
                commitChanges: false);

            if (outcome.Succeeded && outcome.ApplyResult != null)
            {
                UpdateValidationBannerAfterTemplateAction(
                    TemplatePromptDialogs.SummarizeApplyStatus(doc, outcome.ApplyResult, isWorkingCopy: true));
            }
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
