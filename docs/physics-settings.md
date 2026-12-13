# Electromagnetic physics settings — first milestone

Verified with installed **Geant4 11.4.3 (MT)**, Windows x64, Visual Studio 18 2026 Release worker, .NET 10 / Avalonia 11.3.12. The native worker must be rebuilt together with the application. An older worker without verified physics provenance is rejected.

## Controls and supported combinations

Open **Physics → Physics settings…** or press **Ctrl+6**. The comparison shows the request in the draft alongside recorded values for the displayed spectrum. **Physics → Applied physics for this spectrum…** opens the recorded snapshot directly. **Reset to Defaults** resets the electromagnetic settings and angular correlation in the draft. Decay timing has its own controls. Review the impact before saving.

| Selection | Actual Geant4 constructor | Default Rayleigh |
|---|---|---|
| Standard EM Option 1 | `G4EmStandardPhysics_option1` | Off |
| Standard EM Option 2 | `G4EmStandardPhysics_option2` | Off |
| Standard EM Option 3 | `G4EmStandardPhysics_option3` | On |
| Standard EM Option 4 (application default) | `G4EmStandardPhysics_option4` | On |
| Livermore | `G4EmLivermorePhysics` | On |
| Penelope | `G4EmPenelopePhysics` | On |

Every selection retains `G4DecayPhysics` and `G4RadioactiveDecayPhysics`. These are distinct constructors and model combinations, with no aliases or fallback constructors. Their suitability depends on the application, material, energy, geometry, and observable. This milestone makes no universal accuracy ranking.

Gamma, electron, and positron production range cuts are independently configurable in **mm**, each defaulting to **0.1 mm**. The accepted finite range is **0.000001–1000 mm**, inclusive, consistently enforced by managed and native validation. These govern secondary production; they are not tracking-energy cutoffs for existing particles. The unexposed proton production cut remains 0.1 mm.

Fluorescence/atomic relaxation, Auger emission, Rayleigh scattering, and electron/positron bremsstrahlung each offer **Use constructor default**, **Enabled**, and **Disabled (experimental)**. Constructor default means the *combined* EM + decay list, including RDM's initialization effects. In this installed version, all six combined lists resolve fluorescence, Auger, and electron/positron bremsstrahlung to enabled. De-excitation ignoring production cuts remains enabled in all configurations and is reported separately; the UI does not expose a switch for this policy.

Explicit Rayleigh Enabled is rejected for Options 1 and 2 because those constructors do not register it. Other Rayleigh choices are supported for all six constructors. Disabling Rayleigh on constructors that provide it selects separate gamma processes and removes only `Rayl`; it does not disable the gamma general process wholesale. Explicit Enabled keeps the constructor's Rayleigh model.

Bremsstrahlung controls `eBrem` for **both transported electrons and positrons**, including secondaries. Disabled removes those processes before transport initialization; ionization, scattering, annihilation, and other transport continue. This is not a thick-target approximation.

Auger requires Geant4's atomic relaxation machinery. Fluorescence Disabled with explicit Auger Enabled is rejected. Fluorescence Disabled with Auger constructor default is accepted and reports the Auger parameter separately from actual Auger activity: the parameter can remain true while atomic relaxation is disabled. Fluorescence Enabled never changes the ignore-production-cuts policy.

Malformed, unknown, non-finite, out-of-range, and unsupported settings are rejected with errors. Native CLI config parse failure exits unsuccessfully instead of running with defaults. Unsupported combinations in the GUI display an explanation and retain the previous valid configuration.

## Established pre-change baseline

Before changing physics initialization, the original physics list was rebuilt with observation-only diagnostics after `Initialize()`. The 20,000-history reference run used seed 4321, one worker thread, a 60 keV independent photon source, native default point/disk geometry (2.5 mm disk radius, 1 mm standoff), a 76.2 × 76.2 mm NaI cylinder, bare air environment, 2,048 channels and a 3,000 keV upper limit. Trajectories were disabled. The source and detector implementations were unchanged.

| Observed field | Original value |
|---|---|
| Native version | `$Name: geant4-11-04-patch-03 [MT]$` |
| EM constructor | Standard EM Option 4 |
| Applied world cuts: gamma / electron / positron | 0.1 / 0.1 / 0.1 mm |
| Fluorescence / Auger parameter / Auger activity | true / true / true |
| De-excitation ignores production cuts | true |
| Rayleigh / electron bremsstrahlung / positron bremsstrahlung | true / true / true |
| Gamma general process | true |
| Scored detector events | 8,279 / 20,000 |
| Native elapsed run time (single observation) | 0.6669 s |

The original `SetCuts()` calls the base implementation before `SetDefaultCutValue(0.1 * mm)`. In installed `G4VUserPhysicsList.cc`, `SetDefaultCutValue` immediately calls `SetCutValue` for gamma, e−, e+, and proton. The later 0.1 mm call therefore updates the region cuts before production tables are built. The **actual cuts agree with the intended cuts**. No baseline cut correction was made. The implementation retains the original sequence and then applies the three explicit requested cuts.

