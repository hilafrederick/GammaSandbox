# Detector preset catalog

Generated from the built-in definitions. Full dimensions are mm; resolution coefficients use MeV. New response curves are representative approximations except the constrained manufacturer-specification fit described below.

## HPGe Detectors

| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |
|---|---|---|---|---|---|
| `hpge-bulletized` | G4_Ge / 5.323 | Ø59 × 46.6 mm; coaxial | 0.000579606, 0.00077485, 0.814114194 | 1.362 keV at 662 keV | legacy authoritative; original benchmark citation not recorded |
| `hpge-well` | G4_Ge / 5.323 | Ø65 × 70 mm; well_type | 0.000579606, 0.00077485, 0.814114194 | 1.362 keV at 662 keV | representative |
| `hpge-large-coaxial` | G4_Ge / 5.323 | Ø75 × 75 mm (outer Ge); coaxial | 0.0004, 0.001299688112, 0 | 1.900 keV at 1332 keV | representative |
| `hpge-broad-energy` | G4_Ge / 5.323 | Ø69.558 × 30 mm; solid_cylinder | 0.000207901602, 0.001466133448, 0 | 0.720 keV at 122 keV | manufacturer-based response; representative geometry |

- **hpge-bulletized** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Protected bulletized active crystal, rounded rear bore, dead layers, copper contact/cup, vacuum and graphite cryostat. Dimensions describe the existing active-cylinder convention.
- **hpge-well** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Representative HPGe well: 8 mm clear cavity radius, 40 mm clear depth, 0.5 mm Al liner; 0.7 mm side/rear and 0.0003 mm front inactive Ge. High solid angle for an inserted source; no exact 4π claim.
- **hpge-large-coaxial** — Representative constrained curve: a=0.4 keV, c=0, b chosen for 1.9 keV at 1332 keV; no efficiency specification. Supported range: 1–3000 keV. Representative 75 mm outer Ge diameter/length; legacy coaxial inputs are 36.8 mm active-base radius and 74.3 mm active-base length plus 0.7 mm mantle/front dead layer (no rear outer layer in this convention). 5 mm rear bore radius, 55 mm depth, 0.3 mm inner dead layer, 54 mm Cu pin, 105 mm Cu cup, vacuum, 0.9 mm graphite window. No relative-efficiency claim.
- **hpge-broad-energy** — Constrained c=0 fit to BE3830 specification limits: 0.72 keV at 122, 1.90 keV at 1332; specifications are not calibration measurements. Supported range: 1–3000 keV. Mirion BE3830 response reference only. Modeled outer radius derived from 38 cm² active area; physical dimensions unknown, inactive side layer reduces modeled active area. Generic cylinder with 0.5 mm Be window, 0.0003 mm front contact, 0.7 mm side/rear inactive Ge; no field/charge collection model.

## Advanced Halide and Oxide Scintillators

| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |
|---|---|---|---|---|---|
| `labr3-2x2` | GS_LaBr3_Host / 5.08 | Ø50.8 × 50.8 mm; solid_cylinder | 0, 0.02278174708, 0 | 18.536 keV at 662 keV | representative |
| `bgo-2x2` | G4_BGO / 7.13 | Ø50.8 × 50.8 mm; solid_cylinder | 0, 0.07729521331, 0 | 62.890 keV at 662 keV | representative |
| `cebr3-2x2` | G4_CERIUM_BROMIDE / 5.1 | Ø50.8 × 50.8 mm; solid_cylinder | 0.0002, 0.032, 0.05 | 26.664 keV at 662 keV | representative |
| `sri2-1p5x1p5` | GS_SrI2_Host / 4.55 | Ø38.1 × 38.1 mm; solid_cylinder | 0, 0.02440901473, 0 | 19.860 keV at 662 keV | representative |
| `bgo-3x3` | G4_BGO / 7.13 | Ø76.2 × 76.2 mm; solid_cylinder | 0, 0.07729521331, 0 | 62.890 keV at 662 keV | representative |
| `gagg-2x2` | GS_GAGG_Host / 6.63 | Ø50.8 × 50.8 mm; solid_cylinder | 0, 0.04230895886, 0 | 34.424 keV at 662 keV | representative |

