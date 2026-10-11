using Avalonia;
using System;
using System.Linq;

namespace GammaSandbox
{
    internal class Program
    {
        // Initialization code. Don't use any Avalonia, third-party APIs or any
        // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
        // yet and stuff might break.
        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--test-ipc")
            {
                Console.WriteLine("[IPC Test] Executing Geant4SimulationService end-to-end verification...");
                var service = new Services.Geant4SimulationService();
                service.ProgressChanged += (pct, el) => Console.WriteLine($"[IPC Progress] {pct:F1}% ({el:F2}s)");
                service.LogReceived += (msg) => { if (msg.StartsWith("[Geant4Service]")) Console.WriteLine(msg); };

                // 1. Test Mode A: Co-60 Cascade
                var co60Nuclide = Models.RadionuclideLibrary.GetById("Co-60");
                var config = new Models.SimulationConfig
                {
                    TotalEvents = 100_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Co-60",
                    Nuclide = co60Nuclide,
                    ActivityKBq = 37.0,
                    CoolingTimeSeconds = 0.0,
                    LiveTimeSeconds = 60.0,
                    StandoffDistanceMm = 10.0
                };

                var spectrum = service.RunSimulationAsync(config).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 1: Co-60] Succeeded! Total Events: {spectrum.Metadata.TotalEvents:N0}, Scored: {spectrum.TotalScoredEvents:N0}, Elapsed: {spectrum.Metadata.ElapsedSeconds:F2}s, Channels: {spectrum.Channels}");
                Console.WriteLine($" - Expected Decays (37 kBq, 60s): {spectrum.ExpectedDecays:N0}");
                Console.WriteLine($" - Scale Factor: {spectrum.ScaleFactor:E4}");
                Console.WriteLine($" - Scaled Physical Counts: {spectrum.TotalPhysicalCounts:N0} ({spectrum.TotalCPS:N1} CPS)");

                // 2. Test Mode B: In-116m Radioactive Ion Decay
                Console.WriteLine("\n[IPC Test 2: In-116m Ion Decay] Executing In-116m (Z=49, A=116, isomer 1)...");
                var in116Nuclide = Models.RadionuclideLibrary.GetById("In-116m");
                var in116Config = new Models.SimulationConfig
                {
                    TotalEvents = 20_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "In-116m",
                    Nuclide = in116Nuclide,
                    ActivityKBq = 50.0,
                    CoolingTimeSeconds = 30.0 * 60.0, // 30 min cooling
                    LiveTimeSeconds = 120.0,
                    StandoffDistanceMm = 5.0
                };
                var in116Spectrum = service.RunSimulationAsync(in116Config).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 2: In-116m] Succeeded! Scored: {in116Spectrum.TotalScoredEvents:N0} events");
                Console.WriteLine($" - Half-life: {in116Nuclide.HalfLifeDisplay}");
                Console.WriteLine($" - Activity at 30 min cooling: {in116Spectrum.CurrentActivityKBq:N2} kBq (Initial: 50.0 kBq)");
                Console.WriteLine($" - Expected Decays: {in116Spectrum.ExpectedDecays:N0}, Scaled Counts: {in116Spectrum.TotalPhysicalCounts:N0} ({in116Spectrum.TotalCPS:N1} CPS)");

                int ch417 = (int)Math.Round(416.9 / in116Spectrum.KeVPerChannel);
                int ch1097 = (int)Math.Round(1097.3 / in116Spectrum.KeVPerChannel);
                int ch1294 = (int)Math.Round(1293.6 / in116Spectrum.KeVPerChannel);
                Console.WriteLine($" - In-116m 416.9 keV (ch {ch417}): Smeared = {in116Spectrum.SmearedCounts[ch417]}, Raw = {in116Spectrum.RawCounts[ch417]}");
                Console.WriteLine($" - In-116m 1097.3 keV (ch {ch1097}): Smeared = {in116Spectrum.SmearedCounts[ch1097]}, Raw = {in116Spectrum.RawCounts[ch1097]}");
                Console.WriteLine($" - In-116m 1293.6 keV (ch {ch1294}): Smeared = {in116Spectrum.SmearedCounts[ch1294]}, Raw = {in116Spectrum.RawCounts[ch1294]}");

