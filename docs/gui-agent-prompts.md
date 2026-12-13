# GammaSandbox GUI startup prompts

[Implementation plan](gui-implementation-plan.md) · [Progress and handoff](gui-implementation-status.md)

## How to use these prompts

Use **one new chat per numbered or lettered stage**. Use **Continue chat** for fixes or unfinished work in that same stage. The original eight plan phases become 15 focused sessions. The first five sessions, through **2C**, deliver the first milestone.

1. Open the same GammaSandbox project and working directory each time. The original checkout is `D:\dev-hub\avalonia\GammaSandbox`. Local changes and new documents are only available in a different checkout after they have been carried over.
2. Paste **one** prompt. The reusable prompt below is enough for all 15 sessions. The individual prompts further down let you pick a stage explicitly. No previous messages or screenshots are required.
3. Work sequentially. Several stages change the same Avalonia views, commands and tests. Once a stage is Done, open a new chat and paste the reusable prompt again. If an agent pauses in the middle of a stage, use the continuation or recovery prompt.

### New chat — start or resume the next stage

```text
Implement the next GammaSandbox GUI stage in this checkout. Read docs/gui-agent-prompts.md under “Execution rules” and docs/gui-implementation-status.md. Select the first row that is not Done, starting with 0. Read its exact stage prompt in docs/gui-agent-prompts.md and the relevant sections of docs/gui-implementation-plan.md. Execute only that stage, including code, tests, visual checks where applicable, and the written handoff. Resume existing work if present. Fix issues you find within scope. Stop after the stage and tell me whether to continue this chat or open a new one, with the next exact prompt. If all rows are Done, report completion.
```

### Continue chat — finish or correct the current stage

```text
Continue the same GammaSandbox GUI stage in this chat. Recheck the current diff, the stage acceptance criteria and the latest handoff. Finish outstanding work, fix any regressions introduced by this stage, rerun the relevant checks, and update docs/gui-implementation-status.md. Preserve unrelated edits. Do not start the next stage. Report what remains unverified and give me the next prompt.
```

### New chat — recover after context loss or interruption

```text
Recover the interrupted GammaSandbox GUI stage. Read the Execution rules and matching stage prompt in docs/gui-agent-prompts.md, the handoff in docs/gui-implementation-status.md and the relevant parts of docs/gui-implementation-plan.md. Inspect git status, staged and unstaged diffs, relevant untracked files and recent commits. Reconcile the tracker with the actual checkout, including work completed after the last note. Resume the earliest unfinished stage from the first missing acceptance criterion. Preserve completed work and unrelated changes. Implement, test, update the handoff and stop at this stage boundary.
```

## Execution rules

These rules apply to every stage prompt. Treat the prompt text as an implementation assignment. Read the requested stage and the matching parts of [the plan](gui-implementation-plan.md), including **Implementation boundaries**, **Verification** and the relevant acceptance criteria. Use the current repository as the source of truth for existing behavior. The examples and baseline revision in the design are starting points.

**At the start**

- Check applicable repository instructions, the working directory, current revision, Git status, relevant local changes and [the handoff](gui-implementation-status.md). Inspect code and tests before editing. Reuse equivalent work already present. If a prerequisite is incomplete, verify which parts are actually missing. Avoid repeating completed stages or overwriting uncommitted work.
- Update the row to **In progress** and identify the active stage under Current handoff. Work through implementation and verification. Make reasonable implementation choices within scope. Keep the record current at meaningful checkpoints if the work is long.

**During implementation**

- Preserve the four workspaces and six Setup sections. Reuse Avalonia compiled bindings, theme resources, stable section and catalog IDs, existing validation and working-copy transactions. Keep visual preferences outside scientific snapshots. Make changes incrementally and respect existing names, validation tags, logical trees, keyboard focus and handlers until their dependents migrate.
- Preserve Geant4 transport, RNG and checkpoints, acquisition and timing semantics, numerical analysis, material normalization, saved IDs, template and report formats, and independent palettes. Keep explicit UI behavior changes in the plan. If the plan and code disagree about results, characterize the actual behavior with a test before deciding what the UI should say. Record any deviation.
- Exercise isolated test instances and disposable files. Leave a user's open experiment, template library, saved reports, existing distributions and unrelated edits alone. Avoid reset, cleanup of unrelated files, automatic baseline regeneration, and unrelated refactoring. Keep changes local. Commit, publish, push or install only when requested.

**Verification and handoff**