- **labr3-2x2** — Representative constrained a=c=0 approximation to 2.8% at 662 keV; single reference point, not a multi-energy calibration. Supported range: 1–3000 keV. Representative 2-inch cylinder, 0.8 mm Al can/window, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window, 20 mm effective PMT mass at 0.6 g/cm³. LaBr3 undoped host; Ce concentration unspecified, intrinsic backgrounds excluded.
- **bgo-2x2** — Representative constrained a=c=0 approximation to 9.5% at 662 keV; single reference point, not a multi-energy calibration. Supported range: 1–3000 keV. Existing geometry retained; energy deposition plus empirical Gaussian response. Passive interfaces only.
- **cebr3-2x2** — Representative existing a=0.0002, b=0.032, c=0.05; 4.03% at 662 keV. Supported range: 1–3000 keV. Existing geometry retained; energy deposition plus empirical Gaussian response. Passive interfaces only.
- **sri2-1p5x1p5** — Representative constrained a=c=0 approximation to 3% at 662 keV; single reference point, not a multi-energy calibration. Supported range: 1–3000 keV. Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded.
- **bgo-3x3** — Representative constrained a=c=0 approximation to 9.5% at 662 keV; single reference point, not a multi-energy calibration. Supported range: 1–3000 keV. Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded.
- **gagg-2x2** — Representative constrained a=c=0 approximation to 5.2% at 662 keV; single reference point, not a multi-energy calibration. Supported range: 1–3000 keV. Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded.

## Standard NaI / CsI Scintillators

| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |
|---|---|---|---|---|---|
| `nai-3x3` | G4_SODIUM_IODIDE / 3.67 | Ø76.2 × 76.2 mm; solid_cylinder | 0, 0.05599, 0.289452 | 49.729 keV at 662 keV | legacy authoritative; original benchmark citation not recorded |
| `nai-2x2` | G4_SODIUM_IODIDE / 3.67 | Ø50.8 × 50.8 mm; solid_cylinder | 0, 0.05599, 0.289452 | 49.729 keV at 662 keV | representative |
| `nai-well-3x3` | G4_SODIUM_IODIDE / 3.67 | Ø76.2 × 76.2 mm; well_type | 0, 0.05599, 0.289452 | 49.729 keV at 662 keV | representative |
| `nai-well-2x2` | G4_SODIUM_IODIDE / 3.67 | Ø50.8 × 50.8 mm; well_type | 0, 0.05599, 0.289452 | 49.729 keV at 662 keV | representative |
| `csi-2x2` | GS_CsI_Host / 4.51 | Ø50.8 × 50.8 mm; solid_cylinder | 0, 0.06102253682, 0 | 49.650 keV at 662 keV | representative |

- **nai-3x3** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Protected implementation: Tl 0.005 mass fraction (native definition); legacy name retained for compatibility. MgO reflector, Al can, Pyrex rear window and effective PMT mass.
- **nai-2x2** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Existing NaI geometry and empirical curve retained (about 7.5% at 662 keV). Native Tl mass fraction is 0.005, despite legacy display names. MgO 0.5 mm, Al can/window 0.8 mm, rear Pyrex 3 mm, effective PMT mass 20 mm at 0.6 g/cm³. Wells specify clear cavity dimensions before a 0.5 mm Al liner.
- **nai-well-3x3** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Existing NaI geometry and empirical curve retained (about 7.5% at 662 keV). Native Tl mass fraction is 0.005, despite legacy display names. MgO 0.5 mm, Al can/window 0.8 mm, rear Pyrex 3 mm, effective PMT mass 20 mm at 0.6 g/cm³. Wells specify clear cavity dimensions before a 0.5 mm Al liner.
- **nai-well-2x2** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Existing NaI geometry and empirical curve retained (about 7.5% at 662 keV). Native Tl mass fraction is 0.005, despite legacy display names. MgO 0.5 mm, Al can/window 0.8 mm, rear Pyrex 3 mm, effective PMT mass 20 mm at 0.6 g/cm³. Wells specify clear cavity dimensions before a 0.5 mm Al liner.
- **csi-2x2** — Representative constrained a=c=0 approximation to 7.5% at 662 keV; single reference point, not a multi-energy calibration. Supported range: 1–3000 keV. Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded.

## Room-Temperature Semiconductors

| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |
|---|---|---|---|---|---|
| `czt-15` | GS_CZT / 5.78 | 15 × 15 × 10 mm; solid_cylinder | 0.0003, 0.015, 0.02 | 12.585 keV at 662 keV | representative |
| `czt-20` | GS_CZT / 5.78 | 20 × 20 × 15 mm; solid_cylinder | 0.0003, 0.015, 0.02 | 12.585 keV at 662 keV | representative |
| `cdte-planar` | GS_CdTe / 5.85 | 10 × 10 × 2 mm; solid_cylinder | 0, 0.004294487507, 0 | 1.500 keV at 122 keV | representative |

- **czt-15** — Representative proposed a=0.0003, b=0.015, c=0.02: 1.90% at 662 keV. Supported range: 1–3000 keV. Representative Al box, 0.1 mm Be window, 1 µm front/rear inactive semiconductor contact-equivalent layers, no optical window/PMT. Local x=width, y=height, z=thickness; front=+z. No electrodes, charge transport, trapping, pixel or coplanar-grid electronics simulated.
- **czt-20** — Representative proposed a=0.0003, b=0.015, c=0.02: 1.90% at 662 keV. Supported range: 1–3000 keV. Representative Al box, 0.1 mm Be window, 1 µm front/rear inactive semiconductor contact-equivalent layers, no optical window/PMT. Local x=width, y=height, z=thickness; front=+z. No electrodes, charge transport, trapping, pixel or coplanar-grid electronics simulated.
- **cdte-planar** — Representative a=c=0 approximation anchored to Amptek <1.5 keV at 122 keV specification for a different device; not a calibration of this 10×10×2 mm package. Supported range: 1–3000 keV. Representative Al box, 0.1 mm Be window, 1 µm front/rear inactive semiconductor contact-equivalent layers, no optical window/PMT. Local x=width, y=height, z=thickness; front=+z. No electrodes, charge transport, trapping, pixel or coplanar-grid electronics simulated.

## Plastic Scintillators

| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |
|---|---|---|---|---|---|
| `pvt-3x3` | GS_PVT / 1.023 | Ø76.2 × 76.2 mm; solid_cylinder | 0, 0.1627267649, 0 | 132.400 keV at 662 keV | representative |
| `pvt-5x5` | GS_PVT / 1.023 | Ø127 × 127 mm; solid_cylinder | 0, 0.1627267649, 0 | 132.400 keV at 662 keV | representative |

- **pvt-3x3** — Representative response broadening at 662 keV: 20%, a=c=0. Illustrative constrained model, not a measured photopeak resolution. Supported range: 1–3000 keV. Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded. Compton-dominated gamma response, weak full-energy absorption. C9H10 host only, not a proprietary EJ-200/BC-408 formulation.
- **pvt-5x5** — Representative response broadening at 662 keV: 20%, a=c=0. Illustrative constrained model, not a measured photopeak resolution. Supported range: 1–3000 keV. Representative Al encapsulation, 0.5 mm MgO reflector, 3 mm passive Pyrex rear window. Effective PMT mass only where enabled. Doped labels use undoped transport hosts when concentration is unspecified. Intrinsic backgrounds, optical collection and nonproportionality excluded. Compton-dominated gamma response, weak full-energy absorption. C9H10 host only, not a proprietary EJ-200/BC-408 formulation.

## Custom Detectors

| Stable ID | Material / density (g/cm³) | Dimensions / topology | a, b, c | Reference FWHM | Provenance |
|---|---|---|---|---|---|
| `custom-cylinder` | G4_SODIUM_IODIDE / 3.67 | Ø76.2 × 76.2 mm; solid_cylinder | 0, 0.05599, 0.289452 | 49.729 keV at 662 keV | representative |
| `custom-well` | G4_SODIUM_IODIDE / 3.67 | Ø76.2 × 76.2 mm; well_type | 0, 0.05599, 0.289452 | 49.729 keV at 662 keV | representative |
| `custom-coaxial` | G4_Ge / 5.323 | Ø59 × 46.6 mm; coaxial | 0.000579606, 0.00077485, 0.814114194 | 1.362 keV at 662 keV | representative |

- **custom-cylinder** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Existing geometry retained; energy deposition plus empirical Gaussian response. Passive interfaces only.
- **custom-well** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Existing geometry retained; energy deposition plus empirical Gaussian response. Passive interfaces only.
- **custom-coaxial** — Existing empirical coefficients; calibration source not recorded. Supported range: 1–3000 keV. Existing geometry retained; energy deposition plus empirical Gaussian response. Passive interfaces only.

