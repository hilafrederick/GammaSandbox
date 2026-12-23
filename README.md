# GammaSandbox — Monte Carlo Gamma-Ray Spectroscopy & 3D Simulation Platform

**GammaSandbox** is a desktop simulation and analysis platform for gamma-ray spectrometry, radiation detector engineering, and multi-channel analyzer (MCA) physics. It pairs a reactive **Avalonia 11 (.NET 10)** desktop user interface and **ScottPlot 5** real-time charting with a headless, multi-threaded **native C++ Geant4 Monte Carlo transport engine (`g4_worker_nai`)**.

## Run and inspect an experiment

1. Open **Experiment Setup** with **Ctrl+,**. Set the source and detector, check placement in Environment, and review material assignments, channelization and physics. **Show errors** takes you to a blocking field. **Review changes** explains which results Save will keep, recalculate or clear.
2. On **MCA Spectrum**, set the next increment and CPU threads. Press **F5**. Stop keeps completed chunks. If you stop at 30,000 of 100,000 and change the increment to 7,000, **Resume** still finishes at 100,000. The next **Add** then targets 107,000. See [acquisition and reproducibility](docs/settings-and-reproducible-acquisition.md).
3. Use **Peak tools**, then **Select peak** to choose among overlapping windows. Press Enter on an analysis row for [efficiency and counting uncertainty](docs/efficiency-reporting.md). **Export** and **File → Export results** offer the same five formats, including both reports with the analysis pane collapsed. Exporting during a review returns you to the decision.
4. In **3D Events & Geometry**, trace a new batch or append independent events. Inspect the selected track and its steps in **Event details**. In **2D Schematic**, open **Parts**, choose a component, then fit it or edit it in Setup. **View** follows the active workspace and provides separate application, spectrum and geometry colors.
5. Check **Worker Logs** for [diagnostics and local crash reports](docs/worker-crash-diagnostics.md). Selecting a line pauses the display while the worker continues. **Follow latest** resumes live output.

**File → Save setup file as…** saves the committed experiment or a section. **User Templates** inside Setup works with the draft. Library writes and exports survive Cancel. Setup files and result exports cannot resume a checkpoint after closing the application. See the [template guide](GammaSandbox/data/examples/USER_MODELS.md) and [GUI verification record](docs/gui-verification.md).

## Experiment models

**Physics → Physics settings…** offers six native EM constructors, separate gamma/electron/positron production range cuts, and explicit atomic-relaxation, coherent-scattering, and bremsstrahlung overrides. The established Option 4 / 0.1 mm configuration remains the default. Spectra retain immutable requested/default/effective physics provenance, and physics changes require a new acquisition and worker initialization. See [Physics settings, baseline audit, regression coverage and measured comparisons](docs/physics-settings.md).

**Decay-series stages 1–4:** Th-232 and lower-chain Ra-226 presets use supported activities, with separate evaluated five-line/seven-line independent photon presets. New radioactive presets use conditioned initiating decays, sampled descendant delays, explicit ownership, and a configurable local observation window. Four delayed-response entries retain labeled legacy timing. Full transport remains enabled. See [source models](docs/decay-series-stage1.md), [photon normalization](docs/decay-series-stage2.md), [timing and validation](docs/decay-series-stage3.md), and [profiling, benchmark results, and the optimization decision](docs/decay-series-stage4.md).

**Source → Decay mixtures** includes extended main-branch thorium and uranium gamma-response inventories, including upper-chain uranium emitters and explicit Pa-234m state selection. These are closed-equilibrium response models, with documented delayed/trace omissions. Coupled-chain aging and intrinsic scintillator response remain separate features. See [source scope, nuclear data, and validation](docs/decay-series-stage5.md). The current source protocol is version 5. Older source checkpoints require a new acquisition.

**Phase 2 detector library:** Experiment Setup now groups 20 built-in configurations and three custom starting points, including rectangular CZT/CdTe, additional HPGe/scintillator presets and PVT hosts. See the [preset catalog](docs/detector-presets.md), [material/geometry/response assumptions](docs/phase2-detector-library.md), and [verification report, including the preserved HPGe contact-overlap finding](docs/phase2-verification.md). The existing bulletized HPGe and solid 3-inch NaI configurations, transport and response are preserved.

---

## 🏗️ System Architecture

GammaSandbox separates interactive UI rendering and post-processing from CPU-intensive particle transport via a structured JSON Inter-Process Communication (IPC) pipeline:

