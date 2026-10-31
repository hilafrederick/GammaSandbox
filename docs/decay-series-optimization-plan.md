# GammaSandbox Decay-Series Correctness and Performance Plan

Date: 2026-10-31  
Status: Stages 1–4 and the Stage 5 extended actinide gamma-response feature delivered. Coupled-chain evolution and intrinsic response remain separate source features.  
Scope: Th-232 and Ra-226/U-238 source semantics, equilibrium gamma spectra, acquisition normalization, decay timing, and measured transport optimization.

Implementation progress (2026-10-31): [stage 1](decay-series-stage1.md) delivers supported inventory evolution, selected-emitter radioactive presets, stable identity, legacy mixture preservation, and continuation provenance. [Stage 2](decay-series-stage2.md) delivers evaluated independent-photon presets and normalization. [Stage 3](decay-series-stage3.md) delivers conditioned initiating decays, sampled descendant delays, local scoring windows, and explicit ownership; four delayed-response catalog entries retain a labeled legacy policy. [Stage 4](decay-series-stage4.md) delivers opt-in profiling and a reproducible full-transport reference. [Stage 5](decay-series-stage5.md) adds extended main-branch Th-232/U-238 gamma-response inventories, state-sensitive protocol version 5, and before-transport decay-photon diagnostics. Coupled-chain evolution, intrinsic scintillator response, and full runtime data attestation are not implemented by this delivery.

## 1. Intended outcome

Make selecting a natural decay series produce the emissions promised by its source definition, with correct activity ratios and exposure bookkeeping. Improve simulation throughput after establishing a trustworthy reference.

Deliver two explicitly named source representations:

1. **Radioactive-decay gamma-emitter cocktail:** sample selected radioactive emitters by their activities and let Geant4 generate their decay emissions and transport. Preserve correlations within the modeled decay blocks.
2. **Independent photon-line preset:** sample one photon per history from a documented subset of equilibrium lines. Use this for fast response and efficiency studies where source beta particles and cascade summing are intentionally excluded.

Keep full transport as the reference. Add alpha transport shortcuts only for specific source/geometry combinations that have passed comparison with that reference.

Do not promise a fixed speedup, universal zero alpha contribution, complete natural-series physics, or an intrinsic scintillator background model from these changes alone.

## 2. Findings in the current implementation

The following findings came from inspecting this repository and running the existing application components.

| Finding | Relevant code | Consequence |
|---|---|---|
| `Th232_series` and `U238_series` already declare `sourceType: DiscreteLines` | `GammaSandbox/data/radionuclides.json` | Their intended representation differs from a pure parent-ion source. |
| Selecting a nuclide forces `RadioactiveDecay` | `GammaSandbox/ViewModels/MainViewModel.cs`, `SelectedNuclideIndex` | A series entry can be sent to the worker as a parent ion despite its declared source type. |
| The thorium cocktail currently uses Ac-228/Pb-212/Tl-208 activities of 20/30/15 kBq | `GammaSandbox/Models/SimulationModels.cs`, `NuclideCocktailPresetLibrary` | It is a useful mixture, but does not have secular-equilibrium ratios. |
| The uranium/radium cocktail currently contains Pb-214 and Bi-214 only | Same preset library | It omits the direct Ra-226 line and other chain contributions. |
| Source clocks independently deplete mixture components | `Models/AcquisitionClock.cs`, native `include/AcquisitionClock.hh` | Initially correct equilibrium ratios drift during acquisition. |
| Cocktail cooling uses each component's own half-life | `Models/SimulationModels.cs`, `SourceNuclideItem` | Cooling can destroy an equilibrium preset before acquisition starts. |
| The service unconditionally enables radioactive-source activity evolution | `Services/Geant4SimulationService.cs` | Changing preset activities alone cannot fix supported equilibrium. |
| Long-lived ground-state secondary nuclei are killed using a mean-lifetime comparison | Native `src/TrackingAction.cc` | This prevents full-chain recursion, but is not an exact coincidence-time gate. |
| Crystal scoring sums deposits without a time test | Native `src/SteppingAction.cc` | The stated coincidence window does not consistently govern recorded deposits. |
| Event time-origin helpers are defined but unused | Native `include/EventAction.hh` | An initiating-decay reference time still needs implementation. |
| Encapsulation is optional, thin Mylar mounts exist, and geometry accepts zero-thickness layers | `SimulationModels.cs`, native `DetectorConfig.hh` and `DetectorConstruction.cc` | Being outside the crystal does not establish that alpha transport is irrelevant. |
| The detector exposes a crystal logical volume | Native `include/DetectorConstruction.hh` | The proposed `GetCrystalPhysical()` call is not available. |

### 2.1 Review-session measurements

These are observations from the existing compiled native worker, not measurements of the proposed implementation. The native worker was not rebuilt during the review.

Configuration: four threads, seed 12345, 4,096 channels, 3,200 keV upper limit, native default detector/source geometry, no explicitly enabled encapsulation, and full existing transport.

| Source | Histories | Scored events | Deposits above 200 keV | Native run time | Process wall time |
|---|---:|---:|---:|---:|---:|
| Th-232 parent ion | 10,000 | 19 | 0 | 2.1525 s | 4.274 s |
| Ac-228/Pb-212/Tl-208, 100/100/35.94 kBq | 100,000 | 39,756 | 27,315 | 6.7131 s | 8.480 s |

