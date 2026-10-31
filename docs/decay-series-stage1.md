# Decay-series implementation: stage 1

Implemented 2026-10-31. This is the source-correctness stage of the [optimization plan](decay-series-optimization-plan.md).

## Behavior now available

Source menus and cocktail presets provide:

| Preset ID | Included radioactive roots | Activities at the reference time | Activity support |
|---|---|---|---|
| `th232_eq_gamma_roots` | Ac-228, Pb-212, Tl-208 | 100, 100, 35.94 kBq | Th-232 parent law, half-life 4.43e17 s |
| `ra226_eq_lower_gamma_roots` | Ra-226, Pb-214, Bi-214 | 100, 100, 100 kBq | Ra-226 parent law, half-life 5.049e10 s |

Each represents 100 kBq of parent-equivalent activity before cooling. The modeled root rates are approximately 235.94 and 300 kBq respectively; these are selected-root rates, not total complete-chain activities.

The physical Geant4 decay lifetimes remain unchanged. Supported inventories evolve with the common parent during cooling and acquisition. An ordinary independent mixture still evolves using each component's own half-life. Editing a row's nuclide identity removes its original activity support; editing its activity retains the declared support and produces a custom supported mixture in spectrum provenance.

The old series selections route to these presets when selected through the view model. Adding a series alias as a single cocktail component is blocked. Direct managed/native attempts to simulate a series alias as one parent ion are rejected with an explanation. Pure Ra-226 remains separately available.

Use **Source -> Cocktail Presets** to select the desired inventory. The preset descriptions state the model's scope and timing limitation. Source rows show which parent supports their activity. The existing single-nuclide activity control is not a parent-activity editor; change component activities through the mixture editor or reapply a preset.

## Source identity, exports, and continuation

- Menus and new snapshots identify presets by stable IDs instead of relying on their positions.
- Snapshot and source-row JSON preserve immutable supported-parent provenance.
- Historical 20/30/15 kBq thorium mixtures without support metadata remain independent mixtures. Loading one does not replace its activities with the new equilibrium preset.
- Managed/native source protocol version 2 distinguishes inventory evolution from physical nuclide lifetime. The managed service verifies the worker's source signature and effective timing/transport policies.
- Source composition and parent support are included in spectrum JSON exports. Mixture spectra report the inventory name rather than an unrelated highlighted nuclide.
- Checkpoints carry a `.source.json` signature alongside their existing random state and `.physics.json` provenance. The signature includes composition, activities, cooling, activity support, emission representation, and timing policy/window. Batch size, history offset, and seed do not change that identity.
- A different or missing source/timing signature requires a new acquisition. Checkpoints predating this implementation cannot resume through the new managed protocol without starting a new acquisition.
- Accumulation and continuous spectrum templates preserve/check the source-policy metadata. An explicitly supplied acquisition clock must match the configured source profile.

Rebuild and distribute the native worker with the managed application; an older worker is rejected instead of silently using independent daughter depletion.

## Physics limits retained in this stage

Both presets are reduced gamma-emitter inventories. The radium preset assumes established lower-chain equilibrium and radon retention; it does not implement a complete U-238 inventory or radon transport.

Full alpha, recoil, electron, and photon transport remain enabled. No spatial alpha culling has been introduced.

The existing timing approximation remains in effect and is explicitly reported as `legacy_mean_lifetime_window_v1`. This stage does not implement exact sampled-delay gating, a complete correlated-descendant timeline, random pileup, or an intrinsic scintillator response. Transport metadata reports `full_transport` within the existing source/timing policy.

The initial thorium branching ratio was taken from installed `RadioactiveDecay6.1.2/z83.a212`, whose ground-state alpha branch is 0.3594. SHA-256 of the reviewed file:

```text
19F6B5861BC76DFCC0802D2A5D68CF7B768008658719322890274F306F311A96
```

This identifies the ratio's reference data. Runtime dataset attestation and a complete evaluated photon-yield audit are still future work.

## Verification

The native Release worker and managed solution build successfully. The managed build reports no warnings or errors.

`tests/DecaySeriesRegression` covers supported cooling, parent/physical lifetime separation, independent depletion, exposure batching, stable source identity, snapshots and JSON persistence, legacy mixture preservation, and series routing.

Its `--native` path additionally checks:

- Rejection of series-as-parent input, unsupported source versions, and incomplete support definitions.
- Expected thorium primary fractions in 12,000-history runs at acquisition start and after approximately one hour of represented exposure.
- Nonzero raw counts in five major thorium energy regions.
- Equal radium/Pb-214/Bi-214 primary fractions and seven major lower-chain energy regions in 12,000 histories.
- Single-thread split-run/checkpoint equality with an uninterrupted run and rejection of a changed timing signature.
- Preservation of source metadata in continuous spectrum templates.
- View-model batch/continue behavior and supported-source JSON export.

The energy-region checks are smoke tests; they do not certify emitted line yields, net photopeak areas, or efficiencies. Single observations of run time are not optimization benchmarks or speedup claims.

The existing source-state, expected-line, transactional setup, decay acquisition, physical acquisition, continuous rendering, startup, detector-library, and physics-configuration managed regressions passed during development. Native decay-acquisition, physical-acquisition, continuous-rendering, and physics-configuration checks also passed; physics timing benchmarks were deliberately skipped. The physics suite's old zero-width response fixture was changed to a valid constant 1 keV width; its raw-transport assertions remain unchanged, including the established histogram baseline.

Commands:

```powershell
& .\GammaSandbox\native\g4_worker_nai\build.bat
dotnet build .\GammaSandbox.slnx
dotnet run --project .\tests\DecaySeriesRegression -- --native
dotnet run --project .\tests\DecayAcquisitionRegression -- --native
dotnet run --project .\tests\PhysicalAcquisitionRegression -- --native
dotnet run --project .\tests\ContinuousRenderingRegression -- --native
dotnet run --project .\tests\PhysicsConfigurationRegression -- --native --skip-benchmarks
```

## Following stages

1. Add the explicitly normalized five-line thorium and seven-line radium photon presets, with an evaluated-yield audit and photon-rate/parent-activity distinction.
2. Implement initiating-decay time origins, sampled-delay gates, and decay-block ownership; migrate delayed-isomer sources before changing the global timing default.
3. Establish reproducible performance fixtures for the corrected sources, profile costs, and evaluate optimizations against full transport with a defined statistical error budget.
4. Extend complete-chain evolution and intrinsic-background response as separately validated models.