- Build with `dotnet build GammaSandbox/GammaSandbox.csproj -c Release`. The solution contains only the application. The regression projects are standalone executables. Run each named project from the repository root with `dotnet run --project tests/PROJECT`, replacing PROJECT with its directory name. Append switches after a second `--`. For example, `dotnet run --project tests/SettingsAcquisitionRegression -- --render`. Inspect each project's entry point for prerequisites and side effects. Run additional focused tests if you touch other paths.
- Add or extend tests for the changed behavior, including cancellation or invalid input where applicable. Update UI assertions deliberately when a requested interaction changes. Do not weaken scientific checks to obtain a pass. Distinguish baseline failures, new failures, skips and unrun tests. Check the changed UI at current minimum and default sizes in light and dark appearances. Inspect actual renders or a separate test window when available. Report any unavailable environment or desktop checks honestly.
- Review the resulting diff and run `git diff --check`. Include new untracked work in the review. Update the tracker row, Current handoff and Stage notes with changed files, commands and results, evidence paths, unresolved issues, and the next action. Use **Done** for implemented work with required checks passed, **In progress** for unfinished work and **Blocked** for a concrete unmet dependency. Record optional checks deferred to stage 7 separately. If blocked, complete independent work first.
- End with a short summary, test evidence and remaining risks. On success, name the next stage and give the reusable new-chat prompt. On unfinished work, give a precise same-chat continuation prompt. If the context is exhausted, direct the user to the new-chat recovery prompt. Stop after one stage. After stage 7, give the release verdict instead of another startup prompt.

## Individual startup prompts

Each block below is ready to paste by itself into a **new chat** in the same checkout. The IDs follow the Delivery table in the implementation plan. Work down the list.

### Stage 0 — New chat — Establish the baseline

```text
Execute GammaSandbox GUI stage 0 only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read Findings, Shared behavior and Verification in docs/gui-implementation-plan.md.

Establish a reproducible pre-change baseline. Inspect the existing Avalonia window, Setup dialog, command routes, views and regression harnesses. Extend the existing fixtures or add focused characterization tests where coverage is missing. Cover idle, paused, streaming, tracing, invalid drafts and a controlled worker failure. Record which entry points apply immediately and which buffer changes. Compare outcomes for ROI background, resolution, seed, physics, quick presets and template loads, including counts, tracks, pending targets and Cancel. Capture representative layouts and record repeatable performance checks.

Run EngineStartupRegression, ExperimentSetupTransactionalRegression, SettingsAcquisitionRegression with --render, SetupTemplateRegression and WorkerDiagnosticsRegression. Record baseline findings and evidence in docs/gui-baseline.md. Keep shipped behavior unchanged. Hand off to stage 1.
```

### Stage 1 — New chat — Fix inconsistencies

```text
Implement GammaSandbox GUI stage 1 only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read the baseline and the Findings, Menus and Worker Logs sections in docs/gui-implementation-plan.md.

Unify the five result exports in File and the MCA flyout using shared enablement and handlers. Verify actual shortcuts and exactly one execution per gesture. Preserve workspace-specific F5 and global Stop. Limit F6 to MCA and plot shortcuts to the relevant focus context. Correct CPU-thread guidance in Help and replace internal detector summary names with accurate dimensional labels. Surface the latest worker failure with phase, available exit code, report path, Open report and Copy summary. Handle missing reports and intentional cancellation. Keep the full log redesign for stage 6.

Extend and run EngineStartupRegression, ExpectedLinesRegression, ExperimentSetupTransactionalRegression and WorkerDiagnosticsRegression. Verify export availability with the analysis pane collapsed, editor focus, and failure details after a subsequent operation. Hand off to 2A.
```

### Stage 2A — New chat — Predict the impact of changes

```text
Implement GammaSandbox GUI stage 2A only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Use Shared behavior and MCA Spectrum in docs/gui-implementation-plan.md plus the baseline.

Build read-only acquisition state and a typed change summary shared by preview and commit. Inspect MainViewModel.Transaction.cs, MainViewModel.CommittedRuns.cs, MainViewModel.cs, PhysicsSettings.cs and validation. Expose retained counts, pending target, remaining histories and the exact next action without parsing status text. Prepare and validate a normalized candidate clone before publishing any live state or colors. Preserve precise comparisons and existing transport behavior. Distinguish view-only, next request, ROI recalculation, supported rebroadening, stale data and actual resets. Cover mixed edits, unparsed fields, direct versus transactional physics changes and unchanged snapshots. Avoid repeatedly cloning on each timer tick.

Prove prediction matches actual commit and rejection leaves the live state unchanged. Run SettingsAcquisitionRegression, ExperimentSetupTransactionalRegression, PhysicsConfigurationRegression and PhysicalAcquisitionRegression. Document the API and hand off to 2B for presentation and command routing.
```

