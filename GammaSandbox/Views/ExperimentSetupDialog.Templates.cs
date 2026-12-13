using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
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
    private readonly SetupTemplateService _templateService = new();
    internal IReadOnlyList<TemplateLibraryEntry> LibraryEntries { get; private set; } = [];
    internal IReadOnlyList<SetupTemplateLibraryIssue> LibraryIssues { get; private set; } = [];
    internal string LibraryIssueLabel => $"{LibraryIssues.Count} library {(LibraryIssues.Count == 1 ? "issue" : "issues")}";
    private TemplateManagerDialog? _manager;
    private int _libraryRevision;
    internal bool ScanningLibrary { get; private set; }
    private bool _compactTemplates;
    private ExperimentSetupSnapshot? _templateOrigin;
    private string? _originLabel;
    private PreparedConfiguration? _originComparedWith;
    private bool _originModified;
    private bool _templateSupportInitialized;
    private bool _isRefreshingUserTemplates;
    private string? _templateActionStatus;

    internal string? TemplatesDirectoryOverride { get; set; }
    internal string TemplatesDirectory => TemplatesDirectoryOverride ?? SetupTemplateService.GetDefaultTemplatesDirectory();

    internal bool CanEditTemplates => !_presentationClosed &&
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
        FilterUserTemplates();
    }

    private async void OnTemplateSupportOpened(object? sender, EventArgs e) => await ScanLibraryAsync();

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
        // A completed write takes precedence over any scan started before it.
        ++_libraryRevision;
        ScanningLibrary = false;
        return SetLibrary(_templateService.ScanLibrary(TemplatesDirectory), selectFilePath);
    }

    internal async Task ScanLibraryAsync()
    {
        string root = TemplatesDirectory;
        int revision = ++_libraryRevision;
        ScanningLibrary = true;
        UpdateUserTemplateActionStates();
        SetupTemplateLibraryListing listing;
        try
        {
            listing = await Task.Run(() => _templateService.ScanLibrary(root));
        }
        catch (Exception ex)
        {
            listing = new([], [new(root, ex.Message)]);
        }
        if (revision != _libraryRevision || _presentationClosed) return;
        ScanningLibrary = false;
        SetLibrary(listing);
        _manager?.ReloadLibrary();
    }

    private IReadOnlyList<SetupTemplateSummary> SetLibrary(SetupTemplateLibraryListing listing, string? selectFilePath = null)
    {
        LibraryIssues = listing.Issues;
        var duplicates = listing.Templates.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        LibraryEntries = listing.Templates.OrderByDescending(t => t.Scope == SetupTemplateScope.FullSetup)
            .Select(t => new TemplateLibraryEntry(t, Path.GetRelativePath(TemplatesDirectory, t.FilePath),
                duplicates.Contains(t.Id))).ToArray();
        return FilterUserTemplates(selectFilePath);
    }

    private IReadOnlyList<SetupTemplateSummary> FilterUserTemplates(string? selectFilePath = null)
    {
        var scope = GetActiveTabScope();
        string? previous = selectFilePath ?? GetSelectedUserTemplate()?.FilePath;
        var items = LibraryEntries.Where(item => item.Summary.Scope == SetupTemplateScope.FullSetup ||
            item.Summary.Scope == scope).ToArray();
        _isRefreshingUserTemplates = true;
        try
        {
            UserTemplatesComboBox.ItemsSource = items;
            UserTemplatesComboBox.SelectedItem = items.FirstOrDefault(o =>
                SetupTemplateService.LibraryPathComparer.Equals(o.Summary.FilePath, previous)) ?? items.FirstOrDefault();
        }
        finally { _isRefreshingUserTemplates = false; }
        UpdateUserTemplateActionStates();
        return items.Select(item => item.Summary).ToArray();
    }

    internal SetupTemplateApplyResult ApplyTemplateToWorkingCopy(
        SetupTemplateDocument template, SetupTemplateApplyOptions? options = null)
    {
        if (!CanEditTemplates) return new() { ErrorMessage = "Wait for the active operation to finish." };
        var review = TemplateReview.Prepare(_workingViewModel.CreateConfigurationWorkingCopy(), _workingViewModel,
            _liveViewModel ?? _workingViewModel, template, options ?? new(), out var result);
        if (review != null) UseInDraft(template, review);
        return result;
    }

    private void UseInDraft(SetupTemplateDocument document, TemplateReview review)
    {
        var prior = _workingViewModel.CreateConfigurationSnapshot();
        _workingViewModel.ApplyConfigurationSnapshot(review.Draft);
        if (review.Draft.HasGeometryChanges(prior)) _workingViewModel.NotifyGeometryChanged();
        _templateOrigin = _workingViewModel.CreateConfigurationSnapshot();
        _originLabel = $"Based on {TemplatePromptDialogs.FormatScopeLabel(document.Scope)}  ·  {document.Name}";
        _originComparedWith = null;
        _originModified = false;
        _reviewNotice = null;
        InvalidatePreview();
        SyncAfterTemplateApplied();
        ReportTemplateAction("Draft updated. Save applies it to the experiment. Cancel discards it.");
    }

    private void RefreshTemplateOrigin()
    {
        if (_templateOrigin == null) return;
        if (_preparedConfiguration != null && !ReferenceEquals(_originComparedWith, _preparedConfiguration))
        {
            _originComparedWith = _preparedConfiguration;
            _originModified = _templateOrigin.HasAnyChanges(_workingViewModel.CreateConfigurationSnapshot());
        }
        TemplateOrigin.IsVisible = true;
        TemplateOrigin.Text = (_originModified || _settingsIssues.Count != 0 ? "Modified  ·  " : "") + _originLabel;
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
    {
        var document = _templateService.LoadLibraryFile(selected.FilePath, TemplatesDirectory);
        if (document.Scope != selected.Scope || document.Id != selected.Id || document.Name != selected.Name)
            throw new InvalidDataException("The file changed. Select its current entry and review it again.");
        return document;
    }

    internal string ExportLibraryTemplate(SetupTemplateSummary selected)
        => _templateService.Serialize(LoadLibraryTemplate(selected));

    internal (SetupTemplateDocument SavedDocument, string FilePath) ImportLibraryTemplate(string json)
    {
        var saved = _templateService.ImportToLibrary(json, TemplatesDirectory);
        RefreshUserTemplates(saved.FilePath);
        return saved;
    }

    internal SetupTemplateSummary? GetSelectedUserTemplate() =>
        (UserTemplatesComboBox.SelectedItem as TemplateLibraryEntry)?.Summary;

    private void OnTemplateBarSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        _compactTemplates = e.NewSize.Width < 1120;
        if (_templateSupportInitialized) UpdateUserTemplateActionStates();
    }

    private void UpdateUserTemplateActionStates()
    {
        bool canEdit = CanEditTemplates;
        var selected = UserTemplatesComboBox.SelectedItem as TemplateLibraryEntry;
        bool available = selected != null;
        UserTemplatesBar.IsEnabled = canEdit;
        UserTemplatesTitle.Text = _compactTemplates ? "Templates" : "User Templates";
        UserTemplatesScopeText.Text = "Full Setup + " + TemplatePromptDialogs.FormatScopeLabel(GetActiveTabScope());
        UserTemplatesScopeText.IsVisible = !_compactTemplates && available;
        UserTemplatesComboBox.IsVisible = ApplyUserTemplateButton.IsVisible = available;
        ApplyUserTemplateButton.IsEnabled = canEdit && available;
        ToolTip.SetTip(UserTemplatesComboBox, selected == null ? null : new TextBlock
        {
            MaxWidth = 460, TextWrapping = TextWrapping.Wrap, Text = $"{selected}\n{selected.Details}"
        });
        EmptyTemplates.IsVisible = !available;
        EmptyTemplates.Text = ScanningLibrary ? "Reading template library…" : LibraryEntries.Count == 0
            ? LibraryIssues.Count == 0 ? "Your library is empty" : "No readable templates"
            : $"No matching templates for {TemplatePromptDialogs.FormatScopeLabel(GetActiveTabScope())} or Full Setup";
        UserTemplateLibraryIssuesButton.IsVisible = LibraryIssues.Count > 0;
        UserTemplateLibraryIssuesButton.Content = LibraryIssueLabel;
        SaveUserTemplateButton.IsEnabled = canEdit;
        SaveUserTemplateButton.IsVisible = ManageUserTemplatesButton.IsVisible = !_compactTemplates;
        ImportUserTemplateButton.IsVisible = !_compactTemplates && !available;
        TemplateFilesButton.Content = _compactTemplates ? "More…" : "Files…";
        MoreSaveTemplate.IsVisible = MoreManageTemplates.IsVisible = MoreImportTemplate.IsVisible = _compactTemplates;
        _manager?.UpdateActions();
        SaveButton.IsEnabled = !_reviewing && canEdit && _settingsIssues.Count == 0;
    }

    private void OnSetupTabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, SetupTabControl) && _templateSupportInitialized) FilterUserTemplates();
    }

    private void OnUserTemplateSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isRefreshingUserTemplates && _templateSupportInitialized) UpdateUserTemplateActionStates();
    }

    private async void OnManageUserTemplatesClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates || _manager != null) return;
        _manager = new TemplateManagerDialog(this);
        TemplateChoice? choice;
        try { choice = await _manager.ShowDialog<TemplateChoice?>(this); }
        finally { _manager = null; }
        if (!CanEditTemplates) return;
        switch (choice)
        {
            case { Action: TemplateAction.OpenFile }: await OpenDraftFileAsync(); break;
            case { Action: TemplateAction.SaveFile }: await SaveDraftAsync(library: false); break;
            case { Action: TemplateAction.Review, Entry: { } selected }:
                await ReviewLibraryEntryAsync(selected);
                break;
        }
    }

    private async void OnShowUserTemplateLibraryIssuesClicked(object? sender, RoutedEventArgs e) =>
        await ShowLibraryIssuesAsync(this);

    internal Task ShowLibraryIssuesAsync(Window owner)
    {
        string details = string.Join("\n\n", LibraryIssues.Select(issue =>
            $"{Path.GetRelativePath(TemplatesDirectory, issue.FilePath)}\n{issue.Reason}"));
        return TemplatePromptDialogs.ShowMessageDialogAsync(
            owner, "User Template Library Issues", "Some library entries could not be loaded", details);
    }

    private string BuildSuggestedTemplateName(SetupTemplateScope scope) => scope switch
    {
        SetupTemplateScope.Source => $"{_workingViewModel.SourceSummaryBadge} Source",
        SetupTemplateScope.Detector => $"{_workingViewModel.DetectorSummaryBadge} Detector",
        SetupTemplateScope.Environment => $"{_workingViewModel.ShieldingSummaryBadge} Environment",
        SetupTemplateScope.Materials => "Custom Materials",
        SetupTemplateScope.Acquisition => $"MCA · {_workingViewModel.Channels} channels",
        SetupTemplateScope.Physics => _workingViewModel.EmConstructorNames[_workingViewModel.EmConstructorIndex],
        _ => $"{_workingViewModel.SourceSummaryBadge} + {_workingViewModel.DetectorSummaryBadge}"
    };

    internal string? TemplateNotice => _templateActionStatus;

    internal void ReportTemplateAction(string actionText)
    {
        _templateActionStatus = actionText;
        _reviewNotice = null;
        if (_settingsIssues.Count == 0)
        {
            ValidationStatus.Text = actionText;
            App.BindDynamicResource(ValidationStatus, TextBlock.ForegroundProperty, "AppTextMuted");
        }
    }

    private async void OnApplyUserTemplateClicked(object? sender, RoutedEventArgs e)
    {
        if (GetSelectedUserTemplate() is { } selected) await ReviewLibraryEntryAsync(selected);
    }

    private async Task ReviewLibraryEntryAsync(SetupTemplateSummary selected)
    {
        if (!CanEditTemplates) return;
        try
        {
            var document = LoadLibraryTemplate(selected);
            var original = _templateService.Serialize(document);
            await ReviewDraftTemplateAsync(document, () =>
                Task.FromResult(original == _templateService.Serialize(LoadLibraryTemplate(selected))));
        }
        catch (Exception ex)
        {
            RefreshUserTemplates();
            await TemplatePromptDialogs.ShowMessageDialogAsync(this, "Apply User Template Failed",
                $"Could not apply “{selected.Name}”", ex.Message, isError: true);
        }
    }

    internal virtual async Task<IStorageFile?> PickTemplateInputAsync(Window owner, string title)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(TemplatePromptDialogs.BuildOpenTemplatePickerOptions(title));
        return files.FirstOrDefault();
    }

    internal virtual Task<IStorageFile?> PickTemplateOutputAsync(Window owner, FilePickerSaveOptions options) =>
        owner.StorageProvider.SaveFilePickerAsync(options);

    private async void OnImportUserTemplateClicked(object? sender, RoutedEventArgs e) => await ImportTemplateAsync(this);

    internal async Task<string?> ImportTemplateAsync(Window owner)
    {
        if (!CanEditTemplates) return null;
        try
        {
            var file = await PickTemplateInputAsync(owner, "Import to library on disk");
            if (file == null || !CanEditTemplates) return null;
            string json = await TemplatePromptDialogs.ReadStorageFileUtf8Async(file);
            if (!CanEditTemplates) return null;
            var (saved, path) = ImportLibraryTemplate(json);
            ReportTemplateAction($"Imported {TemplatePromptDialogs.FormatScopeLabel(saved.Scope)} “{saved.Name}” to disk. Cancel keeps this file.");
            return path;
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(owner, "Import Template Failed",
                "Could not import the template", ex.Message, isError: true);
            return null;
        }
    }

    private bool CheckDraftEditors()
    {
        if (!CanEditTemplates) return false;
        RefreshValidation();
        if (_settingsIssues.Count == 0) return true;
        ShowSettingsIssue(_settingsIssues[0]);
        return false;
    }

    private async void OnSaveCurrentAsTemplateClicked(object? sender, RoutedEventArgs e) => await SaveDraftAsync(library: true);
    private async void OnSaveDraftFileClicked(object? sender, RoutedEventArgs e) => await SaveDraftAsync(library: false);

    private async Task SaveDraftAsync(bool library)
    {
        if (!CheckDraftEditors()) return;
        var scope = GetActiveTabScope();
        var metadata = await TemplatePromptDialogs.ShowSaveTemplateMetadataDialogAsync(this, scope, allowScopeSelection: true,
            title: library ? "Save draft to library" : "Save draft to file", initialName: BuildSuggestedTemplateName(scope));
        if (metadata == null || !CheckDraftEditors()) return;
        try
        {
            if (library)
            {
                var (saved, _) = SaveCurrentWorkingTemplateToLibrary(metadata.Scope, metadata.Name, metadata.Description,
                    metadata.Author, metadata.Tags);
                ReportTemplateAction($"Saved {TemplatePromptDialogs.FormatScopeLabel(saved.Scope)} “{saved.Name}” to the library. Cancel keeps this file.");
                return;
            }

            var document = _workingViewModel.ExportSetupTemplate(metadata.Scope, metadata.Name, metadata.Description,
                metadata.Author, metadata.Tags);
            string json = _templateService.Serialize(document);
            var file = await PickTemplateOutputAsync(this, TemplatePromptDialogs.BuildSaveTemplatePickerOptions(
                $"Save {TemplatePromptDialogs.FormatScopeLabel(metadata.Scope)} template", metadata.Name));
            if (file == null || !CanEditTemplates) return;
            await TemplatePromptDialogs.WriteStorageFileUtf8Async(file, json);
            ReportTemplateAction($"Saved “{document.Name}” to {file.Name}. Cancel keeps this file.");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(this, "Save Template Failed",
                "Could not save the draft template", ex.Message, isError: true);
        }
    }

    private async void OnOpenDraftFileClicked(object? sender, RoutedEventArgs e) => await OpenDraftFileAsync();

    private async Task OpenDraftFileAsync(bool legacyDetector = false)
    {
        if (!CheckDraftEditors()) return;
        var expectedScope = legacyDetector ? SetupTemplateScope.Detector :
            await TemplatePromptDialogs.ChooseFileScopeAsync(this, GetActiveTabScope());
        if (expectedScope == null || !CanEditTemplates) return;
        try
        {
            var file = await PickTemplateInputAsync(this, legacyDetector ? "Open legacy detector JSON" :
                $"Open {TemplatePromptDialogs.FormatScopeLabel(expectedScope.Value)} into draft");
            if (file == null || !CanEditTemplates) return;
            if (!legacyDetector)
            {
                await OpenScopedTemplateFileAsync(file, sharedOnly: false, expectedScope);
                return;
            }

            string json = await TemplatePromptDialogs.ReadStorageFileUtf8Async(file);
            using var parsed = JsonDocument.Parse(json);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object ||
                !SetupTemplateService.LooksLikeLegacyDetectorConfig(parsed.RootElement))
                throw new InvalidDataException("Expected legacy detector JSON. Use Open file into draft for a scoped template.");
            var document = _templateService.ImportLegacyDetectorConfiguration(json);
            await ReviewDraftTemplateAsync(document, async () =>
                json == await TemplatePromptDialogs.ReadStorageFileUtf8Async(file), json);
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(this, "Open Setup Template Failed",
                "Could not open the template", ex.Message, isError: true);
        }
    }

    internal Task OpenScopedTemplateFileAsync(IStorageFile file, bool sharedOnly, SetupTemplateScope? expectedScope = null)
        => TemplatePromptDialogs.OpenTemplateFileInteractivelyAsync(
            this, _templateService, TemplatePromptDialogs.GetTemplateFileLabel(file),
            () => TemplatePromptDialogs.ReadStorageFileUtf8Async(file),
            (document, unchanged) => ReviewDraftTemplateAsync(document, unchanged), sharedOnly, expectedScope);

    private async Task ReviewDraftTemplateAsync(SetupTemplateDocument document, Func<Task<bool>> fileUnchanged,
        string? legacyDetectorJson = null)
    {
        if (_reviewing || !CheckDraftEditors()) return;
        var draftUnchanged = _workingViewModel.CaptureReviewGuard();
        var liveUnchanged = _liveViewModel?.CaptureReviewGuard();
        bool Current() => CanEditTemplates && draftUnchanged() && (liveUnchanged?.Invoke() ?? true);
        _reviewing = true;
        try
        {
            var review = await TemplateReview.PrepareAsync(this, _workingViewModel, _liveViewModel ?? _workingViewModel,
                document, legacyDetectorJson);
            if (review == null || !Current() || !await ResultReviewDialog.ReviewAsync(this, review.Prompt)) return;
            bool sameFile = await fileUnchanged();
            if (!CheckDraftEditors()) return;
            if (!sameFile || !Current())
            {
                if (!sameFile) RefreshUserTemplates();
                ReportTemplateAction("The file, draft or experiment changed. Review the current version again.");
                return;
            }
            UseInDraft(document, review);
        }
        finally
        {
            _reviewing = false;
            if (!_presentationClosed) RefreshValidation();
        }
    }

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
        await CompleteEnvironmentSelectionAsync(option.Name, vm => vm.ApplyEnvironmentAccessorySelection(index), isAccessory: true);
    }

    private async void OnNarrowBeamApertureClicked(object? sender, RoutedEventArgs e)
    {
        if (!CanEditTemplates) return;
        await ReviewApertureAsync(NarrowBeamApertureCheckBox.IsChecked == true);
    }

    private async Task ApplyEnvironmentPresetAsync(int index, bool reset = false)
    {
        var preset = _workingViewModel.EnvironmentPresets[index];
        await CompleteEnvironmentSelectionAsync(preset.Name, vm => vm.ApplyEnvironmentPresetSelection(index, reset));
    }
}
