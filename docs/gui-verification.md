# GammaSandbox GUI release verification

13 December 2026 · Windows x64 · local changes on `main` at `d28e44e` · application version `1.0.0-alpha.4`

**Ready for local release-candidate testing.** The Release build, 22 standalone suites, seven walkthroughs on the available host, native comparisons, packaging and five native CTests passed. No unexplained loss of results, mismatched spectra, sustained memory growth or blocked Stop action was observed. The main remaining performance concern is slower Setup opening during short sessions. Physical mixed-DPI moves, spoken screen-reader output and launching the system report handler remain unverified. Installation and distribution were outside this pass.

See the [handoff](gui-implementation-status.md), [implementation plan](gui-implementation-plan.md) and [Stage 0 measurements](gui-baseline.md). Evidence links point into the [local test directory](../bin/gui-stage7/11f57fb2/). Those logs and images are ignored by Git.

## What changed in this pass

- On short displays, Setup and its owned windows could extend below the working area. Windows now fit the available area when opened and when the display or scaling changes. Returning to a large area restores the usual minimum dimensions. Template metadata and color controls scroll while decisions remain visible. An empty template name keeps the dialog open and its error in view.
- Windows exposed numeric text fields and spinner buttons without the name on their parent. Those template parts now expose the field name and the increase or decrease action. CPU threads, playback speed, activity, cooling and template fields have explicit names.
- A plot legend could cover a region caption near the right edge. The selected region now has priority even with expected lines hidden. Other captions can move below the legend or give way to higher priority labels. Region windows, markers, table rows and reports remain available. See the [selected right-edge case](../bin/gui-stage7/11f57fb2/plots/mca/right-edge-roi-Light-1200x700.png).
- Corrected the Setup file route in prompts and guides, updated [Getting started](../bin/gui-stage7/11f57fb2/walk/exports/help-Dark-1200x700.png) and documented the shared commands and installer precautions in the [README](../README.md). The installer now tests literal XAML markers in PowerShell.

## Workspaces, menus and editors

An instrumented copy enumerated [154 menu entries](../bin/gui-stage7/11f57fb2/menu.tsv) from the running application. The list includes unavailable entries and all four View groups. The visibility column is local to the item, so inactive View groups can contain visible children. Reviewed the command handlers, catalog IDs, [popup renders](../bin/gui-stage7/11f57fb2/inventory/shell/) and [routed shell tests](../tests/ExperimentSetupTransactionalRegression/ShellRegression.cs) together. This inventory counts leaf commands, including each catalog choice. It does not count separators, group headings or context menus.

| Menu | Entries | Coverage |
|---|---:|---|
| File | 10 | Setup, open and save setup files, User Templates, the five result formats and Exit |
| Source | 33 | Settings, eight favorites, nuclide browser, seven mixtures, seven independent line sets, four spectra, three sample shapes, preset browser and conditional well placement |
| Detector | 24 | Settings, all 20 presets in five families, browser and legacy JSON open and save |
| Environment | 14 | Settings, four enclosures, four accessories, conditional aperture, air and vacuum, objects and materials |
| Acquisition | 8 | Settings, Run or Resume, Continuous, Stop, Clear spectrum and three peak tools |
| Physics | 3 | Settings, advanced decay handling and recorded physics |
| View | 55 | Workspace selection, MCA overlays, cursor, peak mode and columns, 3D cameras, filters and details, 2D fit, layers and parts, log search and display, appearance, two palettes and layout reset |
| Help | 7 | Getting started, keyboard and mouse, file formats, Worker Logs, report folder, copy build information and About |

The shell checked the active View group for each workspace, contextual shortcuts, busy locks and the global Stop button. Tested the ROI and line row navigation, plot controls, peak tools, event and track filters, viewport docks and log toolbar alongside their menu routes. The normal catalogs reported zero fallbacks. Isolated fallback tests also passed.