### Stage 2B — New chat — Protect existing results

```text
Implement GammaSandbox GUI stage 2B only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read Shared behavior, MCA Spectrum, Menus and User Templates in docs/gui-implementation-plan.md. Reuse the stage 2A comparison and acquisition state.

Show the real pending target, retained and remaining histories, and Run, Add or Resume behavior. Surface impact in the Setup footer and provide a single review before destructive actions. Cover Save, quick presets, opening or dropping a file, startup loading when applicable, explicit clears, trace replacement, incompatible acquisition and the transition from a pending bounded target to Continuous. Keep safe actions fast. Offer export when applicable and return to review after export. Never treat successful export as permission to clear. Recheck locks and candidate freshness before applying. Keep the original draft and results intact on cancellation, failed export or validation failure.

Extend and run SettingsAcquisitionRegression, EngineStartupRegression, SetupTemplateRegression, ExperimentSetupTransactionalRegression and ContinuousRenderingRegression. Verify paused and zero-retained cases, editing the next increment while paused, and busy-state changes during review. Hand off to 2C.
```

### Stage 2C — New chat — Simplify User Templates

```text
Implement GammaSandbox GUI stage 2C only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read User Templates and Experiment Setup in docs/gui-implementation-plan.md and GammaSandbox/data/examples/USER_MODELS.md.

Replace the two-row template area with the compact scope-aware toolbar, responsive overflow and searchable manager. Preserve all seven template scopes, metadata, library operations, duplicate and corrupt file handling, legacy detector JSON, scoped file commands and portable paths. Distinguish immediate disk writes from edits requiring Save. Review differences, material conflicts, remapped IDs and fitted standoff on a disposable clone. CommitChanges=false can still mutate its target. Never preview against the active draft or live model. Keep full-setup impact visible from every tab. Cache scans and refresh deliberately. Retire duplicated buttons only after replacements work.

Run SetupTemplateRegression, CustomMaterialsRegression, ExperimentSetupTransactionalRegression and SettingsAcquisitionRegression with --render. Exercise empty and large libraries, invalid drafts, both drop targets, cancellation and busy locks. Recheck stages 1 through 2B as the first milestone. Report readiness and hand off to 3A.
```

### Stage 3A — New chat — Main window and complete menu bar

```text
Implement GammaSandbox GUI stage 3A only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Use the complete Menus table, Command routing and keyboard, and Shared shell and presentation in docs/gui-implementation-plan.md as the specification.

Implement File, Source, Detector, Environment, Acquisition, Physics, View and Help with their specified sub-options. Reuse command definitions across menus, toolbars, flyouts and shortcuts. Generate preset groups from actual loaded catalogs and runtime choices by stable ID, including all detector families, independent photon sources, enclosures and accessories. Remove duplicate mixture entries. Preserve shortcuts and test proposed additions for conflicts. Keep Stop available across workspaces. Improve status, warning links, tab labels, vector icons, appearance controls, layout restoration and compact behavior. Route risky mutations through 2B. Make View entries functional as their corresponding workspace features land. Record exact follow-ups for later stages instead of shipping dead controls.

Run EngineStartupRegression, DetectorLibraryRegression, SourceStateSyncRegression, PhotonPresetRegression and ExperimentSetupTransactionalRegression. Test busy locks, keyboard focus, catalog fallback and export parity. Hand off to 3B.
```

### Stage 3B — New chat — MCA Spectrum and analysis

```text
Implement GammaSandbox GUI stage 3B only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read MCA Spectrum and Shared behavior in docs/gui-implementation-plan.md, docs/efficiency-reporting.md and docs/settings-and-reproducible-acquisition.md.

Build the responsive acquisition, series, cursor and plot layout using existing run state and commands. Keep the single CPU thread editor, supported overlays, split pane and zoom gestures. Distinguish retained progress, pending targets, simulated time and streaming speed. Improve empty and blocked states, dense labels, explicit peak selection, ambiguous matches, ROI and expected-line detail, compact and full columns, and analysis pane restoration. Keep manual bounds safe. Label uncertainty, normalization and FEPE versus Apparent versus Unavailable accurately. Preserve export data and existing numerical analysis. Expose completed actions in View.

Run AutoRoiRegression, ExpectedLinesRegression, SpectrumPlaybackRegression, ContinuousRenderingRegression, EngineStartupRegression and transactional efficiency checks. Inspect dense and ambiguous spectra, scrolling, resizing, collapsed exports and focus during streaming. Hand off to 4A.
```

