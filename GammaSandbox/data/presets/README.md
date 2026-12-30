# Editing GammaSandbox's preset catalogs

GammaSandbox reads the catalogs from `data/presets` beside the executable. This is also their location in build, Windows publish, and installer output. Restart GammaSandbox after saving changes. Use [versioned setup templates](../examples/USER_MODELS.md) to share individual detectors, sources, environments, and experiments.

The Windows installer updates the shipped catalogs with each release. Before an upgrade or uninstall, it backs up customized catalogs, radionuclide data, and example models to a dated folder under `%ProgramData%\GammaSandbox\catalog-backups`. The first upgrade from an older installer backs up all existing shipped JSON data files because their original contents are unknown. The installer reports the backup location and preserves user templates, preferences, and additional user files. Review any backed-up catalog against the new release before restoring your changes. If you use the portable ZIP, keep a copy of your edited files before extracting a new release.

## Files and version

| File | Contents of `Data` |
| --- | --- |
| `detectors.json` | Ordered detector presets with topology, material, dimensions, geometry options, resolution coefficients, and provenance. |
| `environments.json` | `Presets`, `ShieldEnclosures`, and `Surroundings`, including the IDs used to select the engine's shield and room modes. |
| `containers.json` | Ordered source containers, with a geometry ID, matrix, and dimensions. |
| `encapsulations.json` | Ordered source encapsulation presets, including the bare source and the Type M foil disk. |
| `source_presets.json` | `Cocktails`, `PhotonLines`, `SpectrumBins`, and `EquilibriumPhotons`. Evaluated equilibrium photon entries appear after the other discrete-line presets. |

Each file has `"Schema": "gammasandbox.preset_catalog"`, `"SchemaVersion": 1`, and a `Catalog` value matching the filename without `.json`. Keep these fields and the existing `Data` structure. Property names are case-insensitive. Comments and trailing commas are permitted. Keep preset, mode, material, and nuclide IDs spelled as shown. IDs must be unique within their preset list. The two discrete photon lists share one ID namespace.

## Editing entries

1. Keep a copy of the shipped files. Start from a complete existing entry so nested settings and required properties are present.
2. Keep the shipped order and IDs if you use older setup templates that refer to presets by index. Append new entries to preserve those indices. Some mode and series IDs are required because the app and worker use them to select a geometry or decay policy.
3. Use JSON numbers with a decimal point. Preserve the exported precision of dimensions, resolution coefficients, and evaluated yields. The catalogs contain stored values. GammaSandbox computes display labels and summaries when needed.
4. Restart GammaSandbox and check **Worker Logs**. An invalid, missing, or unreadable file uses the complete C# defaults for that catalog. Other valid catalogs still load. The diagnostic shows the path and, where available, the preset and field.

## Units and references

- Lengths ending in `Mm` are in millimetres, room distances ending in `M` are in metres, angles are in degrees, and densities are in g/cm³. `WindowThicknessMm: -1` is the detector sentinel for using the casing thickness. Rectangular detectors use the solid topology with width, height, and thickness.
- Detector resolution uses `a + b × sqrt(max(0, E + c × E²))` with energy and resulting FWHM in MeV. The reference energy and validity bounds in the catalog are in keV.
- Geometry and material IDs are the app's supported values. Use built-in Geant4 IDs or supported GammaSandbox material IDs from the Materials tab. Preserve the shipped aliases in entries that use them. Detector crystals use the supported detector material IDs. User-defined materials can travel with a `.gsx.json` template.
- Cocktails use explicit component objects with `NuclideId` from `data/radionuclides.json` and positive `ActivityKBq`. Supported decay inventories include a parent nuclide, revision, parent half-life in seconds, and nuclear-data provenance. Preserve the series identities used for decay-block timing.
- Discrete photon energies and histogram bounds use keV. Intensities and bin weights are nonnegative and must have a positive total. Evaluated photon entries store the emitter, photons per emitter decay, activity ratio, uncertainty, and source provenance. GammaSandbox multiplies the yield by the activity ratio to derive the line intensity per parent decay.

## Development lookup

If the application has a sibling `data` directory, GammaSandbox reads catalogs there. When that directory is absent, it searches upward from the executable directory, then upward from the working directory, for the GammaSandbox source project and uses that project's `data/presets`. Once a directory is selected, each file either loads from there or uses its compiled defaults.

Regenerate the shipped catalogs from the C# definitions from the repository root with

```text
dotnet run --project tests/DetectorLibraryRegression -- --export-preset-catalogs GammaSandbox/data/presets
```

The exporter runs the detector expansion before serializing, so computed dimensions and resolution coefficients are written with their full stored precision.