| Experiment Setup | Checks and local captures |
|---|---|
| [Source and Detector](../bin/gui-stage7/11f57fb2/walk/source/) | Emission modes, normalization, placement and fit, family changes, actual dimensions, custom review and revert. All 40 detector images matched Stage 5B byte for byte. |
| [Environment and Materials & Media](../bin/gui-stage7/11f57fb2/walk/objects/) | Placement, clash routing, assignments, deletion guards, composition and uncommitted changes |
| [Acquisition & MCA and Physics](../bin/gui-stage7/11f57fb2/walk/physics/) | Shared increment, clock and seed, custom channels, axis, ROI bands, process overrides and applied versus requested physics |
| [Shared Setup frame](../bin/gui-stage7/11f57fb2/walk/setup/) and [User Templates](../bin/gui-stage7/11f57fb2/walk/templates/) | All six tab routes, keyboard focus, collapsed errors, dirty close, review, scope and library writes. The 500-entry library [sample](../bin/gui-stage7/11f57fb2/walk/ExperimentSetupTransactional--gui-stage2c.log) took 1,239 ms for initial scan and layout and 6.5 ms for a cached search. |

## Seven release walkthroughs

The walkthroughs combine manual inspection of rendered states, repeatable input through Avalonia controls and live Windows checks. The normal test runner used Debug builds with isolated settings. Standard renders use 96 dpi, Light and Dark, main windows at 1200 × 700 and 1400 × 880 DIP and Setup at 1040 × 620 and 1280 × 840 DIP. Native trajectory captures use Light at 1200 × 700. Desktop checks used a separate Release instance at 150%. Deterministic fixtures supplied paused results, fake failures, picker paths and clocks where needed. The [walkthrough log](../bin/gui-stage7/11f57fb2/walk/summary.txt) gives individual commands and exit codes. The [repeat run](../bin/gui-stage7/11f57fb2/plots/summary.txt) supersedes the earlier MCA and native return images.