                // Test In-116m Automated ROI Seeding
                var in116Vm = new ViewModels.MainViewModel();
                int inIdx = in116Vm.Nuclides.ToList().FindIndex(n => n.Id.Equals("In116m", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("In-116m", StringComparison.OrdinalIgnoreCase));
                if (inIdx >= 0) in116Vm.SelectedNuclideIndex = inIdx;
                Console.WriteLine($" - In-116m ViewModel Seeded ROIs: {in116Vm.Rois.Count} target line(s)");
                foreach (var r in in116Vm.Rois)
                {
                    Console.WriteLine($"   * {r.Label}: [{r.LowerEnergyKeV:F1} - {r.UpperEnergyKeV:F1} keV], Centroid = {r.CentroidEnergyKeV:F1} keV, FWHM = {r.FwhmKeV:F1} keV");
                }

                // 3. Test HPGe detector preset with empirical coefficients
                // 3. Test HPGe coaxial detector topology with empirical coefficients
                Console.WriteLine("\n[IPC Test 3: HPGe Coaxial Topology] Executing Germanium coaxial simulation...");
                var hpgeConfig = new Models.SimulationConfig
                {
                    TotalEvents = 25_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Topology = "coaxial",
                    DetectorMaterial = "G4_Ge",
                    DetectorDensityGcm3 = 5.323,
                    DetectorRadiusMm = 30.0,
                    DetectorLengthMm = 60.0,
                    ReflectorThicknessMm = 0.0,
                    CasingThicknessMm = 0.8,
                    Coaxial = new Models.CoaxialConfig
                    {
                        CoreRadiusMm = 5.0,
                        CoreDepthMm = 50.0,
                        OuterDeadLayerMm = 0.7,
                        InnerDeadLayerMm = 0.3
                    },
                    ResolutionCoeffA = 0.000579606,
                    ResolutionCoeffB = 0.00077485,
                    ResolutionCoeffC = 0.814114194
                };
                var hpgeSpectrum = service.RunSimulationAsync(hpgeConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 3: HPGe] Succeeded! Detector: {hpgeSpectrum.Metadata.Detector}, Scored: {hpgeSpectrum.TotalScoredEvents:N0} events");

                int ch662 = (int)Math.Round(661.66 / hpgeSpectrum.KeVPerChannel);
                Console.WriteLine($" - HPGe empirical FWHM @ 662 keV: {hpgeSpectrum.FwhmKeV662:F2} keV ({hpgeSpectrum.ResolutionPct662:F2}%)");
                Console.WriteLine($" - HPGe peak channel {ch662} count = {hpgeSpectrum.SmearedCounts[ch662]} (Raw = {hpgeSpectrum.RawCounts[ch662]})");

                // 4. Test BGO Scintillator detector simulation & empirical resolution
                Console.WriteLine("\n[IPC Test 4: BGO Scintillator] Executing BGO simulation...");
                var bgoConfig = new Models.SimulationConfig
                {
                    TotalEvents = 20_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Topology = "solid_cylinder",
                    DetectorMaterial = "G4_BGO",
                    DetectorDensityGcm3 = 7.13,
                    DetectorRadiusMm = 25.4,
                    DetectorLengthMm = 50.8,
                    ReflectorThicknessMm = 0.5,
                    CasingThicknessMm = 0.8,
                    ResolutionCoeffA = 3.29456e-7,
                    ResolutionCoeffB = 0.00245,
                    ResolutionCoeffC = 699.73183
                };
                var bgoSpectrum = service.RunSimulationAsync(bgoConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 4: BGO] Succeeded! Detector: {bgoSpectrum.Metadata.Detector}, Scored: {bgoSpectrum.TotalScoredEvents:N0} events");
                Console.WriteLine($" - BGO empirical FWHM @ 662 keV: {bgoSpectrum.FwhmKeV662:F2} keV ({bgoSpectrum.ResolutionPct662:F2}%)");

                // 5. Test Well-Type NaI Counter (4π Geometry with source placed inside well cavity)
                Console.WriteLine("\n[IPC Test 5: Well-Type NaI 4π Counter] Executing 3\"x3\" well counter with sample inside well cavity...");
                var wellConfig = new Models.SimulationConfig
                {
                    TotalEvents = 25_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Topology = "well_type",
                    DetectorMaterial = "G4_SODIUM_IODIDE",
                    DetectorDensityGcm3 = 3.67,
                    DetectorRadiusMm = 38.1,
                    DetectorLengthMm = 76.2,
                    ReflectorThicknessMm = 0.5,
                    CasingThicknessMm = 0.8,
                    Well = new Models.WellConfig
                    {
                        RadiusMm = 8.5,
                        DepthMm = 39.0,
                        LinerThicknessMm = 0.5
                    },
                    SourceInWell = true,
                    StandoffDistanceMm = 1.0, // 1 mm above bottom of well cavity
                    ResolutionCoeffA = 0.0,
                    ResolutionCoeffB = 0.05599,
                    ResolutionCoeffC = 0.289452
                };
                var wellSpectrum = service.RunSimulationAsync(wellConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 5: Well-Type NaI] Succeeded! Detector: {wellSpectrum.Metadata.Detector}, Scored: {wellSpectrum.TotalScoredEvents:N0} events");
                Console.WriteLine($" - 4π Internal Cavity Absolute Detection Efficiency: {wellSpectrum.AbsoluteEfficiencyPct:F2}% (Total Events: {wellSpectrum.Metadata.TotalEvents:N0})");

                // 6. Test Volumetric Cylindrical Vial (Water Matrix on NaI 3"x3" Scintillator)
                Console.WriteLine("\n[IPC Test 6: Volumetric Water Vial] Executing 20 mL Water Vial on NaI(Tl)...");
                var vialConfig = new Models.SimulationConfig
                {
                    TotalEvents = 30_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    SourceGeometry = "cylinder_vial",
                    StandoffDistanceMm = 0.5,
                    Matrix = new Models.SourceMatrixConfig
                    {
                        Material = "G4_WATER",
                        DensityGcm3 = 1.00,
                        FillHeightMm = 45.0,
                        ContainerWallMm = 1.2
                    },
                    Vial = new Models.VialConfig
                    {
                        OuterRadiusMm = 14.0,
                        HeightMm = 60.0
                    },
                    Topology = "solid_cylinder",
                    DetectorMaterial = "G4_SODIUM_IODIDE",
                    DetectorRadiusMm = 38.1,
                    DetectorLengthMm = 76.2,
                    ReflectorThicknessMm = 0.5,
                    CasingThicknessMm = 0.8
                };
                var vialSpectrum = service.RunSimulationAsync(vialConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 6: Water Vial] Succeeded! Scored: {vialSpectrum.TotalScoredEvents:N0} events ({vialSpectrum.AbsoluteEfficiencyPct:F2}% efficiency)");

                // 7. Test Re-entrant Marinelli Beaker (500 mL Soil/Sediment Matrix on Coaxial HPGe)
                Console.WriteLine("\n[IPC Test 7: 500 mL Marinelli Beaker (Soil)] Executing Marinelli with Soil Matrix (SiO2, 1.50 g/cm³) on Coaxial HPGe...");
                var marConfig = new Models.SimulationConfig
                {
                    TotalEvents = 30_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    SourceGeometry = "marinelli",
                    StandoffDistanceMm = 1.0,
                    Matrix = new Models.SourceMatrixConfig
                    {
                        Material = "G4_SILICON_DIOXIDE",
                        DensityGcm3 = 1.50,
                        FillHeightMm = 95.0,
                        ContainerWallMm = 2.0
                    },
                    Marinelli = new Models.MarinelliConfig
                    {
                        OuterRadiusMm = 65.0,
                        TotalHeightMm = 105.0,
                        WellDepthMm = 70.0,
                        AnnularGapMm = 2.0
                    },
                    Topology = "coaxial",
                    DetectorMaterial = "G4_Ge",
                    DetectorDensityGcm3 = 5.323,
                    DetectorRadiusMm = 30.0,
                    DetectorLengthMm = 60.0,
                    CasingThicknessMm = 0.8,
                    Coaxial = new Models.CoaxialConfig
                    {
                        CoreRadiusMm = 5.0,
                        CoreDepthMm = 50.0,
                        OuterDeadLayerMm = 0.7,
                        InnerDeadLayerMm = 0.3
                    }
                };
                var marSpectrum = service.RunSimulationAsync(marConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 7: Marinelli Soil] Succeeded! Scored: {marSpectrum.TotalScoredEvents:N0} events ({marSpectrum.AbsoluteEfficiencyPct:F2}% efficiency)");

                // 8. Test Well Counter with Tube Vial inside Cavity
                Console.WriteLine("\n[IPC Test 8: Well Counter with Internal Tube Vial] Executing test tube vial in well cavity...");
                var wellVialConfig = new Models.SimulationConfig
                {
                    TotalEvents = 30_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    SourceGeometry = "cylinder_vial",
                    SourceInWell = true,
                    StandoffDistanceMm = 1.0,
                    Matrix = new Models.SourceMatrixConfig
                    {
                        Material = "G4_WATER",
                        DensityGcm3 = 1.00,
                        FillHeightMm = 35.0,
                        ContainerWallMm = 0.8
                    },
                    Vial = new Models.VialConfig
                    {
                        OuterRadiusMm = 7.5,
                        HeightMm = 75.0
                    },
                    Topology = "well_type",
                    DetectorMaterial = "G4_SODIUM_IODIDE",
                    DetectorRadiusMm = 38.1,
                    DetectorLengthMm = 76.2,
                    ReflectorThicknessMm = 0.5,
                    CasingThicknessMm = 0.8,
                    Well = new Models.WellConfig
                    {
                        RadiusMm = 8.5,
                        DepthMm = 39.0,
                        LinerThicknessMm = 0.5
                    }
                };
                var wellVialSpectrum = service.RunSimulationAsync(wellVialConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 8: Well Vial] Succeeded! Scored: {wellVialSpectrum.TotalScoredEvents:N0} events ({wellVialSpectrum.AbsoluteEfficiencyPct:F2}% efficiency)");

                // 9. Test all empirical resolution presets in real-time re-convolution
                Console.WriteLine("\n[Resolution Model Verification across Presets at 662 keV]:");
                var presets = ViewModels.MainViewModel.Presets;
                foreach (var p in presets)
                {
                    double fwhm = p.CalculateFwhmKeV(661.657);
                    double pct = p.CalculateResolutionPct(661.657);
                    Console.WriteLine($" • [{p.Topology,-14}] {p.Name,-34}: FWHM = {fwhm:F2} keV ({pct:F2}%)");

                    // Re-convolve on spectrum without Geant4
                    bgoSpectrum.ApplyResolutionBroadening(p.CoeffA, p.CoeffB, p.CoeffC);
                }

                // 7. Test ViewModel & CSV export
                var vm = new ViewModels.MainViewModel();
                Console.WriteLine($"\n[ViewModel Test] {vm.ThreadLoadText}");
                Console.WriteLine($" - Selected Nuclide: {vm.SelectedNuclide.DisplayName}");
                Console.WriteLine($" - Expected Decays: {vm.ExpectedDecaysText}");
                Console.WriteLine($" - Initial Preset Resolution Readout: {vm.ResolutionReadoutText}");

                // Switch to Well-Type preset (index 2)
                vm.SelectedPresetIndex = 2;
                Console.WriteLine($" - Switched to Preset 2 ({ViewModels.MainViewModel.Presets[2].Name}): Topology={vm.Topology}, IsWellType={vm.IsWellType}, SourceInWell={vm.SourceInWell}");

                // Switch to Coaxial HPGe preset (index 3)
                vm.SelectedPresetIndex = 3;
                Console.WriteLine($" - Switched to Preset 3 ({ViewModels.MainViewModel.Presets[3].Name}): Topology={vm.Topology}, IsCoaxial={vm.IsCoaxial}, CoreRadius={vm.CoaxialCoreRadiusMm}mm");

                typeof(ViewModels.MainViewModel).GetProperty("CurrentSpectrum", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(vm, wellSpectrum);

                string csv = vm.GenerateSpectrumCsv();
                var csvLines = csv.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                Console.WriteLine($"[CSV Export Test] Header sample:\n{string.Join("\n", csvLines.Take(15))}");
                Console.WriteLine($"[CSV Export Test] Total rows generated: {csvLines.Length}");

                // 10. Test Quantitative ROI Spectrometry & Automated Peak Finder
                Console.WriteLine("\n[IPC Test 10: Quantitative ROI Spectrometry & Peak Fitting]");
                var co60Peaks = spectrum.AutoFindPeaks(sensitivitySigma: 2.0, useSmeared: true);
                Console.WriteLine($" - AutoFindPeaks detected {co60Peaks.Count} peak(s) in Co-60 spectrum:");
                foreach (var pk in co60Peaks)
                {
                    Console.WriteLine($"   • [{pk.Id}] {pk.Label}: Centroid = {pk.CentroidEnergyKeV:F1} keV (ch {pk.CentroidChannel:F1}), " +
                                      $"FWHM = {pk.FwhmKeV:F1} keV ({pk.ResolutionPercent:F2}%), Gross = {pk.GrossCounts:N0}, " +
                                      $"Net = {pk.NetCounts:N0} ± {pk.NetCountsUncertainty:F0}, Physical Net = {pk.PhysicalNetCounts:N0} ({pk.NetCPS:F1} CPS)");
                }

                if (co60Peaks.Count < 2)
                {
                    throw new Exception($"Expected at least 2 photopeaks for Co-60, but found {co60Peaks.Count}!");
                }

                var pk1173 = co60Peaks.FirstOrDefault(p => Math.Abs(p.CentroidEnergyKeV - 1173.2) < 45.0);
                var pk1332 = co60Peaks.FirstOrDefault(p => Math.Abs(p.CentroidEnergyKeV - 1332.5) < 45.0);
                if (pk1173 == null || pk1332 == null)
                {
                    throw new Exception("Did not detect expected 1173.2 keV and 1332.5 keV photopeaks!");
                }
                Console.WriteLine($" ✓ Successfully validated Co-60 γ1 ({pk1173.CentroidEnergyKeV:F1} keV) and γ2 ({pk1332.CentroidEnergyKeV:F1} keV) photopeaks!");

                // Test manual ROI calculation on Cs-137
                Console.WriteLine("\nTesting manual ROI calculation on Cs-137 (600 - 720 keV)...");
                var cs137Roi = hpgeSpectrum.CalculateRoiByEnergy(600.0, 720.0, 3, useSmeared: true);
                Console.WriteLine($" - Cs-137 662 keV HPGe ROI: Centroid = {cs137Roi.CentroidEnergyKeV:F1} keV, FWHM = {cs137Roi.FwhmKeV:F2} keV, Net = {cs137Roi.NetCounts:N0} ± {cs137Roi.NetCountsUncertainty:F0}");

                // Test ViewModel ROI integration and Report Export
                Console.WriteLine("\nTesting ViewModel ROI Management & Analysis Report Generation...");
                vm.ClearRois();
                vm.RoiStartEnergyKeV = 1100.0;
                vm.RoiEndEnergyKeV = 1250.0;
                typeof(ViewModels.MainViewModel).GetProperty("CurrentSpectrum", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(vm, spectrum);
                vm.AddManualRoi();
                Console.WriteLine($" - Manual ROI added. Active count = {vm.Rois.Count}, HasRois = {vm.HasRois}, Summary = {vm.Rois[0].SummaryDisplay}");

                vm.AutoFindPeaks();
                Console.WriteLine($" - AutoFindPeaks via ViewModel populated {vm.Rois.Count} ROI(s).");

                string roiReportCsv = vm.GenerateRoiReportCsv();
                var reportLines = roiReportCsv.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                Console.WriteLine($"[ROI Report CSV Export Test] Header sample:\n{string.Join("\n", reportLines.Take(12))}");
                Console.WriteLine($"[ROI Report CSV Export Test] Total rows generated: {reportLines.Length}");

                // 8. Test Source Active Disk Radius parameterization
                Console.WriteLine("\n[IPC Test 8: Source Active Disk Radius] Testing disk radius = 6.0 mm...");
                var diskConfig = new Models.SimulationConfig
                {
                    TotalEvents = 20_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    SourceGeometry = "point_disk",
                    SourceDiskRadiusMm = 6.0,
                    StandoffDistanceMm = 10.0
                };
                var diskSpectrum = service.RunSimulationAsync(diskConfig).GetAwaiter().GetResult();
                Console.WriteLine($"[IPC Test 8] Succeeded! Disk Radius = 6.0 mm, Scored = {diskSpectrum.TotalScoredEvents:N0} hits");

                // 9. Test Continuous Acquisition Mode in MainViewModel
                Console.WriteLine("\n[IPC Test 9: Continuous Acquisition Mode] Executing live continuous acquisition test...");
                var contVm = new ViewModels.MainViewModel();
                contVm.ActivityKBq = 37.0;
                contVm.SourceDiskRadiusMm = 3.5;
                Console.WriteLine($" - Starting Continuous Acquisition... (CanEditParameters = {contVm.CanEditParameters})");
                var contTask = contVm.ToggleContinuousAcquisitionAsync();
                Console.WriteLine($" - Continuous Acquiring Active: {contVm.IsContinuousAcquiring}, ButtonText = '{contVm.ContinuousButtonText}', CanEditParameters = {contVm.CanEditParameters}");

                // Wait for at least one chunk to complete
                int waitMs = 0;
                while (contVm.CurrentSpectrum == null && waitMs < 4000)
                {
                    System.Threading.Thread.Sleep(100);
                    waitMs += 100;
                }
                System.Threading.Thread.Sleep(400);

                Console.WriteLine($" - Stopping Continuous Acquisition... Current Status: {contVm.StatusText}");
                contVm.ToggleContinuousAcquisitionAsync().GetAwaiter().GetResult();
                contTask.GetAwaiter().GetResult();

                Console.WriteLine($" - Continuous Stopped cleanly. Final Status: {contVm.StatusText}");
                Console.WriteLine($" - Accumulated Total Events = {contVm.CurrentSpectrum?.Metadata.TotalEvents:N0}, Scored = {contVm.CurrentSpectrum?.TotalScoredEvents:N0}, CPS = {contVm.CurrentSpectrum?.TotalCPS:F1}");

                // 11. Test Single Run Controls: Continue (+Events) and Detector Invalidation
                Console.WriteLine("\n[IPC Test 11: Single Run Controls & Detector Invalidation]");
                var controlVm = new ViewModels.MainViewModel();
                controlVm.TotalEvents = 10_000;
                Console.WriteLine(" - Executing initial run of 10,000 events...");
                controlVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (controlVm.CurrentSpectrum == null || controlVm.CurrentSpectrum.Metadata.TotalEvents != 10_000)
                {
                    throw new Exception("Initial run did not yield expected 10,000 events spectrum!");
                }
                Console.WriteLine($"   * Initial Run Completed: {controlVm.CurrentSpectrum.Metadata.TotalEvents:N0} events, {controlVm.CurrentSpectrum.TotalScoredEvents:N0} hits.");
                Console.WriteLine($"   * CanContinue = {controlVm.CanContinue}, CanAdjustResolution = {controlVm.CanAdjustResolution}, IsStale = {controlVm.IsSpectrumStale}");

                Console.WriteLine(" - Executing Continue (+Events) run with 10,000 additional events...");
                controlVm.RunSimulationAsync(isContinue: true).GetAwaiter().GetResult();
                if (controlVm.CurrentSpectrum.Metadata.TotalEvents != 20_000)
                {
                    throw new Exception($"Expected 20,000 total events after continue, but got {controlVm.CurrentSpectrum.Metadata.TotalEvents}!");
                }
                Console.WriteLine($"   * Continue Run Succeeded: Accumulated to {controlVm.CurrentSpectrum.Metadata.TotalEvents:N0} events, {controlVm.CurrentSpectrum.TotalScoredEvents:N0} hits.");

                Console.WriteLine(" - Testing Detector Geometry Invalidation on preset change (Switching to HPGe Preset 3)...");
                controlVm.SelectedPresetIndex = 3;
                if (!controlVm.IsSpectrumStale)
                {
                    throw new Exception("Expected IsSpectrumStale == true after changing detector preset!");
                }
                if (controlVm.CanAdjustResolution)
                {
                    throw new Exception("Expected CanAdjustResolution == false for stale spectrum!");
                }
                if (controlVm.CanContinue)
                {
                    throw new Exception("Expected CanContinue == false for stale spectrum!");
                }
                Console.WriteLine($"   ✓ Invalidation Confirmed: IsSpectrumStale = {controlVm.IsSpectrumStale}, CanAdjustResolution = {controlVm.CanAdjustResolution}, CanContinue = {controlVm.CanContinue}");

                Console.WriteLine(" - Testing Fresh Run clearing stale state...");
                controlVm.TotalEvents = 10_000;
                controlVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (controlVm.IsSpectrumStale || !controlVm.CanAdjustResolution)
                {
                    throw new Exception("Expected fresh run to clear stale state and re-enable resolution adjustment!");
                }
                Console.WriteLine($"   ✓ Stale State Cleared: IsSpectrumStale = {controlVm.IsSpectrumStale}, CanAdjustResolution = {controlVm.CanAdjustResolution}, Detector = {controlVm.CurrentSpectrum.Metadata.Detector}");

                // Test 3D Particle Trajectory Recording & Deserialization
                Console.WriteLine("\n[IPC Test: 3D Particle Trajectories] Executing trajectory verification...");
                var trajConfig = new Models.SimulationConfig
                {
                    TotalEvents = 1000,
                    Threads = 2,
                    Source = "Co-60",
                    RecordTrajectories = true,
                    MaxRecordedTrajectories = 15
                };
                var trajSpec = service.RunSimulationAsync(trajConfig).GetAwaiter().GetResult();
                int trajCount = trajSpec.Trajectories?.Count ?? 0;
                Console.WriteLine($" - Trajectories recorded count: {trajCount}");
                if (trajSpec.Trajectories != null && trajSpec.Trajectories.Count > 0)
                {
                    var first = trajSpec.Trajectories[0];
                    Console.WriteLine($"   * First Event #{first.EventId}: Edep = {first.TotalEdepKeV:F1} keV, Tracks = {first.Tracks.Count}");
                    foreach (var trk in first.Tracks.Take(3))
                    {
                        Console.WriteLine($"     > Track #{trk.TrackId} ({trk.Particle}, E0 = {trk.InitialEnergyKeV:F1} keV, Steps = {trk.Steps.Count})");
                    }
                }

                // Test 12: Preset Read-Only / Custom Editable Toggles
                Console.WriteLine("\n[IPC Test 12: Preset Read-Only & Custom Editing Toggles]");
                var toggleVm = new ViewModels.MainViewModel();
                
                // Detector presets
                toggleVm.SelectedPresetIndex = 0; // 3"x3" NaI
                if (toggleVm.IsCustomPreset) throw new Exception("Preset 0 should be read-only standard preset!");
                toggleVm.SelectedPresetIndex = 6; // Custom Solid Cylinder
                if (!toggleVm.IsCustomPreset) throw new Exception("Preset 6 should be editable custom preset!");
                toggleVm.SelectedPresetIndex = 7; // Custom Well Counter
                if (!toggleVm.IsCustomPreset) throw new Exception("Preset 7 should be editable custom preset!");
                toggleVm.SelectedPresetIndex = 8; // Custom Coaxial HPGe
                if (!toggleVm.IsCustomPreset) throw new Exception("Preset 8 should be editable custom preset!");
                toggleVm.SelectedPresetIndex = 1; // 2"x2" NaI
                if (toggleVm.IsCustomPreset) throw new Exception("Preset 1 should be read-only standard preset!");
                Console.WriteLine(" - Detector presets toggle IsCustomPreset cleanly (standard = read-only, custom = editable).");

                // Container presets
                toggleVm.SelectedContainerPresetIndex = 0; // Point / Disk
                if (toggleVm.IsCustomContainerPreset) throw new Exception("Container preset 0 should be read-only standard preset!");
                toggleVm.SelectedContainerPresetIndex = 1; // 20 mL Vial
                if (toggleVm.IsCustomContainerPreset) throw new Exception("Container preset 1 should be read-only standard preset!");
                toggleVm.SelectedContainerPresetIndex = 3; // 500 mL Marinelli
                if (toggleVm.IsCustomContainerPreset) throw new Exception("Container preset 3 should be read-only standard preset!");
                toggleVm.SelectedContainerPresetIndex = 6; // Custom Cylindrical Vial
                if (!toggleVm.IsCustomContainerPreset) throw new Exception("Container preset 6 should be editable custom preset!");
                toggleVm.SelectedContainerPresetIndex = 7; // Custom Marinelli Beaker
                if (!toggleVm.IsCustomContainerPreset) throw new Exception("Container preset 7 should be editable custom preset!");
                toggleVm.SelectedContainerPresetIndex = 4; // Marinelli Soil
                if (toggleVm.IsCustomContainerPreset) throw new Exception("Container preset 4 should be read-only standard preset!");
                Console.WriteLine(" - Container presets toggle IsCustomContainerPreset cleanly (standard = read-only, custom = editable).");

                Console.WriteLine("\n[ALL TESTS PASSED SUCCESSFULLY]");
                return;
            }

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        // Avalonia configuration, don't remove; also used by visual designer.
        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
    }
}
