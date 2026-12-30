GammaSandbox | Numerical data for the spectrometry calculations

Scope
The archive contains 22 production runs, each with 1,000,000 histories.
All energies are in keV. The reference application version for the paper is
1.0.0-beta.1 at revision 377c6d9 (Windows x64, 16 threads, Geant4 11.4.3).
The archived CSVs were originally generated with 1.0.0-alpha.5 at revision
816e316 and were subsequently re-executed in full (all 22 runs, 16 threads,
Windows 11 x64) on 1.0.0-beta.1 (revision 377c6d9; managed code unchanged at
rerun checkout 36976c0 and native worker source unchanged since 5ec47e0).
Every generated file matched the archive byte-for-byte by SHA-256 (48/48
files: 22 spectra CSVs, 22 ROI CSVs, and 4 detector preset JSONs).
All files are simulated data. The event display in the paper illustrates a
separately recorded history.

Data
Each <run>.csv contains zero-based channels, bin centres and counts before
and after Gaussian sampling. Each <run>_roi.csv contains the seed, simulated
and scored histories, analysis energy, inclusive bounds of the left sideband,
peak and right sideband, net peak area and standard counting uncertainty.
The three rows in each cobalt ROI file include the sum region. An empty
sum region in an independent-photon spectrum has no efficiency assigned.
The four JSON files describe the selected detector presets. Program.cs gives
the transport inputs, including settings that override or select aspects
of a preset. The JSON files also include descriptive display fields.

    nai100, nai10, nai1   External NaI(Tl) at 100, 10 and 1 mm
    well                  NaI(Tl) well, 10 mm above the bottom
    ge100, ge10, ge1      External coaxial HPGe at 100, 10 and 1 mm
    _decay, _single       Co-60 decay and single-photon source, respectively
    water, air            Water and air in the Marinelli beaker
    silica15, silica20    SiO2 in the same beaker at 1.5 and 2.0 g/cm^3
    _mono                 Monoenergetic 661.66 keV controls for each fill

The matrix calculations without the _mono suffix use seven equally
weighted energies. The fourth point in each plotted series uses the
monoenergetic result. An eighth row in the analysis output retains the
seven-line estimate at that energy for comparison.

Reanalysis
From this directory, python analysis.py checks all net areas and counting
uncertainties against the individual channel counts. It prints the
efficiencies, ratios, common-window sensitivity calculation and reference
values for the source tests. Python 3 with the standard library suffices.
With NumPy and Matplotlib installed, python figures.py writes cobalt.pdf
and matrix.pdf in this directory. The cobalt plot sums four adjacent
channels and scales the decay spectrum by 1/(0.9985+0.9998). The
independent-photon calculation has one emitted photon per history.

Transport
Program.cs and Bench.csproj contain the calculation driver. They require
a separate local checkout of GammaSandbox, its compiled native worker,
the .NET 10 SDK, the Geant4 runtime and the data libraries in the paper.
The application and those dependencies are not bundled here.
In a separate working directory containing just the two driver files, build
the project with the GammaRoot property pointing to the checkout root.
For example, with GAMMA_ROOT set to that folder in PowerShell, use

    dotnet build Bench.csproj -c Release "-p:GammaRoot=$env:GAMMA_ROOT"

The worker must be discoverable by Geant4SimulationService. Run the built
driver from an empty directory so that it cannot replace the archived
results. With no arguments the driver runs every configuration. One or
more run names select individual runs. For example, the two spectra of
Fig. 1 use nai10_decay and nai10_single.

The files angular.txt and timing.txt are summary outputs from separate
verification tests. They are not event lists. The two angular bins and the
timing fractions can be checked from the counts in those files. The
acquisition-state and performance tests described in the article were
separate software benchmarks and are outside the scope of the driver.

Supplementary catalogs (supplementary/)
The supplementary/ subfolder contains version-pinned reference snapshots of the
GammaSandbox 1.0.0-beta.1 (377c6d9) preset library (originally exported at
88870f3; radionuclides.json, detector-presets.md, and physics-settings.md are
unchanged through 377c6d9 and may evolve across future releases): radionuclides.csv (all 127 entries from radionuclides.json, clearly
distinguishing the 125 nuclides/isomers from the 2 equilibrium series presets),
sanitized copies of detector-presets.md and physics-settings.md, and a local
README.txt describing each file.

Note on figures.py
figures.py writes cobalt.pdf and matrix.pdf (panels (b) and (c) of Fig. 4,
matching the Marinelli 2D schematic crop in figs/fig4a-marinelli-2d-alpha9.png).
