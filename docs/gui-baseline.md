# GammaSandbox GUI baseline

13 December 2026 · Stage 0 · `main` at `d28e44e8d178737386f15271d43243bedb9214d7` · 1.0.0-alpha.4

This historical baseline records the application before the GUI overhaul. All changes in this stage are tests and documentation. **The same physics edit has different consequences depending on its entry point.** A direct setter leaves a stale spectrum. Saving in Setup or loading the file from File clears the results. A pending target alone is insufficient evidence that F5 will resume. See the [later GUI verification report](gui-verification.md) for the follow-up checks.

## Reproduce the checks

Run from the repository root on a desktop with Avalonia available. This pass used Windows build 26300, 28 logical processors, SDK 11.0.100, .NET 10.0.15, Avalonia 11.3.12 and ScottPlot.Avalonia 5.0.47. The app build is Release. The standalone test runs use the default Debug configuration. The transactional suite also needs the real worker and data for its existing 200-event geometry audit. Here it used `GammaSandbox/native/g4_worker_nai/build/Release/g4_worker_nai.exe`.

```powershell
dotnet build GammaSandbox/GammaSandbox.csproj -c Release
dotnet run --project tests/EngineStartupRegression
dotnet run --project tests/ExperimentSetupTransactionalRegression
dotnet run --project tests/SettingsAcquisitionRegression -- --render
dotnet run --project tests/SetupTemplateRegression
dotnet run --project tests/WorkerDiagnosticsRegression

$capture = "bin/gui-baseline/" + [guid]::NewGuid().ToString("N")
dotnet run --project tests/ExperimentSetupTransactionalRegression -- --gui-baseline $capture
```

The last command runs the focused edit cases, then captures windows and timings in a **new directory**. Run the full suite separately for file/drop and native checks. UI projects use portable `config` folders beside their test executables, so window state and default template discovery stay within the build outputs. The template cases use disposable files. The fake worker writes uniquely named crash reports and removes only its own reports after verification.

## Retained results

[PausedAcquisition](../tests/ExperimentSetupTransactionalRegression/PausedAcquisition.cs) seeds 30,000 committed histories toward 100,000, 1,400 scored hits in two raw bins, one selected manual ROI, two events including event zero and one track per event. The overlay is excluded. The fixture supplies requested physics and a matching correlated-gamma flag, uses the model's acquisition clock and runs the normal resolution algorithms. It sets the spectrum and private target through reflection. There is no native continuation checkpoint in this fixture.

[Edit cases](../tests/ExperimentSetupTransactionalRegression/GuiBaselineRegression.cs) use direct setters and separate Setup Save and Cancel clicks. [File cases](../tests/ExperimentSetupTransactionalRegression/SetupTemplateUiRegression.cs) use on-disk scoped templates, the open handlers and routed drops. “Retained” below includes all raw bins, history and hit totals. A retained target is 100,000. A cleared target is null.

| Change and route | Spectrum and ROI | Recorded events | Pending target and next action |
|---|---|---|---|
| Unchanged working copy, or next increment 100,000 → 7,000 directly or via Setup | Retained, same sampled and convolved bins and selected ROI | 2 | Retained, Resume |
| ROI background +3 channels per side, direct, Setup or Acquisition file | Retained, same bins, background boundary recalculated on the same selected ROI | 2 | Retained, Resume |
| Resolution coefficient A +0.01, direct, Setup or Detector file | Retained, sampled and convolved bins both change, same selected ROI | 2 | Retained, Resume |
| Seed +1, direct, Setup or Acquisition file | Spectrum and ROI cleared | 0 | Cleared, Run |
| Toggle correlated gamma directly | Retained and stale, original requested physics and ROI preserved | 0 | Stored but ineligible, Run |
| Same toggle via Setup Save, scoped physics file then Save, or File load | Spectrum and ROI cleared | 0 | Cleared, Run |
| Detector preset `nai-2x2` via setter, menu or Setup Save, Source menu `cs137`, main-window detector drop | Spectrum and ROI cleared | 0 | Cleared, Run |
| Cancel each edited Setup draft, cancel after a Detector drop, or attempt Save with an empty seed and cancel | Retained, same sampled and convolved bins and selected ROI | 2 | Retained, Resume |

The [bounded-run code](../GammaSandbox/ViewModels/MainViewModel.cs) uses the compatible target first. This example needs 70,000 more histories even when the toolbar shows +7,000. The immediate pause status mentions the target, but other operations can replace it. Starting Continuous discards the target and can reuse compatible counts. Tracing requests RNG restoration and replaces or appends recorded events on success. These are code paths, distinct from the staged busy flags in the renders.

Two edge cases matter for later work.

