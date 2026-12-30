# Contributing to GammaSandbox

Researchers, educators, students and developers are welcome to contribute.

- [Ask a question or report a bug](https://github.com/hilafrederick/GammaSandbox/issues/new/choose). Include the GammaSandbox version, steps to reproduce and any relevant setup or log details. Remove private paths and sensitive experiment details before sharing. Report security issues privately (see [SECURITY.md](SECURITY.md)).
- Share example `.gsx.json` models, teaching guides, detector reference data or documentation suggestions.
- For substantial physics, geometry or IPC changes, open an issue first to agree on scientific assumptions, provenance and regression coverage.

## Local Development Setup

### Prerequisites (Windows 11 x64)

- [.NET 10 SDK](https://dotnet.microsoft.com/) (tested with SDK 11.0.101 targeting `net10.0`).
- Visual Studio 2022 or 2026 with MSVC C++17 x64 build tools and CMake 3.20+.
- Geant4 11.4.3, Release configuration with multithreading enabled; datasets G4EMLOW 8.8, G4ENSDFSTATE 3.0, PhotonEvaporation 6.1.2 and RadioactiveDecay 6.1.2.
- Python 3 for source guards and reproducibility scripts; optional Inno Setup 6 for installer builds.

### Build and run

In PowerShell, from the repository root, substitute your Geant4 parent directory (the directory containing `install\bin\geant4.bat`) for the example:

```powershell
$env:GEANT4_DIR = 'C:\path\to\Geant4'
cmd /c GammaSandbox\native\g4_worker_nai\build.bat
dotnet restore GammaSandbox.slnx
dotnet build GammaSandbox\GammaSandbox.csproj -c Release
dotnet run --project GammaSandbox --launch-profile "GPU and Vector"
```

The native build produces `g4_worker_nai.exe` and `g4_geometry_export.exe` in `GammaSandbox\native\g4_worker_nai\build\Release\`. Set `CMAKE_EXE` or `CMAKE_GENERATOR` if needed. Use the `Classic Compatibility` launch profile for the reference Skia renderers.

### Build a release package

**Warning:** `build\build-release.bat` deletes the entire `dist\` folder in the checkout where it runs. Never run it over preserved manuscript-reference release artifacts; use a separate clean checkout.

```powershell
$env:KEEP_STAGING = '1'
cmd /c build\build-release.bat
```

The script builds native binaries, publishes self-contained `win-x64`, checks compiled Avalonia XAML, stages native runtime DLLs (excluding Qt/visualization DLLs), Geant4 datasets and notices, then compiles the installer. Setting `KEEP_STAGING=1` retains `dist\staging\` for manual portable ZIP packaging with a local `config\` directory. Follow the [rendering, packaging and recovery guide](docs/rendering-release-and-recovery.md).

## Verification Before Submitting a Pull Request

Run relevant tests from the repository root. Native checks require the configured Geant4 runtime, data and built worker.

```powershell
py -3 tests\DetectorLibraryRegression\source_guards.py
ctest --test-dir GammaSandbox\native\g4_worker_nai\build -C Release --output-on-failure
dotnet build GammaSandbox\GammaSandbox.csproj -c Release
```

Managed and native regression projects:

```powershell
dotnet run --project tests\AutoRoiRegression
dotnet run --project tests\CompositeFoilRegression
dotnet run --project tests\ContinuousRenderingRegression
dotnet run --project tests\CustomMaterialsRegression
dotnet run --project tests\DecayAcquisitionRegression
dotnet run --project tests\DecaySeriesRegression
dotnet run --project tests\DecayTimingRegression
dotnet run --project tests\DetectorLibraryRegression
dotnet run --project tests\EngineStartupRegression
dotnet run --project tests\EnvironmentCustomObjectsRegression
dotnet run --project tests\ExpectedLinesRegression
dotnet run --project tests\ExperimentSetupTransactionalRegression
dotnet run --project tests\ExtendedDecaySeriesRegression
# Use a new output directory for the geometry export regression.
$geometryOutput = Join-Path ([IO.Path]::GetTempPath()) ("GammaSandbox-geometry-" + [guid]::NewGuid())
dotnet run --project tests\GeometryExportRequestRegression -- $geometryOutput
dotnet run --project tests\PhotonPresetRegression
dotnet run --project tests\PhysicalAcquisitionRegression
dotnet run --project tests\PhysicsConfigurationRegression
dotnet run --project tests\ProjectionRegression
dotnet run --project tests\SceneContractRegression
dotnet run --project tests\SettingsAcquisitionRegression
dotnet run --project tests\SetupTemplateRegression
dotnet run --project tests\SourceStateSyncRegression
dotnet run --project tests\SpectrumPlaybackRegression
dotnet run --project tests\WorkerDiagnosticsRegression
```

Selected projects take `-- --native` (SettingsAcquisitionRegression, ContinuousRenderingRegression, PhysicalAcquisitionRegression, DecayAcquisitionRegression, DetectorLibraryRegression and PhysicsConfigurationRegression). CustomMaterialsRegression runs native resident-worker checks directly. The legacy 25-stage IPC suite remains available via `dotnet run --project GammaSandbox\GammaSandbox.csproj -- --test-ipc`.

See [scientific and verification documentation](docs/README.md). Record the actual software revision, worker and dataset versions, seeds, settings, pass/fail results and any unverified cases. Do not regenerate protected `tests/DetectorLibraryRegression/baseline/` hashes or baselines without an intentional, reviewed change.

## Licensing & AI Disclosure

Contributions to GammaSandbox project code are under the [MIT License](LICENSE). Discuss GPL-only or non-redistributable code/data before introducing it. Preserve dataset restrictions and [third-party notices](THIRD-PARTY-NOTICES.txt); avoid committing local paths, credentials and generated artifacts.

Portions of GammaSandbox were developed iteratively with generative AI assistance around defined detector models, scoring rules and automated verification tests. Contributors using AI tools must review, test and take responsibility for their submissions.
