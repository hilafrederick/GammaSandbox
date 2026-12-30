# GammaSandbox v1.0.0-beta.1 — Public Beta

Released 30 December 2026 · Windows 11 (x64)

- **[Download Windows Installer (Setup.exe)](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/GammaSandbox-v1.0.0-beta.1-Setup.exe)** — recommended; adds shortcuts and performs a one-time Geant4 warmup check.
- **[Download Portable ZIP](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/GammaSandbox-v1.0.0-beta.1-win-x64-portable.zip)** — extract to a writable folder and launch `GammaSandbox.exe`.
- [SHA256SUMS.txt](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/SHA256SUMS.txt) · [Release assets](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-beta.1) · [Project website](https://hilafrederick.github.io/GammaSandbox/)

Both packages include the .NET 10 runtime, required Geant4 11.4.3 MT engine and physics datasets. No separate Geant4 or .NET installation is required. Portable settings and templates are kept in the local `config\` directory.

> **SmartScreen:** Beta Windows binaries are unsigned (not Authenticode code-signed). Windows SmartScreen may show an “unknown publisher” warning. Verify the downloaded file against the published SHA-256 checksums before running.

> **Beta scope:** Intended for teaching, simulation planning and research exploration. Efficiencies are simulated estimates; uncertainties reflect counting statistics only. External code-to-code benchmarking and detector-specific experimental validation remain pending.

## Verify downloads

In PowerShell, open the folder containing your downloaded file and run the corresponding command:

```powershell
Get-FileHash .\GammaSandbox-v1.0.0-beta.1-Setup.exe -Algorithm SHA256
Get-FileHash .\GammaSandbox-v1.0.0-beta.1-win-x64-portable.zip -Algorithm SHA256
```

Compare its hash with [SHA256SUMS.txt](https://github.com/hilafrederick/GammaSandbox/releases/download/v1.0.0-beta.1/SHA256SUMS.txt).

## Get started

1. Open GammaSandbox and select **Experiment Setup** (Ctrl+,).
2. Choose a detector and source, configure the experiment, and select **Save**.
3. Press **F5** in **MCA Spectrum** to simulate; inspect the spectrum and peak analysis, trace events in 3D, or export results.

See the [public README](https://github.com/hilafrederick/GammaSandbox#quick-start) for screenshots and more detailed guidance.

## Changes since alpha.9

- Unified the title and menu bar with a larger GammaSandbox logo and wordmark.
- The installer preserves user-created files and backs up customized shipped catalogs and examples before upgrades or removal. Backups are stored under `%ProgramData%\GammaSandbox\catalog-backups`.
- The manuscript reference build and the archived production data remain pinned to their original revisions.

## Included capabilities

- Desktop interface (.NET 10, Avalonia 11.3.12, ScottPlot 5) with Experiment Setup, MCA spectrum, 3D events, 2D schematic and Worker Logs.
- Headless multithreaded C++17 Geant4 11.4.3 transport worker and standalone geometry exporter; no Qt or visualization plugins in the packaged engine.
- **127 catalog entries** (125 radionuclides/isomers + 2 equilibrium series presets), mixed nuclides, independent gamma lines and sample geometries including disc, vial/tube and Marinelli beaker.
- **20 built-in detector presets**, customizable detector configurations, editable catalogs and shielding/environment models.
- **Six EM constructors** (Standard EM Options 1–4, Livermore, Penelope), default 0.1 mm production range cuts and configurable coincidence resolving window (default 10 µs).
- Native 3D and vector 2D visualization, spectrum re-broadening, peak-area analysis, FEPE / Apparent / Unavailable labels, templates and CSV/JSON/PNG exports.

## Manuscript & Reference Revision

Frederick C. Hila, *GammaSandbox: A Geant4-based virtual laboratory for gamma-ray spectrometry*, DOST-PNRI, 2026 (draft preprint in preparation).

- Manuscript application/native engine code: [`88870f3ca9fe013f1ace328887510557ae8631e8`](https://github.com/hilafrederick/GammaSandbox/commit/88870f3ca9fe013f1ace328887510557ae8631e8).
- Manuscript reference release [`v1.0.0-alpha.9`](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9): [`eded19c`](https://github.com/hilafrederick/GammaSandbox/commit/eded19cbc0c3bdc8afc9062ced3d79f557a6ab01), with unchanged application/native engine source.
- The [repository reproducibility archive](https://github.com/hilafrederick/GammaSandbox/tree/v1.0.0-alpha.9/reproducibility) contains the 22 production spectra and ROI tables (10⁶ histories each), detector definitions, Python analysis and plotting scripts, transport driver, verification summaries and catalog snapshots. The production CSVs were generated under `alpha.5` (`816e316`); source-diff inspection and byte-for-byte spot-checks support invariance for `alpha.9`. Not all runs were re-executed. See [provenance](https://github.com/hilafrederick/GammaSandbox/blob/v1.0.0-alpha.9/reproducibility/README.md).
- Cite GammaSandbox and Geant4 using [CITATION.cff](https://github.com/hilafrederick/GammaSandbox/blob/main/CITATION.cff).

## Validation status & known limitations

- **Internal checks documented for the manuscript reference build:** Co-60 cascade angular correlation (`R = 1.1044 ± 0.0101` vs. theoretical `1.1101`), Po-212 / Co-60 coincidence time-gating, 1-thread / 4-thread / paused-resumed spectrum SHA-256 reproducibility under the same build and data, 16/16 native CTests, source guards and regression suites.
- **External validation pending:** Code-to-code benchmarking (FLUKA, EGSnrc, P-TReCK-TCS, ICRM TCS benchmark) and detector-specific experimental validation have not been completed. Do not assume absolute laboratory calibration accuracy.
- **Counting statistics only:** Uncertainties omit window-choice/continuum bias, nuclear data, material composition/density and detector geometry tolerances.
- **Response model:** Empirical Gaussian broadening omits charge trapping, light-collection non-uniformity, incomplete charge-collection tails, electronic shaping, dead time, random pile-up and ambient background. Some detector parameters are representative or lack recorded calibration sources.
- **Preserved geometry finding:** Sampled overlap checking reports `ContactPin_Phys` overlapping `DeadLayer_Phys` by approximately 141 µm at the rounded tip in the protected `hpge-bulletized` preset, retained unchanged for baseline parity. See the [verification report](https://github.com/hilafrederick/GammaSandbox/blob/v1.0.0-alpha.9/docs/phase2-verification.md).
- **Platform and qualification:** Windows 11 x64 packages only. Linux/macOS end-to-end testing, clean-machine install/upgrade/uninstall, native-resolution display timing and independent release review are pending. Cross-platform bitwise reproducibility is not guaranteed.
- **Checkpoints:** Session-only in-memory state; exported spectra cannot resume an interrupted run after restarting the app.

## Licensing & third-party notices

- GammaSandbox project code: [MIT License](https://github.com/hilafrederick/GammaSandbox/blob/v1.0.0-alpha.9/LICENSE).
- Bundled **G4EMLOW 8.8** physics data carries an upstream notice (`engine\data\G4EMLOW8.8\README`): *"DATA ARE \*NOT\* FOR COMMERCIAL USE AND MUST BE USED WITHIN GEANT4."* Obtain permission from the rights holders before commercial use with the bundled data.
- Geant4 11.4.3 (Geant4 Software License v1.0), CLHEP (`G4clhep.dll`, LGPL v3 / GPL v3), and other bundled software and datasets retain their respective terms. See [THIRD-PARTY-NOTICES.txt](https://github.com/hilafrederick/GammaSandbox/blob/v1.0.0-alpha.9/THIRD-PARTY-NOTICES.txt) for complete notices.

> This product includes software developed by Members of the Geant4 Collaboration ([http://cern.ch/geant4](http://cern.ch/geant4)).

Funded and monitored primarily by **DOST-PCIEERD Project No. 1213067 (2025)**. Developed iteratively with generative AI assistance (Google Antigravity and OpenAI Codex) around defined detector models, scoring rules and automated verification tests; the author reviewed and takes full responsibility for the software and documentation.
