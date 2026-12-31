# Acquisition state and Setup changes

Stage 2A · 13 December 2026

## Read the next bounded command

Read [`AcquisitionState`](../GammaSandbox/ViewModels/MainViewModel.CommittedRuns.cs) on the **live** `MainViewModel`. The Setup working copy has its own editable inputs and no recorded spectrum. A worker failure's retained count describes that failure only.

| Member | Meaning |
|---|---|
| `RetainedHistories`, `ScoredHits` | Current spectrum totals. A bounded run publishes completed chunks. Continuous mode reports the displayed playback position, excluding queued work. |
| `PendingTargetHistories`, `RemainingHistories` | Stored cumulative target and its nonnegative difference from the retained count. Both are null without a stored target. Always check `NextAction` for eligibility. |
| `IncrementHistories`, `RequestedSeconds` | The editable next increment and, in time mode, the requested seconds. A pending eligible target takes precedence. |
| `NextAction` | `Run` starts from zero, `Add` accumulates, `Resume` finishes an eligible target, `Stop` means an operation is active, and `Blocked` carries the existing command's `BlockedReason`. This describes MCA, independent of workspace-specific key routing. |
| `StartHistories`, `RequestedHistories`, `NextTargetHistories` | Starting offset, work to request and cumulative destination. Stop and Blocked have no next destination. Time requests use the existing acquisition clock at the starting offset. |
| `IsSpectrumStale`, `ReplacesSpectrum` | The first reports the physics flag or provenance mismatch. The second identifies a fresh bounded run replacing retained histories, including a configuration mismatch without a physics change. |

With 30,000 toward 100,000, editing the increment to 7,000 leaves Resume at 70,000 more. After completion, Add targets 107,000. A stop before the first chunk can leave Resume available with no spectrum and `CanContinue == false`. A direct physics edit can leave the stored target intact and ineligible. The command and projection share `PlanBoundedRun`. During work the projection returns Stop without copying the configuration. Bind to notifications or read on command, avoiding repeated polling.

## Prepare and apply a change

Use a disposable working copy when proposing edits to live settings. Never apply a template to the live model to obtain a preview. The template service can modify its target even with `CommitChanges = false`.

```csharp
var draft = live.CreateConfigurationWorkingCopy();
draft.RoiBackgroundWidthChannels += 3;
var prepared = live.PrepareConfiguration(draft);
if (prepared.Impact is { } impact)
{
    // Inspect impact. Commit only after the caller has decided to apply it.
    prepared.Commit();
}
// On rejection, prepared.Issues identifies the fields and prepared.Impact is null.
```

- [Preparation](../GammaSandbox/ViewModels/MainViewModel.Transaction.cs) checks draft validation, normalizes materials on an isolated copy, validates that copy and compares its captured snapshot with the live configuration. A retained time-mode increment uses the live clock offset for comparison. The two palettes are separate from the experiment snapshot. A rejected draft publishes neither settings nor colors.
- [`ConfigurationImpact`](../GammaSandbox/ViewModels/ConfigurationImpact.cs) separates `Changes` from the resources in `Before`. `Changes.Sections` uses stable `SetupSection` values. `Effect` gives the strongest consequence. Use the individual clear flags for spectrum, ROIs, recorded events, checkpoint and target. Recorded events include event zero and exclude the overlay. `Rebroaden` and `RecalculateRois` describe work on retained data. A reset suppresses both. `RefreshExpectedLines` also covers resets that refresh acquisition totals.
- `PreviewDirectPhysicsChange` describes the [direct setter](../GammaSandbox/ViewModels/PhysicsSettings.cs). It leaves applied metadata and counts in place, invalidates continuation and clears events. Transactional physics edits take the spectrum invalidation path. When no spectrum exists, that path can clear recorded events while keeping pre-acquisition ROI windows and a pending target.
- [Setup](../GammaSandbox/Views/ExperimentSetupDialog.Presentation.cs) validates actual editor text and bound values. `PendingImpact` is null while invalid, busy or awaiting validation. The existing validation interval coalesces edits. A valid unchanged draft reuses its prepared candidate. Save synchronously checks all editors again and commits the resulting preparation. Call `RefreshValidation()` before reading the preview from a synchronous handler or test.
- A preparation captures the candidate at that moment. Later edits to the draft cannot alter it. `Commit()` checks the live edit lock, compared settings, retained inventory and changed palettes. For an asynchronous review, revalidate the current editors, draft and live result identity after the wait. Equal totals alone cannot establish result identity. See [Experiment Setup and Save behavior](gui-setup-framework.md).

The existing environment accessory and template paths that explicitly allow geometry warnings retain that exception. Ordinary Save remains strict. See the [GUI baseline](gui-baseline.md) and [GUI verification report](gui-verification.md) for the test entry points and measured outcomes.
