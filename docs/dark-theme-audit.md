# Dark viewport palette audit

The main overlap was Cyber Slate and Dark Obsidian: both used violet crystals on
nearly neutral dark canvases. Several presets also shared the same blue casing
and saturated green/red tracks. Each preset now has a deliberate material and
signal identity, shared by the schematic, event display and setup previews.

| Preset | Canvas | Crystal | Visual character |
| --- | --- | --- | --- |
| Cyber Slate (default) | `#020617` | `#3B82F6` | Sapphire and titanium; restrained mint, coral, sky and amber tracks; subtle `#0F172A` grid |
| Geant4 Classic | `#000000` | `#0284C7` | Exact green/red/blue trajectories and yellow hits; neutral scientific geometry |
| High-Contrast Lab | `#000000` | `#FACC15` | Sulfur yellow and white structures, vivid signals and heavier tracks |
| Synthwave Neon | `#0A0718` | `#06B6D4` | Cyan/ultraviolet structures, hot pink and laser green tracks, white hit sparks |
| Technical Blueprint | `#0B192C` | `#38BDF8` | Deep CAD navy, steel-blue casing, cyan outlines and drafting grid |
| Dark Obsidian | `#121113` | `#A855F7` | Amethyst, warm stone and copper; sage, ruby, lavender and ember signals |
| Colorblind-Safe | `#151A1E` | `#CC79A7` | Neutral graphite structures with unchanged Okabe–Ito particle colors |

Cyber Slate is initialized through `ApplyPreset`, so new settings, Reset and
explicit preset selection share one definition. Empty viewport fallbacks use
the same default colors. Saved enum identities and custom palette behavior are
unchanged; light palettes are unchanged.

Geant4's documented [charge and particle coloring conventions](https://geant4.web.cern.ch/documentation/dev/bfad_html/ForApplicationDevelopers/Visualization/enhanceddrawing.html)
specify green for neutral particles/gammas, red for electrons and blue for
positrons. Classic uses pure RGB primaries, with the requested black background
and yellow hit markers. Its pure blue has only 2.44:1 contrast against black;
preserving that convention intentionally takes precedence over brightening it.
The orange alpha accent remains application-specific.

The transactional regression suite checks all seven palettes for canvas/crystal
distinctness, complete palette replacement after switching from print mode,
startup/reset/clone consistency, grid hierarchy and crystal-outline contrast.
Particle and marker colors meet 3:1 against the canvas, except standard Classic
blue as described above; Cyber Slate signals all exceed 6:1. These are opaque
signal-to-canvas checks, not a claim that every translucent overlap meets those
ratios. The suite also renders all seven presets in both viewports with sample
particle trajectories for visual review. Images are written under the test
output's `viewport-artifacts` directory.