### Stage 4A — New chat — Experiment Setup framework

```text
Implement GammaSandbox GUI stage 4A only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Use Experiment Setup → Window layout, Shared behavior and Implementation boundaries in docs/gui-implementation-plan.md.

Give all six tabs the full usable width above the resizable editor and context pane. Preserve the compact User Templates bar and add responsive hide, pin and editor/preview switching. Retain 2D and 3D camera state. Establish the section-specific content host for 4B–4D, keeping existing geometry usable throughout. Keep Save, Cancel and review reachable. Improve grouped validation, per-tab counts, stable section/field/object targeting, keyboard navigation, remembered disclosures and meaningful dirty-state checks including invalid text. Route Esc and window close correctly with open popups. Preserve scientific state and transactional isolation.

Run SettingsAcquisitionRegression with --render, ExperimentSetupTransactionalRegression and SetupTemplateRegression. Inspect all six tabs in minimum and default layouts, long names, mixed themes, collapsed errors and reopen behavior. Document how later editors register their context and focus targets. Hand off to 4B.
```

### Stage 4B — New chat — Source and Detector

```text
Implement GammaSandbox GUI stage 4B only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read the complete Source and Detector sections under Experiment Setup in docs/gui-implementation-plan.md and the preset catalog guide.

Improve Source emission and sample summaries, active mixtures, add versus replace behavior, independent lines and binned spectrum labeling. Preview pasted rows, errors, units and replacements atomically. Clarify source-relative coordinates, standoff and derived changes. Improve detector family, preset and Custom handling, topology-specific controls, human-readable summaries, compare and revert, resolution reference versus axis maximum, and supported response preview. Preserve the existing validation and scientific formulas. Reuse the shared draft, template and context mechanisms. Coordinate Fit source with 5A through a shared navigation action.

Run SourceStateSyncRegression, PhotonPresetRegression, DetectorLibraryRegression, CompositeFoilRegression where native support is available, and SettingsAcquisitionRegression with --render. Verify all detector families, hidden modes, rejected paste, family-switch cancellation and resolution-only retention. Hand off to 4C.
```

### Stage 4C — New chat — Environment and Materials & Media

```text
Implement GammaSandbox GUI stage 4C only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Use the Environment and Materials & Media editor sections of docs/gui-implementation-plan.md.

Organize enclosure, atmosphere, accessories and custom objects. Show fitted placement changes and generated objects. Consolidate six add-shape actions, improve the list and selected inspector, distinguish simulation enablement from preview visibility and route issues by stable object ID. Keep geometry solvers authoritative. Preserve searchable material browsing, read-only built-ins, draft relative amounts and effective percentage previews. Add Used by links, copyable IDs, hidden-selection feedback, and protections before deleting referenced definitions. Keep browsing independent of assignments. Make normalization and material conflict cancellation safe. Expose the selected object to the geometry views without duplicating model state.

Run EnvironmentCustomObjectsRegression, CustomMaterialsRegression, SetupTemplateRegression, ExperimentSetupTransactionalRegression and SettingsAcquisitionRegression with --render. Test an unselected overlapping object, cancelled fitting, unresolved references, invalid composition and unchanged transport on visibility toggles. Hand off to 4D.
```

### Stage 4D — New chat — Acquisition & MCA and Physics

```text
Implement GammaSandbox GUI stage 4D only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read the Acquisition & MCA and Physics editor sections in docs/gui-implementation-plan.md plus docs/physics-settings.md, docs/event-timing-and-pileup.md and docs/settings-and-reproducible-acquisition.md.

Reuse the increment editor with separate live and draft bindings. Present next request, pending target, evolving activity equivalents, channelization, axis maximum, bin width, ROI background and seed impact. Replace duplicate channel inputs with one numeric editor and preset flyout. Keep CPU threads in MCA. For Physics, compare requested versus applied values, explicitly handle unavailable metadata and constructor defaults, organize range cuts and overrides, and preserve timing and unsupported-combination warnings. Respect pinned geometry and show the correct tab context otherwise. Use recorded metadata and model calculations.

Run SettingsAcquisitionRegression with --render, PhysicsConfigurationRegression, DecayTimingRegression, PhysicalAcquisitionRegression and ExperimentSetupTransactionalRegression. Verify custom channel counts, a paused request, changed and reverted settings, and applied provenance throughout editing. Hand off to 5A.
```

