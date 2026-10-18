using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using GammaSandbox.Models;
using GammaSandbox.Services;
using GammaSandbox.ViewModels;

var fast = new AcquisitionClock(new[] { new DecayComponent("Fast", 100, Math.Log(2)) }); // lambda=1
Near(fast.TimeAtHistories(50), Math.Log(2), "Single-source inverse clock");
Near(fast.RateAtHistories(50), 50, "Single-source depletion");
Require(fast.MaximumHistories == 99, "Finite source inventory boundary");
bool rejected = false;
try { fast.TimeAtHistories(100); } catch (ArgumentOutOfRangeException) { rejected = true; }
Require(rejected, "Exhausted sources must not produce an infinite or negative live time");
var mixed = new AcquisitionClock(new[] { new DecayComponent("Fast", 100, Math.Log(2)), new DecayComponent("Stable", 100, double.PositiveInfinity) });
foreach (long n in new long[] { 1, 50, 100, 1000, 1000000 })
    Near(mixed.ExpectedDuring(0, mixed.TimeAtHistories(n)), n, "Mixture inversion", 1e-6);
Near(mixed.Duration(0, 50) + mixed.Duration(50, 950), mixed.Duration(0, 1000), "Clock depends on batching");
Require(mixed.RateAtHistories(1000) < 101 && mixed.RateAtHistories(0) == 200, "Mixture did not change with time");
Require(mixed.DescribeAt(1000).Contains("99.99%"), "Current mixture fractions did not update");
var longLived = new AcquisitionClock(new[] { new DecayComponent("Long", 37000, 1e20) });
Near(longLived.Duration(0, 1), 1.0 / 37000, "Long-half-life cancellation");
Near(longLived.ExpectedDuring(1e10, 1e-4), 3.7, "Small interval cancellation", 1e-8);

// Chronological pulses: the high-energy late event must not appear early.
foreach (bool empty in new[] { false, true })
{
    var raw = new long[64];
    if (!empty) { raw[8] = 1; raw[40] = 1; }
    var batch = new McaSpectrum(new SimulationResult {
        Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000, TotalEvents = 90, ScoredEvents = empty ? 0 : 2 },
        EdepRaw = raw, EdepSmeared = (long[])raw.Clone(), Pulses = empty ? Array.Empty<int[]>() : new[] { new[] { 0, 8 }, new[] { 89, 40 } }
    }, 0, 0, 0, acquisitionClock: fast);
    var vm = new MainViewModel { SelectedPlaybackRate = "1.0x (Real-time)" };
    var queue = typeof(MainViewModel).GetField("_incomingBatchQueue", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
    var itemType = typeof(MainViewModel).GetNestedType("QueuedBatchItem", BindingFlags.NonPublic)!;
    queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new[] { Activator.CreateInstance(itemType, new object?[] { batch, null }) });
    var tick = typeof(MainViewModel).GetMethod("DrainStreamTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
    tick.Invoke(vm, new object[] { fast.TimeAtHistories(50) + 1e-12 });
    Require(vm.CurrentSpectrum!.TotalSimulatedHistories == 50, "Playback did not advance the decay clock independently of hits");
    Require(vm.CurrentSpectrum.RawCounts[40] == 0 && vm.CurrentSpectrum.RawCounts.Sum() == (empty ? 0 : 1), "Late pulse arrived before its history");
    Near(vm.CurrentSpectrum.LiveTimeSeconds, Math.Log(2), "Partial playback clock");
    vm.BatchLiveTimeSeconds = .1;
    Require(vm.TotalEvents == 5, "Next time increment was not planned from the displayed source age");
    if (!empty)
        typeof(MainViewModel).GetMethod("FlushPendingContinuousData", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);
    else
    {
        vm.SelectedPlaybackRate = "Uncapped";
        tick.Invoke(vm, new object[] { 0.033 });
    }
    Require(vm.CurrentSpectrum.TotalSimulatedHistories == 90 && vm.CurrentSpectrum.RawCounts.Sum() == (empty ? 0 : 2), "Timeline completion lost histories/counts");
    Require(vm.TotalEvents == 1, "Stop/flush did not replan the next time increment from the preserved source age");
    Require(vm.BatchIncrementModeIndex == 1 && vm.BatchIncrementValue == .1m &&
        vm.BatchIncrementEquivalent.Contains("histories"),
        "Live-time editor did not preserve the requested duration while replanning histories");
}

// Time increments retain their duration, with fewer histories after source depletion.
var planner = new MainViewModel();
var state = new McaSpectrum(new SimulationResult { Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 1000 }, EdepRaw = new long[64] },
    0, 0, 0, acquisitionClock: fast);
