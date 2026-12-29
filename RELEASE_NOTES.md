# GammaSandbox 1.0.0-alpha.9 — Initial Public Alpha Pre-Release

> **Windows 11 (x64) download:** **[GammaSandbox-v1.0.0-alpha.9-Setup.exe](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-alpha.9/GammaSandbox-v1.0.0-alpha.9-Setup.exe)** (installer) or **[GammaSandbox-v1.0.0-alpha.9-win-x64-portable.zip](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-alpha.9/GammaSandbox-v1.0.0-alpha.9-win-x64-portable.zip)** (portable). Both files and `SHA256SUMS.txt` are listed under **Assets** below; no separate .NET or Geant4 installation is required.

**GammaSandbox** is an open-source, Geant4-based desktop virtual laboratory for gamma-ray spectrometry education, sourceless efficiency calibration planning, and true coincidence summing (TCS) studies.

> **Pre-release notice:** This is an **alpha pre-release** intended for teaching, research exploration, and feedback. All efficiencies and uncertainties reported by the application reflect **simulated counting statistics only**. External benchmarking and detector-specific experimental validation remain essential before applying simulated efficiencies to quantitative laboratory measurements.

---

## Downloads (Windows 11 x64)

| File | Description |
| --- | --- |
| `GammaSandbox-v1.0.0-alpha.9-Setup.exe` | Self-contained Windows x64 installer (Inno Setup 6). Includes the .NET 10 runtime, Avalonia desktop app, native Geant4 11.4.3 MT engine, and required Geant4 datasets. Runs a one-time Geant4 warmup check after installation. |
| `GammaSandbox-v1.0.0-alpha.9-win-x64-portable.zip` | Self-contained portable archive. Extract to a writable folder and run `GammaSandbox.exe`. Includes a sibling `config\` folder so preferences and user templates stay local to the extracted directory. |
| `SHA256SUMS.txt` | SHA-256 checksums for verifying downloaded archives. |

**Verify downloads (PowerShell):**
```powershell
Get-FileHash .\GammaSandbox-v1.0.0-alpha.9-Setup.exe -Algorithm SHA256
Get-FileHash .\GammaSandbox-v1.0.0-alpha.9-win-x64-portable.zip -Algorithm SHA256
```
Compare against the values in `SHA256SUMS.txt`.

> **SmartScreen notice:** Alpha Windows executables are **not yet Authenticode code-signed**, so Windows SmartScreen may display an "unknown publisher" prompt. Verify the SHA-256 checksum before proceeding.

---

## Key Features in `1.0.0-alpha.9`

- **Desktop interface (.NET 10 / Avalonia 11.3.12 / ScottPlot 5):** Unified **Experiment Setup** dialog (`Ctrl+,`) with transactional **Review changes** / **Save** / **Cancel** workflow and four tabbed workspaces (**MCA Spectrum**, **3D Events & Geometry**, **2D Schematic**, **Worker Logs**).
- **Headless multithreaded transport engine (`engine\g4_worker_nai.exe`, C++17 / Geant4 11.4.3 MT):** Zero Qt or visualization plugins bundled; communicates via JSON IPC over stdin/stdout with CLHEP PRNG checkpointing and physics/source provenance checks.
- **Standalone geometry exporter (`engine\g4_geometry_export.exe`):** Exports read-only meshes and solid descriptors shared with the transport worker for 2D vector mesh overlays and 3D rendering.
- **Sources & sample geometries:** 125 radionuclides/isomers + 2 equilibrium series presets (`data/radionuclides.json`), multi-nuclide decay-during-acquisition mixtures, independent discrete gamma lines, and continuous photon histograms; point/thin disc (including Type M foil encapsulation), cylindrical vial/tube, and Marinelli beaker geometries.
- **Detector library:** 20 built-in presets + 3 custom starting templates covering NaI(Tl), CsI, LaBr₃, CeBr₃, BGO, SrI₂, GAGG, PVT, NaI(Tl)/HPGe well counters, coaxial/broad-energy HPGe, and planar CZT/CdTe.
- **Environments & shielding:** Bare air/vacuum, cylindrical Pb/Sn/Cu graded shield castle, stacked 50 mm Pb brick cave, counting room with Al bench, adaptive accessories (attenuation plate with optional narrow-beam aperture, low-energy X-ray filter, backscatter block), and custom 3D objects/materials.
- **Physics:** Six Geant4 EM constructors (Standard EM Options 1–4, Livermore, Penelope), independent γ/e⁻/e⁺ production range cuts (default `0.1 mm`), toggles for atomic fluorescence, Auger emission, Rayleigh scattering, bremsstrahlung, and γ–γ angular correlations, plus configurable coincidence resolving window (default `10 µs`).
- **3D & 2D visualization:** OpenGL ES 3 / ANGLE 3D (`Lit`, `Scientific`, `Wireframe`, `Solid shaded` with per-style fill opacity and translucent track viewing), automatic Native Software 3D fallback, Classic Compatibility mode, and Vector 2D schematic with clickable **Parts** inspector.
- **MCA, ROIs & exports:** 64–32,768 channels, raw vs. broadened overlays, instant re-broadening, Gaussian fits, expected-line markers, automatic/manual ROIs with **FEPE / Apparent / Unavailable** labels, and export to CSV, JSON, ROI CSV, expected-line CSV, and PNG.
- **Examples & reproducibility:** Sample `.gsx.json` models in `data/examples/`, editable preset catalogs in `data/presets/`, and manuscript reproducibility data/scripts in `reproducibility/`.

---

## Manuscript & Reference Revision

This release corresponds to the draft preprint:

> Frederick C. Hila, *"GammaSandbox: A Geant4-based virtual laboratory for gamma-ray spectrometry"*, Department of Science and Technology — Philippine Nuclear Research Institute (DOST-PNRI), 2026.

- Application and native engine source code match git revision **`88870f3ca9fe013f1ace328887510557ae8631e8`** (`1.0.0-alpha.9`).
- Ancillary production data (22 runs × 10⁶ histories), analysis/plotting scripts (`reproducibility/analysis.py`, `reproducibility/figures.py`), transport driver (`Bench.csproj`, `Program.cs`), verification summaries (`angular.txt`, `timing.txt`), and version-pinned `supplementary/` catalog snapshots are bundled under `reproducibility/`.
- Citation metadata is provided in `CITATION.cff`.

---

## Validation Status & Known Limitations

- **Internal checks completed:** Co-60 cascade angular correlation (`R = 1.1044 ± 0.0101` vs. theoretical `1.1101`), Po-212 / Co-60 coincidence time-gate checks, 1-thread / 4-thread / paused-and-resumed SHA-256 reproducibility check, 16/16 native CTests, protected source guards, and regression test suites.
- **External validation pending:** Code-to-code benchmarking (FLUKA, EGSnrc, P-TReCK-TCS, ICRM TCS benchmark) and detector-specific experimental validation have **not** yet been completed.
- **Counting statistics only:** Uncertainties omit window-choice/continuum bias, nuclear data, material composition/density, and detector geometry uncertainties.
- **Model simplifications:** Empirical Gaussian FWHM broadening omits charge trapping, light-collection non-uniformity, incomplete charge-collection tails, electronic shaping, dead time, random pile-up, and ambient background.
- **Preserved geometry overlap finding:** Sampled overlap checking reports `ContactPin_Phys` overlapping `DeadLayer_Phys` (~141 µm at the rounded tip) in the legacy protected `hpge-bulletized` preset (retained unchanged for baseline parity; see `docs/phase2-verification.md`).
- **Platform & qualification:** Packaged builds target **Windows 11 x64** only; end-to-end testing on Linux and macOS remains future work. Clean-machine install/upgrade/uninstall qualification, native-resolution display timing, and independent release review remain pending (see `docs/rendering-release-and-recovery.md`).
- **Session-only checkpoints:** Run continuation checkpoints are in-memory application-session state; exported spectrum files cannot resume an interrupted run after restarting the app.
- **Unsigned binaries:** Alpha builds are not Authenticode code-signed.

---

## Licensing & Third-Party Notices

- **GammaSandbox source code:** [MIT License](LICENSE).
- **Commercial-use restriction on bundled physics data:** The packaged subset of **G4EMLOW 8.8** carries an upstream notice in `engine\data\G4EMLOW8.8\README` stating: *"DATA ARE \*NOT\* FOR COMMERCIAL USE AND MUST BE USED WITHIN GEANT4."* Obtain permission from the rights holders before any commercial use with the bundled data.
- **Other bundled components:** Geant4 11.4.3 (Geant4 Software License v1.0), CLHEP (`G4clhep.dll`, LGPL v3 / GPL v3), PTL (`G4ptl.dll`, MIT), zlib (`G4zlib.dll`, zlib license), G4ENSDFSTATE 3.0, PhotonEvaporation 6.1.2, RadioactiveDecay 6.1.2, .NET 10 Runtime, Avalonia UI, Inter font (SIL OFL 1.1), ANGLE (BSD-3-Clause), ScottPlot, SkiaSharp/Skia, HarfBuzzSharp/HarfBuzz, MicroCom.Runtime, Tmds.DBus.Protocol, and Microsoft Visual C++ runtime DLLs. See `THIRD-PARTY-NOTICES.txt`.

> This product includes software developed by Members of the Geant4 Collaboration (http://cern.ch/geant4).

Funded primarily by **DOST-PCIEERD Project No. 1213067 (2025)**. Developed iteratively with generative AI assistance (Google Antigravity and OpenAI Codex); the author reviewed and takes full responsibility for the software and documentation.
