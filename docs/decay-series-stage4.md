# Stage 4 — Profiling and the full-transport performance reference

Implemented 2026-10-31. This stage adds opt-in native profiling and a reproducible benchmark harness. Full transport is retained. The proposed spatial alpha/ion culling is not enabled.

## Measurement method

`SimulationConfig.ProfileTransport` is an opt-in diagnostic flag sent to the worker. It does not enter source signatures, experiment snapshots, or saved detector settings. When disabled, no profiling clock reads occur. Enabled runs report per-worker generation, activity-weight calculation, and ion-lookup times, plus track counts, step counts, and tracking times by particle category. Workers merge counters at run completion; there are no shared counters updated on every step.

Tracking time covers a track's own transport/process work, including its radioactive decay when applicable. Subsequently tracked secondaries have their own categories. Generation contains the weight and ion-lookup subtotals; those nested times must not be added again. The electron category includes electrons from every ancestry, including alpha secondaries. It is not a measurement of beta emission alone. Profiling has overhead, so throughput is measured separately with profiling disabled.

The harness uses the resident worker, excludes a 1,000-history source warmup, and measures 100,000 histories per repetition. It uses fixed seeds 4321 onward, one and four threads, five repetitions, default 76.2 x 76.2 mm NaI, a bare point-disk source at 10 mm standoff in air, default Option 4 / 0.1 mm cuts, a 10 us local observation window, 4,096 channels over 4,000 keV, trajectories disabled, and a constant 1 keV resolution. It saves native/wall timing, raw spectrum hashes, source identity, root/photon counts, timing diagnostics, physics provenance, executable SHA-256, CPU identity, and relevant radioactive-data hashes.

The photon presets model a different source representation and are reported separately. Their speed is not a measured speedup of the radioactive source.

## Profile findings

Durations use each worker's steady wall clock, not a hardware CPU profiler. Category times sum across workers and can exceed run elapsed time in multithreaded runs; cost fractions below use one thread. The reference machine is an Intel Core i7-14700HX (20 cores / 28 logical processors).

Three single-thread profiles per radioactive preset:

| Cost | Thorium selected roots | Radium selected roots |
|---|---:|---:|
| Native elapsed, median | 16.261 s | 36.801 s |
| Electron tracking, representative run | 10.978 s | 24.642 s |
| Alpha tracking, representative run | 0 s / 0 tracks | 7.637 s / 34,854 tracks |
| Daughter-ion tracking, representative run | 1.573 s | 0.658 s |
| Photon tracking, representative run | 0.910 s | 0.540 s |
| Activity weights including clock inversion | 0.066 s | 0.041 s |
| Ion lookup | 0.011 s | 0.014 s |

Representative runs use seed 4321. Thorium records approximately 15.0 million electron steps; radium approximately 36.0 million electron and 7.56 million alpha steps. Native details and all repetitions are in [the profile artifact](performance/decay-series-profile-before.json).

The [data manifest](performance/decay-series-data-manifest.json) also records selected root/daughter radioactive and photon-evaporation file hashes and the ENSDF state-data hash. This is a benchmark data pin, not complete runtime distribution attestation.

## Uninstrumented throughput and equivalence

Five repetitions of 100,000 histories each, native elapsed seconds:

| Source representation | Threads | Median | Range |
|---|---:|---:|---:|
| Thorium selected radioactive roots | 1 | 15.7773 | 15.3975–15.9441 |
| Thorium selected radioactive roots | 4 | 4.2703 | 4.2096–4.3859 |
| Radium selected radioactive roots | 1 | 35.9659 | 35.0738–36.4286 |
| Radium selected radioactive roots | 4 | 10.3144 | 10.2527–11.2493 |
| Thorium independent photon lines | 1 | 2.8930 | 2.8826–2.9198 |
| Thorium independent photon lines | 4 | 0.8284 | 0.8265–0.8505 |
| Radium independent photon lines | 1 | 2.8721 | 2.8624–2.9902 |
| Radium independent photon lines | 4 | 0.8172 | 0.8139–0.8236 |

All 40 throughput-reference runs account for exactly 100,000 initiating roots or source photons. The six matching single-thread profiled/reference runs have identical raw spectrum SHA-256 hashes at the same source identity and seed. Instrumentation therefore preserves every raw histogram bin in these comparisons. Matched-seed median elapsed increases with profiling were 3.06% for thorium and 1.14% for radium; these observations include ordinary run-to-run timing variation. This is why the table uses profiling-disabled results.

The complete [throughput artifact](performance/decay-series-full-transport.json) includes all repetitions, wall timings, counts, hashes, and provenance. `tests/DecaySeriesBenchmark/Compare.ps1` verifies executable identity, raw-histogram equivalence, and initiating emission accounting and prints the timing summary. No candidate particle-culling algorithm is represented by these numbers.

At Stage 4 delivery the rebuilt worker's executable hash matched this benchmark reference (source protocol 4). Stage 5 changes the executable/protocol; its [compatibility artifact](performance/decay-series-stage5-compatibility.json) checks the earlier raw spectra against the new worker. The timing matrix above remains the historical Stage 4 measurement. The original validation list is in [the Stage 3 report](decay-series-stage3.md).

## Optimization decision

Repeated source-clock work contributes less than 0.5% of elapsed time; ion lookup contributes less than 0.1%. Caching either cannot account for a material end-to-end speedup on these sources. Additional cache/invalidation paths are not introduced on that evidence.

The three-root thorium source has no alpha tracks to cull. Radium has a measurable alpha cost, with additional alpha-related costs potentially included among electron secondaries. That observation does not prove those tracks have zero contribution for every supported geometry. The benchmark uses a bare source, and the application supports intrinsic placements and different windows/materials. A universal birth-volume alpha/ion kill would also remove recoil transport and is not justified.

No production cut, electromagnetic constructor, radioactive channel, particle multiplicity, or transport policy is changed for performance in this stage. A future alpha-only shortcut requires a narrowly defined eligible geometry, full-transport comparisons with adequate statistics, and an explicit error budget. The stage's permitted outcome—documenting that the proposed shortcut is not justified—is used here.

## Reproduce

From the repository root, rebuild the native worker and run:

```powershell
dotnet run --project tests/DecaySeriesBenchmark -- --profile --radioactive-only --threads 1 --repetitions 3 --output docs/performance/decay-series-profile-before.json
dotnet run --project tests/DecaySeriesBenchmark -- --output docs/performance/decay-series-full-transport.json
& tests/DecaySeriesBenchmark/Compare.ps1
```

Use the same Geant4/data installation and executable for paired comparisons. A raw spectrum hash can be compared exactly for the same source, seed, and single-thread scheduling. Different thread schedules should be assessed using appropriate statistical checks rather than an assumed random sequence.

The wall-minus-native interval includes service framing/deserialization and managed spectrum construction. These measurements exclude interactive chart rendering and enabled trajectory recording; neither is a basis for a speedup claim here. Existing continuous-rendering and startup regressions cover those application flows functionally.

## Limits

These are measurements on the recorded machine, not a universal two-second requirement. This stage claims neither 90% CPU savings nor 100% fidelity from deleting external alphas. Full particle transport remains the reference for both external and intrinsic source placements.