`G4RadioactiveDecayPhysics::ConstructProcess()` sets Auger and de-excitation ignoring cuts to true. `G4EmLowEParameters::SetAuger(true)` also sets fluorescence true. This explains why standalone EM-constructor default tables alone would give the wrong combined-list defaults for Options 1 and 2.

The original raw histogram's SHA-256, computed over UTF-8 comma-separated decimal channel counts without a final newline, is:

`1F81B90438CB1E55607CD25030630F82F4D16D2C87541C7DA86DD6FE0D58654E`

The native regression reproduces this exact hash with the new configuration omitted. A post-change observation also had exactly 8,279 hits and identical channel counts (0.6797 s in that single run). These individual timings establish no performance improvement or regression.

## Initialization, compatibility, and provenance

The immutable managed record and native enum-based configuration use the same explicit JSON identities. Native constructors run first, then both decay constructors. The physics list records resolved combined-list defaults before applying overrides. Relaxation overrides run after RDM's `ConstructProcess`, before atomic-de-excitation initialization. Disabled standalone processes are removed during construction, on master and worker threads. Geant4 11.4.3 rejects activation toggles in PreInit/Init, so initialization does not rely on `SetProcessActivation` having an effect.

Changes to any physics value restart the resident process. The daemon itself rejects attempts to change physics after initialization. Same-configuration requests reuse the worker; thread-count changes also retain the existing restart behavior. An active service acquisition rejects a competing submission. Each simulation config holds an immutable physics record, and view-model setters reject edits throughout batch acquisition, Continuous Run, or trajectory generation. Background warmup remains isolated in a disposable worker; it cannot supply a worker initialized under a different physics request.

Experiment Setup edits an isolated request. The Physics comparison and applied details keep showing the displayed spectrum's original provenance. Reverting the draft before Save removes the proposed physics change. Saving changed physics through Setup requires review when results would be lost and clears the incompatible spectrum on confirmation.

The direct view-model physics setter preserves the displayed spectrum and its original provenance, marks it incompatible with continuation, clears trajectories and random-engine reuse state, and makes the next acquisition start a new spectrum. Resetting or reverting a selection does not resurrect a discarded checkpoint. Accumulation checks complete physics provenance, including native version, defaults, and effective state. The paced continuous consumer checks compatibility before touching counts. Its empty template retains the batch's physics snapshot.

Spectrum JSON includes immutable `metadata.physics` containing:

- `requested`: exact constructor, three range cuts, and four requested overrides;
- `constructorDefaults`: combined-list process defaults observed before overrides;
- `effective`: native version and registered constructor name, applied cuts, actual atomic-relaxation activity, Auger parameter, unchanged cut-handling policy, registered gamma/electron/positron process state, and gamma grouping.

The service verifies the native constructor identity, cuts, resolved defaults, and applied overrides before accepting the spectrum. The setup panel shows the displayed spectrum's applied physics separately from the next requested settings. Spectrum CSV, ROI reports, expected-line/tally CSV and JSON exports use the spectrum snapshot, including after current GUI edits. Legacy spectra without provenance are labelled unknown and cannot accumulate with known physics.

File-based random-engine checkpoints now have a `.physics.json` companion. Native and managed boundaries reject incompatible or untagged existing checkpoints. The native boundary also checks the exact Geant4 version before restoring. In-memory daemon random-stream reuse is tied to the worker's physics, and an attempt to preserve a stream across a physics change is rejected. Missing checkpoint files retain the prior seed-fallback behavior.

## Measured feature fixtures

Measurements below were made on the shared Windows x64 host (28 logical processors, Intel64 family 6/model 183/stepping 1), using the Release native worker. Each spectral comparison has **100,000 histories, one worker thread, seed 4321, 0.1 mm cuts**, default NaI detector assembly, bare air, a 2.5 mm point/disk source at **10 mm standoff**, and independent photons. Raw physical deposition counts are compared, without interpreting detector broadening. Low-energy cases use 2,048 channels over 0–100 keV; the 3 MeV case uses 0–4,000 keV. Native elapsed run time excludes process launch and initial worker initialization. Timing was not isolated from other host activity.

| Fixture / explicit override | Baseline / override time (s) | Baseline / override hits | Histogram L1 difference |
|---|---:|---:|---:|
| 60 keV; fluorescence + Auger disabled | 5.8394 / 2.6793 | 32,895 / 32,917 | 9,452 |
| 30 keV; Rayleigh disabled | 2.5488 / 2.9058 | 22,697 / 22,863 | 634 |
| 3 MeV; electron + positron bremsstrahlung disabled | 4.6457 / 4.6986 | 13,461 / 13,441 | 2,528 |

The 60 keV fluorescence fixture had **4,370 versus 25 counts** in the 25–35 keV escape region. The regression requires a difference exceeding five times the square root of the summed counts; the observed diagnostic was 65.54. This tests the relevant escape feature rather than requiring a visible change in an arbitrary spectrum.

