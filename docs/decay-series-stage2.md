# Decay-series implementation: stage 2

Implemented 2026-10-31. This stage adds evaluated independent-photon calibration presets and distinguishes absolute emission yields from normalized sampling weights. It builds on the [supported radioactive inventories in stage 1](decay-series-stage1.md).

## Selecting and normalizing a source

Use **Source -> Equilibrium Photon Lines**, or **Experiment Setup -> Source -> Discrete Lines -> Line Presets**:

| Stable ID | Preset |
|---|---|
| `th232_eq_photon_lines_5` | Th-232 equilibrium: five representative photon lines |
| `ra226_eq_lower_photon_lines_7` | Ra-226 lower-chain equilibrium: seven representative photon lines |

New equilibrium photon presets default to **parent-equivalent activity**, initially 100 kBq before cooling. In the Discrete Lines tab, choose between:

1. **Parent-equivalent activity:** specify parent activity in kBq before cooling. The selected photon yield determines the emitted photon rate; cooling and subsequent acquisition use the supporting parent's activity law. The Execution photon-rate control displays the derived initial rate and is disabled for editing.
2. **Emitted photons / second:** specify the emitted rate in Execution settings. This rate stays constant. The selected line yields determine relative sampling probabilities; parent activity and cooling do not determine exposure in this mode.

At 100 kBq before cooling:

| Source | Selected photons per parent-equivalent decay | Initial selected photon rate |
|---|---:|---:|
| Thorium five-line preset | 1.51760947 | 151,760.947 photons/s |
| Radium seven-line preset | 1.38192 | 138,192 photons/s |

The rate includes only selected lines. It is neither the complete chain's total photon rate nor its total nuclear-decay rate. The lower-chain radium model assumes retained radon and established equilibrium; it is not a full U-238 inventory.

Exactly one independent source photon is emitted per history. Source beta particles, omitted emissions, cascade correlations, and random pileup are excluded by this representation. Photon interactions and their electron/positron secondaries retain full transport. No alpha or recoil culling has been introduced.

Editing a preset's energies or weights through the editor removes its evaluated-preset identity and parent-activity normalization. The resulting custom source uses relative weights and the stored direct photon rate. Relabeling a line does not change its energy or yield basis. Reapply the evaluated preset to restore its absolute normalization. Direct service callers that retain absolute normalization while supplying different lines are rejected.

Existing relative-weight presets retain their previous behavior. No activity interpretation is inferred for historical line lists solely from a saved selector index.

## Evaluated photon-data audit

Revision 1 stores energy, emitter identity, photons per emitter decay, standard uncertainty of that photon yield, equilibrium activity ratio, evaluation date, source URL, and one-based PDF page for every selected line. The values below come from the **photon/gamma-emission** tables, rather than the gamma-plus-conversion transition tables. Access date: 2026-10-31.

| Emitter | Energy (keV) | Photons / emitter decay | Yield standard uncertainty | Activity ratio to parent | Evaluation date | PDF page |
|---|---:|---:|---:|---:|---|---:|
| Pb-212 | 238.632 | 0.4326 | 0.0042 | 1 | 2025-05-31 | 4 |
| Tl-208 | 583.187 | 0.850 | 0.003 | 0.3594 | 2016-05-31 | 5 |
| Ac-228 | 911.196 | 0.262 | 0.008 | 1 | 2010-01-12 | 15 |
| Ac-228 | 968.960 | 0.159 | 0.005 | 1 | 2010-01-12 | 15 |
| Tl-208 | 2614.511 | 0.99755 | 0.00004 | 0.3594 | 2016-05-31 | 6 |
| Ra-226 | 186.211 | 0.03555 | 0.00019 | 1 | 2007-06-01 | 3 |
| Pb-214 | 295.224 | 0.18414 | 0.00036 | 1 | 2010-12-15 | 5 |
| Pb-214 | 351.932 | 0.3560 | 0.0007 | 1 | 2010-12-15 | 5 |
| Bi-214 | 609.312 | 0.4549 | 0.0019 | 1 | 2010-12-15 | 15 |
| Bi-214 | 1120.287 | 0.1491 | 0.0003 | 1 | 2010-12-15 | 16 |
| Bi-214 | 1764.494 | 0.1531 | 0.0005 | 1 | 2010-12-15 | 17 |
| Bi-214 | 2204.21 | 0.04913 | 0.00023 | 1 | 2010-12-15 | 17 |

