using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GammaSandbox.Models;
using GammaSandbox.Services;

namespace GammaSandbox.Views;

internal sealed record TemplateLibraryEntry(SetupTemplateSummary Summary, string RelativePath, bool Duplicate)
{
    public string ScopeLabel => TemplatePromptDialogs.FormatScopeLabel(Summary.Scope);
    public string PathLabel => Duplicate ? $"Duplicate ID  ·  {RelativePath}" : RelativePath;
    public string Label => Duplicate ? $"{RelativePath}  ·  {Summary.Name}" : Summary.Name;
    public override string ToString() => $"{ScopeLabel}  ·  {Label}";

    public string Details { get; } = string.Join("\n", new[]
    {
        RelativePath,
        Summary.Description,
        string.IsNullOrWhiteSpace(Summary.Author) ? null : $"Author  ·  {Summary.Author}",
        Summary.Tags.Count == 0 ? null : $"Tags  ·  {string.Join(", ", Summary.Tags)}",
        "Bundled materials  ·  " + (Summary.CustomMaterialCount > 0 ? string.Join(", ", Summary.CustomMaterialNames) : "None"),
        $"ID  ·  {Summary.Id}"
    }.Where(line => !string.IsNullOrWhiteSpace(line)));

    internal bool Matches(string search) => Summary.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Details.Contains(search, StringComparison.OrdinalIgnoreCase);
}

internal enum TemplateAction { Review, OpenFile, SaveFile }
internal sealed record TemplateChoice(TemplateAction Action, SetupTemplateSummary? Entry = null);

public partial class TemplateManagerDialog : Window
{
    private ExperimentSetupDialog? _setup;
    private TemplateLibraryEntry? Selected => Entries.SelectedItem as TemplateLibraryEntry;

    public TemplateManagerDialog() => InitializeComponent();

