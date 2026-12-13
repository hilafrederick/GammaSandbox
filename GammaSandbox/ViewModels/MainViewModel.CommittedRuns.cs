using System;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public enum AcquisitionAction { Run, Add, Resume, Stop, Blocked }

internal readonly record struct IncrementPreview(long Start, bool AfterResume, long Histories,
    double Seconds, double Rate, bool UsesTime)
{
    public string Equivalent => UsesTime ? $"≈ {Histories:N0} histories" : $"≈ {Seconds:G6} s live time";
}

/// <summary>Committed display totals and the bounded MCA command, independent of status text and worker progress.</summary>
public readonly record struct AcquisitionState(
    long RetainedHistories, long ScoredHits, long? PendingTargetHistories,
    long IncrementHistories, double? RequestedSeconds, bool IsSpectrumStale,
    AcquisitionAction NextAction, long StartHistories = 0, long RequestedHistories = 0,
    string? BlockedReason = null)
{
    // A stored target may be ineligible after a direct physics change.
    public long? RemainingHistories => PendingTargetHistories is long target ? Math.Max(0, target - RetainedHistories) : null;
    public long? NextTargetHistories => NextAction is AcquisitionAction.Stop or AcquisitionAction.Blocked
        ? null : checked(StartHistories + RequestedHistories);
    public bool ReplacesSpectrum => NextAction == AcquisitionAction.Run && RetainedHistories > 0;
}

public partial class MainViewModel
{
    public const long AcquisitionCommitHistories = 10_000;
    private long? _pendingRunTargetHistories;
    private ExperimentSetupSnapshot? _committedConfigurationSnapshot;
    private bool IsAcquisitionConfigurationCompatible => _committedConfigurationSnapshot == null ||
        !CreateConfigurationSnapshot().HasSpectrumAffectingChanges(_committedConfigurationSnapshot);
    private long _activeChunkHistories, _completedRequestHistories, _requestedRunHistories;
    public AcquisitionState AcquisitionState => PlanBoundedRun();
    public string RunButtonText => AcquisitionState.NextAction switch
    {
        AcquisitionAction.Resume => "Resume (F5)",
        AcquisitionAction.Add => "Add (F5)",
        _ => "Run (F5)"
    };

    public bool CanStartBounded => CanRun && AcquisitionState.NextAction != AcquisitionAction.Blocked;
    public bool CanStartContinuous => CanRun && ContinuousStartError == null;
    public bool CanAddRoi => CanEditParameters && HasSpectrum;

    public string AcquisitionSummary
    {
        get
        {
            var state = AcquisitionState;
            string retained = $"{state.RetainedHistories:N0} retained";
            string pending = state.PendingTargetHistories is long target
                ? $" of {target:N0}  ·  {state.RemainingHistories:N0} remaining" : "";
            string request = state.RequestedSeconds is double seconds
                ? $"{seconds:G6} s (≈ {state.RequestedHistories:N0} histories)"
                : $"{state.RequestedHistories:N0} histories";
            return state.NextAction switch
            {
                AcquisitionAction.Resume => $"Resume  ·  {retained}{pending}  ·  Next increment applies after Resume",
                AcquisitionAction.Add => $"{retained}  ·  Add {request} → {state.NextTargetHistories:N0} total",
                AcquisitionAction.Run => (state.ReplacesSpectrum ? $"{retained}  ·  Incompatible spectrum  ·  " : "") +
                    (state.PendingTargetHistories is long old ? $"Cannot resume target {old:N0}  ·  " : "") + $"Run +{request}",
                AcquisitionAction.Blocked => $"{retained}{pending}  ·  {state.BlockedReason}",
                _ when IsRunning => $"{retained}{pending}  ·  Progress includes the current chunk (uncommitted)",
                _ when IsTracingTrajectories => $"{retained}{pending}  ·  Tracing events",
                _ => $"{state.RetainedHistories:N0} histories shown  ·  Stop finishes playback of completed batches"
            };
        }
    }

    internal bool CanReuseContinuousSpectrum => CurrentSpectrum is { TotalSimulatedHistories: > 0 }
        && !IsSpectrumStale && IsAcquisitionConfigurationCompatible;
    internal string? ContinuousStartError => AcquisitionRateError() ?? EnvironmentRunError();
    internal string? TraceStartError => EnvironmentRunError();

    // Plan the increment that will actually run *after* any bounded continuation.
    // The isolated Setup copy has no spectrum. A compatible live clock retains
    // both its original source composition and its position in that exposure.
    internal IncrementPreview? PreviewIncrement(MainViewModel draft, ConfigurationImpact? impact = null)
    {
        bool keep = impact?.ClearsSpectrum != true && !IsSpectrumStale &&
            (IsSimulationBusy || IsAcquisitionConfigurationCompatible);
        var clock = keep && CurrentSpectrum != null ? CurrentSpectrum.Clock : draft.TryAcquisitionClock;
        if (clock == null) return null;
        long start = keep ? CurrentSpectrum?.TotalSimulatedHistories ?? 0 : 0;
        bool resume = keep && _pendingRunTargetHistories > start;
        if (resume) start = _pendingRunTargetHistories!.Value;
        if (start >= clock.MaximumHistories) return null;
        long count = draft.IncrementHistoriesAt(clock, start);
        if (count > clock.MaximumHistories - start) return null;
        return new(start, resume, count, clock.Duration(start, count), clock.RateAtHistories(start),
            draft._batchIncrementUsesTime);
    }

