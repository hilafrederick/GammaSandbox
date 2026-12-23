# Geometry export package version 1

Run `g4_geometry_export REQUEST.json NEW_OUTPUT_DIRECTORY` from a process with the Geant4 runtime libraries available. Create a private parent for each request and pass a new child path. The helper owns that child for one invocation. It closes both files, renames `meshes.bin.part` to `meshes.bin`, then renames `manifest.json.part` to `manifest.json` in the same directory. A consumer should require a successful exit and the manifest. Discard a directory left by an interrupted process. An existing output directory is rejected without opening its contents.

Exit 0 means the package is available. Inspect coverage before using it. A nonzero exit can include a JSON diagnostic on stderr with `code: "exportFailed"` and `message`.

## Request schema

| JSON member | Type and meaning |
| --- | --- |
| `schemaVersion`, `canonicalSchemaVersion` | Integer `1` |
| `requestId` | 1–128 ASCII letters, digits, hyphens or underscores. The managed encoder uses a GUID. |
| `requestDigest` | 64 uppercase hexadecimal digits from the Stage 01 canonical digest |
| `geometry` | Object with `detector`, `source`, `environment` and `custom_materials`. Native names and defaults follow `SimConfig`. The producer excludes run settings, acquisition clocks, checkpoints, seeds and output filenames. |
| `tessellation` | Object with `profileName` (1–64 ASCII letters, digits, hyphens or underscores), `rotationSteps` (integer 8–192), `includeBoundaryEdges` (Boolean) and `chordToleranceMm` (positive number) |

The managed encoder derives the Stage 01 digest and worker-equivalent geometry inputs from the same configuration. The helper echoes the digest, a correlation field supplied by the caller. It also computes `nativeInputDigest` over the normalized encoding of the actual `geometry` object. A request cache must distinguish native input changes that can share a Stage 01 digest. The chord tolerance records the caller's policy. Geant4 uses rotation steps for subdivision and provides no general chord error bound for arbitrary Booleans.

Requests are UTF-8 JSON. The reader rejects duplicate keys, invalid UTF-8, unpaired surrogates, trailing input and nonfinite numbers. Limits are 1 MiB of input, nesting depth 24, 80,000 JSON nodes and 4,096 UTF-8 bytes per decoded string.

## Manifest schema

| JSON member | Type and meaning |
| --- | --- |
| `schemaVersion`, `canonicalSchemaVersion`, `descriptorVersion` | Integer `1` |
| `requestId`, `requestDigest`, `tessellation` | Values from the validated request |
| `geometryBuild`, `exporterVersion`, `toolkitVersion` | Strings identifying geometry sources, exporter contract and the Geant4 build |
| `physicalDigest`, `nativeInputDigest` | 64-digit uppercase SHA-256 strings |
| `physicalCoverage`, `coverage` | `complete` or `partial`. Physical coverage concerns analytic shapes and source regions. Package coverage also requires meshes for every placement. |
| `lengthUnit`, `angleUnit`, `axes` | `mm`, `rad`, `rightHandedXYZ_ZUp` |
| `transformConvention` | `columnVector_localToParent_RpPlusT_rowMajorStorage` |
| `placementCount`, `meshCount` | Nonnegative integer record counts. The placement cap is 4,096 and the hierarchy depth cap is 64. |
| `boundsMm` | World bounds as `min` and `max` XYZ arrays |
| `binary` | Object with `file: "meshes.bin"`, `byteOrder: "little"` and integral `byteLength` up to 64 MiB |
| `meshes` | Array of mesh records, defined below |
| `parts` | Array grouped by `id` (semantic part ID), `placementIds`, `analyticComplete` and `meshComplete` |
| `descriptor` | Object with `descriptorVersion`, units, physical `coverage`, `placements` and `emissionRegions` |
| `warnings` | Diagnostic objects. Part-specific diagnostics carry `placementId`. A mesh retry records `code: "booleanMeshRetessellated"` and actual `rotationSteps`. |

