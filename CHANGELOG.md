# Changelog

All notable changes to GammaSandbox are documented in this file.
Versions follow [Semantic Versioning](https://semver.org/) with `-alpha.N` pre-release identifiers while qualification and external validation remain in progress.

## [1.0.0-alpha.9] - 2026-12-30 (initial public alpha pre-release)

Application and native engine source match revision `88870f3` (`2026-12-24`). Release packaging, documentation, third-party notices, citation metadata, and manuscript reproducibility materials were prepared on top of `88870f3`.

### Added
- Separate surface fill opacity memory for each 3D geometry style (`Lit`: 30% default, `Scientific`: 30%, `Solid shaded`: 100%) in **Theme & colors -> Geometry** (`c819bea`).
- Translucent solid-shaded 3D geometry reveals particle tracks when fill opacity is below 100% (`1c3c8c6`).
- Windows shell icon cache refresh helper (`build/refresh-icon-cache.ps1`) integrated into release packaging (`88870f3`).
- Initial public open-source release materials: `CITATION.cff`, `CHANGELOG.md`, `RELEASE_NOTES.md`, `CONTRIBUTING.md`, `SECURITY.md`, `.github/ISSUE_TEMPLATE/`, expanded `THIRD-PARTY-NOTICES.txt`, portable Windows x64 archive with `config\` portable profile mode, `SHA256SUMS.txt`, and manuscript reproducibility archive in `reproducibility/`.

### Changed
- Reverted Windows application/installer icon from the intermediate friendly variation (`3b303f4`) back to the baseline transparent GammaSandbox icon (`88870f3`).
- Updated `README.md` to reflect the 127-entry radionuclide catalog (125 nuclides/isomers + 2 equilibrium series presets), 20 built-in detector presets + 3 custom templates, 6 EM physics constructors, native 3D/2D rendering backends, verification suite, validation status, limitations, and funding/AI disclosures.
- Expanded `THIRD-PARTY-NOTICES.txt` and `build/InstallerLicenses.txt` to document .NET 10, Avalonia, Inter font, ANGLE, ScottPlot, SkiaSharp/Skia, HarfBuzzSharp/HarfBuzz, MicroCom.Runtime, Tmds.DBus.Protocol, and Microsoft Visual C++ runtime notices alongside Geant4, CLHEP, and the Geant4 physics datasets.

## [1.0.0-alpha.7] - 2026-12-23 (internal milestone)
- Enabled native OpenGL ES / ANGLE 3D (with Native Software 3D fallback) and Vector 2D schematic viewports by default for fresh profiles (`55f03b8`).

## [1.0.0-alpha.6] - 2026-12-23 (internal milestone)
- Completed native 3D viewport enhancements, appearance controls, schematic layouts, opt-in rendering profiles, packaging integration, and recovery workflows (`5ec47e0` .. `d5e24d6`).
- Separated MIT `LICENSE` from `THIRD-PARTY-NOTICES.txt` and added `build/InstallerLicenses.txt` (`2bebfc8`).

## [1.0.0-alpha.5] - 2026-12-13 / 2026-12-14 (internal milestone; tag `skia-baseline-816e316e`)
- Completed major GUI overhaul, Experiment Setup transaction framework, User Templates library, preset catalogs, Worker Logs diagnostics, and Geant4 startup/readiness feedback (`0f26e8c`, `816e316`).
- Added clean Release `win-x64` publish and precompiled Avalonia XAML check in `build/build-release.bat` (`d28e44e`).

## Earlier internal milestones (2026-11 to 2026-12)
- Correlated gamma-gamma angular distribution enabled by default in `G4PhotonEvaporation` PreInit (`ee3fdd5`).
- Coaxial cryostat/contact-pin geometry fixes, delayed daughter isomer timing parity, isomer excitation energies, and `PrimaryNuclideHistories` matching (`f879452`, `2825485`, `c3fde5d`).
- Enclosure presets (bare, cylindrical Pb/Sn/Cu graded castle, stacked 50 mm Pb brick cave, counting room), adaptive accessories (attenuation plate, X-ray filter, backscatter block), and live geometry clash warnings (`ddbfe20`).
- Expanded radionuclide catalog to 127 entries (125 nuclides/isomers + 2 equilibrium series presets) with multi-nuclide mixtures and decay-during-acquisition kinetics (`a91dbd6`, `b79feef`).
- Custom setup templates (`.gsx.json`), arbitrary 3D environment objects, custom materials, preset catalogs, and spectrum themes (`ca06ada`, `cdc28f4`, `7801ec1`, `091ac44`, `f2de10f`).
- Configurable 6 Geant4 EM constructors, per-particle production range cuts, process toggles, and physics provenance (`docs/physics-settings.md`).
- Phase 2 expanded detector library: 20 built-in presets + 3 custom templates (`docs/phase2-detector-library.md`).
