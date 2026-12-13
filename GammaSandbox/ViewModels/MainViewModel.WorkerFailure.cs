using System;
using System.IO;
using GammaSandbox.Services;

namespace GammaSandbox.ViewModels;

// A session snapshot, independent of the transient status and the rolling log.
// Keep only the diagnostic fields, never an exception graph or a worker payload.
public sealed record WorkerFailureDetails(string Operation, string Phase, int? ExitCode, long RetainedHistories,
    string Reason, string? ReportPath, string? StorageError, bool CanOpenReport)
{
    public string Heading => $"{Operation} · {Phase}" +
        (ExitCode is int code ? $" · exit {code} (0x{unchecked((uint)code):X8})" : "") +
        $" · {RetainedHistories:N0} MCA histories retained";

    public string Report => ReportPath != null
        ? (CanOpenReport ? ReportPath : $"Report missing or inaccessible — {ReportPath}")
        : StorageError != null ? $"Could not save crash report. {StorageError}" : "No crash report available.";

    public string Summary => string.Join(Environment.NewLine, Heading, Reason, Report);
}

public partial class MainViewModel
{
    private WorkerFailureDetails? _latestWorkerFailure;
    public WorkerFailureDetails? LatestWorkerFailure
    {
        get => _latestWorkerFailure;
        private set
        {
            if (SetField(ref _latestWorkerFailure, value))
                OnPropertyChanged(nameof(HasWorkerFailure));
        }
    }

    public bool HasWorkerFailure => LatestWorkerFailure != null;

    internal void RecordWorkerFailure(string operation, Exception error)
    {
        if (error is not WorkerProcessException failure) return;
        string reason = failure.InnerException?.Message ?? "The worker did not complete the request.";
        if (reason.Length > 512) reason = reason[..512] + "…";
        LatestWorkerFailure = new WorkerFailureDetails(operation, failure.Phase, failure.ExitCode,
            CurrentSpectrum?.TotalSimulatedHistories ?? 0, reason, failure.ReportPath,
            failure.ReportStorageError, File.Exists(failure.ReportPath));
    }

    internal void RefreshWorkerReport()
    {
        if (LatestWorkerFailure is { ReportPath: { } path } failure && File.Exists(path) != failure.CanOpenReport)
            LatestWorkerFailure = failure with { CanOpenReport = !failure.CanOpenReport };
    }
}
