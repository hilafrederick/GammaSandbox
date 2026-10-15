using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace GammaSandbox.Services;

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

    internal EngineWarmup(Func<CancellationToken, Task> run) => _run = run;

    internal Task Start()
    {
        lock (_sync)
        {
            if (_started || _stopped) return _completion;
            _started = true;
            var cancellation = _cancellation = new CancellationTokenSource();
            _completion = Task.Run(async () =>
            {
                try { await _run(cancellation.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception ex) { Debug.WriteLine($"[EngineWarmup] Skipped: {ex.Message}"); }
                finally
                {
                    lock (_sync)
                    {
                        _cancellation = null;
                        cancellation.Dispose();
                    }
                }
            });
            return _completion;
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
