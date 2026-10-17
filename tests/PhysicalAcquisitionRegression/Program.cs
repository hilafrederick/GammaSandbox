using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

var vm = new MainViewModel();
Require(vm.CurrentSpectrum == null && !vm.HasRois, "Cold launch seeded empty ROIs");
foreach (var mode in Enum.GetValues<SourceEmissionMode>())
{
    vm.SelectedEmissionMode = mode;
    vm.UpdateRoiSeedingForCurrentMode();
    Require(!vm.HasRois, "Changing emission mode without a spectrum seeded ROIs");
}
vm.TotalEventsDecimal = 1;
Require(vm.TotalEvents == 1, "Single-history acquisition rejected");
vm.TotalEvents = 0;
Require(vm.TotalEvents == 1, "History minimum is not enforced");
foreach (int channels in new[] { 64, 256, 8192, 16384, 32768, 12345 })
{
    vm.Channels = channels;
    Require(vm.Channels == channels, "Custom channel count rejected");
}
vm.Channels = 32769;
Require(vm.Channels == 32768, "Channel upper bound not enforced");
vm.Channels = 0;
Require(vm.Channels == 64, "Channel lower bound not enforced");

foreach (int geometry in new[] { 0, 1, 2, 1, 0 })
{
    vm.SelectedSourceGeometryIndex = geometry;
    Require(vm.ContainerPresets.Count > 0 && vm.ContainerPresets.All(p => p.Geometry == vm.SourceGeometry),
        "Container presets do not match the selected geometry");
    for (int i = 0; i < vm.ContainerPresets.Count; i++)
    {
        vm.SelectedContainerPresetIndex = i;
        var preset = vm.ContainerPresets[i];
        Require(vm.MatrixMaterial == preset.MatrixMaterial && vm.MatrixDensityGcm3 == preset.MatrixDensityGcm3 &&
            vm.MatrixFillHeightMm == preset.MatrixFillHeightMm && vm.ContainerWallMm == preset.ContainerWallMm,
            "Preset did not synchronize material, density, fill, and wall");
        if (geometry == 1)
            Require(vm.VialHeightMm == preset.VialHeightMm && vm.VialOuterRadiusMm == preset.VialOuterRadiusMm,
                "Vial dimensions not synchronized");
        if (geometry == 2)
            Require(vm.MarinelliOuterRadiusMm == preset.MarinelliOuterRadiusMm &&
                vm.MarinelliTotalHeightMm == preset.MarinelliTotalHeightMm &&
                vm.MarinelliWellDepthMm == preset.MarinelliWellDepthMm &&
                vm.MarinelliAnnularGapMm == preset.MarinelliAnnularGapMm, "Marinelli dimensions not synchronized");
    }
}