1. **Pause, trace and resume.** [Zero retained](../bin/gui-stage7/11f57fb2/plots/resume/zero.png) still offered Resume for 100,000. Stopped after 10,000, changed the next increment to 7,000 and [traced eight events](../bin/gui-stage7/11f57fb2/plots/resume/trace.png). Appended eight, cancelled replacement, then traced five fresh events. [Back on MCA](../bin/gui-stage7/11f57fb2/plots/resume/return.png), the spectrum and checkpoint were unchanged and 90,000 remained. [Resume ended at 100,000](../bin/gui-stage7/11f57fb2/plots/resume/finished.png). Only the subsequent Add action targeted 107,000.
2. **Review losses.** Started with 30,000 of 100,000 committed, one ROI and two events. ROI background recalculated analysis. Resolution rebuilt the broadened spectrum. Both kept the raw acquisition, tracks and pending target. Seed and physics changes through Setup or file review cleared results and the target on confirmation. Direct physics edits retained stale counts and blocked continuation, consistent with Stage 0. Checked [review details](../bin/gui-stage7/11f57fb2/walk/review/review-Dark-1200x700.png), quick detector and source choices, file replacement, Cancel, dismissed and failed exports and rejected commits. The draft and live experiment stayed separate. [Edit checks](../tests/ExperimentSetupTransactionalRegression/GuiBaselineRegression.cs) and [file checks](../tests/ExperimentSetupTransactionalRegression/SetupTemplateUiRegression.cs) compare the forecasts with actual retained resources.
3. **Inspect and export a peak.** [Dense lines](../bin/gui-stage7/11f57fb2/plots/mca/dense-Light-1200x700.png) kept the selected label readable. Keyboard selection, candidate cycling, zoom, Enter for details and scrolling worked. The [ambiguous region](../bin/gui-stage7/11f57fb2/plots/mca/ambiguous-Dark-1400x880.png) showed unavailable efficiency. [Apparent efficiency](../bin/gui-stage7/11f57fb2/plots/mca/apparent-Light-1200x700.png) remained distinct from full-energy peak efficiency and the uncertainty was identified as counting statistics. [File](../bin/gui-stage7/11f57fb2/walk/exports/file-exports-Light-1200x700.png) and [MCA](../bin/gui-stage7/11f57fb2/walk/exports/mca-exports-Dark-1200x700.png) agreed on Spectrum CSV, Spectrum JSON, plot PNG, ROI Report CSV and Expected Lines CSV. Checked file contents and availability before and after acquisition, including full CSV fields with compact columns and File access with analysis collapsed.
4. **Correct a clash.** Followed the warning on an unselected duplicate shield to its X editor. Inspected [2D](../bin/gui-stage7/11f57fb2/walk/objects/clash-2d-Light-1280x840.png) and [3D](../bin/gui-stage7/11f57fb2/walk/objects/clash-3d-Dark-1280x840.png). Changed X from 0 to [130 mm](../bin/gui-stage7/11f57fb2/walk/objects/corrected-Dark-1040x620.png). Cancel in Light discarded it. Save in Dark applied the correction to the intended ID. View-only changes left the transport configuration alone. Also checked [schematic part navigation](../bin/gui-stage7/11f57fb2/walk/schematic/) and [event filters and track details](../bin/gui-stage7/11f57fb2/walk/events/).
5. **Reuse a template.** Reviewed the [imported copy](../bin/gui-stage7/11f57fb2/walk/templates/copy-Light-1280x840.png) of a conflicting detector material. Cancelling Setup kept the library file and left the live material registry unchanged. A [full setup opened from Physics](../bin/gui-stage7/11f57fb2/walk/templates/review-Dark-1040x620.png) showed the actual changes to Source, Detector, Acquisition & MCA and Physics. Scope mismatches, invalid names and files modified after review could not commit silently.
6. **Diagnose failure.** The controlled worker exposed the [failure phase and report](../bin/gui-stage7/11f57fb2/walk/logs/failure-Light-1200x700.png). Searched for calibration during bursts, [paused follow](../bin/gui-stage7/11f57fb2/walk/logs/paused-Light-1200x700.png), copied the selection and saved the filtered rows. Clear removed the agreed range, including queued rows, while retaining newer arrivals and the on-disk report. [Manual recovery](../bin/gui-stage7/11f57fb2/walk/logs/recovery-Dark-1400x880.png) preserved the failure action. Removing the test report disabled opening it. There was no automatic retry.
7. **Layout and access.** Reviewed both themes, long labels, linked appearance, independent spectrum and geometry palettes, keyboard-only routes, editor focus, accessible names, smaller working areas and restored minima. The [scaled pass](../bin/gui-stage7/11f57fb2/latest/ExperimentSetupTransactional--gui-stage7.log) exercised all four workspaces and six sections at both resolutions and all three scales. The shortest layout needed scrolling. [MCA](../bin/gui-stage7/11f57fb2/latest/scale/Dark-1366x768-150-workspace-0.png), [Physics](../bin/gui-stage7/11f57fb2/latest/scale/Dark-1366x768-150-Physics.png), [template management](../bin/gui-stage7/11f57fb2/latest/scale/Light-1366x768-150-manager.png) and [invalid metadata](../bin/gui-stage7/11f57fb2/latest/scale/Dark-1366x768-150-invalid-name.png) kept primary actions in bounds.

### Display and Windows checks

The 124 [scaled images](../bin/gui-stage7/11f57fb2/latest/scale/) use real Avalonia layout and rasterization with synthetic working areas, a negative origin, 48 DIP reserved for a taskbar and allowances for the frame. The same windows went through consecutive changes. The table shows the resulting main and Setup client sizes in DIP. When a larger area becomes available the window keeps its prior size subject to restored minimums.

| Physical area | 100% | 125% | 150% |
|---|---|---|---|
| 1920 × 1080 | 1400 × 880 and 1280 × 840 | 1400 × 776 and 1280 × 776 | Both 1264 × 632 |
| 1366 × 768 | 1264 × 680 and 1264 × 632 | Both 1076 × 526 | Both 894 × 424 |

