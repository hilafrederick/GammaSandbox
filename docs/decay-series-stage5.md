# Stage 5 — Extended actinide gamma-response inventories

Date: 2026-10-31. The extended equilibrium actinide source feature is implemented. Disturbed-chain evolution and intrinsic scintillator response remain separate source features, with their own input and validation requirements.

## Delivered sources

Source → Cocktail Presets now provides two additional choices. The original selected-gamma-emitter and independent-photon presets retain their identities and remain available.

| Preset ID | Sampled roots at 100 kBq parent activity | Sampled root rate |
|---|---|---:|
| `th232_eq_extended_main_branches` | Th-232, Ra-228, Ac-228, Th-228, Ra-224, Rn-220, Po-216, Pb-212, Bi-212 at 100 kBq each; Tl-208 at 35.94 kBq | 935.94 kBq |
| `u238_eq_extended_main_branches` | U-238, Th-234, Pa-234m, U-234, Th-230, Ra-226, Rn-222, Po-218, Pb-214, Bi-214, Pb-210, Bi-210, Po-210 at 100 kBq each; Pa-234 ground state at 0.16 kBq | 1,300.16 kBq |

These are declared dominant-chain, closed-system equilibrium gamma-response models. They assume retained radon, a common spatial source distribution, and established equilibrium. Their supporting activity law uses the parent half-life through cooling and acquisition. It is distinct from each emitter's physical decay lifetime.

Po-212 and Po-214 are owned descendants of Bi-212 and Bi-214, not additional independent roots. Their delays are sampled and their emissions contribute only inside the configured local observation window. Other separately sampled root populations stop recursive decay after recoil transport. Alpha and recoil transport remain enabled. Extended presets require local decay-block timing; both managed and native validation reject a legacy-recursion request that could double-count sampled daughters.

**Scope matters:** the uranium model omits Po-214 decays occurring after its Bi-214 response window; those decays are not rescheduled as separate histories. Consequently it is not a complete total-alpha-activity, dose, or intrinsic-background model. Correlations across separately sampled roots are excluded. Trace branch populations, including the 0.02% Po-218 beta branch and spontaneous-fission inventories, are not evolved. The label “extended” does not mean a complete coupled natural-series timeline or a validated neutron/fission source.

## Nuclear states, catalog, and data

Eighteen physical nuclides are appended to `data/radionuclides.json`, preserving the existing catalog positions. Missing preset components and unknown single-source IDs now fail before acquisition instead of becoming the library's fallback isotope. No existing series alias is reinterpreted as a pure parent ion.

Pa-234m requires excitation **73.92 keV with floating level base `X`** in the pinned Geant4 data. An unflagged 73.92 keV state is a different state. The optional floating-level field now survives source serialization and snapshot restoration through the physical catalog; the native generator supplies it to `G4IonTable`. Population ownership compares the floating flag as well as the isotope and excitation.

The managed/native source protocol is version **5**. Source signatures include nuclear state identity for mixtures and individual ions. Older worker executables and incompatible source checkpoints are rejected. This intentionally requires a new acquisition when loading an older source-signature checkpoint; an acquired historical spectrum is not silently relabeled.

Inventory half-lives and the Pa-234m IT ratio (0.0016) are pinned to RadioactiveDecay6.1.2. The [test data manifest](performance/decay-series-stage5-data-manifest.json) records relevant radioactive, photon-evaporation, and ENSDF-state SHA-256 hashes. It is not full runtime data attestation.

Selected additional expected-line yields come from photon-emission tables, per 100 emitter decays:

| Emitter | Energy (keV) | Photons per 100 decays | Reference |
|---|---:|---:|---|
| Bi-212 | 727.330 | 6.65 | [LNHB evaluation, photon table p. 7](https://www.lnhb.fr/nuclides/Bi-212_tables.pdf) |
| Th-234 | 63.30; 92.38; 92.80 | 3.75; 2.18; 2.15 | [LNHB evaluation, photon table p. 4](https://www.lnhb.fr/nuclides/Th-234_tables.pdf) |
| Pa-234m | 1001.026 | 0.847 | [LNHB evaluation, photon table p. 9](https://www.lnhb.fr/nuclides/Pa-234m_tables.pdf) |
| Pb-210 | 46.539 | 4.252 | [LNHB evaluation, photon table p. 3](https://www.lnhb.fr/nuclides/Pb-210_tables.pdf) |

These are selected expected lines, not a complete evaluated emission catalog. Geant4 supplies transport emissions from its installed data. Do not confuse photon probability with total transition probability including conversion electrons.

The catalog conversion now consistently divides percent intensities by 100, including intensities below 1%. For example, the Pa-234m line is 0.00847 photons/decay, not 0.847. This also corrects previously misconverted weak calibration X-ray yields. The detector regression preserves its stored baseline files and explicitly migrates only the two known Co-60 source X-ray yield fields in memory; detector fields and native reference spectra remain protected.

## Before-transport emission diagnostics

`SimulationConfig.RecordDecayPhotons` enables optional counters for photons produced by accepted local radioactive decays before detector transport. They include nuclear de-excitation and atomic relaxation produced by the decay process. Multiple photons may occur per history; these counters are not the independent-photon histories denominator and do not redefine FEPE.

The native worker merges counts by photon energy (rounded to 1e-6 keV). Metadata uses `decayPhotons`, with `energyKeV` and `photons`. Counters persist in exports and merge without aliasing source batches. They do not consume random numbers, enter source signatures, or become saved detector settings. Legacy timing and photon-source requests reject this diagnostic flag rather than return misleading empty radioactive tallies.

## Verification

`ExtendedDecaySeriesRegression --native` passes supported cooling, preset/root identities, state-sensitive signatures, snapshots, invalid-state and unknown-root rejection, native root fractions, Bi-Po ownership, before-transport gamma checks, diagnostic persistence/merging, and exact single-thread instrumentation equivalence.

At seed 314159, 50,000 histories per extended preset, four threads:

| Source gamma | Emitted photons | Corresponding sampled roots | Evaluated expectation per root |
|---|---:|---:|---:|
| Bi-212, 727.330 keV | 383 | 5,399 | 6.65% |
| Pa-234m, 1001.026 keV | 40 | 3,827 | 0.847% |
| Th-234, 63.300 keV | 146 | 3,702 | 3.75% |
| Pb-210, 46.539 keV | 176 | 4,000 | 4.252% |

These are statistical regression checks with six-standard-deviation bounds and a 5% allowance for evaluation/data-library differences. They detect missing or grossly incorrect emissions and are not precision certification of weak yields.

All four original source representations reproduce their Stage 4 fixed-seed raw histogram hashes at 100,000 histories and one thread. The [compatibility artifact](performance/decay-series-stage5-compatibility.json) records the updated executable and protocol. Its individual timings are compatibility-run observations, not a new controlled performance matrix. The Stage 4 timing artifacts remain the historical version-4 reference.

Release native and managed builds pass with zero managed warnings/errors. The new extended-source regression and the existing native timing, selected-series, photon-preset, decay acquisition, physical acquisition, continuous-rendering, startup, detector-library, and physics-configuration checks pass. The timing audit now covers all 44 physical local-timing catalog entries. All six electromagnetic constructors and the release CTest window-boundary checks pass. Managed source-state, expected-line, transactional setup, and detector checks pass; `git diff --check` is clean.

Commands:

```powershell
& ./GammaSandbox/native/g4_worker_nai/build.bat
dotnet build GammaSandbox.slnx
dotnet run --project tests/ExtendedDecaySeriesRegression -- --native
```

## Separately scoped source features

- **Disturbed-chain aging/radon behavior:** requires an initial population, elapsed history, daughter production/loss model, and spatial retention/redistribution assumptions. Independent exponential depletion is not a substitute for this coupled calculation. No coupled-chain aging model is exposed by these presets.
- **Intrinsic crystal radioactivity:** requires isotope concentration/activity, active-volume distribution, and a detector response appropriate to the claimed measurement. Alpha quenching, light response, and electronics are not supplied by preserving deposited energy. No calibrated intrinsic scintillator-background preset is claimed.
- **Delayed calibration inventories:** Cs-137, Mo-99, Sn-113, and Ce-144 retain their explicit legacy policy until separate daughter-population models are delivered.

The extended actinide gamma-response feature is complete within the scope above. These remaining features are not marked complete by this delivery.
