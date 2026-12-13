# Experiment Setup framework

The [window](../GammaSandbox/Views/ExperimentSetupDialog.axaml) owns one draft and one set of six editors. The strip presents the existing `TabItem` headers above both panes. `EditorContent` presents the selected content. Keep editors in the original name scope and logical tab tree. Walk the tab's logical descendants for validation, including collapsed and inactive sections. Use `Distinct()` when walking the full window because the presenter can expose a second path to the same control.

## Navigation and sizing

- Ctrl+1 through Ctrl+6 select Source, Detector, Environment, Acquisition & MCA, Materials & Media and Physics. The shell and dialog share `SectionShortcuts`. Ctrl+Tab and Ctrl+Shift+Tab follow visual order. Ctrl+F reveals the current searchable library.
- F6 moves focus between the editor and preview. In compact mode it switches the visible pane. Hide preview keeps the wide editor open. Pin geometry takes precedence over every section's details.
- [Pane layout](../GammaSandbox/Views/ExperimentSetupDialog.Panes.cs) measures the space inside the window margins. Splitting requires 720 DIP for the editor, an 8 DIP divider and 440 DIP for the context column. Including the margins this fits a 1200 DIP window. Smaller widths show one pane. Below 720 DIP the editor can scroll horizontally. The templates row, tab strip and footer remain outside the form scroll area.
- Pane width, wide-layout visibility, pin, geometry mode and disclosure choices belong to the live view model's window session through weak tables. Cameras live on the two preview controls for the life of the dialog. Switching sections, hiding the pane or changing modes keeps those controls mounted. A new dialog frames the current experiment. Only the explicit Reset view action or existing geometry framing rules should reset a camera.

## Adding context

Extend `SectionDetails(SetupSection)` in the pane partial. Return a `SectionPreview` with a title and ordered `ContextRow` label/value pairs for a read-only summary. Return `null` for the existing geometry controls. The host handles pinning, scroll position, wrapping and updates after selection and validation. It reuses the visible content when the rows are unchanged. For an interactive editor, give the control its own compiled data type and mount it in `SectionContext`, leaving `GeometryPreviewPane` intact.

Read proposed values from `_workingViewModel` and applied acquisition or spectrum metadata from `_liveViewModel`. Suppress draft projections that depend on invalid fields. Use existing model calculations and the prepared impact. Keep this read path free of mutation, normalization, template scans and candidate cloning.

- Source, Detector and Environment default to geometry. Route future geometry actions to the existing preview instances.
- Materials lists stored references, including inactive assignments. Use the selected library entry. Browsing must remain independent of assignment.
- [Acquisition](../GammaSandbox/Views/ExperimentSetupDialog.Acquisition.cs) uses the validated impact to choose the start of the next increment. The live and draft [increment editors](../GammaSandbox/Views/IncrementEditor.axaml) inherit separate data contexts. Look up the two inputs inside `LiveIncrement` or `DraftIncrement`. They retain their property tags in the logical tree. Avalonia supplies the numeric text when that control first initializes.
- [Physics](../GammaSandbox/Views/ExperimentSetupDialog.Physics.cs) adds the applied column to comparison rows. A missing spectrum, an unknown applied value and an explicit disabled process are distinct states. The editor keeps the recorded details available in compact mode and when geometry is pinned. The footer timing link reveals the policy editor. The displayed warning uses the recorded cutoff.

## Registering an editor and a problem target

1. Keep the named section tab, for example `DetectorTab` for `SetupSection.Detector`. Use the property path as the editor's `Tag`, such as `CoeffA` or `SelectedCustomObject.HeightMm`. Keep the compiled binding on the input. The validation pass uses the tag to check raw text even if the property setter never ran.
2. Return a `ConfigurationIssue` with the matching section and property. Supply `MaterialId` or `CustomObjectId` for a repeated inspector. Use the stored ID even when the label changes. Only blocking issues belong in this list. Keep advisories and file notifications separate from the Save decision.
3. [Presentation](../GammaSandbox/Views/ExperimentSetupDialog.Presentation.cs) resolves applicable fields within that section. If multiple modes share a tag, only the active mode is eligible. Map aggregate or derived properties to their corrective control in `FindIssueField`. For example, a clash targets the selected object's X position. A rejected physics setter supplies its caller's property name. Do not change an emission or geometry mode just to reveal an issue.
4. Use `ShowSettingsIssue` for problem links. It returns to the editor, selects the section and record, clears a filter only if it hides the material, waits for rebinding and then calls `RevealField`. This opens the enclosing disclosures, scrolls and focuses. For other links, select the section first and use `RevealField` with the known editor. Give new collapsible cards a stable name and register their expansion with `Remember` in `InitializeSettingsPresentation`. Automatic reveal uses `RevealDisclosure` so it cannot overwrite a user's stored choice.
5. For a numeric field reused by several records, extend `InputOwner` and the membership check in the [input partial](../GammaSandbox/Views/ExperimentSetupDialog.Input.cs). Rejected text belongs to a specific draft row and property. A replaced record with a reused ID must start with its own values. Test equal values on successive records, an inactive row and returning to correct the input.

## Transactions and verification

[Close handling](../GammaSandbox/Views/ExperimentSetupDialog.Navigation.cs) compares with the opening draft, including palette edits, unfinished input and rejected physics changes. Search, navigation and camera state alone do not trigger a prompt. Explicit Cancel discards the draft. Esc and window close dismiss a popup first and offer Keep editing or Discard changes for unsaved edits. Files already written to disk survive Cancel. Save and Review changes share the [prepared configuration and result protection](gui-acquisition-impact.md).

Run `dotnet run --project tests/ExperimentSetupTransactionalRegression -- --setup-framework` for the focused checks. Use `--gui-stage4a <fresh-directory>` instead of `--setup-framework` for captures. The [fixture](../tests/ExperimentSetupTransactionalRegression/SetupFrameworkRegression.cs) exercises both themes with opposite geometry palettes, the minimum and default client sizes, a reduced 680 × 480 client, a paused run, invalid inputs, keyboard focus, review, discard and reopening.