Separate 2,000-history trajectory fixtures observed **70 / 0 `Rayl` steps** at 30 keV and **217 / 0 `eBrem` steps** at 3 MeV. The latter photons create and transport energetic secondary electrons; there is no electron-killing fixture or new production source mode. With fluorescence retained, the 60 keV Auger fixture observed **12,502 / 106 electron tracks below 5 keV** for Auger enabled/disabled. Process registration and atomic-de-excitation state were independently checked in native metadata. The multi-thread regression also verifies that disabled processes do not reappear on worker threads.

## Constructor comparison

Same 100,000-history 60 keV fixture, all overrides at constructor default. Three repeated runs per constructor used the same seed. Entries are native elapsed median and observed range, not a speed ranking. The shared host produced large timing variation.

| Constructor | Median seconds | Min–max seconds | Raw hits | Histogram L1 vs Option 4 |
|---|---:|---:|---:|---:|
| Option 1 | 10.7406 | 2.5620–11.7394 | 32,978 | 1,473 |
| Option 2 | 10.7384 | 3.5715–13.9599 | 32,982 | 1,533 |
| Option 3 | 14.1524 | 4.0713–14.5425 | 32,872 | 1,385 |
| Option 4 | 8.7859 | 5.5974–15.4532 | 32,895 | 0 |
| Livermore | 9.4660 | 5.8618–11.2489 | 32,919 | 1,392 |
| Penelope | 8.9722 | 4.8282–9.2028 | 32,866 | 1,415 |

L1 is the sum of absolute channel-count differences. It is descriptive, not an accuracy metric or a significance test: different models change random-number consumption. There are no speed assertions. Physical-process disablement intentionally changes the experiment and must not be treated as equivalent-accuracy optimization.

## Verification and boundaries

Final verification completed successfully:

| Check | Result |
|---|---|
| `dotnet build --no-restore` | 0 warnings, 0 errors |
| Native `g4_worker_nai/build.bat` Release build | Passed |
| PhysicalAcquisitionRegression `--native` | Passed, including all three source modes and real Co-60 coincidence preservation |
| DecayAcquisitionRegression `--native` | Passed, including checkpointed split-mixture equivalence |
| ExpectedLinesRegression | Passed |
| ContinuousRenderingRegression | Passed |
| EngineStartupRegression `--native` | Passed, including UI state, real warmup cancellation/join and checkpoint isolation |
| PhysicsConfigurationRegression (managed + `--native`) | Passed; all six constructors, native feature fixtures and timing comparisons |
| Final PhysicsConfigurationRegression `--native --skip-benchmarks` | Passed after reporting/validation refinements, including foreign-version checkpoint rejection and fluorescence-only disablement |

Run the managed checks with `dotnet run --project tests/PhysicsConfigurationRegression`. Add `-- --native` for native constructors, fixtures, and benchmarks. `-- --native --skip-benchmarks` runs the native validation and lifecycle regressions without repeating timing experiments.

Automated coverage includes the measured pre-change histogram, validation without fallback, JSON round trips, actual constructor identity and cuts, all six constructors and explicit overrides, constructor-default restoration, geometry/material reinitialization, two-thread transport, process registration and feature effects, resident reuse/restart, isolated warmup followed by changed physics, active-service exclusion, Continuous Run stop/change/restart, mixed-spectrum rejection, immutable snapshots, checkpoint compatibility, persistence, and exports. The baseline hash and version assertion intentionally require review when changing Geant4 or its data libraries.

The Avalonia tab was inspected in the running workspace build using the Computer Use skill: constructor/default values, visible mm units, atomic and advanced controls, scrollable explanations/provenance, editable cut, and Reset to Defaults. Automated view-model tests cover acquisition/trajectory freeze; visual inspection is not a substitute for native process checks.

This milestone adds no optical transport, geometry or environment features, electron killing, local deposition shortcuts, kerma, thick-target X-ray approximation, or extra production source-mode UI. A future explicit transport-policy configuration should be separate from these EM constructor/process settings; no inactive transport controls are exposed. Validation and measured constructor defaults here target installed Geant4 11.4.3; other releases and platform/data-library combinations need fresh baseline verification. The timing samples are local diagnostics, not portable benchmark claims.

## API/source audit

Official [EM constructor guide](https://geant4.web.cern.ch/documentation/dev/plg_html/PhysicsListGuide/electromagnetic/index.html) and [Geant4 11.4 physics-process documentation](https://geant4.web.cern.ch/documentation/dev/bfad_html/ForApplicationDevelopers/TrackingAndPhysics/physicsProcess.html) were checked alongside installed source under `C:/Custom/Geant4/source/geant4-11.4.3`:

- `source/run/src/G4VUserPhysicsList.cc`: cut application semantics;
- `source/physics_lists/constructors/electromagnetic/src/G4Em*Physics*.cc`: constructor identity, parameter reset, models, and process registration;
- `source/physics_lists/constructors/decay/src/G4RadioactiveDecayPhysics.cc`: relaxation defaults applied during process construction;
- `source/processes/electromagnetic/utils/src/G4EmLowEParameters.cc`: Auger enabling fluorescence;
- `source/processes/electromagnetic/utils/src/G4VAtomDeexcitation.cc`: actual initialization and relaxation gates;
- `source/processes/management/src/G4ProcessManager.cc`: removal and activation lifecycle requirements.
