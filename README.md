# GammaSandbox — A Geant4-Based Virtual Laboratory for Gamma-Ray Spectrometry

GammaSandbox is a desktop virtual laboratory for teaching, research and simulation of gamma-ray spectrometry. Developed at the **Department of Science and Technology — Philippine Nuclear Research Institute (DOST-PNRI)**, it lets you explore gamma-ray interactions, simulate detector spectra and investigate efficiency transfer and true coincidence summing (TCS) without writing Geant4 code or using a physical radioactive source.

## Download for Windows 11 (x64) — v1.0.0-beta.1

- **[Download Windows Installer (Setup.exe)](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/GammaSandbox-v1.0.0-beta.1-Setup.exe)** — recommended for most users.
- **[Download Portable ZIP](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/GammaSandbox-v1.0.0-beta.1-win-x64-portable.zip)** — extract to a writable folder and run `GammaSandbox.exe`.
- [Release notes and assets](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-beta.1) · [SHA-256 checksums](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/SHA256SUMS.txt) · [Project website](https://hilafrederick.github.io/GammaSandbox/)

Both packages are self-contained: **no separate .NET or Geant4 installation is required**. The installer adds shortcuts and performs a one-time Geant4 warmup check. Portable settings and user templates stay in the local `config\` folder.

> **Before running:** Beta binaries are unsigned (not Authenticode code-signed), so Windows SmartScreen may show an “unknown publisher” warning. Verify the downloaded file against the published [SHA256SUMS.txt](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/SHA256SUMS.txt). The [release notes](RELEASE_NOTES.md#verify-downloads) explain how.

> **Educational and exploratory beta:** Efficiencies are simulated estimates; reported uncertainties reflect counting statistics only. External code-to-code benchmarking and detector-specific experimental validation are pending. See [Validation Status & Limitations](#validation-status--limitations).

## Quick Start

1. Install or extract GammaSandbox and launch the application.
2. Open **Experiment Setup** (Ctrl+,). Choose a detector (e.g., NaI(Tl)), a source (e.g., Cs-137) and source geometry; adjust acquisition settings if needed. Select **Save** to apply the setup.
3. In **MCA Spectrum**, choose the number of histories and press **F5** to run. Use **F6** for continuous playback, or **Esc** to stop.
4. Inspect the simulated spectrum and peak regions of interest (ROIs). Open **3D Events & Geometry** and press **F5** to trace a new event, or open **2D Schematic** to inspect the geometry.
5. Use **File → Export results** to save spectra, ROI reports and plots. Check **Worker Logs** for progress or troubleshooting.

| 3D Events & Geometry | MCA Spectrum |
| :---: | :---: |
| [![Interactive 3D detector geometry and simulated particle tracks](site/assets/screenshot-3d.webp)](site/assets/screenshot-3d.webp) | [![Simulated Co-60 pulse-height spectrum, peak ROIs and analysis table](site/assets/screenshot-mca.webp)](site/assets/screenshot-mca.webp) |

## Key Capabilities

| Capability | Summary |
| --- | --- |
| Sources | 127 radionuclide catalog entries: **125 nuclides/isomers + 2 equilibrium series presets**; mixtures, independent gamma lines and continuous photon histograms. Disc, vial/tube and Marinelli beaker geometries. |
| Detectors | **20 built-in presets**, with customizable geometry, material and response. Includes NaI(Tl), LaBr₃, other scintillators, coaxial/well/broad-energy HPGe and planar CZT/CdTe. [Catalog](docs/detector-presets.md). |
| Shielding | Air/vacuum, graded shields, lead brick caves, counting rooms, attenuation and backscatter accessories, and custom objects/materials. |
| Physics | **Six EM constructors:** Standard EM Options 1–4, Livermore and Penelope. Configurable production range cuts (default 0.1 mm), atomic processes, angular correlations and coincidence window (default 10 µs). [Physics guide](docs/physics-settings.md). |
| Spectrum analysis | 64–32,768 channels; raw and broadened spectra, automatic/manual ROIs, Gaussian fits, expected lines, net areas, and FEPE / Apparent / Unavailable efficiency classifications. |
| Visualization | Interactive 3D particle tracks and 2D vector schematics with Geant4 mesh overlays; native software and compatibility rendering options. |
| Reproducibility | Batch or continuous acquisition, CLHEP random-state checkpoints, setup templates (`.gsx.json`), editable catalogs and CSV/JSON/PNG exports. |

Energy response is modeled using the empirical Gaussian width (positive energy and FWHM in MeV; zero width for nonpositive energy):

`FWHM(E) = max(0, a + b × sqrt(max(0, E + cE²)))`

Stored raw spectra can be re-broadened without repeating transport. For radioactive decay, active-volume energy deposits arriving within the configured window `[0, W)` after an initiating decay sum into one pulse. Random coincidences and pulse pile-up from unrelated decays are excluded.

## Validation Status & Limitations

**Internal verification:** Co-60 cascade angular correlation gave `R = 1.1044 ± 0.0101` versus the theoretical `1.1101`. Po-212 / Co-60 time-window checks agreed with expectations. Identical raw and broadened spectrum checksums were obtained for a 1-thread, 4-thread and paused/resumed run with interleaved 3D tracing under the same Windows build, worker and datasets. Native CTests, protected source guards and managed/native regression suites were also exercised.

**Known limitations and pending work:**

- External code-to-code benchmarking (e.g., FLUKA, EGSnrc, P-TReCK-TCS, ICRM TCS benchmarks) and detector-specific multi-energy/matrix experimental validation remain pending. Do not assume absolute laboratory calibration accuracy.
- Counting-statistics-only uncertainties exclude peak-window/continuum-model bias, nuclear data, material composition, density and detector geometry tolerances.
- Empirical Gaussian broadening omits light-collection non-uniformity, charge trapping, incomplete charge-collection tails, electronic shaping, dead time, random pile-up and ambient background. Some presets use representative dimensions or empirical resolution coefficients without recorded calibration sources.
- **Preserved geometry finding:** Sampled overlap checking reports `ContactPin_Phys` overlapping `DeadLayer_Phys` by approximately 141 µm at the rounded tip in the protected legacy `hpge-bulletized` preset, retained for baseline parity. [Verification report](docs/phase2-verification.md).
- Packaged builds target Windows 11 x64 only. Linux/macOS end-to-end testing, clean-machine install/upgrade/uninstall qualification, native-resolution display timing and independent release review remain pending. Cross-platform bitwise PRNG equality is not guaranteed.
- Checkpoints are in-memory, session-only state: exported spectra cannot resume an interrupted run after restarting the application.

## Research Reproducibility & Citation

[Manuscript reproducibility materials](reproducibility/README.md) include 22 simulated production spectra and ROI tables (10⁶ histories per run; 14 Co-60 TCS and 8 Marinelli matrix-transfer runs), detector JSONs, analysis and plotting scripts, the transport driver, verification summaries and version-pinned catalog snapshots. These are archived **in the repository**, not the portable application package.

The archived production runs were originally generated with `1.0.0-alpha.5` (`816e316`); the code diff and byte-for-byte spot-checks support invariance for `1.0.0-alpha.9`. Not all 22 runs were re-executed. See the [original provenance note](reproducibility/README.txt).

- **Manuscript code revision:** [`88870f3`](https://github.com/hilafrederick/GammaSandbox/commit/88870f3ca9fe013f1ace328887510557ae8631e8)
- **Manuscript reference release:** [`v1.0.0-alpha.9`](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9), commit [`eded19c`](https://github.com/hilafrederick/GammaSandbox/commit/eded19cbc0c3bdc8afc9062ced3d79f557a6ab01). Application and native engine source match the manuscript code revision.

Please cite F. C. Hila, *GammaSandbox: A Geant4-based virtual laboratory for gamma-ray spectrometry*, version 1.0.0-alpha.9, DOST-PNRI, 2026 (draft preprint in preparation), and the Geant4 toolkit ([2003](https://doi.org/10.1016/S0168-9002(03)01368-8), [2006](https://doi.org/10.1109/TNS.2006.869826), [2016](https://doi.org/10.1016/j.nima.2016.06.125)). See [CITATION.cff](CITATION.cff) or GitHub's **Cite this repository**.

## Documentation & Support

- [Documentation](docs/) — physics, detector presets, acquisition, verification and recovery.
- [Example models](GammaSandbox/data/examples/) · [Setup template guide](GammaSandbox/data/examples/USER_MODELS.md) · [Editable catalogs](GammaSandbox/data/presets/README.md)
- [Release notes](RELEASE_NOTES.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)
- [Ask a question, report a bug or suggest a teaching example](https://github.com/hilafrederick/GammaSandbox/issues/new/choose).

### Building from Source

The .NET 10 / Avalonia 11.3.12 desktop application uses ScottPlot 5 and a headless multithreaded C++17 Geant4 11.4.3 worker via JSON IPC. No Qt or Geant4 visualization plugins are required in the packaged engine. See [CONTRIBUTING.md](CONTRIBUTING.md#local-development-setup) for the build, packaging and developer instructions.

### Verification and Regression Tests

See [developer verification commands](CONTRIBUTING.md#verification-before-submitting-a-pull-request) and the [documentation directory](docs/) for the complete test and evidence references.

## License & Third-Party Acknowledgments

- GammaSandbox **project code** is licensed under the [MIT License](LICENSE); bundled components have their own terms.
- **G4EMLOW 8.8:** The bundled subset's upstream README (`engine\data\G4EMLOW8.8\README`) states: *"DATA ARE \*NOT\* FOR COMMERCIAL USE AND MUST BE USED WITHIN GEANT4."* Obtain rights-holder permission before commercial use with the bundled data.
- Geant4 11.4.3, CLHEP (`G4clhep.dll`, LGPL v3 / GPL v3) and other bundled software and datasets retain their terms. See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for complete notices.

> This product includes software developed by Members of the Geant4 Collaboration ([http://cern.ch/geant4](http://cern.ch/geant4)).

## Funding & Acknowledgements

Development and associated research were primarily funded and monitored by the **Department of Science and Technology — Philippine Council for Industry, Energy, and Emerging Technology Research and Development (DOST-PCIEERD), Project No. 1213067 (2025)**.

**Generative AI disclosure:** GammaSandbox was developed iteratively with generative AI assistance (Google Antigravity and OpenAI Codex) around defined detector models, scoring rules and automated verification tests. The author reviewed and takes full responsibility for the software and accompanying documentation.
