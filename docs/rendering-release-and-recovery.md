# Rendering Release, Packaging & Recovery Guide

This document covers the rendering pipeline, packaging, and recovery for GammaSandbox `1.0.0-alpha.9`.

## Current Alpha Status

- **Fresh profiles use `Auto` 3D and `Vector` 2D.** On Windows, Auto tries OpenGL ES / ANGLE and uses native software 3D if the GPU fails and a valid native scene is available. Existing saved renderer choices and session overrides still apply.
- **Packaged rendering paths:**
  - **2D Vector schematic** (Main and Experiment Setup, independent per-host toggle plus local default).
  - **3D OpenGL ES / ANGLE** (`Lit`, `Scientific`, `Wireframe`, `Solid shaded`, Main and geometry-only Setup) on verified Intel UHD and NVIDIA GeForce RTX 4070 Laptop adapters.
  - **Native Software 3D** (CPU Z-buffered renderer sharing the exact `NativeGeometryScene` and matched event buffers as GPU).
  - **Standalone geometry helper** (`engine\g4_geometry_export.exe`) sharing construction code and read-only descriptors with `engine\g4_worker_nai.exe`.
- **Source guards and Classic implementations remain intact:** neither protected UI range in `GammaSandbox/Views/DetectorSchematicControl.cs` nor any native, scoring, or spectrum guard was modified or retired. The historical Stage 11 guard migration review is retained in the local release evidence described under Development Records.
- **Stage 11 qualification remains partial.** Clean-machine installation, upgrade and uninstall, native-resolution display presentation timing, and independent release review are still pending.
- **Optional stages:** Solid shaded and opacity controls cover the first part of Stage V. X-ray rendering, clipping planes, textures, and the Stage Q Geant4 Qt inspector remain future work.

## Architecture Notes

All four viewport hosts (`MainWindow` `EventDisplay3D` and `DetectorSchematic`; `ExperimentSetupDialog` `Dialog3DPreview` with `IsPureGeometryPreview` and `DialogSchematicPreview`) share one immutable scene contract under `GammaSandbox/Scene/` and isolate local preferences outside experiment files (`.gsx.json`, templates, detector configs):