```mermaid
flowchart LR
    subgraph UI["Avalonia 11 (.NET 10) Desktop Application"]
        VM["MainViewModel\n(State, Calibration & ROI Engine)"]
        Plot["ScottPlot 5 MCA Display\n(Smeared, Raw, Convolved & Gaussian Fits)"]
        View2D["2D Cross-Section Schematic\n(DetectorSchematicControl)"]
        View3D["3D Event & Geometry Viewport\n(EventDisplay3DControl)"]
        Logs["Worker Diagnostic Logs\n(Live stdout/stderr & Thread Progress)"]
        Svc["Geant4SimulationService\n(Async Process & IPC Manager)"]
    end

    subgraph IPC["Structured File & Pipe IPC"]
        Cfg["Config JSON\n(Geometry, Source, Tally, Seed)"]
        Rndm["Unified CLHEP PRNG State\n(g4_engine_status_<pid>.rndm)"]
        Out["Spectrum & Trajectory JSON\n(Raw Counts, Metadata, 3D Tracks)"]
    end

    subgraph G4["Headless Native C++ Worker (g4_worker_nai.exe)"]
        MT["G4MTRunManager\n(Multi-Threaded Event Loop)"]
        Det["DetectorConstruction\n(NaI, LaBr3, CeBr3, BGO, Well, Bulletized HPGe, Shielding)"]
        Gen["PrimaryGeneratorAction\n(Isotopes, Cascades, Cocktails, Volumetric Sampling)"]
        Step["Stepping / Tracking / Event Actions\n(Active Crystal Scoring & 3D Trajectory Capture)"]
    end

    VM --> Plot
    VM --> View2D
    VM --> View3D
    VM --> Svc
    Svc --> Logs
    Svc --> Cfg
    Svc <--> Rndm
    Cfg --> MT
    Rndm <--> MT
    MT --> Det
    MT --> Gen
    MT --> Step
    Step --> Out
    Out --> Svc
```

---

## 🌟 Key Capabilities

### 1. Headless Multi-Threaded Geant4 Transport Engine (`g4_worker_nai`)
- **Zero GUI Bloat in Native Worker**: Runs headless without Qt, OpenGL, or X11 runtime dependencies, streaming real-time progress and structured JSON outputs back to the .NET host.
- **Configurable Electromagnetic Physics (Option 4 by default)**:
  - Photoelectric absorption with atomic relaxation (characteristic X-ray fluorescence and Auger electrons)
  - Compton (incoherent) and Rayleigh (coherent) scattering
  - Pair production ($\gamma \rightarrow e^- + e^+$) and positron annihilation ($2 \times 511\text{ keV}$ coincidence quanta)
  - Continuous electron/positron ionization ($\text{d}E/\text{d}x$), multiple Coulomb scattering, and bremsstrahlung radiation
- **Deterministic Reproducibility & Linear Additivity**:
  - Per-event Geant4 seeding (`SetSeedOncePerCommunication(0)`) separates event random streams from worker scheduling. Native regression checks compare exact spectrum arrays across run partitions and one/two worker threads on the tested Windows build.
  - Committed CLHEP full-state checkpoints chain consecutive **F5 runs**, **Continuous Mode** batches, and compatible mixed-mode acquisition within the application session. Stop retains completed chunks and Resume finishes the pending target. Standalone service callers also retain `--save-engine-status` / `--restore-engine-status` support with physics/source companions. Changed physical configurations require a new acquisition; incompatible checkpoints are rejected. Spectrum exports do not provide application-restart recovery; cross-platform bitwise equality is not assumed (see the linked reproducibility contract).

---

### 2. Parameterized Detector Topologies & Orientation
GammaSandbox supports three core detector topologies with full material, housing, light guide, and spatial/angular customization:

| Topology | Preset Examples | Key Physical & Geometric Features |
| :--- | :--- | :--- |
| **Solid Cylinder** (`solid_cylinder`) | `3"×3" NaI(Tl)`, `2"×2" NaI(Tl)`, `1"×1" LaBr₃(Ce)`, `2"×2" BGO`, `1"×2" CeBr₃` | Cylindrical crystal ($R, L$) enclosed in a diffuse $\text{MgO}$ optical reflector, outer $\text{Al}$ protective housing, rear $\text{Pyrex}$ optical glass light guide (`LightGuideThicknessMm = 5.0 mm`), and configurable entrance window materials (`WindowMaterial`: $\text{Al}$, $\text{Be}$, or Carbon Composite). |
| **Well-Type Counter** (`well_type`) | `3"×3" Well NaI(Tl)`, `2"×2" Well NaI(Tl)`, `HPGe Well (65×70 mm)` | Re-entrant central blind cavity (`WellRadius`, `WellDepth`) with inner $\text{Al}$ well liner. Supports placing point, disk, or vial/tube sources directly inside the well for near-$4\pi$ geometric efficiency (>70% detection efficiency) and enhanced True Coincidence Summing (TCS). |
| **Closed-End Coaxial HPGe** (`coaxial`) | `Coaxial HPGe (60×60 mm)` | High-purity $\text{Ge}$ crystal ($\rho = 5.323\text{ g/cm}^3$) with bulletized front corner radius (`BulletRadiusMm = 5.0 mm`), thin Beryllium entrance window (`G4_Be`, $0.5\text{ mm}$), cryostat vacuum cup, rear central borehole (`CoreRadius`, `CoreDepth`), outer $n^+$ lithium-diffused dead layer ($0.7\text{ mm}$), and inner $p^+$ boron-implanted contact dead layer ($0.3\text{ mm}$). Energy deposited inside dead layers is excluded from active charge collection. |

