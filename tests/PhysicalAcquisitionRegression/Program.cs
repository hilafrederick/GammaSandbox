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