    private long IncrementHistoriesAt(AcquisitionClock clock, long start) => _batchIncrementUsesTime
        ? Math.Max(1, clock.HistoriesForDuration(start, _requestedBatchTime)) : TotalEvents;

    private AcquisitionState PlanBoundedRun(bool? isContinue = null)
    {
        long retained = CurrentSpectrum?.TotalSimulatedHistories ?? 0;
        var state = new AcquisitionState(retained, CurrentSpectrum?.TotalScoredEvents ?? 0,
            _pendingRunTargetHistories, TotalEvents, _batchIncrementUsesTime ? _requestedBatchTime : null,
            IsSpectrumStale, AcquisitionAction.Stop);
        // Never clone or validate configuration on playback ticks or chunk progress.
        if (IsSimulationBusy) return state;

        bool compatible = !state.IsSpectrumStale && IsAcquisitionConfigurationCompatible;
        bool accumulate = isContinue != false && retained > 0 && compatible;
        AcquisitionState Blocked(string reason) => state with { NextAction = AcquisitionAction.Blocked, BlockedReason = reason };
        if (isContinue == true && !accumulate)
            return Blocked("Cannot continue: the acquisition configuration changed or no spectrum exists. Start a new acquisition.");
        if (AcquisitionRateError() is { } rateError) return Blocked(rateError);
        if (EnvironmentRunError() is { } environmentError) return Blocked(environmentError);

        var clock = ActiveAcquisitionClock;
        long start = accumulate ? retained : 0;
        bool resume = isContinue != false && compatible && _pendingRunTargetHistories > start;
        long requested = resume ? _pendingRunTargetHistories!.Value - start
            : IncrementHistoriesAt(clock, start);
        if (requested > clock.MaximumHistories - start)
            return Blocked("The batch exceeds the remaining source inventory. Reduce +Histories or +Time.");
        return state with
        {
            NextAction = resume ? AcquisitionAction.Resume : accumulate ? AcquisitionAction.Add : AcquisitionAction.Run,
            StartHistories = start, RequestedHistories = requested
        };
    }

    private void NotifyAcquisitionState()
    {
        OnPropertyChanged(nameof(AcquisitionState));
        OnPropertyChanged(nameof(RunButtonText));
        OnPropertyChanged(nameof(AcquisitionSummary));
        OnPropertyChanged(nameof(BatchIncrementEquivalent));
        OnPropertyChanged(nameof(CanStartBounded));
        OnPropertyChanged(nameof(CanStartContinuous));
        OnPropertyChanged(nameof(CanAddRoi));
        OnPropertyChanged(nameof(CanClear));
    }

    private byte[]? CaptureCommittedPrng() => _simulationService.LastCommittedPrngB64 is string state
        ? Convert.FromBase64String(state) : null;

    private async Task<McaSpectrum> RunCommittedChunksAsync(AcquisitionClock clock, long start, long target, bool accumulate, CancellationToken token)
    {
        _requestedRunHistories = target - start;
        _completedRequestHistories = 0;
        for (long offset = start; offset < target;)
        {
            token.ThrowIfCancellationRequested();
            _activeChunkHistories = Math.Min(AcquisitionCommitHistories, target - offset);
            var config = CreateSimulationConfig(Seed, _activeChunkHistories, acquisitionHistoryOffset: offset, acquisitionClock: clock);
            config.PreservePrngState = offset > 0;
            var batch = await _simulationService.RunSimulationAsync(config, token);
            if (batch.TotalSimulatedHistories != _activeChunkHistories)
                throw new InvalidOperationException("The worker returned an incomplete acquisition chunk; it was not committed.");
            if ((accumulate || offset > start) && CurrentSpectrum != null)
                CurrentSpectrum.Accumulate(batch);
            else
            {
                CurrentSpectrum = batch;
                UpdateRoiSeedingForCurrentMode();
            }
            _lastCommittedEngineStatusBytes = CaptureCommittedPrng();
            offset += batch.TotalSimulatedHistories;
            _completedRequestHistories = offset - start;
            _activeChunkHistories = 0;
            UpdateExpectedEmissionLineCounts();
            RecalculateRois();
            NotifyLiveAcquisitionProperties();
            ProgressValue = 100.0 * _completedRequestHistories / _requestedRunHistories;
            StatusText = $"Committed {offset:N0} / {target:N0} histories. Stop retains completed chunks.";
            SpectrumUpdated?.Invoke(CurrentSpectrum);
        }
        return CurrentSpectrum!;
    }
}