- **3D Master Assembly Envelope & Transformations**:
  - **Cartesian Spatial Translations**: Both the detector master assembly envelope and primary source support independent $(X, Y, Z)$ translation offsets (`DetectorXMm`, `DetectorYMm`, `DetectorZMm`, `SourceXMm`, `SourceYMm`, `SourceZMm`, `StandoffDistanceMm`).
  - **Angular Orientations**: Both detector assembly (`G4PVPlacement`) and primary source emission vectors support polar tilt angle $\theta \in [0^\circ, 180^\circ]$ and azimuthal angle $\phi \in [0^\circ, 360^\circ]$.

---

### 3. Comprehensive Radionuclide Library & Source Emission Modes
Sources can be configured in three distinct emission modes:

1. **Radioactive Decay Mode (`data/radionuclides.json`)**:
   - Canonical catalog of **50 radionuclides and natural decay series** in `data/radionuclides.json`:
     - **Calibration & Reference**: **Cs-137** ($661.7\text{ keV}$ + Ba K X-rays), **Co-60** ($1173.2, 1332.5\text{ keV}$ cascade), **Na-22** ($511.0\text{ keV }\beta^+ + 1274.5\text{ keV}$), **Am-241** ($59.5\text{ keV} + 26.3\text{ keV} + \text{Np L X-rays}$), **Cd-109** ($88.0\text{ keV} + \text{Ag K X-rays}$), **Ba-133** ($31\text{–}383.8\text{ keV}$ multi-line), **Eu-152** ($40.1\text{–}1408.0\text{ keV}$ 11-line cascade), **Co-57** ($122.1, 136.5\text{ keV}$), **Mn-54** ($834.8\text{ keV}$).
     - **Natural Decay Chains & Environmental Progeny**: **K-40** ($1460.8\text{ keV}$), **Ra-226** ($186.2\text{ keV}$ + progeny), **U-238 Series** (secular equilibrium progeny including **Pb-214** and **Bi-214** from $295.2\text{ keV}$ to $1764.5\text{ keV}$), **Th-232 Series** (secular equilibrium progeny including **Ac-228**, **Pb-212**, **Tl-208** up to $2614.5\text{ keV}$).
     - **Isomers, Fission & Medical**: **In-116m** (metastable isomer at $127.3\text{ keV}$ emitting $1293.6, 1097.3, 416.9, 138.3\text{ keV}$), **Cs-134** ($563.2\text{–}1365.2\text{ keV}$ cascade), **I-131** ($80.2\text{–}722.9\text{ keV}$).
   - **True Coincidence Summing (TCS)**: Radioactive Decay transports emissions from Geant4 nuclear decay schemes within the same event, physically reproducing sum peaks (e.g., $2505.7\text{ keV}$ in Co-60 or $1785.5\text{ keV}$ in Na-22) as a function of solid angle.
   - **Multi-Nuclide Cocktails & Decay Kinetics**: Cooling sets each isotope's activity at acquisition start. Activity then decreases with simulated acquisition time, and the native worker updates isotope selection for every primary history. Mixture proportions therefore evolve during both batch and continuous acquisition:
     $$A_i(t)=A_{i,0}e^{-\lambda_i t},\qquad N(t)=\sum_i\frac{A_{i,0}}{\lambda_i}\left(1-e^{-\lambda_i t}\right)$$
     The shared clock inverts this integrated exposure to obtain time from cumulative histories. Native selection uses each isotope's integrated contribution across the next one-history interval, independent of worker batch boundaries. Photon-only modes retain $T=N/R$.
   - **Acquisition model boundaries**: The clock uses mean exponential activities, not sampled radioactive waiting times or stochastic atom populations. Independent source inventories deplete; Geant4 still transports the emissions and daughters inside each primary event, but the acquisition clock does not model daughter buildup feeding a separate source inventory. Whole-history increments quantize requested durations. Continuous acquisition remains open when less than one mean history remains and can be stopped normally.
   - **Physical playback**: Worker pulses retain their history order. Playback advances through the integrated acquisition time, including intervals with no detector hits. Playback speed and computer wall time do not change source physics. Current isotope activities and decay fractions appear in Acquisition Setup and exports.
