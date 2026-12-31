# Phase 2 detector library

At the historical Phase 2 milestone, the library contained 20 built-in detector configurations and three custom starting points, grouped into six categories in Experiment Setup. The dedicated custom starters were subsequently removed in `fa40ea8`; the alpha.9 release contains 20 built-in presets and supports custom editing. [The generated catalog](detector-presets.md) lists every stable ID, material, full dimensions, coefficients, reference width, provenance and assumptions. Regenerate it with `dotnet run --project tests/DetectorLibraryRegression -- --catalog` when intentionally updating the catalog.

## Protected configurations and compatibility

`nai-3x3` and `hpge-bulletized` retain their original complete numeric configurations, native transport materials, constructors, scoring and response calculations. Their original names and list positions 0 and 3 remain. All 12 original list positions remain valid. New selection uses stable IDs rather than names or category-relative indices. The repository previously persisted window state, not a detector-selection file format.

Before implementation, `baseline/protected-{0,3}.json` captured the original preset, generated configuration and widths at 59.5, 122, 661.657, 1332.5 and 3000 keV. `raw-{0,3}.json` captured 4096-event, one-thread, seed-24680 monoenergetic 661.657-keV raw spectra using the installed Geant4 11.4.3 worker. Source hashes guard the original NaI/Ge material branches, complete solid/coaxial constructors, event/step scoring, complete `McaSpectrum` implementation and protected 2D drawing functions. The visual PNG references were generated from the original committed controls using the captured-equivalent protected configurations; the current 2D/3D PNGs match byte-for-byte.

The legacy NaI display name says 0.2 wt% Tl. Its authoritative native definition is Na 0.1526, I 0.8424, Tl 0.0050 **mass fractions**, density 3.67 g/cm³. This discrepancy is documented in added metadata; neither name nor material was changed. Ge remains the existing NIST `G4_Ge` path. Protected cache keys and density handling remain unchanged.

Selecting a preset restores its complete detector fields, including inactive well/bore values appearing in legacy IPC. Source placement and laboratory environment remain user settings. Both ordinary and trajectory requests use `DetectorPayload`; additional protocol fields are omitted for both protected detectors. Loading older full `SimulationConfig` JSON retains its explicit values without guessing a preset from a name. New Save/Load buttons use a version-1 envelope. Editing produces a custom identity and does not mutate a built-in. Detector snapshots exclude source inventories/clocks, which have separate spectrum metadata and can contain infinite half-lives.

Unprotected entries were intentionally integrated: LaBr3 now has the requested 50.8-mm length, a documented undoped transport host and representative 2.8% curve; BGO 2-inch now has a constrained 9.5% curve. Additional NaI curves and CeBr3's existing curve are retained. HPGe well now has explicit inactive Ge and no scintillator rear structures. Explicit old configurations continue to load their old dimensions, IDs and coefficients; loading them does not silently apply these revised presets.

## Transport compositions and density

New hosts use Geant4 integer atom counts, not fractional atom coefficients passed as mass fractions:

| ID | Atoms | Nominal density (g/cm³) | Approximation |
|---|---|---:|---|
| GS_CZT | Cd:Zn:Te = 9:1:10 | 5.78 | Cd0.9Zn0.1Te |
| GS_CdTe | Cd:Te = 1:1 | 5.85 | Stoichiometric CdTe |
| GS_LaBr3_Host | La:Br = 1:3 | 5.08 | Undoped host; no invented Ce fraction |
| G4_CERIUM_BROMIDE | Ce:Br = 1:3 | 5.10 | Existing stoichiometric CeBr3 registration |
| G4_BGO | Bi:Ge:O = 4:3:12 | 7.13 | Existing suitable NIST compound |
| GS_GAGG_Host | Gd:Al:Ga:O = 3:2:3:12 | 6.63 | Undoped host; no invented Ce fraction |
| GS_SrI2_Host | Sr:I = 1:2 | 4.55 | Undoped host; no invented Eu fraction |
| GS_CsI_Host | Cs:I = 1:1 | 4.51 | Undoped host; no invented Tl fraction |
| GS_PVT | C:H = 9:10 | 1.023 | PVT host, not proprietary EJ-200 or BC-408 |

