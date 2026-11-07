# Dark viewport palette audit

The main overlap was Cyber Slate and Dark Obsidian: both used violet crystals on
nearly neutral dark canvases. Several presets also shared the same blue casing
and saturated green/red tracks. Each preset now has a deliberate material and
signal identity, shared by the schematic, event display and setup previews.

| Preset | Canvas | Crystal | Visual character |
| --- | --- | --- | --- |
| Cyber Slate | `#020617` | `#3B82F6` | Sapphire and titanium; restrained mint, coral, sky and amber tracks; subtle `#0F172A` grid |
| Geant4 Classic (startup/reset default) | `#000000` | `#0284C7` | Exact green/red/blue trajectories and yellow hits; neutral scientific geometry |
| High-Contrast Lab | `#000000` | `#FACC15` | Sulfur yellow and white structures, vivid signals and heavier tracks |
| Synthwave Neon | `#0A0718` | `#06B6D4` | Cyan/ultraviolet structures, hot pink and laser green tracks, white hit sparks |
| Technical Blueprint | `#0B192C` | `#38BDF8` | Deep CAD navy, steel-blue casing, cyan outlines and drafting grid |
| Dark Obsidian | `#121113` | `#A855F7` | Amethyst, warm stone and copper; sage, ruby, lavender and ember signals |
| Colorblind-Safe | `#151A1E` | `#CC79A7` | Neutral graphite structures with unchanged Okabe–Ito particle colors |
| Carbon Neutral | `#151515` | `#A8A8A8` | Grayscale geometry, axes and HUD; soft-green photons, grayscale secondary tracks with different weights |

Geant4 Classic is initialized through `ApplyPreset`, so new settings, Reset and
explicit preset selection share one definition. Empty viewport fallbacks use
the same default colors. Saved enum identities and custom palette behavior are
unchanged. The persisted IDs `GraphitePrecision` (13) and `IvoryTechnical` (14)
now display as **Carbon Neutral** and **Instrument Panel**; existing selections
retain their identity.

## Light theme separation

The four palettes previously shared similar blue/green crystals, identical
particle widths and the same faint 3D fill. They now differ in canvas, crystal,
signal colors, particle weight, crystal opacity and outline weight.

| Theme | Canvas | Crystal | Photon color / width | 3D crystal fill / outline |
| --- | --- | --- | --- | --- |
| Academic Monograph | Warm parchment `#F5ECD9` | Bronze `#B87333` | Olive `#53651F`, 1.6 px | 72/255, fine 1.4 px edge |
| Laboratory Cleanroom | Ice white `#F1F5F9` | Violet `#7959C7` | Emerald `#007A53`, 3.0 px | 80/255, bold 2.0 px edge |
| Technical Drafting | Blue graph paper `#EAF2FC` | CAD blue `#2867A8` | Navy `#154A80`, 1.3 px | 18/255, strong 2.2 px construction edge |
| Instrument Panel | White `#FFFFFF` | Neutral steel `#8D969F` | Green `#007A38`, 2.2 px | 35/255, medium 1.65 px edge |

The four palettes' opaque signals and crystal outlines all exceed 4.5:1 against
their canvases. Opacity and outline styling survive custom track-width edits and
working-copy clones. Reset restores the Classic rendering style.

Carbon Neutral desaturates material cues, axes and decorations in both views.
Particle strokes and legend swatches retain their own colors, allowing a single
soft-green photon accent without a cyan crystal or colored structural parts.
Print mode continues to desaturate every decoration and particle.

Geant4's documented [charge and particle coloring conventions](https://geant4.web.cern.ch/documentation/dev/bfad_html/ForApplicationDevelopers/Visualization/enhanceddrawing.html)
specify green for neutral particles/gammas, red for electrons and blue for
positrons. Classic uses pure RGB primaries, with the requested black background
and yellow hit markers. Its pure blue has only 2.44:1 contrast against black;
preserving that convention intentionally takes precedence over brightening it.
The orange alpha accent remains application-specific.

The transactional regression suite checks all eight dark palettes for canvas/crystal
distinctness, complete palette replacement after switching from print mode,
startup/reset/clone consistency, grid hierarchy and crystal-outline contrast.
Particle and marker colors meet 3:1 against the canvas, except standard Classic
blue as described above; Cyber Slate signals all exceed 6:1. These are opaque
signal-to-canvas checks, not a claim that every translucent overlap meets those
ratios. The suite also renders all eight dark presets and the four revised light styles
in both viewports with sample particle trajectories. Pixel checks verify Carbon
Neutral's grayscale geometry and preserved photon accent. Images are written
under the test output's `viewport-artifacts` directory.