2. **Custom Discrete Gamma Lines Mode**:
   - Define arbitrary monoenergetic or multi-line photon sources with custom energies ($\text{keV}$) and relative intensities, including presets for calibration ladders and annihilation benchmarks.
   - Each history emits one independent primary photon. Positive intensities are normalized into sampling probabilities; for example, weights 1 and 3 give 25% and 75%. Expected photon tallies and ROI efficiencies use those same probabilities. Legacy text imports may contain a Group column, which is ignored. Use Radioactive Decay for physical coincidence cascades.
3. **Continuous Histogram Spectrum Mode**:
   - Sample continuous energy distributions via piecewise bin histograms ($E_{\text{min}}, E_{\text{max}}, w_i$), with four presets: a **100-kVp tungsten X-ray tube with 2.5 mm Al filtration**, a **50-kVp soft X-ray tube with Be window**, a **uniform continuum from 50–1500 keV**, and **Sr-90/Y-90 beta bremsstrahlung**. These are photon spectrum templates; the beta bremsstrahlung preset samples photons rather than transporting a radioactive beta source.
   - Each history emits one independent primary photon sampled from the weighted bins. Both photon-only modes retain transport-generated secondary particles.

---

### 4. Volumetric Sample Containers & Laboratory Shielding Enclosures
- **Sample Container Geometries**:
  - **Point / Thin Disk Check Source** (`point_disk`): Configurable active disk radius ($R = 0\text{ mm}$ point source up to wide planar disks).
  - **Cylindrical Scintillation Vials & Tubes** (`cylinder_vial`): Configurable outer radius, height, fill height, and polypropylene wall thickness (`20 mL Vial`, `50 mL Centrifuge Tube`, `47 mm Filter Disk`).
  - **Re-Entrant Marinelli Beaker** (`marinelli_beaker`): Standard $500\text{ mL}$ environmental geometry wrapping both the top cap and annular sides of the detector head, modeling volumetric solid angle and self-attenuation.
- **Sample Matrices**: Air, Water ($\text{H}_2\text{O}$), Soil/Silica ($\text{SiO}_2$), Concrete, Aluminum, or Lead with adjustable matrix density $\rho$ ($\text{g/cm}^3$).
- **Shielding & Environmental Presets**:
  - **Bare / Free-in-Air** (`bare`)
  - **Lead Shield Castle (Cylindrical, Pb / Sn / Cu)** (`lead_shield`) uses a configurable cylindrical Pb enclosure with 100 mm walls. Use **Graded Shielding** to toggle the Sn and Cu liners for comparisons of lead fluorescence and backscatter.
  - **Laboratory Counting Room** (`counting_room`): Detector mounted over an $\text{Al}$ optical table inside a concrete room enclosure.
  - **Surrounding Atmosphere**: Toggle between standard **Air** ($1.205\text{ mg/cm}^3$) and **Ideal Vacuum** to study low-energy photon air attenuation.

Choose an **Enclosure Preset** and an independent **Experiment Accessory** from **Environment** in the main menu or in **Experiment Setup**. Experiment Setup lets you review the working copy before clicking **Save**. Switching either selection replaces its fitted objects and keeps objects you added manually. Use **Custom 3D Objects** to change materials and toggle components.

Bare, the cylindrical castle, and the brick cave start at 0° detector tilt. Counting Room starts at 90° (horizontal on the optical bench) and automatically clears the benchtop and room bounds around installed accessories while preserving the 90° pose. The brick cave adds courses and the cylindrical castle expands its cavity as needed to enclose an accessory. The plate and filter increase standoff only for external sources that have front clearance; pairing them with a Marinelli beaker or in-well source highlights a live geometry clash until resolved.

- **Attenuation Plate** fits a 10 mm aluminum slab in the source-to-detector gap. Enable **Narrow-Beam Aperture** in Experiment Setup for a collimated run. Keep the aperture setting fixed when comparing against a run with the slab disabled. Try copper, lead, or concrete in the same geometry.
- **Selective X-Ray / Low-Energy Filter** places a 0.5 mm tin plate ahead of the detector window. With a source that emits both low- and high-energy lines, compare the peaks with the filter enabled and disabled. Copper and cadmium are also available in the material picker.
- **Backscatter Block** fits a water phantom behind the active source or container. Switch to acrylic (`G4_PLEXIGLASS`) for another low-Z sample, aluminum (`G4_Al`), iron (`G4_Fe`), stainless steel 304 (`Custom_StainlessSteel_304`), copper (`G4_Cu`), or tin (`G4_Sn`) for medium-Z, and lead (`G4_Pb`) or tungsten (`G4_W`) for high-Z. Keep the block dimensions and source position fixed to compare the Compton continuum and characteristic X-ray fluorescence across materials.
- **Stacked Lead Brick Cave (50 mm Pb)** encloses the active assembly in a 150 × 150 mm square cavity. It adds staggered brick courses for a longer assembly and reports if the detector or source container is too wide. Disable the five **Roof brick** objects to open the top.