Densities are the requested nominal starting assumptions; no spectrum-driven adjustments were made. New host and CeBr3 caches distinguish density values using hexadecimal double keys. Unprotected NIST-compound overrides create density variants. New HPGe configurations explicitly opt into density variants; protected and old configurations keep the original behavior. No new optical-property tables or optical-photon processes were introduced. Existing legacy LaBr3 material IDs remain accepted with their original native transport behavior for old full configurations.

Custom-material density, composition or alias edits and PMT-density edits start a fresh resident worker through the managed service. Continuing an existing acquisition's random stream across these edits is rejected. Direct native daemon clients must start a fresh process when custom definitions change; rejection occurs before geometry or RNG state is changed. Native PMT reinitialization uses immutable density variants, retaining the original 0.6 g/cm³ default material identity. `CustomMaterialsRegression` compares edited spectra/pulse histories with fresh workers and independently exercises native PMT reinitialization and custom-definition rejection.

## Geometry conventions

Local x is rectangular width, y is height, z is thickness; the entrance is +z and rear is -z. Rectangular dimensions are full dimensions, and the native solid is `G4Box`. Local-to-world transforms are shared with the cylindrical detector orientation. Bounds use a rectangular circumradius where an enclosing cylindrical source/environment bound is needed. Native axial source positioning uses thickness for boxes. Rectangular source placement and 2D dimension labels use those dimensions rather than a cylinder equivalent.

Independent semiconductor geometry uses a vacuum envelope, Al side shell/backplate and explicitly configured entrance window. A passive host mother contains the active sensitive daughter; its front, side and rear insets are independent. CZT/CdTe have representative 1-µm front/rear inactive **host-equivalent** contacts, a 0.1-mm Be window and a 0.5-mm Al package. These are assumptions, not a manufacturer's electrode drawing. No reflector, rear optical window or PMT is present.

The generic broad-energy cylinder uses radius sqrt(3800/π) = 34.779 mm derived from the BE3830 nominal active area and thickness 30 mm. Actual physical crystal dimensions are unknown: this preset deliberately treats that radius as the modeled outer radius, so its 0.7-mm side inactive layer reduces the modeled active area below 38 cm². It is not an exact BE3830 geometry. Its front inactive layer is 0.0003 mm, rear 0.7 mm, window 0.5 mm Be. These layers must be included when interpreting low-energy transmission; no 3-keV transmission claim is made.

The new large coaxial preset has 75-mm outer Ge diameter and full length. The established coaxial constructor takes active-base radius/length: 36.8 and 74.3 mm, with a 0.7-mm outer mantle/front layer. This constructor does not add a rear outer layer. It has a 5-mm-radius, 55-mm-deep rear bore, rounded tip, 0.3-mm inner layer and a 54-mm Cu pin that clears the rounded inactive tip. The 105-mm Cu cup, graphite window and vacuum gaps are explicit representative assumptions. Its displays use those conventions independently of the protected visual path. No relative efficiency is inferred from dimensions.

Well radius/depth describe the **clear sample cavity**, before the liner. The HPGe well has an 8-mm radius, 40-mm depth and 0.5-mm Al liner. A front well is distinct from a rear coaxial bore. The two NaI wells retain their existing clearances and response curves. Inserted sources have high solid-angle coverage; no exact 4π claim is made. New scintillators use representative MgO/Al/Pyrex passive structures. PMT mass is enabled for halide/oxide presets where specified, disabled for CsI/PVT and semiconductor presets. This effective passive mass is not a photodetector readout model.

## Empirical response

`FWHM(E) = a + b sqrt(E + c E²)`, with E and FWHM in MeV, a in MeV, b in sqrt(MeV), c in 1/MeV. Convert input keV to MeV and output MeV to keV explicitly. Sigma remains FWHM / 2.354820045. No existing spectrum algorithm was changed.

