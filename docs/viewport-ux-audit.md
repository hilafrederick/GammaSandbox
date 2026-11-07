# Geometry and event-display UX audit

## Navigation decision

Retain the separate **3D Event Display & Geometry** and **2D Geometry Schematic** tabs, with shared toolbar styling and appearance settings. The schematic supports dimension inspection; the event display adds event selection, filtering, tracing, projection and camera navigation. A nested tab would add a navigation step to these established workflows. Existing F5 behavior also deliberately distinguishes spectrum and trajectory workspaces.

The 3D workspace now separates tracing, event navigation and camera actions. Projection stays directly accessible; axial and isometric presets live in a camera menu, alongside Reset view and Theme & colors. Event navigation and camera actions can wrap instead of competing for a single fixed-width strip. The setup preview uses the same toolbar resources and appearance control.

A unified workspace with a split mode remains a reasonable future option if simultaneous inspection becomes a frequent workflow. Implement it by hosting the existing renderer instances in a layout container, retaining camera state and shared configuration. Avoid introducing independent geometry or appearance copies for each pane. This change does not add a split view.

## Camera and interaction

- The camera uses an analytic orthonormal frame derived from yaw and elevation. Its up vector remains defined at both poles; Top and Bottom look exactly along Z.
- Orbiting can cross the poles continuously. Elevation wraps to keep angles bounded rather than stopping at approximately 85 degrees.
- Panning uses the renderer's right/up frame and the projected millimetres per pixel at the target plane. Geometry follows the pointer horizontally and vertically in both projections.
- Capture loss clears active gestures. A hidden particle legend no longer consumes preview input.

## Appearance and editing

- Shared application theme resources define toolbar surfaces, borders and foregrounds for Light and Dark application themes. Viewport palettes remain independently selectable.
- Presets are grouped into Dark Themes and Light Themes without changing stable preset enum values.
- Geometry, particle and canvas settings each have a compact tab. Every color has one swatch editor and one RGB field; particle widths share the supported 0.5–8 px range.
- Geometry color rows follow detector topology, housing, shielding layers and source container configuration. Coaxial copper structures remain editable even without an external copper liner.
- Color edits preview immediately. Apply commits; Cancel, Escape and window close restore the original color. Cancelling from a named preset also restores its identity.
- Invalid hex values and non-finite widths cannot enter renderer settings. Preset application refreshes all bindings with one aggregate notification instead of one notification per property.
- Replacing appearance settings unsubscribes the old settings object. Setup continues to clone settings for buffered editing and commit them with the configuration.
- The compact setup schematic suppresses status/legend overlays and navigation text. Its 3D counterpart suppresses event HUD text and particle legends.

## Physical geometry

`SourceDisplayDimensions` supplies shared millimetre dimensions to both renderers, following the native `DetectorConstruction.cc` clearance and layer rules. It covers vial walls, fill, in-well radius clearance, Marinelli clearances around the complete cryostat, and encapsulation layer stacks. Encapsulation envelopes expand when necessary to contain their layers, and begin at the configured standoff plane. Source tilt is applied about the container centre.

Bare emission disks use their physical radius and zero axial thickness, with a screen-space stroke for visibility. The native default radius and in-well emission constraints are preserved. Source corners and thin active layers no longer grow to arbitrary pixel dimensions. Decorative locator marks, emission rays, line weights and labels remain screen-space annotations. Shield liner thicknesses also use the physical scale.

The renderers still contain separate detector surface construction code. A longer-term improvement would be an immutable scene description shared with native configuration generation, with unit-labelled dimensions and volume identities. That would reduce the chance of future detector-model drift and make palette applicability derive directly from present volumes. It is a larger physics/display integration change than this UI refinement.

## Verification

- `dotnet build`: zero warnings and zero errors.
- Transactional setup regression, including added viewport checks: exact axial cameras, 1,442 camera sweep cases, two-axis pan displacement in both projection modes, hidden legend hit testing, contextual palettes, invalid appearance input, color rollback, compact preview configuration and physical source dimensions.
- Projection regression: 3,600 orbit angles, clipped segments and rendered track containment.
- Startup UI regression updated to verify the dedicated camera band and minimum-width containment rather than requiring the MCA and 3D canvases to have identical vertical origins.
- Live desktop inspection: 2D/3D toolbars, grouped presets, NaI color applicability, dark and Technical Manuscript viewport palettes, exact Top view, and both setup preview modes.

## True-scale micro navigation and light personas

The schematic zoom range is 0.04–5000× in both the main workspace and setup preview. Wheel deltas support fractional input; geometry remains anchored under the cursor across multiple wheel events before repaint. Native dimensions and foil geometry are unchanged. The former display-only foil enlargement is removed. Deep views show a physical metric grid, an adaptive µm/mm/m scale bar, and fixed-size foil labels/calipers. Room and shield hatching are clipped before generating hatch lines, bounding work by the viewport at high magnification.

The light theme labels now include Technical Manuscript (Drafting Light), Laboratory Cleanroom (Cool Ice), Academic Monograph (Warm Vellum), and Monochrome Print (High-Contrast), plus Technical Drafting (Blue Ink). Existing enum values and stored selection IDs remain stable. Warm paper uses charcoal annotation text; print mode normalizes every viewport brush and uses grayscale font antialiasing, including fixed material cues and orientation axes. Custom width edits preserve print rendering style.

The multi-layer source is displayed as Multi-Layer Composite Foil Disc Standard. Existing internal protocol identifiers remain compatible with saved physics configurations.