- With a pending target and **zero committed histories**, the seed setter leaves the target in place. The [Resume label](../GammaSandbox/ViewModels/MainViewModel.CommittedRuns.cs) still says Resume with `CanContinue == false`. The fixture checks that explicit `ClearSpectrum()` removes the target. The MCA Clear button needs a spectrum.
- The [direct physics setter](../GammaSandbox/ViewModels/PhysicsSettings.cs) clears the checkpoint and tracks. The [transaction](../GammaSandbox/ViewModels/MainViewModel.Transaction.cs) additionally classifies physics as spectrum-affecting and invalidates the spectrum. That transaction copies both color models before normalizing and validating a candidate. UI validation blocks the empty seed, but lower-level rejection cannot be assumed to roll back palettes. Test rollback during 2A.

## What takes effect immediately

| Surface | Current route |
|---|---|
| MCA | The increment and CPU selector write to the live model. Run, Continuous, Stop, Clear, ROI actions and display options act directly. Clear spectrum resets the pending target, ROI list and visible log. Clear tracks, Clear ROIs and Clear Logs each have their own narrower handler. |
| Quick selections | Source nuclide, cocktail, photon lines and geometry, Detector presets, Environment enclosure, accessory and atmosphere handlers use the live model. An environment operation may report validation or open Setup. No common results review precedes these changes. A busy detector menu click was ignored. |
| File and main window | File save uses the committed model. File load, a single startup file and a main drop share the interactive apply path with live commit. A valid conflict-free file needs no subsequent Setup Save. Startup and drop require shared `.gsx.json` files. File load also accepts legacy detector JSON. |
| Experiment Setup | Source, Detector, Environment, Materials, Acquisition and Physics edit a working copy. Presets, library Apply, scoped loads and drops update that draft. Save rechecks validation and commits. Cancel, Esc and closing discard uncommitted changes. Material conflicts and busy state can block apply. File writes, library import, save, rename and delete are independent of saving the experiment. |
| Template service | [ApplyToViewModel](../GammaSandbox/Services/SetupTemplateService.cs) can apply a merged snapshot to its target even with `CommitChanges = false`. Use a disposable copy for previews. |

## Command and diagnostic inventory

- [Window key handler](../GammaSandbox/MainWindow.axaml.cs) checks busy Esc and F5 before filtering editors. F5 runs MCA or replaces 3D tracks. It does nothing on 2D and Logs. Esc requests Stop while busy. The filter covers text, autocomplete, numeric and list editors and their descendants. Ctrl+, opens the last Setup section. Ctrl+1–4 select Source, Detector, Environment and Acquisition. Materials is under Environment. Physics has its own menu.
- F6 reaches the continuous toggle outside MCA after the editor guard. A, L and plus/minus can likewise affect a hidden plot. Left/right marker movement requires MCA and a visible cursor with a spectrum. Engine tests exercise handler calls including Esc from text and guarded marker keys. Actual OS shortcut dispatch and duplicate invocation remain Stage 1 checks.
- [File and MCA](../GammaSandbox/MainWindow.axaml) both offer CSV, JSON and PNG when `HasSpectrum`, and ROI CSV when `HasRois`. Only the analysis-pane flyout adds Expected Lines CSV when `HasExpectedLines`. Collapsing that pane hides its Export button. File displays Ctrl+S, Ctrl+Shift+S and Ctrl+P via `InputGesture`. The window handler has no corresponding branches. Help points to Acquisition for CPU threads, while the control is on MCA. The [Detector disclosure](../GammaSandbox/Views/ExperimentSetupDialog.Presentation.cs) uses raw shape/topology strings.
- [Worker diagnostics](../GammaSandbox/Services/WorkerDiagnostics.cs) records phase, nullable exit code and report path. The service emits failure text into the log. Batch, continuous and trace handlers surface text that later operations can overwrite. There is no persistent failure action in the shell. Logs uses one wrapping text box. Background callbacks drain up to 200 queued lines at a time. Append trims an existing string over 20,000 characters to its final 15,000 before adding text. Batch and continuous starts also clear the display.
- [Controlled worker](../tests/WorkerDiagnosticsRegression/Program.cs) covers missing executable, startup exit 42, geometry EOF with exit 0, simulated Windows access violation, truncated spectrum and trajectory frames, and rejected CONFIG with no exit code. It checks report contents, bounded tails, retained checkpoint and fresh-worker communication. Cancellation during CONFIG discards the process. Cooperative RUN abort allows reuse. Neither produces a crash report.

## Layout evidence

Local screenshots and timings (`bin/gui-baseline/d28e44e-2859638/visuals`) are ignored build artifacts. The [capture harness](../tests/ExperimentSetupTransactionalRegression/GuiBaselineCapture.cs) renders real Avalonia client content at 96 dpi, one pixel per DIP, using offscreen windows with engine warm-up suppressed. It checks the requested size and actual application theme. Status samples, progress, busy flags and log text are staged for layout. The independent worker regression exercises real failure handling. Appearance switches leave the default white spectrum and black geometry palettes independent.