---

### 5. MCA Calibration, Resolution Broadening & Live Streaming
- **Configurable MCA Gain & Bin Width**:
  - Choose common ADC channel presets or enter any integer from `64` to `32768` and full-scale energy ranges (`1000`, `2000`, `3000 keV`) with a live readout of energy bin width:
    $$\Delta E = \frac{E_{\text{max}}}{N_{\text{channels}}} \quad (\text{keV/channel})$$
- **Decoupled Three-Parameter Energy Resolution Model**:
  - Raw Geant4 energy deposition histograms (`RawCounts`) are preserved alongside stochastic event-by-event Gaussian-broadened spectra (`SmearedCounts`) and smooth analytical convolution curves (`ConvolvedCounts`) using:
    $$\text{FWHM}(E) = a + b\sqrt{\max(0, E + cE^2)}$$
  - Modifying coefficients $a, b, c$ (or $\text{FWHM}\%\text{ @ }662\text{ keV}$) re-broadens the spectrum **instantly in C#** without re-running Geant4.
- **Batch & Continuous Live Acquisition Modes**:
  - **Bounded acquisition (F5)** runs a history or effective-time increment, adds to compatible data or resumes a pending target. Each completed chunk commits up to 10,000 histories. Stopping before the first commit can leave zero retained histories.
  - **Continuous Live Acquisition (`F6`)**: Runs a producer-consumer streaming pipeline that pre-buffers Geant4 batches in the background while trickling individual detector pulses onto the MCA canvas at real-time (`1.0x`), slow-motion (`0.5x`), accelerated (`2.0x`, `5.0x`, `10.0x`), or `Uncapped` playback rates.

---

### 6. Quantitative ROI Spectrometry & Peak Fitting
- **Automated & Custom Regions of Interest (ROIs)**:
  - After acquisition, automatically seeds ROI windows around active radionuclide or discrete line photopeaks, or allows adding custom `[E_start, E_end]` windows with configurable continuum baseline widths. The ROI table stays empty on launch and after clearing the spectrum.
- **Spectroscopic Metrics**:
  - **Gross Counts ($G$)**, **Trapezoidal Background ($B$)** (with automatic local valley snapping), and **Net Peak Area ($N = G - B$)** with propagated Poisson uncertainty ($\pm \sigma_N$).
  - **Energy-Weighted Centroid ($E_c$)**, **Interpolated FWHM ($\text{keV}$)**, **Resolution ($\%$)**, and **Physical Net CPS** calculated from raw integer counts and cumulative effective live time. One history represents one decay or primary emission; effective live time follows the integrated decaying-source exposure, or cumulative histories divided by the configured emission rate (photons/s) for discrete lines and continuous bins. Batch runs add linked +Histories or +Time increments. Continuous acquisition streams without a history or time limit until Stop or Esc.
  - Visual overlays on the ScottPlot MCA chart for shaded net peak areas, dashed linear background baselines, and analytical Gaussian fit curves.
- **CSV Export**: Export full multi-column spectra (`Channel`, `Energy_keV`, `Raw_Counts`, `Smeared_Counts`, `Convolved_Counts`, `Physical_Counts`, `Physical_CPS`) and quantitative ROI summary tables.

---

### 7. Interactive 2D Schematic, 3D Event Display & Diagnostics
- **2D Engineering Cross-Section (`DetectorSchematicControl`)**:
  - Live vector schematic showing crystal topology (solid, well cavity, coaxial borehole, inner/outer dead layers, bulletization radius), reflector/casing/window layers, rear optical light guide, source container and matrix fill level, graded-Z shielding liners, optical table, and spatial translation / angular tilt indicators.
