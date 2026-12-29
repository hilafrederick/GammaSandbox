# GammaSandbox — A Geant4-Based Virtual Laboratory for Gamma-Ray Spectrometry

**Download for Windows 11 (x64) — `v1.0.0-alpha.9`:**
- **[Download Windows Installer (`Setup.exe`, 117 MiB)](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-alpha.9/GammaSandbox-v1.0.0-alpha.9-Setup.exe)** — recommended for most users (no .NET or Geant4 setup required)
- **[Download Portable Archive (`portable.zip`, 134 MiB)](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-alpha.9/GammaSandbox-v1.0.0-alpha.9-win-x64-portable.zip)** — unzip and run `GammaSandbox.exe`
- [Release notes & SHA-256 checksums](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9) (`SHA256SUMS.txt`) · Alpha builds are unsigned, so Windows SmartScreen may show an "unknown publisher" prompt.

**GammaSandbox** is an open-source desktop research and educational platform for gamma-ray spectrometry simulation, radiation detector modelling, and multichannel analyser (MCA) training. It couples a reactive **Avalonia 11.3.12 (.NET 10)** desktop interface and **ScottPlot 5** real-time charting with a headless, multithreaded **C++17 Geant4 11.4.3** Monte Carlo transport engine (`g4_worker_nai`).

Developed by the **Department of Science and Technology — Philippine Nuclear Research Institute (DOST-PNRI)**, GammaSandbox targets:
- **Hands-on spectrometry education** without physical radioactive sources
- **Sourceless efficiency calibration planning** and geometry/matrix efficiency transfer
- **Transparent true coincidence summing (TCS) studies** with reproducible particle-history inspection

