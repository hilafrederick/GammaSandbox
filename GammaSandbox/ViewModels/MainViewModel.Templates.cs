using System.Collections.Generic;
using GammaSandbox.Models;
using GammaSandbox.Services;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    private readonly SetupTemplateService _setupTemplateService = new();

    /// <summary>
    /// Exports either a full setup or an isolated configuration scope as a versioned <see cref="SetupTemplateDocument"/>.
    /// </summary>
    public SetupTemplateDocument ExportSetupTemplate(
        SetupTemplateScope scope,
        string name,
        string? description = null,
        string? author = null,
        IEnumerable<string>? tags = null)
        => _setupTemplateService.CreateFromViewModel(this, scope, name, description, author, tags);

    /// <summary>
    /// Analyzes bundled custom materials in <paramref name="template"/> against the current workspace library.
    /// </summary>
    public MaterialConflictAnalysis AnalyzeTemplateMaterialConflicts(SetupTemplateDocument template)
        => _setupTemplateService.AnalyzeMaterialConflicts(CustomMaterials, template);

    /// <summary>
    /// Applies a setup template onto this view model using transactional commit (live view model) or verified working-copy update.
    /// </summary>
    public SetupTemplateApplyResult ApplySetupTemplate(
        SetupTemplateDocument template,
        SetupTemplateApplyOptions? options = null)
        => _setupTemplateService.ApplyToViewModel(this, template, options);

    /// <summary>
    /// Exports and persists a template into the app-managed template library directory (or an explicit override directory).
    /// </summary>
    public (SetupTemplateDocument SavedDocument, string FilePath) SaveSetupTemplateToLibrary(
        SetupTemplateScope scope,
        string name,
        string? description = null,
        string? author = null,
        IEnumerable<string>? tags = null,
        string? templatesDirectory = null)
    {
        var doc = ExportSetupTemplate(scope, name, description, author, tags);
        return _setupTemplateService.SaveToLibrary(doc, templatesDirectory);
    }

    /// <summary>
    /// Exports and saves a setup template to a user-chosen file path.
    /// </summary>
    public void SaveSetupTemplateToFile(
        SetupTemplateScope scope,
        string name,
        string filePath,
        string? description = null,
        string? author = null,
        IEnumerable<string>? tags = null)
    {
        var doc = ExportSetupTemplate(scope, name, description, author, tags);
        _setupTemplateService.SaveToFile(doc, filePath);
    }

    /// <summary>
    /// Loads a setup template (or legacy <c>detector.json</c>) from disk and applies it onto this view model.
    /// </summary>
    public SetupTemplateApplyResult LoadSetupTemplateFromFile(
        string filePath,
        SetupTemplateApplyOptions? options = null,
        bool allowLegacyDetectorJson = true)
    {
        var doc = _setupTemplateService.LoadFromFile(filePath, allowLegacyDetectorJson);
        return ApplySetupTemplate(doc, options);
    }
}