- **3D Particle Trajectory & Geometry Viewport (`EventDisplay3DControl`)**:
  - Built in pure C# using perspective 3D-to-2D projection (`System.Numerics.Matrix4x4` and `Vector3`) directly onto Avalonia's `DrawingContext`—synchronized with matching local-to-world transform matrices and without heavy external 3D engine or GPU driver dependencies.
  - **Interactive Camera**: Left-drag to orbit, right-drag to pan, mouse wheel to zoom, double-click to reset, plus one-click **Isometric**, **Top (XY)**, **Side (XZ)**, and **Front (YZ)** presets.
  - **Particle Color Coding & Hit Scaling**:
    - **Gamma ($\gamma$)**: Emerald Green (`#10B981`)
    - **Electron ($e^-$)**: Coral Red (`#EF4444`)
    - **Positron ($e^+$)**: Sky Blue (`#38BDF8`)
    - **Alpha ($\alpha$)**: Amber (`#F59E0B`)
    - **Energy Deposition Hits**: Glowing interaction markers scaled by $\sqrt{E_{\text{dep}}}$.
  - **Event Scrubbing**: Overlay all recorded events or step through individual primary histories (`◀ Prev`, `Next ▶`) with optional filtering for detector-interacting events.
- **Opt-in Vector 2D, OpenGL ES / ANGLE 3D & Native Software 3D**: See [rendering release, packaging, compatibility switches, failure matrix, and recovery](docs/rendering-release-and-recovery.md). Defaults remain Classic/Compatibility while clean-machine installer qualification and UI guard migration are pending.
- **Live Worker Diagnostics & Logs Viewport (`Worker Logs` Tab)**:
  - Filter by operation, stream, known severity or text. The bounded view reports omissions. Clear view leaves the latest failure and saved reports intact. Check exported logs for local paths and experiment details before sharing.

---

## 📁 Repository Structure

```text
GammaSandbox/
├── GammaSandbox.slnx                         # Visual Studio Solution
├── README.md                                 # Project Documentation
├── LICENSE                                   # MIT License for GammaSandbox
├── THIRD-PARTY-NOTICES.txt                    # Geant4 license and related notices
├── build/                                    # Packaging & Build Automation Scripts
│   ├── InnoSetup.iss                         # Inno Setup 6 64-bit Windows Installer Script
│   └── build-release.bat                     # Automated Release & Packaging Script
├── dist/                                     # Output folder for user deliverables (git-ignored)
│   └── GammaSandbox-v1.0.0-Setup.exe
└── GammaSandbox/                             # Main Application Project (.NET 10 / Avalonia 11)
    ├── GammaSandbox.csproj                   # C# Project & NuGet Dependencies
    ├── app.manifest                          # Windows DPI & OS Compatibility Manifest
    ├── App.axaml / App.axaml.cs              # Avalonia Application Bootstrapper
    ├── MainWindow.axaml / .cs                # Main Window, ScottPlot MCA Chart & Keyboard Shortcuts
    ├── Program.cs                            # Application Entry Point & 25-Test IPC Verification Suite
    ├── Models/
    │   └── SimulationModels.cs               # Physics Config, McaSpectrum, ROI, Preset & Trajectory Models
    ├── Services/
    │   ├── Geant4SimulationService.cs        # Headless Geant4 Process Runner & JSON IPC Parser
    │   └── RadionuclideLibraryService.cs     # Radionuclide JSON Loader & Validation Service
    ├── ViewModels/
    │   └── MainViewModel.cs                  # Reactive ViewModel, Continuous Streaming & PRNG Chaining
    ├── Views/
    │   ├── DetectorSchematicControl.cs       # 2D Engineering Cross-Section Schematic Canvas
    │   └── EventDisplay3DControl.cs          # 3D Perspective Geometry & Particle Trajectory Viewport
    ├── data/
    │   └── radionuclides.json                # 50-Entry Radionuclide Catalog
    └── native/
        └── g4_worker_nai/                    # Headless Native C++ Geant4 Monte Carlo Worker
            ├── CMakeLists.txt                # CMake Build Configuration
            ├── build.bat                     # MSVC Release Build Script
            ├── main.cc                       # Worker Entry Point, CLI Parser & MT Seed Control
            ├── include/                      # C++ Headers (SimConfig, Detector, Actions, JSON)
            └── src/                          # C++ Sources (DetectorConstruction, PrimaryGenerator, etc.)
```

---

## 🛠️ Building & Running

### Prerequisites
- **.NET 10 SDK**
- **CMake** (v3.20+)
- **Visual Studio 2022 / 2026 (MSVC C++17)**
- **Geant4** (v11.2+, built with Multi-Threading enabled in Release configuration)
- *(Optional)* **Inno Setup 6** (for compiling the standalone installer)