> **Alpha Pre-Release Status (`1.0.0-alpha.9`)**
> GammaSandbox is currently released as an **alpha pre-release** for research, teaching, and exploratory modelling. **All reported efficiencies and uncertainties reflect simulated counting statistics only.** External code-to-code benchmarking and detector-specific experimental validation remain essential before applying simulated efficiencies to quantitative laboratory measurements. See [Validation Status & Limitations](#validation-status--limitations) below.

---

## Downloads & Quick Start (Windows 11 x64)

Download release assets from the [GitHub Releases page](https://github.com/hilafrederick/GammaSandbox/releases) and verify their SHA-256 hashes against `SHA256SUMS.txt`:

1. **Windows Installer (`GammaSandbox-v1.0.0-alpha.9-Setup.exe`)**
   - Self-contained Windows x64 installer (no .NET SDK or separate Geant4 installation required).
   - Installs to `Program Files\GammaSandbox` with Start Menu / optional Desktop shortcuts and runs a one-time Geant4 warmup check.
   - Local preferences and user templates are stored in `%APPDATA%\GammaSandbox\`.
2. **Portable Package (`GammaSandbox-v1.0.0-alpha.9-win-x64-portable.zip`)**
   - Extract to any writable folder and run `GammaSandbox.exe` directly.
   - Includes a sibling `config\` directory so renderer preferences and user templates remain local to the portable folder (no registry entries or AppData writes required).

> **Note:** Alpha Windows executables are **not yet Authenticode code-signed**; Windows SmartScreen may show an "unknown publisher" warning. Verify the downloaded file's SHA-256 checksum before running.

### Running Your First Simulation

1. Open **Experiment Setup** (**Ctrl+,**) to select the source, detector, environment/shielding, materials, acquisition/MCA settings, and physics constructor. **Show errors** jumps directly to any blocking field; **Review changes** previews what **Save** will keep, recalculate, or clear.
2. On **MCA Spectrum**, set the history or effective-time increment and CPU threads, then press **F5** (or toggle **F6** for continuous live playback). **Stop** (**Esc**) keeps completed 10,000-history chunks; **Resume** (**F5**) finishes the pending target.
3. Inspect automatic or manual ROIs in the analysis table (net area, CPS, FWHM, efficiency ± σ_stat, and **FEPE / Apparent / Unavailable** classifications). Press **Enter** on a row for [efficiency reporting details](docs/efficiency-reporting.md). Export results via **File → Export results** (CSV, JSON, ROI report CSV, expected-line CSV, PNG).
4. Open **3D Events & Geometry** and press **F5** (**Trace new**) to visualize particle tracks (γ, e⁻, e⁺, α/recoil) and energy-scaled interaction markers overlaid on the Geant4 detector/source/shield geometry. Open **2D Schematic** to inspect axial cross-sections with optional dashed Geant4 mesh contours and the clickable **Parts** inspector.
5. Check **Worker Logs** for live transport progress, warnings, and [local crash diagnostics](docs/worker-crash-diagnostics.md).

---

## Key Capabilities

| Module | Summary |
| --- | --- |
| **Source** | Radioactive decay (**125 nuclides and isomers** plus **2 equilibrium series presets** = 127 entries in `data/radionuclides.json`; multi-nuclide mixtures with decay-during-acquisition kinetics), independent discrete gamma lines, and continuous photon histograms. Point/thin disc (optional encapsulation, including Type M foil), cylindrical vial/tube, and Marinelli beaker geometries with configurable matrices, densities, and walls. |
| **Detector library** | **20 built-in presets + 3 custom starting templates**: solid scintillators (NaI(Tl), CsI, LaBr₃, CeBr₃, BGO, SrI₂, GAGG, PVT), NaI(Tl)/HPGe well counters, coaxial and broad-energy HPGe, and planar CZT/CdTe. Explicit dead layers, windows, reflectors, housings, optical guides, and effective PMT backing mass; independent 3D position and tilt. See [detector catalog](docs/detector-presets.md). |
| **Environment & shielding** | Bare air or vacuum, cylindrical Pb/Sn/Cu graded shield castle (100 / 1.5 / 1 mm), stacked 50 mm Pb brick cave, laboratory counting room with Al bench, attenuation plate (optional narrow-beam aperture), low-energy X-ray filter, backscatter block, and custom 3D objects/materials. |
| **Physics** | Six Geant4 11.4.3 EM constructors (Standard EM Options 1–4, Livermore, Penelope); independent γ / e⁻ / e⁺ production range cuts (default `0.1 mm`); toggles for atomic fluorescence, Auger emission, Rayleigh scattering, bremsstrahlung, and γ–γ angular correlations; configurable coincidence resolving window (default `10 µs`). See [physics settings](docs/physics-settings.md). |
| **Acquisition & reproducibility** | Bounded batch runs (histories or effective live time, chunked commits, Stop/Resume, selectable CPU threads) and continuous live playback (real-time to uncapped). Full CLHEP PRNG state checkpointing with physics/source provenance compatibility guards. See [reproducible acquisition](docs/settings-and-reproducible-acquisition.md). |
| **MCA Spectrum & ROIs** | 64–32,768 channels; raw vs. broadened overlays; instant re-broadening from stored raw counts (stochastic Gaussian sampling or discrete convolution) using `FWHM(E) = a + b√(max(0, E + cE²))` in MeV; Gaussian fits; expected-line markers; linear/log display; automatic/manual ROIs with linear continuum subtraction and Poisson counting uncertainty. |
| **3D, 2D & diagnostics** | OpenGL ES 3 / ANGLE 3D viewport (`Lit`, `Scientific`, `Wireframe`, `Solid shaded` with per-style fill opacity) with automatic **Native Software 3D** fallback and **Classic Compatibility** mode; interactive **Vector 2D** schematic with dashed Geant4 mesh verification overlay and Parts inspector; live **Worker Logs**. See [rendering & recovery](docs/rendering-release-and-recovery.md). |
| **Import / export & examples** | Save/load versioned setup templates (`.gsx.json`) and legacy detector JSON; export spectra (CSV, JSON), ROI/expected-line reports (CSV), and plot images (PNG). |

---

## System Architecture

GammaSandbox decouples interactive UI rendering and post-processing from multithreaded particle transport via structured JSON IPC over stdin/stdout pipes:

```mermaid
flowchart LR
    subgraph UI["Avalonia 11.3.12 (.NET 10) Desktop Application"]
        VM["MainViewModel\n(State, Broadening, ROI Engine)"]
        Plot["ScottPlot 5 MCA Display"]
        View2D["2D Vector Schematic\n(Mesh Overlay & Parts Inspector)"]
        View3D["3D Viewport\n(ANGLE OpenGL ES 3 / Software 3D)"]
        Logs["Worker Logs & Diagnostics"]
        Svc["Geant4SimulationService\n(Process, IPC & Checkpoints)"]
    end

    subgraph Engine["Headless Native Engine (C++17 / Geant4 11.4.3 MT)"]
        Worker["g4_worker_nai.exe\n(Transport, Scoring, Tracks)"]
        Exporter["g4_geometry_export.exe\n(Read-Only Mesh & Descriptor Export)"]
    end

    VM --> Plot
    VM --> View2D
    VM --> View3D
    VM --> Svc
    Svc --> Logs
    Svc <-->|JSON / CLHEP PRNG state| Worker
    View2D -.->|Temp export package| Exporter
    View3D -.->|Temp export package| Exporter
```

- **No Qt or visualization plugins** are required or bundled inside `engine\`.
- Run checkpoints (`g4_engine_status`) store the CLHEP random-engine state together with physics and source companion metadata so incompatible acquisitions cannot be combined. Checkpoints are **in-memory application-session state**; exported spectrum files do not support resuming after closing the application.
- For radioactive decay, all energy deposits inside the active crystal within `[0, W)` after an initiating decay sum into a single pulse (capturing true coincidence summing). Random coincidences and pulse pile-up between unrelated decays are excluded.

---

## Example Configurations & Preset Catalogs

Ready-to-open example setups, measurement starters, and editable preset catalogs are included in the repository and staged into `data\` alongside the executable:

| Path | Contents |
| --- | --- |
| [`GammaSandbox/data/examples/`](GammaSandbox/data/examples/) | `detector-nai.gsx.json` (70 mm NaI(Tl) detector), `source-cs137.gsx.json` (18.5 kBq Cs-137 disc at 25 mm), `environment-shield.gsx.json` (offset shield panel with custom borated polyethylene), and [`USER_MODELS.md`](GammaSandbox/data/examples/USER_MODELS.md). |
| [`GammaSandbox/data/measurement-starters/`](GammaSandbox/data/measurement-starters/) | Embedded starter templates for attenuation plate, backscatter block, lead brick cave, and low-energy filter experiments. |
| [`GammaSandbox/data/presets/`](GammaSandbox/data/presets/) | Editable JSON catalogs for detectors, environments, containers, encapsulations, and source presets, plus [`README.md`](GammaSandbox/data/presets/README.md). |
| [`GammaSandbox/data/radionuclides.json`](GammaSandbox/data/radionuclides.json) | 127-entry radionuclide catalog (125 nuclides/isomers + 2 equilibrium series presets). |

---

## Manuscript Reproducibility Materials

The [`reproducibility/`](reproducibility/) folder archives the ancillary data and scripts accompanying the draft preprint:

> Frederick C. Hila, *"GammaSandbox: A Geant4-based virtual laboratory for gamma-ray spectrometry"* (DOST-PNRI, 2026; reference build `1.0.0-alpha.9`, revision `88870f3`).

It contains:
- All **22 production run spectra and ROI tables** (`10^6` histories each: 14 Co-60 TCS runs and 8 Marinelli matrix-transfer runs)
- Serialized JSON definitions for the 4 detector presets used (`nai-3x3`, `nai-well-3x3`, `hpge-bulletized`, `hpge-large-coaxial`)
- `analysis.py` (standard-library Python 3) to recompute all net peak areas, uncertainties, efficiencies, TCS factors, matrix ratios, and common-window sensitivity checks
- `figures.py` (NumPy + Matplotlib) to regenerate vector plots `cobalt.pdf` and `matrix.pdf`
- `Bench.csproj` and `Program.cs` transport driver to re-run individual or all 22 configurations
- Verification summaries (`angular.txt`, `timing.txt`) and version-pinned `supplementary/` catalog snapshots (`radionuclides.csv`, `detector-presets.md`, `physics-settings.md`)

See [`reproducibility/README.md`](reproducibility/README.md) for provenance notes and exact commands.

---

## Validation Status & Limitations

### What has been verified internally
- **Cascade angular correlation (Co-60, vacuum, 80,000 decays):** Measured anisotropy ratio `R = 1.1044 ± 0.0101` vs. theoretical `1.1101` (0.57σ).
- **Coincidence time gating (Po-212 / Co-60):** Recorded Po-212 fractions matched `1 - 2^(-W/t_1/2)` (21.25% vs. 20.98% at 0.1 µs; 90.44% vs. 90.51% at 1 µs); expanding Co-60 window from 10 µs to 1 ms left raw channels unchanged.
- **Thread & checkpoint reproducibility:** Identical raw and broadened SHA-256 checksums across 1 thread, 4 threads, and a run paused at 100,000 histories for 25 traced 3D events then resumed to 150,000 histories (same Windows build, worker, and datasets).
- **Automated regression & CTest suites:** Native geometry/physics CTests, protected source-code guards, and managed/native .NET regression suites (see below).

### Current limitations & pending work
- **Not experimentally validated for absolute laboratory calibration:** External code-to-code benchmarking (e.g., FLUKA, EGSnrc, P-TReCK-TCS, ICRM TCS benchmarks) and multi-energy/matrix experimental validation remain future work.
- **Counting-statistics uncertainties only:** Reported uncertainties exclude peak-window/continuum-model bias, nuclear data, material composition, density, and detector geometry tolerances.
- **Simplified detector response & counting effects:** Energy broadening uses an empirical Gaussian FWHM curve and omits light-collection non-uniformity, charge trapping, incomplete charge-collection tails, electronic shaping, dead time, random pile-up, and ambient background.
- **Representative preset parameters:** Several detector presets carry representative dimensions or empirical resolution curves whose original calibration source was not recorded; see [`docs/detector-presets.md`](docs/detector-presets.md).
- **Preserved geometry overlap finding:** Sampled native overlap checking reports `ContactPin_Phys` overlapping `DeadLayer_Phys` by ~141 µm at the rounded tip in the legacy protected `hpge-bulletized` preset (kept unchanged to preserve baseline parity). See [`docs/phase2-verification.md`](docs/phase2-verification.md).
- **Platform & qualification status:** Packaged releases target **Windows 11 x64** only; end-to-end testing on Linux and macOS remains future work. Clean-machine install/upgrade/uninstall qualification, native-resolution presentation timing, and independent release review remain pending (see [`docs/rendering-release-and-recovery.md`](docs/rendering-release-and-recovery.md)). Cross-platform bitwise PRNG equality is not guaranteed.
- **Windows code signing:** Alpha installers/executables are unsigned.
- **Commercial-use restriction on bundled physics data:** `engine\data\G4EMLOW8.8\README` restricts G4EMLOW 8.8 to **noncommercial use within Geant4**. See [License & Third-Party Acknowledgments](#license--third-party-acknowledgments).

---

## Building from Source (Windows 11 x64)

### Prerequisites
- **.NET 10 SDK** (tested with .NET SDK 11.0.101 targeting `net10.0`)
- **Visual Studio 2022 or 2026** (MSVC C++17 x64 build tools) and **CMake 3.20+**
- **Geant4 11.4.3** built with Multi-Threading (MT) enabled in Release configuration, plus datasets `G4EMLOW 8.8`, `G4ENSDFSTATE 3.0`, `PhotonEvaporation 6.1.2`, and `RadioactiveDecay 6.1.2`
- **Python 3** (for source guards and reproducibility scripts)
- *(Optional)* **Inno Setup 6** (for compiling the Windows installer)

### 1. Build the Native Geant4 Worker & Geometry Exporter
```cmd
set GEANT4_DIR=C:\Custom\Geant4
GammaSandbox\native\g4_worker_nai\build.bat
```
Compiles `g4_worker_nai.exe` and `g4_geometry_export.exe` into `GammaSandbox\native\g4_worker_nai\build\Release\`. Set `CMAKE_EXE` or `CMAKE_GENERATOR` if needed; see `build.bat` for details.

### 2. Build & Launch the Desktop Application
```cmd
dotnet restore GammaSandbox.slnx
dotnet build GammaSandbox\GammaSandbox.csproj -c Release
dotnet run --project GammaSandbox --launch-profile "GPU and Vector"
```
Use `--launch-profile "Classic Compatibility"` to test the reference Skia 2D/3D renderers.

### 3. Build the Windows Installer & Portable Package
> **Warning:** `build\build-release.bat` **deletes the entire `dist\` folder** in the checkout where it runs. Use a clean copy or ensure nothing valuable is kept in `dist\`.

```cmd
set KEEP_STAGING=1
build\build-release.bat
```
This compiles the native binaries, publishes self-contained `win-x64` GammaSandbox, verifies precompiled Avalonia XAML markers, stages transitive native runtime DLLs via `dumpbin` (verifying zero Qt/visualization DLLs leak into `engine\`), stages the minimal Geant4 datasets, bundles docs/notices, and compiles `dist\GammaSandbox-v1.0.0-alpha.9-Setup.exe`. With `KEEP_STAGING=1`, `dist\staging\` is retained so you can package a portable ZIP (add an empty `config\` subfolder inside for portable preferences/templates).

### Keyboard Shortcuts
| Shortcut | Action |
| --- | --- |
| **Ctrl+,** | Reopen the last Experiment Setup section |
| **Ctrl+1 … Ctrl+6** | Jump to Source, Detector, Environment, Acquisition & MCA, Materials & Media, Physics |
| **Ctrl+Tab / Ctrl+Shift+Tab** | Next / previous Setup tab |
| **F5** | Run / Add / Resume on MCA; Trace new in 3D |
| **F6** | Toggle Continuous mode on MCA; switch editor/preview in Setup |
| **Esc** | Dismiss popup/edit, stop active work, or prompt for unsaved Setup changes |
| **A / L / + / −** | Fit, toggle log Y, or zoom energy axis (plot focus) |
| **Up / Down** | Scale peak height without changing energy range |
| **Left / Right** | Step MCA cursor by 1 channel (10 with Shift) |
| **Ctrl+S / Ctrl+Shift+S / Ctrl+P** | Export spectrum CSV, spectrum JSON, or plot PNG |
| **Ctrl+F** | Focus search in Worker Logs or searchable library |

---

## Verification and Regression Tests

From the repository root, run the native CTests, source guards, and regression suites (native flags require the built worker and Geant4 environment):

```powershell
# Source guards & native CTests
py -3 tests\DetectorLibraryRegression\source_guards.py
ctest --test-dir GammaSandbox\native\g4_worker_nai\build -C Release --output-on-failure

# Build Release app and run regression suites
dotnet build GammaSandbox\GammaSandbox.csproj -c Release
dotnet run --project tests\AutoRoiRegression
dotnet run --project tests\CompositeFoilRegression
dotnet run --project tests\ContinuousRenderingRegression
dotnet run --project tests\CustomMaterialsRegression
dotnet run --project tests\DecayAcquisitionRegression
dotnet run --project tests\DecaySeriesRegression
dotnet run --project tests\DecayTimingRegression
dotnet run --project tests\DetectorLibraryRegression
dotnet run --project tests\EngineStartupRegression
dotnet run --project tests\EnvironmentCustomObjectsRegression
dotnet run --project tests\ExpectedLinesRegression
dotnet run --project tests\ExperimentSetupTransactionalRegression
dotnet run --project tests\ExtendedDecaySeriesRegression
dotnet run --project tests\GeometryExportRequestRegression -- <fresh-output-dir>
dotnet run --project tests\PhotonPresetRegression
dotnet run --project tests\PhysicalAcquisitionRegression
dotnet run --project tests\PhysicsConfigurationRegression
dotnet run --project tests\ProjectionRegression
dotnet run --project tests\SceneContractRegression
dotnet run --project tests\SettingsAcquisitionRegression
dotnet run --project tests\SetupTemplateRegression
dotnet run --project tests\SourceStateSyncRegression
dotnet run --project tests\SpectrumPlaybackRegression
dotnet run --project tests\WorkerDiagnosticsRegression
```

Selected native checks accept `-- --native` (for example, `SettingsAcquisitionRegression`, `ContinuousRenderingRegression`, `PhysicalAcquisitionRegression`, `DecayAcquisitionRegression`, `DetectorLibraryRegression`, and `PhysicsConfigurationRegression`). `CustomMaterialsRegression` runs native resident-worker checks directly. A legacy 25-stage end-to-end IPC suite also remains accessible via `dotnet run --project GammaSandbox\GammaSandbox.csproj -- --test-ipc`.

---

## Documentation Index

- [Release notes (`1.0.0-alpha.9`)](RELEASE_NOTES.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)
- [Rendering release, packaging & recovery](docs/rendering-release-and-recovery.md)
- [Detector presets catalog](docs/detector-presets.md) · [Phase 2 library notes](docs/phase2-detector-library.md) · [Phase 2 verification & overlap finding](docs/phase2-verification.md)
- [Physics settings & EM constructors](docs/physics-settings.md)
- [Acquisition & reproducibility contract](docs/settings-and-reproducible-acquisition.md) · [Efficiency reporting](docs/efficiency-reporting.md) · [Worker crash diagnostics](docs/worker-crash-diagnostics.md)
- [User models & `.gsx.json` guide](GammaSandbox/data/examples/USER_MODELS.md) · [Preset catalogs guide](GammaSandbox/data/presets/README.md)

---

## Citation

Machine-readable citation metadata is provided in [`CITATION.cff`](CITATION.cff) (supported by GitHub's *"Cite this repository"* button). If you use GammaSandbox in published work, please cite:

- **GammaSandbox:** F. C. Hila, *"GammaSandbox: A Geant4-based virtual laboratory for gamma-ray spectrometry"*, version `1.0.0-alpha.9` (revision `88870f3`), DOST-PNRI, 2026. Repository: `https://github.com/hilafrederick/GammaSandbox`. *(Draft preprint in preparation; update with DOI once published.)*
- **Geant4:**
  - S. Agostinelli et al., *Geant4—a simulation toolkit*, Nucl. Instrum. Meth. A 506 (2003) 250–303, doi:10.1016/S0168-9002(03)01368-8.
  - J. Allison et al., *Geant4 developments and applications*, IEEE Trans. Nucl. Sci. 53 (2006) 270–278, doi:10.1109/TNS.2006.869826.
  - J. Allison et al., *Recent developments in Geant4*, Nucl. Instrum. Meth. A 835 (2016) 186–225, doi:10.1016/j.nima.2016.06.125.

---

## License & Third-Party Acknowledgments

- **GammaSandbox source code:** Licensed under the [MIT License](LICENSE). You may use, copy, modify, and redistribute GammaSandbox's own code (including commercially) provided copyright and license notices are preserved.
- **Bundled Geant4 physics data restriction:** The Windows packages bundle a subset of **G4EMLOW 8.8**, whose upstream README (`engine\data\G4EMLOW8.8\README`) states: *"DATA ARE \*NOT\* FOR COMMERCIAL USE AND MUST BE USED WITHIN GEANT4."* Obtain permission from the rights holders before any commercial use with the bundled dataset.
- **Third-party software:** Windows packages also bundle Geant4 11.4.3 (Geant4 Software License v1.0), CLHEP (`G4clhep.dll`, LGPL v3 / GPL v3), G4ENSDFSTATE 3.0, PhotonEvaporation 6.1.2, RadioactiveDecay 6.1.2, .NET 10 Runtime, Avalonia UI, Inter font (SIL OFL 1.1), ANGLE (BSD-3-Clause), ScottPlot, SkiaSharp/Skia, HarfBuzzSharp/HarfBuzz, MicroCom.Runtime, Tmds.DBus.Protocol, and Microsoft Visual C++ runtime DLLs. See [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt) for complete notices.

> This product includes software developed by Members of the Geant4 Collaboration ([http://cern.ch/geant4](http://cern.ch/geant4)).

## Funding & Acknowledgements

The development of GammaSandbox and the associated research were primarily funded and monitored by the **Department of Science and Technology — Philippine Council for Industry, Energy, and Emerging Technology Research and Development (DOST-PCIEERD)** under **Project No. 1213067 (2025)**.

**Use of generative AI:** GammaSandbox was developed iteratively with generative AI assistance (Google Antigravity and OpenAI Codex) around defined detector models, scoring rules, and automated verification tests. The author reviewed and takes full responsibility for the software and accompanying documentation.
