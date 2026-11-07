# Multi-Layer Composite Foil Disc Standard

Select **Source → Full Source Configuration → Sample Container & Volumetric Geometry**, choose **Point / Check Disk**, then **Multi-Layer Composite Foil Disc Standard**. Select the radionuclide or photon spectrum separately. For a monoenergetic comparison, use independent photons at 59.54 keV; radioactive Am-241 includes its decay emissions and is a different experiment.

This preset implements the supplied four-layer benchmark, rather than the older generic thin-window ring. It has no additional rim, epoxy plug, finite active volume, or unspecified metallic coating. The supplied Al cover is modeled explicitly; the Mylar layer uses the supplied bulk composition/density without inventing another aluminization thickness.

| Rear → front | Material | Thickness (µm) | Density (g/cm³) | Benchmark Z interval (mm) |
|---|---|---:|---:|---:|
| Platinum backing | G4_Pt | 25.4 | 21.45 | 54.4044–54.4298 |
| Kapton substrate | G4_KAPTON | 65.0 | 1.42 | 54.3394–54.4044 |
| Aluminum cover | G4_Al | 25.4 | 2.6989 | 54.3140–54.3394 |
| Aluminized Mylar window | G4_MYLAR | 254.0 | 1.38 | 54.0600–54.3140 |

All four material cylinders have radius **12.7 mm**. Total thickness is **0.3698 mm**. The deposit has radius **1.5 mm**, zero axial thickness, and lies exactly at the Kapton/Al interface. Vertices are sampled uniformly in disk area with `r = R√u`; Z is not randomized or displaced by an epsilon. Kapton's areal density is 9.23 mg/cm².

Geant4's standard Mylar density is 1.40 g/cm³. The worker builds density-specific materials from the standard compositions, preserving the benchmark values above, including Mylar at 1.38 g/cm³ and aluminum at 2.6989 g/cm³. See [Geant4 material database](https://geant4.web.cern.ch/documentation/dev/bfad_html/ForApplicationDevelopers/Appendix/materialNames.html) and [density-specific materials](https://geant4.web.cern.ch/documentation/pipelines/master/bfad_html/ForApplicationDevelopers/GettingStarted/materialDef.html).

## Placement

Standoff locates the detector-facing outer capsule surface. For an unrotated, untranslated detector/source:

`active Z = detector front-window Z + standoff + source ΔZ + 0.2794 mm`

The default 3×3 inch NaI detector front is at Z=39.4 mm. A **14.66 mm standoff** and zero source ΔZ reproduce the benchmark front Z=54.06 mm and active Z=54.3394 mm. The fixture [type-m-foil.json](../tests/fixtures/type-m-foil.json) records that setup. These absolute coordinates are not forced onto other detector configurations.

**Invert capsule** rotates the complete stack about its centre. Without other rotations, the inverted active plane is 0.0904 mm behind the capsule's detector-facing outer surface (Z=54.1504 mm for the same front position). Source tilt/azimuth, detector orientation, and translations apply to both material geometry and emission vertices.

## Display and configuration

Both viewports retain true physical layer thicknesses. The 2D schematic and compact setup preview support cursor-anchored zoom from 4% to 5000×, without exaggerating foil thickness. At deep zoom, viewport-space layer labels and calipers replace assembly annotations; a metric grid and scale bar adapt from metres to millimetres and micrometres. The active plane uses the source-active palette color. The monochrome print theme converts material cues and all annotations to grayscale.

The managed definition retains its existing internal name `TypeMFoilDisk` and stable preset ID `ez_type_m_foil_disk` for saved configuration compatibility. Its display name and subtitle are vendor-neutral. `EncapsulationConfig` exports `foil_layers` in rear-to-front order and `active_plane_from_front_mm`. The existing capsule model remains the path for other presets. The setup UI provides this dedicated fixed benchmark; it does not expose a general foil-stack editor.

The native parser rejects invalid foil dimensions, densities, or a deposit plane not coincident with an internal interface. Warm geometry identity includes encapsulation dimensions, inversion and foil strata. Material identities include densities. The desktop requires a `foilGeometryVersion` acknowledgment for composite runs and rejects results from older workers that do not confirm support. Recorded trajectory coordinates retain six decimal places in millimetres rather than rounding micron-scale interfaces to hundredths of a millimetre.

## Verification

- Managed build: `dotnet build`.
- UI/model and deep zoom: `dotnet run --project tests/ExperimentSetupTransactionalRegression/ExperimentSetupTransactionalRegression.csproj` (includes four light-palette renders, contrast/header checks, foil serialization and buffered transaction checks).
- Native build: `GammaSandbox/native/g4_worker_nai/build.bat`.
- Native CTest: `ctest --test-dir GammaSandbox/native/g4_worker_nai/build -C Release --output-on-failure`, with the Geant4 runtime environment loaded. The foil test checks physical cylinders, exact densities, overlaps, geometry invalidation and 80,000 vertices under inversion and combined rotations.
- End-to-end transport: `dotnet run --project tests/CompositeFoilRegression/CompositeFoilRegression.csproj`. Checks all three emission modes, inverted placement, and return to the legacy capsule model.

These checks verify geometry, sampling and integration. They do not establish agreement of detector efficiency or spectral response with an MCNP5/PHITS reference tally; no reference tally was supplied.
