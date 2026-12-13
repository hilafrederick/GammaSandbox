using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace GammaSandbox.Services;

public enum EngineWarmupState { Warming, Ready, Cancelled, Failed }
public sealed record EngineWarmupStatus(EngineWarmupState State, string? Error = null)
{
    internal WorkerProcessException? WorkerFailure { get; init; }
}

// Serializes optional startup work with foreground requests, including a request
// that arrives before Loaded. Foreground work permanently takes precedence.
internal sealed class EngineWarmup
{
    private readonly object _sync = new();
    private readonly Func<CancellationToken, Task> _run;
    private CancellationTokenSource? _cancellation;
    private Task _completion = Task.CompletedTask;
    private bool _started;
    private bool _stopped;

    internal event Action<EngineWarmupStatus>? StatusChanged;

    internal EngineWarmup(Func<CancellationToken, Task> run) => _run = run;

    internal Task Start()
    {
        lock (_sync)
        {
            if (_started || _stopped) return _completion;
            _started = true;
            var cancellation = _cancellation = new CancellationTokenSource();
            StatusChanged?.Invoke(new EngineWarmupStatus(EngineWarmupState.Warming));
            _completion = Task.Run(async () =>
            {
                var result = new EngineWarmupStatus(EngineWarmupState.Ready);
                try
                {
                    await _run(cancellation.Token).ConfigureAwait(false);
                    cancellation.Token.ThrowIfCancellationRequested();
                }
                catch (Exception ex)
                {
                    if (cancellation.IsCancellationRequested)
                        result = new EngineWarmupStatus(EngineWarmupState.Cancelled);
                    else
                    {
                        Debug.WriteLine($"[EngineWarmup] Failed: {ex.Message}");
                        result = new EngineWarmupStatus(EngineWarmupState.Failed, ex.Message)
                        {
                            WorkerFailure = ex as WorkerProcessException
                        };
                    }
                }
                finally
                {
                    lock (_sync)
                    {
                        _cancellation = null;
                        cancellation.Dispose();
                    }
                }
                StatusChanged?.Invoke(result);
            });
            return _completion;
        }
    }

    internal bool TryGetActiveCompletion(out Task completion)
    {
        lock (_sync)
        {
            if (!_started)
            {
                _stopped = true;
                completion = Task.CompletedTask;
                return false;
            }
            completion = _completion;
            return true;
        }
    }

    internal async Task StopAsync()
    {
        Task completion, cancellation;
        lock (_sync)
        {
            _stopped = true;
            completion = _completion;
            // Run process cancellation callbacks off the UI thread.
            cancellation = _cancellation?.CancelAsync() ?? Task.CompletedTask;
        }
        await cancellation.ConfigureAwait(false);
        await completion.ConfigureAwait(false);
    }
}
