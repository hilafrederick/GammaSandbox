# Geometry and event-display UX audit

## Navigation decision

Retain the separate **3D Event Display & Geometry** and **2D Geometry Schematic** tabs, with shared toolbar styling and appearance settings. The schematic supports dimension inspection; the event display adds event selection, filtering, tracing, projection and camera navigation. A nested tab would add a navigation step to these established workflows. Existing F5 behavior also deliberately distinguishes spectrum and trajectory workspaces.

The 3D workspace separates tracing, event navigation and camera actions. Projection stays directly accessible. Axial and isometric presets live in a camera menu alongside Reset view and Theme & colors. Open Theme & colors to change the native geometry style (Lit, Scientific, Wireframe), or use View → 3D → Geometry style. To switch the 3D renderer backend to Compatibility (Classic 3D), use View → Appearance → Renderer preferences… and restart.

Experiment Setup groups preview mode, reset and appearance on the first row, with Vector schematic, Compare mesh and Plane on a second row in 2D. Its Appearance pop-out exposes the geometry style in 3D. Setup and the main viewport keep their style choices independently. In the schematic, Parts shows the section name on its own line so the full label fits beside Deselect and Legend.

Counting Room on Table models a tabletop and the room boundaries in Geant4. Table Height sets the distance from the floor to the top surface. The bench legs in Classic are illustrative. To include a particular support in the transport geometry, model its shape, material and placement as a custom environment object.

A unified workspace with a split mode remains a reasonable future option if simultaneous inspection becomes a frequent workflow. Implement it by hosting the existing renderer instances in a layout container, retaining camera state and shared configuration. Avoid introducing independent geometry or appearance copies for each pane. This change does not add a split view.

## Inspecting recorded events in 3D

Set **Histories** to the number of independent histories to simulate. **Trace new (F5)** replaces existing events after review and a successful run. **Append** keeps the current events and adds a batch. Appended events receive consecutive display IDs after the highest retained ID. Track and parent IDs are local to each event. **Stop** cancels the pending trace and leaves the previous events available. **Clear tracks** removes the recorded events after review.

The count reports recorded events. **Interacting only** includes events with positive recorded energy deposition in the detector. The count then shows how many events match. **All Events (Overlaid)** summarizes just those events, including event zero if it matches. Use **Previous**, **Next** or the event picker to inspect one event. Navigation wraps through the overlay. If nothing matches, the picker is disabled and **Reset filters** restores the list.

Open **Event details** in the toolbar or under **View → 3D**. In the overlay, **Inspect first event** opens the first matching event. In an individual event, select a track with the pointer or arrow keys. The highlighted path has a contrasting outline. The list shows the recorded points in order, including the initial point when supplied. A dash marks a missing process or volume. The worker records the volume at the end of a step and the energy deposited over that step. Deposits outside the detector can appear in the list. The event total is the recorded detector deposit.

**Particles** and **View → 3D → Particle filters** provide keyboard access to all six legend switches. Hidden tracks remain inspectable. **Reset filters** restores every particle type, hit markers and source points, leaving camera and environment visibility alone. **Show environment** controls the drawing of the enclosure, room and custom objects.

The 3D simulation runs independently of the MCA acquisition. A displayed event cannot be linked to a particular spectrum count. Returning to MCA after a trace preserves the spectrum, pending target and checkpoint.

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
- The compact Setup schematic puts navigation below the canvas and details in **Parts**. Its 3D counterpart suppresses event HUD text and particle legends.

## Inspecting a component in 2D

Use **View → 2D → Parts** and the arrow keys to select a component. The list shows physical dimensions, materials and the relevant coordinate frame. Source offsets are relative to the detector. Detector placement and custom object coordinates use the world frame. A dashed outline marks the selected component's extent in the schematic. Custom objects retain their section or projected outline and clash highlighting.

The dock and View menu share four Fit commands. **Fit all** includes visible surroundings. **Fit detector** frames the assembly. **Fit source** on a composite foil and **Fit selected** on a thin layer show a central section so both interfaces can be inspected at the same scale on both axes. The lateral edges may be outside the viewport. **Reset view** restores the default camera. Setup's 2D preview has its own camera and layer choices.

**Layers** controls dimensions, labels, material names, grid and environment outlines. When space is tight, selected dimensions take priority and the full values remain in Parts. Hiding a layer leaves the experiment unchanged. **Locate** can reveal a hidden outline and frame an identified problem. **Edit** opens the corresponding Setup control, using the object ID for custom objects and the preset selector for a fixed foil. Cancel returns to the same selection and framing. A warning with only a known section opens that section. The X–Z schematic does not estimate collision points or measure arbitrary distances.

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

Both schematic views zoom up to 5000×. The usual 0.04× minimum decreases when necessary to fit large surroundings. Wheel deltas support fractional input and geometry remains anchored under the cursor across multiple wheel events before repaint. Native dimensions and foil geometry are unchanged. Deep views show a physical metric grid, an adaptive µm/mm/m scale bar, and fixed-size foil labels and calipers. Room and shield hatching are clipped before generating hatch lines, bounding work by the viewport at high magnification.

The light theme labels now include Technical Manuscript (Drafting Light), Laboratory Cleanroom (Cool Ice), Academic Monograph (Warm Vellum), and Monochrome Print (High-Contrast), plus Technical Drafting (Blue Ink). Existing enum values and stored selection IDs remain stable. Warm paper uses charcoal annotation text; print mode normalizes every viewport brush and uses grayscale font antialiasing, including fixed material cues and orientation axes. Custom width edits preserve print rendering style.

The multi-layer source is displayed as Multi-Layer Composite Foil Disc Standard. Existing internal protocol identifiers remain compatible with saved physics configurations.