| Surface and sizes in DIP | Captured states in both Light and Dark | Findings from inspected samples |
|---|---|---|
| Main 1200 × 700 and 1400 × 880 | Idle (`bin/gui-baseline/d28e44e-2859638/visuals/idle-Dark-1400x880.png`), paused (`bin/gui-baseline/d28e44e-2859638/visuals/paused-Light-1400x880.png`), streaming (`bin/gui-baseline/d28e44e-2859638/visuals/streaming-Dark-1200x700.png`) | Resume sits next to +7,000 while the status refers to 100,000. Stop replaces the run controls. At minimum width the streaming progress bar pushes the histories badge off the right edge. The ROI table needs horizontal scrolling even at default width. |
| Main, same sizes | Tracing (`bin/gui-baseline/d28e44e-2859638/visuals/tracing-Dark-1200x700.png`), schematic (`bin/gui-baseline/d28e44e-2859638/visuals/schematic-Dark-1400x880.png`), logs (`bin/gui-baseline/d28e44e-2859638/visuals/logs-Light-1200x700.png`) | 3D Stop replaces Trace and Append. The floating camera dock fits at minimum width. In the default 2D view the bottom dock overlaps the diameter label. The fixed dark console remains dark with Light appearance. |
| Setup 1040 × 620 and 1280 × 840 | Source (`bin/gui-baseline/d28e44e-2859638/visuals/Source-Dark-1040x620.png`), Detector (`bin/gui-baseline/d28e44e-2859638/visuals/Detector-Light-1040x620.png`), Environment (`bin/gui-baseline/d28e44e-2859638/visuals/Environment-Light-1040x620.png`), Materials (`bin/gui-baseline/d28e44e-2859638/visuals/Materials-Dark-1280x840.png`), Acquisition (`bin/gui-baseline/d28e44e-2859638/visuals/Acquisition-Light-1280x840.png`), Physics (`bin/gui-baseline/d28e44e-2859638/visuals/Physics-Dark-1280x840.png`), invalid seed (`bin/gui-baseline/d28e44e-2859638/visuals/invalid-Light-1040x620.png`) | Two template rows remain above the tabs. At minimum width the tabs wrap into two rows alongside the preview. Detector shows `cylindrical/solid_cylinder`. Acquisition displays **zero** cumulative histories from the working copy while the live model retains 30,000. Empty seed disables Save and exposes Show errors with the field below the fold. |

The 52 PNGs follow `state-Theme-WxH.png`. Settings also renders expanded and collapsed editors at 1140 × 740 in `tests/SettingsAcquisitionRegression/bin/Debug/net10.0/settings-ui/`. Use the dedicated capture directory for the minimum/default comparison.

## Repeatable performance sample

Use the same host, Debug command, empty test library and paused fixture. Raw measurements (`bin/gui-baseline/d28e44e-2859638/visuals/setup.csv`) include one warm-up cycle (0) followed by ten measured cycles. With the light 1400 × 880 main window open, construct and show Acquisition at 1280 × 840, blank the seed, restore it, then close. Each edit includes explicit validation, dispatcher jobs and layout, with the Save state checked. The timing excludes PNG encoding, the periodic validation delay and forced collection. Memory samples cover the whole test process after close and collection.

| Measurement | Median | Observed range |
|---|---:|---:|
| Open through layout | 104.66 ms | 88.23–147.15 ms |
| Empty seed through invalid layout | 5.50 ms | 4.16–9.03 ms |
| Correct seed through valid layout | 5.05 ms | 2.90–9.52 ms |
| Managed allocations per cycle | 22.21 MiB | 22.20–22.29 MiB |
| Managed memory after collection | 40.68 MiB | 40.57–40.75 MiB |
| Process working set | 444.48 MiB | 439.76–452.13 MiB |

These values are a comparison sample. They do not establish a latency budget or rule out long-session growth. The engine test separately exercises Stop with blocked callbacks and spectrum work in all three modes (0 ms at whole-millisecond resolution on this run) and checks that input runs before a 1,000-line log burst drains in at most five updates.

## Verification and handoff

All seven commands above exited 0 on the final pass. Local run logs (`bin/gui-baseline/d28e44e-2859638`) include `build-final.log` (0 warnings, 0 errors), `engine-final.log`, `transaction-final.log` (native audit, 13 volumes, no overlap), `settings-final.log`, `templates-final.log`, `worker-final.log` and `visuals.log`. No required check was skipped.

The original engine regression failed on a four-child plot toolbar expectation. After correcting that assertion it reached an obsolete camera toolbar lookup. [EngineStartupRegression](../tests/EngineStartupRegression/Program.cs) now checks the shipped Fit, zoom, scale, divider and theme controls, current dimensions, and the projection button inside the floating dock at minimum width. The original evidence is in `engine.log` and `engine-2.log`. An early capture also encountered duplicate traversal of the same seed editor. The harness now deduplicates controls before requiring a single match. No production or scientific assertion was changed.

Stage 1 can use the command inventory above. Leave full native split/resume and continuous reproducibility comparisons, extended load, physical monitor changes, 125% and 150% scaling, keyboard-only walkthroughs and screen-reader verification for Stage 7. Offscreen captures do not establish those results.
