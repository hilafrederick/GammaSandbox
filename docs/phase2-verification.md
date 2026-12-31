# Phase 2 verification — 20 October 2026

**Update for 1.0.0-beta.1:** Commit [`c3fde5d`](https://github.com/hilafrederick/GammaSandbox/commit/c3fde5dd14307acc3524536355416033b5ddf1f3) shortened the `hpge-bulletized` copper contact pin from 32.6 mm to 32.0 mm and added clearance validation in the managed application and native worker. The fix predates both the original manuscript runs and beta.1. A sampled Geant4 audit of the installed beta.1 build found zero overlaps in 59 tested configurations covering all 20 detector presets, the built-in containers and encapsulations, environment settings, and fitted and example setups. The six HPGe manuscript runs replayed at 1, 10, and 100 mm with all 13 output files matching the archive by SHA-256.

## Outcome and conflict

The library has 20 built-in configurations plus three custom starting points. Both protected presets passed complete pre-change configuration/reference-width comparisons, full detector IPC comparisons after switching from every entry, legacy full-configuration loading, immutable native geometry/material/scoring/response source guards, fixed-seed raw-spectrum equality and byte-identical protected 2D/3D renders.

**Historical finding:** At this milestone, sampled native overlap checking found that `ContactPin_Phys` overlapped `DeadLayer_Phys` in `hpge-bulletized` by approximately 141 µm at the rounded bore tip. The constructor was preserved at that stage so the pre-change fixed-seed spectra could be compared. The large coaxial preset used a 54 mm pin and passed its overlap check. All other built-in detectors passed the sampled overlap checks.

## Build and regression results

- Initial and final requested managed builds succeeded with **zero compiler warnings and errors**.
- Repository `GammaSandbox/native/g4_worker_nai/build.bat` succeeded with MSVC/Visual Studio 18 2026 and installed **Geant4 11.4.3**, including the new source file. No compiler warnings/errors were emitted. CMake's pre-existing optional `WrapVulkanHeaders` lookup reports missing Vulkan headers; this headless worker builds successfully.
- All eight existing regression projects passed: ContinuousRendering, DecayAcquisition, EngineStartup, ExpectedLines, PhysicalAcquisition, PhysicsConfiguration, Projection and SpectrumPlayback. Projection includes 3600 orbit-angle checks and 24 rendered track views. Spectrum processing, CSV behavior, integer counts and Gaussian conservation retain their existing checks.
- Additional native PhysicalAcquisition and DecayAcquisition regressions passed after detector-snapshot integration: all three source modes, single histories/custom channels, linked increments, explicit Stop, independent photons, Co-60 physical summing, pulse chronology, split-mixture equivalence and finite-source acquisition.
- New `DetectorLibraryRegression` passed all 23 IDs, metadata/application checks, family switching, protected payload restoration, shape/IPC persistence round trips, old full-configuration loading, custom isolation, invalid-input rejection and the two-point BEGe fit.
- Fixed-seed protected comparisons used 4096 histories, one thread, seed 24680, 661.657-keV photons; both original raw histogram arrays matched exactly. The source-scoring and complete response implementation hashes match the pre-edit baseline.
- 40 2D/3D images were rendered, one pair for each built-in preset. Protected images match original-control references byte-for-byte; representative rectangular, well and coaxial images were visually inspected. The new shapes, labels, material themes and framing were corrected based on those renders.
- Density tests in one persistent worker exercised 1.01× nominal, nominal and repeated 1.01× densities for new HPGe, CZT, BGO and CeBr3. Native reported densities matched; protected Ge/NaI definitions retained nominal density in that same process. Fresh-process protected raw arrays still matched exactly afterward.
- Test restores report environmental `NU1900` warnings when the NuGet vulnerability service cannot be reached. These also appeared in existing test projects. No new C# compiler warning remains.

## Transport smoke tests

25 cases cover all 20 built-ins, every new material and all three topologies. Every case used:

- One independent monoenergetic photon per history, 4096 histories, one worker thread, seed 13579.
- Bare air; a 2.5-mm-radius thin disk on axis, all detector/source offsets and angles zero. External detectors use 10-mm entrance-window standoff. Front wells use a disk 10 mm above the clear cavity floor.
- `G4EmStandard_opt4`; gamma/electron/positron production range cuts all 0.1 mm. Reported defaults: fluorescence, Auger, Rayleigh and electron/positron bremsstrahlung enabled; deexcitation ignores production cuts.
- 2048 bins across 0–3000 keV, 1.46484375 keV/bin. Tables and CSV files contain raw event counts, with no efficiency normalization. The scored fraction below is a smoke-test result in this geometry, not a calibrated efficiency specification.
- Native audit enabled: 2000 sampled surface points per physical placement, zero requested overlap tolerance. Audit sampling and Boolean-solid volume estimation consume random numbers, so these smoke runs deliberately do **not** replace the no-audit fixed-seed baseline comparisons. Geant4 Boolean-solid volumes are estimates; the independent semiconductor volume comparison uses 0.5% relative tolerance.
- Checks require nonzero deposited energy, no histogram energy above the incident photon beyond bin granularity, the active `Crystal_Log` scoring identity, preset density and integer stoichiometry reconstructed from native mass fractions/atomic masses. Independent semiconductor active volumes are compared to the display's analytical dimensions. Trajectory recording is exercised in every case. No common photopeak requirement is imposed on plastic or thin CdTe.

The table's uncertainty is one binomial standard error of the scored-history fraction, sqrt(p(1-p)/4096). There is no measured detector-reference spectrum or efficiency tolerance; these are transport/spectrum smoke tests, not quantitative response validation. Matching a Gaussian width only checks the empirical broadening.

Local reproducible evidence lives under ignored `artifacts/phase2/`: complete case configurations, actual physics reports, native geometry/material/placement audit JSON in `smoke.json`, per-case raw/Gaussian CSV files, complete native logs and rendered PNGs. The protected audit warning is in `hpge-bulletized.log`.

## Reproduction

Run from the repository root with the required Geant4 installation configured. The original checks used a local development checkout.

```powershell
dotnet build GammaSandbox\GammaSandbox.csproj
cmd /c GammaSandbox\native\g4_worker_nai\build.bat
dotnet run --project tests/DetectorLibraryRegression -- --native --smoke --density
dotnet run --project tests/DetectorLibraryRegression -- --render
# Run source_guards.py using Python 3 (the bundled runtime also works).
```

`baseline/` contains original numeric snapshots, fixed-seed raw arrays, source hashes and the four protected visual references. `--capture` was used before implementation for the numeric/raw snapshots; it must not be used to approve changed protected values. `--catalog` regenerates the catalog from the definitions.

## Verification not completed and physical limits

Acquisition settings freeze: Source, Detector, Environment, Physics and Settings menus disable throughout batch acquisition, continuous acquisition and trajectory generation. The common setup-dialog entry point also guards keyboard shortcuts. Model setters, preset commands and source collections/rows reject queued changes until the operation completes, including cancellation cleanup. Display/playback controls remain usable. `ContinuousRenderingRegression` exercises the real window menu bindings, queued handlers, settings/row/collection changes, unchanged serialized configuration and post-run unlocking in all three run states, plus 20 consumer/render cycles. Managed regression projects and native physical/decay acquisition checks pass; protected source guards and detector baselines pass. The application build reports zero warnings/errors; some test projects report the existing offline NuGet vulnerability-audit warning NU1900.

Live keyboard navigation, file-picker interaction and dragging/orbiting inside the desktop app were not manually exercised. Compiled XAML, model selection tests and offscreen Avalonia renders cover the available UI checks. The legacy monolithic 25-stage `--test-ipc` suite was not run in full; focused existing regressions and the new per-preset native matrix were run instead. Sampled overlap checks are not a proof that every possible geometric overlap is absent.

No manufacturer-matched housing/electrode drawing, measured multi-energy calibration, quantitative efficiency/peak-to-Compton reference, detector electric/optical readout model, intrinsic background, new anti-coincidence or new dead-time model was supplied or validated. The primary sources, approximation classes and detailed model boundaries are in [the implementation notes](phase2-detector-library.md) and [per-preset catalog](detector-presets.md).

## Cases recorded in October 2026

| Preset ID | Photon energy (keV) | Scored histories | Scored fraction ±1σ (%) | Active volume (mm³) | Sampled overlaps |
|---|---:|---:|---:|---:|---|
| `nai-3x3` | 661.657 | 857 | 20.92 ± 0.64 | 347499.99 | none reported |
| `nai-2x2` | 661.657 | 550 | 13.43 ± 0.53 | 102962.96 | none reported |
| `nai-well-3x3` | 661.657 | 2325 | 56.76 ± 0.77 | 336163.05 | none reported |
| `hpge-bulletized` | 59.5 | 150 | 3.66 ± 0.29 | 122846.03 | historical pin overlap |
| `hpge-bulletized` | 1332 | 419 | 10.23 ± 0.47 | 122846.03 | historical pin overlap |
| `labr3-2x2` | 661.657 | 648 | 15.82 ± 0.57 | 102962.96 | none reported |
| `bgo-2x2` | 661.657 | 848 | 20.70 ± 0.63 | 102962.96 | none reported |
| `nai-well-2x2` | 661.657 | 1591 | 38.84 ± 0.76 | 93805.47 | none reported |
| `hpge-well` | 59.5 | 3954 | 96.53 ± 0.29 | 210968.59 | none reported |
| `hpge-well` | 1332 | 2038 | 49.76 ± 0.78 | 210968.59 | none reported |
| `cebr3-2x2` | 661.657 | 647 | 15.80 ± 0.57 | 102962.96 | none reported |
| `hpge-large-coaxial` | 59.5 | 387 | 9.45 ± 0.46 | 308304.25 | none reported |
| `hpge-large-coaxial` | 1332 | 595 | 14.53 ± 0.55 | 308304.25 | none reported |
| `hpge-broad-energy` | 59.5 | 1447 | 35.33 ± 0.75 | 106902.11 | none reported |
| `hpge-broad-energy` | 1332 | 686 | 16.75 ± 0.58 | 106902.11 | none reported |
| `sri2-1p5x1p5` | 661.657 | 385 | 9.40 ± 0.46 | 43437.50 | none reported |
| `bgo-3x3` | 661.657 | 1206 | 29.44 ± 0.71 | 347499.99 | none reported |
| `gagg-2x2` | 661.657 | 746 | 18.21 ± 0.60 | 102962.96 | none reported |
| `csi-2x2` | 661.657 | 614 | 14.99 ± 0.56 | 102962.96 | none reported |
| `czt-15` | 661.657 | 113 | 2.76 ± 0.26 | 2249.55 | none reported |
| `czt-20` | 661.657 | 197 | 4.81 ± 0.33 | 5999.20 | none reported |
| `cdte-planar` | 59.5 | 242 | 5.91 ± 0.37 | 199.80 | none reported |
| `cdte-planar` | 1332 | 17 | 0.42 ± 0.10 | 199.80 | none reported |
| `pvt-3x3` | 661.657 | 407 | 9.94 ± 0.47 | 347499.99 | none reported |
| `pvt-5x5` | 661.657 | 740 | 18.07 ± 0.60 | 1608796.25 | none reported |
