using System;
using System.Collections.Generic;
using Avalonia.Threading;

namespace GammaSandbox.Services;

internal enum WorkerLogSource { Application, Stdout, Stderr }
internal enum WorkerLogSeverity { Unknown, Info, Warning, Error }

internal sealed record WorkerLogRecord(long Sequence, DateTimeOffset Received, long OperationId, string Operation,
    WorkerLogSource Source, WorkerLogSeverity Severity, string Text)
{
    public string Time => Received.ToLocalTime().ToString("HH:mm:ss.fff");
    public string Origin => OperationId == 0 ? Operation : $"#{OperationId} {Operation}";
    // Keep very long worker lines cheap to lay out. Selection, search and export use the whole record.
    public string Preview => Text.Length <= 1024 ? Text : $"{Text.Length:N0} characters · select for full text";
    public string ExportLine => $"{Sequence}\t{Received:O}\t{Origin}\t{Source}\t{Severity}\t{Text}";
}

// Producers only enqueue. The dispatcher owns the retained list, filters and selection.
// The lock also orders operation changes and user clear requests against concurrent writes.
internal sealed class WorkerLogBuffer
{
    internal const int MaxRecords = 5000;
    internal const int MaxBytes = 4 * 1024 * 1024;
    internal const int BatchSize = 200;
    private readonly object _gate = new();
    private readonly Queue<WorkerLogRecord> _pending = new();
    private readonly List<WorkerLogRecord> _records = new();
    private readonly Action<Action> _post;
    private bool _scheduled;
    private long _sequence, _cleared, _operationId;
    private string _operation = "Startup";
    private int _pendingBytes, _startupCount, _startupBytes;

    internal WorkerLogBuffer(Action<Action>? post = null) =>
        _post = post ?? (action => Dispatcher.UIThread.Post(action, DispatcherPriority.Background));

    internal IReadOnlyList<WorkerLogRecord> Records => _records;
    internal int RollingCount => _records.Count - _startupCount;
    internal long LastStartupSequence => _startupCount == 0 ? 0 : _records[_startupCount - 1].Sequence;
    internal long FirstRollingSequence => _records.Count == _startupCount ? long.MaxValue : _records[_startupCount].Sequence;
    internal int RetainedBytes { get; private set; }
    internal int PendingBytes { get { lock (_gate) return _pendingBytes; } }
    internal int PendingCount { get { lock (_gate) return _pending.Count; } }
    internal long LastSequence { get { lock (_gate) return _sequence; } }
    internal long CurrentOperation { get { lock (_gate) return _operationId; } }
    internal long Omitted { get { lock (_gate) return _sequence - _cleared - _pending.Count - _records.Count; } }
    internal event Action<int>? Changed;

    // The UI supplies catalog diagnostics during construction and warm-up failures on the
    // dispatcher. Pin the startup prefix within the same limits. Late notifications use
    // the normal queue so they cannot jump ahead of messages already received.
    internal void AddStartup(string text, WorkerLogSeverity severity)
    {
        lock (_gate)
        {
            if (_pending.Count > 0 || RollingCount > 0 || _operationId != 0 ||
                _startupCount >= 64 || text.Length > (128 * 1024 - _startupBytes) / sizeof(char))
            {
                Receive(text, WorkerLogSource.Application, severity, startup: true);
                return;
            }
            _records.Add(new(++_sequence, DateTimeOffset.UtcNow, 0, "Startup", WorkerLogSource.Application,
                severity, text));
            _startupCount++;
            RetainedBytes += text.Length * sizeof(char);
            _startupBytes = RetainedBytes;
        }
        Changed?.Invoke(0);
    }

    internal void BeginOperation(string name)
    {
        lock (_gate)
        {
            ++_operationId;
            _operation = name;
            Receive($"Starting {name}.", WorkerLogSource.Application, WorkerLogSeverity.Info);
        }
    }

    internal void Receive(string text, WorkerLogSource source = WorkerLogSource.Stdout,
        WorkerLogSeverity severity = WorkerLogSeverity.Unknown, bool startup = false)
    {
        lock (_gate)
        {
            ++_sequence;
            if (text.Length <= (MaxBytes - _startupBytes) / sizeof(char))
            {
                int bytes = text.Length * sizeof(char);
                while (_pending.Count >= MaxRecords || _pendingBytes + bytes > MaxBytes)
                    Dequeue();
                _pending.Enqueue(new(_sequence, DateTimeOffset.UtcNow, startup ? 0 : _operationId,
                    startup ? "Startup" : _operation, source, severity, text));
                _pendingBytes += bytes;
            }
            if (_scheduled) return;
            _scheduled = true;
        }
        _post(Drain);
    }

    private WorkerLogRecord Dequeue()
    {
        var record = _pending.Dequeue();
        _pendingBytes -= record.Text.Length * sizeof(char);
        return record;
    }

    private void Drain()
    {
        int added;
        bool more;
        lock (_gate)
        {
            int count = Math.Min(_pending.Count, BatchSize);
            for (int i = 0; i < count; i++)
            {
                var record = Dequeue();
                _records.Add(record);
                RetainedBytes += record.Text.Length * sizeof(char);
            }
            int expired = 0;
            while (_records.Count - expired > MaxRecords || RetainedBytes > MaxBytes)
                RetainedBytes -= _records[_startupCount + expired++].Text.Length * sizeof(char);
            if (expired > 0) _records.RemoveRange(_startupCount, expired);
            added = Math.Min(count, RollingCount);
            _scheduled = more = _pending.Count != 0;
        }
        Changed?.Invoke(added);
        if (more) _post(Drain);
    }

    // Capture LastSequence when asking for confirmation. Later output survives even if it
    // reaches the UI before confirmation. Omission accounting starts anew at that boundary.
    internal void ClearThrough(long watermark)
    {
        lock (_gate)
        {
            if (watermark <= _cleared) return;
            _cleared = Math.Min(_sequence, watermark);
            while (_pending.TryPeek(out var line) && line.Sequence <= _cleared) Dequeue();
            int count = 0;
            while (count < _records.Count && _records[count].Sequence <= _cleared)
            {
                int bytes = _records[count].Text.Length * sizeof(char);
                if (count < _startupCount) _startupBytes -= bytes;
                RetainedBytes -= bytes;
                count++;
            }
            _records.RemoveRange(0, count);
            _startupCount = Math.Max(0, _startupCount - count);
        }
        Changed?.Invoke(0);
    }
}