typeof(MainViewModel).GetProperty("CurrentSpectrum")!.SetValue(planner, state);
planner.BatchLiveTimeSeconds = Math.Log(2);
Require(planner.TotalEvents == 50, "Time increment did not integrate source activity");
state.Metadata.TotalEvents = 50;
planner.NotifyLiveAcquisitionProperties();
Require(planner.TotalEvents == 25, "Repeated time increment did not adjust for depletion");
planner.TotalEvents = 10;
state.Metadata.TotalEvents = 75;
planner.NotifyLiveAcquisitionProperties();
Require(planner.TotalEvents == 10, "Explicit history increment did not remain fixed");

if (args.Contains("--native"))
{
    var service = new Geant4SimulationService();
    var indium = RadionuclideLibrary.GetById("In-116m")!;
    var cesium = RadionuclideLibrary.GetById("Cs-137")!;
    SimulationConfig Config(long offset, long events = 1000) => new() {
        Threads = 1, Channels = 256, TotalEvents = events, AcquisitionHistoryOffset = offset, RecordPulses = true,
        Nuclide = cesium, Source = cesium.Id, NuclideMixture = new() { new(indium, .002), new(cesium, .002) }
    };
    var early = service.RunSimulationAsync(Config(0)).GetAwaiter().GetResult();
    var late = service.RunSimulationAsync(Config(100000)).GetAwaiter().GetResult();
    long InHistories(McaSpectrum spectrum) => spectrum.Metadata.PrimaryNuclideHistories.Where(p => p.Key.StartsWith("In116")).Sum(p => p.Value);
    Require(early.Metadata.PrimaryNuclideHistories.Values.Sum() == 1000 && late.Metadata.PrimaryNuclideHistories.Values.Sum() == 1000,
        "Native source bookkeeping lost primary decays");
    Require(InHistories(early) > 350 && InHistories(late) < 10, "Native isotope fractions did not evolve with source age");
    Require(late.LiveTimeSeconds > early.LiveTimeSeconds * 1.5, "Aged-source duration did not increase");
    Require(early.Pulses!.Length == early.RawCounts.Sum() && early.Pulses.Zip(early.Pulses.Skip(1)).All(p => p.First[0] < p.Second[0]),
        "Native pulse timeline does not match the spectrum");
    string checkpoint = Path.Combine(Path.GetTempPath(), $"decay-regression-{Guid.NewGuid():N}.rndm");
    try
    {
        var fullConfig = Config(0, 600);
        var full = service.RunSimulationAsync(fullConfig).GetAwaiter().GetResult();
        var firstConfig = Config(0, 200); firstConfig.SaveEngineStatusPath = checkpoint;
        var split = service.RunSimulationAsync(firstConfig).GetAwaiter().GetResult();
        var secondConfig = Config(200, 400); secondConfig.RestoreEngineStatusPath = checkpoint; secondConfig.Seed = 242;
        split.Accumulate(service.RunSimulationAsync(secondConfig).GetAwaiter().GetResult());
        Require(full.RawCounts.SequenceEqual(split.RawCounts), "Evolving mixture changed when split into batches");
        Near(full.LiveTimeSeconds, split.LiveTimeSeconds, "Split mixture clock");
    }
    finally { File.Delete(checkpoint); File.Delete(checkpoint + ".physics.json"); }

    var live = new MainViewModel { Threads = 4, SelectedPlaybackRate = "Uncapped" };
    live.SelectedNuclideIndex = live.Nuclides.ToList().FindIndex(n => n.Id == indium.Id);
    live.ActivityKBq = .002;
    long available = live.ActiveAcquisitionClock.MaximumHistories;
    var acquisition = live.ToggleContinuousAcquisitionAsync();
    try
    {
        Require(SpinWait.SpinUntil(() => live.CurrentSpectrum?.TotalSimulatedHistories == available, TimeSpan.FromSeconds(120)),
            $"Finite source did not drain: {live.StatusText}");
        Require(live.IsContinuousAcquiring && !acquisition.IsCompleted, "Depletion incorrectly closed continuous acquisition");
        Require(live.CurrentSpectrum!.CurrentActivityKBq < .000001 && double.IsFinite(live.CurrentSpectrum.LiveTimeSeconds),
            "Depleted-source activity/time is invalid");
    }
    finally { live.StopSimulation(); Require(acquisition.Wait(TimeSpan.FromSeconds(30)), "Stop failed after depletion"); }
    Console.WriteLine("Passed native In-116m/Cs-137 fraction evolution, pulse chronology, split-mixture equivalence, and finite-source continuous acquisition.");
}
Console.WriteLine("Passed integrated clocks, depletion limits, evolving mixtures, numerical stability, time increments, and chronological/zero-hit streaming.");

static void Require(bool value, string message) { if (!value) throw new Exception(message); }
static void Near(double actual, double expected, string message, double tolerance = 1e-9) => Require(Math.Abs(actual - expected) <= tolerance, $"{message}: {actual:G17} vs {expected:G17}");
