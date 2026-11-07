# Efficiency interpretation and status

Both the ROI table and expected-emission table show **Efficiency ± σstat**,
**Eff. type**, and a right-hand **Status / comment** column. Hover over the value,
type or status for the normalization and full explanation. Headers and rows share
a horizontal scroller on smaller windows; the uncertainty note stays visible
outside that scroller.

| ROI interpretation | Type | Reported result |
| --- | --- | --- |
| One identified gamma, no known peak overlap | FEPE | Net ROI counts / photons emitted for that line |
| One identified gamma with possible escape, X-ray, annihilation or other emission overlap | Apparent | The same ratio, explicitly uncorrected for other ROI contributions |
| Multiple gamma lines in the ROI | Unavailable | Net area and CPS remain available; no individual efficiency denominator is assigned |
| Continuum/unidentified region, non-gamma expected line, or no emitted photons | Unavailable | Net area and CPS where measured; no efficiency |
| No acquired histories | Unavailable | Awaiting acquisition; requested histories do not create measured efficiency |

An apparent efficiency is a useful diagnostic ratio, not a corrected isolated
full-energy efficiency. For example, a Co-60/Cs-137 mixture can have a possible
Co-60 single-escape contribution inside the Cs-137 ROI. The app reports the
Cs-137-normalized ratio as Apparent and identifies the overlapping response in
the details. A predicted energy overlap does not establish a detected or
quantified interfering contribution.

The displayed uncertainty is the ROI net-count statistical uncertainty divided
by the photon denominator, expressed in percent. Unresolved interference,
coincidence summing and normalization uncertainties are not included. No peak
deconvolution, summing correction or interference subtraction is inferred.

Additional advisory notes are computed from the current ROI:

- **Summing possible:** the radioactive source library includes cascade/sum
  emissions. This is qualitative; it does not estimate a correction. FEPE means
  the integration region isolates one gamma peak, not that the result is a
  summing-corrected intrinsic detector efficiency.
- **Low statistics:** relative net-count statistical uncertainty exceeds 20%.
- **No positive net area:** the nonnegative displayed ratio is not evidence of
  a detected peak.
- **Manual bounds:** the user chose the integration limits; verify peak coverage
  and background regions.

Native per-nuclide history counters are authoritative, including explicit zeros.
Legacy results without those counters retain their exposure-based normalization
estimate. ROI recalculation/copy and expected-line live updates preserve the
interpretation and refresh all derived display fields.

## Reports

ROI and expected-line CSV files retain their original FEPE-only columns. These
remain empty for Apparent or Unavailable rows. Appended fields contain the
efficiency type, general efficiency and statistical uncertainty, separate apparent
efficiency values, status, full details, uncertainty note and normalization energy.
Labels and multiline explanations are CSV-quoted and numeric fields use invariant
decimal formatting. Spectrum JSON also includes the new labelled interpretation.

Run `dotnet run --project tests/ExperimentSetupTransactionalRegression -- --efficiency`
for focused checks, or omit the flag for the full transactional suite. Tests cover
the three interpretations, zero/acquired photon denominators, ROI copy, live
notifications, quality notes, quoted multiline CSV under a comma-decimal locale,
and rendered tables with aligned scrolling headers at wide/narrow sizes.
