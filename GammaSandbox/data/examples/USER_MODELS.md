# Sharing GammaSandbox models

The files beside this guide are exported GammaSandbox models you can open, edit, and share.

| Starter | What it changes |
| --- | --- |
| [detector-nai.gsx.json](detector-nai.gsx.json) | A cylindrical NaI(Tl) detector with a 70 mm crystal diameter. |
| [source-cs137.gsx.json](source-cs137.gsx.json) | An 18.5 kBq Cs-137 disk source with a 25 mm standoff. |
| [environment-shield.gsx.json](environment-shield.gsx.json) | An open-air setup with an offset rectangular shield panel and its bundled borated polyethylene material. |

## Export, edit, import, and share

1. Configure your model in **Experiment Setup**. Open **User Templates → Save Current as Template…**, select the scope, and enter a name. Add a description, author, and comma-separated tags to help others understand the model.
2. Select the library entry and choose **Export Selected…**. Save it as `.gsx.json`. **File → Save Setup Template…** and the scoped **Save … Template…** buttons also export directly to a file.
3. To edit a file by hand, make a copy and use a plain-text editor. Keep the schema fields and the sections for your chosen scope. Edit numeric parameters such as `DetectorRadiusMm`, `StandoffDistanceMm`, or an environment object's `XMm`. Use JSON numbers with decimal points and save as UTF-8. Give independently maintained models distinct names and IDs.
4. Choose **Import to Library…** in Experiment Setup to add a validated local copy. Select the model under **User Templates** on its matching tab and click **Apply**. Resolve any material conflicts, check the geometry preview, then click **Save** to commit or **Cancel** to discard changes to the working setup and its materials. Import saves the library entry immediately.
5. Share the exported file. A recipient can import it for reuse, choose **File → Load Setup Template…**, or drag a single `.gsx.json` file from Explorer onto GammaSandbox. Dropping it on the main window applies it to the current setup. Dropping it on Experiment Setup buffers the changes until Save. Stop acquisition or simulation before applying a model.

You can also pass one file path at startup. Quote paths that contain spaces.

```text
GammaSandbox.exe "C:\Shared Models\detector-nai.gsx.json"
```

For legacy detector configuration JSON, use **File → Load Setup Template…**, **Load Detector Template…** on the Detector tab, or **Import to Library…** to convert it.

## Template library and schema

Use **Open Folder** to find the library. The default installed path is `%APPDATA%\GammaSandbox\templates`. Portable mode uses `config\templates` beside `GammaSandbox.exe` when a sibling `config` directory exists. The library reads versioned `.json` and `.gsx.json` files in subfolders. Click **Refresh** after copying or editing files there. The shipped examples are in `data\examples` beside the executable.

The current format has `"Schema": "gammasandbox.setup_template"` and `"SchemaVersion": 1`. `Id` identifies the template, and `Name`, `Description`, `Author`, and `Tags` describe it. `Tags` is a JSON array of strings. `Scope` determines which settings Apply replaces.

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