### 1. Build the Native Geant4 Worker
```cmd
cd GammaSandbox\native\g4_worker_nai
build.bat
```
This compiles the headless worker executable to `GammaSandbox\native\g4_worker_nai\build\Release\g4_worker_nai.exe`.
The script uses `CMAKE_EXE` when set, otherwise searches `PATH` and the Visual Studio installation discovered by `vswhere`. Set `CMAKE_GENERATOR` to select a generator (for example, `Visual Studio 17 2022`); otherwise CMake uses its default or existing build cache. A generator change requires a separate or clean CMake build directory. `GEANT4_DIR` defaults to `C:\Custom\Geant4` and denotes the directory containing `install`. Ninja builds require a matching x64 MSVC developer environment.

### 2. Build & Launch the Desktop Application
```cmd
cd GammaSandbox
dotnet build
dotnet run
```

The **GPU and Vector** development launch profile enables the replacement viewports on Windows. Choose **Classic Compatibility** to test the reference views. To display particles, open **3D Events & Geometry** and click **Trace new (F5)**. [Portable launch and renderer settings](docs/rendering-release-and-recovery.md#run-the-opt-in-views-locally)

### 3. Local Windows installer

**Use a fresh copy of the source tree. The script deletes that copy's entire `dist` folder.** Include local source, data, assets and untracked project files. Leave previous distributions and build caches out of the copy. Run the following from the copy's root with Inno Setup 6 and the native build tools available.

```cmd
build\build-release.bat
```
The script reads the project version by default. It builds the native worker and a self-contained Windows x64 desktop app, checks compiled Avalonia XAML, stages Geant4 data, examples and presets, and creates `dist\GammaSandbox-v<version>-Setup.exe`. It removes the staging directory after compilation.

The release script passes the selected CMake executable and generator to the native build. It stages both `g4_worker_nai.exe` and `g4_geometry_export.exe`, uses MSVC `dumpbin` to stage their transitive DLL imports (including required Geant4 and C++ runtimes) without bundling Qt or visualization plugins, and verifies no GUI/vis DLLs leaked into `engine\`. Windows system DLLs remain supplied by Windows. `dotnet publish` stages the canonical radionuclide catalog. Set `GS_NATIVE_BUILD_DIR` to use an alternate CMake build folder, or `KEEP_STAGING=1` to retain `dist\staging` for verification. See [docs/rendering-release-and-recovery.md](docs/rendering-release-and-recovery.md).

### Keyboard Shortcuts
| Shortcut | Action |
| :--- | :--- |
| **Ctrl+,** | Reopen the last Setup section |
| **Ctrl+1 / 2 / 3 / 4 / 5 / 6** | Source, Detector, Environment, Acquisition & MCA, Materials & Media, Physics |
| **Ctrl+Tab / Ctrl+Shift+Tab** | Next / previous tab in Setup |
| **F5** | Run, Add or Resume on MCA. Trace new in 3D. Inactive in 2D and Logs |
| **F6** | Toggle Continuous on MCA. Switch editor and preview in Setup |
| **Esc** | Dismiss a popup or field edit first. Stop active work from any workspace. Check for unsaved changes on leaving Setup |
| **A / L / + / −** | With plot or plot toolbar focus, fit, toggle log Y or zoom the energy axis |
| **Up / Down** | Click the MCA plot, then make peaks taller or shorter without changing the energy range |
| **Left / Right** | Move the MCA cursor one channel, or ten with Shift |
| **Ctrl+S / Ctrl+Shift+S / Ctrl+P** | Export spectrum CSV, spectrum JSON or plot PNG outside editors and lists |
| **Ctrl+F** | Focus search in Worker Logs or a searchable library |

---

## 🧪 Automated Physics & IPC Verification Suite

GammaSandbox includes a comprehensive 25-stage automated verification suite in `Program.cs` that validates the native Geant4 worker, JSON IPC serialization, detector topologies, shielding physics, resolution broadening, and deterministic PRNG continuity:

```cmd
dotnet run --project GammaSandbox\GammaSandbox.csproj -- --test-ipc
```

From the repository root, build Release and run all default regression projects to cover source identity, physics settings, detector and material round-trips, acquisition, playback, setup transactions, and rendering:

```cmd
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
dotnet run --project tests\PhotonPresetRegression
dotnet run --project tests\PhysicalAcquisitionRegression
dotnet run --project tests\PhysicsConfigurationRegression
dotnet run --project tests\ProjectionRegression
dotnet run --project tests\SettingsAcquisitionRegression
dotnet run --project tests\SetupTemplateRegression
dotnet run --project tests\SourceStateSyncRegression
dotnet run --project tests\SpectrumPlaybackRegression
dotnet run --project tests\WorkerDiagnosticsRegression
ctest --test-dir GammaSandbox\native\g4_worker_nai\build -C Release --output-on-failure
py -3 tests\DetectorLibraryRegression\source_guards.py
```

Run `dotnet restore GammaSandbox.slnx` before a first build. Native CTests require a worker build with `BUILD_TESTING` enabled (the default); invoke `ctest` from the selected CMake installation's `bin` directory if it is not on `PATH`. Source guards require Python 3. `CustomMaterialsRegression` also runs native resident-worker checks, so build the worker and make its Geant4 environment available first.

Composite foil, material and full Setup checks require the native worker. Add `-- --native` to SettingsAcquisitionRegression and ContinuousRenderingRegression for exact comparisons at matched history counts. Use the same switch with PhysicalAcquisitionRegression for one-history runs, custom channels, linked increments and streaming in all three source modes.

**Validated Benchmarks Include:**
- **Tests 1–8**: End-to-end IPC, volumetric vial/Marinelli self-attenuation, Well-Type $4\pi$ efficiency & Co-60 True Coincidence Summing ($2505.7\text{ keV}$), Coaxial HPGe dead layers, LaBr₃(Ce) & BGO high-$Z$ photofraction, Lead Castle X-ray fluorescence ($75\text{ keV}$) & Graded-Z ($\text{Pb/Sn/Cu}$) suppression, and Air vs. Vacuum low-energy transmission.
- **Tests 9–13**: Multi-nuclide decay kinetics, custom discrete lines, Bremsstrahlung histogram sampling, event-by-event Poisson resolution sampling vs. analytical convolution, and Continuous Mode peak convergence.
- **Tests 14–19**: Deterministic seed traceability, additive linearity, 10-batch double-convolution audit, 200k Continuous vs. Monolithic convergence, ROI Gaussian curve fitting, and producer-consumer playback pacing.
- **Tests 20–22**: Configurable MCA gain/channel bin width ($\Delta E$), 3D source/detector polar ($\theta$) and azimuthal ($\phi$) rotations, and catalog-backed source validation (including **Eu-152** multi-line cascades).
- **Tests 23–24**: **Linear Additivity & Cross-Mode Equivalence Benchmarks** confirming `0 / 2048` raw and smeared channel discrepancies between a monolithic `150,000`-history run, a `100,000 + 50,000` split discrete run, and a `100,000` Continuous Mode run followed by a `50,000` Single Mode run.
- **Test 25**: **3D Master Assembly Envelope, Well-Type $4\pi$ Efficiency & Spatial ($X,Y,Z$) Offsets**:
  - Validates near-$4\pi$ geometric efficiency (>70% detection efficiency) for in-well Co-57 in $3"\times 3"$ and $2"\times 2"$ NaI well counters as well as HPGe Well counter ($65\times 70\text{ mm}$).
  - Validates bulletized coaxial HPGe with Beryllium entrance window and CeBr₃ scintillator with rear light guide.
  - Validates physical response to Cartesian translation offsets: lateral source translation ($X=+65\text{ mm}$ hit reduction), co-aligned master assembly translation (detector offset $X=+65\text{ mm}$ with zero detector-local source offset, preserving baseline within statistical tolerance), and axial inverse-square distance falloff ($Z=+90\text{ mm}$).

---

## 📜 License & Third-Party Acknowledgments

The Windows installer includes Geant4 and the G4EMLOW 8.8 physics dataset. The dataset's README limits its use to noncommercial purposes within Geant4. Get permission from the dataset's rights holders before using this build commercially with the bundled data. Geant4 and the other bundled components carry their own terms. See [Third-party notices](THIRD-PARTY-NOTICES.txt) for the Geant4 Software License and dataset references.

The [MIT License](LICENSE) covers GammaSandbox's own source code. You may use, copy, modify and redistribute that code, including commercially, if you retain its copyright and license notices with copies or substantial portions. If you share a modified version, please describe your changes in its release notes or changelog. This request is voluntary.

### Geant4 Attribution
This product includes software developed by Members of the Geant4 Collaboration ([http://cern.ch/geant4](http://cern.ch/geant4)).

When citing results derived from Geant4 simulations conducted in GammaSandbox, please reference the primary Geant4 papers:
- S. Agostinelli et al. (Geant4 Collaboration), *Geant4—a simulation toolkit*, Nucl. Instrum. Meth. A 506 (2003) 250–303.
- J. Allison et al. (Geant4 Collaboration), *Geant4 developments and applications*, IEEE Trans. Nucl. Sci. 53 (2006) 270–278.
- J. Allison et al. (Geant4 Collaboration), *Recent developments in Geant4*, Nucl. Instrum. Meth. A 835 (2016) 186–225.

---

> [!NOTE]
> Decay-specific native checks can be run with `dotnet run --project tests\DecayAcquisitionRegression -- --native`. Rebuild `GammaSandbox/native/g4_worker_nai` after native source changes; older worker protocols are rejected rather than silently using a fixed activity.
