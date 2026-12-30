# Manuscript Reproducibility Materials

This directory archives the simulation outputs, analysis scripts, plotting scripts, transport driver, verification summaries, and version-pinned preset catalog snapshots accompanying the draft preprint:

> **Frederick C. Hila**, *"GammaSandbox: A Geant4-based virtual laboratory for gamma-ray spectrometry"*, Department of Science and Technology — Philippine Nuclear Research Institute (DOST-PNRI), 2026.

Reference software build: **GammaSandbox `1.0.0-alpha.9`** (revision `88870f3ca9fe013f1ace328887510557ae8631e8`, Windows x64, Geant4 `11.4.3` MT, Standard EM Option 4, 0.1 mm range cuts, 16 threads).

> **Provenance note:** As detailed in [README.txt](README.txt), the 22 archived production CSVs were originally generated with `1.0.0-alpha.5` (`816e316`); invariance under `1.0.0-alpha.9` (`88870f3`) was verified by inspecting the full diff between `816e316` and `88870f3` (no changes to transport physics, detector construction, stepping, scoring, broadening, ROI, or preset definitions) and by byte-for-byte SHA-256 spot-checks of `nai100_single.csv`, `nai100_single_roi.csv`, `ge100_single.csv`, `ge100_single_roi.csv`, `nai-3x3.json`, and `hpge-bulletized.json`. All data are **simulated** and quoted uncertainties reflect **counting statistics only**.

The public [release tag](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9) points to `eded19c` and preserves the manuscript application/native engine source. The version-pinned ancillary snapshots below are retained as originally archived. The historical mention of three additional custom detector starters refers to legacy entries removed in `fa40ea8`; the alpha.9 shipped catalog contains 20 built-in presets and supports custom editing.

## Contents

| Path | Description |
| --- | --- |
| `README.txt` | Original ancillary archive documentation and provenance notes. |
| `analysis.py` | Standard-library Python 3 script reconstructing all net peak areas, counting uncertainties, efficiencies, TCS factors, matrix-transfer factors, common-window sensitivity, angular correlation check, and $^{212}\mathrm{Po}$ time-gate fractions. |
| `figures.py` | NumPy + Matplotlib script generating `cobalt.pdf` (Fig. 1(c)) and `matrix.pdf` (Fig. 4(b)–(c)). |
| `Program.cs`, `Bench.csproj` | .NET 10 calculation driver invoking `Geant4SimulationService` to re-run all 22 production simulations (or selected run names). |
| `<run>.csv`, `<run>_roi.csv` | 22 production spectra (10^6 histories each) and matching ROI integration bounds/results (`nai100`, `nai10`, `nai1`, `well`, `ge100`, `ge10`, `ge1` with `_decay`/`_single`; `air`, `water`, `silica15`, `silica20` with 7-line and `_mono` 661.66 keV controls). |
| `nai-3x3.json`, `nai-well-3x3.json`, `hpge-bulletized.json`, `hpge-large-coaxial.json` | Serialized detector preset definitions used in the 22 production runs. |
| `angular.txt`, `timing.txt` | Summary outputs from the $^{60}\mathrm{Co}$ cascade angular-correlation and $^{212}\mathrm{Po}$/$^{60}\mathrm{Co}$ decay-time gating checks. |
| `supplementary/` | Version-pinned snapshots for `1.0.0-alpha.9` (`88870f3`): `radionuclides.csv` (127 entries: 125 nuclides/isomers + 2 equilibrium series presets), `detector-presets.md`, `physics-settings.md`, and `README.txt`. |

## Quick Verification (No Geant4 Required)

From this directory with Python 3 (on Windows, `py -3` or `python`):

```powershell
# Recompute all tables, efficiencies, ratios, and verification statistics
py -3 analysis.py

# Regenerate vector plots (requires NumPy and Matplotlib)
py -3 figures.py
```

Note: running `figures.py` writes `cobalt.pdf` and `matrix.pdf` in this directory.

## Re-Running Transport Simulations

Requires a built native Geant4 worker (`g4_worker_nai.exe`), the Geant4 `11.4.3` runtime/datasets (`G4EMLOW 8.8`, `G4ENSDFSTATE 3.0`, `PhotonEvaporation 6.1.2`, `RadioactiveDecay 6.1.2`), and the .NET 10 SDK. Copy `Bench.csproj` and `Program.cs` into a separate empty working directory so archived CSVs are not overwritten, build against your checkout root, and run from an empty output directory:

```powershell
$env:GAMMA_ROOT = (Resolve-Path "..").Path
dotnet build Bench.csproj -c Release "-p:GammaRoot=$env:GAMMA_ROOT"
# Run specific configurations (or omit args to run all 22):
dotnet bin\Release\net10.0\Bench.dll nai10_decay nai10_single
```
