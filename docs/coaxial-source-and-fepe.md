# Coaxial source contact and mixed-source FEPE

## Zero standoff

Coaxial detector inputs describe the active Ge base cylinder. The outer dead
layer extends beyond its radius and front face. The cryostat entrance window is
another 6.5 mm beyond the outer Ge face. Standoff is measured from the external
window surface, not from the internal germanium crystal.

Previously, the legacy schematic omitted the outer dead layer when positioning
the cryostat. Source placement included it and added a further 0.06 mm for an
assumed Mylar contact sheet. That sheet did not exist in the native geometry.
The source therefore appeared separated from the can, and its native anchor
was also 0.06 mm beyond the real window.

Both viewports now share physical coaxial assembly dimensions, including the
configured copper cup and native window-thickness minimum. The native source
anchor now agrees with the constructed window. A zero-standoff capsule's front
surface touches the can; its radioactive deposit remains inside the capsule at
the specified interface. The 3D exterior renders as one continuous translucent
surface: the front and side share a material tint and opacity, with a subtle
perimeter contour instead of a darker, mesh-edged window disk. The 2D frame
includes the long cryostat rather than centering only the short crystal.

## Co-60 plus Cs-137

The Cs-137 gamma line is near 661.657 keV. Co-60's 1173.228 keV gamma can produce
a single-escape response at approximately 662.228 keV (1173.228 minus 511 keV).
Both lie inside the normal HPGe Cs-137 integration ROI. Escape responses at
511/1022 keV below the original gamma are described in the
[EPA high-resolution gamma spectrometry guide](https://www.epa.gov/sites/default/files/2020-07/documents/guide_for_high_resolution_gamma_spectrometry_analyses_camera_ready.pdf).

The existing ROI analysis correctly declined to label this as an isolated
full-energy peak. The expected-emission table previously ignored that decision
and could quote a contaminated efficiency from the same counts. Both tables apply the isolation rule consistently for FEPE. With the subsequent
efficiency-reporting enhancement, a single identified gamma with potential
overlap instead receives a separately labelled **Apparent** efficiency and visible
status/comment. This ratio is not exported as an isolated FEPE. See
[efficiency reporting](efficiency-reporting.md) for the interpretation rules. This is a conservative check for possible
interference; it does not establish that an escape peak was resolved or detected
in a particular finite-history run. Hover over a blank FEPE cell to see the
specific interfering peak and energy. Ordinary isolated Co-60 peaks and Cs-137
measured separately remain reportable. Saving setup before acquiring a spectrum
does not produce a measured FEPE.

No interference subtraction or deconvolution is inferred from the ROI total.
Quantifying Cs-137 FEPE in this mixture requires an appropriate correction or
peak-separation method; a separate Cs-137 acquisition avoids this interference.

## Verification

The transactional regression reproduces the closed-end HPGe/foil/Co-60-plus-Cs-137
setup, checks save/clone behavior, consistent FEPE availability, explanatory
reasons, and physical contact dimensions, and renders disk/foil contact in 2D/3D.
The physical-acquisition and expected-lines suites cover isolated efficiencies
and reporting. The native foil geometry test checks the actual cryostat front,
capsule face, overlap checks and primary vertex planes for both coaxial modes,
with bare/foil sources and nominal/minimum-thickness windows.