- `GeometryExporterProcess` launches `engine\g4_geometry_export.exe` in a temporary workspace per request and validates version, digest, and buffer bounds via `GeometryPackageReader`. A preview never sends `CONFIG` or mesh requests to the resident acquisition worker.
- `GeometrySceneService` caches immutable geometry packages and isolates Main vs Setup draft scopes/generations so late responses after **Cancel** are discarded.
- `NativeGeometryGlSurface` embeds GLSL ES 300 surface and edge-contour shaders as C# string constants (no loose shader files required on disk).
- `NativeGeometrySoftwareRenderer` consumes the same immutable meshes, edge flags, emission markers, and matched trajectory spans on CPU when OpenGL is unavailable or fails.
- `ViewportPreferencesService` stores `viewport_preferences.json` and the startup-safe crash sentinel `gpu_startup_pending.json` in `%APPDATA%\GammaSandbox\` (or portable `<app>\config\` if present, or `GS_PREFERENCES_PATH`).

## Compatibility & Diagnostic Switches

### Run the native views locally

In Visual Studio, run the `GammaSandbox` project with the **GPU and Vector** launch profile. Choose **Classic Compatibility** to test the reference views. The profiles are also available through `dotnet run --project GammaSandbox --launch-profile "GPU and Vector"` from the checkout root. Packaged releases use the app-wide renderer preferences.

To override the adapter or renderer for one portable session from PowerShell, use the staged executable in the active checkout.

```powershell
$env:GS_3D_BACKEND = 'gpu'
$env:GS_2D_BACKEND = 'vector'
$env:GS_3D_ADAPTER = 'NVIDIA'
$env:GS_PREFERENCES_PATH = "$env:TEMP\GammaSandbox-RenderingPreview\viewport_preferences.json"
& '.\dist\staging\GammaSandbox.exe'
```

For a fresh profile, just open the application. If a profile already saves **Compatibility** or **Classic**, open **View → Appearance → Renderer preferences**, choose **Auto** and **Vector**, save, and restart. A portable copy can use its own `config` folder. The installer uses the current Windows user's preferences and excludes the staged `config` folder. The **2D Schematic** tab also has a per-view **Vector schematic** toggle.

In **3D Events & Geometry**, click **Trace new (F5)** to record particles. A loaded native scene initially shows **Geometry only**. A successful trace with matching geometry shows **Matched to run**. **Lit**, **Scientific**, **Wireframe**, and **Solid shaded** are available in **Theme & colors → Geometry style**, **View → 3D → Geometry style**, and **Experiment Setup → Appearance** when 3D is active. In **Solid shaded**, reducing surface fill opacity below 100% makes solid parts translucent. Particle track opacity defaults to 75% in **Theme & colors → Particles**, and saved values take precedence. Hit markers and emission points have separate options. Compatibility mode keeps recorded events available in **Event details**.

**Theme & colors → Geometry** saves surface fill opacity separately for Lit (30% default), Scientific (30%), and Solid shaded (100%). **Reset** restores the selected style's default. Wireframe has no fill. On upgrade, the old shared 100% value gives way to the per-style defaults, and a custom shared value carries over to Lit. Experiment Setup uses its own preview settings for the duration of the dialog.

| Switch | Values | Effect |
| --- | --- | --- |
| `GS_3D_BACKEND` | `classic` / `compatibility`, `auto`, `angle` / `gpu`, `software` | Session override for app-wide 3D renderer. `software-watchdog` simulates the no-frame watchdog into `Auto` fallback. Unknown values force safe `Software`. |
| `GS_3D_ADAPTER` | Substring (e.g. `Intel`, `NVIDIA`) | Session override for `Win32PlatformOptions.GraphicsAdapterSelectionCallback` in `Auto`/`Gpu` modes. Absent or ambiguous matches fall back automatically. |
| `GS_2D_BACKEND` | `classic`, `vector` | Session override for initial 2D schematic renderer in both hosts. |
| `GS_SCENE_PROVIDER_2D` | `0` | Disables native scene export subscription for 2D hosts (forces local analytical preview / Classic). |
| `GS_SCENE_PROVIDER_3D` | `0` | Disables native scene export subscription for 3D hosts. |
| `GS_PREFERENCES_PATH` | File path | Redirects `viewport_preferences.json` and `gpu_startup_pending.json` directory (used for isolated profiles and tests). |
| `GS_3D_TEST_FAIL_SHADER` | `1` | Test-only seam forcing an OpenGL shader initialization failure inside `OnOpenGlInit`. |
| `GS_3D_TEST_NO_FRAME` | `1` | Test-only seam activating the no-frame GL watchdog fallback. |

Build-script overrides (for local packaging only):

- `GS_NATIVE_BUILD_DIR`: overrides the native CMake build directory used by `GammaSandbox\native\g4_worker_nai\build.bat` and `build\build-release.bat` (defaults to `GammaSandbox\native\g4_worker_nai\build`).
- `KEEP_STAGING=1`: preserves `dist\staging` after `build\build-release.bat` completes for clean-directory verification.

## Packaging Inventory & Installer Identity

- **Product / installer identity (unchanged):**
  - `AppName`: `GammaSandbox`
  - `AppVersion`: `1.0.0-alpha.9` (from `GammaSandbox/GammaSandbox.csproj`)
  - `AppId`: `{{8B3F2A41-7C6B-4819-A350-FD7B2D270FE1}}`
  - Output: `dist\GammaSandbox-v1.0.0-alpha.9-Setup.exe`
- **App payload (self-contained `win-x64` .NET 10 + Avalonia 11.3.12 + ScottPlot 5.0.47):**
  - `GammaSandbox.exe`, `GammaSandbox.dll` (verified compiled Avalonia XAML), .NET/Avalonia/SkiaSharp/ANGLE (`av_libglesv2.dll`, `SkiaSharp.dll`) libraries, English-only satellite resources.
  - `data\radionuclides.json`, `data\examples\*`, `data\presets\*`.
  - `README.md`, `LICENSE`, and `THIRD-PARTY-NOTICES.txt`. The installer shows `build/InstallerLicenses.txt` and includes both notice files through explicit Inno Setup entries.
  - The executable, window, and installer use `GammaSandbox\Assets\gammasandbox_logo.ico`. The installer gives Start menu and desktop shortcuts their own `GammaSandbox-friendly.ico` path and requests an Explorer refresh after installing.
  - The title bar uses the original ribbon gamma at 32 px, a 16 px bold wordmark, 9 px brand spacing and a 46 px unified header.
  - To switch back to the square gamma tile, select `gammasandbox_logo_tile.png` and `gammasandbox_logo_tile.ico` in `MainWindow.axaml`, `GammaSandbox.csproj` and `build/InnoSetup.iss`, and set the title bar logo's width and height to 30 px. Both asset variants are retained under `GammaSandbox\Assets`.
- **Native engine payload (`engine\`):**
  - `g4_worker_nai.exe` (headless MT Geant4 transport worker with `GS_RUN_GEOMETRY_IDENTITY` enabled, `GS_TEST_RUN_GEOMETRY_DIAGNOSTICS` off).
  - `g4_geometry_export.exe` (standalone read-only geometry exporter, no transport/scoring/Qt).
  - Exact transitive runtime DLL closure staged via `dumpbin /dependents` (`build\stage-native-runtime.ps1`) for **both** executables: 21 DLLs (18 Geant4 core/geometry/materials/run/physics DLLs + `MSVCP140.dll`, `VCRUNTIME140.dll`, `VCRUNTIME140_1.dll`). Zero Qt, OpenGL, ToolsSG, or Geant4 visualization plugin DLLs. `build-release.bat` enforces this check at staging time.
  - `engine\data\`: minimal Geant4 datasets (`G4EMLOW8.8` subset, `G4ENSDFSTATE3.0`, `PhotonEvaporation6.1.2`, `RadioactiveDecay6.1.2`).
- **Shaders:** embedded directly in `GammaSandbox/Views/NativeGeometryGlSurface.cs` (GLSL ES 300); no external shader asset files exist.
- **Optional viewer:** Qt inspector (`Q`) is not built or bundled.
- **Uninstall behavior:** removes installer-tracked files, preserves user-created files and settings, and backs up customized shipped JSON data to `%ProgramData%\GammaSandbox\catalog-backups`.

## Failure Matrix

| Failure condition | Runtime behavior | Acquisition & data impact |
| --- | --- | --- |
| Missing `engine\g4_geometry_export.exe` | Vector 2D uses a labeled local analytical preview. A native 3D request shows an unavailable message and points to the explicit Compatibility preference. | Worker discovery is independent of the exporter. |
| Missing `engine\G4global.dll` (or corrupt runtime) | `GeometryExporterProcess.Locate()` returns `null`; exporter is never invoked. | Worker reports missing runtime if acquisition is started. |
| Corrupt/oversized export package or non-zero exit | `GeometryPackageReader` rejects the package; temp workspace is deleted; UI displays unavailable/failed status without poisoning the cache. | Unaffected. |
| GL init error or shader compile failure | A validated native scene uses **Native software 3D**. If native geometry is unavailable, the viewport shows the reason and the Compatibility recovery path. | Unaffected. |
| Context loss or no-frame GL watchdog | **Native software 3D** keeps a valid scene visible during context recovery. The watchdog ends the retry if another GPU frame cannot be produced. | Unaffected. |
| Prior GPU crash / aborted startup | `gpu_startup_pending.json` forces **Software 3D** on next launch with a recovery banner while preserving the saved preference for retry/reset. | Unaffected. |
| Corrupt `viewport_preferences.json` or unknown enum/adapter | Logs `LastLoadWarning` and falls back to safe defaults (`Compatibility` 3D, `Classic` 2D, system default adapter). | Unaffected. |
| Missing, partial, or mismatched run geometry identity | Tracks are excluded from 3D overlay with an explicit reason (mixed batch counts shown); raw event inspection stays available. | Unaffected; spectra and checkpoints remain valid. |
| Invalid draft or late response after Cancel | Scope + generation reject stale responses; invalid drafts suppress mesh contours while keeping editing usable. | Committed setup unchanged. |
| Offline start (no network) | Uses bundled `data\`, `engine\`, and `engine\data\` exclusively; zero network calls required. | Unaffected. |
| Optional Qt inspector absent | No Qt dependency exists in the base package. | Unaffected. |

## Troubleshooting

1. **Check live diagnostics:** open **Help → Diagnostics → Renderer diagnostics…** (or **View → Appearance → Renderer preferences…**) and use **Copy diagnostics** to inspect the active 3D mode, requested vs actual adapter, GL/GLSL version, preferences path, and any recovery/load warning.
2. **Stuck in Software 3D after a crash:** read the amber recovery banner in Renderer preferences. For Classic, click **Load Compatibility defaults**, save, and restart. To retry GPU after a clean exit, confirm the crash marker `gpu_startup_pending.json` in the profile directory has cleared, then restart with Auto or GPU selected.
3. **Native 3D geometry unavailable or 2D local preview:** confirm `engine\g4_geometry_export.exe` and `engine\G4global.dll` exist under the application directory. Check the applicable `GS_SCENE_PROVIDER_3D` or `GS_SCENE_PROVIDER_2D` override. To open the Classic 3D reference, select **Compatibility** in Renderer preferences and restart.
4. **Slow software 3D orbit on dense traces:** CPU software rendering is a correctness/recovery path, not a dense-orbit target. Reduce visible track count or switch back to `Compatibility` (`GS_3D_BACKEND=classic`) on hardware where OpenGL ES / ANGLE is unavailable.
5. **Wrong adapter selected on hybrid GPU laptops:** set **Preferred graphics adapter** in Renderer preferences (or `GS_3D_ADAPTER=Intel` / `GS_3D_ADAPTER=NVIDIA`) and restart.

## Local Rollback Procedures

### Pre-retirement state (current `1.0.0-alpha.9` candidate)

1. **Switch back to Compatibility 3D (restart required) or Classic 2D (no restart):** open **View → Appearance → Renderer preferences…**, choose **Compatibility (Classic reference)** under **3D Events & Geometry**, click **Save preferences**, and restart GammaSandbox. Turn **Vector schematic** off in Main or Setup (no restart needed).
2. **Session override:** launch with `GS_3D_BACKEND=classic` and `GS_2D_BACKEND=classic` (and optionally `GS_SCENE_PROVIDER_2D=0`, `GS_SCENE_PROVIDER_3D=0`).
3. **Reset to Compatibility:** choose **Load Compatibility defaults** in Renderer preferences, save, and restart. To restore first-launch Auto 3D and Vector 2D, choose those values or exit GammaSandbox and remove `viewport_preferences.json` from the profile directory.
4. **Full revision rollback:** `skia-baseline-816e316e` points to `816e316e2865f242a91c3de334990ad9a62012aa`. From the primary checkout, create an independent checkout with `git worktree add --detach <recovery-path> skia-baseline-816e316e` and follow that revision's build instructions. The verified recovery rebuild used .NET SDK `11.0.101` targeting `net10.0`, Visual Studio 18 with MSVC `19.52.37032.0`, Windows SDK `10.0.26100.0`, and Geant4 `11.4.3` MT. The detailed recipe and prior recovery hashes are retained with the local release evidence if available. The older `alpha.5` installer had unverified provenance against the tag.

### Post-retirement state (future, after guard migration & duplicate removal)

1. **Driver or GL failure:** launch with `GS_3D_BACKEND=software` (shared Native Software 3D using the same `NativeGeometryScene`, dimensions, and matched run-identity rules) and keep Vector 2D enabled.
2. **Missing/failing geometry helper:** rely on the retained local analytical preview for 2D/3D geometry inspection; acquisition continues through `g4_worker_nai.exe`.
3. **Broader renderer regression:** rebuild and launch the tagged Skia baseline using the full revision rollback procedure above.

## Development Records

Use the active checkout for future Stage V and Q work. The optional local folder `artifacts/release-evidence/` retains the historical development plans, release verification reports, package hashes, recovery instructions, and source recovery bundles. Its `README.md` describes the retained files, and the records include their original execution paths for provenance. This folder is ignored by Git and is independent of the application build and installer.

Before public distribution, review the exact packaged components and datasets against `THIRD-PARTY-NOTICES.txt`, including G4EMLOW 8.8 and CLHEP, and complete the outstanding Stage 11 qualification checks.
