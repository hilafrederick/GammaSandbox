# Automatic ROI regression

Run from the repository root:

```powershell
dotnet run --project tests/AutoRoiRegression/AutoRoiRegression.csproj
```

Exercises the production HPGe response model, library seeding, empirical peak
search, acquisition recalculation, plot bands, and CSV. The background-width
control lives only in Acquisition & MCA settings; Save updates the analysis
without discarding acquired counts, and Cancel leaves the width unchanged.
No native Geant4 run is needed: known isolated peak counts are deposited using
the native engine's binning convention, then sampled with the production response.

Coverage includes Am-241, Cs-137, and both Co-60 peaks at 2,048–32,768 channels,
low/high counts, two response seeds, known continua, and combined sources. It also
checks the default NaI/Co-60 peak separation and areas, the original 2,048-channel
default, exact background propagation for symmetric and truncated regions, a sloping
continuum, one-sided spectrum-edge estimates, and unavailable background regions.

The coarse Cs-137 case must recover the 10,000 injected counts within 0.1%; the
previous seeded ROI reported only 8,456.5 counts for seed 42. Narrow responses
(at most 2% FWHM/energy) get a modest three-FWHM span plus a channel margin.
Undersampled peaks (at most three channels FWHM) also receive a minimum
seven-channel span. These windows remain fixed during count updates.
Broad, well-sampled peaks retain the original sizing and valley selection,
including the NaI Co-60 doublet. Counts from neighboring broad peaks must not produce
negative net areas as they did with blanket four-FWHM integration windows.

Visual checks are written to the test output directory as `hpge-auto-roi.png`
and `roi-controls.png`.

Presentation checks also exercise grouped expected regions versus detected peaks,
rejection of a significant but monotonic low-energy continuum, per-line library
reporting, live reclassification, preservation of manual ROIs, and CSV detection
state. Table columns use consistent fixed widths, with names and descriptions
wrapping to expand the row height. Lin/Log transitions must invoke Fit in both
stopped and continuous acquisition while normal continuous updates retain the
manual Y-axis limit. The existing experiment-setup regression also renders both
tables in an offscreen visual root and checks horizontal scrolling.
