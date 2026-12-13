# Sharing GammaSandbox models

The files beside this guide are exported GammaSandbox models you can open, edit, and share.

| Starter | What it changes |
| --- | --- |
| [detector-nai.gsx.json](detector-nai.gsx.json) | A cylindrical NaI(Tl) detector with a 70 mm crystal diameter. |
| [source-cs137.gsx.json](source-cs137.gsx.json) | An 18.5 kBq Cs-137 disk source with a 25 mm standoff. |
| [environment-shield.gsx.json](environment-shield.gsx.json) | An open-air setup with an offset rectangular shield panel and its bundled borated polyethylene material. |

## Export, edit, import, and share

1. In **Experiment Setup**, use **User Templates → Save draft as…** to save a library copy. On narrow windows, look under **Templates → More…**. The scope starts on the current section. You can switch to any section or **Full Setup**. Enter a name and optional description, author and comma-separated tags.
2. In **Manage…**, select a library entry and choose **Export selected…** to share a `.gsx.json` file. **Save draft to file…** writes directly from Setup. **File → Save setup file as…** uses the committed experiment.
3. To edit a file by hand, make a copy and use a plain-text editor. Keep the schema fields and the sections for your chosen scope. Edit numeric parameters such as `DetectorRadiusMm`, `StandoffDistanceMm`, or an environment object's `XMm`. Use JSON numbers with decimal points and save as UTF-8. Give independently maintained models distinct names and IDs.
4. Use **Manage… → Import to library…** to add a validated copy. Search by name, author, tag, path or material and filter by scope. **Open file into draft…** skips the library. Choose the scope that matches the file.
5. Select **Review…** to compare a library entry with your draft. A full setup can change all sections from any tab. Resolve material conflicts, check any fitted standoff and choose **Use in draft**. Review the live impact in the footer. **Save** commits the draft after validation and any result-loss review. **Cancel** discards draft edits. Library saves, imports, renames, deletions and exports take effect immediately and survive Cancel.
6. Share a single `.gsx.json` file. Dropping it on Experiment Setup opens a draft review. Dropping it on the main window, using **File → Open setup file…** or opening it at startup offers **Apply to current setup**. Stop acquisition or simulation before applying a model.

When two materials share an ID but differ in composition or density, **Import Copy** gives the incoming definition a new ID. Check the reassigned components and percentages in the review. **Keep Existing** uses the current definition. **Overwrite** replaces it wherever the ID is used. Cancelling the decision keeps your current assignments. Exporting results during a loss review leaves the decision open.

You can also pass one file path at startup. Quote paths that contain spaces.

```text
GammaSandbox.exe "C:\Shared Models\detector-nai.gsx.json"
```

On the Detector tab, **Save legacy detector JSON…** and **Open legacy detector JSON…** preserve the older detector format, including in-well placement. To convert a legacy detector to a scoped template, use **Import to library…**. Opening it through **Open file into draft…** with Detector selected uses the same scoped conversion and keeps the current source placement.

## Template library and schema

Use **Manage… → Open folder** to find the library. The default installed path is `%APPDATA%\GammaSandbox\templates`. Portable mode uses `config\templates` beside `GammaSandbox.exe` when a sibling `config` directory exists. The library reads versioned `.json` and `.gsx.json` files in subfolders. Use **Refresh** in the manager after copying or editing files there. Entries with duplicate IDs show their relative paths. Check the library issue count for unreadable files. The shipped examples are in `data\examples` beside the executable.

The current format has `"Schema": "gammasandbox.setup_template"` and `"SchemaVersion": 1`. `Id` identifies the template, and `Name`, `Description`, `Author`, and `Tags` describe it. `Tags` is a JSON array of strings. `Scope` determines which settings the template covers.

| Scope | Sections |
| --- | --- |
| `Detector` | Crystal, detector assembly, pose, and resolution in `Detector`. |
| `Source` | Emission, container, matrix, encapsulation, and pose in `Source`. |
| `Environment` | Shield, surroundings, and `CustomObjects` in `Environment`. |
| `Acquisition` | Timing, events, threading, and MCA settings in `Acquisition`. |
| `Physics` | Physics and decay timing in `Physics`. |
| `Materials` | Material definitions in `CustomMaterials`. |
| `FullSetup` | All five settings sections and the workspace's custom material definitions. |

## Units, coordinates, and geometry

- Dimensions and positions ending in `Mm` are in millimetres. Room distance and ceiling height ending in `M` are in metres. Angles ending in `Deg` are in degrees. Density ending in `Gcm3` is in g/cm³. Activity is in kBq, line and spectrum energies are in keV, source cooling time is in minutes, and source live time is in seconds.
- The unrotated detector faces local +Z. Its X/Y/Z offsets translate the assembly in world coordinates. The detector rotation applies tilt about Y followed by azimuth about Z. Source X/Y/Z offsets and rotation are relative to the detector frame. In front of the detector, standoff is measured along local +Z from its entrance window. For in-well placement it is measured from the bottom of the cavity.
- Custom environment objects are centred at their own world `XMm`, `YMm`, and `ZMm`. Their rotations use `Rz × Ry × Rx`. Cylinders, tubes, and cones extend along their local Z axis. Dimension fields give full lengths unless named as a radius. Check clearance with the actual detector, source, and other objects after applying.
- Detector `CrystalShape` values are `cylindrical` and `rectangular`. `Topology` values are `solid_cylinder`, `coaxial` (rear bore), and `well_type` (front well). Rectangular crystals use `solid_cylinder`, the solid topology identifier.
- Source geometry values are `point_disk`, `cylinder_vial`, and `marinelli`. The source can use radioactive decay, discrete photon lines, or a binned photon spectrum. In radioactive-decay templates, the active mixture is in `ActiveNuclides`. When editing activity by hand, update the enabled nuclide entry as well as the corresponding single-source editor value.
- Shield enclosure choices are `none`, `lead_castle`, and `graded_cave`. Surroundings choices are `open_atmosphere`, `vacuum_chamber`, and `counting_room`. Environment object shapes are `cylinder`, `tube`, `cone`, `sphere`, `box`, and `hollow_box`. A hollow box can be closed (`none`) or open at both local Z ends (`z_ends`).

## Materials

Use the material ID shown in the Materials tab or an exported model. Common built-in IDs include `G4_SODIUM_IODIDE` (NaI), `G4_Ge` (germanium), `G4_Al` (aluminum), `G4_Pb` (lead), `G4_Sn` (tin), `G4_Cu` (copper), `G4_CONCRETE`, `G4_WATER`, and `G4_POLYETHYLENE`. Keep the spelling of IDs when editing JSON.

A scoped export bundles the custom materials it references in the top-level `CustomMaterials` array. Each definition includes an `id`, `name`, `densityGcm3`, `category`, and `elements` with `elementSymbol` and `massFractionPercent` values. Use valid chemical symbols and mass percentages totalling 100. To use a bundled definition in a geometry field such as an object's `MaterialId`, use its `id`. When a workspace already has a different definition with the same ID, **Import Copy** keeps the local material and rewrites the incoming model's references to the imported copy.