The cocktail produced raw deposits within +/-3 keV of the following energies:

| Energy | Raw window counts |
|---|---:|
| 238.63 keV | 6,899 |
| 583.19 keV | 1,590 |
| 911.20 keV | 1,230 |
| 968.97 keV | 741 |
| 2,614.51 keV | 415 |

These counts are smoke-test evidence. They are not background-subtracted photopeak areas, measured photon yields, or certified efficiencies. Zero high-energy deposits in this parent sample is not a proof that every direct high-energy branch has exactly zero probability.

The managed solution build and the default runs of `ContinuousRenderingRegression`, `EngineStartupRegression`, `DecayAcquisitionRegression`, and `DetectorLibraryRegression` passed. Their optional `--native` paths were not run as part of those regression commands. The separate native measurements above were run directly.

## 3. Physics and modeling contract

### 3.1 Pure nuclides and existing inventories

A primary Th-232 ion is a valid model of a Th-232 decay. It does not instantiate the daughter inventory already present in an old sample. The source definition must describe that inventory or provide an explicit selected-emitter approximation.

Treat equilibrium as a declared assumption about sample history and retention. Do not infer it from a name containing uranium or thorium. Chemically separated material, radon loss, recent sealing, and ingrowth can change activities and spatial distributions. Closed-system equilibrium and partial-chain equilibrium are distinct cases. See the [IAEA discussion of uranium-series equilibrium](https://www-pub.iaea.org/MTCD/Publications/PDF/PUB_DOC_488_web.pdf).

### 3.2 Activity models

Separate transport emission mode from activity evolution:

| Activity model | Definition | Initial delivery |
|---|---|---|
| `independent_inventory` | Each independently specified inventory decays using its physical half-life. | Preserve existing behavior. |
| `supported_equilibrium` | Each selected emitter follows a declared parent-equivalent activity multiplied by an equilibrium ratio. | Implement for the initial series presets. |
| `coupled_chain` | Daughter production, radioactive loss, and optional retention/loss terms are evolved together. | Later extension; reject unsupported requests explicitly. |

For supported equilibrium:

```text
A_i(t) = r_i * A_parent(t)
R_roots(t) = sum over sampled roots i of A_i(t)
H(t0, dt) = integral from t0 to t0 + dt of R_roots(t) dt
```

For the initial long-lived parent presets, use either a constant parent approximation over the supported exposure range or parent exponential evolution. Prefer implementing the common-parent exponential directly because the existing inverse clock already supports that form. Record which convention was used.

Do not overwrite nuclide half-lives to implement this behavior. Store an effective activity-evolution law separately from the physical decay lifetime used by Geant4.

Cooling time uses the same supported-parent law. It must not independently deplete Tl-208 while leaving the supposed supporting inventory implicit.

### 3.3 Initial thorium source definitions

Provide a preset named **Th-232 equilibrium: selected gamma emitters**:

| Sampled root | Activity relative to parent-equivalent activity A0 | Main purpose |
|---|---:|---|
| Ac-228 | 1.0 | 338, 911, and 969 keV region |
| Pb-212 | 1.0 | 239 keV region |
| Tl-208 | b_alpha | 583 and 2,615 keV region |

The locally installed `RadioactiveDecay6.1.2/z83.a212` file specifies a Bi-212 ground-state alpha branching fraction of **0.3594** and beta fraction of **0.6406**. Pin the initial preset to `b_alpha = 0.3594`, record the dataset version and file hash, and use 100:100:35.94 kBq for the reference benchmark.

Tl-208 is populated through the **Bi-212 alpha branch**. Do not multiply the alpha and beta branching fractions. The [LNHB Bi-212 evaluation](https://www.lnhb.fr/nuclides/Bi-212_tables.pdf) reports a slightly different evaluated central value, approximately 0.3593. That difference should be handled through explicit data versioning, not mixed silently with the installed transport dataset.

The three-root source is a reduced gamma-emitter model. It omits Bi-212's own emissions and the rest of the inventory. Add a separately named extended model only after its additional decay blocks and correlations have been validated.

For this reduced model:

```text
R_roots = (2 + 0.3594) * A0
P(Ac-228) = 1 / 2.3594
P(Pb-212) = 1 / 2.3594
P(Tl-208) = 0.3594 / 2.3594
```

At A0 = 100 kBq, the modeled root-decay rate is 235.94 kBq. This is the rate of the selected simulation roots; it is not the sum of every nuclear decay in the complete thorium series.

### 3.4 Initial radium source definitions

Provide a preset named **Ra-226 equilibrium: selected lower-chain gamma emitters**:

| Sampled root | Activity relative to A0 | Main purpose |
|---|---:|---|
| Ra-226 | 1.0 | 186 keV region |
| Pb-214 | 1.0 | 295 and 352 keV regions |
| Bi-214 | 1.0 | 609, 1,120, 1,764, and 2,204 keV regions |

This assumes the selected lower-chain activities are supported and radon retention/history is consistent with that assumption. Do not label it as a complete U-238 spectrum. A fuller U-238 source needs upper-chain and other lower-chain contributions, with their histories specified.

Keep pure Ra-226 separately available. Its immediate decay response and an equilibrium lower-chain inventory are different source selections.

### 3.5 Independent photon-line presets

Add:

- **Th-232 equilibrium: 5 representative photon lines**: 238.63, 583.19, 911.20, 968.97, and 2,614.51 keV.
- **Ra-226 lower-chain equilibrium: 7 representative photon lines**: 186.21, 295.22, 351.93, 609.32, 1,120.29, 1,764.49, and 2,204.07 keV.

The radium list has seven lines when all the listed contributions are included. Do not call it a six-line preset.

For each line l:

```text
I_i,l = photons in line l per decay of emitter i
Y_l = sum_i(r_i * I_i,l)
P_l = Y_l / sum_selected_lines(Y_l)
R_photons(t) = A_parent(t) * sum_selected_lines(Y_l)
```

Apply the Tl-208 branching factor once. Per-Tl-208 decay yields and per-parent-equivalent yields must have separate metadata fields or clearly distinguished units.

Offer two normalization choices:

1. User specifies emitted photons per second. Line intensities define sampling probabilities only.
2. User specifies parent-equivalent activity. Derive the emission rate from selected absolute line yields.

Exactly one source photon is emitted per history in this mode. Source beta continua, source charged particles, and source cascade summing are excluded. Secondary electrons and positrons created by photon transport remain necessary.

## 4. Source architecture and schema

### 4.1 Explicit source identity

Introduce a source definition independent of the currently highlighted nuclide. Suggested conceptual fields:

```text
SourceDefinition
  SchemaVersion
  StablePresetId
  PresetRevision
  Representation             # radioactive_decay or independent_photon_lines
  ActivityModel              # independent_inventory or supported_equilibrium
  ParentEquivalentNuclideId  # optional, e.g. Th232
  ParentEquivalentActivityBq
  ParentActivityReferenceTime
  Components[]               # root identity, ratio or independent activity
  PhotonLines[]              # energy, absolute yield basis, provenance
  DecayBlockPolicy
  TimingPolicyVersion
  TransportPolicy
  NuclearDataProvenance
  ModelLimitations
```

Names are implementation suggestions; the semantics are required. Keep physical nuclide definitions reusable across source representations.

Use stable preset IDs instead of menu indices. Suggested initial IDs:

```text
th232_eq_gamma_roots
th232_eq_photon_lines_5
ra226_eq_lower_gamma_roots
ra226_eq_lower_photon_lines_7
```

Keep historical source identity in the spectrum metadata. The UI's current selection must not retroactively change an acquired spectrum's interpretation.

### 4.2 Managed/native protocol

Extend both sides together. Serialize an explicit activity model rather than deriving it from `evolve_activity`, a display label, or a missing half-life.

For supported equilibrium, transmit the parent activity law and each root ratio. Both managed and native clocks must integrate that same root-rate law. Native isotope selection, managed playback, live-time calculations, ROI normalization, and display text must consume the same resolved source definition.

Validate positive finite activity, valid root identities, nonnegative finite ratios, positive total rate, known models, compatible representation, and the declared decay-block policy. Reject incompatible input before acquisition starts. Do not silently fall back to a parent ion.

Include a source/timing/transport signature in resume metadata. Extend the existing checkpoint provenance mechanism rather than assuming the existing physics-only signature covers these new semantics.

### 4.3 Persistence and migration

- Preserve the original source definition and model revision with saved spectra.
- Route old `Th232_series` and `U238_series` selections through an explicit migration table.
- Use the historical mode when available to determine whether a saved selection represented photon lines or radioactive transport.
- If old data cannot establish intent, preserve it as a labeled legacy source and require choosing a current preset before a newly interpreted acquisition. Do not silently relabel old results as equilibrium-correct.
- Keep the existing 20/30/15 kBq thorium mixture reproducible as a legacy custom mixture when loading historical configurations. New equilibrium presets get new identities/revisions.
- Treat edited equilibrium ratios as a custom supported source with explicitly declared assumptions, or convert to an independent mixture through an explicit UI action.
- Preserve snapshot apply/cancel behavior, source locks during acquisition, and spectrum invalidation when source semantics change.

## 5. Decay timing and event ownership

### 5.1 Separate two clocks

The acquisition clock maps history count to integrated expected exposure. A Geant4 history models local emission and transport times. These clocks serve different purposes.

Do not use the sampled waiting time of a billion-year parent as the acquisition exposure. Each radioactive-response history is conditioned on the chosen initiating decay occurring. Set its local event time origin to that initiating decay, while leaving descendant delays relative to that origin physically meaningful.

Use process/ancestry information to identify the initiating decay. Do not identify it by the first arbitrary energy-depositing step. Verify the implementation against the installed Geant4 release.

### 5.2 Replace mean-lifetime gating with a declared timing policy

For the exact-window policy:

1. Establish local t0 at the initiating decay.
2. Preserve immediate decay products, nuclear de-excitation, conversion electrons, and atomic relaxation that belong to the modeled response.
3. Sample relevant descendant delays using the radioactive-decay process.
4. Accept scored deposits only within the declared interval relative to t0.
5. Avoid processing descendants that cannot contribute under the selected decay-block policy.
6. Count excluded delayed decays and rejected late deposits in diagnostics.

Use `[0, W)` consistently unless another interval is explicitly documented. Avoid subtracting nearly equal enormous absolute times; validate or implement a local-time rebasing strategy that preserves descendant delays.

`mean lifetime > W` is not equivalent to `sampled decay time > W`. Short-tail decays can occur within the window. As a concrete case, [Po-214's evaluated half-life is about 162 microseconds](https://www.lnhb.fr/nuclides/Po-214_tables.pdf), so a nonzero fraction of its decays occur within 10 microseconds.

### 5.3 Define which history owns each decay

Do not sample a daughter at its full equilibrium activity and also generate that same population in ancestor histories without correcting event ownership.

For the initial reduced gamma presets, define explicit root decay blocks. Their long-lived continuation is not recursively followed as a new independently timed inventory inside the same history. Preserve the root's immediate electromagnetic emissions. Quantify and document any excluded delayed contribution relevant to the selected observables.

Before adding closely correlated subchains, implement an ownership model that accounts for both in-window and out-of-window descendants. A complete timeline/cluster implementation must carry delayed emissions into their own events or otherwise account for them without duplication. Simply dropping all delayed emissions and then asserting complete-chain fidelity is unacceptable.

For example, Bi-212/Po-212 and Bi-214/Po-214 require explicit handling before an intrinsic full-chain model is claimed. The initial reduced gamma model does not claim that capability.

### 5.4 Protect existing delayed-isomer sources

Audit Cs-137/Ba-137m, Mo-99/Tc-99m, Sn-113/In-113m, and Ce-144/Pr-144 before changing the global timing default. Some current catalog labels promise daughter emissions that a strict 10-microsecond parent-decay event would exclude.

Resolve these sources through separately supported daughter inventories, appropriate coupled-chain models, or explicitly scoped legacy timing. Do not make a timing correction silently remove a previously promised calibration line. Preserve historical replay under its recorded timing version until the source has an explicit migration.

### 5.5 Pileup and pulse meaning

The initial delivery preserves coincidence within the modeled response blocks. It does not add random coincidences between independent histories, electronics shaping, dead time, or a sampled Poisson acquisition timeline.

Record that limitation. High source activity does not make an independent-history spectrum automatically include pileup. A complete electronics/pileup simulation is a separate feature, requiring arrival times, detected-pulse overlap, and acquisition-response logic.

## 6. Alpha and recoil transport optimization

### 6.1 Reference policy

Keep `full_transport` as the default and numerical reference. Do not globally disable alpha or ion physics. Do not kill all tracks whose particle type is `nucleus`.

An ion can be a source root, an excited nucleus, a radioactive daughter, or a recoil. Its small range alone does not establish that deleting the track preserves its emissions or detector energy deposition. Geant4 models radioactive decay and nuclear de-excitation explicitly; see its [radioactive-decay reference](https://geant4.web.cern.ch/documentation/pipelines/master/prm_html/PhysicsReferenceManual/hadronic/Radioactive/radDecay.html).

### 6.2 First optional optimization

If profiling shows alpha transport remains material after source correction, add `external_alpha_approximation` with these rules:

- Apply initially to **alpha particles only**; leave recoil and daughter-ion transport unchanged.
- Require a supported, static source/geometry configuration with validated isolation from sensitive detector regions.
- Evaluate eligibility using the actual source extent, material layers, thicknesses, detector transforms, and active/dead volumes.
- Disable the shortcut for missing geometry information, bare or thin-window configurations, sources on or inside sensitive surfaces, and custom configurations outside the validated envelope.
- Use full transport automatically when eligibility cannot be established, and report the effective policy and reason.
- Invalidate eligibility whenever source geometry, placement, materials, detector geometry, or relevant physics settings change.
- Disable the shortcut when the requested output includes physical alpha trajectories or energy deposition in omitted regions.

Do not use `outside crystal` as the sole eligibility test. An alpha born just outside an active volume is different from one behind a validated thick barrier. Birth volume may help classification but does not prove isolation.

Use material-specific range calculations and a conservative margin as screening evidence. [NIST ASTAR](https://physics.nist.gov/PhysRefData/Star/Text/ASTAR.html) supplies helium-ion stopping powers and ranges. Do not treat a CSDA range as a universal strict maximum or an all-observable proof.

### 6.3 Recoil optimization is a separate proposal

Only pursue recoil shortcuts if profiling justifies them. Define how the implementation preserves subsequent decay, prompt radiation, position, timing, and any scored energy. `fStopAndKill` removes a track's opportunity to produce future emissions. Setting a track at rest is also a physics approximation unless its omitted motion and interactions have been assessed.

Do not manually deposit killed recoil energy in an arbitrary volume to hide an energy deficit. Preserve full tracking inside active material and near relevant interfaces.

### 6.4 Diagnostics

Collect per-particle and per-region track/step totals, culled alpha count and kinetic energy, effective policy, eligibility reason, and time-policy exclusion counts. Aggregate per worker and merge at run completion rather than adding contended global counters to every step.

Avoid step-by-step console output in benchmark runs. Keep diagnostics configurable so their overhead can be measured.

## 7. Intrinsic radioactivity boundary

Preserve the architecture needed for future intrinsic sources, but do not present external-source culling as an intrinsic-background implementation.

A future intrinsic LaBr3 model needs at least:

- Source sampling throughout the active crystal or a specified contamination distribution.
- La-138 and the chosen Ac-227 daughter inventory, with declared activities and equilibrium assumptions.
- Decay-block/timeline handling for correlated descendants.
- Full internal alpha and recoil transport, including surface escape where relevant.
- Particle-dependent light response and quenching, followed by the detector's resolution/electronics model.

The current detector catalog explicitly excludes intrinsic backgrounds and nonproportionality. Raw deposited MeV cannot alone establish the measured alpha pulse-height spectrum. See the [LaBr3 ionization-density and quenching study](https://arxiv.org/abs/1903.01452).

Lu-176 in LYSO is a useful future intrinsic beta/gamma case; it should not be described as an alpha example.

## 8. ROI, emission yields, and efficiency

Use the resolved source definition to build expected lines. Never seed an equilibrium ROI merely from an unrelated selected parent entry.

Retain separate quantities:

| Quantity | Required meaning |
|---|---|
| Parent-equivalent activity | Activity basis for equilibrium ratios. |
| Modeled root activity | Sum of independently sampled root rates. |
| Root histories | Actual generated primary histories, by stable nuclide ID. |
| Emitted line photons | Photons emitted for a line under the model, measured or analytically estimated with provenance. |
| Scored histories | Histories with accepted detector energy deposits. |
| Histogram entries | Recorded in-range pulses; overflow must be reported separately. |
| Simulated exposure | Integrated source-clock duration represented by histories. |
| Net ROI counts | Peak-analysis result with its background/interference method and uncertainty. |

For an independent photon response, full-energy peak efficiency is the net full-energy count divided by emitted photons of that line, with uncertainty and background treatment defined.

For a radioactive cascade, an ROI ratio to emitted line photons can be affected by coincidence summing and interfering contributions. Label the uncorrected result as an apparent peak efficiency, or provide a validated summing correction. Do not compare it as an intrinsic detector-only FEPE with the independent-photon result without stating the difference.

Preserve both nominal evaluated emission yields and actually sampled emission diagnostics. Implement native photon-birth counting with a stable emitter/decay-block tag and energy matching rules. Do not count fluorescence or scattered photons as new source-line emissions. Handle unresolved line groups explicitly.

Propagate source mode, activity basis, yield provenance, timing policy, and transport policy to exports. Do not call integrated exposure dead-time-corrected live time until dead-time behavior is modeled.

## 9. Catalog and UI changes

### 9.1 Catalog audit

Audit all 32 current entries against actual worker emissions. The following grouping defines coverage, not a claim that every entry is already validated.

| Audit group | Current IDs |
|---|---|
| Series aliases | `Th232_series`, `U238_series` |
| Selected chain emitters and pure Ra | `Ac228`, `Pb212`, `Tl208`, `Pb214`, `Bi214`, `Ra226` |
| Parent/daughter or delayed-isomer semantics | `Cs137`, `Ce144`, `Mo99`, `Sn113` |
| Other direct/prompt response entries | `Co60`, `Na22`, `Na24`, `Am241`, `Au198`, `Ba133`, `Bi207`, `Cd109`, `Co57`, `Cs134`, `Eu152`, `Fe55`, `Ga66`, `I125`, `I131`, `Ir192`, `K40`, `Mn54`, `Yb169`, `In116m` |

For each entry record physical identity, representation, immediate and daughter emissions, timing assumptions, activity basis, nuclear-data provenance, supported modes, expected-line origin, and migration policy.

Keep pure nuclides available where useful. Move series aliases to source presets and retain their IDs for migration. Do not delete legitimate physical nuclides to fix a source-dispatch bug.

### 9.2 Menus and source setup

- Route the thorium-series menu to the supported-equilibrium gamma-root preset.
- Route the uranium/radium menu to the clearly named lower-chain radium preset; expose full U-238 separately when implemented.
- Add the two independent-photon presets to the line-preset selector.
- Keep independent mixtures available through the cocktail editor.
- Display representation, activity model, parent-equivalent activity, total modeled root rate or photon rate, included emitters, and source-model scope.
- Show a concise summing/pileup limitation where it affects interpretation.
- Resolve preset IDs through one application path shared by menus, dialogs, restored configurations, and tests.
- Lock these settings during acquisition and invalidate continuation when their meaning changes.

Use plain product labels. Protocol fields, internal class names, and implementation details belong in exported metadata and developer diagnostics.

## 10. Implementation sequence

### Phase 0: Capture a reproducible reference

1. Rebuild the existing native worker in Release and build the managed application.
2. Record commit, dirty state, executable hash, Geant4/data versions, CPU, thread count, source/geometry JSON, seed, and physics settings.
3. Save parent, corrected-ratio cocktail, and independent-photon reference configurations and outputs.
4. Record cold process wall time separately from warm resident-worker run time.
5. Add targeted emission and particle-step diagnostics without altering physics.

Exit condition: repeatable baselines and enough information to reproduce them. The review-session measurements in Section 2.1 are preliminary references only.

### Phase 1: Source identity and supported clocks

1. Add stable source preset IDs and explicit activity models.
2. Implement common-parent supported activity evolution in managed and native clocks.
3. Fix cooling, isotope selection, displayed rates, exposure inversion, and batch offsets to use that model.
4. Extend configuration validation, source signatures, snapshots, persistence, and worker protocol handling.
5. Remove implicit parent-ion fallback for series aliases.

Exit condition: equilibrium ratios remain stable over cooling and acquisition; independent mixtures retain their current depletion behavior; both clocks agree.

### Phase 2: Presets and normalization

1. Add the selected-emitter thorium and lower-chain radium presets.
2. Add the five-line and seven-line independent-photon presets.
3. Audit the selected energies and yields against the pinned dataset and evaluation references.
4. Wire menus and source setup through stable preset IDs.
5. Update expected lines, emission denominators, metadata, and export labels.
6. Preserve historical mixture behavior through explicit migration.

Exit condition: each selection invokes the intended representation, gives the correct activity/emission basis, and produces the expected major spectral regions.

### Phase 3: Timing and decay-block correctness

1. Define and implement event t0, local timing, scoring gates, and block boundaries.
2. Test sampled-delay behavior and nuclear de-excitation preservation.
3. Resolve correlated-descendant ownership and document excluded contributions for reduced models.
4. Audit all delayed-isomer/parent-daughter catalog entries before a global timing-policy change.
5. Version the timing policy and protect existing spectrum continuation/checkpoints.

Exit condition: the declared coincidence window matches accepted deposits, required emissions remain present, and each modeled decay population has one owner.

If a reduced preset is released before this phase is complete, its metadata and documentation must explicitly retain the existing approximate timing policy. It must not claim exact coincidence behavior.

### Phase 4: Profile and optimize measured costs

1. Profile corrected sources with full transport first.
2. Separate source-clock inversion, source sampling, radioactive decay, alpha steps, recoil steps, photon/electron transport, trajectory recording, IPC, and managed rendering costs.
3. Optimize the dominant measured path while preserving the source model.
4. If source-clock work dominates, cache invariant supported-equilibrium ratios and exploit their shared parent law; avoid repeated multi-component root finding for a constant-ratio source.
5. If repeated ion lookup is material, cache resolved ion definitions per worker with valid lifetimes across configuration changes.
6. If alpha transport remains material, implement the restricted alpha-only policy from Section 6.
7. Re-run equivalence and performance checks after each change.

The initial three-root thorium cocktail already eliminates most alpha-producing chain roots. Do not assume an additional alpha shortcut will dominate its runtime.

Exit condition: a reproducible throughput improvement with quantified physics agreement, or a documented finding that the proposed shortcut is not worthwhile.

### Phase 5: Extended source models

After the initial presets are validated, add fuller thorium inventories, upper-chain uranium contributions, disturbed-chain evolution, and intrinsic crystal sources as separately scoped features.

Delivered source feature: the extended main-branch thorium and uranium gamma-response presets described in [the Stage 5 report](decay-series-stage5.md), including their explicit omitted delayed/trace contributions. This does not mark disturbed-chain evolution or intrinsic scintillator-background modeling complete.

Exit condition for each new model: validated inventory evolution, emission accounting, event ownership, spatial distribution, and detector response appropriate to its claimed observables.

## 11. File-level work map

| File or area | Planned work |
|---|---|
| `GammaSandbox/Models/SimulationModels.cs` | Source/preset identities, activity-model fields, component semantics, line yields, metadata, and ROI normalization. Extract new source definitions into dedicated files if that keeps this large file manageable. |
| `GammaSandbox/Models/AcquisitionClock.cs` | Supported-parent integration/inversion, source equality, cooling and exposure semantics. |
| `GammaSandbox/data/radionuclides.json` | Catalog audit, source-scope cleanup, additional explicitly needed nuclides, evaluated yields/provenance. |
| `GammaSandbox/Services/RadionuclideLibraryService.cs` | Catalog validation and legacy identity handling. |
| `GammaSandbox/Services/Geant4SimulationService.cs` | Explicit activity/timing/transport payloads, protocol compatibility, metadata, resume validation. |
| `GammaSandbox/ViewModels/MainViewModel.cs` | Consistent source application, supported-activity display, expected lines, exposure planning, invalidation. |
| `GammaSandbox/ViewModels/MainViewModel.Transaction.cs` | Snapshot equality, apply/cancel, source-model changes. |
| `GammaSandbox/ViewModels/AcquisitionSettingsLock.cs` | Lock any new source/timing/transport settings during runs. |
| `GammaSandbox/MainWindow.axaml` and `.axaml.cs` | Stable preset routing and accurate menu labels. |
| Native `include/SimConfig.hh` | Versioned source schema, validation, source compatibility and effective policy. |
| Native `include/AcquisitionClock.hh` | Shared-parent law matching managed behavior. |
| Native `src/PrimaryGeneratorAction.cc` and header | Resolved root sampling, supported weights, optional measured caches. |
| Native `src/TrackingAction.cc` and header | Timing/block decisions; optional eligible alpha-only shortcut. |
| Native `src/SteppingAction.cc` | Time-gated scoring and optional diagnostics. |
| Native `src/EventAction.cc` and header | Event t0, lineage/block state, exclusion bookkeeping. |
| Native `src/ActionInitialization.cc` | Supply detector/source-policy dependencies to worker actions. |
| Native detector construction/header | Geometry eligibility inputs and invalidation; reuse existing logical-volume access. |
| Native `Run` and `RunAction` | Merge diagnostics, actual root/emission counts, overflow, source provenance. |
| Native checkpoint handling | Source/timing/transport compatibility alongside existing physics provenance. |
| Tests and benchmark fixtures | Focused model, protocol, emission, timing, spectrum, and performance coverage. |

Retain the existing electromagnetic constructors and production-cut defaults unless a separately measured and validated change is proposed. Production cuts are not a substitute for source-model correctness.

## 12. Verification and acceptance criteria

### 12.1 Deterministic model tests

- Verify exact preset ratios against the pinned data revision.
- Verify supported-component ratios after cooling, one hour of exposure, and multiple acquisition batches.
- Verify independent mixtures still deplete according to their individual half-lives.
- Compare managed/native exposure inversion and component weights at shared history coordinates.
- Verify 100 kBq parent-equivalent thorium gives 235.94 kBq of sampled roots for the initial three-root source.
- Verify independent-line probabilities sum to one while absolute yields remain separately available.
- Verify the Tl-208 branch factor is applied once.
- Verify serialization, restoration, migrations, snapshot cancellation, configuration locking, and source-signature comparison.
- Verify incompatible worker/schema/model combinations are rejected before simulation.

### 12.2 Native emission and timing tests

- Measure primary root fractions with fixed seeds and uncertainty-aware acceptance bounds.
- Count emitted line photons before detector transport and compare against the selected evaluated data, including known data-library differences.
- Use synthetic/dedicated timing fixtures with delays below, near, and above the observation window.
- Check late deposits are excluded, immediate nuclear/atomic emissions survive, and root time does not leak into macroscopic exposure.
- Verify parent/daughter population ownership and absence of duplicate sampling.
- Check single-thread checkpoint continuation under a matching signature and rejection under a changed source/timing/transport signature.

Do not require identical random sequences between full and culled transport: changing tracking changes random-number consumption. Use statistical equivalence across seed ensembles. Require exact continuation only where thread count and random-engine scheduling make that guarantee meaningful.

### 12.3 Detector-spectrum tests

Use separate fixtures for:

- Raw deposited-energy spectra, to isolate transport.
- Smeared NaI spectra, to validate realistic broad peaks and overlapping ROIs.
- A higher-resolution detector, to test line separation and fitted areas.
- Near and far external source geometries.
- Bare, thin-window, well-type, and validated thick-encapsulated sources.
- At least one source-inside-active-volume diagnostic fixture before enabling any spatial culling logic.

Check major peak regions, continuum bands, escape regions where relevant, total recorded events, overflow, and uncertainty in fitted areas. A NaI test must not demand that 911 and 969 keV always form a cleanly resolved doublet.

Nonzero counts in five ROIs are smoke tests only. Photon-yield validation belongs at emission level; spectral areas also depend on efficiency, summing, overlap, background estimation, and resolution.

### 12.4 Approximation acceptance

Before collecting comparison data, define an error budget for each observable. A reasonable initial proposal for a validated external gamma-use envelope is a maximum 1% relative change in major fitted peak areas and selected continuum integrals, together with a stated confidence interval on the difference.

This is a proposed tolerance, not an established result. Choose histories and seed counts so the comparison has enough power to detect the allowed bias. For low-count regions, use an appropriate absolute or Poisson-based criterion. A noisy test that cannot distinguish a much larger error must not pass the shortcut.

Require automatic full-transport fallback for every configuration outside the validated envelope. If the shortcut cannot meet the declared tolerance or gives negligible speedup, keep full transport and do not promote it.

### 12.5 Regression commands

Build native and managed components sequentially using the repository's supported environment:

```powershell
& .\GammaSandbox\native\g4_worker_nai\build.bat
dotnet build .\GammaSandbox.slnx
```

Run relevant regressions, inspecting each result:

```powershell
dotnet run --project .\tests\ContinuousRenderingRegression
dotnet run --project .\tests\EngineStartupRegression
dotnet run --project .\tests\DecayAcquisitionRegression
dotnet run --project .\tests\DetectorLibraryRegression
dotnet run --project .\tests\SourceStateSyncRegression
dotnet run --project .\tests\ExpectedLinesRegression
dotnet run --project .\tests\ExperimentSetupTransactionalRegression
dotnet run --project .\tests\PhysicalAcquisitionRegression
dotnet run --project .\tests\PhysicsConfigurationRegression
```

Run existing native variants where the test supports them, including the first three with `-- --native`, after confirming worker discovery resolves the rebuilt executable. Add a dedicated decay-series physics regression/benchmark executable rather than placing all statistical transport tests into UI-oriented regression suites.

Store fixtures with stable IDs and pinned nuclear-data provenance. Keep stochastic transport tests separate from fast deterministic checks.

## 13. Performance measurement

Use at least these cases:

| Case | Purpose |
|---|---|
| Pure Th-232 parent | Reproduce the original source-selection issue; not an equilibrium-spectrum baseline. |
| Supported thorium gamma roots, full transport | Corrected radioactive reference. |
| Supported radium lower-chain roots, full transport | Second chain and direct alpha-decay root coverage. |
| Five-line thorium photons | Fast independent-photon reference. |
| Seven-line radium photons | Second independent-photon reference. |
| Eligible full versus alpha-approximation pair | Measure the shortcut's effect within one identical source model. |
| Bare/thin-window/internal fixtures | Confirm full transport remains effective where required. |

Measure 100,000 histories for interactive-scale runs and a larger run for stable throughput estimates. Use one and four threads, at least five measured repetitions after warm-up, and multiple seeds for physics comparisons.

Report cold-start wall time, warm-worker run time, median and spread, histories per second, modeled exposure per wall second, and accepted counts per wall second. Also report particle steps and diagnostic overhead.

Keep detector geometry, source geometry, physics constructors/cuts, activity basis, channels, energy range, and trajectory settings fixed for each optimization pair. Changing from parent ions to a reduced cocktail is a source-model correction; changing from radioactive cocktails to independent photons is a different representation. Neither comparison alone measures the speedup of alpha culling.

Treat the original two-second requirement as an aspirational hardware-specific target. Establish a target after the rebuilt corrected-source baseline and profiling are available. Publish the measured result even if the useful improvement is modest.

## 14. Deliverables and completion gates

### Initial source-correctness delivery

- [x] Stable source identities and explicit activity models.
- [x] Supported-equilibrium managed/native clocks and cooling semantics.
- [x] Correctly named thorium and radium selected-emitter presets.
- [x] Five-line and seven-line independent-photon presets with absolute-yield provenance.
- [x] Menus, dialogs, exports, ROI expectations, and exposure denominators using the resolved source.
- [x] Versioned source migration and continuation compatibility.
- [x] Major emission/spectrum checks and existing regression suites passing.
- [x] Local or explicitly labeled legacy timing policy in result metadata.

### Timing-correctness delivery

- [x] Initiating-decay t0 and consistent scoring-window enforcement.
- [x] Defined decay-block ownership and measured late/boundary exclusions.
- [x] Delayed-isomer and parent/daughter catalog audit; four delayed-response entries explicitly retain legacy compatibility pending daughter-inventory models.
- [x] Statistical emission/timing tests and checkpoint compatibility passing.

### Optional performance delivery

- [x] Profile identifies electron transport as the largest measured category; source-clock and ion-lookup caches would address under 0.5% and 0.1% respectively.
- [x] Full-transport reference and paired instrumented/uninstrumented benchmark fixtures.
- [x] Throughput, instrumentation overhead, and the decision against a transport shortcut documented.
- [x] Internal, bare, and thin-window cases retain full transport.
- Alpha-only eligibility/fallback and approximation error-budget gates are not applicable: no approximate transport path is enabled.

Full-chain aging, radon redistribution/loss, intrinsic scintillator response, and random-pileup electronics remain separate deliverables with their own validation. Completion of the initial selected-emitter source fix does not imply those models are complete.

### Extended actinide source feature

- [x] Separately named extended thorium and uranium main-branch gamma-response presets.
- [x] Upper-chain Th-234/Pa-234m contributions, explicit Pa-234m floating-level identity, and supported cooling/exposure.
- [x] Before-transport gamma diagnostics, native root fractions/ownership checks, export/merge checks, and fixed-seed compatibility with the four earlier source representations.
- [x] Omitted delayed Po-214 alpha activity and trace populations stated explicitly; no complete intrinsic/total-activity claim.
- [ ] Coupled disturbed-chain evolution and radon redistribution/loss.
- [ ] Intrinsic scintillator source/response models with appropriate alpha quenching and response validation.

## 15. Data and reference policy

Pin the Geant4 executable/version, radioactive-decay library, photon-evaporation library, and relevant data-file hashes in reference results. Store evaluator/source citations with manual line presets. Distinguish discrepancies due to evaluation version from implementation defects.

Relevant primary references:

- [Geant4 radioactive-decay physics reference](https://geant4.web.cern.ch/documentation/pipelines/master/prm_html/PhysicsReferenceManual/hadronic/Radioactive/radDecay.html): decay modes, daughter de-excitation, and decay-time sampling.
- [LNHB Bi-212 evaluation](https://www.lnhb.fr/nuclides/Bi-212_tables.pdf): evaluated Bi-212 branch structure and emission data.
- [LNHB Tl-208 evaluation](https://www.lnhb.fr/nuclides/Tl-208_tables.pdf): photon data for a major thorium-chain emitter.
- [LNHB Po-214 evaluation](https://www.lnhb.fr/nuclides/Po-214_tables.pdf): a finite delayed-decay case relevant to coincidence gating.
- [IAEA environmental behavior of uranium](https://www-pub.iaea.org/MTCD/Publications/PDF/PUB_DOC_488_web.pdf): equilibrium, partial chains, and retention/history context.
- [NIST ASTAR](https://physics.nist.gov/PhysRefData/Star/Text/ASTAR.html): material-specific helium-ion stopping and range calculations.
- [LaBr3 ionization-density and quenching study](https://arxiv.org/abs/1903.01452): why transport energy alone does not define an intrinsic scintillation pulse-height model.

The concrete first implementation decision is to correct source semantics and supported activity evolution, preserve full transport, validate emitted photons and detector spectra, and optimize the measured remaining costs.