    internal TemplateManagerDialog(ExperimentSetupDialog setup) : this()
    {
        WindowSettingsService.TrackWorkingArea(this);
        Filter.ItemsSource = new object[] { "All scopes" }.Concat(TemplatePromptDialogs.AllScopeOptions).ToArray();
        Filter.SelectedIndex = 0;
        _setup = setup;
        Reload(setup.GetSelectedUserTemplate()?.FilePath);
        Opened += (_, _) => Search.Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control) return;
            Search.Focus();
            Search.SelectAll();
            e.Handled = true;
        };
    }

    internal void UpdateActions()
    {
        if (_setup == null) return;
        bool editable = _setup.CanEditTemplates;
        SelectedActions.IsEnabled = ReviewButton.IsEnabled = editable && Selected != null;
        OpenFile.IsEnabled = SaveFile.IsEnabled = ImportButton.IsEnabled = editable;
        RefreshLibrary.IsEnabled = !_setup.ScanningLibrary;
        Notice.Text = !editable ? "Wait for the active operation to finish before editing or applying templates."
            : _setup.ScanningLibrary ? "Reading template library…" : _setup.TemplateNotice ?? _setup.TemplatesDirectory;
    }

    private void FilterChanged(object? sender, RoutedEventArgs args)
    {
        if (_setup != null) Reload(Selected?.Summary.FilePath);
    }

    private void Reload(string? path)
    {
        var setup = _setup!;
        int issues = setup.LibraryIssues.Count;
        Issues.IsVisible = issues != 0;
        Issues.Content = setup.LibraryIssueLabel;
        var scope = (Filter.SelectedItem as TemplatePromptDialogs.ScopeOption)?.Scope;
        string search = Search.Text?.Trim() ?? "";
        var rows = setup.LibraryEntries.Where(e => (scope == null || scope == e.Summary.Scope) && e.Matches(search)).ToArray();
        Count.Text = $"{rows.Length:N0} of {setup.LibraryEntries.Count:N0} templates";
        Entries.ItemsSource = rows;
        Entries.SelectedItem = rows.FirstOrDefault(e => SetupTemplateService.LibraryPathComparer.Equals(e.Summary.FilePath, path))
            ?? rows.FirstOrDefault();
        if (Selected != null) Entries.ScrollIntoView(Selected);
        DisplaySelection();
    }

    private void SelectionChanged(object? sender, SelectionChangedEventArgs args) => DisplaySelection();

    private void DisplaySelection()
    {
        if (_setup == null) return;
        DetailsScroll.ScrollToHome();
        EntryName.Text = Selected?.Summary.Name ?? (_setup.LibraryEntries.Count == 0
            ? "No templates in this library" : "No matching templates");
        EntryScope.Text = Selected == null ? "" : Selected.ScopeLabel + (Selected.Duplicate ? "  ·  Duplicate ID" : "");
        EntryDetails.Text = Selected?.Details ?? (_setup.LibraryEntries.Count == 0
            ? "Import a template or save one from your draft." : "Try a different scope or clear the search.");
        UpdateActions();
    }

    internal void ReloadLibrary() => Reload(Selected?.Summary.FilePath);
    private async void Refresh(object? sender, RoutedEventArgs args) => await _setup!.ScanLibraryAsync();

    private async void ShowIssues(object? sender, RoutedEventArgs args) => await _setup!.ShowLibraryIssuesAsync(this);

    private async void OpenFolder(object? sender, RoutedEventArgs args)
    {
        try
        {
            var folder = Directory.CreateDirectory(_setup!.TemplatesDirectory);
            if (!await Launcher.LaunchDirectoryInfoAsync(folder))
                throw new IOException($"Could not open '{folder.FullName}'.");
        }
        catch (Exception ex)
        {
            await TemplatePromptDialogs.ShowMessageDialogAsync(this, "Open Folder Failed",
                "Could not open the template library folder", ex.Message, isError: true);
        }
    }

    private async void Import(object? sender, RoutedEventArgs args)
    {
        if (await _setup!.ImportTemplateAsync(this) is not { } path) return;
        Search.Text = "";
        Filter.SelectedIndex = 0;
        Reload(path);
    }

    private async void Rename(object? sender, RoutedEventArgs args) => await EditSelectedAsync(async selected =>
    {
        var original = _setup!.ExportLibraryTemplate(selected);
        var metadata = await TemplatePromptDialogs.ShowRenameTemplateDialogAsync(this, selected);
        if (metadata == null || !_setup!.CanEditTemplates) return;
        CheckFile(selected, original);
        var updated = _setup.RenameLibraryTemplate(selected, metadata.Name, metadata.Description, metadata.Author, metadata.Tags);
        _setup.ReportTemplateAction($"Renamed library template to “{updated.Name}”.");
    });

    private async void Delete(object? sender, RoutedEventArgs args) => await EditSelectedAsync(async selected =>
    {
        var original = _setup!.ExportLibraryTemplate(selected);
        if (!await TemplatePromptDialogs.ShowConfirmDeleteDialogAsync(this, selected) || !_setup!.CanEditTemplates) return;
        CheckFile(selected, original);
        _setup.DeleteLibraryTemplate(selected);
        _setup.ReportTemplateAction($"Deleted “{selected.Name}” from the library.");
    });

    private async void Export(object? sender, RoutedEventArgs args) => await EditSelectedAsync(async selected =>
    {
        string json = _setup!.ExportLibraryTemplate(selected);
        var file = await _setup.PickTemplateOutputAsync(this,
            TemplatePromptDialogs.BuildSaveTemplatePickerOptions("Export Selected Template", selected.Name));
        if (file == null || !_setup.CanEditTemplates) return;
        await TemplatePromptDialogs.WriteStorageFileUtf8Async(file, json);
        _setup.ReportTemplateAction($"Exported “{selected.Name}” to {file.Name}.");
    });

    private void CheckFile(SetupTemplateSummary selected, string original)
    {
        if (original != _setup!.ExportLibraryTemplate(selected))
            throw new IOException("The file changed during confirmation. Check the refreshed entry before trying again.");
    }

    private async Task EditSelectedAsync(Func<SetupTemplateSummary, Task> action)
    {
        if (!_setup!.CanEditTemplates || Selected is not { Summary: var selected }) return;
        try { await action(selected); }
        catch (Exception ex)
        {
            _setup.RefreshUserTemplates();
            await TemplatePromptDialogs.ShowMessageDialogAsync(this, "Template Library",
                $"Could not update “{selected.Name}”", ex.Message, isError: true);
        }
        Reload(selected.FilePath);
    }

    private void Review(object? sender, RoutedEventArgs args)
    {
        if (Selected != null) Close(new TemplateChoice(TemplateAction.Review, Selected.Summary));
    }

    private void OpenDraft(object? sender, RoutedEventArgs args) => Close(new TemplateChoice(TemplateAction.OpenFile));
    private void SaveDraft(object? sender, RoutedEventArgs args) => Close(new TemplateChoice(TemplateAction.SaveFile));
    private void Dismiss(object? sender, RoutedEventArgs args) => Close();
}
