# GammaSandbox GUI implementation plan

**Design proposal · 13 December 2026 · Baseline 1.0.0-alpha.4, commit `d28e44e`**

Keep the four workspaces, six Experiment Setup tabs and existing scientific controls. Start by making the consequence of the next action visible. A user who has accumulated a spectrum should know whether F5 will add histories, resume a target or replace tracks, and whether saving a change will discard any of that work.

**First release candidate** — Show the run target and retained counts, preview the effect of setup changes, compact User Templates, make File and MCA exports agree, and expose the most recent worker failure. These changes help across experiments without changing Geant4, the acquisition algorithm or any file format.

[Findings](#findings) · [Shared behavior](#shared-behavior) · [Workspaces](#workspaces) · [Menus](#menus) · [Experiment Setup](#experiment-setup) · [User Templates](#user-templates) · [Delivery](#delivery) · [Verification](#verification)

## Findings

I compared the installed build and source revision, inspected the open Physics dialog, reviewed existing regression renders of Settings, MCA and both geometry workspaces, and traced the relevant handlers. Worker Logs and menu behavior were reviewed in code. This is a design review, without a new simulation, timing measurements or a user study. The renders are examples from earlier test runs. The current source takes precedence where it differs.

| Observation in this build | Why it matters | First change |
|---|---|---|
| F5 depends on the active workspace. The next increment is editable even when a previous cumulative target is pending. | An operator can reasonably mistake the new increment for what Resume will do. | Show the retained count, pending target and next action together. |
| Settings edits a working copy. Several preset menu handlers change the live model. Main-window file loading and dropping also differ from dropping inside Setup. | Two paths to a similar change have different consequences for existing results. | Compare a proposed change with the current configuration before destructive actions. |
| File has four result exports. The MCA export flyout has five, including Expected Lines CSV. | A valid report is easy to miss, especially with the lower pane collapsed. | Bind both surfaces to one command list. |
| Detector → Presets lists nine fixed entries. The shipped [catalog](../../GammaSandbox/data/presets/detectors.json) contains 20. Two equilibrium mixtures also appear under both Active Nuclide and Cocktail Presets. | Users cannot tell a shortcut list from the full catalog or a mixture from a single nuclide. | Group actual catalog entries by family and emission mode, with stable IDs. |
| The open 1280-wide Setup window showed two template rows above the tabs, including disabled actions for an empty library. The resizable preview starts at 460 layout units on every tab. | File management and a geometry preview take space even while comparing physics settings. | Use one template row, contextual details and a collapsible preview. |
| Worker Logs displays one wrapping, fixed-color text box. History is trimmed by character count and cleared on several acquisition paths. | A key line can be split, scrolled away or lost before the next attempt. | Preserve whole records, expose failure details and separate view clearing from crash reports. |

Keep the existing strengths. The MCA splitter and collapse/restore controls, cursor, expected-line highlighting, ROI editing, grouped material search, automatic normalization, error navigation, exact camera presets, interactive particle legend and true-scale schematic are already useful. Improve their visibility and coordination. A combined geometry workspace and a wholesale renderer or MVVM rewrite would add migration work with little benefit to these tasks.

## Shared behavior

### One answer to “What will happen if I save?”

Build a small, immutable change summary from the **same prepared candidate** used by Save. Use it in the Setup footer, template review, quick presets, Clear and any action that will replace an incompatible acquisition. Display only affected resources that actually exist. For example, *Saving will clear 30,000 histories, 2 ROIs and 12 recorded events. The pending target of 100,000 will be lost.*

| Proposed change | What the interface should say or do |
|---|---|
| Invalid text, unresolved IDs or blocking geometry problems | Show the field and reason. Disable Save and provide a route to the problem. An incomplete editor must never produce a reassuring preview based on its old bound value. |
| No effective change, selection or view-only edits | Keep counts and tracks. Keep appearance changes distinct from experiment changes. Panning and expanding sections do not make an experiment dirty. |
| Next increment or thread selection only | Keep results. Explain when the new request takes effect. A paused bounded target retains precedence. |
| ROI background width only | Recalculate existing ROI analysis and keep histories. Preserve the selected ROI. |
| Valid resolution coefficients only | Reapply the supported broadening to retained data and refresh analysis. Do not promise a new transport run or newly sampled histories. |
| Spectrum-affecting setup change, such as seed, source, physical geometry, channelization or physics | Name the actual resets, including spectrum, ROIs, continuation and tracks where applicable. Offer **Export results…**, **Keep editing** and **Save and clear results** if there is something to lose. |
| Several changes together | Show the strongest consequence once, with a list of changed sections. Never advertise a recalculation on data that will be cleared. |

Implementation sequence

1. Extract the comparison branch from [MainViewModel.Transaction.cs](../../GammaSandbox/ViewModels/MainViewModel.Transaction.cs) into a pure comparison shared by commit and preview. Keep the existing exact comparisons, material normalization on a clone, and enabled-object rules. Use separate flags for spectrum, tracks, ROI, resolution, expected lines and presentation. Add result counts and pending-target information through read-only projections. Never parse the status string.
2. Validate editors, normalize the candidate clone and validate that clone **before** publishing appearance or model changes. Today `CommitConfigurationFromWorkingCopy` assigns appearance before validating the normalized copy. Cover a rejected commit with a rollback test. Avoid cloning the complete model on every keystroke or validation tick. Coalesce draft edits, recompute on relevant changes and run a final synchronous check on Save.
3. Verify the physics path explicitly. The direct [Physics setter](../../GammaSandbox/ViewModels/PhysicsSettings.cs) marks existing data stale. The transaction also classifies physics as spectrum-affecting and calls `InvalidateDetectorSpectrum`, which can clear it. Test direct, Setup and file entry points separately before showing retention text. Preserve applied provenance while results exist. Align the UI through the normal commit path, without changing transport semantics.
4. Route quick mutations through a temporary working copy when results or a pending target are at risk. Preserve immediate selection when safe. If an action needs review, show the proposed differences and use a single confirmation. Recheck busy state and the live revision before applying. Cancel and failed export leave both results and draft intact. Completing an export returns to review and never implicitly confirms clearing.
5. Treat explicit **Clear spectrum**, **Clear ROIs**, **Clear tracks** and **Clear view** as separate commands with precise scope. For expensive data loss, state the count and offer cancellation. Clearing MCA currently also resets log text. Decouple that as part of the log migration.

### Shared shell and presentation

- Keep the main tab order. Use **MCA Spectrum**, **3D Events & Geometry**, **2D Schematic** and **Worker Logs**. Replace mixed emoji with a consistent set of small vector icons, retaining accessible text and full names in help. Put **Experiment Setup…** at the right of the tab row with its Ctrl+, hint.
- Reuse the bottom status bar for engine state, committed histories, effective live time and an actionable warning or failure. Fit long text into a details flyout. Give **Stop** a stable place whenever work is active, even after switching tabs. Clicking the warning should reveal the relevant object or field in Setup. Preserve the distinction between a geometry blocker, a timing advisory and a worker failure.
- Reuse [App.axaml](../../GammaSandbox/App.axaml) resources and existing theme models. Expose application appearance under View, retaining Light, Dark, System and the existing spectrum-linked behavior. Keep spectrum and shared geometry palettes independently configurable. Give Logs a theme-aware default with an optional fixed console background. Preserve palette IDs and custom colors.
- Use a consistent spacing scale of 4, 8, 12 and 16 device-independent pixels (DIP). Target 13–14 DIP for working text and 12 DIP for secondary labels. Align numbers by column and place units in labels. Keep full-precision values for computation. Prefer a details view over shrinking scientific text to fit. Use words or shapes alongside color for states and series.
- Start at the current minimum sizes, 1200 × 700 main and 1040 × 620 Setup. Measure available space after scaling. Move low-frequency actions into labeled overflow before clipping run controls. Reflow Setup below a measured editor width of about 720 DIP, initially using a collapsible side pane. If the usable screen itself is smaller than the current minimum, add a compact mode and clamp restored bounds to that screen before lowering minimums. Treat these as layout targets to test.

## Workspaces

### MCA Spectrum

The most important readout is the relationship between **what is retained** and **what the next command does**. Keep the spectrum dominant and the existing analysis pane below it.

```text
Resume (F5)    30,000 / 100,000 retained    70,000 remaining      CPU threads  8
Next increment  +100,000 histories    After resume       Continuous    Clear spectrum…
Broadened  Raw    Overlays (3)    Cursor                         Fit   Log Y   Appearance
┌──────────────────────────────── Spectrum ───────────────────────────────────────────┐
│ Counts                                                           Energy (keV)      │
└─────────────────────────────────────────────────────────────────────────────────────┘
Channel 452     Energy … keV     Counts …     Series …
ROIs (2)    Expected lines (4)             Add ROI    Peak tools    Columns    Export
```

**Acquisition.** In a fresh run show *Run +100,000*. With compatible data show *Add 100,000 → 200,000 total*. When paused, make the target primary as above. For time requests show requested effective time and the existing model's history equivalent. Keep elapsed wall time, playback speed and simulated live time distinct. During work substitute **Stop (Esc)** for start actions and label uncommitted progress separately. Explain that Stop retains complete 10,000-history chunks, including a smaller final chunk on completion. Before the first commit it can retain zero new histories. Switching from a pending target to Continuous should explicitly say it ends that target. Preserve the single CPU thread editor.

**Plot.** Keep directly visible series choices, cursor, Fit and scale. At compact widths put ROIs, Gaussian fits and expected lines in a checked Overlays menu with an active count. Preserve axis dragging, cursor snapping and keyboard nudges. Clarify which data series supplies cursor counts when both are visible. Give selected labels priority over coincident lines, then hide lower-priority labels without deleting their markers or table records. An empty plot should name the active source and detector and offer the same Run command. A blocked plot should say which setting needs attention.

**Analysis.** Default to a compact table with identity, energy or range, net area ± σ, efficiency with type, and status. Offer an Analysis preset with centroid, FWHM, resolution, gross, net CPS and emitted photons. Keep every existing field accessible and every export complete. Move explanations now available by hover into a keyboard-accessible row detail, including the denominator and counting-only uncertainty. Preserve **FEPE**, **Apparent** and **Unavailable**. A missing denominator must stay distinguishable from a numerical zero.

**Interaction.** Retain row context zoom and editable boundaries. Add an explicit **Select peak** mode for reverse selection from the plot so a normal click still moves the cursor. If several windows intersect, list candidates. Visually link the selected ROI, expected line and plot annotation where an actual match exists. Give **Analyze expected lines** and **Find peaks in spectrum** separate descriptions and explain any replacement of manual bounds before it happens. Restore pane position, selected table and column preset independently of spectrum data.

**Done when** a user can distinguish an increment from a resume, inspect an ambiguous peak without relying on hover, export either report with the pane collapsed, and return to the same zoom and selected row after a layout change. No new peak model, efficiency calculation or export schema is required.

### 3D Event Display & Geometry

- Keep two functional bands. The first contains histories, **Trace new (F5)**, **Append**, **Stop** or **Clear tracks** and a retained-event count. Explain replacement beside Trace new when tracks exist. The second contains **All events / single event**, previous and next, **Interacting only**, and **Show environment**. Move low-frequency items into a labeled flyout when space is tight.
- Show *8 of 25 recorded events match* and a clear **Reset filters** when none match. Distinguish that state from no trace yet and from all particle types being hidden. Keep the clickable particle legend and provide equivalent keyboard controls. Keep the camera dock, projection, preset views, reset and theme editor.
- Add a collapsible **Event details** pane using `EventTrajectory`, `TrackTrajectory` and `TrajectoryStep`. Start with event ID, deposited energy, particle, track and parent IDs, initial energy, and a step list with process, volume and deposited energy when present. Selecting a track emphasizes its cached rendering. Use an explicit aggregate view for the All Events sentinel. A real event ID of zero is valid.
- Keep visibility changes separate from simulation settings. Treat traces as independent simulations. Never imply that a displayed trajectory caused a specific MCA count. Avoid rebuilding geometry on selection. Defer animation, clipping planes and new worker payloads.

**Done when** an operator can trace, append, isolate an interacting event, recover from an empty filter and return to MCA with its counts, pending target and checkpoint unchanged.

### 2D Geometry Schematic

- Preserve true-scale drawing, adaptive metric grid, scale bar, deep zoom, cursor anchoring and pan. Add **Fit all**, **Fit detector**, **Fit source** and **Fit selected** to the existing dock. Keep **Reset view** as a predictable return to the default framing.
- Add a **Layers** menu for dimensions, labels, material names, grid and environment outlines. At small scales prioritize selected dimensions, then primary dimensions. Move colliding annotations into a readout. Hiding an outline must never disable an object in the experiment.
- Start selection from a keyboard-accessible parts list. For a selected component show material, dimensions, coordinate frame and **Edit in Setup**. Map the action to a section, disclosure and field or stable object ID. Highlight the matching part where renderer identity is reliable. Add direct canvas picking only after defining hit regions and an overlap chooser.
- A geometry issue should offer **Locate** and **Edit**. Use the existing validation result and shared physical dimensions. If only a section is known, jump there without inventing a clearance distance or precise collision point. Defer arbitrary ruler measurements until projected and physical distances can be labeled unambiguously.

**Done when** a user can find a thin source layer, read an authoritative dimension, open its editor and cancel back to the same view. Hiding annotations leaves the configuration unchanged.

### Worker Logs

Start with a useful failure view even before replacing the text control. Show the failing phase, available exit code, retained progress and **Open report** / **Copy summary**. Make report-storage failures explicit. When no report exists, omit the link. No automatic rerun or upload.

Then replace character slicing with a bounded stream of whole records. Keep the existing background queue and batched dispatch. Introduce a presentation record containing a sequence number, receive time, operation ID, source, severity when known and original text. Tag stdout, stderr and application messages at their producers where possible. Keep unclassified text and avoid treating every stderr line as a failure. Preserve native crash capture separately.

- Provide **Current operation / Session**, severity and source filters, text search with next and previous, **Wrap**, **Follow latest**, **Copy selected**, **Save filtered…** and **Clear view**. Preserve startup and preset fallback messages under Session.
- Stop following when the user scrolls back or selects text. Show *N new lines* to resume. Pausing the display never stops a worker. Use a virtualized list, batched updates and a bounded queue with an explicit omission count. Cap both line count and memory, starting with 5,000 displayed records and a 4 MiB text budget. Measure before tuning.
- Clear through a sequence watermark so queued older messages do not reappear. Clearing the view must leave saved reports intact. Warn that exported diagnostics may include paths and configuration. Keep the existing [local report policy](../worker-crash-diagnostics.md).

**Done when** the last failure is findable after a later operation, copying a line is stable during streaming, and a burst cannot grow the UI queue without bound or stall Stop.

## Menus

Keep the seven familiar menu names and add **View**. Retain fast preset access. Put configuration first under each domain, show a check beside the actual selection, and use an ellipsis for commands that need more input. Add separators between opening an editor, applying a preset and discarding data. Keep the menu structure shallow. Under **View** show only the commands appropriate to the selected workspace.

| Top level | Proposed options and sub-options | Rules |
|---|---|---|
| **File** | **Experiment Setup…** (Ctrl+,) · **Open setup file…** · **Save setup file as…** · **User Templates…** · **Export results →** Spectrum CSV (Ctrl+S), Spectrum JSON (Ctrl+Shift+S), Plot PNG (Ctrl+P), ROI report CSV, Expected lines CSV · **Exit** (Alt+F4) | Label setup files `.gsx.json` and state which scope will be saved. File uses the committed setup. Use `HasSpectrum`, `HasRois` and `HasExpectedLines` consistently. A spectrum export is an analysis result. Continuation remains in memory. |
| **Source** | **Source settings…** (Ctrl+1) · **Single nuclide →** the existing eight favorites and **Browse all…** · **Decay mixtures →** calibration mixtures, environmental mix, selected emitters, extended inventories · **Independent photon lines →** standard and equilibrium line sets · **Continuous spectrum →** binned presets · **Container →** point/disk, vial, Marinelli, browse presets · **Place in well** | Remove duplicate Ra/Th mixtures from Single nuclide. Distinguish independent photons from decays in labels. Use the app's eligibility rules for the well toggle. Review changes to the emission mode and MCA maximum, even if the user selected only a nuclide. |
| **Detector** | **Detector settings…** (Ctrl+2) · **Presets →** family groups generated from the loaded detector library · **Browse all detectors…** · **Detector files →** open and save legacy detector JSON | Keep family names from the library. Mark edited definitions as Custom. Route legacy actions through the same editor and validation as Setup. Keep the full catalog reachable without opening a third nested list. |
| **Environment** | **Environment settings…** (Ctrl+3) · **Enclosure →** Bare, Counting room, model-based enclosures, Lead castle · **Accessory →** None and current accessory options · **Narrow-beam aperture** where applicable · **Atmosphere →** Air, Ideal vacuum · **Custom objects…** · **Materials & Media…** (proposed Ctrl+5) | Reuse the composed list, including dynamic starter models. Show any source displacement before committing. Open Custom objects at its list with the selected object in view. |
| **Acquisition** | **Acquisition & MCA settings…** (Ctrl+4) · **Run / Add / Resume** · **Continuous** · **Stop** · **Clear spectrum…** · **Peak tools →** Analyze expected lines, Find peaks in spectrum, Clear ROIs… | Keep Stop enabled while a job is active. Do not bind the entire menu to `CanEditParameters` once it contains Stop. MCA actions should clearly identify the destination and avoid starting a hidden acquisition. |
| **Physics** | **Physics settings…** (proposed Ctrl+6) · **Advanced decay handling…** · **Applied physics for this spectrum…** | Open the relevant section or a read-only snapshot. Applied physics can remain accessible during a run if an immutable snapshot is available. Do not expose one-click model changes that bypass review. |
| **View** | **Workspace →** the four tabs · **MCA →** Fit, Log Y, overlays, cursor, analysis pane, columns · **3D →** projection, camera presets, particle filters, event details, reset · **2D →** fit targets, layers, reset · **Logs →** Wrap, Follow latest · **Appearance →** application, spectrum, geometry · **Restore layout** | Share commands with the visible controls, including the camera dock. Restore layout changes pane positions and visibility only. Do not reset colors, scientific parameters, ROIs or results. |
| **Help** | **Getting started** · **Keyboard and mouse controls** · **Template and file formats** · **Diagnostics →** Worker Logs, Open crash reports folder, Copy build information · **About GammaSandbox** | Correct the current Quick Reference, which points to Acquisition for CPU threads. Use the assembly version and actual available worker details. Show “Unknown” if unavailable. Retain attribution. |

### Command routing and keyboard

Use a shared command definition with identity, label, enabled state, reason when unavailable, gesture and execute handler. Connect menus, toolbar buttons, flyouts and keyboard routes to the same actions. Keep current event handlers as adapters during migration. Generate preset choices from loaded catalogs and current runtime options. Avoid index tags and prefix matching for new commands. Keep old serialized identifiers and fallback loading intact.

| Input | Proposed behavior |
|---|---|
| F5 | MCA runs, adds or resumes. 3D traces a new batch. 2D and Logs do nothing. Show the active meaning beside the relevant button. |
| F6 | Scope Continuous to MCA and make this deliberate change visible in Help. Today the handler can reach it outside MCA. Esc remains available globally for running jobs. |
| Esc | Dismiss the topmost menu, picker or field edit first. In the main window, stop the active operation regardless of workspace. In idle Setup, discard only after a dirty-draft check on accidental close. |
| A, L, +/−, Left/Right, Shift+Left/Right | Fit, toggle log Y, zoom X or nudge the marker by 1 or 10 channels only in the MCA plot context. Leave editing and list navigation alone. |
| Ctrl+1/2/3/4, Ctrl+, | Preserve Source, Detector, Environment, Acquisition and last visited Setup section. Keep `SetupSection` identity independent of tab order. |
| Ctrl+5/6, Ctrl+F | Proposed Materials and Physics routes after conflict testing. Ctrl+F focuses search in Logs or the current searchable library. |
| Ctrl+S, Ctrl+Shift+S, Ctrl+P | Preserve the displayed export mappings. Verify actual keystrokes, disabled states and one invocation per gesture. The current markup specifies `InputGesture` labels, while `OnWindowKeyDown` has no explicit Ctrl+S/P branches. |

Use the current window-level key handling as the first migration point. Check editor focus, open popups, active workspace, engine state and command availability. Prevent a held key from starting a second request. Keep a visible reason beside disabled actions, since a disabled menu item may not receive focus.

## Experiment Setup

### Window layout

```text
Experiment Setup                                      2 changed sections   Review
User Templates    Full setup + Detector    Choose…    Review…    Save as…    Manage…
Source   Detector   Environment   Materials & Media   Acquisition & MCA   Physics
┌─────────────────────────────────────────────┬──────────────────────────────────┐
│ Section summaries and active editors        │ Context     Geometry 2D / 3D     │
│                                             │                                  │
│ Errors beside the affected fields           │ Pinned preview or relevant data  │
└─────────────────────────────────────────────┴──────────────────────────────────┘
Saving clears 30,000 histories and 2 ROIs.          Review changes   Cancel   Save…
```

Use one clear title, **Experiment Setup**, in the window and Help. Remove the repeated heading and explanatory sentence when the title bar is visible. Give the six tabs the full available width above the split. Keep the resizable editor and preview. Add **Hide**, **Pin geometry** and a keyboard route to swap panes. Remember the split, 2D/3D choice and camera while switching tabs. The current preview handler resets the 3D view each time it becomes visible.

Default to geometry for Source, Detector and Environment. Use references for Materials, request and binning details for Acquisition, and applied/requested comparison for Physics. A pinned geometry view takes precedence. At narrow widths show one pane at a time with a persistent **Preview / Back to editor** control. Keep validation, Cancel and Save visible. Never require scrolling through a form to reach Save.

Extend the existing 200 ms validation pass, error menu and remembered disclosures. Use one navigable problem list grouped by tab with per-tab counts. Selecting an issue must reveal the right mode, disclosure, material or object, scroll into view and focus an editor. Preserve current expansion preferences when validation opens a section. Distinguish blockers from advisory and informational text. Show **Review changes** independently of transient template notifications. Explicit Cancel discards the draft. Close and Esc should offer **Keep editing / Discard changes** only for meaningful unsaved edits, including invalid editor text.

### Source

**Structure.** Keep two primary groups, **Emission** and **Sample & placement**, with values in their collapsed summaries. Move scoped file buttons into User Templates. Show the active mode, source name or mixture size, activity or applicable photon rate, container and standoff even when both groups are closed.

- **Decay mixture** keeps the enabled mixture above the searchable nuclide catalog. Show enabled count, entered activity, cooling time and the derived effective summary with units. Separate **Replace with single nuclide** from **Add to mixture**. Distinguish a supported parent inventory from independent components.
- **Discrete lines** keeps energy, description and explicit intensity meaning. Show whether relative weights or parent-equivalent normalization is active. **Continuous spectrum** should say **Binned spectrum** in the editor to distinguish it from continuous acquisition. For either paste workflow, preview parsed rows, units, rejected line numbers and whether applying replaces existing rows.
- **Sample & placement** groups container presets, matrix, walls, encapsulation and offsets. Label source offsets as detector-relative. Explain the standoff reference face for external and in-well placements. Show only the applicable dimensions and offer **Fit source** for thin layers. If a selection changes the MCA maximum or placement, include that derived change in review.

**Acceptance.** Switching between a mixture, independent lines and a binned source updates labels, controls and preview together. A malformed paste or cancelled replacement cannot partially update the draft. A hidden mode cannot block saving valid active inputs.

### Detector

**Structure.** Put family, preset and an explicit Custom state first, followed by Crystal, Housing & window, applicable Well or Coaxial details, Active volume & dead layers, Placement and Resolution. Keep supported dead layers editable in one place. Preserve disclosure defaults and remember user choices.

- Use explicit summaries such as *Solid cylinder · Ø76.2 × 76.2 mm* and *Aluminum window · 0.8 mm*. Replace internal strings such as `cylindrical/solid_cylinder` and automatically split property names such as *Selected Window Material Item*. Show rectangular dimensions correctly. Expose model provenance and limitations in Details.
- Offer **Compare with preset** for edited models, highlighting changed fields and units. Show which preset a family switch would load before discarding custom work. Provide **Revert this section** in the draft with a review of dependent changes.
- Keep the existing resolution formula, reference range and FWHM readout. Add an optional response preview calculated by the existing model and mark the MCA axis maximum separately. Explain extrapolation and flag invalid responses without silently clamping coefficients. Label legacy detector JSON separately from a scoped template.

**Acceptance.** Every shipped detector matches its family, active controls and dimensions. Switching from well to coaxial to rectangular never displays irrelevant controls. A resolution-only edit keeps raw histories. Cancelling a family change preserves the custom definition.

### Environment

**Structure.** Use **Enclosure & atmosphere**, **Experiment accessory** and **Custom objects**. Keep the enclosure and accessory distinct. Display modified preset state, generated objects, atmosphere, applicable liners or room settings and any automatic fitting adjustments.

- Before accepting a fitted accessory, show the old and proposed standoff and any geometry issues. Show the narrow-beam aperture only for its supported accessory. Keep the underlying fitter and validation rules authoritative.
- Replace the six always-visible add buttons with **Add object → Cylinder, Tube, Cone, Sphere, Box, Hollow box**. Keep Duplicate and Delete next to the selection. Show name, material, enabled state and issue indicator in a compact list with the selected object's inspector adjacent or below. Separate world position and rotation from shape dimensions. Label full lengths and radii.
- Distinguish **Enabled in simulation** from **Visible in preview**. Show generated versus user-created objects. Connect the selected row and validation issue to a preview highlight by object ID. A change should never silently reposition an unrelated custom object to resolve a conflict.

**Acceptance.** An issue on an unselected object opens the exact object and field. Preview visibility leaves transport inputs identical. Cancelling an accessory change restores the original placement and environment.

### Materials & Media

**Structure.** Retain the grouped searchable list and separate details. Let the context pane show **Used by** with links to the source matrix, walls, housing, liners or individual objects that actually reference the material. Keep the selection independent of assignments. Show when a search has hidden the selected entry.

- Keep built-ins read-only, displaying only available composition data. Clarify **Duplicate** eligibility when the catalog does not provide editable fractions. Keep IDs visible and provide **Copy ID**.
- For custom materials keep density in g/cm³, the element selector, **Relative amount** and **On save (wt%)** columns. Show the raw total and percentage preview above the scrolling rows. For example, 1 and 3 display 25% and 75% while typed values stay unchanged. Show errors for invalid values and a nonpositive total.
- Before deleting a referenced definition, list affected assignments and offer **Go to use**. A later **Replace references…** action can operate atomically in the draft after checking each field's restrictions. Show conflict choices and affected IDs on template imports.

**Acceptance.** Browsing or filtering never reassigns a material. Normalization occurs on the validated save clone. An unresolved reference prevents commit, and Cancel leaves the live registry untouched.

### Acquisition & MCA

**Structure.** Use **Next request**, **Channelization**, **ROI background** and **Reproducibility**. Reuse one increment editor component in the toolbar and Setup with different binding targets, live and draft. Preserve the sole CPU thread editor in MCA.

- Show the mode, requested increment, equivalent time or histories, retained totals and remaining target if paused. Display emission rate input only when editable. Otherwise show its source and an explicit link to the controlling setting. Never use a constant-rate shortcut where the acquisition clock is evolving.
- Replace the stacked number box and channel combo with one numeric field and a preset flyout. Preserve arbitrary valid integers from 64 through 32,768. Place the axis maximum, 1/2/3 MeV shortcuts and live keV/channel readout together. For 3,000 keV and 2,048 channels the readout is about 1.46484 keV/channel. State when a known line lies outside the axis if the underlying line list supports that check.
- Preview the background width on each side of a representative ROI. Make the seed easy to copy and explain its reset consequence. Never imply that the seed alone guarantees the same output across different builds or machines.

**Acceptance.** Changing only the next increment while paused leaves the resume target intact. Changing background width preserves counts. Changing the seed or channelization forecasts the correct reset. Typed custom channel counts survive opening and closing the preset menu.

### Physics

**Structure.** Keep the electromagnetic family and three production range cuts visible, with mm in the field labels. Group atomic relaxation, Auger, scattering, bremsstrahlung and angular correlations by purpose. Keep **Advanced decay handling** initially collapsed with its effective policy and cutoff summary.

- Use a small comparison table with **Setting**, **Requested for next run** and **Applied to displayed spectrum**. Show the effective value only when established by the existing model or recorded metadata. Distinguish constructor default, explicit override, unknown provenance and no spectrum. Keep access to full applied details when the preview is hidden.
- Move long explanations into nearby **Details** disclosures. Keep unsupported combinations and their reasons visible beside controls. When source mode changes, update the policy explanation and cutoff label. Link the late-decay warning to this section. Keep the distinction between the simulation cutoff and detector electronics explicit.
- Make a requested change visible in the shared impact review before Save. Do not relabel an existing spectrum as having used the newly selected physics. Retain the existing validation, defaults and supported combinations.

**Acceptance.** Applied metadata stays fixed while the draft changes. Invalid process combinations reveal the relevant control, timing displays the correct units, and switching back to the original settings removes the proposed impact.

## User Templates

**Keep it above the tabs, in one row.** The library serves every section. A seventh tab would require leaving the editor to reuse a setup. The current two rows and separate scoped file buttons consume space and make three kinds of saving look alike.

| State | Visible row | Behavior |
|---|---|---|
| Empty | **User Templates** · No matching templates · **Save draft as…** · **Import…** · **Manage…** | Distinguish an empty library from an empty scope. Show library issues if present. |
| Available | **User Templates** · Full setup + current section · **Choose template** · **Review…** · **Save draft as…** · **Manage…** | Group full setups separately from section entries. Make the selected item's actual scope explicit. Selection alone never applies anything. |
| Narrow | **Templates** · **Choose…** · **Review…** · **More…** | Put Save, Manage and file actions under More. Keep the exact scope in the chooser and review. |
| Applied to draft | **Based on** *name* · *scope* · **Review changes** | Show “Modified” after further edits. The draft records its origin and remains independent of subsequent file edits. |

**Manage** opens a searchable library with scope filters, name, description, author, tags, relative file path, bundled materials and any scanning issues. Keep Rename, Delete with confirmation, Import to library, Export selected, Open folder and Refresh here. Show duplicate IDs with relative paths. Offer **Open file into draft…** and **Save draft to file…** with the current section preselected. Preserve the legacy Detector JSON route. Remove duplicate Source, Detector and Environment template buttons only after the replacements are reachable and tested.

**Make persistence explicit.**

| Action | Immediate destination | Effect of cancelling Setup |
|---|---|---|
| Review → Use in draft, or a drop inside Setup | Working copy only | Discards those edits |
| Save draft as template, import, rename, delete | Local library on disk | File changes remain |
| Save draft to file, export selected | Chosen file on disk | Export remains |
| Save setup | Live configuration after validation and any loss review | The dialog closes after commit |
| Main File → Open, startup file or main-window drop | Live configuration via the existing permitted path | Gate destructive replacement before commit. Cancellation at review preserves current work. |

**Review workflow**

1. Load the selected document, show its real scope and compare against a clone of the current draft. Default the save dialog to the active tab's scope and allow Full setup or any supported section. Keep all seven existing `SetupTemplateScope` values.
2. Resolve material conflicts with the existing keep, overwrite, import-as-copy and cancel choices. Show remapped references, normalization, changed sections, fitted standoff and validation issues. After resolution, compare the candidate to the live setup as well so the final impact includes earlier edits.
3. Apply only on **Use in draft**. A full setup selected on Physics can replace the source and detector too. List every affected section before applying. An invalid draft with unparsed fields needs a repair or explicit discard decision before replacement. Failure or cancellation leaves the prior draft intact.
4. Keep **Save setup** as the sole live commit inside the dialog. Review the current impact again only if it has changed or the user has not yet confirmed data loss. For main-window routes, use the same candidate review and a clearly labeled **Apply to current setup**.

**Implementation trap.** In [SetupTemplateService.cs](../../GammaSandbox/Services/SetupTemplateService.cs), `CommitChanges = false` can still apply the merged snapshot to its target. Run previews on a disposable working copy, never the active draft or live model. Keep file type checks, expected scope, portable paths, schema compatibility, conflict resolution and lock checks. Cache the scanned library between tab changes and filter in memory. Refresh on library writes, explicit Refresh and reopening. Revalidate a selected file before applying if it changed on disk.

**Acceptance.** Exercise empty, duplicate, corrupt and large libraries, all scopes, bundled materials, legacy JSON, wrong-scope files, drag-and-drop on both windows, startup opening and a busy engine. A reviewer can tell which actions write to disk and which require Save.

## Delivery

These are **rough engineering estimates** for one developer familiar with this repository, including focused tests and review. They assume existing native interfaces and supported file formats. Re-estimate after measuring the first slice. Each row can ship independently once its dependencies pass.

| Order | Scope and dependency | Primary implementation locations | Effort and exit condition |
|---|---|---|---|
| 0 · Baseline | Record layouts, command paths, busy states and actual data-retention outcomes before moving controls. | [MainWindow](../../GammaSandbox/MainWindow.axaml), [Setup](../../GammaSandbox/Views/ExperimentSetupDialog.axaml), existing tests | **1–2 days**. Repeatable fixtures for idle, paused, streaming, tracing, invalid setup and worker failure. |
| 1 · Low-risk fixes | After 0, unify result exports, correct Help, scope key handling, fix detector summaries and surface the latest worker failure. | [MainWindow code](../../GammaSandbox/MainWindow.axaml.cs), [presentation](../../GammaSandbox/Views/ExperimentSetupDialog.Presentation.cs), [worker diagnostics](../../GammaSandbox/Services/WorkerDiagnostics.cs) | **2–4 days**. Commands, labels and shortcuts agree. Failure details remain retrievable. |
| 2 · Result protection | After 0–1, add run-state projections, change review and destructive-action routing, then the compact template row and management flyout. | [Committed runs](../../GammaSandbox/ViewModels/MainViewModel.CommittedRuns.cs), [transactions](../../GammaSandbox/ViewModels/MainViewModel.Transaction.cs), [Setup events](../../GammaSandbox/Views/ExperimentSetupDialog.axaml.cs), [template events](../../GammaSandbox/Views/ExperimentSetupDialog.Templates.cs) | **5–8 days**. Predictions match actual outcomes, Cancel is isolated and all current template actions remain available. First release candidate, **8–14 days cumulative**. |
| 3 · Menus and MCA | After 2, migrate menus to shared commands and catalogs, then improve acquisition controls, annotation priority, selection, analysis columns and compact layout. | [Catalogs](../../GammaSandbox/Services/PresetCatalogs.cs), [MainWindow](../../GammaSandbox/MainWindow.axaml), [MCA behavior](../../GammaSandbox/MainWindow.axaml.cs), [spectrum colors](../../GammaSandbox/Models/SpectrumColorSettings.cs) | **5–8 days**. All supported presets reachable. All report fields preserved. No loss of zoom or focus under streaming. |
| 4 · Setup editors | After 2, implement full-width tabs, responsive context pane, error routing and section changes. Split into Source/Detector, Environment/Materials and Acquisition/Physics reviews. | [Setup](../../GammaSandbox/Views/ExperimentSetupDialog.axaml), [validation](../../GammaSandbox/ViewModels/ConfigurationValidation.cs), [objects](../../GammaSandbox/ViewModels/MainViewModel.CustomObjects.cs), [materials](../../GammaSandbox/ViewModels/MainViewModel.CustomMaterials.cs), [template prompts](../../GammaSandbox/Views/TemplatePromptDialogs.cs) | **7–12 days**. Six tabs and all scopes usable at minimum size, with correct dirty-state, field focus and save behavior. |
| 5 · Geometry inspection | After 2 and the field routing from 4, add fit targets, parts list, selection, event details and keyboard filtering. | [Dock](../../GammaSandbox/Views/ViewportHudDock.axaml), [2D](../../GammaSandbox/Views/DetectorSchematicControl.cs), [navigation](../../GammaSandbox/Views/DetectorSchematicNavigation.cs), [3D](../../GammaSandbox/Views/EventDisplay3DControl.cs), [cache](../../GammaSandbox/Views/EventDisplay3DControl.Cache.cs) | **5–9 days**. True scale, camera state and event filtering verified. Start with list selection. |
| 6 · Diagnostics | After 1, migrate log presentation, retain session messages and test overload and failure recovery. | [Worker service](../../GammaSandbox/Services/Geant4SimulationService.cs), [view model](../../GammaSandbox/ViewModels/MainViewModel.cs), [diagnostics](../../GammaSandbox/Services/WorkerDiagnostics.cs) | **3–5 days**. Bounded memory, stable selection, accessible reports and no transport changes. |
| 7 · Release | Integrate completed slices, run native comparisons, review keyboard/DPI, update documentation and package. | [Tests](../../tests), [README](../../README.md), [template guide](../../GammaSandbox/data/examples/USER_MODELS.md), [acquisition notes](../settings-and-reproducible-acquisition.md) | **3–5 days**. Full acceptance matrix passes and manual walkthroughs are recorded. |

The complete proposed scope totals **31–53 developer-days**. If time is constrained, ship through step 2, then prioritize the most frequent tasks observed in walkthroughs. Defer freeform measurement, direct picking across all shapes, arbitrary split workspaces, a shared native scene graph and new scientific features. They need separate designs.

### Implementation boundaries

- Introduce small typed components for command definitions, run presentation, change summaries, template review and the log buffer. Keep scientific state in the existing view model and services. Avoid a second mutable experiment model. Make the same normalized candidate drive preview and commit.
- Extract controls incrementally, with compiled bindings. Preserve named elements, validation tags and event hookups until dependent tests are migrated. Several Setup disclosures are created by walking the logical tree at runtime. Moving a card into a new name scope can silently break error reveal or remembered expansion. Prefer explicit section and field identities for new controls.
- Keep UI preferences such as split sizes, column sets and pinned pane outside scientific snapshots and templates. Start with session memory. If persisted, add optional versioned preferences with bounds checks, reset behavior and defaults for missing files, alongside [window settings](../../GammaSandbox/Services/WindowSettingsService.cs).
- Keep current transport, RNG, checkpoint, timing, detector response, material, ROI and palette behavior. Avoid modifying the native protocol for labels or diagnostics. Migrate one route at a time and keep the previous handler until command parity is verified.

## Verification

### Automated coverage

| Area | Extend these regression projects | Essential assertions |
|---|---|---|
| Window and commands | `EngineStartupRegression`, `ExperimentSetupTransactionalRegression` | Run/Stop visibility, startup and warmup states, shortcuts with editors focused, no duplicate command invocation, minimum bounds, accessible names and six section routes. |
| Review and templates | `SettingsAcquisitionRegression`, `SetupTemplateRegression`, `ExperimentSetupTransactionalRegression` | Predicted impact equals observed state after Save, including mixed edits and rejected commits. Losing focus, Cancel, close, wrong scope and preview leave live counts, settings, colors, files and registries as expected. |
| Source, detector and environment | `SourceStateSyncRegression`, `PhotonPresetRegression`, `DetectorLibraryRegression`, `EnvironmentCustomObjectsRegression`, `CustomMaterialsRegression`, `CompositeFoilRegression` | Catalog coverage by ID, family switches, file round trips, geometry highlights, unit display, material references, normalized and unnormalized drafts. |
| Physics and acquisition | `PhysicsConfigurationRegression`, `DecayTimingRegression`, `PhysicalAcquisitionRegression`, `ContinuousRenderingRegression`, `SpectrumPlaybackRegression` | Applied versus requested physics, timing, pending target, cancellation, committed totals, finalization, playback and continuous display stability. |
| Results and views | `AutoRoiRegression`, `ExpectedLinesRegression`, `ProjectionRegression`, transactional efficiency and viewport checks | Peak selection, measured and unavailable values, unchanged exports, line collisions, event zero, sentinel behavior, camera poles, scale and navigation. |
| Worker | `WorkerDiagnosticsRegression`, `EngineStartupRegression`, new log-buffer unit cases | EOF, startup failure, cancellation, missing report, catalog fallback, long lines, mixed streams, bounded queue, clear during burst and no automatic retry. |

Suggested first checks from the repository root, after implementing the relevant slices

```powershell
dotnet build GammaSandbox/GammaSandbox.csproj -c Release
dotnet run --project tests/EngineStartupRegression
dotnet run --project tests/ExperimentSetupTransactionalRegression
dotnet run --project tests/SettingsAcquisitionRegression -- --render
dotnet run --project tests/SetupTemplateRegression
dotnet run --project tests/WorkerDiagnosticsRegression
```

For the release gate, run the remaining applicable projects individually, then run `SettingsAcquisitionRegression` and `ContinuousRenderingRegression` with `-- --native` on a configured worker. Use the same build, data and seed for comparison. For an unchanged configuration and equal committed histories, compare raw, sampled and convolved results across uninterrupted, stopped/resumed and interleaved trace runs. Keep timing measurements separate from equality assertions. See [reproducibility limits](../settings-and-reproducible-acquisition.md).

### Manual release walkthroughs

1. **Pause and resume.** Request 100,000 histories, interrupt after a completed chunk, change the next increment, trace events and resume. Confirm the original target is honored. Also stop before the first chunk and check the zero-retained message.
2. **Understand data loss.** With a spectrum, ROIs and trajectories, change only ROI background, then only resolution, then seed, then physics. Repeat through a quick preset and a setup file. Compare the review with actual retained resources. Cancel each route once. Test an export failure during review.
3. **Inspect a peak.** Use a dense line example and an ambiguous ROI. Verify keyboard navigation, selected labels, efficiency interpretation, uncertainty details and all five exports from both locations. Check the compact table against the full CSV.
4. **Fix a geometry issue.** Create a clash on an unselected object, follow the warning to the field, inspect the affected part in both views, correct the draft and cancel. Repeat and save. Verify that view-only toggles leave transport inputs alone.
5. **Reuse a template.** Import a scoped file with a conflicting material, review an imported copy and cancel Setup. The file should remain in the library and the live registry should be unchanged. Try a full setup from the Physics tab and verify all affected sections are shown.
6. **Diagnose a failure.** Use the controlled fake worker. Locate the phase and report, search during a burst, turn off follow, copy a selection, clear the view and check that the report remains on disk.
7. **Review layout and access.** Test minimum and default DIP sizes, a 1366 × 768 laptop and a 1920 × 1080 monitor at 100%, 125% and 150% where supported. Include a reduced working area, monitor changes, both application themes, independent viewport palettes, long names, keyboard-only use and screen-reader inspection. No primary action should be clipped or reachable only by color, pointer or hover.

Record the build, viewport, scaling, scenario, result and screenshots for each pass. Compare UI latency and memory against step 0 on the same machine using the same workload. Treat unbounded growth, input stalls, changed scientific outputs or unexplained data loss as release blockers. These checks are a proposed validation plan and have not been executed as part of this review.