foreach (var mode in Enum.GetValues<SourceEmissionMode>())
{
    var spectrum = Create(mode, 1, 1);
    double rate = mode == SourceEmissionMode.RadioactiveDecay ? 37000 : 10000;
    Near(spectrum.LiveTimeSeconds, 1 / rate, "Single-history effective time is wrong");
    Require(spectrum.RawCounts.Sum() == 1 && spectrum.SmearedCounts.Sum() == 1 && spectrum.TotalPhysicalCounts == 1,
        "Physical counts were scaled");
    spectrum.Accumulate(Create(mode, 999, 99));
    Near(spectrum.LiveTimeSeconds, 1000 / rate, "Accumulated effective time is wrong");
    Require(spectrum.RawCounts.Sum() == 100 && spectrum.SmearedCounts.Sum() == 100 && spectrum.TotalPhysicalCounts == 100,
        "Accumulation lost or rescaled counts");
    var roi = spectrum.CalculateRoi(10, 22, 3, useSmeared: true, snapToValleys: false);
    Near(roi.NetCounts, 100, "ROI count changed");
    Near(roi.NetCountsUncertainty, 10, "ROI Poisson uncertainty changed");
    Near(roi.PhysicalNetCounts, roi.NetCounts, "ROI physical count scaling remains");
    Near(roi.PhysicalNetUncertainty, roi.NetCountsUncertainty, "ROI uncertainty was scaled");
    Near(roi.NetCPS, 100 / spectrum.LiveTimeSeconds, "ROI rate uses the wrong live time");
    Near(roi.NetCPSUncertainty, 10 / spectrum.LiveTimeSeconds, "ROI Net CPS uncertainty does not match propagated Poisson sigma / live time");
    Require(roi.NetCpsDisplay.Contains("±") && roi.NetCpsDisplay.EndsWith("CPS"), "NetCpsDisplay must include ± standard uncertainty and CPS");

    // Exercise the actual streaming consumer, including a zero-hit batch and partial draining.
    var stream = new MainViewModel { SelectedEmissionMode = mode, SelectedPlaybackRate = "1.0x (Real-time)" };
    var queue = typeof(MainViewModel).GetField("_incomingBatchQueue", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(stream)!;
    var itemType = typeof(MainViewModel).GetNestedType("QueuedBatchItem", BindingFlags.NonPublic)!;
    foreach (var batch in new[] { Create(mode, 1000, 100), Create(mode, 1, 0) })
        queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new[] { Activator.CreateInstance(itemType, new object?[] { batch, null }) });
    var tick = typeof(MainViewModel).GetMethod("DrainStreamTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
    tick.Invoke(stream, new object[] { 0.001 });
    Require(stream.CurrentSpectrum!.TotalScoredEvents is > 0 and < 100, "Paced streaming did not partially drain the batch");
    Near(stream.CurrentSpectrum.LiveTimeSeconds, stream.CurrentSpectrum.TotalSimulatedHistories / rate,
        "Partial streaming effective live time is wrong");
    stream.SelectedPlaybackRate = "Uncapped";
    for (int i = 0; i < 3; i++) tick.Invoke(stream, new object[] { 0.033 });
    Require(stream.CurrentSpectrum.TotalSimulatedHistories == 1001 && stream.CurrentSpectrum.RawCounts.Sum() == 100,
        "Streaming lost histories or counts");
    Near(stream.CurrentSpectrum.LiveTimeSeconds, 1001 / rate, "Streaming live time did not accumulate");
    stream.ClearSpectrum();
    stream.UpdateRoiSeedingForCurrentMode();
    Require(!stream.HasRois && stream.SelectedRoi == null, "Clear re-seeded empty ROIs");
}

// Verify FEPE & Expected Photons Emitted for isolated vs non-isolated lines and Manual ROI boundary preservation
{
    var cs137 = RadionuclideLibrary.GetById("Cs-137");
    var rawCs = new long[1000];
    rawCs[32] = 50;   // 32.2 keV Ba K-alpha X-ray
    rawCs[662] = 851; // 661.7 keV gamma photopeak
    var csResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 1000,
            MaxEnergyKeV = 1000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 10_000,
            ScoredEvents = 901,
            Source = "Cs-137"
        },
        EdepRaw = rawCs,
        EdepSmeared = (long[])rawCs.Clone()
    };
    var csSpec = new McaSpectrum(csResult, 0.0, 0.0, 0.0, nuclide: cs137, activityKBq: 10.0, emissionMode: SourceEmissionMode.RadioactiveDecay);

    // 1. Isolated 661.657 keV gamma-ray ROI
    var roi662 = csSpec.CalculateRoiByEnergy(640.0, 685.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(roi662.HasIsolatedGammaLine, "Cs-137 661.7 keV ROI should be identified as an isolated single gamma line");
    Near(roi662.ExpectedPhotonsEmitted, 10_000 * 0.851, "Cs-137 expected photons emitted mismatch");
    Near(roi662.Fepe, roi662.NetCounts / (10_000 * 0.851), "Cs-137 FEPE mismatch");
    Near(roi662.FepeUncertainty, roi662.NetCountsUncertainty / (10_000 * 0.851), "Cs-137 FEPE uncertainty mismatch");
    Require(roi662.ExpectedPhotonsDisplay != "—" && roi662.FepeDisplay.Contains("±"), "Cs-137 FEPE display strings not populated");

    // 2. X-ray ROI (32.19 keV Ba Kα) must NOT report FEPE as an isolated gamma line
    var roiXray = csSpec.CalculateRoiByEnergy(20.0, 45.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiXray.HasIsolatedGammaLine && roiXray.ExpectedPhotonsDisplay == "—" && roiXray.FepeDisplay == "—",
        "X-ray line ROI must not report isolated gamma FEPE");

    // 3. Wide ROI spanning both 32.19 keV X-ray and 661.657 keV gamma must NOT report isolated FEPE
    var roiWide = csSpec.CalculateRoiByEnergy(20.0, 700.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiWide.HasIsolatedGammaLine, "ROI containing both X-ray and gamma line must not report isolated FEPE");

    // 4. Na-22: 511 keV annihilation, 1274.53 keV gamma (99.94%), 1785.53 keV sum peak, SE @ 763.53 keV, DE @ 252.53 keV
    var na22 = RadionuclideLibrary.GetById("Na-22");
    var rawNa = new long[2000];
    rawNa[511] = 1500;
    rawNa[1275] = 800;
    rawNa[1786] = 50;
    var naResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 2000,
            MaxEnergyKeV = 2000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 20_000,
            ScoredEvents = 2350,
            Source = "Na-22"
        },
        EdepRaw = rawNa,
        EdepSmeared = (long[])rawNa.Clone()
    };
    var naSpec = new McaSpectrum(naResult, 0.0, 0.0, 0.0, nuclide: na22, activityKBq: 20.0, emissionMode: SourceEmissionMode.RadioactiveDecay);

    var roi511 = naSpec.CalculateRoiByEnergy(490.0, 530.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roi511.HasIsolatedGammaLine, "511 keV annihilation peak must not be treated as an isolated gamma line");

    var roi1274 = naSpec.CalculateRoiByEnergy(1240.0, 1310.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(roi1274.HasIsolatedGammaLine, "Na-22 1274.53 keV prompt gamma should be isolated");
    Near(roi1274.ExpectedPhotonsEmitted, 20_000 * 0.9994, "Na-22 1274.53 keV expected photons mismatch");

    var roiSum = naSpec.CalculateRoiByEnergy(1760.0, 1810.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiSum.HasIsolatedGammaLine, "Coincidence sum peak must not be treated as an isolated gamma line");

    var roiWithSe = naSpec.CalculateRoiByEnergy(750.0, 1310.0, bgWidth: 3, useSmeared: true, snapToValleys: false);
    Require(!roiWithSe.HasIsolatedGammaLine, "ROI overlapping single-escape peak (763.5 keV) must not be treated as isolated");

    // 5. Manual ROI boundaries must be strictly preserved without valley snapping or range override
    var roiVm = new MainViewModel();
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(roiVm, csSpec);
    roiVm.RoiStartEnergyKeV = 605.3;
    roiVm.RoiEndEnergyKeV = 718.7;
    roiVm.AddManualRoi();
    Require(roiVm.Rois.Count == 1, "Manual ROI was not added");
    var manualRoi = roiVm.Rois[0];
    Require(manualRoi.IsManual && !manualRoi.SnapToValleys, "Manual ROI flags were not set");
    Near(manualRoi.LowerEnergyKeV, 605.3, "Manual ROI lower energy bound was altered");
    Near(manualRoi.UpperEnergyKeV, 718.7, "Manual ROI upper energy bound was altered");
    Require(manualRoi.LowerChannel == 605 && manualRoi.UpperChannel == 719, "Manual ROI channel bounds were snapped to valleys");

    // Recalculating ROIs must preserve manual ROI bounds without valley snapping
    roiVm.RecalculateRois();
    var recalcManual = roiVm.Rois[0];
    Require(recalcManual.IsManual && !recalcManual.SnapToValleys, "Recalculated manual ROI lost manual flags");
    Near(recalcManual.LowerEnergyKeV, 605.3, "RecalculateRois altered manual ROI lower energy bound");
    Near(recalcManual.UpperEnergyKeV, 718.7, "RecalculateRois altered manual ROI upper energy bound");
    Require(recalcManual.LowerChannel == 605 && recalcManual.UpperChannel == 719, "RecalculateRois snapped manual ROI channels");

    // Quantitative ROI Spectrometry Labeling & FEPE Blanking Checks
    // a) Same Nuclide Multi-Peak: Co-60 encompassing 1173.2 and 1332.5 keV
    var co60 = RadionuclideLibrary.GetById("Co-60");
    var rawCo = new long[3000];
    rawCo[1173] = 1000;
    rawCo[1332] = 1000;
    var coResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 3000,
            MaxEnergyKeV = 3000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 10_000,
            ScoredEvents = 2000,
            Source = "Co-60"
        },
        EdepRaw = rawCo,
        EdepSmeared = (long[])rawCo.Clone()
    };
    var coSpec = new McaSpectrum(coResult, 0.0, 0.0, 0.0, nuclide: co60, emissionMode: SourceEmissionMode.RadioactiveDecay);
    var coVm = new MainViewModel { SelectedNuclide = co60, SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay };
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(coVm, coSpec);
    coVm.RoiStartEnergyKeV = 1100.0;
    coVm.RoiEndEnergyKeV = 1400.0;
    coVm.AddManualRoi();
    Require(coVm.Rois.Count == 1, "Co-60 manual ROI not added");
    var coMultiRoi = coVm.Rois[0];
    Require(coMultiRoi.Label == "Co-60 (Multi-Peak: 1173.2, 1332.5 keV)", $"Co-60 multi-peak label mismatch: '{coMultiRoi.Label}'");
    Require(!coMultiRoi.HasIsolatedGammaLine, "Multi-peak ROI must not be treated as isolated gamma line");
    Require(coMultiRoi.ExpectedPhotonsDisplay == "—", "Multi-peak ExpectedPhotonsDisplay must be '—'");
    Require(coMultiRoi.FepeDisplay == "—", "Multi-peak FepeDisplay must be '—'");

    // Recalculating ROIs preserves multi-peak label
    coVm.RecalculateRois();
    var coRecalcRoi = coVm.Rois[0];
    Require(coRecalcRoi.Label == "Co-60 (Multi-Peak: 1173.2, 1332.5 keV)", $"Recalculated Co-60 multi-peak label mismatch: '{coRecalcRoi.Label}'");
    Require(coRecalcRoi.FepeDisplay == "—", "Recalculated multi-peak FepeDisplay must be '—'");

    // b) Multi-Nuclide Interference: decay mixture with Cs-137 and Co-60
    var mixItems = new List<SourceNuclideItem> {
        new(RadionuclideLibrary.GetById("Cs-137")!, 10),
        new(RadionuclideLibrary.GetById("Co-60")!, 20)
    };
    var rawMix = new long[3000];
    rawMix[662] = 1000;
    rawMix[1173] = 1000;
    var mixResult = new SimulationResult
    {
        Metadata = new SpectrumMetadata
        {
            Channels = 3000,
            MaxEnergyKeV = 3000.0,
            KeVPerChannel = 1.0,
            TotalEvents = 10_000,
            ScoredEvents = 2000,
            Source = "Mixture"
        },
        EdepRaw = rawMix,
        EdepSmeared = (long[])rawMix.Clone()
    };
    var mixSpec = new McaSpectrum(mixResult, 0.0, 0.0, 0.0, nuclideMixture: mixItems, emissionMode: SourceEmissionMode.RadioactiveDecay);
    var mixVm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay };
    mixVm.ActiveNuclides.Clear();
    foreach (var item in mixItems) mixVm.ActiveNuclides.Add(item);
    typeof(MainViewModel).GetField("_currentSpectrum", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mixVm, mixSpec);
    mixVm.RoiStartEnergyKeV = 600.0;
    mixVm.RoiEndEnergyKeV = 1200.0;
    mixVm.AddManualRoi();
    Require(mixVm.Rois.Count == 1, "Mixture manual ROI not added");
    var mixRoi = mixVm.Rois[0];
    Require(mixRoi.Label == "Multi-Nuclide (Cs-137, Co-60)", $"Multi-nuclide label mismatch: '{mixRoi.Label}'");
    Require(!mixRoi.HasIsolatedGammaLine, "Multi-nuclide ROI must not have FEPE");
    Require(mixRoi.ExpectedPhotonsDisplay == "—" && mixRoi.FepeDisplay == "—", "Multi-nuclide FEPE/photons must be '—'");
    mixVm.RecalculateRois();
    Require(mixVm.Rois[0].Label == "Multi-Nuclide (Cs-137, Co-60)", "Recalculated multi-nuclide label mismatch");

    // c) Single Photopeak
    mixVm.ClearRois();
    mixVm.RoiStartEnergyKeV = 630.0;
    mixVm.RoiEndEnergyKeV = 690.0;
    mixVm.AddManualRoi();
    var singleRoi = mixVm.Rois[0];
    Require(singleRoi.Label == "Cs-137 (661.7 keV)", $"Single photopeak label mismatch: '{singleRoi.Label}'");

    // d) Continuum / No Known Lines
    mixVm.ClearRois();
    mixVm.RoiStartEnergyKeV = 200.0;
    mixVm.RoiEndEnergyKeV = 300.0;
    mixVm.AddManualRoi();
    var continuumRoi = mixVm.Rois[0];
    Require(continuumRoi.Label.StartsWith("ROI 1 (") && continuumRoi.Label.EndsWith(" keV)"), $"Continuum ROI label mismatch: '{continuumRoi.Label}'");
    Require(!continuumRoi.HasIsolatedGammaLine && continuumRoi.FepeDisplay == "—", "Continuum ROI must not have FEPE");

    // CPU Threads Option Display checks
    foreach (var opt in mixVm.AvailableThreads)
    {
        Require(!opt.Title.Contains("%"), $"CpuThreadOption.Title '{opt.Title}' must not contain '%'");
        Require(opt.Title.EndsWith("Thread") || opt.Title.EndsWith("Threads"), $"CpuThreadOption.Title '{opt.Title}' must end with 'Thread' or 'Threads'");
        Require(opt.BadgeText.Contains("%"), $"CpuThreadOption.BadgeText '{opt.BadgeText}' must contain '%'");
    }
}