All new curves have a positive-width computational range of 1–3000 keV by default. This is **not** a claim of measured calibration validity throughout that interval. Values outside the reference energies are approximations/extrapolations. Invalid new/custom radicands or widths are rejected before simulation and flagged before re-broadening; extending the histogram past the declared range is flagged. The protected calculation retains its original clamp and numerical behavior.

LaBr3, SrI2, BGO, GAGG and CsI use a=c=0, b=p sqrt(0.662), where p is the fractional 662-keV target. The large coaxial curve fixes a=0.0004 MeV, c=0 and solves b for 1.9 keV at 1332 keV. CZT uses the proposed representative a=0.0003, b=0.015, c=0.02 (about 1.90%, not exactly 2.00%). CeBr3 retains a=0.0002, b=0.032, c=0.05 (about 4.03%). The broad-energy curve fixes c=0 and fits the two BE3830 specification limits; these limits are not measured calibration points. CdTe fixes a=c=0 and anchors b to a representative 1.5 keV at 122 keV based on a different Amptek device, not an exact 10×10×2-mm calibration. PVT uses a=c=0 and illustrative 20% **response broadening** at 662 keV, not conventional photopeak resolution.

Raw deposits remain separate from event-sampled Gaussian counts and analytical convolution. Re-broadening always starts from raw counts; no second broadening is applied to already broadened counts. Existing sampled Gaussian tails are clamped to the first/last histogram bins. Analytical convolution truncates its kernel at the histogram limits, renormalizes available weights, then uses the existing integer count allocation. Narrow (<0.25-channel sigma) contributions remain in their original bins. CSV numeric columns keep the existing behavior; added comments and JSON metadata record detector identity, geometry, assumptions and the applied response. Changing response coefficients updates the metadata alongside the spectrum.

## Primary references and provenance

- [Mirion BEGe data sheet](https://assets-mirion.mirion.com/prod-20220822/cms4_mirion/files/pdf/spec-sheets/bege-data-sheet.pdf): BE3830 active area 38 cm², thickness 30 mm, specification limits 0.72 keV at 122 and 1.90 keV at 1332. Only the response reference is manufacturer-based; geometry is generic.
- [Amptek X-123CdTe specification](https://www.amptek.com/internal-products/x-123-cdte-complete-x-ray-gamma-ray-spectrometer-with-cdte-detector): <1.5-keV FWHM reference at 122 keV for its cooled, packaged device. The present larger, 2-mm-thick crystal is representative and has no readout/temperature simulation.
- [Eljen PVT data](https://eljentechnology.com/products/plastic-scintillators/ej-200-ej-204-ej-208-ej-212): PVT base and 1.023-g/cm³ density support the host approximation; they do not support the illustrative broadening coefficient.
- [Luxium LaBr performance summary](https://luxiumsolutions.com/sites/default/files/2021-06/LaBr-Performance-Summary-2021.pdf): supports nominal LaBr3 and BGO densities. It is not the source of this library's empirical fits.

Every other new or integrated preset is representative, with inherited response coefficients explicitly identified where retained. No new preset claims benchmark-derived calibration. The protected presets' original benchmark/calibration citation is not recorded in the repository; authoritative legacy values are preserved without inventing an identity.

## Scope and limits

The model is Geant4 particle transport and active-volume energy deposition followed by empirical Gaussian broadening. It does not add fields/carrier transport, trapping, weighting potentials, coplanar-grid or pixel readout, asymmetric charge-loss tails, scintillator nonproportionality, optical collection, electronics gain, intrinsic radioactive background, new pileup/dead-time logic or anti-coincidence rejection. Natural La in a material does not generate LaBr3 intrinsic background. BGO remains an ordinary active crystal. PVT gamma response is Compton-dominated; photoelectric/full-energy events are not forced to zero.

See [verification and the subsequent HPGe contact pin fix](phase2-verification.md). Geometry and Gaussian-width checks do not establish quantitative efficiency, peak-to-Compton performance or complete detector-response accuracy.
