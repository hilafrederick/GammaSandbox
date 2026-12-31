# GammaSandbox Documentation

Start with the [project README](../README.md#quick-start) or [project website](https://hilafrederick.github.io/GammaSandbox/) if you are new to GammaSandbox. This index separates user guides, scientific methods and historical verification evidence.

## Using GammaSandbox

| Guide | Purpose |
| --- | --- |
| [Release notes](../RELEASE_NOTES.md) | Windows 11 x64 downloads, SHA-256 verification, alpha status |
| [Example setups](../GammaSandbox/data/examples/) · [User models](../GammaSandbox/data/examples/USER_MODELS.md) | Ready-to-open models and versioned setup templates |
| [Preset catalogs](../GammaSandbox/data/presets/README.md) | Edit detector, environment, container and source catalogs |
| [Detector presets](detector-presets.md) | Materials, dimensions, response coefficients and provenance |
| [Acquisition and settings](settings-and-reproducible-acquisition.md) | Reproducible spectrum acquisition, Stop/Resume and setup changes |
| [Efficiency reporting](efficiency-reporting.md) | Interpreting FEPE, apparent efficiencies, ROI uncertainties and unavailable estimates |
| [Rendering and recovery](rendering-release-and-recovery.md) | 3D/2D backends, compatibility and platform qualification |
| [Worker diagnostics](worker-crash-diagnostics.md) | Logs, startup problems and local crash reports |

### Common keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+, | Open Experiment Setup |
| Ctrl+1 through Ctrl+6 | Jump to Source, Detector, Environment, Acquisition & MCA, Materials & Media, or Physics |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous Setup tab |
| F5 | Run, add or resume on MCA; trace new in 3D |
| F6 | Continuous MCA playback; switch editor/preview in Setup |
| Esc | Dismiss, stop active work or prompt for unsaved Setup changes |
| A / L / + / - | Fit, toggle logarithmic Y or zoom energy axis (plot focus) |
| Up / Down | Scale peak height without changing energy range |
| Left / Right | Step MCA cursor by one channel (ten with Shift) |
| Ctrl+S / Ctrl+Shift+S / Ctrl+P | Export spectrum CSV, JSON or plot PNG |
| Ctrl+F | Focus search in Worker Logs or searchable library |

## Scientific methods and limitations

- [Electromagnetic physics settings](physics-settings.md)
- [Event timing and pile-up](event-timing-and-pileup.md)
- [Coaxial source contact and mixed-source FEPE](coaxial-source-and-fepe.md)
- [Type M composite foil source](type-m-foil-source.md)
- [Phase 2 detector library](phase2-detector-library.md) and [verification, including the HPGe contact pin fix](phase2-verification.md)
- [Manuscript reproducibility archive](../reproducibility/README.md): production spectra, ROI tables, analysis, plotting, transport driver and version-pinned catalogs.

See the [current validation status and limitations](../README.md#validation-status--limitations). These reports document internal checks; they do not constitute completed external benchmarking or detector-specific experimental validation.

## Decay-series verification and performance evidence

- [Correctness and performance plan](decay-series-optimization-plan.md) (historical)
- [Stage 1: source correctness](decay-series-stage1.md)
- [Stage 2: evaluated photon presets and exposure equations](decay-series-stage2.md)
- [Stage 3: local decay blocks and observation windows](decay-series-stage3.md)
- [Stage 4: profiling and full-transport reference](decay-series-stage4.md)
- [Stage 5: extended inventories and compatibility](decay-series-stage5.md)
- [Performance datasets and SHA-256 manifests](performance/): retained at their original paths because the comparison script in `tests/DecaySeriesBenchmark/Compare.ps1` consumes reference files. Recorded hardware, installation paths and times describe the original benchmark environment, not portable setup requirements.

## Development and verification

- [Contributing and build instructions](../CONTRIBUTING.md) · [Changelog](../CHANGELOG.md) · [Security policy](../SECURITY.md).
- [GUI setup framework](gui-setup-framework.md) and [acquisition impact](gui-acquisition-impact.md).
- [GUI baseline](gui-baseline.md) and [GUI release verification](gui-verification.md). Historical links to ignored local outputs are shown as repository-relative paths, not public download links. Recreate them with the documented commands.
- [Internal development archive](internal/README.md): historical prompts, handoffs and audit records, not instructions for users of the public release.

The manuscript-reference build is `1.0.0-alpha.9` (code `88870f3`, release tag target `eded19c`). [CITATION.cff](../CITATION.cff) provides citation details. For licensing, see [LICENSE](../LICENSE) and [THIRD-PARTY-NOTICES.txt](../THIRD-PARTY-NOTICES.txt).
