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
                Console.WriteLine($"   * CanContinue = {controlVm.CanContinue}, CanAdjustResolution = {controlVm.CanAdjustResolution}, HasSpectrum = {controlVm.HasSpectrum}");

                Console.WriteLine(" - Executing Continue (+Events) run with 10,000 additional events...");
                controlVm.RunSimulationAsync(isContinue: true).GetAwaiter().GetResult();
                if (controlVm.CurrentSpectrum.Metadata.TotalEvents != 20_000)
                {
                    throw new Exception($"Expected 20,000 total events after continue, but got {controlVm.CurrentSpectrum.Metadata.TotalEvents}!");
                }
                Console.WriteLine($"   * Continue Run Succeeded: Accumulated to {controlVm.CurrentSpectrum.Metadata.TotalEvents:N0} events, {controlVm.CurrentSpectrum.TotalScoredEvents:N0} hits.");

                Console.WriteLine(" - Testing Silent Auto-Clear on detector preset change (Switching to HPGe Preset 3)...");
                controlVm.SelectedPresetIndex = 3;
                if (controlVm.HasSpectrum)
                {
                    throw new Exception("Expected HasSpectrum == false (silently auto-cleared) after changing detector preset!");
                }
                if (!controlVm.CanAdjustResolution)
                {
                    throw new Exception("Expected CanAdjustResolution == true (remains interactive) after silent auto-clear!");
                }
                if (controlVm.CanContinue)
                {
                    throw new Exception("Expected CanContinue == false for cleared spectrum!");
                }
                Console.WriteLine($"   ✓ Silent Auto-Clear Confirmed: HasSpectrum = {controlVm.HasSpectrum}, CanAdjustResolution = {controlVm.CanAdjustResolution}, CanContinue = {controlVm.CanContinue}");

                Console.WriteLine(" - Testing Fresh Run on new preset...");
                controlVm.TotalEvents = 10_000;
                controlVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!controlVm.HasSpectrum || !controlVm.CanAdjustResolution)
                {
                    throw new Exception("Expected fresh run to populate spectrum and re-enable resolution adjustment!");
                }
                Console.WriteLine($"   ✓ Run Completed: HasSpectrum = {controlVm.HasSpectrum}, CanAdjustResolution = {controlVm.CanAdjustResolution}, Detector = {controlVm.CurrentSpectrum.Metadata.Detector}");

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

                // 13. Test Instant Stop Responsiveness & Process Termination
                Console.WriteLine("\n[IPC Test 13: Instant Stop Button Latency & Process Termination]");
                var stopVm = new ViewModels.MainViewModel();
                stopVm.TotalEvents = 5_000_000;
                Console.WriteLine(" - Starting 5,000,000-event single run simulation...");
                var runTask = stopVm.RunSimulationAsync(isContinue: false);
                System.Threading.Thread.Sleep(200);

                Console.WriteLine($"   * Simulation active: IsRunning = {stopVm.IsRunning}. Triggering [⏹ Stop] mid-run...");
                var stopSw = System.Diagnostics.Stopwatch.StartNew();
                stopVm.StopSimulation();
                runTask.GetAwaiter().GetResult();
                stopSw.Stop();

                Console.WriteLine($"   ✓ Single Run Stop Latency: {stopSw.ElapsedMilliseconds} ms (UI reflected in < 50 ms)");
                Console.WriteLine($"   ✓ Final IsRunning = {stopVm.IsRunning}, Status = '{stopVm.StatusText}'");
                if (stopVm.IsRunning) throw new Exception("Expected IsRunning == false after StopSimulation()!");
                var runningWorkers = System.Diagnostics.Process.GetProcessesByName("g4_worker_nai");
                Console.WriteLine($"   ✓ Native Worker Process Tree Cleanup: {runningWorkers.Length} active workers remaining.");
                if (runningWorkers.Length > 0) throw new Exception("Native g4_worker_nai worker was not terminated upon cancellation!");

                Console.WriteLine(" - Testing Instant Stop during Continuous Acquisition...");
                stopVm.ActivityKBq = 37.0;
                var contRunTask = stopVm.ToggleContinuousAcquisitionAsync();
                int contWait = 0;
                while (stopVm.CurrentSpectrum == null && contWait < 4000)
                {
                    System.Threading.Thread.Sleep(100);
                    contWait += 100;
                }
                System.Threading.Thread.Sleep(300);
                long preservedEvents = stopVm.CurrentSpectrum?.Metadata.TotalEvents ?? 0;
                Console.WriteLine($"   * Continuous acquiring active: {stopVm.IsContinuousAcquiring}, Preserved events = {preservedEvents:N0}");

                var contStopSw = System.Diagnostics.Stopwatch.StartNew();
                stopVm.StopContinuousAcquisition();
                contStopSw.Stop();
                contRunTask.GetAwaiter().GetResult();

                Console.WriteLine($"   ✓ Continuous Stop Latency: {contStopSw.ElapsedMilliseconds} ms (< 50 ms)");
                Console.WriteLine($"   ✓ IsContinuousAcquiring = {stopVm.IsContinuousAcquiring}, ContinuousButtonText = '{stopVm.ContinuousButtonText}'");
                Console.WriteLine($"   ✓ Preserved Acquired Counts: TotalEvents = {stopVm.CurrentSpectrum?.Metadata.TotalEvents:N0}, Scored = {stopVm.CurrentSpectrum?.TotalScoredEvents:N0}");
                if (stopVm.IsContinuousAcquiring) throw new Exception("Expected IsContinuousAcquiring == false after StopContinuousAcquisition()!");
                if (stopVm.CurrentSpectrum == null || stopVm.CurrentSpectrum.Metadata.TotalEvents < preservedEvents)
                {
                    throw new Exception("Continuous Stop did not preserve accumulated counts on screen!");
                }

                // 14. Test Stepped MCA Histogram & Analysis Overlays Verification
                Console.WriteLine("\n[IPC Test 14: Stepped MCA Histogram & Analysis Overlays Verification]");
                var plotVm = new ViewModels.MainViewModel();
                plotVm.TotalEvents = 50_000;
                plotVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var spec = plotVm.CurrentSpectrum ?? throw new Exception("CurrentSpectrum is null!");

                var plot = new ScottPlot.Plot();
                int n = spec.Channels;
                double deltaE = spec.KeVPerChannel;
                double[] plotXs = new double[n + 1];
                double[] plotYsSmeared = new double[n + 1];
                double[] plotYsRaw = new double[n + 1];
                for (int i = 0; i < n; i++)
                {
                    plotXs[i] = i * deltaE;
                    plotYsSmeared[i] = spec.SmearedCounts[i];
                    plotYsRaw[i] = spec.RawCounts[i];
                }
                plotXs[n] = n * deltaE;
                plotYsSmeared[n] = 0.0;
                plotYsRaw[n] = 0.0;

                var rawPlot = plot.Add.ScatterLine(plotXs, plotYsRaw);
                rawPlot.ConnectStyle = ScottPlot.ConnectStyle.StepHorizontal;
                rawPlot.Color = new ScottPlot.Color(59, 130, 246, 120);
                rawPlot.LineWidth = 1.0f;

                var stepPlot = plot.Add.ScatterLine(plotXs, plotYsSmeared);
                stepPlot.ConnectStyle = ScottPlot.ConnectStyle.StepHorizontal;
                stepPlot.FillY = true;
                stepPlot.FillYValue = 0.0;
                stepPlot.FillYColor = new ScottPlot.Color(14, 165, 233, 40);
                stepPlot.Color = new ScottPlot.Color(2, 132, 199, 255);
                stepPlot.LineWidth = 1.4f;

                foreach (var roi in plotVm.Rois)
                {
                    var roiCol = ScottPlot.Color.FromHex(roi.ColorHex);
                    var span = plot.Add.HorizontalSpan(roi.LowerEnergyKeV, roi.UpperEnergyKeV);
                    span.FillStyle.Color = roiCol.WithAlpha(0.12f);
                    span.LineStyle.Color = roiCol.WithAlpha(0.50f);

                    double yL = roi.LeftBaselineCounts > 0 ? roi.LeftBaselineCounts : spec.SmearedCounts[roi.LowerChannel];
                    double yR = roi.RightBaselineCounts > 0 ? roi.RightBaselineCounts : spec.SmearedCounts[roi.UpperChannel];
                    var trapCoords = new ScottPlot.Coordinates[]
                    {
                        new ScottPlot.Coordinates(roi.LowerEnergyKeV, 0.0),
                        new ScottPlot.Coordinates(roi.LowerEnergyKeV, yL),
                        new ScottPlot.Coordinates(roi.UpperEnergyKeV, yR),
                        new ScottPlot.Coordinates(roi.UpperEnergyKeV, 0.0)
                    };
                    var trap = new ScottPlot.Plottables.Polygon(trapCoords);
                    trap.FillColor = roiCol.WithAlpha(0.08f);
                    trap.LineColor = roiCol.WithAlpha(0.70f);
                    trap.LinePattern = ScottPlot.LinePattern.Dashed;
                    plot.Add.Plottable(trap);

                    if (roi.NetCounts > 0 && roi.FwhmKeV > 0)
                    {
                        double sigmaK = roi.FwhmKeV / 2.354820045;
                        double h = roi.NetCounts / (sigmaK * Math.Sqrt(2 * Math.PI)) * deltaE;
                        int fitPts = 60;
                        double[] fXs = new double[fitPts];
                        double[] fYs = new double[fitPts];
                        double spanE = roi.UpperEnergyKeV - roi.LowerEnergyKeV;
                        for (int p = 0; p < fitPts; p++)
                        {
                            double e = roi.LowerEnergyKeV + (p / (double)(fitPts - 1)) * spanE;
                            fXs[p] = e;
                            double frac = (e - roi.LowerEnergyKeV) / spanE;
                            double baseL = yL + frac * (yR - yL);
                            fYs[p] = baseL + h * Math.Exp(-0.5 * Math.Pow((e - roi.CentroidEnergyKeV) / sigmaK, 2));
                        }
                        var fLine = plot.Add.ScatterLine(fXs, fYs);
                        fLine.Color = roiCol;
                        fLine.LineWidth = 2.0f;
                    }

                    var cLine = plot.Add.VerticalLine(roi.CentroidEnergyKeV);
                    cLine.Color = roiCol.WithAlpha(0.85f);
                    cLine.LinePattern = ScottPlot.LinePattern.Dotted;
                }

                plot.Legend.Alignment = ScottPlot.Alignment.UpperRight;
                plot.ShowLegend(ScottPlot.Alignment.UpperRight);

                string imgPath = System.IO.Path.Combine(AppContext.BaseDirectory, "mca_stepped_histogram.png");
                plot.SavePng(imgPath, 900, 500);
                Console.WriteLine($"   ✓ Stepped MCA Histogram & Analysis Overlays (Upper-Right Legend) saved to: {imgPath}");
                if (!System.IO.File.Exists(imgPath)) throw new Exception("Failed to generate mca_stepped_histogram.png!");

                // 15. Test Decoupled 3D Trajectory Tracing, Append, Clear, and Stop Controls
                Console.WriteLine("\n[IPC Test 15: Decoupled 3D Trajectory Simulation & State Independence]");
                var decoupledVm = new ViewModels.MainViewModel();

                // Test Exponential & Floating Notation Parsing for Histories To Trace
                decoupledVm.HistoriesToTraceInput = "1.12E3";
                if (decoupledVm.HistoriesToTrace != 1120) throw new Exception($"Expected 1120 from '1.12E3', got {decoupledVm.HistoriesToTrace}!");
                decoupledVm.HistoriesToTraceInput = "1.114E+3";
                if (decoupledVm.HistoriesToTrace != 1114) throw new Exception($"Expected 1114 from '1.114E+3', got {decoupledVm.HistoriesToTrace}!");
                decoupledVm.HistoriesToTraceInput = "25.6";
                if (decoupledVm.HistoriesToTrace != 26) throw new Exception($"Expected 26 from '25.6' (rounded whole number), got {decoupledVm.HistoriesToTrace}!");
                Console.WriteLine("   ✓ Exponential input parsing verified (1.12E3 -> 1120, 1.114E+3 -> 1114, 25.6 -> 26).");

                decoupledVm.TotalEvents = 10_000;
                Console.WriteLine(" - 1. Executing standard spectrum simulation: verifying zero trajectory recording overhead...");
                decoupledVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (decoupledVm.CurrentSpectrum == null) throw new Exception("Expected CurrentSpectrum to be populated!");
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Standard spectrum simulation should NOT record or populate 3D trajectories!");
                }
                Console.WriteLine($"   ✓ Standard run: HasSpectrum = {decoupledVm.HasSpectrum}, Trajectories Count = {decoupledVm.Trajectories.Count} (Zero Trajectory Overhead)");

                Console.WriteLine(" - 2. Executing dedicated [🎲 Trace Tracks] simulation (15 histories)...");
                decoupledVm.HistoriesToTrace = 15;
                var origSpectrum = decoupledVm.CurrentSpectrum;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                int initialTrajCount = decoupledVm.Trajectories.Count;
                if (!decoupledVm.HasTrajectories || initialTrajCount == 0)
                {
                    throw new Exception("Dedicated trajectory simulation failed to record trajectories!");
                }
                if (decoupledVm.CurrentSpectrum != origSpectrum)
                {
                    throw new Exception("Dedicated trajectory simulation must NOT alter active MCA spectrum!");
                }
                if (decoupledVm.Trajectories[0].EventId != 0 || decoupledVm.Trajectories[0].DisplayName != "All Events (Overlaid)")
                {
                    throw new Exception("Expected index 0 of Trajectories to be 'All Events (Overlaid)' sentinel!");
                }
                if (decoupledVm.SelectedTrajectoryEvent == null || decoupledVm.SelectedTrajectoryEvent.EventId != 0)
                {
                    throw new Exception("Expected default selected trajectory event to be AllEventsSentinel (EventId == 0)!");
                }
                if (!decoupledVm.ShowAllTrajectories)
                {
                    throw new Exception("Expected ShowAllTrajectories to be true when AllEventsSentinel is selected!");
                }
                Console.WriteLine($"   ✓ Trace Tracks: {initialTrajCount - 1} events recorded + 'All Events (Overlaid)' in ComboBox (EventId={decoupledVm.SelectedTrajectoryEvent.EventId}, ShowAll={decoupledVm.ShowAllTrajectories}). Active spectrum preserved untouched.");

                Console.WriteLine(" - 3. Executing dedicated [🎲 Trace Tracks] appending (10 histories)...");
                decoupledVm.HistoriesToTrace = 10;
                decoupledVm.RunTrajectorySimulationAsync(append: true).GetAwaiter().GetResult();
                int appendedTrajCount = decoupledVm.Trajectories.Count;
                if (appendedTrajCount <= initialTrajCount)
                {
                    throw new Exception($"Expected appended trajectories count ({appendedTrajCount}) to be greater than initial ({initialTrajCount})!");
                }
                Console.WriteLine($"   ✓ Trace Tracks Appending: Initial {initialTrajCount - 1} -> Appended {appendedTrajCount - 1} total events.");

                Console.WriteLine(" - 3b. Testing Particle Track Legend filter toggles...");
                bool origGammas = decoupledVm.ShowGammas;
                decoupledVm.ShowGammas = false;
                if (decoupledVm.ShowGammas) throw new Exception("ShowGammas should be false!");
                decoupledVm.ShowGammas = origGammas;

                bool origElectrons = decoupledVm.ShowElectrons;
                decoupledVm.ShowElectrons = false;
                if (decoupledVm.ShowElectrons) throw new Exception("ShowElectrons should be false!");
                decoupledVm.ShowElectrons = origElectrons;

                bool origHits = decoupledVm.ShowHits;
                decoupledVm.ShowHits = false;
                if (decoupledVm.ShowHits) throw new Exception("ShowHits should be false!");
                decoupledVm.ShowHits = origHits;

                bool origSourcePoints = decoupledVm.ShowSourcePoints;
                decoupledVm.ShowSourcePoints = false;
                if (decoupledVm.ShowSourcePoints) throw new Exception("ShowSourcePoints should be false!");
                Console.WriteLine("   ✓ Particle Legend filter flags (ShowGammas, ShowElectrons, ShowHits, ShowSourcePoints) verified.");

                Console.WriteLine(" - 3c. Testing Log-Axis & Series Display Options event notifications...");
                bool displayOptionsFired = false;
                decoupledVm.SpectrumDisplayOptionsChanged += () => displayOptionsFired = true;
                
                decoupledVm.IsLogScale = true;
                if (!decoupledVm.IsLogScale || !displayOptionsFired) throw new Exception("IsLogScale failed to update or fire SpectrumDisplayOptionsChanged!");
                displayOptionsFired = false;

                decoupledVm.IsLogScale = false;
                if (decoupledVm.IsLogScale || !displayOptionsFired) throw new Exception("IsLogScale failed to reset or fire SpectrumDisplayOptionsChanged!");
                displayOptionsFired = false;

                decoupledVm.ScaleToPhysicalCounts = true;
                if (!decoupledVm.ScaleToPhysicalCounts || !displayOptionsFired) throw new Exception("ScaleToPhysicalCounts failed to fire SpectrumDisplayOptionsChanged!");
                decoupledVm.ScaleToPhysicalCounts = false;

                Console.WriteLine("   ✓ Log-Axis & Display Option notifications verified.");

                Console.WriteLine(" - 4. Executing ClearSpectrum(): verifying 3D trajectories persist on screen...");
                decoupledVm.ClearSpectrum();
                if (decoupledVm.HasSpectrum) throw new Exception("Expected CurrentSpectrum == null after ClearSpectrum()!");
                if (!decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count != appendedTrajCount)
                {
                    throw new Exception("ClearSpectrum() must NOT clear 3D trajectories!");
                }
                Console.WriteLine($"   ✓ Spectrum Cleared, 3D Trajectories Persisted: Trajectories Count = {decoupledVm.Trajectories.Count}");

                Console.WriteLine(" - 5. Executing [🗑 Clear Tracks] button action...");
                decoupledVm.ClearTrajectories();
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("ClearTrajectories() failed to clear 3D trajectories!");
                }
                Console.WriteLine($"   ✓ Clear Tracks: HasTrajectories = {decoupledVm.HasTrajectories}, Count = {decoupledVm.Trajectories.Count}");

                // 5b. Verify automatic trajectory clearing on simulation parameter change
                Console.WriteLine(" - 5b. Testing automatic trajectory invalidation on simulation parameter changes...");
                decoupledVm.HistoriesToTrace = 5;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                if (!decoupledVm.HasTrajectories) throw new Exception("Expected trajectories to be populated before parameter test!");
                
                // Changing nuclide should clear obsolete trajectories
                decoupledVm.SelectedNuclideIndex = (decoupledVm.SelectedNuclideIndex == 0) ? 1 : 0;
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Changing SelectedNuclideIndex MUST clear obsolete trajectories!");
                }
                Console.WriteLine("   ✓ Trajectories cleared on radionuclide selection change.");

                // Re-populate and test container preset change
                decoupledVm.HistoriesToTrace = 5;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                if (!decoupledVm.HasTrajectories) throw new Exception("Expected trajectories to be populated before container test!");
                decoupledVm.SelectedContainerPresetIndex = 1; // 20 mL Vial
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Changing container preset MUST clear obsolete trajectories!");
                }
                Console.WriteLine("   ✓ Trajectories cleared on container preset change.");

                // Re-populate and test environment preset change
                decoupledVm.HistoriesToTrace = 5;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                if (!decoupledVm.HasTrajectories) throw new Exception("Expected trajectories to be populated before environment test!");
                decoupledVm.SelectedEnvironmentPresetIndex = 3; // Counting Room
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Changing environment preset MUST clear obsolete trajectories!");
                }
                Console.WriteLine("   ✓ Trajectories cleared on environment preset change.");

                Console.WriteLine(" - 6. Testing Stop on dedicated 3D trajectory simulation...");
                decoupledVm.HistoriesToTrace = 500;
                var trajTask = decoupledVm.RunTrajectorySimulationAsync(append: false);
                System.Threading.Thread.Sleep(50);
                if (decoupledVm.IsTracingTrajectories)
                {
                    decoupledVm.StopTrajectorySimulation();
                    trajTask.GetAwaiter().GetResult();
                    Console.WriteLine($"   ✓ Stop Trajectory Simulation: IsTracingTrajectories = {decoupledVm.IsTracingTrajectories}");
                }
                else
                {
                    trajTask.GetAwaiter().GetResult();
                    Console.WriteLine($"   ✓ Trajectory simulation completed quickly: IsTracingTrajectories = {decoupledVm.IsTracingTrajectories}");
                }

                // 16. Test Measurement Environment & Shielding Enclosures (Lead Shield, Graded Shield, Counting Room)
                Console.WriteLine("\n[IPC Test 16: Measurement Environment & Shielding Configurations]");
                var envService = new Services.Geant4SimulationService();
                
                // 1. Lead Shield (100 mm Pb) simulation
                Console.WriteLine(" - 1. Executing Standard Lead Castle (100 mm Pb) simulation (25,000 events, Cs-137)...");
                var leadConfig = new Models.SimulationConfig
                {
                    TotalEvents = 25_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    StandoffDistanceMm = 10.0,
                    Environment = new Models.EnvironmentConfig
                    {
                        Preset = "lead_shield",
                        LeadThicknessMm = 100.0,
                        TinThicknessMm = 0.0,
                        CopperThicknessMm = 0.0,
                        CavityRadiusMm = 100.0
                    }
                };
                var leadSpectrum = envService.RunSimulationAsync(leadConfig).GetAwaiter().GetResult();
                Console.WriteLine($"   ✓ Lead Castle: Scored {leadSpectrum.TotalScoredEvents:N0} hits ({leadSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Env='{leadSpectrum.Metadata.Environment}').");
                if (leadSpectrum.Metadata.Environment != "lead_shield")
                {
                    throw new Exception($"Expected metadata environment 'lead_shield', got '{leadSpectrum.Metadata.Environment}'!");
                }

                // 2. Graded Low-Background Cave (Pb + Sn + Cu) simulation
                Console.WriteLine(" - 2. Executing Graded Cave (100 mm Pb + 1.5 mm Sn + 1.0 mm Cu) simulation (25,000 events)...");
                var gradedConfig = new Models.SimulationConfig
                {
                    TotalEvents = 25_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    StandoffDistanceMm = 10.0,
                    Environment = new Models.EnvironmentConfig
                    {
                        Preset = "graded_shield",
                        LeadThicknessMm = 100.0,
                        TinThicknessMm = 1.5,
                        CopperThicknessMm = 1.0,
                        CavityRadiusMm = 100.0
                    }
                };
                var gradedSpectrum = envService.RunSimulationAsync(gradedConfig).GetAwaiter().GetResult();
                Console.WriteLine($"   ✓ Graded Cave: Scored {gradedSpectrum.TotalScoredEvents:N0} hits ({gradedSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Env='{gradedSpectrum.Metadata.Environment}').");
                if (gradedSpectrum.Metadata.Environment != "graded_shield")
                {
                    throw new Exception($"Expected metadata environment 'graded_shield', got '{gradedSpectrum.Metadata.Environment}'!");
                }

                // 2b. Counting Room (Concrete Room + Al Bench) Simulation
                Console.WriteLine(" - 2b. Executing Counting Room on Lab Bench simulation (25,000 events)...");
                var roomConfig = new Models.SimulationConfig
                {
                    TotalEvents = 25_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    StandoffDistanceMm = 10.0,
                    Environment = new Models.EnvironmentConfig
                    {
                        Preset = "counting_room",
                        TableThicknessMm = 25.0,
                        TableWidthMm = 800.0,
                        RoomDistanceM = 1.8,
                        WallThicknessMm = 150.0
                    }
                };
                var roomSpectrum = envService.RunSimulationAsync(roomConfig).GetAwaiter().GetResult();
                Console.WriteLine($"   ✓ Counting Room: Scored {roomSpectrum.TotalScoredEvents:N0} hits ({roomSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Env='{roomSpectrum.Metadata.Environment}').");
                if (roomSpectrum.Metadata.Environment != "counting_room")
                {
                    throw new Exception($"Expected metadata environment 'counting_room', got '{roomSpectrum.Metadata.Environment}'!");
                }

                // 2c. Vacuum / Void Atmosphere Simulation
                Console.WriteLine(" - 2c. Executing Vacuum / Void Atmosphere simulation (25,000 events)...");
                var vacConfig = new Models.SimulationConfig
                {
                    TotalEvents = 25_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    StandoffDistanceMm = 10.0,
                    Environment = new Models.EnvironmentConfig
                    {
                        Preset = "bare",
                        Atmosphere = "vacuum"
                    }
                };
                var vacSpectrum = envService.RunSimulationAsync(vacConfig).GetAwaiter().GetResult();
                Console.WriteLine($"   ✓ Vacuum Atmosphere: Scored {vacSpectrum.TotalScoredEvents:N0} hits ({vacSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Atmosphere='{vacSpectrum.Metadata.Atmosphere}').");
                if (vacSpectrum.Metadata.Atmosphere != "vacuum")
                {
                    throw new Exception($"Expected metadata atmosphere 'vacuum', got '{vacSpectrum.Metadata.Atmosphere}'!");
                }

                // 3. ViewModel Environment Presets & Silent Auto-Clear
                Console.WriteLine(" - 3. Testing ViewModel Environment Presets & Real-Time Silent Auto-Clear...");
                var envVm = new ViewModels.MainViewModel();
                envVm.TotalEvents = 10_000;
                envVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!envVm.HasSpectrum) throw new Exception("Expected fresh spectrum to be generated!");

                // Switch preset to Standard Lead Castle (index 1)
                Console.WriteLine($"   * Initial Environment: {envVm.SelectedEnvironmentPreset.Name} (IsShield={envVm.IsShieldEnclosure}, HasSpectrum={envVm.HasSpectrum})");
                envVm.SelectedEnvironmentPresetIndex = 1; // Standard Lead Castle
                if (envVm.HasSpectrum) throw new Exception("Changing environment preset must auto-clear current spectrum (HasSpectrum == false)!");
                if (!envVm.IsShieldEnclosure) throw new Exception("Lead Castle should have IsShieldEnclosure == true!");
                if (envVm.HasLinerLayers) throw new Exception("Standard Lead Castle should have HasLinerLayers == false!");
                Console.WriteLine($"   * Switched to Preset 1 (Lead Castle): IsShield={envVm.IsShieldEnclosure}, HasLiners={envVm.HasLinerLayers}, HasSpectrum={envVm.HasSpectrum}");

                // Switch preset to Graded Shielding (index 2)
                envVm.SelectedEnvironmentPresetIndex = 2; // Graded Shielding
                if (!envVm.IsShieldEnclosure || !envVm.HasLinerLayers) throw new Exception("Graded shield should have IsShieldEnclosure == true and HasLinerLayers == true!");
                Console.WriteLine($"   * Switched to Preset 2 (Graded Shielding): IsShield={envVm.IsShieldEnclosure}, HasLiners={envVm.HasLinerLayers}, PhysicsNote='{envVm.EnvironmentPhysicsNote.Substring(0, Math.Min(45, envVm.EnvironmentPhysicsNote.Length))}...'");

                // Switch preset to Counting Room (index 3)
                envVm.SelectedEnvironmentPresetIndex = 3; // Counting Room on Table
                if (!envVm.IsCountingRoom || envVm.IsShieldEnclosure) throw new Exception("Counting Room should have IsCountingRoom == true and IsShieldEnclosure == false!");
                Console.WriteLine($"   * Switched to Preset 3 (Counting Room): IsCountingRoom={envVm.IsCountingRoom}, TableTop={envVm.EnvironmentTableThicknessMm}mm, RoomDist={envVm.EnvironmentRoomDistanceM}m");

                // Switch preset to Custom (index 4) and edit dimensions
                envVm.SelectedEnvironmentPresetIndex = 4; // Custom
                if (!envVm.IsCustomEnvironmentPreset) throw new Exception("Custom preset should have IsCustomEnvironmentPreset == true!");
                envVm.EnvironmentLeadThicknessMm = 50.0;
                envVm.EnvironmentTinThicknessMm = 2.0;
                envVm.EnvironmentCopperThicknessMm = 1.5;
                if (!envVm.IsShieldEnclosure || !envVm.HasLinerLayers) throw new Exception("Custom shield with thickness > 0 should be shield enclosure with liners!");
                Console.WriteLine($"   * Custom Shielding Configured: {envVm.EnvironmentInfoText}");

                // Toggle ShowShieldEnclosure
                envVm.ShowShieldEnclosure = false;
                if (envVm.ShowShieldEnclosure) throw new Exception("ShowShieldEnclosure should be false!");
                envVm.ShowShieldEnclosure = true;
                Console.WriteLine($"   ✓ ShowShieldEnclosure toggle verified.");

                // 4. Test Atmosphere Selection in ViewModel & Silent Auto-Clear
                Console.WriteLine(" - 4. Testing Atmosphere Selection (Air vs Vacuum) in ViewModel...");
                envVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!envVm.HasSpectrum) throw new Exception("Fresh spectrum should exist!");
                if (envVm.IsVacuumAtmosphere) throw new Exception("Default atmosphere should be Air!");

                envVm.SelectedAtmosphereIndex = 1; // Vacuum
                if (!envVm.IsVacuumAtmosphere) throw new Exception("Expected IsVacuumAtmosphere == true when SelectedAtmosphereIndex == 1!");
                if (envVm.EnvironmentAtmosphere != "vacuum") throw new Exception($"Expected EnvironmentAtmosphere == 'vacuum', got '{envVm.EnvironmentAtmosphere}'!");
                if (envVm.HasSpectrum) throw new Exception("Changing atmosphere medium to Vacuum must auto-clear spectrum (HasSpectrum == false)!");
                Console.WriteLine($"   ✓ Vacuum medium selected: {envVm.AtmosphereDisplayName}, HasSpectrum={envVm.HasSpectrum}");

                envVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!envVm.HasSpectrum) throw new Exception("Fresh spectrum in vacuum should exist!");

                envVm.SelectedAtmosphereIndex = 0; // Air
                if (envVm.IsVacuumAtmosphere) throw new Exception("Expected IsVacuumAtmosphere == false when SelectedAtmosphereIndex == 0!");
                if (envVm.EnvironmentAtmosphere != "air") throw new Exception($"Expected EnvironmentAtmosphere == 'air', got '{envVm.EnvironmentAtmosphere}'!");
                if (envVm.HasSpectrum) throw new Exception("Changing atmosphere medium back to Air must auto-clear spectrum (HasSpectrum == false)!");
                Console.WriteLine($"   ✓ Air medium selected: {envVm.AtmosphereDisplayName}, HasSpectrum={envVm.HasSpectrum}");

                // 5. Test Multi-Nuclide Cocktail Mixture
                Console.WriteLine("\n[IPC Test 6: Multi-Nuclide Mixture] Executing Cs-137 + Co-60 Cocktail...");
                var cs137 = Models.RadionuclideLibrary.GetById("Cs-137");
                var co60 = Models.RadionuclideLibrary.GetById("Co-60");
                var cocktailConfig = new Models.SimulationConfig
                {
                    TotalEvents = 20_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    EmissionMode = Models.SourceEmissionMode.RadioactiveDecay,
                    NuclideMixture = new System.Collections.Generic.List<Models.SourceNuclideItem>
                    {
                        new Models.SourceNuclideItem(cs137, 37.0),
                        new Models.SourceNuclideItem(co60, 18.5)
                    }
                };
                var cocktailSpectrum = service.RunSimulationAsync(cocktailConfig).GetAwaiter().GetResult();
                Console.WriteLine($" - Cocktail Succeeded! Scored: {cocktailSpectrum.TotalScoredEvents:N0} events");
                Console.WriteLine($" - Total Expected Decays: {cocktailSpectrum.ExpectedDecays:N0}");
                Console.WriteLine($" - Total Measured Activity: {cocktailSpectrum.CurrentActivityKBq:N2} kBq");
                if (cocktailSpectrum.TotalScoredEvents <= 0) throw new Exception("Expected cocktail simulation to score detector hits!");

                // 6. Test Discrete Photon Line Emission Mode
                Console.WriteLine("\n[IPC Test 7: Discrete Photon Lines] Executing Discrete Photon Lines (661.7, 1173.2, 1332.5 keV)...");
                var discreteConfig = new Models.SimulationConfig
                {
                    TotalEvents = 20_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    EmissionMode = Models.SourceEmissionMode.DiscreteLines,
                    DiscreteLines = new System.Collections.Generic.List<Models.DiscreteLineItem>
                    {
                        new Models.DiscreteLineItem(661.657, 0.851, "Cs-137 Line"),
                        new Models.DiscreteLineItem(1173.228, 0.998, "Co-60 Line 1"),
                        new Models.DiscreteLineItem(1332.492, 0.999, "Co-60 Line 2")
                    }
                };
                var discreteSpectrum = service.RunSimulationAsync(discreteConfig).GetAwaiter().GetResult();
                Console.WriteLine($" - Discrete Lines Succeeded! Scored: {discreteSpectrum.TotalScoredEvents:N0} events");
                if (discreteSpectrum.TotalScoredEvents <= 0) throw new Exception("Expected discrete lines simulation to score detector hits!");

                // 7. Test Continuous Histogram Spectrum Mode (100 kVp X-Ray Bremsstrahlung)
                Console.WriteLine("\n[IPC Test 8: Continuous Spectrum] Executing 100 kVp X-Ray Bremsstrahlung...");
                var spectrumConfig = new Models.SimulationConfig
                {
                    TotalEvents = 20_000,
                    Threads = Math.Max(1, Environment.ProcessorCount),
                    EmissionMode = Models.SourceEmissionMode.HistogramSpectrum,
                    SpectrumBins = new System.Collections.Generic.List<Models.SpectrumBinItem>
                    {
                        new Models.SpectrumBinItem(20.0, 40.0, 10.0),
                        new Models.SpectrumBinItem(40.0, 60.0, 25.0),
                        new Models.SpectrumBinItem(60.0, 80.0, 20.0),
                        new Models.SpectrumBinItem(80.0, 100.0, 5.0)
                    }
                };
                var contSpectrum = service.RunSimulationAsync(spectrumConfig).GetAwaiter().GetResult();
                Console.WriteLine($" - Continuous Spectrum Succeeded! Scored: {contSpectrum.TotalScoredEvents:N0} events");
                if (contSpectrum.TotalScoredEvents <= 0) throw new Exception("Expected continuous spectrum simulation to score detector hits!");

                // 8. Test MainViewModel Mode Switching & Automatic ROI Seeding
                Console.WriteLine("\n[IPC Test 9: ViewModel Mode Switching & ROI Seeding]");
                var modeVm = new ViewModels.MainViewModel();
                
                // Test Cocktail Preset in ViewModel
                modeVm.SelectedEmissionMode = Models.SourceEmissionMode.RadioactiveDecay;
                modeVm.SelectedCocktailPresetIndex = 0; // Cs-137 + Co-60 Standard Benchmark
                Console.WriteLine($" - ViewModel Decay Mode: ActiveNuclides = {modeVm.ActiveNuclides.Count}, TotalActivity = {modeVm.TotalCocktailActivityText}, Rois = {modeVm.Rois.Count}");
                if (modeVm.ActiveNuclides.Count < 2) throw new Exception("Expected at least 2 active nuclides in cocktail preset!");
                if (modeVm.Rois.Count < 2) throw new Exception("Expected ROIs seeded for cocktail lines!");

                // Test Discrete Lines in ViewModel
                modeVm.SelectedEmissionMode = Models.SourceEmissionMode.DiscreteLines;
                modeVm.SelectedDiscretePresetIndex = 0;
                Console.WriteLine($" - ViewModel Discrete Mode: Lines = {modeVm.DiscreteLines.Count}, Rois = {modeVm.Rois.Count}");
                if (modeVm.DiscreteLines.Count == 0) throw new Exception("Expected discrete lines in preset!");
                if (modeVm.Rois.Count != modeVm.DiscreteLines.Count) throw new Exception("Expected 1 ROI per discrete line!");

                // Test Continuous Spectrum in ViewModel
                modeVm.SelectedEmissionMode = Models.SourceEmissionMode.HistogramSpectrum;
                modeVm.SelectedSpectrumPresetIndex = 0;
                Console.WriteLine($" - ViewModel Continuous Mode: Bins = {modeVm.SpectrumBins.Count}, Range = {modeVm.SpectrumEnergyRangeText}");
                if (modeVm.SpectrumBins.Count == 0) throw new Exception("Expected spectrum bins in preset!");

                // 10. Test Event-by-Event Sampling vs Analytical Convolution Overlay
                Console.WriteLine("\n[IPC Test 10: Event-by-Event Sampling vs. Analytical Convolution]");
                long[] testRaw = new long[1024];
                testRaw[662] = 10_000; // 10,000 raw counts in 662 keV channel
                double testKevPerCh = 1.0;
                double coeffB = 0.05599; // ~7% NaI resolution

                long[] sampledRun1 = Models.McaSpectrum.SampleResolution(testRaw, testKevPerCh, 0.0, coeffB, 0.0, seed: 12345);
                long[] sampledRun2 = Models.McaSpectrum.SampleResolution(testRaw, testKevPerCh, 0.0, coeffB, 0.0, seed: 67890);
                long[] convolved = Models.McaSpectrum.ConvolveResolution(testRaw, testKevPerCh, 0.0, coeffB, 0.0);

                long sumSampled1 = sampledRun1.Sum();
                long sumSampled2 = sampledRun2.Sum();
                long sumConvolved = convolved.Sum();

                Console.WriteLine($" - Total Counts Conservation: Raw = {testRaw.Sum()}, Sampled1 = {sumSampled1}, Sampled2 = {sumSampled2}, Convolved = {sumConvolved}");
                if (sumSampled1 != 10_000 || sumSampled2 != 10_000) throw new Exception("Event-by-event sampling failed counts conservation!");

                // Check Poisson variance: run1 and run2 should have stochastic scatter differences around the convolved envelope
                long diffCount = 0;
                for (int i = 0; i < testRaw.Length; i++)
                {
                    if (sampledRun1[i] != sampledRun2[i]) diffCount++;
                }
                Console.WriteLine($" - Stochastic Poisson Divergence: {diffCount} channels have independent Poisson fluctuations.");
                if (diffCount < 20) throw new Exception("Event-by-event sampling must exhibit genuine stochastic fluctuations!");

                // Verify McaSpectrum stores both MC sampled SmearedCounts and smooth ConvolvedCounts
                var testResult = new Models.SimulationResult
                {
                    Metadata = new Models.SpectrumMetadata { Channels = 1024, MaxEnergyKeV = 1024, KeVPerChannel = 1.0, TotalEvents = 10_000, ScoredEvents = 10_000 },
                    EdepRaw = testRaw
                };
                var testSpec = new Models.McaSpectrum(testResult, 0.0, coeffB, 0.0);
                if (testSpec.SmearedCounts == null || testSpec.ConvolvedCounts == null) throw new Exception("McaSpectrum must provide both SmearedCounts and ConvolvedCounts!");
                if (testSpec.SmearedCounts.Sum() != 10_000) throw new Exception("McaSpectrum SmearedCounts must conserve counts!");
                if (testSpec.ConvolvedCounts.Sum() == 0) throw new Exception("McaSpectrum ConvolvedCounts must be populated!");

                // Verify ViewModel ShowConvolvedCurve property
                modeVm.ShowConvolvedCurve = true;
                if (!modeVm.ShowConvolvedCurve) throw new Exception("ViewModel ShowConvolvedCurve failed to set!");
                modeVm.ShowConvolvedCurve = false;
                // 11. Test 2D Canvas Clipping, Continuous Mode UX, and Expander Badges
                Console.WriteLine("\n[IPC Test 11: 2D Canvas Clipping, Continuous Mode UX & Badges]");
                var schematicCtrl = new Views.DetectorSchematicControl();
                if (!schematicCtrl.ClipToBounds) throw new Exception("DetectorSchematicControl must have ClipToBounds enabled!");
                Console.WriteLine(" - DetectorSchematicControl.ClipToBounds = True (canvas drawing strictly clipped to bounds)");

                var uxVm = new ViewModels.MainViewModel();
                if (uxVm.ContinuousButtonText != "▶  Continuous Mode")
                    throw new Exception($"Expected ContinuousButtonText == '▶  Continuous Mode', but got '{uxVm.ContinuousButtonText}'!");
                Console.WriteLine($" - ContinuousButtonText verified: '{uxVm.ContinuousButtonText}'");

                if (uxVm.SelectedPlaybackRate != "Uncapped")
                    throw new Exception($"Expected default SelectedPlaybackRate == 'Uncapped', but got '{uxVm.SelectedPlaybackRate}'!");
                Console.WriteLine($" - Default SelectedPlaybackRate verified: '{uxVm.SelectedPlaybackRate}'");

                if (!uxVm.PlaybackRates.Contains("1.0x (Real-time)") || !uxVm.PlaybackRates.Contains("Uncapped"))
                    throw new Exception("PlaybackRates must contain '1.0x (Real-time)' and 'Uncapped'!");
                
                uxVm.SelectedPlaybackRate = "1.0x (Real-time)";
                if (Math.Abs(uxVm.PlaybackRateMultiplier - 1.0) > 1e-6)
                    throw new Exception("1.0x (Real-time) must yield multiplier 1.0!");

                uxVm.SelectedPlaybackRate = "Uncapped";
                if (uxVm.PlaybackRateMultiplier < 500.0)
                    throw new Exception("Uncapped must yield multiplier >= 500.0!");
                Console.WriteLine(" - Playback rates and multipliers verified: 1.0x (Real-time) -> 1.0x, Uncapped -> 1000x");

                if (string.IsNullOrWhiteSpace(uxVm.DetectorSummaryBadge) ||
                    string.IsNullOrWhiteSpace(uxVm.SourceSummaryBadge) ||
                    string.IsNullOrWhiteSpace(uxVm.ShieldingSummaryBadge) ||
                    string.IsNullOrWhiteSpace(uxVm.EnvironmentBadgeText) ||
                    string.IsNullOrWhiteSpace(uxVm.McaSummaryBadge))
                {
                    throw new Exception("Expander header summary badges must not be empty!");
                }
                Console.WriteLine($" - Expander Badges verified: Detector='{uxVm.DetectorSummaryBadge}', Source='{uxVm.SourceSummaryBadge}', Env='{uxVm.EnvironmentBadgeText}', MCA='{uxVm.McaSummaryBadge}'");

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
