using System;
using System.Linq;
using System.Reflection;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

var vmType = typeof(MainViewModel);
var tick = vmType.GetMethod("DrainStreamTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
var queueField = vmType.GetField("_incomingBatchQueue", BindingFlags.Instance | BindingFlags.NonPublic)!;
var itemType = vmType.GetNestedType("QueuedBatchItem", BindingFlags.NonPublic)!;

// One batch represents 25,000 histories and 1,000 scored pulses.
var tenX = Create("10.0x");
Tick(tenX);
Require(tenX.CurrentSpectrum!.TotalScoredEvents == 488, "10x physical pacing changed");

foreach (int backlog in new[] { 1, 3, 4 })
{
    var uncapped = Create("Uncapped", backlog);
    Tick(uncapped);
    Require(uncapped.CurrentSpectrum!.TotalScoredEvents == 1000,
        $"Uncapped still throttles a ready batch (queued batches: {backlog})");
    Require(uncapped.CurrentSpectrum.TotalScoredEvents >= tenX.CurrentSpectrum.TotalScoredEvents,
        "Uncapped is slower than 10x");
    for (int i = 1; i < backlog; i++) Tick(uncapped);
    Tick(uncapped); // No more data: must not add the last batch twice.
    CheckTotals(uncapped, backlog);
}

tenX.SelectedPlaybackRate = "Uncapped";
Tick(tenX);
CheckTotals(tenX, 1);

var half = Create("0.5x");
Tick(half);
Require(half.CurrentSpectrum!.TotalScoredEvents == 24, "0.5x physical pacing changed");
var realTime = Create("1.0x (Real-time)");
Tick(realTime);
Require(realTime.CurrentSpectrum!.TotalScoredEvents == 48, "Real-time physical pacing changed");

var noHits = Create("Uncapped", hits: 0);
Tick(noHits);
Tick(noHits);
Require(noHits.CurrentSpectrum!.TotalScoredEvents == 0 &&
    noHits.CurrentSpectrum.Metadata.TotalEvents == 25000, "Empty batch metadata changed");
Console.WriteLine("Passed Uncapped vs 10x, backlog draining, rate switching, exact counts, and paced-rate checks.");

MainViewModel Create(string rate, int batches = 1, int hits = 1000)
{
    var vm = new MainViewModel { SelectedPlaybackRate = rate };
    var queue = queueField.GetValue(vm)!;
    for (int i = 0; i < batches; i++)
    {
        var raw = new long[64];
        raw[16] = hits;
        var batch = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata { Channels = 64, MaxEnergyKeV = 3000,
                TotalEvents = 25000, ScoredEvents = hits, ElapsedSeconds = 0.125, Source = "Co-60" },
            EdepRaw = raw, EdepSmeared = (long[])raw.Clone()
        }, 0, 0, 0, activityKBq: 37);
        var item = Activator.CreateInstance(itemType, new object?[] { batch, null });
        queue.GetType().GetMethod("Enqueue")!.Invoke(queue, new[] { item });
    }
    return vm;
}

void Tick(MainViewModel vm) => tick.Invoke(vm, new object[] { 0.033 });

void CheckTotals(MainViewModel vm, int batches)
{
    var spectrum = vm.CurrentSpectrum!;
    Require(spectrum.Metadata.TotalEvents == 25000L * batches && spectrum.TotalScoredEvents == 1000L * batches,
        "Histories or scored events were lost/duplicated");
    Require(spectrum.RawCounts.Sum() == 1000L * batches && spectrum.RawCounts[16] == 1000L * batches &&
        spectrum.SmearedCounts.Sum() == 1000L * batches, "Histogram counts were lost/duplicated");
    Require(spectrum.Metadata.ElapsedSeconds == 0.125 * batches, "Batch elapsed time was lost/duplicated");
}

static void Require(bool value, string message)
{
    if (!value) throw new Exception(message);
}
