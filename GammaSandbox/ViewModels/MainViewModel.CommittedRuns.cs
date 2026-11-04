using System;
using System.Threading;
using System.Threading.Tasks;
using GammaSandbox.Models;

namespace GammaSandbox.ViewModels;

public partial class MainViewModel
{
    public const long AcquisitionCommitHistories = 10_000;
    private long? _pendingRunTargetHistories;
    private ExperimentSetupSnapshot? _committedConfigurationSnapshot;
    private bool IsAcquisitionConfigurationCompatible => _committedConfigurationSnapshot == null ||
        !CreateConfigurationSnapshot().HasSpectrumAffectingChanges(_committedConfigurationSnapshot);
    private long _activeChunkHistories, _completedRequestHistories, _requestedRunHistories;
    public string RunButtonText => !IsSpectrumStale && IsAcquisitionConfigurationCompatible && _pendingRunTargetHistories > (CurrentSpectrum?.TotalSimulatedHistories ?? 0)
        ? "▶ Resume (F5)" : "▶ Run (F5)";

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