The manifest is limited to 32 MiB. A consumer checks supported schema, request ID, digest, expected versions, buffer alignment, byte lengths, count caps, indices, finite coordinates and placement and part references before accepting the package. Scope and generation still govern which consumer may use the response.

### Placement, shape and emission records

Each placement has `id`, nullable `parentId`, `daughterIds`, original `name`, integral `copyNumber`, `semanticPartId`, `objectId` (empty when unavailable), `role`, `sensitive`, `setupFieldId` (empty when unmapped), `classification`, `provenance`, `analyticComplete`, `shape`, `material`, `localTransform`, `worldTransform`, `localBoundsMm`, `worldBoundsMm`, nullable `meshId` and `meshStatus`. If unavailable it has `meshReason`. Otherwise it records `meshRotationSteps` and `degenerateTrianglesSkipped`. Bounds of rotated placements conservatively enclose transformed local bounds. Each transform uses a nine-element rotation array and `translationMm` as XYZ. Repeated logical volumes get separate paths. Each path component encodes a native name or custom object ID, copy number and sibling occurrence number. Replicas and parameterizations fail explicitly.

Shapes serialize constructed parameters. `box` supplies half-lengths. `tube` supplies height, inside/outside radii and azimuth interval. `cone` supplies height, inside/outside radii at each end and azimuth interval. `sphere` supplies radii, azimuth and polar intervals. `polycone` supplies `[z, innerRadius, outerRadius]` planes and azimuth. Supported Geant4 Boolean nodes have `left` and `right` shape operands. A `transformed` node has its child-to-parent transform and `operand`. An unsupported node gives `nativeType` and changes physical coverage to `partial`. Use daughter IDs to exclude daughter-owned material from a parent's material section. The material includes density in g/cm³, temperature in K, pressure in Pa, element mass fractions, atomic masses and isotope abundances.

Emission records give `kind` (`point`, `disk`, `cylinder` or `annulus`), `semanticPartId`, `classification`, `provenance`, `centerMm`, `normal`, `innerRadiusMm`, `radiusMm` and `heightMm`. A disk has zero height, including the Type M interface. Event starts are recorded separately by acquisition.

The physical fingerprint hashes the versioned descriptor including material and ownership, with placements and daughter references sorted by ID. Diagnostic names, UI field mapping, provenance text, derived transforms and bounds, and semantic group keys are stripped from placements. Mesh data is excluded. The canonical encoder writes UTF-8 JSON with sorted object keys, normalized signed zero, finite numbers in scientific notation with 16 digits after the decimal or decimal integer notation for exact integers within ±(2^53−1), and no insignificant whitespace. Array order is significant except where explicitly sorted. Compatibility requires matching descriptor semantics and the recorded geometry and toolkit versions. A partial physical descriptor cannot certify a match.

### Binary mesh records

For each mesh the manifest stores `id`, actual `rotationSteps`, `degenerateTrianglesSkipped` and the three ranges below. A Boolean that returns null from `GetPolyhedron()` may be retried at requested +1, +2, +4, +8 or +16 steps. Analytic data and the physical digest are unaffected by the retry.

| Range | `format` | `strideBytes` | One element |
| --- | --- | --- | --- |
| `vertices` | `float32x3PositionMm_float32x3Normal` | 24 | Six IEEE 754 float32 values. Local XYZ and then normal XYZ. |
| `triangles` | `uint32x3Triangle` | 12 | Three zero-based vertex indices in facet winding |
| `edges` | `uint8TriangleEdgeMask` | 1 | Bits 0–2 for edges 0→1, 1→2, 2→0. The added diagonal within a quad is hidden. |

Every range gives `offsetBytes`, `count`, `strideBytes`, `byteLength` and `format`. Counts and offsets are nonnegative integers. Vertex and index ranges start at multiples of four with zero-filled padding. The ingestion caps are 500,000 native vertices and 250,000 native facets per mesh. The exporter copies borrowed polyhedron data before geometry cleanup.
