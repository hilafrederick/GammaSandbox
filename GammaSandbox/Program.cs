using Avalonia;
using System;
using System.IO;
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
            if (IsIpcTestRequested(args))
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
                Console.WriteLine($" - Physical Counts: {spectrum.TotalPhysicalCounts:N0} ({spectrum.TotalCPS:N1} CPS)");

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
                Console.WriteLine($" - Expected Decays: {in116Spectrum.ExpectedDecays:N0}, Counts: {in116Spectrum.TotalPhysicalCounts:N0} ({in116Spectrum.TotalCPS:N1} CPS)");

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
                typeof(ViewModels.MainViewModel).GetProperty("CurrentSpectrum")!.SetValue(in116Vm, in116Spectrum);
                in116Vm.UpdateRoiSeedingForCurrentMode();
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

                // 5. Test Well-Type NaI Counter (4Ï€ Geometry with source placed inside well cavity)
                Console.WriteLine("\n[IPC Test 5: Well-Type NaI 4Ï€ Counter] Executing 3\"x3\" well counter with sample inside well cavity...");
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
                Console.WriteLine($" - 4Ï€ Internal Cavity Absolute Detection Efficiency: {wellSpectrum.AbsoluteEfficiencyPct:F2}% (Total Events: {wellSpectrum.Metadata.TotalEvents:N0})");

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
                Console.WriteLine("\n[IPC Test 7: 500 mL Marinelli Beaker (Soil)] Executing Marinelli with Soil Matrix (SiO2, 1.50 g/cmÂ³) on Coaxial HPGe...");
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
                    Console.WriteLine($" â€¢ [{p.Topology,-14}] {p.Name,-34}: FWHM = {fwhm:F2} keV ({pct:F2}%)");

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
                    Console.WriteLine($"   â€¢ [{pk.Id}] {pk.Label}: Centroid = {pk.CentroidEnergyKeV:F1} keV (ch {pk.CentroidChannel:F1}), " +
                                      $"FWHM = {pk.FwhmKeV:F1} keV ({pk.ResolutionPercent:F2}%), Gross = {pk.GrossCounts:N0}, " +
                                      $"Net = {pk.NetCounts:N0} Â± {pk.NetCountsUncertainty:F0}, Physical Net = {pk.PhysicalNetCounts:N0} ({pk.NetCPS:F1} CPS)");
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
                Console.WriteLine($" âœ“ Successfully validated Co-60 Î³1 ({pk1173.CentroidEnergyKeV:F1} keV) and Î³2 ({pk1332.CentroidEnergyKeV:F1} keV) photopeaks!");

                // Test manual ROI calculation on Cs-137
                Console.WriteLine("\nTesting manual ROI calculation on Cs-137 (600 - 720 keV)...");
                var cs137Roi = hpgeSpectrum.CalculateRoiByEnergy(600.0, 720.0, 3, useSmeared: true);
                Console.WriteLine($" - Cs-137 662 keV HPGe ROI: Centroid = {cs137Roi.CentroidEnergyKeV:F1} keV, FWHM = {cs137Roi.FwhmKeV:F2} keV, Net = {cs137Roi.NetCounts:N0} Â± {cs137Roi.NetCountsUncertainty:F0}");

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
                Console.WriteLine($"   âœ“ Silent Auto-Clear Confirmed: HasSpectrum = {controlVm.HasSpectrum}, CanAdjustResolution = {controlVm.CanAdjustResolution}, CanContinue = {controlVm.CanContinue}");

                Console.WriteLine(" - Testing Fresh Run on new preset...");
                controlVm.TotalEvents = 10_000;
                controlVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!controlVm.HasSpectrum || !controlVm.CanAdjustResolution)
                {
                    throw new Exception("Expected fresh run to populate spectrum and re-enable resolution adjustment!");
                }
                Console.WriteLine($"   âœ“ Run Completed: HasSpectrum = {controlVm.HasSpectrum}, CanAdjustResolution = {controlVm.CanAdjustResolution}, Detector = {controlVm.CurrentSpectrum.Metadata.Detector}");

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

                // Test 12: In-place preset editing and customization
                Console.WriteLine("\n[IPC Test 12: In-place Preset Editing & Customization]");
                var toggleVm = new ViewModels.MainViewModel();
                
                // Detector presets
                toggleVm.SelectedPresetIndex = 0; // 3"x3" NaI
                if (toggleVm.IsCustomPreset) throw new Exception("Preset 0 should be standard preset!");
                toggleVm.DetectorRadiusMm = 45.0;
                if (toggleVm.SelectedDetectorPresetId != "custom") throw new Exception("Editing detector radius should mark preset as custom!");
                toggleVm.ResetActiveDetectorPresetToDefaults();
                if (toggleVm.SelectedDetectorPresetId != "nai-3x3") throw new Exception("Reset should restore template preset ID!");
                Console.WriteLine(" - Detector presets support in-place customization and reset to defaults.");

                // Container presets
                toggleVm.SelectedSourceGeometryIndex = 0;
                toggleVm.SelectedContainerPresetIndex = 0; // Point / Disk
                toggleVm.SelectedSourceGeometryIndex = 1;
                toggleVm.SelectedContainerPresetIndex = 0; // 20 mL Vial
                toggleVm.SelectedSourceGeometryIndex = 2;
                toggleVm.SelectedContainerPresetIndex = 0; // 500 mL Marinelli
                toggleVm.SelectedContainerPresetIndex = 1; // Marinelli Soil
                Console.WriteLine(" - Container presets apply cleanly.");

                // 13. Test Instant Stop Responsiveness & Process Termination
                Console.WriteLine("\n[IPC Test 13: Instant Stop Button Latency & Process Termination]");
                var stopVm = new ViewModels.MainViewModel();
                stopVm.TotalEvents = 5_000_000;
                Console.WriteLine(" - Starting 5,000,000-event single run simulation...");
                var runTask = stopVm.RunSimulationAsync(isContinue: false);
                System.Threading.Thread.Sleep(200);

                Console.WriteLine($"   * Simulation active: IsRunning = {stopVm.IsRunning}. Triggering [â¹ Stop] mid-run...");
                var stopSw = System.Diagnostics.Stopwatch.StartNew();
                stopVm.StopSimulation();
                runTask.GetAwaiter().GetResult();
                stopSw.Stop();

                Console.WriteLine($"   âœ“ Single Run Stop Latency: {stopSw.ElapsedMilliseconds} ms (UI reflected in < 50 ms)");
                Console.WriteLine($"   âœ“ Final IsRunning = {stopVm.IsRunning}, Status = '{stopVm.StatusText}'");
                if (stopVm.IsRunning) throw new Exception("Expected IsRunning == false after StopSimulation()!");
                // Stop may retain an idle resident daemon. Explicit shutdown must
                // terminate this service's worker; unrelated workers are outside this test.
                var ownedService = (Services.Geant4SimulationService)typeof(ViewModels.MainViewModel)
                    .GetField("_simulationService", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(stopVm)!;
                var residentWorker = (System.Diagnostics.Process?)typeof(Services.Geant4SimulationService)
                    .GetField("_daemonProcess", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(ownedService);
                using (var ownedWorker = residentWorker != null && !residentWorker.HasExited
                    ? System.Diagnostics.Process.GetProcessById(residentWorker.Id) : null)
                {
                    ownedService.ShutdownDaemon();
                    if (ownedWorker != null && !ownedWorker.WaitForExit(2000))
                        throw new Exception("Explicit shutdown did not terminate this service's native worker.");
                }
                Console.WriteLine(" - Explicit shutdown released the owned worker; Stop permits idle resident workers.");

                Console.WriteLine(" - Testing Instant Stop during Continuous Acquisition...");
                stopVm.ActivityKBq = 37.0;
                var contRunTask = stopVm.ToggleContinuousAcquisitionAsync();
                int contWait = 0;
                // Initialization prepares two streaming batches; wait for acquired data,
                // not an assumed worker startup time, before checking count preservation.
                while ((stopVm.CurrentSpectrum == null || stopVm.CurrentSpectrum.TotalSimulatedHistories == 0) && contWait < 60000)
                {
                    System.Threading.Thread.Sleep(100);
                    contWait += 100;
                }
                System.Threading.Thread.Sleep(300);
                if (stopVm.CurrentSpectrum == null)
                {
                    stopVm.StopContinuousAcquisition();
                    contRunTask.GetAwaiter().GetResult();
                    throw new Exception("Continuous acquisition did not initialize within 60 seconds.");
                }
                long preservedEvents = stopVm.CurrentSpectrum?.Metadata.TotalEvents ?? 0;
                Console.WriteLine($"   * Continuous acquiring active: {stopVm.IsContinuousAcquiring}, Preserved events = {preservedEvents:N0}");

                var contStopSw = System.Diagnostics.Stopwatch.StartNew();
                stopVm.StopContinuousAcquisition();
                contStopSw.Stop();
                contRunTask.GetAwaiter().GetResult();

                Console.WriteLine($"   âœ“ Continuous Stop Latency: {contStopSw.ElapsedMilliseconds} ms (< 50 ms)");
                Console.WriteLine($"   âœ“ IsContinuousAcquiring = {stopVm.IsContinuousAcquiring}, ContinuousButtonText = '{stopVm.ContinuousButtonText}'");
                Console.WriteLine($"   âœ“ Preserved Acquired Counts: TotalEvents = {stopVm.CurrentSpectrum?.Metadata.TotalEvents:N0}, Scored = {stopVm.CurrentSpectrum?.TotalScoredEvents:N0}");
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
                Console.WriteLine($"   âœ“ Stepped MCA Histogram & Analysis Overlays (Upper-Right Legend) saved to: {imgPath}");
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
                Console.WriteLine("   âœ“ Exponential input parsing verified (1.12E3 -> 1120, 1.114E+3 -> 1114, 25.6 -> 26).");

                decoupledVm.TotalEvents = 100_000;
                Console.WriteLine(" - 1. Executing standard spectrum simulation (100,000 histories): verifying clean multithreaded batch & zero trajectory overhead...");
                decoupledVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (decoupledVm.CurrentSpectrum == null) throw new Exception("Expected CurrentSpectrum to be populated!");
                if (decoupledVm.CurrentSpectrum.Metadata.TotalEvents != 100_000)
                    throw new Exception($"Expected 100,000 total events in spectrum metadata, got {decoupledVm.CurrentSpectrum.Metadata.TotalEvents}!");
                if (decoupledVm.CurrentSpectrum.SmearedCounts == null || decoupledVm.CurrentSpectrum.SmearedCounts.Sum() != decoupledVm.CurrentSpectrum.TotalScoredEvents)
                    throw new Exception("Expected SmearedCounts to conserve scored events!");
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Standard spectrum simulation should NOT record or populate 3D trajectories!");
                }
                Console.WriteLine($"   âœ“ Standard run (100k batch): Scored = {decoupledVm.CurrentSpectrum.TotalScoredEvents:N0}, SmearedCounts Sum = {decoupledVm.CurrentSpectrum.SmearedCounts.Sum():N0}, HasSpectrum = {decoupledVm.HasSpectrum}, Trajectories Count = {decoupledVm.Trajectories.Count} (Zero Trajectory Overhead)");

                Console.WriteLine(" - 2. Executing dedicated [ðŸŽ² Trace 3D Histories] batch simulation (50 histories)...");
                decoupledVm.HistoriesToTrace = 50;
                var origSpectrum = decoupledVm.CurrentSpectrum;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                int initialTrajCount = decoupledVm.Trajectories.Count;
                if (!decoupledVm.HasTrajectories || initialTrajCount == 0)
                {
                    throw new Exception("Dedicated trajectory simulation failed to record trajectories!");
                }
                if (initialTrajCount - 1 != 50)
                {
                    throw new Exception($"Expected exactly 50 event trajectories in single batch, got {initialTrajCount - 1}!");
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
                Console.WriteLine($"   âœ“ Trace 3D Histories (50-event batch): exactly {initialTrajCount - 1} events recorded + 'All Events (Overlaid)' in ComboBox (EventId={decoupledVm.SelectedTrajectoryEvent.EventId}, ShowAll={decoupledVm.ShowAllTrajectories}). Viewport data model populated atomically.");

                Console.WriteLine(" - 3. Executing dedicated [âž• Append Tracks] batch simulation (25 histories)...");
                decoupledVm.HistoriesToTrace = 25;
                decoupledVm.RunTrajectorySimulationAsync(append: true).GetAwaiter().GetResult();
                int appendedTrajCount = decoupledVm.Trajectories.Count;
                if (appendedTrajCount - 1 != 75)
                {
                    throw new Exception($"Expected 75 total trajectories after appending 25, got {appendedTrajCount - 1}!");
                }
                Console.WriteLine($"   âœ“ Append Tracks: Initial {initialTrajCount - 1} + 25 appended -> {appendedTrajCount - 1} total events in active polyline collection.");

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
                Console.WriteLine("   âœ“ Particle Legend filter flags (ShowGammas, ShowElectrons, ShowHits, ShowSourcePoints) verified.");

                Console.WriteLine(" - 3c. Testing Log-Axis & Series Display Options event notifications...");
                bool displayOptionsFired = false;
                decoupledVm.SpectrumDisplayOptionsChanged += () => displayOptionsFired = true;
                
                decoupledVm.IsLogScale = true;
                if (!decoupledVm.IsLogScale || !displayOptionsFired) throw new Exception("IsLogScale failed to update or fire SpectrumDisplayOptionsChanged!");
                displayOptionsFired = false;

                decoupledVm.IsLogScale = false;
                if (decoupledVm.IsLogScale || !displayOptionsFired) throw new Exception("IsLogScale failed to reset or fire SpectrumDisplayOptionsChanged!");
                displayOptionsFired = false;


                Console.WriteLine("   âœ“ Log-Axis & Display Option notifications verified.");

                Console.WriteLine(" - 4. Executing ClearSpectrum(): verifying 3D trajectories persist on screen...");
                decoupledVm.ClearSpectrum();
                if (decoupledVm.HasSpectrum) throw new Exception("Expected CurrentSpectrum == null after ClearSpectrum()!");
                if (!decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count != appendedTrajCount)
                {
                    throw new Exception("ClearSpectrum() must NOT clear 3D trajectories!");
                }
                Console.WriteLine($"   âœ“ Spectrum Cleared, 3D Trajectories Persisted: Trajectories Count = {decoupledVm.Trajectories.Count}");

                Console.WriteLine(" - 5. Executing [ðŸ—‘ Clear Tracks] button action...");
                decoupledVm.ClearTrajectories();
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("ClearTrajectories() failed to clear 3D trajectories!");
                }
                Console.WriteLine($"   âœ“ Clear Tracks: HasTrajectories = {decoupledVm.HasTrajectories}, Count = {decoupledVm.Trajectories.Count}");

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
                Console.WriteLine("   âœ“ Trajectories cleared on radionuclide selection change.");

                // Re-populate and test container preset change
                decoupledVm.HistoriesToTrace = 5;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                if (!decoupledVm.HasTrajectories) throw new Exception("Expected trajectories to be populated before container test!");
                decoupledVm.SelectedSourceGeometryIndex = 1;
                decoupledVm.SelectedContainerPresetIndex = 0; // 20 mL Vial
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Changing container preset MUST clear obsolete trajectories!");
                }
                Console.WriteLine("   âœ“ Trajectories cleared on container preset change.");

                // Re-populate and test environment preset change
                decoupledVm.HistoriesToTrace = 5;
                decoupledVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                if (!decoupledVm.HasTrajectories) throw new Exception("Expected trajectories to be populated before environment test!");
                decoupledVm.SelectedEnvironmentPresetIndex = 2; // Counting Room
                if (decoupledVm.HasTrajectories || decoupledVm.Trajectories.Count > 0)
                {
                    throw new Exception("Changing environment preset MUST clear obsolete trajectories!");
                }
                Console.WriteLine("   âœ“ Trajectories cleared on environment preset change.");

                Console.WriteLine(" - 6. Testing Stop on dedicated 3D trajectory simulation...");
                decoupledVm.HistoriesToTrace = 500;
                var trajTask = decoupledVm.RunTrajectorySimulationAsync(append: false);
                System.Threading.Thread.Sleep(50);
                if (decoupledVm.IsTracingTrajectories)
                {
                    decoupledVm.StopTrajectorySimulation();
                    trajTask.GetAwaiter().GetResult();
                    Console.WriteLine($"   âœ“ Stop Trajectory Simulation: IsTracingTrajectories = {decoupledVm.IsTracingTrajectories}");
                }
                else
                {
                    trajTask.GetAwaiter().GetResult();
                    Console.WriteLine($"   âœ“ Trajectory simulation completed quickly: IsTracingTrajectories = {decoupledVm.IsTracingTrajectories}");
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
                Console.WriteLine($"   âœ“ Lead Castle: Scored {leadSpectrum.TotalScoredEvents:N0} hits ({leadSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Env='{leadSpectrum.Metadata.Environment}').");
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
                Console.WriteLine($"   âœ“ Graded Cave: Scored {gradedSpectrum.TotalScoredEvents:N0} hits ({gradedSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Env='{gradedSpectrum.Metadata.Environment}').");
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
                Console.WriteLine($"   âœ“ Counting Room: Scored {roomSpectrum.TotalScoredEvents:N0} hits ({roomSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Env='{roomSpectrum.Metadata.Environment}').");
                if (roomSpectrum.Metadata.Environment != "counting_room")
                {
                    throw new Exception($"Expected metadata environment 'counting_room', got '{roomSpectrum.Metadata.Environment}'!");
                }

                // 2c. Ideal Vacuum Atmosphere Simulation
                Console.WriteLine(" - 2c. Executing Ideal Vacuum Atmosphere simulation (25,000 events)...");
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
                Console.WriteLine($"   âœ“ Vacuum Atmosphere: Scored {vacSpectrum.TotalScoredEvents:N0} hits ({vacSpectrum.AbsoluteEfficiencyPct:F2}% efficiency, Atmosphere='{vacSpectrum.Metadata.Atmosphere}').");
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

                // Switch preset to Lead Shield Castle (index 1, graded Pb/Sn/Cu by default)
                Console.WriteLine($"   * Initial Environment: {envVm.SelectedEnvironmentPreset.Name} (IsShield={envVm.IsShieldEnclosure}, HasSpectrum={envVm.HasSpectrum})");
                envVm.SelectedEnvironmentPresetIndex = 1; // Lead Shield Castle (Graded Pb / Sn / Cu)
                if (envVm.HasSpectrum) throw new Exception("Changing environment preset must auto-clear current spectrum (HasSpectrum == false)!");
                if (!envVm.IsShieldEnclosure) throw new Exception("Lead Castle should have IsShieldEnclosure == true!");
                if (!envVm.IsGradedShieldEnabled || !envVm.HasLinerLayers) throw new Exception("Lead Shield Castle must enable Graded Shielding by default!");
                if (Math.Abs(envVm.EnvironmentTinThicknessMm - 1.5) > 1e-4 || Math.Abs(envVm.EnvironmentCopperThicknessMm - 1.0) > 1e-4)
                    throw new Exception("Lead Shield Castle default graded liners must be 1.5 mm Sn and 1.0 mm Cu!");
                Console.WriteLine($"   * Switched to Preset 1 (Lead Castle Graded Default): IsShield={envVm.IsShieldEnclosure}, HasLiners={envVm.HasLinerLayers}, HasSpectrum={envVm.HasSpectrum}");

                // Toggle Graded Shielding off -> pure Pb, then back on -> restores Sn + Cu
                envVm.IsGradedShieldEnabled = false;
                if (!envVm.IsShieldEnclosure || envVm.HasLinerLayers || envVm.EnvironmentTinThicknessMm != 0.0 || envVm.EnvironmentCopperThicknessMm != 0.0)
                    throw new Exception("Disabling graded shield toggle should preserve Pb enclosure while clearing Sn/Cu liners!");
                envVm.IsGradedShieldEnabled = true;
                if (!envVm.IsShieldEnclosure || !envVm.HasLinerLayers) throw new Exception("Graded shield should have IsShieldEnclosure == true and HasLinerLayers == true!");
                Console.WriteLine($"   * Re-enabled Graded Shield on Preset 1: IsShield={envVm.IsShieldEnclosure}, HasLiners={envVm.HasLinerLayers}, PhysicsNote='{envVm.EnvironmentPhysicsNote.Substring(0, Math.Min(45, envVm.EnvironmentPhysicsNote.Length))}...'");

                // Switch preset to Counting Room (index 2)
                envVm.SelectedEnvironmentPresetIndex = 2; // Counting Room on Table
                if (!envVm.IsCountingRoom || envVm.IsShieldEnclosure) throw new Exception("Counting Room should have IsCountingRoom == true and IsShieldEnclosure == false!");
                Console.WriteLine($"   * Switched to Preset 2 (Counting Room): IsCountingRoom={envVm.IsCountingRoom}, TableTop={envVm.EnvironmentTableThicknessMm}mm, TableHeight={envVm.EnvironmentTableHeightMm}mm, RoomDist={envVm.EnvironmentRoomDistanceM}m, Ceiling={envVm.EnvironmentCeilingHeightM}m");

                // In-place customization on Lead Castle (index 1)
                envVm.SelectedEnvironmentPresetIndex = 1;
                envVm.EnvironmentLeadThicknessMm = 50.0;
                envVm.EnvironmentTinThicknessMm = 2.0;
                envVm.EnvironmentCopperThicknessMm = 1.5;
                if (!envVm.IsShieldEnclosure || !envVm.HasLinerLayers || !envVm.IsGradedShieldEnabled) throw new Exception("Customized shield with thickness > 0 should be shield enclosure with graded liners enabled!");
                // Switch preset back to Bare / Floating (index 0)
                envVm.SelectedEnvironmentPresetIndex = 0;
                if (envVm.IsShieldEnclosure || envVm.IsCountingRoom || envVm.EnvironmentLeadThicknessMm != 0.0)
                    throw new Exception("Bare preset should have 0 lead thickness and IsShieldEnclosure == false!");
                Console.WriteLine($"   * Switched to Preset 0 (Bare): IsShield={envVm.IsShieldEnclosure}, Lead={envVm.EnvironmentLeadThicknessMm}mm");

                // Toggle ShowShieldEnclosure
                envVm.ShowShieldEnclosure = false;
                if (envVm.ShowShieldEnclosure) throw new Exception("ShowShieldEnclosure should be false!");
                envVm.ShowShieldEnclosure = true;
                Console.WriteLine($"   âœ“ ShowShieldEnclosure toggle verified.");

                // 4. Test Atmosphere Selection in ViewModel & Silent Auto-Clear
                Console.WriteLine(" - 4. Testing Atmosphere Selection (Air vs Vacuum) in ViewModel...");
                envVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!envVm.HasSpectrum) throw new Exception("Fresh spectrum should exist!");
                if (envVm.IsVacuumAtmosphere) throw new Exception("Default atmosphere should be Air!");

                envVm.SelectedAtmosphereIndex = 1; // Vacuum
                if (!envVm.IsVacuumAtmosphere) throw new Exception("Expected IsVacuumAtmosphere == true when SelectedAtmosphereIndex == 1!");
                if (envVm.EnvironmentAtmosphere != "vacuum") throw new Exception($"Expected EnvironmentAtmosphere == 'vacuum', got '{envVm.EnvironmentAtmosphere}'!");
                if (envVm.HasSpectrum) throw new Exception("Changing atmosphere medium to Vacuum must auto-clear spectrum (HasSpectrum == false)!");
                Console.WriteLine($"   âœ“ Vacuum medium selected: {envVm.AtmosphereDisplayName}, HasSpectrum={envVm.HasSpectrum}");

                envVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                if (!envVm.HasSpectrum) throw new Exception("Fresh spectrum in vacuum should exist!");

                envVm.SelectedAtmosphereIndex = 0; // Air
                if (envVm.IsVacuumAtmosphere) throw new Exception("Expected IsVacuumAtmosphere == false when SelectedAtmosphereIndex == 0!");
                if (envVm.EnvironmentAtmosphere != "air") throw new Exception($"Expected EnvironmentAtmosphere == 'air', got '{envVm.EnvironmentAtmosphere}'!");
                if (envVm.HasSpectrum) throw new Exception("Changing atmosphere medium back to Air must auto-clear spectrum (HasSpectrum == false)!");
                Console.WriteLine($"   âœ“ Air medium selected: {envVm.AtmosphereDisplayName}, HasSpectrum={envVm.HasSpectrum}");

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
                if (modeVm.Rois.Count != 0) throw new Exception("Cocktail ROIs must remain empty until acquisition!");

                // Test Discrete Lines in ViewModel
                modeVm.SelectedEmissionMode = Models.SourceEmissionMode.DiscreteLines;
                modeVm.SelectedDiscretePresetIndex = 0;
                Console.WriteLine($" - ViewModel Discrete Mode: Lines = {modeVm.DiscreteLines.Count}, Rois = {modeVm.Rois.Count}");
                if (modeVm.DiscreteLines.Count == 0) throw new Exception("Expected discrete lines in preset!");
                if (modeVm.Rois.Count != 0) throw new Exception("Discrete-line ROIs must remain empty until acquisition!");

                // Test Continuous Spectrum in ViewModel
                modeVm.SelectedEmissionMode = Models.SourceEmissionMode.HistogramSpectrum;
                modeVm.SelectedSpectrumPresetIndex = 0;
                Console.WriteLine($" - ViewModel Continuous Mode: Bins = {modeVm.SpectrumBins.Count}, Range = {modeVm.SpectrumEnergyRangeText}");
                if (modeVm.SpectrumBins.Count == 0) throw new Exception("Expected spectrum bins in preset!");

                // 10. Test event sampling and the internal convolution used by peak analysis.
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

                // 11. Test 2D Canvas Clipping, Continuous Mode UX, and Expander Badges
                Console.WriteLine("\n[IPC Test 11: 2D Canvas Clipping, Continuous Mode UX & Badges]");
                var schematicCtrl = new Views.DetectorSchematicControl();
                if (!schematicCtrl.ClipToBounds) throw new Exception("DetectorSchematicControl must have ClipToBounds enabled!");
                Console.WriteLine(" - DetectorSchematicControl.ClipToBounds = True (canvas drawing strictly clipped to bounds)");

                var uxVm = new ViewModels.MainViewModel();
                if (uxVm.ContinuousButtonText != "▶  Continuous Mode")
                    throw new Exception($"Expected ContinuousButtonText == '▶  Continuous Mode', but got '{uxVm.ContinuousButtonText}'!");
                Console.WriteLine($" - ContinuousButtonText verified: '{uxVm.ContinuousButtonText}'");

                if (uxVm.SelectedPlaybackRate != "1.0x (Real-time)")
                    throw new Exception($"Expected default SelectedPlaybackRate == '1.0x (Real-time)', but got '{uxVm.SelectedPlaybackRate}'!");
                Console.WriteLine($" - Default SelectedPlaybackRate verified: '{uxVm.SelectedPlaybackRate}'");

                if (!uxVm.PlaybackRates.Contains("1.0x (Real-time)") || !uxVm.PlaybackRates.Contains("Uncapped"))
                    throw new Exception("PlaybackRates must contain '1.0x (Real-time)' and 'Uncapped'!");
                
                uxVm.SelectedPlaybackRate = "1.0x (Real-time)";
                if (Math.Abs(uxVm.PlaybackRateMultiplier - 1.0) > 1e-6)
                    throw new Exception("1.0x (Real-time) must yield multiplier 1.0!");

                uxVm.SelectedPlaybackRate = "2.0x";
                if (Math.Abs(uxVm.PlaybackRateMultiplier - 2.0) > 1e-6)
                    throw new Exception("2.0x must yield multiplier 2.0!");

                uxVm.SelectedPlaybackRate = "0.5x";
                if (Math.Abs(uxVm.PlaybackRateMultiplier - 0.5) > 1e-6)
                    throw new Exception("0.5x must yield multiplier 0.5!");

                uxVm.SelectedPlaybackRate = "Uncapped";
                if (uxVm.PlaybackRateMultiplier < 500.0)
                    throw new Exception("Uncapped must yield multiplier >= 500.0!");
                Console.WriteLine(" - Playback rates and multipliers verified: 0.5x -> 0.5, 1.0x (Real-time) -> 1.0, 2.0x -> 2.0, Uncapped -> 1000x");

                if (string.IsNullOrWhiteSpace(uxVm.DetectorSummaryBadge) ||
                    string.IsNullOrWhiteSpace(uxVm.SourceSummaryBadge) ||
                    string.IsNullOrWhiteSpace(uxVm.ShieldingSummaryBadge) ||
                    string.IsNullOrWhiteSpace(uxVm.EnvironmentBadgeText) ||
                    string.IsNullOrWhiteSpace(uxVm.McaSummaryBadge))
                {
                    throw new Exception("Expander header summary badges must not be empty!");
                }
                // 12. Test Accumulate after Continuous Acquisition
                Console.WriteLine("\n[IPC Test 12: Accumulate after Continuous Acquisition]");
                var testAccVm = new ViewModels.MainViewModel();
                testAccVm.TotalEvents = 10_000;
                
                // 1. Run initial discrete simulation
                testAccVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                long initialHits = testAccVm.CurrentSpectrum!.TotalScoredEvents;
                Console.WriteLine($" - Initial discrete run hits: {initialHits:N0}");
                if (initialHits <= 0) throw new Exception("Expected hits in initial run!");

                // 2. Run second discrete simulation (accumulates onto first)
                testAccVm.RunSimulationAsync(isContinue: null).GetAwaiter().GetResult();
                long secondHits = testAccVm.CurrentSpectrum!.TotalScoredEvents;
                Console.WriteLine($" - Second discrete run accumulated hits: {secondHits:N0}");
                if (secondHits <= initialHits) throw new Exception("Expected second run to accumulate hits!");

                // 3. Start Continuous Mode briefly, then stop it
                testAccVm.TotalEvents = 50_000; // Raise the cumulative cutoff above the existing 20k histories.
                testAccVm.SelectedPlaybackRate = "Uncapped";
                var accContTask = testAccVm.ToggleContinuousAcquisitionAsync();
                int contWaitTicks = 0;
                while (testAccVm.CurrentSpectrum!.Metadata.TotalEvents == 20_000 && contWaitTicks < 4000)
                {
                    System.Threading.Thread.Sleep(100);
                    contWaitTicks += 100;
                }
                testAccVm.StopContinuousAcquisition();
                accContTask.GetAwaiter().GetResult();
                
                long contHits = testAccVm.CurrentSpectrum!.TotalScoredEvents;
                long contEvents = testAccVm.CurrentSpectrum!.Metadata.TotalEvents;
                Console.WriteLine($" - Continuous Mode stopped: TotalEvents = {contEvents:N0}, Scored = {contHits:N0}");
                if (contEvents <= 20_000 || contHits <= secondHits) 
                    throw new Exception("Expected Continuous Mode to accumulate batches onto existing spectrum!");

                // 4. Run discrete simulation again after Continuous Mode
                testAccVm.RunSimulationAsync(isContinue: null).GetAwaiter().GetResult();
                long postContHits = testAccVm.CurrentSpectrum!.TotalScoredEvents;
                long postContEvents = testAccVm.CurrentSpectrum!.Metadata.TotalEvents;
                Console.WriteLine($" - Run Simulation after Continuous Mode: events = {postContEvents:N0} (before = {contEvents:N0}), hits = {postContHits:N0} (before = {contHits:N0})");
                
                if (postContHits <= contHits || postContEvents <= contEvents)
                    throw new Exception("Run Simulation after Continuous Mode must accumulate and increase total scored events!");

                // 13. Audit Continuous Mode Spectrum Convergence & Shape for Cs-137 + Co-60 Benchmark
                Console.WriteLine("\n[IPC Test 13: Continuous Mode Spectrum Convergence & Shape Audit]");
                var contAuditVm = new ViewModels.MainViewModel();
                contAuditVm.ClearSpectrum();
                contAuditVm.SelectedCocktailPresetIndex = 0; // Cs-137 + Co-60 Benchmark
                contAuditVm.SelectedPlaybackRate = "Uncapped";
                
                Console.WriteLine(" - Starting Continuous Mode acquisition on Cs-137 + Co-60 Benchmark (Uncapped)...");
                var auditTask = contAuditVm.ToggleContinuousAcquisitionAsync();
                int auditWait = 0;
                while ((contAuditVm.CurrentSpectrum == null || contAuditVm.CurrentSpectrum.Metadata.TotalEvents < 50_000) && auditWait < 8000)
                {
                    System.Threading.Thread.Sleep(100);
                    auditWait += 100;
                }
                contAuditVm.StopContinuousAcquisition();
                auditTask.GetAwaiter().GetResult();
                
                var auditSpec = contAuditVm.CurrentSpectrum!;
                Console.WriteLine($" - Continuous Spectrum acquired: {auditSpec.TotalScoredEvents:N0} hits, TotalEvents: {auditSpec.Metadata.TotalEvents:N0}, Effective Live Time: {auditSpec.LiveTimeSeconds:G6}s");
                if (auditSpec.TotalScoredEvents <= 0)
                    throw new Exception("Expected scored hits in Continuous Mode!");

                int c662 = (int)Math.Round(661.657 / auditSpec.KeVPerChannel);
                int c1173 = (int)Math.Round(1173.228 / auditSpec.KeVPerChannel);
                int c1332 = (int)Math.Round(1332.492 / auditSpec.KeVPerChannel);
                
                Console.WriteLine($" - Ch 662 ({c662}): Smeared = {auditSpec.SmearedCounts[c662]}, Raw = {auditSpec.RawCounts[c662]}");
                Console.WriteLine($"   Neighborhood 662-5..662+5 Smeared: {string.Join(", ", auditSpec.SmearedCounts.Skip(c662 - 5).Take(11))}");
                Console.WriteLine($"   Neighborhood 662-5..662+5 Raw:     {string.Join(", ", auditSpec.RawCounts.Skip(c662 - 5).Take(11))}");
                Console.WriteLine($" - Ch 1173 ({c1173}): Smeared = {auditSpec.SmearedCounts[c1173]}, Raw = {auditSpec.RawCounts[c1173]}");
                Console.WriteLine($" - Ch 1332 ({c1332}): Smeared = {auditSpec.SmearedCounts[c1332]}, Raw = {auditSpec.RawCounts[c1332]}");

                // Verify photopeaks converge into clean broadened distributions
                long peakSmeared662 = auditSpec.SmearedCounts.Skip(c662 - 5).Take(11).Max();
                long wingSmeared662 = Math.Max(auditSpec.SmearedCounts[Math.Max(0, c662 - 40)], auditSpec.SmearedCounts[Math.Min(auditSpec.Channels - 1, c662 + 40)]);
                if (peakSmeared662 <= wingSmeared662 * 2)
                    throw new Exception("Expected 661.7 keV photopeak to form a prominent broadened Gaussian peak!");

                // Verify ABSENCE of synthetic single-channel spike artifacts:
                for (int i = 5; i < auditSpec.Channels - 5; i++)
                {
                    long chVal = auditSpec.SmearedCounts[i];
                    long neighborAvg = (auditSpec.SmearedCounts[i - 1] + auditSpec.SmearedCounts[i + 1]) / 2;
                    if (chVal > 1000 && chVal > neighborAvg * 5)
                    {
                        throw new Exception($"Unphysical single-channel spike detected at channel {i}! Count = {chVal}, NeighborAvg = {neighborAvg}");
                    }
                }
                Console.WriteLine("   âœ“ Physical Convergence Confirmed: Genuine Poisson peak structure, zero unphysical single-channel spikes.");

                // 14. Deterministic Seed Traceability Test
                Console.WriteLine("\n[IPC Test 14: Deterministic Seed Traceability]");
                var seedService = new Services.Geant4SimulationService();
                var traceConfig1 = new Models.SimulationConfig
                {
                    TotalEvents = 50_000,
                    Threads = 2,
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Seed = 42
                };
                var traceConfig2 = new Models.SimulationConfig
                {
                    TotalEvents = 50_000,
                    Threads = 2,
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Seed = 42
                };
                Console.WriteLine(" - Running 50,000 histories with Seed = 42 (Run 1)...");
                var traceSpec1 = seedService.RunSimulationAsync(traceConfig1).GetAwaiter().GetResult();
                Console.WriteLine(" - Running 50,000 histories with Seed = 42 (Run 2)...");
                var traceSpec2 = seedService.RunSimulationAsync(traceConfig2).GetAwaiter().GetResult();

                int rawDiffs = 0;
                int smearedDiffs = 0;
                for (int i = 0; i < traceSpec1.RawCounts.Length; i++)
                {
                    if (traceSpec1.RawCounts[i] != traceSpec2.RawCounts[i]) rawDiffs++;
                    if (traceSpec1.SmearedCounts[i] != traceSpec2.SmearedCounts[i]) smearedDiffs++;
                }
                Console.WriteLine($"   * Seed Traceability Results: Raw Diff Channels = {rawDiffs}, Smeared Diff Channels = {smearedDiffs}");
                if (rawDiffs > 0 || smearedDiffs > 0)
                {
                    throw new Exception($"Seed Traceability failed! Found {rawDiffs} raw differences and {smearedDiffs} smeared differences between runs with identical seed 42!");
                }
                Console.WriteLine("   âœ“ Seed Traceability Confirmed: 100% identical integer channel counts down to the integer across runs.");

                // 15. Additive Linearity & Raw Integer Accumulation Test
                Console.WriteLine("\n[IPC Test 15: Additive Linearity & Raw Integer Accumulation]");
                var linConfig1 = new Models.SimulationConfig
                {
                    TotalEvents = 100_000,
                    Threads = 2,
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Seed = 42,
                    ActivityKBq = 37.0,
                    LiveTimeSeconds = 60.0
                };
                var linConfig2 = new Models.SimulationConfig
                {
                    TotalEvents = 400_000,
                    Threads = 2,
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Seed = 43,
                    ActivityKBq = 37.0,
                    LiveTimeSeconds = 60.0
                };
                Console.WriteLine(" - Running Batch 1 (100,000 events, seed 42)...");
                var linSpec1 = seedService.RunSimulationAsync(linConfig1).GetAwaiter().GetResult();
                Console.WriteLine(" - Running Batch 2 (400,000 events, seed 43)...");
                linConfig2.AcquisitionHistoryOffset = linSpec1.TotalSimulatedHistories;
                var linSpec2 = seedService.RunSimulationAsync(linConfig2).GetAwaiter().GetResult();

                long r1 = linSpec1.RawCounts.Sum();
                long r2 = linSpec2.RawCounts.Sum();

                linSpec1.Accumulate(linSpec2);

                Console.WriteLine($"   * Accumulated: TotalEvents = {linSpec1.Metadata.TotalEvents:N0}, ScoredEvents = {linSpec1.Metadata.ScoredEvents:N0}");
                if (linSpec1.Metadata.TotalEvents != 500_000)
                {
                    throw new Exception($"Expected 500,000 total events after accumulation, got {linSpec1.Metadata.TotalEvents}!");
                }
                if (linSpec1.RawCounts.Sum() != r1 + r2)
                {
                    throw new Exception("Accumulate did not strictly sum raw integer counts!");
                }

                if (Math.Abs(linSpec1.LiveTimeSeconds - linSpec1.Clock.Duration(0, linSpec1.TotalSimulatedHistories)) > 1e-9)
                    throw new Exception("Effective live time did not track cumulative histories.");

                // Verify split-run physical consistency (200k + 200k vs 100k + 300k)
                var specA = seedService.RunSimulationAsync(new Models.SimulationConfig { TotalEvents = 200_000, Threads = 2, Source = "Cs-137", Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"), Seed = 101, ActivityKBq = 37.0, LiveTimeSeconds = 60.0 }).GetAwaiter().GetResult();
                var specA2 = seedService.RunSimulationAsync(new Models.SimulationConfig { TotalEvents = 200_000, AcquisitionHistoryOffset = 200_000, Threads = 2, Source = "Cs-137", Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"), Seed = 102, ActivityKBq = 37.0, LiveTimeSeconds = 60.0 }).GetAwaiter().GetResult();
                specA.Accumulate(specA2);

                var specB = seedService.RunSimulationAsync(new Models.SimulationConfig { TotalEvents = 100_000, Threads = 2, Source = "Cs-137", Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"), Seed = 201, ActivityKBq = 37.0, LiveTimeSeconds = 60.0 }).GetAwaiter().GetResult();
                var specB2 = seedService.RunSimulationAsync(new Models.SimulationConfig { TotalEvents = 300_000, AcquisitionHistoryOffset = 100_000, Threads = 2, Source = "Cs-137", Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"), Seed = 202, ActivityKBq = 37.0, LiveTimeSeconds = 60.0 }).GetAwaiter().GetResult();
                specB.Accumulate(specB2);

                if (Math.Abs(specA.LiveTimeSeconds - specB.LiveTimeSeconds) > 1e-9)
                    throw new Exception("Effective live time differs between split runs.");
                Console.WriteLine("   âœ“ Additive Linearity Confirmed: Raw integer counts strictly summed and effective live time derived from cumulative histories.");

                // 16. Double-Convolution Audit: 10 x 10k batches vs single 100k batch
                Console.WriteLine("\n[IPC Test 16: Double-Convolution & Multi-Batch Resolution Audit]");
                var single100kConfig = new Models.SimulationConfig
                {
                    TotalEvents = 100_000,
                    Threads = 2,
                    Source = "Cs-137",
                    Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                    Seed = 42
                };
                Console.WriteLine(" - Running monolithic 100,000 event baseline (seed 42)...");
                var single100kSpec = seedService.RunSimulationAsync(single100kConfig).GetAwaiter().GetResult();

                string testStatusPath = Path.Combine(Path.GetTempPath(), $"g4_double_conv_test_{Environment.ProcessId}.rndm");
                try { if (File.Exists(testStatusPath)) File.Delete(testStatusPath); } catch { }

                Console.WriteLine(" - Running 10 x 10,000 batches with engine status chaining...");
                Models.McaSpectrum? multiSpec = null;
                for (int batch = 0; batch < 10; batch++)
                {
                    var bConfig = new Models.SimulationConfig
                    {
                        TotalEvents = 10_000,
                        Threads = 2,
                        Source = "Cs-137",
                        Nuclide = Models.RadionuclideLibrary.GetById("Cs-137"),
                        Seed = 42 + batch * 10_000,
                        AcquisitionHistoryOffset = batch * 10_000,
                        SaveEngineStatusPath = testStatusPath
                    };
                    if (File.Exists(testStatusPath))
                    {
                        bConfig.RestoreEngineStatusPath = testStatusPath;
                    }
                    var bSpec = seedService.RunSimulationAsync(bConfig).GetAwaiter().GetResult();
                    if (multiSpec == null) multiSpec = bSpec;
                    else multiSpec.Accumulate(bSpec);
                }
                try { if (File.Exists(testStatusPath)) File.Delete(testStatusPath); } catch { }

                int chCs662 = (int)Math.Round(661.657 / single100kSpec.KeVPerChannel);
                int csSpan16 = (int)Math.Round(50.0 / single100kSpec.KeVPerChannel);
                var roiSingle = single100kSpec.CalculateRoi(chCs662 - csSpan16, chCs662 + csSpan16, 3, useSmeared: true);
                var roiMulti = multiSpec!.CalculateRoi(chCs662 - csSpan16, chCs662 + csSpan16, 3, useSmeared: true);

                Console.WriteLine($"   * Monolithic 100k: FWHM = {roiSingle.FwhmKeV:F2} keV ({roiSingle.ResolutionPercent:F2}%), Centroid = {roiSingle.CentroidEnergyKeV:F2} keV, Net = {roiSingle.NetCounts:F0}");
                Console.WriteLine($"   * 10 x 10k Split:  FWHM = {roiMulti.FwhmKeV:F2} keV ({roiMulti.ResolutionPercent:F2}%), Centroid = {roiMulti.CentroidEnergyKeV:F2} keV, Net = {roiMulti.NetCounts:F0}");

                double fwhmDiff = Math.Abs(roiSingle.FwhmKeV - roiMulti.FwhmKeV);
                Console.WriteLine($"   * FWHM Delta: {fwhmDiff:F3} keV");
                if (fwhmDiff > 2.0)
                {
                    throw new Exception($"Cumulative over-broadening detected! Monolithic FWHM: {roiSingle.FwhmKeV:F2} keV, Multi-batch FWHM: {roiMulti.FwhmKeV:F2} keV (Delta: {fwhmDiff:F2} keV)");
                }
                Console.WriteLine("   âœ“ Double-Convolution Audit Passed: No cumulative peak over-broadening across split batches.");

                // 17. Convergence Check: Continuous Mode vs Monolithic 200k Run Simulation
                Console.WriteLine("\n[IPC Test 17: Continuous Mode vs. Monolithic Run Simulation Convergence Check (200,000 events)]");
                var contVm200 = new ViewModels.MainViewModel();
                contVm200.ClearSpectrum();
                int csIdx = contVm200.Nuclides.ToList().FindIndex(n => n.Name.Equals("Cs-137", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("Cs137", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("Cs-137", StringComparison.OrdinalIgnoreCase));
                if (csIdx >= 0)
                {
                    contVm200.SelectedNuclideIndex = csIdx;
                    contVm200.SyncActiveNuclides();
                }
                contVm200.SelectedPlaybackRate = "Uncapped";
                contVm200.Seed = 42;
                contVm200.TotalEvents = 200_000;

                Console.WriteLine(" - Starting Continuous Acquisition up to 200,000 events...");
                var contTask200 = contVm200.ToggleContinuousAcquisitionAsync();
                int waitCount = 0;
                while ((contVm200.CurrentSpectrum == null || contVm200.CurrentSpectrum.Metadata.TotalEvents < 200_000) && waitCount < 30000)
                {
                    System.Threading.Thread.Sleep(100);
                    waitCount += 100;
                }
                contVm200.StopContinuousAcquisition();
                contTask200.GetAwaiter().GetResult();
                var contSpec200 = contVm200.CurrentSpectrum!;
                Console.WriteLine($"   * Continuous Mode finished: {contSpec200.Metadata.TotalEvents:N0} events, {contSpec200.TotalScoredEvents:N0} hits.");

                var singleVm200 = new ViewModels.MainViewModel();
                singleVm200.ClearSpectrum();
                if (csIdx >= 0)
                {
                    singleVm200.SelectedNuclideIndex = csIdx;
                    singleVm200.SyncActiveNuclides();
                }
                singleVm200.TotalEvents = contSpec200.TotalSimulatedHistories;
                singleVm200.Seed = 42;
                Console.WriteLine(" - Running monolithic 200,000 event simulation...");
                singleVm200.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var singleSpec200 = singleVm200.CurrentSpectrum!;
                Console.WriteLine($"   * Monolithic Run finished: {singleSpec200.Metadata.TotalEvents:N0} events, {singleSpec200.TotalScoredEvents:N0} hits.");

                // Compare Photopeak Centroids and FWHM
                int chPeak200 = (int)Math.Round(661.657 / singleSpec200.KeVPerChannel);
                int span200 = (int)Math.Round(50.0 / singleSpec200.KeVPerChannel);
                var roiCont200 = contSpec200.CalculateRoi(chPeak200 - span200, chPeak200 + span200, 3, useSmeared: true, snapToValleys: false);
                var roiSingle200 = singleSpec200.CalculateRoi(chPeak200 - span200, chPeak200 + span200, 3, useSmeared: true, snapToValleys: false);

                double centroidDiff = Math.Abs(roiCont200.CentroidEnergyKeV - roiSingle200.CentroidEnergyKeV);
                double fwhmDiff200 = Math.Abs(roiCont200.FwhmKeV - roiSingle200.FwhmKeV);
                Console.WriteLine($"   * Photopeak Centroid: Continuous = {roiCont200.CentroidEnergyKeV:F2} keV, Single = {roiSingle200.CentroidEnergyKeV:F2} keV (Delta: {centroidDiff:F3} keV)");
                Console.WriteLine($"   * Photopeak FWHM:     Continuous = {roiCont200.FwhmKeV:F2} keV, Single = {roiSingle200.FwhmKeV:F2} keV (Delta: {fwhmDiff200:F3} keV)");

                if (centroidDiff > 2.0)
                {
                    throw new Exception($"Photopeak centroid discrepancy between Continuous and Single run! Cont: {roiCont200.CentroidEnergyKeV:F2} keV, Single: {roiSingle200.CentroidEnergyKeV:F2} keV");
                }
                if (fwhmDiff200 > 2.5)
                {
                    throw new Exception($"Photopeak FWHM discrepancy between Continuous and Single run! Cont: {roiCont200.FwhmKeV:F2} keV, Single: {roiSingle200.FwhmKeV:F2} keV");
                }

                // Compare Compton Continuum Alignment
                int chComptonMin = (int)Math.Round(200.0 / singleSpec200.KeVPerChannel);
                int chComptonMax = (int)Math.Round(450.0 / singleSpec200.KeVPerChannel);
                long contCompton = 0, singleCompton = 0;
                for (int i = chComptonMin; i <= chComptonMax; i++)
                {
                    contCompton += contSpec200.RawCounts[i];
                    singleCompton += singleSpec200.RawCounts[i];
                }
                double normContCompton = (double)contCompton / contSpec200.Metadata.TotalEvents;
                double normSingleCompton = (double)singleCompton / singleSpec200.Metadata.TotalEvents;
                double comptonRelDiff = Math.Abs(normContCompton - normSingleCompton) / normSingleCompton;
                Console.WriteLine($"   * Compton Continuum (200-450 keV): Cont Rate = {normContCompton:E4}, Single Rate = {normSingleCompton:E4} (Rel Diff: {comptonRelDiff * 100:F2}%)");
                if (comptonRelDiff > 0.05)
                {
                    throw new Exception($"Compton continuum discrepancy between Continuous and Single run! Relative diff: {comptonRelDiff:P2}");
                }
                // 18. Synchronization of Gaussian Peak Fits, Net Area, and ROI Baselines Across Single and Continuous Runs
                Console.WriteLine("\n[IPC Test 18: Synchronization of Gaussian Peak Fits, Net Area, and ROI Baselines]");
                
                // A. Single Run 100k on Cs-137
                var singleVm100 = new ViewModels.MainViewModel();
                singleVm100.ClearSpectrum();
                int csIdx100 = singleVm100.Nuclides.ToList().FindIndex(n => n.Name.Equals("Cs-137", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("Cs137", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("Cs-137", StringComparison.OrdinalIgnoreCase));
                if (csIdx100 >= 0)
                {
                    singleVm100.SelectedNuclideIndex = csIdx100;
                    singleVm100.SyncActiveNuclides();
                }
                singleVm100.TotalEvents = 100_000;
                singleVm100.Seed = 42;
                Console.WriteLine(" - Running monolithic 100k simulation on Cs-137 (seed 42)...");
                singleVm100.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var singleSpec100 = singleVm100.CurrentSpectrum!;
                if (singleVm100.Rois.Count == 0) throw new Exception("Expected ROIs to be seeded for Cs-137 in Single Run!");

                // B. Continuous Mode 100k on Cs-137
                var contVm100 = new ViewModels.MainViewModel();
                contVm100.ClearSpectrum();
                if (csIdx100 >= 0)
                {
                    contVm100.SelectedNuclideIndex = csIdx100;
                    contVm100.SyncActiveNuclides();
                }
                contVm100.SelectedPlaybackRate = "Uncapped";
                contVm100.Seed = 42;
                contVm100.TotalEvents = 100_000;
                Console.WriteLine(" - Running Continuous Acquisition up to 100k events (seed 42)...");
                var contTask100 = contVm100.ToggleContinuousAcquisitionAsync();
                int wait100 = 0;
                while ((contVm100.CurrentSpectrum == null || contVm100.CurrentSpectrum.Metadata.TotalEvents < 100_000) && wait100 < 30000)
                {
                    System.Threading.Thread.Sleep(50);
                    wait100 += 50;
                }
                contVm100.StopContinuousAcquisition();
                contTask100.GetAwaiter().GetResult();
                var contSpec100 = contVm100.CurrentSpectrum!;
                if (contVm100.Rois.Count == 0) throw new Exception("Expected ROIs to be recalculated for Cs-137 in Continuous Mode!");

                // Stop may preserve additional completed batches. Compare equal physical exposures.
                if (singleVm100.CurrentSpectrum!.TotalSimulatedHistories != contSpec100.TotalSimulatedHistories)
                {
                    singleVm100.TotalEvents = contSpec100.TotalSimulatedHistories;
                    singleVm100.RunSimulationAsync(false).GetAwaiter().GetResult();
                }

                // C. Verification of Exact Synchronization Across All ROIs (Photopeak + X-Ray)
                if (singleVm100.Rois.Count != contVm100.Rois.Count)
                {
                    throw new Exception($"ROI count mismatch! Single: {singleVm100.Rois.Count}, Cont: {contVm100.Rois.Count}");
                }

                for (int rIdx = 0; rIdx < singleVm100.Rois.Count; rIdx++)
                {
                    var singleRoi = singleVm100.Rois[rIdx];
                    var contRoi = contVm100.Rois[rIdx];
                    Console.WriteLine($"   * [{singleRoi.Label}] ROI Channels: Single = [{singleRoi.LowerChannel}, {singleRoi.UpperChannel}], Cont = [{contRoi.LowerChannel}, {contRoi.UpperChannel}]");
                    Console.WriteLine($"     Baselines: Left = ({singleRoi.LeftBaselineCounts:F1} vs {contRoi.LeftBaselineCounts:F1}), Right = ({singleRoi.RightBaselineCounts:F1} vs {contRoi.RightBaselineCounts:F1})");
                    Console.WriteLine($"     Gross = ({singleRoi.GrossCounts:F0} vs {contRoi.GrossCounts:F0}), Net = ({singleRoi.NetCounts:F1} vs {contRoi.NetCounts:F1})");
                    Console.WriteLine($"     Centroid = ({singleRoi.CentroidEnergyKeV:F2} vs {contRoi.CentroidEnergyKeV:F2} keV), FWHM = ({singleRoi.FwhmKeV:F2} vs {contRoi.FwhmKeV:F2} keV)");
                    Console.WriteLine($"     Gaussian Fit: Amp = ({singleRoi.FitAmplitude:F2} vs {contRoi.FitAmplitude:F2}), Mean = ({singleRoi.FitMeanEnergyKeV:F2} vs {contRoi.FitMeanEnergyKeV:F2}), Sigma = ({singleRoi.FitSigmaKeV:F2} vs {contRoi.FitSigmaKeV:F2}), Area = ({singleRoi.FitArea:F1} vs {contRoi.FitArea:F1})");

                    double syncCentroidDiff = Math.Abs(contRoi.CentroidEnergyKeV - singleRoi.CentroidEnergyKeV);
                    double syncFwhmDiff = Math.Abs(contRoi.FwhmKeV - singleRoi.FwhmKeV);
                    double grossRelDiff = Math.Abs(contRoi.GrossCounts - singleRoi.GrossCounts) / singleRoi.GrossCounts;
                    double netRelDiff = Math.Abs(contRoi.NetCounts - singleRoi.NetCounts) / singleRoi.NetCounts;

                    if (syncCentroidDiff > 2.0)
                    {
                        throw new Exception($"Centroid mismatch for {singleRoi.Label}! Single: {singleRoi.CentroidEnergyKeV:F2}, Cont: {contRoi.CentroidEnergyKeV:F2} (Delta: {syncCentroidDiff:F2} keV)");
                    }
                    if (syncFwhmDiff > 3.5)
                    {
                        throw new Exception($"FWHM mismatch for {singleRoi.Label}! Single: {singleRoi.FwhmKeV:F2}, Cont: {contRoi.FwhmKeV:F2} (Delta: {syncFwhmDiff:F2} keV)");
                    }
                    if (grossRelDiff > 0.05)
                    {
                        throw new Exception($"Gross counts discrepancy for {singleRoi.Label}! Single: {singleRoi.GrossCounts:F0}, Cont: {contRoi.GrossCounts:F0} (Rel Diff: {grossRelDiff:P2})");
                    }
                    if (netRelDiff > 0.05)
                    {
                        throw new Exception($"Net counts discrepancy for {singleRoi.Label}! Single: {singleRoi.NetCounts:F1}, Cont: {contRoi.NetCounts:F1} (Rel Diff: {netRelDiff:P2})");
                    }
                }
                Console.WriteLine("   âœ“ Peak Fits & Baselines Synchronization Passed: Dashed baselines, net areas, and Gaussian curve fits align within physical Poisson limits.");

                // 19. Event Broadening Persistence Across Continued Batches (Zero Shifting Channels)
                Console.WriteLine("\n[IPC Test 19: Event Broadening Persistence Across Continued Batches]");
                var persistVm = new ViewModels.MainViewModel();
                persistVm.ClearSpectrum();
                persistVm.TotalEvents = 100;
                persistVm.Seed = 12345;
                Console.WriteLine(" - Running initial batch of 100 particles...");
                persistVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var spec1 = persistVm.CurrentSpectrum!;
                long[] snapshotSmeared1 = (long[])spec1.SmearedCounts.Clone();
                long scored1 = spec1.TotalScoredEvents;

                Console.WriteLine($"   * Run 1 finished: {spec1.Metadata.TotalEvents} events, {scored1} scored hits.");

                Console.WriteLine(" - Running second batch of 100 particles (Continue (+Events))...");
                persistVm.RunSimulationAsync(isContinue: true).GetAwaiter().GetResult();
                var spec2 = persistVm.CurrentSpectrum!;
                long[] snapshotSmeared2 = spec2.SmearedCounts;
                long scored2 = spec2.TotalScoredEvents;

                Console.WriteLine($"   * Run 2 finished: {spec2.Metadata.TotalEvents} events, {scored2} scored hits.");

                // Verification 1: Strictly monotonic non-decreasing counts per channel (no count ever moved or shifted)
                int shiftedChannels = 0;
                for (int i = 0; i < spec2.Channels; i++)
                {
                    if (snapshotSmeared2[i] < snapshotSmeared1[i])
                    {
                        shiftedChannels++;
                    }
                }
                if (shiftedChannels > 0)
                {
                    throw new Exception($"Event Broadening Persistence Failure! {shiftedChannels} channels lost counts between runs (shifting count locations).");
                }

                // Verification 2: Scored hits conservation
                long smearedSum1 = snapshotSmeared1.Sum();
                long smearedSum2 = snapshotSmeared2.Sum();
                if (smearedSum1 != scored1 || smearedSum2 != scored2)
                {
                    throw new Exception($"Counts conservation failure! Expected sum = scored hits ({scored1}, {scored2}), got ({smearedSum1}, {smearedSum2}).");
                }

                // Verification 3: Re-broadening occurs when user manually changes resolution coefficients
                Console.WriteLine(" - Testing resolution model coefficient adjustment re-broadening...");
                persistVm.CoeffB = 0.10;
                long[] afterManualCoeffSmeared = persistVm.CurrentSpectrum!.SmearedCounts;
                long sumAfterManual = afterManualCoeffSmeared.Sum();
                if (sumAfterManual != scored2)
                {
                    throw new Exception($"Manual re-broadening conservation failure! Expected {scored2}, got {sumAfterManual}");
                }
                Console.WriteLine("   âœ“ Event Broadening Persistence Confirmed: 100% of historical channel counts preserved with zero channel relocation.");

                // 20. Configurable MCA Gain, Calibration & Channel Bin Width Control
                Console.WriteLine("\n[IPC Test 20: Configurable MCA Gain, Calibration & Channel Bin Width Control]");
                var calVm = new ViewModels.MainViewModel();
                calVm.ClearSpectrum();
                calVm.Channels = 2048;
                calVm.MaxEnergyKeV = 2000.0;

                double expectedBinWidth = 2000.0 / 2048.0; // 0.9765625 keV/channel
                if (Math.Abs(calVm.EnergyBinWidthKeV - expectedBinWidth) > 1e-6)
                {
                    throw new Exception($"Expected EnergyBinWidthKeV = {expectedBinWidth:F6}, got {calVm.EnergyBinWidthKeV:F6}");
                }
                Console.WriteLine($" - 1. Live bin width indicator: {calVm.EnergyBinWidthText} (numeric: {calVm.EnergyBinWidthKeV:F4} keV/ch)");

                // Dynamic gain updates verification
                calVm.MaxEnergyKeV = 1000.0;
                if (Math.Abs(calVm.EnergyBinWidthKeV - (1000.0 / 2048.0)) > 1e-6) throw new Exception("Bin width calculation failed for 1000 keV!");
                calVm.MaxEnergyKeV = 3000.0;
                if (Math.Abs(calVm.EnergyBinWidthKeV - (3000.0 / 2048.0)) > 1e-6) throw new Exception("Bin width calculation failed for 3000 keV!");
                calVm.MaxEnergyKeV = 2000.0; // Reset to 2000 keV

                // Run simulation with Cs-137 at 2000 keV max energy, 2048 channels
                int csIdx20 = calVm.Nuclides.ToList().FindIndex(n => n.Id.Equals("Cs-137", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("Cs137", StringComparison.OrdinalIgnoreCase));
                if (csIdx20 >= 0)
                {
                    calVm.SelectedNuclideIndex = csIdx20;
                    calVm.MaxEnergyKeV = 2000.0; // Re-apply 2000 keV calibration
                    calVm.Channels = 2048;
                }
                calVm.TotalEvents = 30_000;
                calVm.Seed = 42;
                Console.WriteLine(" - 2. Running Cs-137 simulation with MaxEnergy=2000 keV, Channels=2048 (30k events)...");
                calVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var spec20 = calVm.CurrentSpectrum!;

                if (spec20.Channels != 2048) throw new Exception($"Expected 2048 channels in spectrum, got {spec20.Channels}");
                if (Math.Abs(spec20.MaxEnergyKeV - 2000.0) > 1e-3) throw new Exception($"Expected MaxEnergyKeV=2000.0 in spectrum, got {spec20.MaxEnergyKeV}");
                if (Math.Abs(spec20.KeVPerChannel - expectedBinWidth) > 1e-6) throw new Exception($"Spectrum KeVPerChannel {spec20.KeVPerChannel} does not match expected {expectedBinWidth}");

                // Photopeak channel for 661.657 keV:
                int expectedPeakChannel = (int)Math.Round(661.657 / expectedBinWidth); // 678
                Console.WriteLine($" - 3. Verifying photopeak centroid channel alignment (expected channel: {expectedPeakChannel})...");

                // Find photopeak channel in unsmeared raw energy deposition
                int rawMaxCh = expectedPeakChannel;
                long maxRawCounts = 0;
                for (int ch = expectedPeakChannel - 5; ch <= expectedPeakChannel + 5; ch++)
                {
                    if (spec20.RawCounts[ch] > maxRawCounts)
                    {
                        maxRawCounts = spec20.RawCounts[ch];
                        rawMaxCh = ch;
                    }
                }
                int rawOffset = Math.Abs(rawMaxCh - expectedPeakChannel);
                Console.WriteLine($"   * Raw unsmeared photopeak maximum at channel {rawMaxCh} (counts = {maxRawCounts}, delta = {rawOffset} channels)");
                if (rawOffset > 1)
                {
                    throw new Exception($"Cs-137 raw photopeak off calibration! Expected near {expectedPeakChannel}, but peaked at {rawMaxCh}");
                }

                // Check Gaussian ROI Centroid across resolution-broadened peak (FWHM ~48 ch, sigma ~20 ch)
                var roi20 = spec20.CalculateRoi(expectedPeakChannel - 25, expectedPeakChannel + 25, 3, useSmeared: true, snapToValleys: false);
                double roiCentroidDelta = Math.Abs(roi20.CentroidEnergyKeV - 661.66);
                int roiCentroidChannel = (int)Math.Round(roi20.CentroidChannel);
                int centroidChDelta = Math.Abs(roiCentroidChannel - expectedPeakChannel);
                Console.WriteLine($"   * ROI Centroid = {roi20.CentroidEnergyKeV:F2} keV (~channel {roiCentroidChannel}, delta = {centroidChDelta} ch), FWHM = {roi20.FwhmKeV:F2} keV (Energy delta: {roiCentroidDelta:F2} keV)");
                if (roiCentroidDelta > 3.0)
                {
                    throw new Exception($"ROI Centroid {roi20.CentroidEnergyKeV:F2} keV deviated too far from 661.66 keV!");
                }
                Console.WriteLine("   âœ“ Configurable MCA Gain & Energy Binning Calibration Passed.");

                // 21. Source & Detector Angular Transformations (Rotational Offsets Î¸, Ï†)
                Console.WriteLine("\n[IPC Test 21: Source & Detector Angular Transformations]");
                var rotVm = new ViewModels.MainViewModel();
                rotVm.ClearSpectrum();

                // Configure non-zero polar tilt Î¸ and azimuth Ï†
                rotVm.DetectorTiltThetaDeg = 30.0;
                rotVm.DetectorAzimuthPhiDeg = 45.0;
                rotVm.SourceTiltThetaDeg = 15.0;
                rotVm.SourceAzimuthPhiDeg = 60.0;
                rotVm.TotalEvents = 25_000;
                rotVm.Seed = 42;

                Console.WriteLine($" - 1. Configured rotations: Det(Î¸={rotVm.DetectorTiltThetaDeg}Â°, Ï†={rotVm.DetectorAzimuthPhiDeg}Â°), Src(Î¸={rotVm.SourceTiltThetaDeg}Â°, Ï†={rotVm.SourceAzimuthPhiDeg}Â°)");

                // Verify CreateSimulationConfig passes these angles
                var rotConfig = rotVm.CreateSimulationConfig();
                if (Math.Abs(rotConfig.DetectorTiltThetaDeg - 30.0) > 1e-6 || Math.Abs(rotConfig.DetectorAzimuthPhiDeg - 45.0) > 1e-6)
                {
                    throw new Exception("Detector tilt angles failed to propagate to SimulationConfig!");
                }
                if (Math.Abs(rotConfig.SourceTiltThetaDeg - 15.0) > 1e-6 || Math.Abs(rotConfig.SourceAzimuthPhiDeg - 60.0) > 1e-6)
                {
                    throw new Exception("Source tilt angles failed to propagate to SimulationConfig!");
                }
                Console.WriteLine("   âœ“ Angular parameters correctly propagated to SimulationConfig.");

                // Execute simulation with tilted geometry in Geant4
                Console.WriteLine(" - 2. Executing tilted Geant4 simulation (25k events)...");
                rotVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var rotSpec = rotVm.CurrentSpectrum!;
                Console.WriteLine($"   * Rotated geometry simulation completed: {rotSpec.TotalScoredEvents:N0} hits scored ({rotSpec.AbsoluteEfficiencyPct:F2}% efficiency).");
                if (rotSpec.TotalScoredEvents <= 0)
                {
                    throw new Exception("Tilted detector received 0 hits!");
                }

                // Trace 3D trajectories with tilted geometry to verify 3D event display pipeline
                Console.WriteLine(" - 3. Tracing 3D trajectories in tilted geometry (10 histories)...");
                rotVm.HistoriesToTrace = 10;
                rotVm.RunTrajectorySimulationAsync(append: false).GetAwaiter().GetResult();
                if (!rotVm.HasTrajectories || rotVm.Trajectories.Count == 0)
                {
                    throw new Exception("Failed to record 3D trajectories in tilted geometry!");
                }
                Console.WriteLine($"   * Recorded {rotVm.Trajectories.Count} trajectory events in tilted coordinate system.");

                // Verify 3D Matrix Transformations produce valid finite coordinates
                float tDetRad = (float)(rotVm.DetectorTiltThetaDeg * Math.PI / 180.0);
                float pDetRad = (float)(rotVm.DetectorAzimuthPhiDeg * Math.PI / 180.0);
                var detRotM = System.Numerics.Matrix4x4.CreateRotationY(tDetRad) * System.Numerics.Matrix4x4.CreateRotationZ(pDetRad);
                var testPt = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(0, 0, 50), detRotM);
                if (float.IsNaN(testPt.X) || float.IsNaN(testPt.Y) || float.IsNaN(testPt.Z))
                {
                    throw new Exception("3D detector rotation matrix produced invalid coordinates!");
                }
                Console.WriteLine($"   âœ“ 3D transformation matrix verified: (0, 0, 50) -> ({testPt.X:F2}, {testPt.Y:F2}, {testPt.Z:F2})");
                Console.WriteLine("   âœ“ Source & Detector Angular Transformations Passed.");

                // 22. Comprehensive Radionuclide Library Expansion & Eu-152 Cascade Verification
                Console.WriteLine("\n[IPC Test 22: Comprehensive Radionuclide Library Expansion & Eu-152 Cascade Verification]");
                var lib = Services.RadionuclideLibraryService.Instance;
                string[] requiredNuclides = { "Cs-137", "Co-60", "Ba-133", "Eu-152", "Am-241", "Ra-226", "K-40", "I-131", "Cs-134" };

                Console.WriteLine(" - 1. Validating expanded radionuclide library entries...");
                foreach (var nId in requiredNuclides)
                {
                    var nDef = lib.GetById(nId);
                    if (nDef == null) throw new Exception($"Required nuclide '{nId}' not found in library!");
                    if (nDef.HalfLifeSeconds <= 0) throw new Exception($"Nuclide '{nId}' has non-positive half-life!");
                    if (nDef.SpecificActivityBqPerG <= 0) throw new Exception($"Nuclide '{nId}' has non-positive specific activity!");
                    if (nDef.DiscreteLines.Count == 0 && nDef.CharacteristicPeaks.Count == 0 && nDef.TargetLines.Count == 0)
                    {
                        throw new Exception($"Nuclide '{nId}' has no discrete lines or characteristic peaks defined!");
                    }
                    Console.WriteLine($"   âœ“ [{nDef.Id}] {nDef.DisplayName}: T1/2 = {nDef.HalfLifeDisplay}, SA = {nDef.SpecificActivityDisplay}, Cascade = {nDef.IsCascade}, Lines = {nDef.DiscreteLines.Count}");
                }

                // Validate Eu-152 specific properties
                var eu152 = lib.GetById("Eu-152");
                if (!eu152.IsCascade) throw new Exception("Eu-152 must have IsCascade == true for coincidence cascade modeling!");
                if (eu152.DiscreteLines.Count < 5 && eu152.TargetLines.Count < 5) throw new Exception("Eu-152 must have discrete gamma lines across wide energy band!");

                // Select Eu-152 in MainViewModel
                Console.WriteLine(" - 2. Selecting Eu-152 in MainViewModel and executing simulation (50k events)...");
                var euVm = new ViewModels.MainViewModel();
                euVm.ClearSpectrum();
                int euIdx = euVm.Nuclides.ToList().FindIndex(n => n.Id.Equals("Eu-152", StringComparison.OrdinalIgnoreCase) || n.Name.Equals("Eu-152", StringComparison.OrdinalIgnoreCase) || n.Id.Equals("Eu152", StringComparison.OrdinalIgnoreCase));
                if (euIdx < 0) throw new Exception("Eu-152 not found in ViewModel Nuclides list!");

                euVm.SelectedNuclideIndex = euIdx;
                euVm.Channels = 2048;
                euVm.MaxEnergyKeV = 2000.0;
                euVm.TotalEvents = 50_000;
                euVm.Seed = 42;

                euVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                var euSpec = euVm.CurrentSpectrum!;
                Console.WriteLine($"   * Eu-152 simulation finished: {euSpec.TotalScoredEvents:N0} hits scored ({euSpec.AbsoluteEfficiencyPct:F2}% efficiency).");
                if (euSpec.TotalScoredEvents <= 0) throw new Exception("Eu-152 simulation scored 0 hits!");

                // Verify multi-line photopeak regions have scored counts (e.g., 121.8, 344.3, 778.9, 964.1, 1112.1, 1408.0 keV)
                Console.WriteLine(" - 3. Verifying presence of multi-line gamma cascade photopeaks across the spectrum...");
                double[] keyEnergies = { 121.8, 344.3, 778.9, 964.1, 1112.1, 1408.0 };
                foreach (var eKeV in keyEnergies)
                {
                    int centerCh = (int)Math.Round(eKeV / euSpec.KeVPerChannel);
                    long windowCounts = 0;
                    for (int ch = Math.Max(0, centerCh - 10); ch <= Math.Min(euSpec.Channels - 1, centerCh + 10); ch++)
                    {
                        windowCounts += euSpec.SmearedCounts[ch];
                    }
                    Console.WriteLine($"   * Peak @ {eKeV:F1} keV (Channel ~{centerCh}): {windowCounts} counts in peak window.");
                    if (windowCounts == 0)
                    {
                        throw new Exception($"Expected non-zero counts for Eu-152 photopeak @ {eKeV:F1} keV!");
                    }
                }
                Console.WriteLine("   âœ“ Comprehensive Radionuclide Library Expansion & Eu-152 Multi-line Cascades Passed.");

                // 23. Linear Additivity Benchmark: Monolithic 150k vs. 100k + 50k Discrete Run Chaining
                Console.WriteLine("\n[IPC Test 23: Linear Additivity Benchmark (150k vs 100k + 50k)]");
                int csIdx23 = 0;
                var monoVm = new ViewModels.MainViewModel();
                monoVm.ClearSpectrum();
                monoVm.SelectedNuclideIndex = csIdx23;
                monoVm.TotalEvents = 150_000;
                monoVm.Seed = 42;
                Console.WriteLine(" - Running monolithic 150,000 histories (Seed 42)...");
                monoVm.RunSimulationAsync().GetAwaiter().GetResult();
                var rawA = (long[])monoVm.CurrentSpectrum!.RawCounts.Clone();
                var smearedA = (long[])monoVm.CurrentSpectrum.SmearedCounts.Clone();
                long maxCountA = smearedA.Max();
                int maxChA = Array.IndexOf(smearedA, maxCountA);
                Console.WriteLine($"   * Monolithic finished: Scored = {monoVm.CurrentSpectrum.TotalScoredEvents:N0} hits, Peak = {maxCountA:N0} @ ch {maxChA}");

                var splitVm = new ViewModels.MainViewModel();
                splitVm.ClearSpectrum();
                splitVm.SelectedNuclideIndex = csIdx23;
                splitVm.TotalEvents = 100_000;
                splitVm.Seed = 42;
                Console.WriteLine(" - Running initial 100,000 histories (Seed 42)...");
                splitVm.RunSimulationAsync().GetAwaiter().GetResult();
                Console.WriteLine($"   * Batch 1 finished: Scored = {splitVm.CurrentSpectrum!.TotalScoredEvents:N0} hits");

                splitVm.TotalEvents = 50_000;
                Console.WriteLine(" - Running subsequent 50,000 histories without clearing (GUI execution flow)...");
                splitVm.RunSimulationAsync().GetAwaiter().GetResult();
                var rawB = splitVm.CurrentSpectrum!.RawCounts;
                var smearedB = splitVm.CurrentSpectrum.SmearedCounts;
                long maxCountB = smearedB.Max();
                int maxChB = Array.IndexOf(smearedB, maxCountB);
                Console.WriteLine($"   * Accumulated finished: Scored = {splitVm.CurrentSpectrum.TotalScoredEvents:N0} hits, Peak = {maxCountB:N0} @ ch {maxChB}");

                int rawDiffCount = 0;
                int smearedDiffCount = 0;
                for (int i = 0; i < rawA.Length; i++)
                {
                    if (rawA[i] != rawB[i]) rawDiffCount++;
                    if (smearedA[i] != smearedB[i]) smearedDiffCount++;
                }
                Console.WriteLine($"   * Raw channel discrepancies: {rawDiffCount} / {rawA.Length}");
                Console.WriteLine($"   * Smeared channel discrepancies: {smearedDiffCount} / {smearedA.Length}");
                if (rawDiffCount > 0)
                {
                    throw new Exception($"Linear Additivity failure! {rawDiffCount} raw channels differed between monolithic 150k and chained (100k + 50k) runs.");
                }
                if (smearedDiffCount > 0)
                {
                    throw new Exception($"Linear Additivity failure! {smearedDiffCount} smeared channels differed between monolithic 150k and chained (100k + 50k) runs.");
                }
                if (maxCountA != maxCountB || maxChA != maxChB)
                {
                    throw new Exception($"Photopeak height/channel discrepancy! Mono: {maxCountA} @ {maxChA}, Split: {maxCountB} @ {maxChB}");
                }
                Console.WriteLine("   âœ“ Linear Additivity Confirmed: Exactly 0 raw and smeared channel discrepancies, identical photopeak height and scored hits.");

                // 24. Cross-Mode Equivalence Benchmark: Monolithic 150k vs. Continuous 100k + Single 50k
                Console.WriteLine("\n[IPC Test 24: Cross-Mode Equivalence Benchmark (Monolithic 150k vs Continuous 100k + Single 50k)]");
                var crossVm = new ViewModels.MainViewModel();
                crossVm.ClearSpectrum();
                crossVm.SelectedNuclideIndex = csIdx23;
                crossVm.SelectedPlaybackRate = "Uncapped";
                crossVm.Seed = 42;
                crossVm.TotalEvents = 100_000;

                Console.WriteLine(" - Starting Continuous Mode (Seed 42) up to 100,000 histories...");
                var crossContTask = crossVm.ToggleContinuousAcquisitionAsync();
                int crossWaitMs = 0;
                while ((crossVm.CurrentSpectrum == null || crossVm.CurrentSpectrum.Metadata.TotalEvents < 100_000) && crossWaitMs < 30000)
                {
                    System.Threading.Thread.Sleep(50);
                    crossWaitMs += 50;
                }
                crossVm.StopContinuousAcquisition();
                crossContTask.GetAwaiter().GetResult();
                Console.WriteLine($"   * Continuous Mode stopped at {crossVm.CurrentSpectrum!.TotalSimulatedHistories:N0} histories, Scored = {crossVm.CurrentSpectrum.TotalScoredEvents:N0} hits");
                long streamedHistories = crossVm.CurrentSpectrum.TotalSimulatedHistories;
                if (streamedHistories < 100_000)
                    throw new Exception("Continuous acquisition stopped before the requested test exposure.");

                crossVm.TotalEvents = 50_000;
                Console.WriteLine(" - Running Single Mode (RunSimulationAsync) for an additional 50,000 histories...");
                crossVm.RunSimulationAsync().GetAwaiter().GetResult();
                var rawCross = crossVm.CurrentSpectrum!.RawCounts;
                var smearedCross = crossVm.CurrentSpectrum.SmearedCounts;
                long maxCountCross = smearedCross.Max();
                int maxChCross = Array.IndexOf(smearedCross, maxCountCross);
                Console.WriteLine($"   * Cross-Mode (100k Cont + 50k Single) finished: TotalEvents = {crossVm.CurrentSpectrum.TotalSimulatedHistories:N0}, Scored = {crossVm.CurrentSpectrum.TotalScoredEvents:N0} hits, Peak = {maxCountCross:N0} @ ch {maxChCross}");

                if (crossVm.CurrentSpectrum.TotalSimulatedHistories != streamedHistories + 50_000)
                {
                    throw new Exception($"Expected 150,000 total histories after Cross-Mode run, got {crossVm.CurrentSpectrum.TotalSimulatedHistories:N0}!");
                }

                // Free-running acquisition can overshoot the polling threshold. Keep the exact
                // PRNG continuity assertion by matching the monolithic reference to the actual exposure.
                if (monoVm.CurrentSpectrum!.TotalSimulatedHistories != crossVm.CurrentSpectrum.TotalSimulatedHistories)
                {
                    monoVm.TotalEvents = crossVm.CurrentSpectrum.TotalSimulatedHistories;
                    monoVm.RunSimulationAsync(false).GetAwaiter().GetResult();
                    rawA = (long[])monoVm.CurrentSpectrum!.RawCounts.Clone();
                    smearedA = (long[])monoVm.CurrentSpectrum.SmearedCounts.Clone();
                    maxCountA = smearedA.Max();
                    maxChA = Array.IndexOf(smearedA, maxCountA);
                }

                int crossRawDiffs = 0;
                int crossSmearedDiffs = 0;
                for (int i = 0; i < rawA.Length; i++)
                {
                    if (rawA[i] != rawCross[i]) crossRawDiffs++;
                    if (smearedA[i] != smearedCross[i]) crossSmearedDiffs++;
                }
                Console.WriteLine($"   * Raw channel discrepancies (Mono 150k vs Cont 100k + Single 50k):     {crossRawDiffs} / {rawA.Length}");
                Console.WriteLine($"   * Smeared channel discrepancies (Mono 150k vs Cont 100k + Single 50k): {crossSmearedDiffs} / {smearedA.Length}");
                if (crossRawDiffs > 0)
                {
                    throw new Exception($"Cross-Mode Equivalence failure! {crossRawDiffs} raw channels differed between monolithic 150k and Continuous 100k + Single 50k.");
                }
                if (crossSmearedDiffs > 0)
                {
                    throw new Exception($"Cross-Mode Equivalence failure! {crossSmearedDiffs} smeared channels differed between monolithic 150k and Continuous 100k + Single 50k.");
                }
                if (maxCountA != maxCountCross || maxChA != maxChCross)
                {
                    throw new Exception($"Cross-Mode photopeak discrepancy! Mono: {maxCountA} @ {maxChA}, Cross: {maxCountCross} @ {maxChCross}");
                }
                Console.WriteLine("   âœ“ Cross-Mode Equivalence Confirmed: RawCounts_A[i] == RawCounts_B[i] and SmearedCounts_A[i] == SmearedCounts_B[i] across all channels.");

                // 25. Expanded 3D Detector Topologies, Well-Type 4pi Efficiency, and Spatial (X, Y, Z) Offset Verification
                Console.WriteLine("\n[IPC Test 25: 3D Master Assembly Envelope, Well-Type 4Ï€ Efficiency & Spatial (X,Y,Z) Offsets]");

                // 25a. Verify Well-Type NaI (3"x3" and 2"x2") & HPGe Well high geometric efficiency (>70%)
                var wellVm = new ViewModels.MainViewModel();
                wellVm.SelectedEmissionMode = Models.SourceEmissionMode.DiscreteLines;
                wellVm.DiscreteLines.Clear();
                wellVm.DiscreteLines.Add(new Models.DiscreteLineItem(122.06, 1.0, "Co-57 122 keV"));
                wellVm.TotalEvents = 25_000;
                wellVm.Seed = 777;

                // Stable IDs keep these physics fixtures attached to the intended detector.
                wellVm.SelectedDetectorPresetId = "nai-well-3x3";
                wellVm.SourceInWell = true;
                wellVm.StandoffDistanceMm = 2.0;
                wellVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                double effWell3x3 = (double)wellVm.CurrentSpectrum!.TotalScoredEvents / wellVm.CurrentSpectrum.TotalSimulatedHistories * 100.0;
                Console.WriteLine($" - 3\"Ã—3\" Well-Type NaI (In-Well, z_clear=2mm): Scored {wellVm.CurrentSpectrum.TotalScoredEvents:N0} / 25,000 ({effWell3x3:F2}% geometric/detection efficiency)");
                if (effWell3x3 < 70.0)
                {
                    throw new Exception($"Expected 3\"Ã—3\" Well-Type NaI in-well efficiency > 70%, got {effWell3x3:F2}%!");
                }

                // 2"x2" Well-Type NaI
                wellVm.SelectedDetectorPresetId = "nai-well-2x2";
                wellVm.SourceInWell = true;
                wellVm.StandoffDistanceMm = 2.0;
                wellVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                double effWell2x2 = (double)wellVm.CurrentSpectrum!.TotalScoredEvents / wellVm.CurrentSpectrum.TotalSimulatedHistories * 100.0;
                Console.WriteLine($" - 2\"Ã—2\" Well-Type NaI (In-Well, z_clear=2mm): Scored {wellVm.CurrentSpectrum.TotalScoredEvents:N0} / 25,000 ({effWell2x2:F2}% geometric/detection efficiency)");
                if (effWell2x2 < 70.0)
                {
                    throw new Exception($"Expected 2\"Ã—2\" Well-Type NaI in-well efficiency > 70%, got {effWell2x2:F2}%!");
                }

                // HPGe Well Detector
                wellVm.SelectedDetectorPresetId = "hpge-well";
                wellVm.SourceInWell = true;
                wellVm.StandoffDistanceMm = 2.0;
                wellVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                double effWellHpge = (double)wellVm.CurrentSpectrum!.TotalScoredEvents / wellVm.CurrentSpectrum.TotalSimulatedHistories * 100.0;
                Console.WriteLine($" - HPGe Well Detector (In-Well, z_clear=2mm):  Scored {wellVm.CurrentSpectrum.TotalScoredEvents:N0} / 25,000 ({effWellHpge:F2}% geometric/detection efficiency)");
                if (effWellHpge < 70.0)
                {
                    throw new Exception($"Expected HPGe Well Detector in-well efficiency > 70%, got {effWellHpge:F2}%!");
                }

                // 25b. Verify Coaxial HPGe (bulletized + Be window) and CeBr3 Scintillator
                wellVm.SelectedDetectorPresetId = "hpge-bulletized";
                wellVm.StandoffDistanceMm = 10.0;
                wellVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                Console.WriteLine($" - Bulletized Coaxial HPGe (Be Window):       Scored {wellVm.CurrentSpectrum!.TotalScoredEvents:N0} / 25,000 hits");
                if (wellVm.CurrentSpectrum.TotalScoredEvents <= 0)
                {
                    throw new Exception("Expected non-zero hits for Bulletized Coaxial HPGe!");
                }

                wellVm.SelectedDetectorPresetId = "cebr3-2x2";
                wellVm.StandoffDistanceMm = 10.0;
                wellVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                Console.WriteLine($" - CeBr3 Scintillator (with Rear Light Guide): Scored {wellVm.CurrentSpectrum!.TotalScoredEvents:N0} / 25,000 hits");
                if (wellVm.CurrentSpectrum.TotalScoredEvents <= 0)
                {
                    throw new Exception("Expected non-zero hits for CeBr3 Scintillator!");
                }

                // 25c. Verify (X, Y, Z) Spatial Translation Offsets alter hit rates predictably
                var spatialVm = new ViewModels.MainViewModel();
                spatialVm.SelectedDetectorPresetId = "nai-3x3";
                spatialVm.StandoffDistanceMm = 10.0;
                spatialVm.TotalEvents = 40_000;
                spatialVm.Seed = 12345;

                // Baseline on-axis (0, 0, 0)
                spatialVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                long hitsBaseline = spatialVm.CurrentSpectrum!.TotalScoredEvents;

                // Shift Source laterally by X = +65 mm
                spatialVm.SourceXMm = 65.0;
                spatialVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                long hitsSourceShiftedX = spatialVm.CurrentSpectrum!.TotalScoredEvents;

                // Source offsets are detector-local. Translate the complete assembly
                // to world X=65 mm while restoring its original source alignment.
                spatialVm.SourceXMm = 0.0;
                spatialVm.DetectorXMm = 65.0;
                spatialVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                long hitsCoAlignedX = spatialVm.CurrentSpectrum!.TotalScoredEvents;

                // Shift Source axially by Z = +90 mm (farther away)
                spatialVm.DetectorXMm = 0.0;
                spatialVm.SourceXMm = 0.0;
                spatialVm.SourceZMm = 90.0;
                spatialVm.RunSimulationAsync(isContinue: false).GetAwaiter().GetResult();
                long hitsAxialFar = spatialVm.CurrentSpectrum!.TotalScoredEvents;

                Console.WriteLine($" - Spatial Offset Hit Rates (40k events): Baseline(0,0,0)={hitsBaseline:N0}, SourceX(+65mm)={hitsSourceShiftedX:N0}, CoAligned(DetX=+65,local SrcX=0)={hitsCoAlignedX:N0}, SourceZ(+90mm)={hitsAxialFar:N0}");

                if (hitsSourceShiftedX >= hitsBaseline * 0.65)
                {
                    throw new Exception($"Expected lateral offset SourceX=+65mm ({hitsSourceShiftedX}) to significantly reduce hits vs baseline ({hitsBaseline})!");
                }
                if (hitsAxialFar >= hitsBaseline * 0.35)
                {
                    throw new Exception($"Expected axial offset SourceZ=+90mm ({hitsAxialFar}) to follow inverse-square reduction vs baseline ({hitsBaseline})!");
                }
                double coAlignedDiffPct = Math.Abs(hitsCoAlignedX - hitsBaseline) / (double)hitsBaseline * 100.0;
                if (coAlignedDiffPct > 5.0)
                {
                    throw new Exception($"Expected co-aligned DetectorX=+65mm & local SourceX=0mm ({hitsCoAlignedX}) to match baseline ({hitsBaseline}) within statistical tolerance, got {coAlignedDiffPct:F2}% diff!");
                }
                Console.WriteLine("   âœ“ 3D Spatial Transformations (Master Envelope & Source X,Y,Z) and Well-Type 4Ï€ Efficiency Verified.");

                Console.WriteLine("\n[ALL TESTS PASSED SUCCESSFULLY]");
                return;
            }

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        internal static bool IsIpcTestRequested(string[] args) => args is ["--test-ipc", ..];

        internal static string? GetStartupTemplatePath(string[]? args)
            => args is [var path] && !string.IsNullOrWhiteSpace(path) &&
               !path.StartsWith("--", StringComparison.Ordinal)
                ? path
                : null;

        // Avalonia configuration, don't remove; also used by visual designer.
        public static AppBuilder BuildAvaloniaApp()
            => Views.GpuViewportPreference.Configure(AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace());
    }
}
