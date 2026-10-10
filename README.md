# GammaSandbox — MCA Gamma-Ray Spectroscopy & 3D Simulation Platform

**GammaSandbox** is a high-performance desktop application for gamma-ray spectrometry simulation, detector modeling, and multi-channel analyzer (MCA) analysis. It combines a modern **Avalonia 11 (.NET 10)** desktop interface with a high-throughput, multi-threaded **headless native C++ Geant4 engine (`g4_worker_nai`)**.

---

## 🌟 Key Architecture & Capabilities

### 1. Headless Native Geant4 Monte Carlo Engine
- **Decoupled Architecture**: High-speed native C++ worker (`g4_worker_nai`) runs headless without Qt6 or OpenGL runtime dependencies, communicating with the GUI via structured JSON IPC.
- **Multi-Threaded Particle Transport**: Scales across CPU worker threads (OpenMP/G4TaskRunManager).
- **Comprehensive Physics Modeling**: Standard EM physics list including photoelectric absorption, Compton scattering, pair production, Rayleigh scattering, electron ionization, and bremsstrahlung.
- **Parameterized Detectors**:
  - Solid Cylinders (NaI:Tl, LaBr₃:Ce, BGO, Plastic, etc.)
  - Well-Type Counters (re-entrant cavity with inner reflective liners)
  - Closed-End Coaxial HPGe (inner borehole, inner/outer dead layers)
- **Volumetric Containers & Sample Matrices**:
  - Point / Thin Disk Sources
  - Cylindrical Scintillation Vials (with water, organic, or air matrices)
  - Marinelli Beakers (re-entrant beaker mantle wrapping around the detector)

### 2. Prototype 3D Particle Trajectory & Geometry Display
- **Zero Heavy 3D Engine Dependencies**: No Helix Toolkit, OpenTK, or native GPU driver bindings. Built directly in pure C# using standard **3D-to-2D perspective projection** (`System.Numerics.Matrix4x4` and `Vector3`) rendered onto Avalonia's vector `DrawingContext`.
- **Interactive Navigation**: Orbit (left drag), Pan (right drag), Zoom (wheel), and Reset (double-click).
- **Camera View Presets**: Isometric, Top (XY), Side (XZ), Front (YZ).
- **Physical Particle Color Coding**:
  - **Gamma / Photon ($\gamma$)**: Vibrant Emerald Green
  - **Electron / Beta ($e^-$)**: Coral Red
  - **Positron ($e^+$)**: Sky Blue
  - **Alpha / Heavy Ion ($\alpha$)**: Amber
- **Energy Deposition Hits**: Real-time interaction markers scaled by $\sqrt{E_{\text{dep}}}$ showing Compton scatters, photoelectric absorption, and pair production events.
- **Event Scrubbing & Filtering**: Step through individual events (`◀ Prev`, `Next ▶`) or overlay all recorded events simultaneously, with optional filtering for detector-interacting events.

### 3. Decoupled Real-Time Energy Resolution Broadening
- Convolves raw Monte Carlo physical energy deposition histograms in real-time on the C# side using empirical three-parameter resolution models:
  $$\text{FWHM}(E) = a + b \sqrt{\max(0, E + c E^2)}$$
- Adjust resolution parameters on the fly without re-running CPU-intensive Monte Carlo simulations.

### 4. Quantitative ROI Spectrometry & Peak Fitting
- Automated peak identification and manual region-of-interest (ROI) integration.
- Gross counts, linear background subtraction, net peak area with Poisson uncertainty ($\pm \sigma$), centroid energy, and experimental FWHM resolution.
- Scaled physical count rate (CPS) calculation based on initial activity $A_0$, elapsed cooling time $t_{\text{cool}}$, and live acquisition time $T_{\text{live}}$.
- CSV export for spectra and quantitative ROI spectrometry reports.

---

## 📁 Repository Structure

```
GammaSandbox/
├── GammaSandbox.slnx                     # Visual Studio Solution
├── .gitignore                            # Source control ignore rules
├── README.md                             # Documentation
└── GammaSandbox/                         # Main Application Project
    ├── GammaSandbox.csproj               # .NET 10 project definition
    ├── App.axaml / App.axaml.cs          # Avalonia Application
    ├── MainWindow.axaml / .cs            # Main Window & View Switcher
    ├── Program.cs                        # Entry Point & Verification Suite
    ├── Models/
    │   └── SimulationModels.cs           # Physics, Trajectory, and ROI Models
    ├── Services/
    │   ├── Geant4SimulationService.cs    # Headless C++ Worker IPC Runner
    │   └── RadionuclideLibraryService.cs # Decay data & peak libraries
    ├── ViewModels/
    │   └── MainViewModel.cs              # Reactive UI ViewModel
    ├── Views/
    │   ├── DetectorSchematicControl.cs   # 2D Geometry Schematic Canvas
    │   └── EventDisplay3DControl.cs      # 3D Particle Trajectory & Geometry Viewport
    ├── data/
    │   └── radionuclides.json            # Standard radionuclide decay data
    └── native/
        └── g4_worker_nai/                # Headless Geant4 Native C++ Worker
            ├── CMakeLists.txt            # Native CMake build definition
            ├── build.bat                 # MSVC compilation batch script
            ├── main.cc                   # C++ main entry point
            ├── include/                  # C++ headers
            └── src/                      # C++ implementations
```

---

## 🛠️ Building & Running

### Prerequisites
- **.NET 10 SDK** (or .NET 9+)
- **CMake** (v3.20+)
- **MSVC 2022 / 2026** (C++17 or C++20 support)
- **Geant4** (v11.2+, Multi-Threaded, Release build)

### 1. Build Native Geant4 Worker
```cmd
cd GammaSandbox\native\g4_worker_nai
build.bat
```
This generates the headless worker executable at `native\g4_worker_nai\build\Release\g4_worker_nai.exe`.

### 2. Build & Launch GUI
```cmd
dotnet build
dotnet run
```

### 3. Run Automated Verification Test Suite
GammaSandbox includes an automated end-to-end IPC and physics validation suite covering radionuclide decay, coaxial HPGe, BGO, well counter geometry, continuous acquisition, and 3D trajectory recording:
```cmd
dotnet run -- --test-ipc
```

---

## 📜 License
Licensed under the MIT License.
