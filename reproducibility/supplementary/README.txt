Supplementary Catalog Snapshots | GammaSandbox 1.0.0-beta.1 (revision 377c6d9)

Scope
This subfolder provides version-pinned reference snapshots of the built-in
radionuclide, detector-preset, and electromagnetic physics libraries in
GammaSandbox 1.0.0-beta.1 (git commit 377c6d9; originally exported at 88870f3,
with radionuclides.json, docs/detector-presets.md, and docs/physics-settings.md
unchanged through 377c6d9). These catalogs document the software's preset
library and may evolve across future releases.

Files
- radionuclides.csv
  Export of all 127 entries from GammaSandbox/data/radionuclides.json:
    * 125 nuclides and isomers (entryKind = nuclide_or_isomer;
      sourceType = RadioactiveIon)
    * 2 equilibrium decay-series presets (entryKind = equilibrium_series_preset;
      sourceType = DiscreteLines; ids Th232_series and U238_series)
  Columns include stable id, name, entryKind, category, sourceType, z, a,
  isomerLevel, isomerEnergyKeV, halfLifeDisplay, halfLifeSeconds, isCascade,
  emissionSummary, defaultMaxEnergyKeV, targetLineCount, tags, and displayName.
  Note: targetLineCount is the number of expected-line markers configured for
  GUI display and ROI annotation; radioactive-decay transport uses Geant4's
  RadioactiveDecay6.1.2 and PhotonEvaporation6.1.2 datasets directly.

- detector-presets.md
  Version-pinned snapshot of docs/detector-presets.md describing the 20 built-in
  detector presets (dimensions in mm, resolution coefficients a, b, c in MeV,
  reference FWHM, material/host definitions, provenance, and modelling
  assumptions). Representative curves and unrecorded legacy calibration
  sources are flagged inline. (The 3 custom starter templates are not listed
  as built-in fixed presets.)

- physics-settings.md
  Version-pinned snapshot of docs/physics-settings.md documenting the six
  selectable Geant4 11.4.3 electromagnetic physics constructors, production
  range cuts, process toggles, provenance metadata, and internal verification
  fixtures. Local workstation filesystem paths have been removed while
  retaining all provenance and assumption notes.

Note on archived production runs
The 22 simulated spectra and ROI files in the parent folder (v4b/anc/) were
generated with the four presets nai-3x3.json, nai-well-3x3.json,
hpge-bulletized.json, and hpge-large-coaxial.json; see ../README.txt for
exact provenance and reanalysis instructions.
