# Stage 3 — Local decay blocks and observation windows

Implemented 2026-10-31 with Geant4 11.4.3 and RadioactiveDecay6.1.2.

## Result

New supported-equilibrium presets use a conditioned initiating decay at local time zero. Energy deposits are accepted at their step endpoint only when `0 <= t - t0 < W`. The default window is 10 microseconds. Source exposure and cooling continue to use the independent macroscopic activity clock.

The radioactive-decay process owns the initiating root, pure electromagnetic nuclear de-excitations, and Po-212/Po-214 descendants. A descendant population explicitly present among sampled roots takes precedence: its ancestor block transports the recoil but does not decay that population again. Other nuclear boundaries stop decay after recoil transport. Alpha particles and heavy recoils retain full electromagnetic transport; there is no spatial culling.

Allowed descendants sample one exponential waiting time. The wrapper prevents Geant4's at-rest decay implementation from sampling a second wait. It neither changes shared particle lifetimes nor substitutes simplified decay channels. Late descendants and late tracks are rejected; deposits outside the window are excluded. The worker reports root/descendant/boundary/separately owned/late decay counts, late tracks, rejected deposit energy and steps, and maximum accepted decay/scoring times.

## Compatibility and controls

- Execution settings expose Automatic, Local decay block, and Legacy delayed response, with an editable coincidence window.
- Source protocol/signature version 4 includes the resolved timing policy, ownership policy, and window. Changed policies invalidate continuation/checkpoints.
- New equilibrium radioactive presets have revision 2. Historical revision 1 and snapshots lacking timing settings retain explicit legacy behavior.
- Cs-137, Mo-99, Sn-113, and Ce-144 remain in the labeled legacy lane. Explicit local timing for these roots is rejected until their delayed daughter inventories are modeled. The historical Ce-144 response includes its direct 133.5 keV line; this work does not restore the missing ground-state Pr-144 contribution.
- Metadata from the worker must confirm the requested policy, ownership, window, and local diagnostics before a result is accepted.

Legacy behavior is an approximation that can include delayed emissions outside the nominal window. It must not be interpreted as the new local-window calculation.

## Validation

`tests/DecayTimingRegression --native` passed:

| Fixture | Observation |
|---|---|
| K-40 conditioned roots | All 3,000 initiating decays at local time zero |
| Bi-214 to ground-state Po-214, 10 us | 475 / 11,996 accepted (3.960%); exponential expectation 4.152%, within six standard deviations |
| Bi-212 to ground-state Po-212, 100 ns | 1,605 / 7,671 accepted (20.923%); expectation 20.984% |
| Bi-214 plus independently sampled Po-214 | Ground-state Po-214 descendant decay suppressed, separately owned boundary counted |
| Am-241 inside the active crystal | Mean response 5,637.55 keV; recorded Np recoil lineages deposit 91.86–92.69 keV before their boundary |
| Photon flight with a 1e-16 s window | Detection excluded while all 2,000 emitted photons remain accounted for; explicit legacy comparison still detects photons |
| Catalog audit | 26 physical local-timing roots pass; four legacy calibration responses preserved |

The release-mode native `decay_window_test` checks zero, just below the upper bound, exactly at the upper bound, above it, negative time, nonfinite times, and invalid windows. Managed tests also verify timing/window acquisition locks and that profiling does not change source identity or saved detector settings.

Final validation passed:

- Native Release build and `dotnet build GammaSandbox.slnx`, with zero managed warnings/errors.
- Native `DecayTimingRegression`, `DecaySeriesRegression`, and `PhotonPresetRegression`.
- Native `DecayAcquisitionRegression`, `PhysicalAcquisitionRegression`, `ContinuousRenderingRegression`, and `EngineStartupRegression`.
- Native `PhysicsConfigurationRegression --skip-benchmarks`: protected pre-change photon histogram, all six electromagnetic constructors, process/cut overrides, and continuous restart behavior.
- Managed `SourceStateSyncRegression`, `ExpectedLinesRegression`, `ExperimentSetupTransactionalRegression`, and `DetectorLibraryRegression`, including the protected detector/configuration baseline.
- Release CTest window boundaries and the Stage 4 instrumented/reference comparison.

## Scope

This is a sampled decay response within a finite local window. Excluded descendants are not rescheduled into later events. It is not a full inventory timeline, a coupled-chain aging solver, random pileup electronics, or a validated intrinsic scintillator response with quenching. Transport energy preservation alone does not supply those models. Deposit timing uses step endpoints rather than splitting an individual step across the window edge.

Relevant implementation: `WindowedRadioactiveDecay`, `DecayWindow`, `DecayTiming`, `TimingDiagnostics`, and `DecayTimingRegression`.