### Stage 5A — New chat — 2D schematic

```text
Implement GammaSandbox GUI stage 5A only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read 2D Geometry Schematic, View menu and the related Setup navigation requirements in docs/gui-implementation-plan.md, plus docs/viewport-ux-audit.md.

Implement Fit all, detector, source and selected part with the existing dock and shared navigation. Preserve Reset, true scale, adaptive metric grid, scale bar, pan and cursor-anchored deep zoom. Add layer toggles, annotation priority, keyboard-accessible parts list, reliable selection highlights, authoritative dimensions, material and coordinate readouts. Route Locate and Edit to exact Setup fields or objects when known. Restore view and selection on return. Reuse navigation in Setup and expose actions in View. Leave arbitrary measurement and general canvas picking deferred as scoped in the plan.

Run ProjectionRegression, ExperimentSetupTransactionalRegression, DetectorLibraryRegression with --render, EnvironmentCustomObjectsRegression and applicable CompositeFoilRegression checks. Test a thin layer, large surroundings, object clashes, both themes and transport invariance for presentation changes. Hand off to 5B.
```

### Stage 5B — New chat — 3D event inspection

```text
Implement GammaSandbox GUI stage 5B only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read 3D Event Display & Geometry and the View menu in docs/gui-implementation-plan.md and docs/viewport-ux-audit.md.

Improve the trace versus append workflow, event count, navigation, interacting-only filter, environment visibility and keyboard particle controls. Distinguish no events, zero matches, hidden particles, a genuine event ID zero and the All Events sentinel. Add collapsible event details and track/step inspection using existing recorded data, highlighting the selected track efficiently. Keep cached geometry, camera presets, projection, accurate panning, legend behavior and independent MCA continuation intact. Distinguish independent traces from MCA histories. Connect completed actions to View. Avoid new native payloads.

Run ProjectionRegression, EngineStartupRegression, ExperimentSetupTransactionalRegression and SettingsAcquisitionRegression. Exercise trace, append, empty filters, selection, cancellation and a return to paused MCA. Run the interleaved native acquisition check when available. Hand off to 6.
```

### Stage 6 — New chat — Worker Logs

```text
Implement GammaSandbox GUI stage 6 only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Read Worker Logs and View in docs/gui-implementation-plan.md plus docs/worker-crash-diagnostics.md.

Replace character trimming with bounded whole records and batched, thread-safe presentation. Capture sequence, timestamp, operation, source, known severity and original text. Bound queued and displayed data, disclose omissions and preserve startup messages. Add current-operation and session views, search, filters, wrap, follow, unread count, selection copy, filtered export, clear-view watermark and theme options. Keep the latest failure actions from stage 1. Clearing MCA must no longer erase session logs. Preserve local crash reports, worker transport, cancellation and privacy. Do not infer severity solely from stderr.

Run WorkerDiagnosticsRegression, EngineStartupRegression, ContinuousRenderingRegression and focused buffer tests. Use a controlled worker to verify overload, selection during streaming, clearing during a burst, follow behavior, missing reports and recovery without automatic retry. Compare latency and memory with the baseline. Hand off to 7.
```

### Stage 7 — New chat — Integration and release verification

```text
Execute GammaSandbox GUI stage 7 only. Follow the Execution rules in docs/gui-agent-prompts.md and maintain docs/gui-implementation-status.md. Review the entire docs/gui-implementation-plan.md, all handoffs and docs/gui-baseline.md against the actual implementation.

Check the four workspaces, every menu and sub-option, six Setup tabs, User Templates and all cross-stage follow-ups. Fix integration regressions within scope. Build Release, run the applicable standalone regression projects and complete the seven manual walkthroughs in Verification. With a configured worker run SettingsAcquisitionRegression and ContinuousRenderingRegression with --native, including raw, sampled and convolved equivalence at matched committed counts. Record unavailable checks explicitly. Compare responsiveness, memory, scaling, keyboard access, theme behavior and scientific output with the baseline. Update the README, help and affected workflow documentation.

Verify local packaging and compiled Avalonia XAML using an isolated copy containing the final changes. Inspect build/build-release.bat first because it deletes dist. Preserve existing distributions. Do not publish, install or push. Write docs/gui-verification.md with evidence, remaining risks and a release-readiness verdict. Close the tracker only when required checks pass. If blocked, give the exact remaining verification prompt.
```
