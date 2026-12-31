# Changelog

GammaSandbox follows [Semantic Versioning](https://semver.org/) with numbered pre-release identifiers.

## [1.0.0-beta.1](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-beta.1) — 2026-12-30

- Unified the title and menu bar with the updated GammaSandbox logo and wordmark.
- Preserved user-created files during installer upgrades and removal, backed up modified shipped data, and added an installer regression covering those paths.
- Streamlined downloads, quick start, documentation and citation guidance. Clarified the detector catalog, response equation, manuscript provenance and licensing.
- Designated beta.1 (commit `377c6d9`) as the manuscript reference release. The rerun reproduced all 48 archived files byte for byte.

## [1.0.0-alpha.9](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9) — 2026-12-30 (initial public alpha)

The alpha.9 release tag points to `eded19c`. Its application and native engine sources match the earlier reference revision `88870f3`.

- Added public Windows x64 installer and portable ZIP, SHA-256 manifest, citation, contribution and security policies, release notes and manuscript reproducibility archive.
- 127 radionuclide catalog entries (125 nuclides/isomers + 2 equilibrium series presets), 20 built-in detector presets and customizable configurations, six EM physics constructors.
- Added per-style 3D fill opacity and translucent solid-shaded track viewing (`c819bea`, `1c3c8c6`).
- Restored the baseline transparent icon (`3b303f4`, `88870f3`) and integrated a Windows shell icon cache refresh helper (`88870f3`).
- Expanded third-party notices and installer licensing information; documented scientific verification, validation limitations and funding/AI disclosures.

See the [alpha.9 release notes](https://github.com/hilafrederick/GammaSandbox/releases/tag/v1.0.0-alpha.9) for full release details.

## Earlier internal milestones

| Milestone | Highlights |
| --- | --- |
| alpha.7 — 2026-12-23 | Native GPU / software 3D and vector 2D default for fresh profiles (`55f03b8`). |
| alpha.6 — 2026-12-23 | Rendering enhancements, appearance controls, packaging and recovery (`5ec47e0`–`d5e24d6`); separated MIT and third-party notices (`2bebfc8`). |
| alpha.5 — 2026-12-13/14 | GUI overhaul, transactional setup, templates, logging and readiness (`0f26e8c` and `816e316`), plus clean Windows publish and XAML verification (`d28e44e`). |
| 2026-11 to 2026-12 | Correlated gamma angular distributions (`ee3fdd5`); coaxial and delayed-decay parity fixes (`f879452`, `2825485`, `c3fde5d`); environment presets (`ddbfe20`); expanded radionuclides and mixtures (`a91dbd6`, `b79feef`); model templates, custom objects/materials, catalogs and themes (`ca06ada`, `cdc28f4`, `7801ec1`, `091ac44`, `f2de10f`); [physics settings](docs/physics-settings.md) and [Phase 2 detector library](docs/phase2-detector-library.md). |

The three historical custom detector starting entries introduced in `227b627` were removed in `fa40ea8`; custom editing is still supported.
