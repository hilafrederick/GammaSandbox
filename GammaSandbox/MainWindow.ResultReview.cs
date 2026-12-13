using System;
using System.Linq;
using System.Threading.Tasks;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

namespace GammaSandbox;

public partial class MainWindow
{
    private bool _reviewOpen, _closed;
    private bool CanStartAction => !_closed && !_reviewOpen && _setupDialog == null && _viewModel.CanEditParameters;

    private async Task<bool> ConfirmAsync(ResultReview review)
    {
        if (!CanStartAction) return false;
        var unchanged = _viewModel.CaptureReviewGuard();
        _reviewOpen = true;
        try
        {
            if (!await ResultReviewDialog.ReviewAsync(this, review) || _closed) return false;
            if (unchanged()) return true;
            if (_viewModel.CanEditParameters)
                _viewModel.StatusText = "The experiment changed during review. Check the current results and try again.";
            return false;
        }
        finally { _reviewOpen = false; }
    }

    private async Task ExecuteResultActionAsync(ResultAction action)
    {
        // F6 can stop Continuous. No destructive review may stand in the way of Stop.
        if (action == ResultAction.Continuous && _viewModel.IsContinuousAcquiring)
        {
            _viewModel.StopContinuousAcquisition();
            return;
        }
        if (!CanStartAction) return;
        var error = action switch
        {
            ResultAction.Continuous => _viewModel.ContinuousStartError,
            ResultAction.Trace => _viewModel.TraceStartError,
            _ => null
        };
        if (error != null) { _viewModel.StatusText = error; return; }

        if (ResultReview.Command(_viewModel, action) is { } prompt)
        {
            var trace = _viewModel.HistoriesToTraceInput;
            if (!await ConfirmAsync(prompt) || !CanStartAction) return;
            if (action == ResultAction.Trace && trace != _viewModel.HistoriesToTraceInput)
            {
                _viewModel.StatusText = "The request changed during review. Try again.";
                return;
            }
        }
        switch (action)
        {
            case ResultAction.Run: await _viewModel.RunSimulationAsync(); break;
            case ResultAction.Continuous: await _viewModel.ToggleContinuousAcquisitionAsync(); break;
            case ResultAction.Trace: await _viewModel.RunTrajectorySimulationAsync(append: false); break;
            case ResultAction.ClearSpectrum: _viewModel.ClearSpectrum(); break;
            case ResultAction.ClearRois: _viewModel.ClearRois(); break;
            case ResultAction.ClearTracks: _viewModel.ClearTrajectories(); break;
        }
    }

    // Keep immediate selection when there is nothing at risk. Otherwise run every setter
    // (including automatic source, axis and clearance changes) only on the isolated copy.
    private bool HasResultsAtRisk => _viewModel.RetainedResults is
        { HasSpectrum: true } or { RecordedEvents: > 0 } or { Rois: > 0 } or
        { PendingTargetHistories: not null } or { HasCheckpoint: true };

    private async Task<bool> ApplyPresetAsync(string name, Action<MainViewModel> select,
        bool allowGeometryWarnings = false, bool reviewEmission = false)
    {
        if (!CanStartAction) return false;
        if (!HasResultsAtRisk && !reviewEmission && !allowGeometryWarnings)
        {
            select(_viewModel);
            return true;
        }

        var draft = _viewModel.CreateConfigurationWorkingCopy();
        select(draft);
        var prepared = _viewModel.PrepareCandidate(draft, allowGeometryWarnings);
        bool changedModeOrRange = draft.SelectedEmissionMode != _viewModel.SelectedEmissionMode ||
            draft.MaxEnergyKeV != _viewModel.MaxEnergyKeV;
        return await ApplyPreparedAsync(prepared, name, reviewEmission && changedModeOrRange ||
            draft.StandoffDistanceMm != _viewModel.StandoffDistanceMm ||
            draft.SourceInWell != _viewModel.SourceInWell && draft.SelectedDetectorPresetId != _viewModel.SelectedDetectorPresetId);
    }

    private async Task<bool> ApplyEnvironmentAsync(string name,
        Func<MainViewModel, SetupTemplateApplyResult> select, bool isAccessory = false)
    {
        if (!CanStartAction) return false;
        // Even an empty experiment may need approval for a fitted source displacement.
        var target = _viewModel.CreateConfigurationWorkingCopy();
        var result = select(target);
        if (result.Succeeded &&
            !await ApplyPreparedAsync(_viewModel.PrepareCandidate(target, allowGeometryWarnings: true), $"Apply {name}",
                target.StandoffDistanceMm != _viewModel.StandoffDistanceMm))
            return false;
        string? status = await TemplatePromptDialogs.ReportEnvironmentSelectionAsync(
            this, name, result, isWorkingCopy: false, isAccessory: isAccessory);
        if (status == null) return false;
        _viewModel.StatusText = status;
        return true;
    }

    private async Task<bool> ApplyPreparedAsync(PreparedConfiguration prepared, string name, bool reviewChanges = false)
    {
        if (!CanStartAction) return false;
        if (prepared.Impact is not { } impact)
        {
            _viewModel.StatusText = $"Could not apply {name}. " + string.Join(" ", prepared.Issues.Select(i => i.Message));
            return false;
        }
        if ((impact.LosesResults || reviewChanges) && !await ConfirmAsync(ResultReview.Configuration(_viewModel, prepared, name)))
            return false;
        if (!CanStartAction) return false;
        prepared.Commit();
        return true;
    }

    private async Task ApplyLiveTemplateAsync(SetupTemplateDocument document, Func<Task<bool>> fileUnchanged)
    {
        if (!CanStartAction) return;
        var unchanged = _viewModel.CaptureReviewGuard();
        _reviewOpen = true;
        try
        {
            var review = await TemplateReview.PrepareAsync(this, _viewModel, _viewModel, document);
            if (review == null || _closed || !unchanged()) return;
            if (!await ResultReviewDialog.ReviewAsync(this, review.Prompt) || _closed) return;
            bool sameFile = await fileUnchanged();
            if (_closed || _setupDialog != null || !_viewModel.CanEditParameters) return;
            if (!sameFile || !unchanged())
            {
                _viewModel.StatusText = "The file or experiment changed. Reopen the file to review the current version.";
                return;
            }
            review.Live.Commit();
            _viewModel.StatusText = TemplatePromptDialogs.SummarizeApplyStatus(document, review.Result, isWorkingCopy: false);
        }
        finally { _reviewOpen = false; }
    }
}
