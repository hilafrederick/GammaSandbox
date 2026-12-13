using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

// A review has two destinations. Keep relative amounts in the editor snapshot.
// The normalized preparation is authoritative for the eventual live effect.
internal sealed record TemplateReview(SetupTemplateApplyResult Result, ExperimentSetupSnapshot Draft,
    PreparedConfiguration Live, ResultReview Prompt)
{
    internal static async Task<TemplateReview?> PrepareAsync(Window owner, MainViewModel source,
        MainViewModel live, SetupTemplateDocument document, string? legacyDetectorJson = null)
    {
        var candidate = source.CreateConfigurationWorkingCopy();
        if (legacyDetectorJson != null)
        {
            // The dedicated legacy loader also restores in-well placement and detects
            // edited presets. Scoped Detector imports deliberately leave Source alone.
            candidate.LoadDetectorConfiguration(legacyDetectorJson);
            document.Detector!.DetectorEdited = candidate.CreateConfigurationSnapshot().DetectorEdited;
        }
        var conflicts = candidate.AnalyzeTemplateMaterialConflicts(document);
        var options = new SetupTemplateApplyOptions { CommitChanges = false };
        if (conflicts.HasConflicts)
        {
            var choice = await TemplatePromptDialogs.ShowMaterialConflictDialogAsync(owner, document, conflicts);
            if (choice == null) return null;
            options.ConflictResolution = choice.Value;
            options.MaterialMergeMode = TemplateMaterialMergeMode.MergeWithWorkspace;
        }

        var review = Prepare(candidate, source, live, document, options, out var result);
        if (review == null)
            await TemplatePromptDialogs.ShowMessageDialogAsync(owner, "Template Apply Failed",
                $"Could not apply \"{document.Name}\"", result.ErrorMessage ?? "Check the template settings.", isError: true);
        return review;
    }

    internal static TemplateReview? Prepare(MainViewModel candidate, MainViewModel source, MainViewModel live,
        SetupTemplateDocument document, SetupTemplateApplyOptions options, out SetupTemplateApplyResult result)
    {
        if (!candidate.IsWorkingCopy || ReferenceEquals(candidate, source) || ReferenceEquals(candidate, live))
            throw new ArgumentException("Template review requires a disposable working copy.", nameof(candidate));

        // The service's CommitChanges flag does not protect its target. Merge into a snapshot
        // and reconstruct only on the disposable copy, including any fitted environment.
        var before = source.CreateConfigurationSnapshot();
        var merged = new SetupTemplateService().ApplyToSnapshot(candidate.CreateConfigurationSnapshot(), document, options);
        result = merged.Result;
        if (!result.Succeeded || merged.UpdatedSnapshot == null) return null;
        candidate.ApplyConfigurationSnapshot(merged.UpdatedSnapshot);
        var draft = candidate.CreateConfigurationSnapshot();
        var prepared = live.PrepareConfiguration(candidate);
        if (prepared.Impact is not { } impact)
        {
            var errors = prepared.Issues.Select(issue => $"{issue.Section} · {issue.Message}").ToArray();
            result = new SetupTemplateApplyResult
            {
                ErrorMessage = string.Join("\n", errors), ValidationErrors = errors,
                MaterialResolutions = result.MaterialResolutions, RemappedMaterialIds = result.RemappedMaterialIds
            };
            return null;
        }

        bool inSetup = source.IsWorkingCopy;
        var heading = $"{TemplatePromptDialogs.FormatScopeLabel(document.Scope)}  ·  {document.Name}";
        var prompt = ResultReview.Configuration(live, prepared, heading);
        var details = new List<string>();
        if (document.Scope == SetupTemplateScope.FullSetup)
            details.Add("Covers Source, Detector, Environment, Materials & Media, Acquisition & MCA and Physics.");
        if (inSetup)
        {
            var changes = draft.CompareConfiguration(before);
            details.Add(changes.Sections.IsEmpty ? "No changes to the draft." :
                ResultReview.Describe(source, draft, new(changes, default)));
            details.Add(impact.Changes.Sections.IsEmpty ? "Matches the current setup." :
                "On Save, including prior edits  ·  " + ResultReview.Sections(impact.Changes));
            prompt = prompt with
            {
                Confirm = "Use in draft", Destructive = false, OfferExport = false,
                Consequence = "Only the draft changes now.\nOn Save  ·  " + prompt.Consequence
            };
        }
        else if (prompt.Details.Length > 0) details.Add(prompt.Details);

        if (result.AdjustedSourceStandoffMm != null)
            details.Add("Fitted for clearance by adjusting the source standoff.");
        details.AddRange(MaterialChanges(document, result, before, draft, prepared.Candidate!));
        return new(result, draft, prepared, prompt with { Details = string.Join("\n", details) });
    }

    private static IEnumerable<string> MaterialChanges(SetupTemplateDocument document, SetupTemplateApplyResult result,
        ExperimentSetupSnapshot before, ExperimentSetupSnapshot draft, ExperimentSetupSnapshot normalized)
    {
        foreach (var material in result.MaterialResolutions)
        {
            string action = material.Action switch
            {
                MaterialResolutionAction.ImportedAsCopy => $"Imported copy  ·  {material.OriginalId} → {material.ResolvedId}",
                MaterialResolutionAction.KeptExisting => $"Keep existing  ·  {material.OriginalId}",
                MaterialResolutionAction.OverwroteExisting => $"Overwrite  ·  {material.OriginalId}",
                MaterialResolutionAction.MatchedIdentical => $"Identical  ·  {material.OriginalId}",
                _ => $"Use definition  ·  {material.ResolvedId}"
            };
            yield return $"{action}  ({material.ResolvedName})";
            var incoming = document.CustomMaterials.FirstOrDefault(m => m.Id == material.OriginalId);
            if (incoming is { IsNormalized: false } && material.Action is not
                    (MaterialResolutionAction.KeptExisting or MaterialResolutionAction.MatchedIdentical))
                yield return Normalization(incoming, material.ResolvedId);
        }
        foreach (var pair in result.RemappedMaterialIds)
        {
            var uses = References(draft, pair.Value).ToArray();
            if (uses.Length > 0)
                yield return $"Incoming references  ·  {pair.Key} → {pair.Value}  ({string.Join(", ", uses)})";
        }
        foreach (var old in before.CustomMaterials.Where(m => draft.CustomMaterials.All(d => d.Id != m.Id)))
            yield return $"Removed definition  ·  {old.Id}  ({old.Name})";
        foreach (var material in draft.CustomMaterials.Where(m => !m.IsNormalized))
            yield return Normalization(material, material.Id);

        string Normalization(CustomMaterialDefinition input, string id)
        {
            var saved = normalized.CustomMaterials.First(m => m.Id == id);
            string composition = string.Join(", ", saved.Elements.Select(e => $"{e.ElementSymbol} {e.MassFractionPercent:G8}"));
            return $"Normalize {id}  ·  Relative total {input.TotalFractionPercent:G10} → {composition} wt%";
        }
    }

    private static IEnumerable<string> References(ExperimentSetupSnapshot draft, string id)
    {
        if (draft.MatrixMaterial == id) yield return "Source matrix";
        if (draft.ContainerWallMaterial == id) yield return "Container wall";
        if (draft.EncapsulationBodyMaterial == id) yield return "Encapsulation body";
        if (draft.EncapsulationWindowMaterial == id) yield return "Encapsulation window";
        if (draft.EncapsulationPlugMaterial == id) yield return "Encapsulation plug";
        if (draft.EncapsulationBackingMaterial == id) yield return "Encapsulation backing";
        if (draft.DetectorMaterial == id) yield return "Detector crystal";
        if (draft.WindowMaterial == id) yield return "Detector window";
        if (draft.WellLinerMaterial == id) yield return "Well liner";
        if (draft.OpticalWindowMaterial == id) yield return "Optical window";
        if (draft.EnvironmentShieldMaterial == id) yield return "Shield";
        if (draft.EnvironmentTinLinerMaterial == id) yield return "Tin liner";
        if (draft.EnvironmentCopperLinerMaterial == id) yield return "Copper liner";
        if (draft.EnvironmentTableMaterial == id) yield return "Table";
        if (draft.EnvironmentWallMaterial == id) yield return "Wall";
        foreach (var item in draft.EnvironmentCustomObjects.Where(o => o.MaterialId == id)) yield return item.Name;
    }
}
