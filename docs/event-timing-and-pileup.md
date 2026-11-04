# Event timing window and pile-up

## Implemented behavior

Timing controls are under **Physics → Advanced decay handling**, collapsed on first opening and remembering the user's expansion preference for the session. They no longer appear under Acquisition & MCA. **Automatic source policy** and **10 µs** remain the defaults. This is a simulation default, not a detector electronics specification. Existing `CoincidenceWindowMicroseconds` settings, native protocol fields, timing behavior and recorded provenance are retained.

The cutoff label follows the effective policy, including automatic changes caused by source or emission-mode selection: **Decay-event energy-deposition cutoff (µs)** for Local decay block, or **Daughter mean-lifetime cutoff (µs)** for Legacy delayed response. The expanded section shows the effective policy and its limitations. It explicitly distinguishes decay handling from shaping time, peaking time, charge collection and random inter-event pile-up. Invalid editors still block Save and reveal their containing section even while it is collapsed or another tab is selected.

Under **Local decay block**, a history begins with a conditioned initiating decay or photon emission at local time zero. Energy deposition is accepted at step endpoints in the half-open interval `[0, W)`. Correlated emissions in that event can contribute to the same scored energy. Later deposits are discarded, not recorded as separate pulses. Radioactive continuation follows defined ownership/inventory boundaries; a large window does not turn it into a full coupled-chain timeline. Macroscopic source exposure/cooling uses a separate activity clock.

Under **Legacy delayed response**, the window participates in a mean-lifetime ground-state cutoff. Delayed isomer emissions can be combined outside its nominal bounds. Automatic retains compatibility behavior for Cs-137, Ce-144, Mo-99, Sn-113 and applicable historical supported sources. The UI explains which policy actually applies; a universal local-time-gate interpretation would be incorrect for legacy data.

Independent photon-line histories sample one photon per history. Listing two energies does not make those photons a correlated radioactive cascade. Use the appropriate radioactive source model to study true cascade summing. Extremely small local windows can also reject photon transport/deposition after time of flight.

## Native verification, 2026-11-04

`dotnet run --project tests/DecayTimingRegression -- --native` checks real native transport, ownership, timestamp limits and evaluated exponential acceptance. In the same Bi-212 fixture (12,000 initiating histories, seed 24680, one worker), accepted ground-state Po-212 decays increased from **1,605/7,671 (20.923%) at 0.1 µs** to **6,940/7,671 (90.471%) at 1 µs**. Exponential expectations were 20.984% and 90.513%. This demonstrates a timing-dependent change without introducing an electronics model.

A radioactive Co-60 fixture (12,000 histories, seed 24680, 4 MeV MCA limit) produced **identical raw spectra at 10 and 1,000 µs**. The prompt cascade already fits within the smaller window. There were 51 counts in the 2490–2520 keV region around the approximately 2505.7 keV gamma-sum energy; this region count is not a background-subtracted peak area. The test also audits 44 physical roots, legacy calibration entries, a tiny photon time-of-flight gate, and recoil transport.

Sum-peak visibility depends on radioactive versus independent-photon mode, solid angle/source placement, both photons depositing energy in the active detector, detector resolution, statistics and an MCA energy-axis limit that includes the sum energy. Increasing an already sufficient window does not increase geometric acceptance or automatically create more prompt coincidences.

## Separate requirements for random pile-up

**Random inter-event pile-up is not implemented.** The current window never overlays otherwise independent source histories. The following are requirements for a future feature, not changes made here:

- Sample physical arrival times from the evolving source activity, with defined treatment of radioactive cascades and mixtures.
- Specify the electronics response: shaping/integration kernel, resolving time, trigger/threshold rules, pulse amplitude extraction, and optional pile-up rejection/dead time. An arrival-time coincidence alone does not define the measured amplitude.
- Merge independent-event contributions in deterministic time order, including across batch boundaries, and avoid double-counting within-event cascade sums.
- Checkpoint pending pulses, arrival-clock state and any electronics RNG state together with the committed spectrum. Stop/Resume, different batch partitions and intervening 3D work must reproduce a monolithic run at the same physical endpoint.
- Export electronics assumptions and versioned provenance. Verify low-rate limits, rate-dependent sum distributions, rejection/dead-time behavior and deterministic replay before claiming a realistic acquisition-electronics simulation.

The existing transport and timing policies remain unchanged until such a feature is explicitly designed and implemented.