vm = new MainViewModel { SelectedEmissionMode = SourceEmissionMode.DiscreteLines, EffectiveEmissionRate = 1234 };
vm.BatchLiveTimeSeconds = 1.25;
Require(vm.TotalEvents == 1542, "Time increment did not use Math.Round to whole histories");
Near(vm.BatchLiveTimeSeconds, 1542.0 / 1234, "Time did not reflect its representable history increment");
vm.TotalEvents = 2468;
Near(vm.BatchLiveTimeSeconds, 2, "History edit did not update time");
vm.EffectiveEmissionRate = 2468;
Near(vm.BatchLiveTimeSeconds, 1, "Rate edit did not update time");
vm.BatchLiveTimeSeconds = 0;
Require(vm.TotalEvents == 1, "Minimum batch increment must remain one history");
vm.SelectedEmissionMode = SourceEmissionMode.RadioactiveDecay;
vm.BatchLiveTimeSeconds = 0.01;
Require(vm.TotalEvents == (long)Math.Round(vm.AcquisitionEmissionRate * 0.01), "Decay time increment ignored total activity");

var mixture = new List<SourceNuclideItem> {
    new(RadionuclideLibrary.GetById("Cs-137")!, 10),
    new(RadionuclideLibrary.GetById("Co-60")!, 20),
    new(RadionuclideLibrary.GetById("Cs-137")!, 99) { IsEnabled = false }
};
var mixed = new McaSpectrum(Result(30000, 100), 0, 0, 0, nuclideMixture: mixture);
Near(mixed.Clock.ExpectedDuring(0, mixed.LiveTimeSeconds), 30000, "Mixture live time must integrate enabled activities");
if (args.Contains("--native"))
{
    foreach (var mode in Enum.GetValues<SourceEmissionMode>())
    {
        var native = new MainViewModel { SelectedEmissionMode = mode, TotalEvents = 1,
            Channels = 123, Threads = 1, SelectedPlaybackRate = "Uncapped" };
        native.RunSimulationAsync(false).GetAwaiter().GetResult();
        Require(native.CurrentSpectrum?.TotalSimulatedHistories == 1 && native.CurrentSpectrum.Channels == 123,
            $"Native {mode} did not accept one history and custom channels: {native.StatusText}");
        Near(native.CurrentSpectrum!.LiveTimeSeconds, native.CurrentSpectrum.Clock.Duration(0, 1),
            "Native single-history live time is wrong");
        var preservedSpectrum = native.CurrentSpectrum;
        var preservedRaw = (long[])preservedSpectrum.RawCounts.Clone();
        var progressStarted = new System.Threading.Tasks.TaskCompletionSource(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var service = (GammaSandbox.Services.Geant4SimulationService)typeof(MainViewModel)
            .GetField("_simulationService", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)!;
        void OnProgress(double percent, double elapsed) => progressStarted.TrySetResult();
        service.ProgressChanged += OnProgress;
        native.TotalEvents = 1_000_000_000;
        var cancelledBatch = native.RunSimulationAsync(true);
        try
        {
            Require(System.Threading.SpinWait.SpinUntil(() => progressStarted.Task.IsCompleted || cancelledBatch.IsCompleted,
                TimeSpan.FromSeconds(60)), "Large batch did not initialize for cancellation test");
        }
        finally
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            native.StopSimulation();
            Require(cancelledBatch.Wait(TimeSpan.FromSeconds(30)), "Native batch Stop failed to finish");
            Console.WriteLine($"Native {mode} batch Stop completed in {timer.ElapsedMilliseconds} ms.");
            service.ProgressChanged -= OnProgress;
        }
        Require(ReferenceEquals(native.CurrentSpectrum, preservedSpectrum) &&
            native.CurrentSpectrum.TotalSimulatedHistories == 1 && native.CurrentSpectrum.RawCounts.SequenceEqual(preservedRaw),
            "Cancelling an unfinished batch changed the previously committed spectrum");
        native.ClearSpectrum();
        native.BatchLiveTimeSeconds = 0.001;
        long increment = native.TotalEvents;
        native.RunSimulationAsync(false).GetAwaiter().GetResult();
        Require(native.CurrentSpectrum?.TotalSimulatedHistories == increment,
            $"Native {mode} batch ignored the time increment: {native.StatusText}");
        var firstCounts = (long[])native.CurrentSpectrum!.RawCounts.Clone();
        native.RunSimulationAsync(true).GetAwaiter().GetResult();
        Require(native.CurrentSpectrum!.TotalSimulatedHistories == 2 * increment, "Repeated batch did not add its full increment");
        Require(native.CurrentSpectrum.RawCounts.Zip(firstCounts).All(pair => pair.First >= pair.Second), "Repeated batch lost counts");
        native.ClearSpectrum();
        native.TotalEvents = 1; // Continuous acquisition must ignore this batch increment.
        var acquisition = native.ToggleContinuousAcquisitionAsync();
        try
        {
            Require(System.Threading.SpinWait.SpinUntil(() => native.CurrentSpectrum?.TotalSimulatedHistories >= 50000,
                TimeSpan.FromSeconds(120)), $"Continuous stream did not pass its tiny batch increment: {native.StatusText}");
            Require(native.IsContinuousAcquiring && !acquisition.IsCompleted, "Continuous stream terminated at the batch increment");
            long previous = native.CurrentSpectrum!.TotalSimulatedHistories;
            Require(System.Threading.SpinWait.SpinUntil(() => native.CurrentSpectrum!.TotalSimulatedHistories > previous,
                TimeSpan.FromSeconds(120)), $"Continuous stream stopped growing: {native.StatusText}");
        }
        finally
        {
            var stopTimer = System.Diagnostics.Stopwatch.StartNew();
            native.StopSimulation();
            long requestMs = stopTimer.ElapsedMilliseconds;
            Require(acquisition.Wait(TimeSpan.FromSeconds(30)), "Explicit Stop did not finish continuous acquisition");
            Console.WriteLine($"Native {mode} Stop: request {requestMs} ms, complete {stopTimer.ElapsedMilliseconds} ms.");
            Require(requestMs < 500, "Native Stop request blocked the caller");
        }
        Require(!native.IsContinuousAcquiring && native.CurrentSpectrum!.TotalSimulatedHistories > 1,
            "Continuous acquisition did not preserve its accumulated histories on Stop");
        Near(native.CurrentSpectrum!.LiveTimeSeconds, native.CurrentSpectrum.Clock.Duration(0, native.CurrentSpectrum.TotalSimulatedHistories),
            "Native continuous live time is wrong");
    }
    Console.WriteLine("Passed native single-history/custom-channel acquisition and linked batch increments and explicit-stop free-running acquisition in all three emission modes.");

    // Verify that stopping/aborting continuous acquisition does not poison resident daemon workers on subsequent runs
    var testVm = new MainViewModel { Threads = 4, SelectedPlaybackRate = "Uncapped" };
    testVm.TotalEvents = 1000;
    testVm.RunSimulationAsync(false).GetAwaiter().GetResult();
    long firstRunHits = testVm.CurrentSpectrum?.TotalScoredEvents ?? 0;
    Require(firstRunHits > 0, "Initial test run scored zero hits");

    var contTask = testVm.ToggleContinuousAcquisitionAsync();
    System.Threading.Thread.Sleep(500);
    testVm.StopSimulation();
    contTask.Wait();

    testVm.ClearSpectrum();
    Require(testVm.CurrentSpectrum == null, "Spectrum failed to clear after stop");

    testVm.TotalEvents = 1000;
    testVm.RunSimulationAsync(false).GetAwaiter().GetResult();
    Require(testVm.CurrentSpectrum?.TotalScoredEvents == firstRunHits,
        $"Simulation after Stop did not score hits (runAborted stuck): got {testVm.CurrentSpectrum?.TotalScoredEvents}, expected {firstRunHits}");
}
Console.WriteLine("Passed cold/cleared ROI state, single histories, custom channels, cascading presets, integer counts, Poisson errors, cumulative live time, streaming, mixtures, and batch increment checks.");

static SimulationResult Result(long histories, long hits)
{
    var raw = new long[64];
    raw[16] = hits;
    return new SimulationResult { Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000,
        TotalEvents = histories, ScoredEvents = hits, Source = "Cs-137" }, EdepRaw = raw, EdepSmeared = (long[])raw.Clone() };
}
static McaSpectrum Create(SourceEmissionMode mode, long histories, long hits) =>
    new(Result(histories, hits), 0, 0, 0, activityKBq: 37, emissionMode: mode, effectiveEmissionRate: 10000);
static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
static void Near(double actual, double expected, string message) => Require(Math.Abs(actual - expected) < 1e-9, message);