The host had one 2560 × 1600 display, 2560 × 1528 working area, scale 1.5. The first desktop launch resolved to the installed application's empty window. Closed that instance before testing, then used a uniquely named copy of the Release app host with its own portable settings. At default size F5 completed a Co-60 run with 100,000 histories and 30,257 hits. Ctrl+S opened the Windows CSV picker and Escape dismissed it. Ctrl+4 opened Acquisition & MCA. Checked the applied spectrum information, copied seed `42` to the Windows clipboard and opened the empty portable library in Explorer. Cancelling Setup retained the acquisition.

At [1200 × 700](../bin/gui-stage7/11f57fb2/desktop2/config/window_state.json) inspected the Windows UI Automation tree used by screen readers. The editor exposed “Next increment” with value 100,000 and named increase and decrease buttons. Also verified CPU threads, Run (F5), MCA channels, Background channels per side, Random seed and the three Physics cuts in mm. Tab reached Save draft as. Ctrl+Tab moved focus to the Physics tab. Escape returned to MCA without a commit. This checks accessible names, values and focus. Spoken output, a physical drag between differently scaled monitors and the user's default report-file handler were not exercised. The report-launch tests used a substitute and verified that the file must still exist.

## Scientific and operational checks

The configured [Release worker](../bin/gui-stage7/11f57fb2/worker-hash.txt), Geant4 data, discrete 661.657 keV line, 1,024 channels and seed 4321 were held fixed for matched comparisons. Separate runs covered thread count and finite sources. Times were excluded from equality criteria except for the simulated live time where explicitly tested.

| Native test | Observed result |
|---|---|
| [SettingsAcquisitionRegression](../bin/gui-stage7/11f57fb2/plots/SettingsAcquisition--native.log) | Raw, sampled, convolved and fractional-convolved arrays matched exactly, as did histories, hits and live time. Compared 100,000 histories with a fresh repeat, 40,000 plus 60,000, an interleaved trace, one versus two threads, actual F5 Stop and Resume, Clear and fresh F5, and transport cancellation followed by Resume. Finite Co-60 resumed the remaining target. |
| [ContinuousRenderingRegression](../bin/gui-stage7/11f57fb2/plots/ContinuousRendering--native.log) | After Stop and finalization, raw, sampled and convolved bins matched a fresh F5 at the same 100,000 committed histories. Rapid stop and restart before and after the first batch and 20 consumer and render cycles passed. |
| [Engine startup](../bin/gui-stage7/11f57fb2/native/EngineStartup--native-only.log), [result protection](../bin/gui-stage7/11f57fb2/native/ExperimentSetupTransactional--gui-stage2b-native.log) and [3D inspection](../bin/gui-stage7/11f57fb2/plots/ExperimentSetupTransactional--gui-stage7-native.log) | Warm and cold seeded equality, reuse and cancellation ordering passed. Independent trace, append and replacement left the paused MCA checkpoint and counts intact. |
| [Integrated GUI regression](../bin/gui-stage7/11f57fb2/final/ExperimentSetupTransactional.log) | The real worker placed 13 physical volumes with no overlap and tallied 200 events. Transaction, viewport, source, detector, material, timing, report and palette checks passed. |

The transport, RNG, checkpoints, numerical analysis, scientific configuration, data files and report schemas were unchanged in this pass. These equality results apply to the tested worker and data. See [reproducibility limits](settings-and-reproducible-acquisition.md).

## Responsiveness and resource use

