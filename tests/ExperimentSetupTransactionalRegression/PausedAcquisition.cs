using System;
using System.Linq;
using System.Reflection;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;

namespace ExperimentSetupTransactionalRegression;

// Exercise the real compatibility and invalidation paths without running transport.
// Only the committed spectrum and unfinished request need private test setup.
internal sealed class PausedAcquisition
{
    private static readonly FieldInfo Pending = typeof(MainViewModel).GetField(
        "_pendingRunTargetHistories", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private const long Target = 100_000;
    private readonly MainViewModel _vm;
    private readonly McaSpectrum _spectrum;
    private readonly long[] _raw, _sampled, _convolved;
    private readonly EventTrajectory[] _events;
    private readonly PhysicsConfiguration _applied;
    private readonly int _backgroundStart;
    private readonly RoiRecord _roi;

    internal PausedAcquisition(MainViewModel vm, PhysicsProvenance? provenance = null)
    {
        _vm = vm;
        vm.TotalEvents = Target;
        _applied = vm.Physics;
        _raw = new long[vm.Channels];
        _raw[(int)(1173 / vm.EnergyBinWidthKeV)] = 800;
        _raw[(int)(1332 / vm.EnergyBinWidthKeV)] = 600;
        _spectrum = new McaSpectrum(new SimulationResult
        {
            Metadata = new SpectrumMetadata
            {
                Channels = vm.Channels, MaxEnergyKeV = vm.MaxEnergyKeV,
                TotalEvents = 30_000, ScoredEvents = _raw.Sum(),
                Physics = provenance ?? new PhysicsProvenance
                {
                    Requested = _applied,
                    Effective = new EffectivePhysicsConfiguration { CorrelatedGamma = _applied.CorrelatedGamma }
                }
            },
            EdepRaw = _raw.ToArray()
        }, vm.CoeffA, vm.CoeffB, vm.CoeffC, samplingSeed: (int)vm.Seed, acquisitionClock: vm.ActiveAcquisitionClock);
        _sampled = _spectrum.SmearedCounts.ToArray();
        _convolved = _spectrum.ConvolvedCounts.ToArray();
        Pending.SetValue(vm, Target);
        typeof(MainViewModel).GetProperty(nameof(vm.CurrentSpectrum))!.SetValue(vm, _spectrum);
        vm.ClearRois();
        vm.RoiStartEnergyKeV = 1130;
        vm.RoiEndEnergyKeV = 1215;
        vm.AddManualRoi();
        _roi = vm.SelectedRoi = vm.Rois.Single();
        _backgroundStart = _roi.LeftBackgroundStartChannel;
        _events = [new EventTrajectory { EventId = 0, TotalEdepKeV = 1173 }, new EventTrajectory { EventId = 1 }];
        foreach (var evt in _events)
        {
            var track = new TrackTrajectory { TrackId = 1, Particle = "gamma", InitialEnergyKeV = 1173 };
            track.Steps.Add(new TrajectoryStep { Z = 70 });
            track.Steps.Add(new TrajectoryStep { X = 10, Z = 15, EdepKeV = evt.TotalEdepKeV });
            evt.Tracks.Add(track);
        }
        vm.PopulateTrajectories(_events.ToList());
        vm.NotifyLiveAcquisitionProperties();
        ExpectRetained("paused fixture");
    }

    internal void ExpectRetained(string route, bool recalculate = false, bool broaden = false, bool stale = false)
    {
        Check(_vm.CurrentSpectrum == _spectrum && _spectrum.TotalSimulatedHistories == 30_000 &&
            _spectrum.TotalScoredEvents == 1400 && _spectrum.RawCounts.SequenceEqual(_raw), route + ": raw data");
        Check(_spectrum.Metadata.Physics?.Requested == _applied && _vm.IsSpectrumStale == stale &&
            _vm.CanContinue == !stale, route + ": applied physics or continuation");
        Check(_vm.Rois.Count == 1 && _vm.Rois[0] == _roi && _vm.SelectedRoi == _roi &&
            (_roi.LeftBackgroundStartChannel != _backgroundStart) == recalculate, route + ": selected ROI or background");
        Check(stale ? !_vm.HasTrajectories : _vm.RawTrajectories.SequenceEqual(_events) &&
            _events.All(e => e.Tracks.Count == 1), route + ": recorded tracks");
        Check((long?)Pending.GetValue(_vm) == Target && _vm.RunButtonText.Contains("Resume") == !stale,
            route + ": stored target or Resume eligibility");
        Check(_spectrum.SmearedCounts.SequenceEqual(_sampled) == !broaden &&
            _spectrum.ConvolvedCounts.SequenceEqual(_convolved) == !broaden &&
            _spectrum.CoeffA == _vm.CoeffA, route + ": sampled or convolved bins");
    }

    internal void ExpectCleared(string route)
    {
        Check(_vm.CurrentSpectrum == null && !_vm.CanContinue && !_vm.HasTrajectories &&
            !_vm.HasRois && _vm.SelectedRoi == null &&
            Pending.GetValue(_vm) == null && !_vm.RunButtonText.Contains("Resume"),
            $"{route}: histories={_vm.CurrentSpectrum?.TotalSimulatedHistories}, ROIs={_vm.Rois.Count}, " +
            $"events={_vm.RawTrajectories.Count}, target={Pending.GetValue(_vm)}, action={_vm.RunButtonText}");
    }

    internal static void CheckEmptyPause()
    {
        // Stop before the first chunk leaves a target but no committed configuration.
        var vm = new MainViewModel { TotalEvents = 7_000 };
        Pending.SetValue(vm, Target);
        vm.Seed++;
        Check(!vm.HasSpectrum && !vm.CanContinue && (long?)Pending.GetValue(vm) == Target &&
            vm.RunButtonText.Contains("Resume"), "Seed edit after a zero-history pause changed Resume semantics");
        var draft = vm.CreateConfigurationWorkingCopy();
        draft.Seed++;
        var prepared = vm.PrepareConfiguration(draft);
        Check(prepared.Impact is { Changes.Spectrum: true, LosesResults: false, ClearsPendingTarget: false },
            "A seed transaction without a spectrum predicted loss of a stored target");
        prepared.Commit();
        Check(vm.AcquisitionState is { RetainedHistories: 0, NextAction: AcquisitionAction.Resume,
            PendingTargetHistories: Target, RemainingHistories: Target, RequestedHistories: Target,
            NextTargetHistories: Target, IncrementHistories: 7_000 }, "Empty Resume used the next increment");
        vm.ClearSpectrum();
        Check(Pending.GetValue(vm) == null && !vm.RunButtonText.Contains("Resume"), "Explicit Clear left an empty target");
        Check(vm.AcquisitionState is { NextAction: AcquisitionAction.Run, NextTargetHistories: 7_000,
            PendingTargetHistories: null, RemainingHistories: null }, "Fresh run state after clearing empty target");
        vm.DisposeSimulationService();
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
