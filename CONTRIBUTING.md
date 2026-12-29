# Contributing to GammaSandbox

Thank you for your interest in contributing to GammaSandbox! GammaSandbox is an open-source research and educational virtual laboratory developed at DOST-PNRI.

## Ways to Contribute

- **Bug reports & usability feedback:** Open an issue using the bug report template, including GammaSandbox version, OS/GPU, detector/source setup (or an exported `.gsx.json` file), and any relevant lines from **Worker Logs** (check logs for local paths before sharing).
- **Example models & documentation:** Submit `.gsx.json` educational setups, teaching guides, or documentation fixes.
- **Code & physics enhancements:** Open an issue before large physics, geometry, or IPC changes to align on design, provenance, and regression coverage.

## Local Development Setup

### Prerequisites (Windows 11 x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/) (tested with .NET SDK 11.0.101 targeting `net10.0`)
- Visual Studio 2022 or 2026 with MSVC C++17 x64 build tools and CMake 3.20+
- Geant4 11.4.3 built with Multi-Threading (MT) enabled in Release configuration, plus datasets `G4EMLOW 8.8`, `G4ENSDFSTATE 3.0`, `PhotonEvaporation 6.1.2`, and `RadioactiveDecay 6.1.2`
- Python 3 (for source guards and reproducibility scripts)
- Optional: Inno Setup 6 (for building the Windows installer)

### Build & Run
```powershell
# 1. Build the headless native Geant4 worker and geometry exporter
$env:GEANT4_DIR = "C:\Custom\Geant4"   # directory containing install\
cmd /c GammaSandbox\native\g4_worker_nai\build.bat

# 2. Restore and build the desktop app
dotnet restore GammaSandbox.slnx
dotnet build GammaSandbox\GammaSandbox.csproj -c Release

# 3. Launch with native 3D + vector 2D viewports
dotnet run --project GammaSandbox --launch-profile "GPU and Vector"
```

## Verification Before Submitting a Pull Request

Run the checks relevant to your change (native tests require the built worker and Geant4 environment):

```powershell
py -3 tests\DetectorLibraryRegression\source_guards.py
ctest --test-dir GammaSandbox\native\g4_worker_nai\build -C Release --output-on-failure
dotnet build GammaSandbox\GammaSandbox.csproj -c Release
```

Also run the affected regression project(s) under `tests/` (see [README.md](README.md#verification-and-regression-tests)). Do not regenerate `tests/DetectorLibraryRegression/baseline/` hashes or baselines unless an intentional, reviewed change requires it.

## Licensing & Third-Party Code

By submitting a pull request, you agree that your contributions to GammaSandbox are licensed under the [MIT License](LICENSE). Do not introduce GPL-only or non-redistributable code/data into the core MIT-licensed source tree without explicit discussion. Please avoid committing local user paths, credentials, generated build artifacts, or large binary spectra.

## Generative AI Disclosure

As noted in the README and manuscript, portions of GammaSandbox were developed iteratively with generative AI assistance around defined detector models, scoring rules, and automated verification tests. Contributors using AI tools should carefully review, test, and take responsibility for any submitted changes.