Repeated the [original measurement](gui-baseline.md#repeatable-performance-sample) on this host in Debug with the paused fixture, Light, main 1400 × 880 and Setup 1280 × 840. Open Acquisition, blank the seed, validate, restore the seed and close. Checked Save both ways and excluded cycle zero, PNG encoding and forced collection from timing. Memory covers the test process after closing Setup and collecting. Values are medians.

| Measure | Stage 0, 10 cycles | [Stage 7, 10 cycles](../bin/gui-stage7/11f57fb2/timings/baseline/setup.csv) | [Stage 7, 100 cycles](../bin/gui-stage7/11f57fb2/timings/soak/setup.csv) | [Extended, 500 cycles](../bin/gui-stage7/11f57fb2/extended/soak/setup.csv) |
|---|---:|---:|---:|---:|
| Open through layout, ms | 104.66 | 140.69 | 79.14 | 101.02 |
| Empty seed through layout, ms | 5.50 | 11.04 | 4.88 | 5.17 |
| Correct seed through layout, ms | 5.05 | 11.14 | 4.67 | 6.34 |
| Allocated per cycle, MiB | 22.21 | 25.51 | 25.48 | 25.42 |
| Managed after collection, MiB | 40.68 | 48.25 | 46.15 | 46.27 |
| Working set, MiB | 444.48 | 467.71 | 431.18 | 414.88 |

The comparable ten-cycle pass was slower and allocated 3.30 MiB more per cycle than Stage 0. Opening and editing improved after warm-up. The [first 100-cycle run](../bin/gui-stage7/11f57fb2/timings/summary-stats.txt) showed a working set increase from 402 to 457 MiB across the first and last ten cycles. An [instrumented copy](../bin/gui-stage7/11f57fb2/longrun/tests/ExperimentSetupTransactionalRegression/GuiBaselineCapture.cs) extended the same test to 500 cycles and recorded private memory and handles.

Across [five successive groups of 100](../bin/gui-stage7/11f57fb2/extended/stats.txt), median working set peaked at 436 MiB in group two and fell to 354 MiB in group five. Median private memory in the last two groups was 332.67 and 332.68 MiB. Managed memory went from 46.14 to 46.44 MiB across the five groups. Handles ranged from 786 to 795. The extended pass showed no sustained rise in working set or handles. Its 95th percentile open time was 134 ms with one 434 ms maximum, and both edit times stayed below 25 ms. Other test and build jobs shared the host during parts of these runs. Short-session latency and occasional slow opens remain worth watching.

After the concurrent jobs finished, a [final ten-cycle repeat](../bin/gui-stage7/11f57fb2/quiet/summary-stats.txt) measured 182.41 ms to open, 12.35 ms to blank the seed and 12.20 ms to restore it. The opening delay in short sessions cannot be attributed solely to concurrent builds. Median allocations, managed memory and working set were 25.59, 49.05 and 460.35 MiB. The [52 corresponding images](../bin/gui-stage7/11f57fb2/quiet/baseline/) cover both themes and both standard sizes.

A separate [weak-reference check](../bin/gui-stage7/11f57fb2/lifetimecheck/ExperimentSetupTransactional--gui-soak.log) tracked the warm-up and 100 further opens. After close, dispatcher drain and collection, zero of 101 Setup windows and zero of 101 working copies remained alive.

The [blocked-callback test](../bin/gui-stage7/11f57fb2/final/EngineStartup.log) again measured Stop at 0 ms at whole-millisecond resolution in batch, continuous and trace modes. Input ran before the five updates that delivered 1,000 records. With [four bursts of 12,501 messages in each size and theme](../bin/gui-stage7/11f57fb2/walk/WorkerDiagnostics--gui-stage6.log), Stop ran before the queue drained in 0.159–0.901 ms. Selection, search, filtered export and clearing stayed usable with bounded retention. The [minimum streaming layout](../bin/gui-stage7/11f57fb2/timings/baseline/streaming-Dark-1200x700.png) now shows committed histories and Stop together. Stage 0 clipped the history badge.

## Build and regression record

Used .NET SDK 11.0.101 targeting .NET 10. Ran `dotnet build GammaSandbox/GammaSandbox.csproj -c Release` with [zero warnings and errors](../bin/gui-stage7/11f57fb2/checkedrelease/Build.log). Ran `dotnet run --project tests/PROJECT` from the project root for each of the [22 regression executables listed in the README](../README.md), with `-- --render` on SettingsAcquisitionRegression. The [initial pass](../bin/gui-stage7/11f57fb2/initial/summary.txt) and [integrated repeat](../bin/gui-stage7/11f57fb2/final/summary.txt) both passed. Separate copies kept native build artifacts, captured layouts, test libraries and temporary files apart. The integrated repeat included the final behavioral changes. After normalizing the two edited color-picker files to LF, repeated the [Release build](../bin/gui-stage7/11f57fb2/checkedrelease/summary.txt), [affected UI checks](../bin/gui-stage7/11f57fb2/latest/summary.txt) and packaging. The source guard [passed](../bin/gui-stage7/11f57fb2/guards.log). Detector comparisons used `--render` and preserved the protected baselines.

To reproduce the additional checks, append the indicated switches after `--`. Use a fresh output directory per capture and a configured native worker.

| Project | Checks |
|---|---|
| ExperimentSetupTransactionalRegression | `--gui-baseline DIR` for the ten-cycle sample, `--gui-soak DIR` for 100 cycles, `--gui-stage7 DIR` for scaled layouts and `--gui-stage7-native DIR` for the 100,000-history walkthrough. The [walkthrough commands](../bin/gui-stage7/11f57fb2/walk/summary.txt) also cover stages 1, 2B, 2C, 3A, 3B, 4A–4D, 5A and 5B. Additional native switches were `--gui-stage2b-native` and `--gui-stage5b-native`. |
| WorkerDiagnosticsRegression and EngineStartupRegression | Worker diagnostics used `--gui-stage6 DIR` and `--native-smoke`. Engine startup used `--native-only`. |
| [Native runs](../bin/gui-stage7/11f57fb2/native/summary.txt) | `--native` with SettingsAcquisition, ContinuousRendering, ExpectedLines, DetectorLibrary, PhysicalAcquisition, DecayTiming, DecayAcquisition, DecaySeries, ExtendedDecaySeries and PhysicsConfiguration. Append `Regression` to each name. The [additional photon preset run](../bin/gui-stage7/11f57fb2/final/PhotonPreset--native.log) used the same switch. |

The [physics run](../bin/gui-stage7/11f57fb2/native/PhysicsConfiguration--native.log) passed all six constructors, Co-60 angular correlation and the feature benchmarks. No required regression was skipped. The independent decay-series benchmark tool and application IPC diagnostic mode were outside the GUI suite. A [source comparison](../bin/gui-stage7/11f57fb2/changes.txt) includes work that was already untracked at the start. The final package copy matched the application, build scripts, tests and data. Only the verification report and tracker changed afterward.

## Local packaging

Read [the batch file](../build/build-release.bat) before running it. It removes the entire distribution folder. Used a [new copy with verified file hashes](../bin/gui-stage7/11f57fb2/verifiedpkg-files.txt) including untracked source, with neither the original distribution nor a native build cache. Ran `build\build-release.bat` from that copy. Its local self-contained win-x64 staging, Visual Studio 18 2026 native build, Geant4 11.4.3, 21 runtime DLLs, data and Inno Setup steps [completed successfully](../bin/gui-stage7/11f57fb2/verifiedpkg.log). [All five Release CTest checks](../bin/gui-stage7/11f57fb2/verifiedpkg-ctest.log) passed.

Delayed expansion in the former inline batch check accepted a file missing both exclamation-prefixed markers. The [new check](../build/verify-avalonia-xaml.ps1) requires `CompiledAvaloniaXaml`, `!XamlLoader`, `!AvaloniaResources` and `!XamlIlPopulate`. The [probe](../bin/gui-stage7/11f57fb2/probe-verified.txt) accepted the actual staged DLL, matched its SHA-256 to the Release win-x64 DLL and rejected four fixtures, each missing one marker. Marker inspection complements the separate running Release UI checks.

- [Isolated installer hash](../bin/gui-stage7/11f57fb2/verifiedpkg.txt) `74EBA5248056FC0A2C53D3795570C443387AA01DB8067F2D09309382366CAD61`
- Original installer SHA-256 `3173289E792AC402565991321B58B2EB25388244EF2C12467602C4680A71F20A` matched [before](../bin/gui-stage7/11f57fb2/dist-before.txt) and [after](../bin/gui-stage7/11f57fb2/dist-after.txt).

No installer was run. Nothing was installed, published externally, committed or pushed.