Primary references: [Pb-212](https://www.lnhb.fr/nuclides/Pb-212_tables.pdf), [Tl-208](https://www.lnhb.fr/nuclides/Tl-208_tables.pdf), [Ac-228](https://www.lnhb.fr/nuclides/Ac-228_tables.pdf), [Ra-226](https://www.lnhb.fr/nuclides/Ra-226_tables.pdf), [Pb-214](https://www.lnhb.fr/nuclides/Pb-214_tables.pdf), and [Bi-214](https://www.lnhb.fr/nuclides/Bi-214_tables.pdf).

The Tl-208 population ratio remains **0.3594**, explicitly taken from the installed `RadioactiveDecay6.1.2/z83.a212` branch used in stage 1. This is a separately identified population-model input, not another factor hidden inside the per-Tl-208 photon yields. Its reviewed file hash is recorded in the stage 1 report. The slightly different LNHB Bi-212 evaluation is not silently substituted for that branch input.

These photon evaluations can differ from the rounded catalog values and from the nuclear libraries driving radioactive-decay transport. The independent presets retain their own pinned revision and evaluation metadata; this stage does not replace all existing catalog yields or attest every runtime Geant4 dataset. A changed evaluated dataset requires a new preset revision.

The yield uncertainties are stored as provenance. They are not propagated into the current counting-statistics efficiency error bars. Population-ratio uncertainties and evaluation covariances are not modeled here. The displayed precision identifies adopted central values, not a claim of exact physical probabilities.

## Sampling and exposure equations

For selected line l from emitter i:

```text
Y_l = activity_ratio_i * photons_per_emitter_decay_l
S = sum_selected_lines(Y_l)
P_l = Y_l / S
```

Apply the Tl-208 population factor once, when calculating Y_l. Preserve Y_l and P_l separately; the former is an absolute per-parent-equivalent yield, and the latter is a photon-history sampling probability.

For parent normalization:

```text
A_parent(t) = A_parent_before_cooling * exp(-lambda_parent * (cooling_time + t))
R_selected_photons(t) = A_parent(t) * S
represented_histories(t0, dt) = integral R_selected_photons(t) dt
```

For direct-rate normalization:

```text
R_selected_photons(t) = user_photons_per_second
represented_exposure = emitted_histories / user_photons_per_second
```

The host's acquisition clock performs this exposure calculation. The native generator samples the fixed P_l distribution and transports one independent source photon per history. Parent normalization changes exposure bookkeeping, not source-photon multiplicity.

## Emitted-photon accounting and efficiency

The native worker now records primary photon counts by emitted energy, including all primary vertices and particles, independently of whether the detector is hit. Worker-thread results merge those counters into `primaryPhotonHistories`. The managed service requires their total to equal the requested discrete-source histories.

Completed discrete spectra and isolated-line ROI calculations use the **actually sampled emitted count** as the denominator, rather than only `histories * P_l`. Sampling probabilities remain separately available in the expected-line yield column; absolute evaluated yields remain in the photon evaluation metadata.

Continuous playback does not know which source energies belonged to a partial batch until its emission accounting is committed. It uses expected sampling fractions during that interval. Once committed emission counts cover the displayed histories, the exact sampled denominators are available. Empty templates and accumulated spectra retain both the source provenance and these counters.

Existing interference exclusions remain active. In the radium preset, the 1120.287 keV photon's single-escape energy is approximately 609.287 keV, close to the 609.312 keV source line. An ROI spanning both remains excluded from an isolated-line FEPE claim. This stage does not relax peak-isolation criteria to force an efficiency result.

## Persistence, provenance, and compatibility

- New line presets use stable IDs in menus and snapshots.
- Snapshots retain normalization, parent activity, cooling, and preset revision, including when the photon tab is inactive. Apply/cancel preserves those settings.
- Acquisition freezes preset selection, normalization, parent activity, and line editing.
- Spectrum JSON includes the normalization settings, readable normalization basis, complete evaluated line metadata, and sampled primary-photon counts.
- Source signatures distinguish evaluated preset revisions and normalization modes. In parent mode, the unused stored direct rate does not identify the physical source.
- The worker source protocol is now version **3**. Rebuild/distribute the native executable with the managed application. Older workers are rejected, and earlier source-signature checkpoints require a fresh acquisition.

The radioactive presets retain their stage 1 supported-inventory behavior. The existing legacy coincidence-timing policy remains explicitly reported; exact descendant timing is still stage 3 work.

## Verification

Native Release and managed builds pass. The new `PhotonPresetRegression` checks:

- Adopted yield sums and the single application of the Tl-208 population factor.
- Parent activity scaling, parent half-life cooling/evolution, direct-rate behavior, and photon-history exposure.
- Stable preset identity, snapshot persistence, inactive-tab restoration, acquisition locks, and edited-line demotion.
- Rejection of arbitrary line weights under evaluated parent normalization.
- Native 30,000-history runs for both presets on four threads, seed 98765, using view-model default source/detector geometry and the preset-selected MCA energy range.
- Every emitted line fraction within six binomial standard deviations of its specified probability.
- Exactly one counted source photon per history, exact emitted denominators for eligible isolated ROIs, and retention of the 609 keV interference exclusion.
- Continuous-template accumulation, partial-playback fallback, metadata JSON round trips, UI batch continuation, and exported evaluation provenance.

Example observed native run times were 0.454 s for the thorium fixture and 0.247 s for the radium fixture. These are single test observations, exclude initialization/managed work, and are not a controlled speedup comparison with radioactive cocktails.

The stage 1 native series regression, managed source-state/expected-line/setup/detector/acquisition/rendering/startup/physics checks, and native physical-acquisition, continuous-rendering, startup, and six-constructor physics checks also passed during this stage. The protected pre-change raw transport histogram remains unchanged. Performance benchmarks in the physics suite were skipped.

```powershell
& .\GammaSandbox\native\g4_worker_nai\build.bat
dotnet build .\GammaSandbox.slnx
dotnet run --project .\tests\PhotonPresetRegression -- --native
dotnet run --project .\tests\DecaySeriesRegression -- --native
dotnet run --project .\tests\PhysicalAcquisitionRegression -- --native
dotnet run --project .\tests\ContinuousRenderingRegression -- --native
dotnet run --project .\tests\EngineStartupRegression -- --native
dotnet run --project .\tests\PhysicsConfigurationRegression -- --native --skip-benchmarks
```

## Remaining work

Stage 3 is the initiating-decay time origin, sampled-delay scoring window, decay-block ownership, and delayed-isomer migration. Complete-chain aging, runtime nuclear-data attestation, intrinsic scintillator response, electronics/pileup, and geometry-qualified alpha shortcuts remain separate work. Full particle transport remains the reference.
